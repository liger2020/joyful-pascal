"""
VRM 1.0 Binary Polish, 3D-to-UV Auto-Painting, MToon10 Upgrader, Morph Baker & Integrity Verifier.

Usage:
    py -3.13 bake_and_verify_vrm.py --input in.vrm --output out.vrm [--config character_config.json] [--recolor-from-config]
"""

import argparse
import colorsys
import io
import json
import math
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


BODY_MORPH_NAMES = ["Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full"]
BODY_MESH_TOKENS = ("body", "uniform", "sheer", "top", "bottom", "coat", "skirt", "suit", "dress", "capelet", "companion")


def pad4_bytes(buf: bytearray, pad_byte: int = 0) -> None:
    while len(buf) % 4 != 0:
        buf.append(pad_byte)


def hex_to_rgb01(hex_str: str, fallback=(0.31, 0.43, 0.96)) -> tuple[float, float, float]:
    s = (hex_str or "").strip().lstrip("#")
    if len(s) == 6:
        try:
            return (int(s[0:2], 16) / 255.0, int(s[2:4], 16) / 255.0, int(s[4:6], 16) / 255.0)
        except ValueError:
            pass
    return fallback


def load_glb(path: str) -> tuple[dict, bytearray]:
    with open(path, "rb") as f:
        magic, ver, _ = struct.unpack("<III", f.read(12))
        if magic != 0x46546C67 or ver != 2:
            raise ValueError(f"Invalid glTF2/VRM header in {path}")
        json_len, json_type = struct.unpack("<II", f.read(8))
        if json_type != 0x4E4F534A:
            raise ValueError("Missing JSON chunk")
        gltf = json.loads(f.read(json_len).decode("utf-8"))
        bin_len, bin_type = struct.unpack("<II", f.read(8))
        if bin_type != 0x004E4942:
            raise ValueError("Missing BIN chunk")
        bin_data = bytearray(f.read(bin_len))
    return gltf, bin_data


def save_glb(path: str, gltf: dict, bin_data: bytearray) -> int:
    json_bytes = bytearray(json.dumps(gltf, separators=(",", ":")).encode("utf-8"))
    pad4_bytes(json_bytes, 0x20)
    pad4_bytes(bin_data, 0x00)
    gltf["buffers"][0]["byteLength"] = len(bin_data)

    total_len = 12 + 8 + len(json_bytes) + 8 + len(bin_data)
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, "wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, total_len))
        f.write(struct.pack("<II", len(json_bytes), 0x4E4F534A))
        f.write(json_bytes)
        f.write(struct.pack("<II", len(bin_data), 0x004E4942))
        f.write(bin_data)
    return total_len


def read_accessor_array(gltf: dict, bin_data: bytearray, acc_idx: int) -> np.ndarray:
    acc = gltf["accessors"][acc_idx]
    bv = gltf["bufferViews"][acc["bufferView"]]
    off = bv.get("byteOffset", 0) + acc.get("byteOffset", 0)
    cnt = acc["count"]
    ctype = acc["componentType"]
    typ = acc["type"]
    ncomp = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[typ]
    fmt, sz = {5126: ("f", 4), 5123: ("H", 2), 5125: ("I", 4), 5121: ("B", 1)}[ctype]
    stride = bv.get("byteStride", ncomp * sz)
    if stride == ncomp * sz:
        arr = np.frombuffer(bin_data, dtype=f"<{fmt}", count=cnt * ncomp, offset=off).reshape(cnt, ncomp)
        return arr.astype(np.float32 if fmt == "f" else np.int64)
    out = np.zeros((cnt, ncomp), dtype=np.float32 if fmt == "f" else np.int64)
    for i in range(cnt):
        p = off + i * stride
        out[i] = struct.unpack("<" + fmt * ncomp, bin_data[p : p + ncomp * sz])
    return out


def get_prim_triangles(gltf: dict, bin_data: bytearray, prim: dict, n_verts: int) -> np.ndarray:
    if "indices" in prim:
        idx = read_accessor_array(gltf, bin_data, prim["indices"]).reshape(-1)
        return idx[: (len(idx) // 3) * 3].reshape(-1, 3)
    return np.arange((n_verts // 3) * 3, dtype=np.int64).reshape(-1, 3)


def append_png_image_and_texture(gltf: dict, bin_data: bytearray, name: str, png_bytes: bytes) -> int:
    images = gltf.setdefault("images", [])
    textures = gltf.setdefault("textures", [])
    samplers = gltf.setdefault("samplers", [])

    for img_idx, img in enumerate(images):
        if img.get("name") == name:
            bv = gltf["bufferViews"][img["bufferView"]]
            pad4_bytes(bin_data, 0x00)
            offset = len(bin_data)
            bin_data.extend(png_bytes)
            bv["byteOffset"] = offset
            bv["byteLength"] = len(png_bytes)
            for tex_idx, tex in enumerate(textures):
                if tex.get("source") == img_idx:
                    return tex_idx

    pad4_bytes(bin_data, 0x00)
    offset = len(bin_data)
    bin_data.extend(png_bytes)

    bv_idx = len(gltf["bufferViews"])
    gltf["bufferViews"].append({
        "buffer": 0,
        "byteOffset": offset,
        "byteLength": len(png_bytes),
    })
    img_idx = len(images)
    images.append({
        "name": name,
        "mimeType": "image/png",
        "bufferView": bv_idx,
    })
    if not samplers:
        samplers.append({"magFilter": 9729, "minFilter": 9987, "wrapS": 10497, "wrapT": 10497})
    tex_idx = len(textures)
    textures.append({
        "name": name,
        "sampler": 0,
        "source": img_idx,
    })
    return tex_idx


def make_hair_angelring_matcap_png() -> bytes:
    size = 256
    y_idx, x_idx = np.mgrid[0:size, 0:size].astype(np.float32)
    nx = (x_idx / (size - 1)) * 2.0 - 1.0
    ny = (y_idx / (size - 1)) * 2.0 - 1.0
    r2 = nx * nx + ny * ny
    nz = np.sqrt(np.clip(1.0 - r2, 0.0, 1.0))

    ring_band = np.exp(-0.5 * ((ny + 0.28) / 0.11) ** 2) * (0.45 + 0.55 * np.exp(-0.5 * (nx / 0.65) ** 2))
    secondary = np.exp(-0.5 * ((ny - 0.35) / 0.16) ** 2) * 0.25
    rim = np.clip((1.0 - nz) ** 2.2, 0.0, 1.0) * 0.18

    intensity = np.clip(ring_band + secondary + rim, 0.0, 1.0)
    rgb = np.zeros((size, size, 3), dtype=np.float32)
    rgb[:, :, 0] = 95.0 * intensity + 12.0
    rgb[:, :, 1] = 135.0 * intensity + 18.0
    rgb[:, :, 2] = 220.0 * intensity + 36.0

    buf = io.BytesIO()
    Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8), "RGB").save(buf, "PNG")
    return buf.getvalue()


def find_face_skin_prim_and_nose(gltf: dict, bin_data: bytearray):
    for m in gltf.get("meshes", []):
        mname = (m.get("name") or "").lower()
        if "face" not in mname:
            continue
        for prim in m.get("primitives", []):
            mat_idx = prim.get("material")
            mat_name = (gltf["materials"][mat_idx].get("name") or "").lower() if mat_idx is not None else ""
            if any(k in mat_name for k in ("lash", "eyelash")):
                continue
            pos = read_accessor_array(gltf, bin_data, prim["attributes"]["POSITION"])
            uv = read_accessor_array(gltf, bin_data, prim["attributes"]["TEXCOORD_0"])
            tris = get_prim_triangles(gltf, bin_data, prim, len(pos))

            y_min, y_max = float(pos[:, 1].min()), float(pos[:, 1].max())
            y_span = max(0.05, y_max - y_min)
            mid_m = (np.abs(pos[:, 0]) < 0.008) & (pos[:, 1] > y_min + 0.25 * y_span) & (pos[:, 1] < y_min + 0.75 * y_span)
            if np.any(mid_m):
                nose_idx = np.where(mid_m)[0][int(np.argmax(pos[mid_m, 2]))]
                nose_xyz = tuple(float(v) for v in pos[nose_idx])
            else:
                nose_xyz = (0.0, y_min + 0.45 * y_span, float(pos[:, 2].max()))
            return prim, pos, uv, tris, nose_xyz
    return None


def make_face_outline_mask_png(gltf: dict, bin_data: bytearray) -> bytes:
    """
    Rasterizes a 3D-aware 512x512 outline mask from the Face mesh:
    - 255 (1.0) on outer jawline, ears, neck, and shared UV islands (crests)
    - 110 on mid-face transition
    - 0   on inner facial features (nose tip/bridge, lips, nostrils, eye sockets)
    """
    size = 512
    info = find_face_skin_prim_and_nose(gltf, bin_data)
    if info is None:
        mask = Image.new("L", (size, size), 255)
        arr = np.array(mask, dtype=np.uint8)
        buf = io.BytesIO()
        Image.fromarray(np.dstack([arr, arr, arr]), "RGB").save(buf, "PNG")
        return buf.getvalue()

    _, pos, uv, tris, (_, ny, nz) = info
    mask = Image.new("L", (size, size), 255)
    draw = ImageDraw.Draw(mask)

    tri_pos = pos[tris]
    tri_uv = uv[tris]
    centroids = tri_pos.mean(axis=1)

    # Guard against UV-seam triangles spanning > 0.08 UV units
    duv0 = np.hypot(tri_uv[:, 1, 0] - tri_uv[:, 0, 0], tri_uv[:, 1, 1] - tri_uv[:, 0, 1])
    duv1 = np.hypot(tri_uv[:, 2, 0] - tri_uv[:, 1, 0], tri_uv[:, 2, 1] - tri_uv[:, 1, 1])
    duv2 = np.hypot(tri_uv[:, 0, 0] - tri_uv[:, 2, 0], tri_uv[:, 0, 1] - tri_uv[:, 2, 1])
    valid_uv = np.maximum(np.maximum(duv0, duv1), duv2) <= 0.08

    # Pass 1: transition zone
    trans_m = (
        valid_uv
        & (np.abs(centroids[:, 0]) < 0.068)
        & (centroids[:, 1] > ny - 0.048)
        & (centroids[:, 1] < ny + 0.085)
        & (centroids[:, 2] > nz - 0.070)
    )
    for t_uv in tri_uv[trans_m]:
        pts = [(float(u * (size - 1)), float(v * (size - 1))) for u, v in t_uv]
        draw.polygon(pts, fill=110)

    # Pass 2: zero-outline inner facial feature zone (nose tip, lips, eye sockets)
    inner_m = (
        valid_uv
        & (np.abs(centroids[:, 0]) < 0.054)
        & (centroids[:, 1] > ny - 0.038)
        & (centroids[:, 1] < ny + 0.072)
        & (centroids[:, 2] > nz - 0.052)
    )
    for t_uv in tri_uv[inner_m]:
        pts = [(float(u * (size - 1)), float(v * (size - 1))) for u, v in t_uv]
        draw.polygon(pts, fill=0)

    mask = mask.filter(ImageFilter.GaussianBlur(radius=4))
    arr = np.array(mask, dtype=np.uint8)
    buf = io.BytesIO()
    Image.fromarray(np.dstack([arr, arr, arr]), "RGB").save(buf, "PNG")
    return buf.getvalue()


def rasterize_gaussian_uv_weight(
    W: int,
    H: int,
    centroids: np.ndarray,
    tri_uv: np.ndarray,
    valid_uv: np.ndarray,
    centers: list[tuple[float, float, float]],
    sigmas: tuple[float, float, float],
    blur_radius: float,
) -> np.ndarray:
    sx, sy, sz = sigmas
    w_all = np.zeros(len(centroids), dtype=np.float32)
    for cx, cy, cz in centers:
        g = np.exp(
            -0.5
            * (
                ((centroids[:, 0] - cx) / sx) ** 2
                + ((centroids[:, 1] - cy) / sy) ** 2
                + ((centroids[:, 2] - cz) / sz) ** 2
            )
        )
        w_all = np.maximum(w_all, g)

    img = Image.new("L", (W, H), 0)
    draw = ImageDraw.Draw(img)
    sel = np.where(valid_uv & (w_all > 0.03))[0]
    for idx in sel:
        val = int(min(255, max(1, round(float(w_all[idx]) * 255.0))))
        pts = [(float(u * (W - 1)), float(v * (H - 1))) for u, v in tri_uv[idx]]
        draw.polygon(pts, fill=val)

    if blur_radius > 0:
        img = img.filter(ImageFilter.GaussianBlur(radius=blur_radius))
    return np.array(img, dtype=np.float32) / 255.0


def shift_pixels_to_target_rgb(arr_rgb: np.ndarray, mask: np.ndarray, target_rgb01: tuple[float, float, float], preserve_luminance: bool = True) -> None:
    if not np.any(mask):
        return
    tr, tg, tb = target_rgb01
    th, ts, tv = colorsys.rgb_to_hsv(tr, tg, tb)
    pix = arr_rgb[mask] / 255.0
    r, g, b = pix[:, 0], pix[:, 1], pix[:, 2]
    maxc = np.maximum(np.maximum(r, g), b)
    minc = np.minimum(np.minimum(r, g), b)
    s = np.where(maxc > 1e-5, (maxc - minc) / np.maximum(maxc, 1e-5), 0.0)
    v = maxc

    # Compute target HSV cleanly per pixel
    new_s = np.clip(0.35 * s + 0.65 * ts, 0.0, 1.0) if ts > 0.08 else np.clip(s * 0.4, 0.0, 1.0)
    new_v = v if preserve_luminance else np.clip(v * (tv / max(0.25, float(np.median(v)))), 0.03, 0.98)

    c = new_v * new_s
    hp = th * 6.0
    x = c * (1.0 - abs((hp % 2.0) - 1.0))
    m = new_v - c
    sector = int(hp) % 6
    r1, g1, b1 = [
        (c, x, 0.0), (x, c, 0.0), (0.0, c, x),
        (0.0, x, c), (x, 0.0, c), (c, 0.0, x),
    ][sector]
    out = np.stack([(r1 + m) * 255.0, (g1 + m) * 255.0, (b1 + m) * 255.0], axis=1)
    arr_rgb[mask] = np.clip(out, 0.0, 255.0)


def enhance_face_and_optional_recolor(gltf: dict, bin_data: bytearray, cfg: dict, recolor: bool) -> None:
    """Applies 3D-to-UV cheek blush, cheek specular dot, lip gloss, iris vibrancy, and optional config recoloring."""
    info = find_face_skin_prim_and_nose(gltf, bin_data)
    if info is None:
        return

    prim, pos, uv, tris, (_, ny, nz) = info
    mat_idx = prim.get("material")
    if mat_idx is None:
        return
    bct = gltf["materials"][mat_idx].get("pbrMetallicRoughness", {}).get("baseColorTexture")
    if not bct:
        return
    tex_idx = bct["index"]
    img_idx = gltf["textures"][tex_idx]["source"]
    bv_idx = gltf["images"][img_idx]["bufferView"]
    bv = gltf["bufferViews"][bv_idx]
    raw = bytes(bin_data[bv["byteOffset"] : bv["byteOffset"] + bv["byteLength"]])
    pil_img = Image.open(io.BytesIO(raw)).convert("RGBA")
    W, H = pil_img.size
    arr = np.array(pil_img, dtype=np.float32)

    tri_pos = pos[tris]
    tri_uv = uv[tris]
    centroids = tri_pos.mean(axis=1)
    duv0 = np.hypot(tri_uv[:, 1, 0] - tri_uv[:, 0, 0], tri_uv[:, 1, 1] - tri_uv[:, 0, 1])
    duv1 = np.hypot(tri_uv[:, 2, 0] - tri_uv[:, 1, 0], tri_uv[:, 2, 1] - tri_uv[:, 1, 1])
    duv2 = np.hypot(tri_uv[:, 0, 0] - tri_uv[:, 2, 0], tri_uv[:, 0, 1] - tri_uv[:, 2, 1])
    valid_uv = np.maximum(np.maximum(duv0, duv1), duv2) <= 0.08

    # Strict porcelain skin protection mask
    skin_mask = (arr[:, :, 0] > 215.0) & (arr[:, :, 1] > 185.0) & ((arr[:, :, 0] - arr[:, :, 2]) > 8.0) & (arr[:, :, 3] > 200.0)

    # 1. Anatomical Cheek Blush
    blush_w = rasterize_gaussian_uv_weight(
        W, H, centroids, tri_uv, valid_uv,
        centers=[(-0.039, ny + 0.006, nz - 0.022), (0.039, ny + 0.006, nz - 0.022)],
        sigmas=(0.015, 0.010, 0.022),
        blur_radius=14.0,
    )
    bw = blush_w * skin_mask * 0.16
    blush_rgb = np.array([255.0, 142.0, 154.0], dtype=np.float32)
    arr[:, :, :3] = arr[:, :, :3] * (1.0 - bw[:, :, None]) + blush_rgb[None, None, :] * bw[:, :, None]

    # 2. Delicate Cheek Highlight Dot
    hl_w = rasterize_gaussian_uv_weight(
        W, H, centroids, tri_uv, valid_uv,
        centers=[(-0.046, ny + 0.011, nz - 0.024), (0.046, ny + 0.011, nz - 0.024)],
        sigmas=(0.0035, 0.0022, 0.012),
        blur_radius=3.0,
    )
    hw = hl_w * skin_mask * 0.45
    hl_rgb = np.array([255.0, 250.0, 252.0], dtype=np.float32)
    arr[:, :, :3] = arr[:, :, :3] * (1.0 - hw[:, :, None]) + hl_rgb[None, None, :] * hw[:, :, None]

    # 3. Subtle Anime Lip Gloss
    lip_mask = (arr[:, :, 0] > 190.0) & (arr[:, :, 1] > 140.0) & (arr[:, :, 3] > 200.0)
    lip_w = rasterize_gaussian_uv_weight(
        W, H, centroids, tri_uv, valid_uv,
        centers=[(0.0, ny - 0.024, nz - 0.012)],
        sigmas=(0.012, 0.0045, 0.012),
        blur_radius=5.0,
    )
    lw = lip_w * lip_mask * 0.12
    lip_rgb = np.array([250.0, 150.0, 155.0], dtype=np.float32)
    arr[:, :, :3] = arr[:, :, :3] * (1.0 - lw[:, :, None]) + lip_rgb[None, None, :] * lw[:, :, None]

    lip_hl_w = rasterize_gaussian_uv_weight(
        W, H, centroids, tri_uv, valid_uv,
        centers=[(0.0, ny - 0.026, nz - 0.010)],
        sigmas=(0.005, 0.0018, 0.008),
        blur_radius=2.0,
    )
    lhw = lip_hl_w * lip_mask * 0.35
    arr[:, :, :3] = arr[:, :, :3] * (1.0 - lhw[:, :, None]) + hl_rgb[None, None, :] * lhw[:, :, None]

    # 4. Eye-Zone Iris Vibrancy & Optional Recolor
    eye_w = rasterize_gaussian_uv_weight(
        W, H, centroids, tri_uv, valid_uv,
        centers=[(-0.036, ny + 0.033, nz - 0.042), (0.036, ny + 0.033, nz - 0.042)],
        sigmas=(0.015, 0.011, 0.016),
        blur_radius=2.0,
    )
    not_white = ~((arr[:, :, 0] > 210.0) & (arr[:, :, 1] > 210.0) & (arr[:, :, 2] > 210.0))
    not_black = (arr[:, :, 0] + arr[:, :, 1] + arr[:, :, 2]) > 105.0
    not_brown_crease = (arr[:, :, 2] > arr[:, :, 0] - 8.0) | (arr[:, :, 2] > 125.0)
    iris_mask = (eye_w > 0.30) & (~skin_mask) & not_white & not_black & not_brown_crease & (arr[:, :, 3] > 200.0)

    if recolor and cfg.get("colors", {}).get("eye_color"):
        eye_rgb = hex_to_rgb01(cfg["colors"]["eye_color"])
        shift_pixels_to_target_rgb(arr[:, :, :3], iris_mask, eye_rgb, preserve_luminance=True)
    elif np.any(iris_mask):
        # Gentle iris saturation & contrast vibrancy boost
        mean_rgb = arr[iris_mask, :3].mean(axis=1, keepdims=True)
        arr[iris_mask, :3] = np.clip(mean_rgb + (arr[iris_mask, :3] - mean_rgb) * 1.15, 0.0, 255.0)

    out_buf = io.BytesIO()
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(out_buf, "PNG")
    new_bytes = out_buf.getvalue()
    pad4_bytes(bin_data, 0x00)
    new_offset = len(bin_data)
    bin_data.extend(new_bytes)
    bv["byteOffset"] = new_offset
    bv["byteLength"] = len(new_bytes)
    print(f"  [AutoPaint] Enhanced 2K face blush/lip gloss/irises on image[{img_idx}] (iris_pixels={int(iris_mask.sum())}, recolor={recolor})")

    # 5. Optional Hair & Outfit Accent Recolor from Config (Mode A zero-click new character)
    if recolor and cfg.get("colors"):
        recolor_hair_and_outfit_from_config(gltf, bin_data, cfg)


def recolor_hair_and_outfit_from_config(gltf: dict, bin_data: bytearray, cfg: dict) -> None:
    colors = cfg.get("colors", {})
    hair_hex = colors.get("hair_color")
    accent_hex = colors.get("outfit_accent")

    for m in gltf.get("meshes", []):
        mname = (m.get("name") or "").lower()
        for prim in m.get("primitives", []):
            mat_idx = prim.get("material")
            if mat_idx is None:
                continue
            mat = gltf["materials"][mat_idx]
            mat_name = (mat.get("name") or "").lower()
            bct = mat.get("pbrMetallicRoughness", {}).get("baseColorTexture")
            if not bct:
                continue
            img_idx = gltf["textures"][bct["index"]]["source"]
            bv = gltf["bufferViews"][gltf["images"][img_idx]["bufferView"]]
            raw = bytes(bin_data[bv["byteOffset"] : bv["byteOffset"] + bv["byteLength"]])
            pil_img = Image.open(io.BytesIO(raw)).convert("RGBA")
            W, H = pil_img.size
            arr = np.array(pil_img, dtype=np.float32)

            if "hair" in mat_name and "leather" not in mat_name and "shoe" not in mat_name and hair_hex:
                pos = read_accessor_array(gltf, bin_data, prim["attributes"]["POSITION"])
                uv = read_accessor_array(gltf, bin_data, prim["attributes"]["TEXCOORD_0"])
                tris = get_prim_triangles(gltf, bin_data, prim, len(pos))
                tri_pos = pos[tris]
                tri_uv = uv[tris]
                centroids = tri_pos.mean(axis=1)
                duv0 = np.hypot(tri_uv[:, 1, 0] - tri_uv[:, 0, 0], tri_uv[:, 1, 1] - tri_uv[:, 0, 1])
                duv1 = np.hypot(tri_uv[:, 2, 0] - tri_uv[:, 1, 0], tri_uv[:, 2, 1] - tri_uv[:, 1, 1])
                duv2 = np.hypot(tri_uv[:, 0, 0] - tri_uv[:, 2, 0], tri_uv[:, 0, 1] - tri_uv[:, 2, 1])
                valid_uv = np.maximum(np.maximum(duv0, duv1), duv2) <= 0.12

                hair_uv_img = Image.new("L", (W, H), 0)
                draw = ImageDraw.Draw(hair_uv_img)
                for idx in np.where(valid_uv & (centroids[:, 1] > 0.55))[0]:
                    pts = [(float(u * (W - 1)), float(v * (H - 1))) for u, v in tri_uv[idx]]
                    draw.polygon(pts, fill=255)
                hmask = (np.array(hair_uv_img) > 128) & (arr[:, :, 3] > 180)
                shift_pixels_to_target_rgb(arr[:, :, :3], hmask, hex_to_rgb01(hair_hex), preserve_luminance=False)
                out_buf = io.BytesIO()
                Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(out_buf, "PNG")
                nb = out_buf.getvalue()
                pad4_bytes(bin_data, 0x00)
                no = len(bin_data)
                bin_data.extend(nb)
                bv["byteOffset"] = no
                bv["byteLength"] = len(nb)
                print(f"  [AutoRecolor] Shifted hair texture[{img_idx}] toward {hair_hex}")

            elif ("uniform" in mat_name or "outfit" in mat_name or "uniform" in mname) and accent_hex:
                # Shift saturated accent fabric (e.g. mint/teal) while preserving whites & dark ties/stockings
                r, g, b = arr[:, :, 0] / 255.0, arr[:, :, 1] / 255.0, arr[:, :, 2] / 255.0
                maxc = np.maximum(np.maximum(r, g), b)
                minc = np.minimum(np.minimum(r, g), b)
                sat = np.where(maxc > 1e-5, (maxc - minc) / np.maximum(maxc, 1e-5), 0.0)
                accent_mask = (sat > 0.18) & (maxc > 0.25) & (arr[:, :, 3] > 180)
                shift_pixels_to_target_rgb(arr[:, :, :3], accent_mask, hex_to_rgb01(accent_hex), preserve_luminance=True)
                out_buf = io.BytesIO()
                Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(out_buf, "PNG")
                nb = out_buf.getvalue()
                pad4_bytes(bin_data, 0x00)
                no = len(bin_data)
                bin_data.extend(nb)
                bv["byteOffset"] = no
                bv["byteLength"] = len(nb)
                print(f"  [AutoRecolor] Shifted outfit accent texture[{img_idx}] toward {accent_hex}")


def polish_diffuse_textures(gltf: dict, bin_data: bytearray) -> int:
    """Upscales 1K diffuse PNGs to 2048x2048 and sharpens >= 1024px diffuse linework subtly."""
    textures = gltf.get("textures", [])
    images = gltf.get("images", [])
    bvs = gltf.get("bufferViews", [])

    diffuse_image_indices = set()
    for mat in gltf.get("materials", []):
        mname = (mat.get("name") or "").lower()
        if any(skip in mname for skip in ("lash", "normal", "shade", "matcap")):
            continue
        bct = mat.get("pbrMetallicRoughness", {}).get("baseColorTexture")
        if bct and isinstance(bct.get("index"), int):
            tex_idx = bct["index"]
            if 0 <= tex_idx < len(textures):
                src = textures[tex_idx].get("source")
                if isinstance(src, int):
                    diffuse_image_indices.add(src)

    polished = 0
    for img_idx in sorted(diffuse_image_indices):
        if img_idx >= len(images):
            continue
        img_meta = images[img_idx]
        iname = (img_meta.get("name") or "").lower()
        if any(skip in iname for skip in ("nml", "normal", "shade", "matcap", "mask")):
            continue
        if img_meta.get("mimeType") not in (None, "image/png"):
            continue
        bv_idx = img_meta.get("bufferView")
        if not isinstance(bv_idx, int) or bv_idx >= len(bvs):
            continue

        bv = bvs[bv_idx]
        raw = bytes(bin_data[bv.get("byteOffset", 0) : bv.get("byteOffset", 0) + bv.get("byteLength", 0)])
        try:
            pil_img = Image.open(io.BytesIO(raw))
        except Exception:
            continue

        if min(pil_img.size) < 1024:
            continue

        upscaled = False
        if pil_img.size[0] < 2048 or pil_img.size[1] < 2048:
            pil_img = pil_img.resize((2048, 2048), Image.Resampling.LANCZOS)
            upscaled = True

        sharpened = pil_img.filter(ImageFilter.UnsharpMask(radius=1.1, percent=95, threshold=3))
        out_buf = io.BytesIO()
        sharpened.save(out_buf, "PNG")
        new_bytes = out_buf.getvalue()

        pad4_bytes(bin_data, 0x00)
        new_offset = len(bin_data)
        bin_data.extend(new_bytes)
        bv["byteOffset"] = new_offset
        bv["byteLength"] = len(new_bytes)
        polished += 1
        tag = "Upscaled+Polished 2K" if upscaled else "Polished 2K"
        print(f"  [Texture] {tag} diffuse image[{img_idx}] '{img_meta.get('name', 'unnamed')}' ({pil_img.size[0]}x{pil_img.size[1]})")

    return polished


def upgrade_mtoon_materials(gltf: dict, matcap_tex_idx: int, outline_mask_tex_idx: int) -> int:
    upgraded = 0
    for mat in gltf.get("materials", []):
        mname = (mat.get("name") or "").lower()
        alpha_mode = mat.get("alphaMode", "OPAQUE")
        exts = mat.setdefault("extensions", {})
        mtoon = exts.setdefault("VRMC_materials_mtoon", {"specVersion": "1.0"})
        mtoon.setdefault("specVersion", "1.0")

        if alpha_mode == "BLEND" or any(k in mname for k in ("lash", "brow", "sheer", "highlight")):
            mtoon["outlineWidthMode"] = "none"
            mtoon["outlineWidthFactor"] = 0.0
            mtoon["shadingToonyFactor"] = 0.85 if "lash" in mname else 0.72
            upgraded += 1
            continue

        if "face" in mname:
            mtoon["shadingToonyFactor"] = 0.90
            mtoon["shadingShiftFactor"] = -0.05
            mtoon["shadeColorFactor"] = [0.96, 0.85, 0.84]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00085
            mtoon["outlineColorFactor"] = [0.25, 0.12, 0.11]
            mtoon["outlineWidthMultiplyTexture"] = {"index": outline_mask_tex_idx}
            mtoon["parametricRimColorFactor"] = [0.14, 0.24, 0.32]
            mtoon["parametricRimFresnelPowerFactor"] = 5.0
            mtoon["parametricRimLiftFactor"] = 0.02
        elif "skin" in mname or "body" in mname:
            mtoon["shadingToonyFactor"] = 0.89
            mtoon["shadingShiftFactor"] = -0.05
            mtoon["shadeColorFactor"] = [0.95, 0.84, 0.83]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.0009
            mtoon["outlineColorFactor"] = [0.26, 0.13, 0.12]
            mtoon["parametricRimColorFactor"] = [0.14, 0.24, 0.32]
            mtoon["parametricRimFresnelPowerFactor"] = 4.8
            mtoon["parametricRimLiftFactor"] = 0.02
        elif "boot" in mname or "shoe" in mname:
            # Dedicated jet-black leather boot shading with zero hair matcap bleed
            mtoon["shadingToonyFactor"] = 0.88
            mtoon["shadingShiftFactor"] = -0.05
            mtoon["shadeColorFactor"] = [0.14, 0.15, 0.19]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.0008
            mtoon["outlineColorFactor"] = [0.02, 0.02, 0.04]
            mtoon.pop("matcapTexture", None)
            mtoon["matcapFactor"] = [0.0, 0.0, 0.0]
            mtoon["parametricRimColorFactor"] = [0.10, 0.12, 0.16]
            mtoon["parametricRimFresnelPowerFactor"] = 5.5
            mtoon["parametricRimLiftFactor"] = 0.01
        elif "hair" in mname:
            mtoon["shadingToonyFactor"] = 0.88
            mtoon["shadingShiftFactor"] = -0.03
            mtoon["shadeColorFactor"] = [0.38, 0.42, 0.58]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.0008
            mtoon["outlineColorFactor"] = [0.02, 0.03, 0.09]
            mtoon["matcapFactor"] = [0.24, 0.30, 0.48]
            mtoon["matcapTexture"] = {"index": matcap_tex_idx}
            mtoon["parametricRimColorFactor"] = [0.14, 0.28, 0.46]
            mtoon["parametricRimFresnelPowerFactor"] = 4.6
            mtoon["parametricRimLiftFactor"] = 0.03
        else:
            mtoon["shadingToonyFactor"] = 0.90
            mtoon["shadingShiftFactor"] = -0.04
            mtoon["shadeColorFactor"] = [0.80, 0.87, 0.94]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.0010
            mtoon["outlineColorFactor"] = [0.06, 0.17, 0.18]
            mtoon["parametricRimColorFactor"] = [0.16, 0.36, 0.34]
            mtoon["parametricRimFresnelPowerFactor"] = 4.6
            mtoon["parametricRimLiftFactor"] = 0.03

        upgraded += 1
    return upgraded


def get_primitive_positions(gltf: dict, bin_data: bytearray, prim: dict) -> list[tuple[float, float, float]]:
    acc = gltf["accessors"][prim["attributes"]["POSITION"]]
    bv = gltf["bufferViews"][acc["bufferView"]]
    offset = bv.get("byteOffset", 0) + acc.get("byteOffset", 0)
    stride = bv.get("byteStride", 12)
    count = acc["count"]
    out = []
    for i in range(count):
        p = offset + i * stride
        out.append(struct.unpack("<fff", bin_data[p : p + 12]))
    return out


def compute_body_morph_deltas(positions: list[tuple[float, float, float]]):
    bust_deltas, waist_deltas, hip_deltas, thigh_deltas = [], [], [], []
    for x0, y0, z0 in positions:
        is_torso_leg = not (y0 > 1.12 and abs(x0) > 0.19)

        if is_torso_leg and (1.08 <= y0 <= 1.30) and (z0 > 0.015) and (abs(x0) < 0.15):
            wy = math.exp(-0.5 * ((y0 - 1.195) / 0.048) ** 2)
            wx = math.exp(-0.5 * ((abs(x0) - 0.052) / 0.042) ** 2)
            w = wy * wx
            bust_deltas.append((x0 * (0.08 * w), -0.003 * w, 0.028 * w))
        else:
            bust_deltas.append((0.0, 0.0, 0.0))

        if is_torso_leg and (0.94 <= y0 <= 1.15) and (abs(x0) < 0.18):
            wy = math.exp(-0.5 * ((y0 - 1.045) / 0.052) ** 2)
            waist_deltas.append((-0.18 * wy * x0, 0.0, -0.12 * wy * z0))
        else:
            waist_deltas.append((0.0, 0.0, 0.0))

        if is_torso_leg and (0.70 <= y0 <= 1.02) and (abs(x0) < 0.35):
            wy = math.exp(-0.5 * ((y0 - 0.88) / 0.085) ** 2)
            hip_deltas.append((0.16 * wy * x0, 0.0, 0.10 * wy * z0))
        else:
            hip_deltas.append((0.0, 0.0, 0.0))

        if is_torso_leg and (0.48 <= y0 <= 0.88) and (abs(x0) < 0.32):
            wy = math.exp(-0.5 * ((y0 - 0.68) / 0.095) ** 2)
            thigh_deltas.append((0.14 * wy * x0, 0.0, 0.14 * wy * z0))
        else:
            thigh_deltas.append((0.0, 0.0, 0.0))

    return [bust_deltas, waist_deltas, hip_deltas, thigh_deltas]


def bake_body_morphs_idempotent(gltf: dict, bin_data: bytearray) -> list[int]:
    mesh_to_node = {}
    for n_idx, node in enumerate(gltf.get("nodes", [])):
        if isinstance(node.get("mesh"), int):
            mesh_to_node[node["mesh"]] = n_idx

    morphed_meshes = []
    for m_idx, mesh in enumerate(gltf.get("meshes", [])):
        mname = (mesh.get("name") or "").lower()
        if "face" in mname or "hair" in mname or "bloom" in mname or "snowflake" in mname:
            continue
        if not any(tok in mname for tok in BODY_MESH_TOKENS):
            continue
        if "sheer" not in mname and "body" not in mname and "uniform" not in mname and "capelet" not in mname:
            if "shoe" in mname or "boot" in mname:
                continue

        prim = mesh["primitives"][0]
        existing_names = mesh.get("extras", {}).get("targetNames", [])
        if existing_names == BODY_MORPH_NAMES and len(prim.get("targets", [])) == 4:
            morphed_meshes.append(m_idx)
            continue

        positions = get_primitive_positions(gltf, bin_data, prim)
        deltas_list = compute_body_morph_deltas(positions)
        prim_targets = list(prim.get("targets", []))
        target_names = list(existing_names)

        for t_idx, deltas in enumerate(deltas_list):
            t_name = BODY_MORPH_NAMES[t_idx]
            if t_name in target_names:
                continue

            pad4_bytes(bin_data, 0x00)
            start_offset = len(bin_data)
            packed = bytearray()
            for dx, dy, dz in deltas:
                packed.extend(struct.pack("<fff", dx, dy, dz))
            bin_data.extend(packed)

            bv_idx = len(gltf["bufferViews"])
            gltf["bufferViews"].append({
                "buffer": 0,
                "byteOffset": start_offset,
                "byteLength": len(packed),
                "target": 34962,
            })
            acc_idx = len(gltf["accessors"])
            gltf["accessors"].append({
                "bufferView": bv_idx,
                "componentType": 5126,
                "count": len(deltas),
                "type": "VEC3",
                "min": [min(d[0] for d in deltas), min(d[1] for d in deltas), min(d[2] for d in deltas)],
                "max": [max(d[0] for d in deltas), max(d[1] for d in deltas), max(d[2] for d in deltas)],
            })
            prim_targets.append({"POSITION": acc_idx})
            target_names.append(t_name)

        prim["targets"] = prim_targets
        mesh.setdefault("extras", {})["targetNames"] = target_names
        mesh["weights"] = [0.0] * len(target_names)
        morphed_meshes.append(m_idx)
        print(f"  [Morphs] Baked/verified 4 body morphs on mesh[{m_idx}] '{mesh.get('name')}'")

    vrm_ext = gltf.get("extensions", {}).get("VRMC_vrm", {})
    custom_exprs = vrm_ext.setdefault("expressions", {}).setdefault("custom", {})
    for t_name in BODY_MORPH_NAMES:
        binds = []
        for m_idx in morphed_meshes:
            n_idx = mesh_to_node.get(m_idx)
            if n_idx is None:
                continue
            t_names = gltf["meshes"][m_idx].get("extras", {}).get("targetNames", [])
            if t_name in t_names:
                binds.append({"node": n_idx, "index": t_names.index(t_name), "weight": 1.0})
        if binds:
            custom_exprs[t_name] = {
                "isBinary": False,
                "overrideBlink": "none",
                "overrideLookAt": "none",
                "overrideMouth": "none",
                "morphTargetBinds": binds,
            }

    return morphed_meshes


def ensure_springbone_hip_collider(gltf: dict) -> None:
    vrm = gltf.get("extensions", {}).get("VRMC_vrm", {})
    sb = gltf.get("extensions", {}).get("VRMC_springBone")
    if not sb:
        return

    hips_node = vrm.get("humanoid", {}).get("humanBones", {}).get("hips", {}).get("node")
    if hips_node is None:
        return

    colliders = sb.setdefault("colliders", [])
    cgroups = sb.setdefault("colliderGroups", [])

    hip_col_idx = None
    for idx, col in enumerate(colliders):
        if col.get("node") == hips_node:
            sphere = col.get("shape", {}).get("sphere")
            if sphere and sphere.get("radius", 0.0) >= 0.11:
                hip_col_idx = idx
                break

    if hip_col_idx is None:
        hip_col_idx = len(colliders)
        colliders.append({
            "node": hips_node,
            "shape": {"sphere": {"offset": [0.0, -0.015, 0.0], "radius": 0.125}},
        })
        print(f"  [SpringBone] Added hips sphere collider[{hip_col_idx}] on node {hips_node} (r=0.125m)")

    hip_cg_idx = None
    for idx, cg in enumerate(cgroups):
        if hip_col_idx in cg.get("colliders", []):
            hip_cg_idx = idx
            break

    if hip_cg_idx is None:
        hip_cg_idx = len(cgroups)
        cgroups.append({"name": "CG_J_Bip_C_Hips", "colliders": [hip_col_idx]})
        print(f"  [SpringBone] Added colliderGroup[{hip_cg_idx}] referencing collider[{hip_col_idx}]")

    for s in sb.get("springs", []):
        sname = (s.get("name") or "").lower()
        if any(tok in sname for tok in ("skirt", "coat", "dress")):
            cg_list = s.setdefault("colliderGroups", [])
            if hip_cg_idx not in cg_list:
                cg_list.insert(0, hip_cg_idx)


def verify_vrm_integrity(path: str) -> None:
    file_size = os.path.getsize(path)
    with open(path, "rb") as f:
        magic, ver, total_len = struct.unpack("<III", f.read(12))
        assert magic == 0x46546C67 and ver == 2 and total_len == file_size, "Container header/size mismatch"
        json_len, json_type = struct.unpack("<II", f.read(8))
        assert json_type == 0x4E4F534A, "Invalid JSON chunk"
        gltf = json.loads(f.read(json_len).decode("utf-8"))
        bin_len, bin_type = struct.unpack("<II", f.read(8))
        assert bin_type == 0x004E4942, "Invalid BIN chunk"
        bin_data = f.read(bin_len)
        assert len(bin_data) == bin_len, "BIN chunk truncated"

    for m_idx, mesh in enumerate(gltf.get("meshes", [])):
        prim = mesh["primitives"][0]
        base_count = gltf["accessors"][prim["attributes"]["POSITION"]]["count"]
        for t in prim.get("targets", []):
            acc = gltf["accessors"][t["POSITION"]]
            assert acc["count"] == base_count, f"Morph count mismatch on mesh {m_idx}"
            bv = gltf["bufferViews"][acc["bufferView"]]
            assert bv["byteOffset"] + bv["byteLength"] <= len(bin_data), f"Buffer overflow on mesh {m_idx}"

    vrm = gltf["extensions"]["VRMC_vrm"]
    presets = vrm.get("expressions", {}).get("preset", {})
    customs = vrm.get("expressions", {}).get("custom", {})
    for name in BODY_MORPH_NAMES:
        assert name in customs and len(customs[name].get("morphTargetBinds", [])) >= 1, f"Missing custom morph {name}"

    sb = gltf["extensions"].get("VRMC_springBone", {})
    hips_node = vrm["humanoid"]["humanBones"]["hips"]["node"]
    assert any(
        c.get("node") == hips_node and c.get("shape", {}).get("sphere", {}).get("radius", 0.0) >= 0.11
        for c in sb.get("colliders", [])
    ), "Missing hips SpringBone sphere collider"

    print(f"[Verify] Size={file_size / (1024 * 1024):.2f} MB | Meshes={len(gltf['meshes'])} | Materials={len(gltf['materials'])} | PresetExprs={len(presets)} | CustomExprs={len(customs)} | Springs={len(sb.get('springs', []))}")
    print("ALL VRM INTEGRITY CHECKS PASSED")


def parse_args():
    parser = argparse.ArgumentParser(description="Bake 2K textures, auto-paint face, MToon10 lookdev, body morphs, and verify VRM 1.0")
    parser.add_argument("--input", required=True, help="Input .vrm path")
    parser.add_argument("--output", required=True, help="Output .vrm path")
    parser.add_argument("--config", default=None, help="Optional character_config.json path")
    parser.add_argument("--recolor-from-config", action="store_true", help="Shift iris/hair/accent colors to match --config")
    return parser.parse_args()


def main() -> int:
    args = parse_args()
    cfg = {}
    if args.config and os.path.exists(args.config):
        with open(args.config, "r", encoding="utf-8-sig") as f:
            cfg = json.load(f)

    gltf, bin_data = load_glb(args.input)
    print(f"[Baker] Loaded {args.input} ({len(gltf.get('meshes', []))} meshes, {len(gltf.get('materials', []))} materials)")

    polish_diffuse_textures(gltf, bin_data)
    enhance_face_and_optional_recolor(gltf, bin_data, cfg, recolor=args.recolor_from_config)

    matcap_tex_idx = append_png_image_and_texture(gltf, bin_data, "aaa_hair_angelring_matcap_256.png", make_hair_angelring_matcap_png())
    mask_tex_idx = append_png_image_and_texture(gltf, bin_data, "aaa_outline_mask_512.png", make_face_outline_mask_png(gltf, bin_data))
    upgraded = upgrade_mtoon_materials(gltf, matcap_tex_idx, mask_tex_idx)
    print(f"  [MToon10] Upgraded {upgraded} materials (world-space colored outlines, angel-ring matcap, 3D-rasterized face outline mask)")

    bake_body_morphs_idempotent(gltf, bin_data)
    ensure_springbone_hip_collider(gltf)

    total_len = save_glb(args.output, gltf, bin_data)
    print(f"[Baker] Wrote {args.output} ({total_len} bytes)")
    verify_vrm_integrity(args.output)
    return 0


if __name__ == "__main__":
    sys.exit(main())
