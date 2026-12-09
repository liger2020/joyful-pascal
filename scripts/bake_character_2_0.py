"""
VRM 1.0 Character 2.0 Binary Finalizer & Integrity Verifier (scripts/bake_character_2_0.py).

Usage:
    py -3.13 scripts/bake_character_2_0.py --input renders/_char2_tmp.vrm --output shiba_miyuki.vrm
"""

import argparse
import io
import json
import math
import os
import shutil
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

CUSTOM_EXPRESSION_NAMES = [
    "Body_Bust_Size",
    "Body_Waist_Slim",
    "Body_Hip_Width",
    "Body_Thigh_Full",
    "cheekBlush",
    "softCatSmile",
    "sleepyHalfLid",
    "curiousPout",
    "yawnOpen",
    "Sit_Chair_Drape",
    "Lean_Desk_Drape",
    "Finger_Bend_Correct_L",
    "Finger_Bend_Correct_R",
]

REQUIRED_PRESETS = [
    "neutral", "happy", "angry", "sad", "relaxed", "surprised",
    "aa", "ih", "ou", "ee", "oh",
    "blink", "blinkLeft", "blinkRight",
    "lookUp", "lookDown", "lookLeft", "lookRight",
]


def pad4_bytes(buf: bytearray, pad_byte: int = 0) -> None:
    while len(buf) % 4 != 0:
        buf.append(pad_byte)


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
    pad4_bytes(bin_data, 0x00)
    gltf["buffers"][0]["byteLength"] = len(bin_data)
    json_bytes = bytearray(json.dumps(gltf, separators=(",", ":")).encode("utf-8"))
    pad4_bytes(json_bytes, 0x20)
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
    gltf["bufferViews"].append({"buffer": 0, "byteOffset": offset, "byteLength": len(png_bytes)})
    img_idx = len(images)
    images.append({"name": name, "mimeType": "image/png", "bufferView": bv_idx})
    if not samplers:
        samplers.append({"magFilter": 9729, "minFilter": 9987, "wrapS": 10497, "wrapT": 10497})
    tex_idx = len(textures)
    textures.append({"name": name, "sampler": 0, "source": img_idx})
    return tex_idx


def make_cheek_blush_png() -> bytes:
    """Soft Gaussian anime cheek blush with delicate diagonal hatch strokes."""
    size = 256
    y_idx, x_idx = np.mgrid[0:size, 0:size].astype(np.float32)
    nx = (x_idx / (size - 1)) * 2.0 - 1.0
    ny = (y_idx / (size - 1)) * 2.0 - 1.0
    ellip = np.exp(-0.5 * ((nx / 0.48) ** 2 + (ny / 0.36) ** 2))
    # Subtle anime diagonal blush lines inside core
    hatch_phase = (nx * 4.5 + ny * 2.2) * math.pi
    hatch = np.clip(0.5 + 0.5 * np.cos(hatch_phase), 0.0, 1.0) ** 3.0
    core_mask = np.exp(-0.5 * ((nx / 0.34) ** 2 + (ny / 0.22) ** 2))

    alpha = np.clip(ellip * 0.58 + hatch * core_mask * 0.28, 0.0, 0.85) * 255.0
    rgba = np.zeros((size, size, 4), dtype=np.uint8)
    rgba[:, :, 0] = 255
    rgba[:, :, 1] = 128
    rgba[:, :, 2] = 148
    rgba[:, :, 3] = np.clip(alpha, 0, 255).astype(np.uint8)
    buf = io.BytesIO()
    Image.fromarray(rgba, "RGBA").save(buf, "PNG")
    return buf.getvalue()


def make_hair_angelring_matcap_png() -> bytes:
    """Delicate scalloped anime angel-ring hair sheen (soft periwinkle-lavender halo, never harsh neon bar)."""
    size = 256
    y_idx, x_idx = np.mgrid[0:size, 0:size].astype(np.float32)
    nx = (x_idx / (size - 1)) * 2.0 - 1.0
    ny = (y_idx / (size - 1)) * 2.0 - 1.0
    r2 = nx * nx + ny * ny
    nz = np.sqrt(np.clip(1.0 - r2, 0.0, 1.0))

    # Scalloped wavy angel-ring contour instead of flat rigid stripe
    scallop = 0.032 * np.cos(nx * 14.0) + 0.014 * np.sin(nx * 26.0)
    ring_band = np.exp(-0.5 * ((ny + 0.24 + scallop) / 0.095) ** 2) * (0.35 + 0.65 * np.exp(-0.5 * (nx / 0.64) ** 2))
    secondary = np.exp(-0.5 * ((ny - 0.34 - scallop * 0.6) / 0.18) ** 2) * 0.16
    rim = np.clip((1.0 - nz) ** 2.6, 0.0, 1.0) * 0.14

    intensity = np.clip(ring_band * 0.62 + secondary + rim, 0.0, 0.78)
    rgb = np.zeros((size, size, 3), dtype=np.float32)
    rgb[:, :, 0] = 92.0 * intensity + 14.0
    rgb[:, :, 1] = 116.0 * intensity + 18.0
    rgb[:, :, 2] = 198.0 * intensity + 34.0

    buf = io.BytesIO()
    Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8), "RGB").save(buf, "PNG")
    return buf.getvalue()


def find_face_skin_prim_and_nose(gltf: dict, bin_data: bytearray):
    for m in gltf.get("meshes", []):
        mname = (m.get("name") or "").lower()
        if "face" not in mname or "blush" in mname:
            continue
        for prim in m.get("primitives", []):
            mat_idx = prim.get("material")
            mat_name = (gltf["materials"][mat_idx].get("name") or "").lower() if mat_idx is not None else ""
            if any(k in mat_name for k in ("lash", "brow", "blush", "eye", "mouth", "highlight")):
                continue
            pos = read_accessor_array(gltf, bin_data, prim["attributes"]["POSITION"])
            uv = read_accessor_array(gltf, bin_data, prim["attributes"]["TEXCOORD_0"])
            tris = get_prim_triangles(gltf, bin_data, prim, len(pos))
            y_min, y_max = float(pos[:, 1].min()), float(pos[:, 1].max())
            y_span = max(0.05, y_max - y_min)
            mid_m = (np.abs(pos[:, 0]) < 0.008) & (pos[:, 1] > y_min + 0.20 * y_span) & (pos[:, 1] < y_min + 0.78 * y_span)
            if np.any(mid_m):
                nose_idx = np.where(mid_m)[0][int(np.argmax(pos[mid_m, 2]))]
                nose_xyz = tuple(float(v) for v in pos[nose_idx])
            else:
                nose_xyz = (0.0, y_min + 0.45 * y_span, float(pos[:, 2].max()))
            return prim, pos, uv, tris, nose_xyz
    return None


def make_face_outline_mask_png(gltf: dict, bin_data: bytearray) -> bytes:
    """Zeroes out nose tip, bridge, lips, and eye sockets so zero outline specks appear on the face."""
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

    duv0 = np.hypot(tri_uv[:, 1, 0] - tri_uv[:, 0, 0], tri_uv[:, 1, 1] - tri_uv[:, 0, 1])
    duv1 = np.hypot(tri_uv[:, 2, 0] - tri_uv[:, 1, 0], tri_uv[:, 2, 1] - tri_uv[:, 1, 1])
    duv2 = np.hypot(tri_uv[:, 0, 0] - tri_uv[:, 2, 0], tri_uv[:, 0, 1] - tri_uv[:, 2, 1])
    valid_uv = np.maximum(np.maximum(duv0, duv1), duv2) <= 0.08

    trans_m = (
        valid_uv
        & (np.abs(centroids[:, 0]) < 0.072)
        & (centroids[:, 1] > ny - 0.055)
        & (centroids[:, 1] < ny + 0.095)
        & (centroids[:, 2] > nz - 0.080)
    )
    for t_uv in tri_uv[trans_m]:
        pts = [(float(u * (size - 1)), float(v * (size - 1))) for u, v in t_uv]
        draw.polygon(pts, fill=90)

    inner_m = (
        valid_uv
        & (np.abs(centroids[:, 0]) < 0.058)
        & (centroids[:, 1] > ny - 0.045)
        & (centroids[:, 1] < ny + 0.082)
        & (centroids[:, 2] > nz - 0.064)
    )
    for t_uv in tri_uv[inner_m]:
        pts = [(float(u * (size - 1)), float(v * (size - 1))) for u, v in t_uv]
        draw.polygon(pts, fill=0)

    mask = mask.filter(ImageFilter.GaussianBlur(radius=4))
    arr = np.array(mask, dtype=np.uint8)
    buf = io.BytesIO()
    Image.fromarray(np.dstack([arr, arr, arr]), "RGB").save(buf, "PNG")
    return buf.getvalue()


def enhance_face_gem_iris_and_subsurface(gltf: dict, bin_data: bytearray) -> None:
    """Adds warm anime skin warmth, nose/ear subsurface tint, and jewel-grade gem iris catchlights."""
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
    bv = gltf["bufferViews"][gltf["images"][img_idx]["bufferView"]]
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

    def rasterize_w(centers, sigmas, blur_r):
        sx, sy, sz = sigmas
        w_all = np.zeros(len(centroids), dtype=np.float32)
        for cx, cy, cz in centers:
            g = np.exp(-0.5 * (((centroids[:, 0] - cx) / sx) ** 2 + ((centroids[:, 1] - cy) / sy) ** 2 + ((centroids[:, 2] - cz) / sz) ** 2))
            w_all = np.maximum(w_all, g)
        img = Image.new("L", (W, H), 0)
        draw = ImageDraw.Draw(img)
        for idx in np.where(valid_uv & (w_all > 0.03))[0]:
            val = int(min(255, max(1, round(float(w_all[idx]) * 255.0))))
            pts = [(float(u * (W - 1)), float(v * (H - 1))) for u, v in tri_uv[idx]]
            draw.polygon(pts, fill=val)
        if blur_r > 0:
            img = img.filter(ImageFilter.GaussianBlur(radius=blur_r))
        return np.array(img, dtype=np.float32) / 255.0

    # Warm porcelain-peach skin mask
    skin_mask = (arr[:, :, 0] > 210.0) & (arr[:, :, 1] > 180.0) & ((arr[:, :, 0] - arr[:, :, 2]) > 6.0) & (arr[:, :, 3] > 200.0)

    # Soft nose-bridge & cheek subsurface warmth (keeps skin warm instead of chalky white)
    warm_w = rasterize_w(
        [(-0.038, ny + 0.010, nz - 0.024), (0.038, ny + 0.010, nz - 0.024), (0.0, ny + 0.008, nz - 0.004)],
        (0.017, 0.012, 0.022),
        12.0,
    )
    ww = warm_w * skin_mask * 0.14
    warm_peach = np.array([255.0, 152.0, 158.0], dtype=np.float32)
    arr[:, :, :3] = arr[:, :, :3] * (1.0 - ww[:, :, None]) + warm_peach[None, None, :] * ww[:, :, None]

    # Gentle warm tone on porcelain skin so Unity Neutral tonemapping doesn't blow out face
    arr[skin_mask, 0] = np.clip(arr[skin_mask, 0] * 0.985, 0, 255)
    arr[skin_mask, 1] = np.clip(arr[skin_mask, 1] * 0.960, 0, 255)
    arr[skin_mask, 2] = np.clip(arr[skin_mask, 2] * 0.945, 0, 255)

    # Soften harsh painted nose-tip speck so 0.55m close-up has clean anime nose shading
    mid_m = (np.abs(pos[:, 0]) < 0.006) & (pos[:, 1] > ny - 0.015) & (pos[:, 1] < ny + 0.015)
    if np.any(mid_m):
        nose_i = np.where(mid_m)[0][int(np.argmax(pos[mid_m, 2]))]
        nu, nv = float(uv[nose_i][0]), float(uv[nose_i][1])
        nx_px = int(round(nu * (W - 1)))
        ny_px = int(round(nv * (H - 1)))
        y0, y1 = max(0, ny_px - 10), min(H, ny_px + 11)
        x0, x1 = max(0, nx_px - 10), min(W, nx_px + 11)
        patch = arr[y0:y1, x0:x1, :3]
        bright = patch.mean(axis=2)
        dark_nose = bright < 222.0
        if np.any(dark_nose):
            peach = np.array([248.0, 212.0, 203.0], dtype=np.float32)
            patch[dark_nose] = patch[dark_nose] * 0.18 + peach * 0.82
            arr[y0:y1, x0:x1, :3] = patch

    # Crisp HSR / Blue Archive 2K jewel-grade iris synthesis centered accurately on L (0.8744, 0.1225) & R (0.6256, 0.1225)
    # Preserves Miyuki's iconic violet-sapphire hue while adding multi-ring crystalline radial fibers, limbal depth & starlight facets
    iris_r_px = 0.076 * W  # ~155px radius at 2048x2048
    for cu_iris, cv_iris in ((0.6256, 0.1225), (0.8744, 0.1225)):
        cx = cu_iris * (W - 1)
        cy = cv_iris * (H - 1)
        x0 = max(0, int(cx - iris_r_px * 1.06))
        x1 = min(W, int(cx + iris_r_px * 1.06))
        y0 = max(0, int(cy - iris_r_px * 1.08))
        y1 = min(H, int(cy + iris_r_px * 1.08))
        if x1 <= x0 or y1 <= y0:
            continue
        yy, xx = np.mgrid[y0:y1, x0:x1].astype(np.float32)
        dx = (xx - cx) / iris_r_px
        dy = (yy - cy) / (iris_r_px * 1.04)  # slight vertical anime eye oval
        r = np.sqrt(dx * dx + dy * dy)
        ang = np.arctan2(dy, dx)

        inside = np.clip((1.0 - r) / 0.06, 0.0, 1.0)
        # Multi-frequency crystalline radial iris fibers
        fibers = (
            0.50
            + 0.24 * np.cos(ang * 28.0 + 0.6 * np.sin(r * 14.0))
            + 0.16 * np.cos(ang * 56.0 - r * 8.0)
            + 0.10 * np.sin(ang * 14.0 + 1.2)
        )
        fibers = np.clip(fibers, 0.0, 1.0)

        # Vertical gradient: deep royal-indigo top -> rich violet-sapphire mid -> luminous aqua-periwinkle jewel bottom
        vt = np.clip((dy + 0.85) / 1.70, 0.0, 1.0)
        top_col = np.array([26.0, 22.0, 88.0], dtype=np.float32)
        mid_col = np.array([76.0, 74.0, 214.0], dtype=np.float32)
        bot_col = np.array([124.0, 178.0, 255.0], dtype=np.float32)
        upper_t = np.clip(vt / 0.55, 0.0, 1.0)[:, :, None]
        lower_t = np.clip((vt - 0.50) / 0.50, 0.0, 1.0)[:, :, None]
        iris_rgb = top_col * (1.0 - upper_t) + mid_col * upper_t
        iris_rgb = iris_rgb * (1.0 - lower_t) + bot_col * lower_t

        # Radial fiber modulation & inner crystalline starburst ring (r in 0.42..0.76)
        ring_zone = np.exp(-0.5 * ((r - 0.56) / 0.16) ** 2)
        iris_rgb = iris_rgb * (0.82 + 0.34 * fibers[:, :, None]) + np.array([42.0, 56.0, 96.0], dtype=np.float32) * (ring_zone * fibers)[:, :, None]

        # Glowing Blue Archive / HSR lower-crescent sapphire-cyan jewel arc (dy > 0.18, r in 0.44..0.82)
        crescent = (
            np.clip((dy - 0.16) / 0.36, 0.0, 1.0)
            * np.exp(-0.5 * ((r - 0.64) / 0.13) ** 2)
            * (0.65 + 0.35 * np.cos(ang * 12.0))
        )
        jewel_aqua = np.array([172.0, 226.0, 255.0], dtype=np.float32)
        iris_rgb = iris_rgb * (1.0 - crescent[:, :, None] * 0.72) + jewel_aqua * (crescent[:, :, None] * 0.72)

        # Faceted vertical oval pupil core with delicate lavender halo ring
        p_dist = np.sqrt((dx / 0.31) ** 2 + (dy / 0.35) ** 2)
        pupil_core = np.clip((1.0 - p_dist) / 0.14, 0.0, 1.0)
        pupil_halo = np.exp(-0.5 * ((p_dist - 1.12) / 0.14) ** 2) * 0.42
        pupil_col = np.array([22.0, 16.0, 68.0], dtype=np.float32)
        halo_col = np.array([154.0, 148.0, 255.0], dtype=np.float32)
        iris_rgb = iris_rgb * (1.0 - pupil_core[:, :, None] * 0.90) + pupil_col * (pupil_core[:, :, None] * 0.90)
        iris_rgb = iris_rgb + halo_col * pupil_halo[:, :, None] * 0.45

        # Upper-lid soft deep-violet shadow band inside top of iris
        top_ao = np.clip((-dy - 0.18) / 0.55, 0.0, 1.0) * 0.52
        iris_rgb = iris_rgb * (1.0 - top_ao[:, :, None]) + np.array([20.0, 16.0, 58.0], dtype=np.float32) * top_ao[:, :, None]

        # Crisp dark sapphire limbal outline ring (r in 0.85..1.00)
        limbal = np.clip((r - 0.82) / 0.12, 0.0, 1.0) * inside
        iris_rgb = iris_rgb * (1.0 - limbal[:, :, None] * 0.76) + np.array([18.0, 20.0, 54.0], dtype=np.float32) * (limbal[:, :, None] * 0.76)

        # Tiny crystal starlight micro-glints embedded in iris depth
        for gx, gy, gr, gcol in (
            (-0.34, -0.26, 0.075, [246.0, 250.0, 255.0]),
            ( 0.28,  0.34, 0.060, [215.0, 242.0, 255.0]),
            (-0.18,  0.48, 0.042, [196.0, 236.0, 255.0]),
        ):
            gd = np.sqrt((dx - gx) ** 2 + (dy - gy) ** 2)
            gw = np.exp(-0.5 * (gd / gr) ** 2) * 0.88
            iris_rgb = iris_rgb * (1.0 - gw[:, :, None]) + np.array(gcol, dtype=np.float32) * gw[:, :, None]

        # Blend cleanly into existing iris disk (respecting original texture alpha & boundaries)
        patch = arr[y0:y1, x0:x1]
        blend_w = inside * (patch[:, :, 3] > 180.0).astype(np.float32) * 0.88
        patch[:, :, :3] = np.clip(patch[:, :, :3] * (1.0 - blend_w[:, :, None]) + iris_rgb * blend_w[:, :, None], 0.0, 255.0)
        arr[y0:y1, x0:x1] = patch

    # Repaint EyeHighlight quadrant [0.50..1.00, 0.25..0.50] cleanly with crisp HSR/VTuber dual prism catchlights
    ey0, ey1 = int(0.25 * H), int(0.50 * H)
    ex0, ex1 = int(0.50 * W), W
    arr[ey0:ey1, ex0:ex1, :3] = 255.0
    arr[ey0:ey1, ex0:ex1, 3] = 0.0
    hl_canvas = Image.new("RGBA", (W, H), (255, 255, 255, 0))
    hl_draw = ImageDraw.Draw(hl_canvas)
    cx_hl = int(0.625 * W)
    cy_hl = int(0.375 * H)
    r_hl = int(0.070 * W)
    # Primary upper-inner glossy oval sparkle
    hl_draw.ellipse([cx_hl - int(0.64 * r_hl), cy_hl - int(0.66 * r_hl), cx_hl - int(0.08 * r_hl), cy_hl - int(0.12 * r_hl)], fill=(254, 255, 255, 252))
    # Soft cool-ice bloom halo around primary sparkle
    hl_draw.ellipse([cx_hl - int(0.48 * r_hl), cy_hl - int(0.50 * r_hl), cx_hl + int(0.04 * r_hl), cy_hl - int(0.04 * r_hl)], fill=(230, 244, 255, 118))
    # Secondary lower-outer diamond starlight glint
    hl_draw.polygon([
        (cx_hl + int(0.28 * r_hl), cy_hl + int(0.16 * r_hl)),
        (cx_hl + int(0.42 * r_hl), cy_hl + int(0.30 * r_hl)),
        (cx_hl + int(0.28 * r_hl), cy_hl + int(0.44 * r_hl)),
        (cx_hl + int(0.14 * r_hl), cy_hl + int(0.30 * r_hl)),
    ], fill=(246, 252, 255, 232))
    # Delicate upper-outer pinpoint sparkle
    hl_draw.ellipse([cx_hl + int(0.34 * r_hl), cy_hl - int(0.42 * r_hl), cx_hl + int(0.46 * r_hl), cy_hl - int(0.30 * r_hl)], fill=(242, 250, 255, 195))
    hl_canvas = hl_canvas.filter(ImageFilter.GaussianBlur(radius=1.0))
    hl_arr = np.array(hl_canvas, dtype=np.float32)
    hl_m = hl_arr[:, :, 3] > 0.5
    arr[hl_m] = hl_arr[hl_m]

    # Enhance Mouth_Interior quadrant [0.50..0.75, 0.50..0.75]: deep warm burgundy cavity + cream teeth + coral tongue
    my0, my1 = int(0.50 * H), int(0.75 * H)
    mx0, mx1 = int(0.50 * W), int(0.75 * W)
    mouth_patch = arr[my0:my1, mx0:mx1]
    is_teeth = (mouth_patch[:, :, 0] > 230.0) & (mouth_patch[:, :, 1] > 225.0) & (mouth_patch[:, :, 2] > 225.0)
    is_tongue_or_cav = ~is_teeth
    # Deepen burgundy mouth cavity slightly while keeping coral tongue bright
    is_cavity = is_tongue_or_cav & (mouth_patch[:, :, 0] < 208.0)
    mouth_patch[is_cavity, 0] = np.clip(mouth_patch[is_cavity, 0] * 0.78, 0, 255)
    mouth_patch[is_cavity, 1] = np.clip(mouth_patch[is_cavity, 1] * 0.58, 0, 255)
    mouth_patch[is_cavity, 2] = np.clip(mouth_patch[is_cavity, 2] * 0.66, 0, 255)
    mouth_patch[is_teeth, 0] = 252.0
    mouth_patch[is_teeth, 1] = 247.0
    mouth_patch[is_teeth, 2] = 240.0
    arr[my0:my1, mx0:mx1] = mouth_patch

    # Delicate warm rose-brown center lip-line ink stroke across neutral seam [u: 0.242..0.258, v: 0.3765..0.3778]
    lx0, lx1 = int(0.241 * W), int(0.259 * W)
    ly0, ly1 = int(0.3755 * H), int(0.3782 * H)
    if lx1 > lx0 and ly1 > ly0:
        yy, xx = np.mgrid[ly0:ly1, lx0:lx1].astype(np.float32)
        ux = (xx - 0.250 * W) / max(1.0, 0.0085 * W)
        vy = (yy - 0.3770 * H) / max(1.0, 0.0010 * H)
        lip_w = np.exp(-0.5 * (ux ** 2 + vy ** 2)) * 0.42
        ink_col = np.array([156.0, 96.0, 92.0], dtype=np.float32)
        arr[ly0:ly1, lx0:lx1, :3] = arr[ly0:ly1, lx0:lx1, :3] * (1.0 - lip_w[:, :, None]) + ink_col[None, None, :] * lip_w[:, :, None]

    out_buf = io.BytesIO()
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(out_buf, "PNG")
    new_bytes = out_buf.getvalue()
    pad4_bytes(bin_data, 0x00)
    new_offset = len(bin_data)
    bin_data.extend(new_bytes)
    bv["byteOffset"] = new_offset
    bv["byteLength"] = len(new_bytes)
    print("  [Char2.0 Texture] Polished 2K HSR face skin warmth, Blue Archive/HSR jewel irises, symmetric EyeHighlight & lip-line ink")


def _rasterize_mesh_weights(pos: np.ndarray, uv: np.ndarray, tris: np.ndarray, w_tri: np.ndarray, W: int, H: int, blur_r: float) -> np.ndarray:
    tri_uv = uv[tris]
    duv0 = np.hypot(tri_uv[:, 1, 0] - tri_uv[:, 0, 0], tri_uv[:, 1, 1] - tri_uv[:, 0, 1])
    duv1 = np.hypot(tri_uv[:, 2, 0] - tri_uv[:, 1, 0], tri_uv[:, 2, 1] - tri_uv[:, 1, 1])
    duv2 = np.hypot(tri_uv[:, 0, 0] - tri_uv[:, 2, 0], tri_uv[:, 0, 1] - tri_uv[:, 2, 1])
    valid_uv = np.maximum(np.maximum(duv0, duv1), duv2) <= 0.12
    img = Image.new("L", (W, H), 0)
    draw = ImageDraw.Draw(img)
    for idx in np.where(valid_uv & (w_tri > 0.02))[0]:
        val = int(min(255, max(1, round(float(w_tri[idx]) * 255.0))))
        pts = [(float(u * (W - 1)), float(v * (H - 1))) for u, v in tri_uv[idx]]
        draw.polygon(pts, fill=val)
    if blur_r > 0:
        img = img.filter(ImageFilter.GaussianBlur(radius=blur_r))
    return np.array(img, dtype=np.float32) / 255.0


def enhance_uniform_and_hair_ao_gradients(gltf: dict, bin_data: bytearray) -> None:
    """Bakes smooth 3D anatomical/cloth Ambient Occlusion, pleat shading, and hair strand lustre into VRM textures."""
    processed_imgs = set()
    for m in gltf.get("meshes", []):
        for prim in m.get("primitives", []):
            mat_idx = prim.get("material")
            if mat_idx is None:
                continue
            mat = gltf["materials"][mat_idx]
            mat_name = (mat.get("name") or "").lower()
            bct = mat.get("pbrMetallicRoughness", {}).get("baseColorTexture")
            if not bct:
                continue
            tex_idx = bct["index"]
            img_idx = gltf["textures"][tex_idx]["source"]

            if ("uniform" in mat_name or "sheer" in mat_name) and img_idx not in processed_imgs:
                processed_imgs.add(img_idx)
                bv = gltf["bufferViews"][gltf["images"][img_idx]["bufferView"]]
                raw = bytes(bin_data[bv["byteOffset"] : bv["byteOffset"] + bv["byteLength"]])
                pil_img = Image.open(io.BytesIO(raw)).convert("RGBA")
                W, H = pil_img.size
                arr = np.array(pil_img, dtype=np.float32)

                pos = read_accessor_array(gltf, bin_data, prim["attributes"]["POSITION"])
                uv = read_accessor_array(gltf, bin_data, prim["attributes"]["TEXCOORD_0"])
                tris = get_prim_triangles(gltf, bin_data, prim, len(pos))
                tri_pos = pos[tris]
                cen = tri_pos.mean(axis=1)
                e1 = tri_pos[:, 1] - tri_pos[:, 0]
                e2 = tri_pos[:, 2] - tri_pos[:, 0]
                nrm = np.cross(e1, e2)
                nlen = np.linalg.norm(nrm, axis=1, keepdims=True)
                nrm = nrm / np.maximum(1e-6, nlen)

                y = cen[:, 1]
                x = cen[:, 0]
                z = cen[:, 2]
                # 1. Under-bolero & waist crease AO (y in [0.96..1.16]) + collar AO (y in [1.28..1.38])
                waist_ao = np.exp(-0.5 * ((y - 1.07) / 0.055) ** 2) * (np.abs(x) < 0.22)
                collar_ao = np.exp(-0.5 * ((y - 1.34) / 0.032) ** 2) * (np.abs(x) < 0.09)
                armpit_ao = np.exp(-0.5 * ((y - 1.18) / 0.08) ** 2) * (np.abs(x) > 0.11) * np.clip(-nrm[:, 0] * np.sign(x), 0.0, 1.0)
                sleeve_zone = (np.abs(x) > 0.16) & (y > 1.15) & (y < 1.42)
                sleeve_under_ao = sleeve_zone * np.clip(-nrm[:, 1] * 0.65 + (-nrm[:, 2]) * 0.35, 0.0, 1.0)
                cuff_seam_ao = np.exp(-0.5 * ((np.abs(x) - 0.48) / 0.028) ** 2) * sleeve_zone * 0.55
                skirt_lower = np.clip((1.05 - y) / 0.55, 0.0, 1.0)
                ang = np.arctan2(x, np.where(np.abs(z) < 0.005, 0.005, z))
                pleat_shadow = np.clip(0.5 + 0.5 * np.cos(ang * 14.0), 0.0, 1.0) * skirt_lower * 0.48

                w_ao = _rasterize_mesh_weights(
                    pos,
                    uv,
                    tris,
                    np.clip(waist_ao * 0.72 + collar_ao * 0.68 + armpit_ao * 0.85 + sleeve_under_ao * 0.62 + cuff_seam_ao, 0.0, 1.0),
                    W,
                    H,
                    10.0,
                )
                w_hem = _rasterize_mesh_weights(pos, uv, tris, np.clip(skirt_lower * 0.70 + pleat_shadow * 0.55, 0.0, 1.0), W, H, 8.0)

                ao_tint = np.array([204.0, 214.0, 232.0], dtype=np.float32)
                k_ao = w_ao[:, :, None] * 0.28
                arr[:, :, :3] = arr[:, :, :3] * (1.0 - k_ao) + (arr[:, :, :3] * ao_tint / 255.0) * k_ao

                hem_tint = np.array([216.0, 230.0, 246.0], dtype=np.float32)
                k_hem = w_hem[:, :, None] * 0.20
                arr[:, :, :3] = arr[:, :, :3] * (1.0 - k_hem) + (arr[:, :, :3] * hem_tint / 255.0) * k_hem

                out_buf = io.BytesIO()
                Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(out_buf, "PNG")
                new_bytes = out_buf.getvalue()
                pad4_bytes(bin_data, 0x00)
                new_offset = len(bin_data)
                bin_data.extend(new_bytes)
                bv["byteOffset"] = new_offset
                bv["byteLength"] = len(new_bytes)
                print(f"  [Char2.0 Texture] Baked 3D cloth AO & skirt pleat gradient on '{mat_name}' ({W}x{H})")

            elif "hair" in mat_name and "boot" not in mat_name and img_idx not in processed_imgs:
                processed_imgs.add(img_idx)
                bv = gltf["bufferViews"][gltf["images"][img_idx]["bufferView"]]
                raw = bytes(bin_data[bv["byteOffset"] : bv["byteOffset"] + bv["byteLength"]])
                pil_img = Image.open(io.BytesIO(raw)).convert("RGBA")
                W, H = pil_img.size
                arr = np.array(pil_img, dtype=np.float32)

                pos = read_accessor_array(gltf, bin_data, prim["attributes"]["POSITION"])
                uv = read_accessor_array(gltf, bin_data, prim["attributes"]["TEXCOORD_0"])
                tris = get_prim_triangles(gltf, bin_data, prim, len(pos))
                cen = pos[tris].mean(axis=1)
                tip_shade = np.clip((1.52 - cen[:, 1]) / 0.45, 0.0, 1.0)
                w_tip = _rasterize_mesh_weights(pos, uv, tris, tip_shade, W, H, 10.0)

                # Upgrade left-half hair albedo (u < 0.52) to rich HSR midnight-sapphire-indigo silk with organic
                # multi-scale clumped lock lustre (eliminating both crushed pure-black hair and 50-ridge corduroy moire).
                hair_u_end = int(W * 0.52)
                hair_patch = arr[:, :hair_u_end, :3]
                row_med = np.median(hair_patch, axis=1, keepdims=True)
                indigo_cap = np.array([38.0, 44.0, 78.0], dtype=np.float32)[None, None, :]
                smooth_row = np.minimum(row_med, indigo_cap)

                yy_h, xx_h = np.mgrid[0:H, 0:hair_u_end].astype(np.float32)
                u_h = xx_h / max(1.0, float(W - 1))
                v_h = yy_h / max(1.0, float(H - 1))

                # Organic clumped anime hair lock variation (broad + medium locks, zero harsh high-freq moire)
                flow_phase = 0.018 * np.sin(v_h * math.pi * 3.0) + 0.008 * np.cos(v_h * math.pi * 6.0)
                u_flow = u_h + flow_phase
                lock_broad = 0.5 + 0.5 * np.cos(u_flow * math.pi * 30.0)
                lock_med = 0.5 + 0.5 * np.cos(u_flow * math.pi * 76.0 + 1.3 * np.sin(u_h * math.pi * 14.0))
                strand_mod = 0.88 + 0.14 * lock_broad + 0.08 * lock_med

                y_norm = np.linspace(0.0, 1.0, H, dtype=np.float32)[:, None, None]
                base_indigo = np.array([26.0, 32.0, 62.0], dtype=np.float32)[None, None, :]
                # Rich crown-to-mid sapphire lustre fading smoothly toward deep midnight tips
                mid_boost = 1.0 + 0.16 * np.exp(-0.5 * ((y_norm - 0.36) / 0.24) ** 2) - 0.14 * np.clip((y_norm - 0.66) / 0.34, 0.0, 1.0)
                clean_hair = (smooth_row * 0.22 + (base_indigo * mid_boost) * 0.78) * strand_mod[:, :, None]
                hair_patch[:, :, :] = clean_hair

                # Apply subtle 3D crown-to-tip depth gradient across hair pixels
                grad = (1.0 - w_tip[:, :hair_u_end] * 0.16)[:, :, None]
                arr[:, :hair_u_end, :3] = np.clip(hair_patch * grad, 0.0, 255.0)

                out_buf = io.BytesIO()
                Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(out_buf, "PNG")
                new_bytes = out_buf.getvalue()
                pad4_bytes(bin_data, 0x00)
                new_offset = len(bin_data)
                bin_data.extend(new_bytes)
                bv["byteOffset"] = new_offset
                bv["byteLength"] = len(new_bytes)
                print(f"  [Char2.0 Texture] Upgraded 2K HSR indigo hair silk albedo & crown-to-tip depth on '{mat_name}' ({W}x{H})")


def fix_hair_normal_map(gltf: dict, bin_data: bytearray) -> None:
    """
    Replaces the flat 1 KB 512x512 miyuki_hair_nml_512.png with a rich, UV-aligned 2048x2048
    HSR anime hair strand normal map (left half u<0.52: multi-scale clumped organic hair locks
    with root/tip fade & zero corduroy moire; right half u>=0.52: braided gold silk cord relief).
    """
    size = 2048
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32)
    u = xx / (size - 1)
    v = yy / (size - 1)

    # Organic gentle S-curve flow along hair length V so strands feel alive, never mechanical stripes
    flow = 0.018 * np.sin(v * math.pi * 3.0) + 0.008 * np.cos(v * math.pi * 6.0)
    u_flow = u + flow

    # Multi-scale silky anime hair lock height field H(u, v) on left half (u < 0.52)
    # Anti-aliased broad & medium ribbon locks (no sub-pixel high-frequency sparkle at mid/far distance)
    v_env = np.clip(v / 0.08, 0.0, 1.0) * np.clip((1.0 - v) / 0.08, 0.0, 1.0)
    h_broad = 0.68 * np.cos(u_flow * math.pi * 22.0)
    h_med = 0.28 * np.cos(u_flow * math.pi * 48.0 + 1.1 * np.sin(u * math.pi * 10.0))
    h_hair = (h_broad + h_med) * v_env

    # Braided gold cord & jewel bevel normal pattern on right half (u >= 0.52)
    braid_a = np.cos((u * 68.0 + v * 104.0) * math.pi)
    braid_b = np.cos((u * 68.0 - v * 104.0) * math.pi)
    h_braid = 0.55 * (braid_a * braid_b) + 0.20 * np.cos(u * 120.0 * math.pi)

    is_hair_side = (u < 0.52).astype(np.float32)
    height = h_hair * is_hair_side + h_braid * (1.0 - is_hair_side)

    # Smooth tangent-space partial derivatives -> silky anti-aliased unit normals
    dh_du = np.gradient(height, axis=1) * 5.2
    dh_dv = np.gradient(height, axis=0) * 3.4
    nx = np.clip(-dh_du, -0.46, 0.46)
    ny = np.clip(dh_dv, -0.32, 0.32)
    nz = np.sqrt(np.clip(1.0 - nx * nx - ny * ny, 0.15, 1.0))
    inv_l = 1.0 / np.maximum(1e-6, np.sqrt(nx * nx + ny * ny + nz * nz))
    nx *= inv_l
    ny *= inv_l
    nz *= inv_l

    arr = np.zeros((size, size, 3), dtype=np.uint8)
    arr[:, :, 0] = np.clip(nx * 127.5 + 128.0, 0, 255).astype(np.uint8)
    arr[:, :, 1] = np.clip(ny * 127.5 + 128.0, 0, 255).astype(np.uint8)
    arr[:, :, 2] = np.clip(nz * 127.5 + 128.0, 0, 255).astype(np.uint8)

    buf = io.BytesIO()
    Image.fromarray(arr, "RGB").save(buf, "PNG", optimize=True)
    new_bytes = buf.getvalue()

    replaced = False
    hair_nml_tex_idx = None
    for img_idx, img in enumerate(gltf.get("images", [])):
        if "hair_nml" in (img.get("name") or "").lower():
            bv = gltf["bufferViews"][img["bufferView"]]
            pad4_bytes(bin_data, 0x00)
            off = len(bin_data)
            bin_data.extend(new_bytes)
            bv["byteOffset"] = off
            bv["byteLength"] = len(new_bytes)
            replaced = True
            for ti, tex in enumerate(gltf.get("textures", [])):
                if tex.get("source") == img_idx:
                    hair_nml_tex_idx = ti
                    break

    if not replaced:
        hair_nml_tex_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_hair_nml_2k.png", new_bytes)

    if hair_nml_tex_idx is not None:
        for mat in gltf.get("materials", []):
            mn = (mat.get("name") or "").lower()
            if ("hair_main" in mn or "hair_bangs" in mn or "tassel" in mn) and "boot" not in mn:
                mat["normalTexture"] = {"index": hair_nml_tex_idx, "scale": 0.68}

    # Detach miyuki.boots_leather from shared hair normal map and assign a dedicated subtle leather-grain normal
    lsize = 512
    ly, lx = np.mgrid[0:lsize, 0:lsize].astype(np.float32) / (lsize - 1)
    grain = (
        0.50 * np.sin(lx * math.pi * 64.0 + 0.7 * np.cos(ly * math.pi * 58.0))
        + 0.35 * np.cos(ly * math.pi * 72.0 - 0.6 * np.sin(lx * math.pi * 62.0))
        + 0.15 * np.sin((lx + ly) * math.pi * 96.0)
    )
    ldu = np.clip(-np.gradient(grain, axis=1) * 1.8, -0.18, 0.18)
    ldv = np.clip(np.gradient(grain, axis=0) * 1.8, -0.18, 0.18)
    lnz = np.sqrt(np.clip(1.0 - ldu * ldu - ldv * ldv, 0.5, 1.0))
    larr = np.zeros((lsize, lsize, 3), dtype=np.uint8)
    larr[:, :, 0] = np.clip(ldu * 127.5 + 128.0, 0, 255).astype(np.uint8)
    larr[:, :, 1] = np.clip(ldv * 127.5 + 128.0, 0, 255).astype(np.uint8)
    larr[:, :, 2] = np.clip(lnz * 127.5 + 128.0, 0, 255).astype(np.uint8)
    lbuf = io.BytesIO()
    Image.fromarray(larr, "RGB").save(lbuf, "PNG", optimize=True)
    leather_nml_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_boots_leather_nml_512.png", lbuf.getvalue())
    for mat in gltf.get("materials", []):
        mn = (mat.get("name") or "").lower()
        if "boot" in mn or "shoe" in mn:
            mat["normalTexture"] = {"index": leather_nml_idx, "scale": 0.35}

    print(f"  [Char2.0 Texture] Baked 2K UV-aligned HSR hair strand & braid normal map ({size}x{size}, {len(new_bytes) / 1024:.1f} KB) + detached boots leather normal")


def bake_body_hands_2k_atlas(gltf: dict, bin_data: bytearray) -> None:
    """Bakes dedicated 2048x2048 miyuki_body_hands_2k.png + 1024x1024 miyuki_body_hands_shade_1k.png with rosy fingertip/knuckle SSS, inter-digital AO, and pearl-pink fingernails."""
    body_mesh = next((m for m in gltf.get("meshes", []) if (m.get("name") or "").lower().startswith("body.baked")), None)
    if body_mesh is None:
        body_mesh = next((m for m in gltf.get("meshes", []) if "body" in (m.get("name") or "").lower()), None)
    if body_mesh is None:
        return

    W, H = 2048, 2048
    WS, HS = 1024, 1024
    # Match Face porcelain-peach base tone [241, 204, 191] (post face-warmth scale)
    base_skin = np.array([241.0, 204.0, 191.0], dtype=np.float32)
    base_shade = np.array([224.0, 168.0, 158.0], dtype=np.float32)

    diff = np.zeros((H, W, 4), dtype=np.float32)
    diff[:, :, :3] = base_skin[None, None, :]
    diff[:, :, 3] = 255.0

    shade = np.zeros((HS, WS, 3), dtype=np.float32)
    shade[:, :, :] = base_shade[None, None, :]

    skin_prim = None
    nail_prim = None
    for prim in body_mesh.get("primitives", []):
        mi = prim.get("material")
        mname = (gltf["materials"][mi].get("name") or "").lower() if mi is not None else ""
        if "nail" in mname:
            nail_prim = prim
        else:
            skin_prim = prim

    if skin_prim is not None:
        pos = read_accessor_array(gltf, bin_data, skin_prim["attributes"]["POSITION"])
        nrm = read_accessor_array(gltf, bin_data, skin_prim["attributes"]["NORMAL"])
        uv = read_accessor_array(gltf, bin_data, skin_prim["attributes"]["TEXCOORD_0"])
        tris = get_prim_triangles(gltf, bin_data, skin_prim, len(pos))
        cen = pos[tris].mean(axis=1)
        tnrm = nrm[tris].mean(axis=1)

        ax = np.abs(cen[:, 0])
        y = cen[:, 1]
        z = cen[:, 2]

        # 1. Rosy fingertip pad SSS (distal phalanges: |x| > 0.640 or thumb tip |x| > 0.600 & z > 0.048)
        tip_w = np.clip((ax - 0.635) / 0.045, 0.0, 1.0) * (y > 1.24)
        thumb_tip_w = np.clip((z - 0.042) / 0.024, 0.0, 1.0) * np.clip((ax - 0.590) / 0.035, 0.0, 1.0) * (y > 1.24)
        fingertip_w = np.maximum(tip_w, thumb_tip_w)

        # 2. Dorsal knuckle warmth (MCP ~0.605, PIP ~0.642, DIP ~0.668; dorsal normal tnrm.y > 0.25)
        dorsal = np.clip(tnrm[:, 1], 0.0, 1.0)
        knuckle_mcp = np.exp(-0.5 * ((ax - 0.608) / 0.014) ** 2) * dorsal
        knuckle_pip = np.exp(-0.5 * ((ax - 0.644) / 0.011) ** 2) * dorsal
        knuckle_dip = np.exp(-0.5 * ((ax - 0.668) / 0.009) ** 2) * dorsal
        knuckle_w = np.clip(knuckle_mcp * 0.7 + knuckle_pip * 0.8 + knuckle_dip * 0.6, 0.0, 1.0) * (y > 1.25)

        # 3. Inter-digital web AO & palm/wrist crease AO
        finger_side_ao = np.clip(np.abs(tnrm[:, 2]), 0.0, 1.0) * np.clip((ax - 0.595) / 0.035, 0.0, 1.0) * np.clip((0.665 - ax) / 0.035, 0.0, 1.0) * (y > 1.25)
        palm_crease_ao = np.clip(-tnrm[:, 1], 0.0, 1.0) * np.exp(-0.5 * ((ax - 0.575) / 0.025) ** 2) * (y > 1.25)
        neck_ao = np.exp(-0.5 * ((y - 1.44) / 0.035) ** 2) * (ax < 0.09)
        inter_ao = np.clip(finger_side_ao * 0.72 + palm_crease_ao * 0.55 + neck_ao * 0.45, 0.0, 1.0)

        w_tip_img = _rasterize_mesh_weights(pos, uv, tris, fingertip_w, W, H, 12.0)
        w_knu_img = _rasterize_mesh_weights(pos, uv, tris, knuckle_w, W, H, 10.0)
        w_ao_img = _rasterize_mesh_weights(pos, uv, tris, inter_ao, W, H, 14.0)

        rosy_sss = np.array([248.0, 166.0, 164.0], dtype=np.float32)
        knuckle_peach = np.array([246.0, 178.0, 172.0], dtype=np.float32)
        ao_col = np.array([216.0, 162.0, 154.0], dtype=np.float32)

        kt = w_tip_img[:, :, None] * 0.34
        kk = w_knu_img[:, :, None] * 0.22
        ka = w_ao_img[:, :, None] * 0.28
        diff[:, :, :3] = diff[:, :, :3] * (1.0 - kt) + rosy_sss[None, None, :] * kt
        diff[:, :, :3] = diff[:, :, :3] * (1.0 - kk) + knuckle_peach[None, None, :] * kk
        diff[:, :, :3] = diff[:, :, :3] * (1.0 - ka) + ao_col[None, None, :] * ka

        # Mirror soft shade texture at 1024x1024
        w_ao_s = _rasterize_mesh_weights(pos, uv, tris, inter_ao, WS, HS, 7.0)
        w_tip_s = _rasterize_mesh_weights(pos, uv, tris, fingertip_w, WS, HS, 6.0)
        shade_ao = np.array([196.0, 134.0, 128.0], dtype=np.float32)
        shade_rosy = np.array([232.0, 152.0, 148.0], dtype=np.float32)
        shade = shade * (1.0 - w_ao_s[:, :, None] * 0.30) + shade_ao[None, None, :] * (w_ao_s[:, :, None] * 0.30)
        shade = shade * (1.0 - w_tip_s[:, :, None] * 0.22) + shade_rosy[None, None, :] * (w_tip_s[:, :, None] * 0.22)

    # Paint crisp pearl-pink fingernails onto the 10 nail tiles in [0.69..0.99, 0.49..0.99]
    if nail_prim is not None:
        uv_n = read_accessor_array(gltf, bin_data, nail_prim["attributes"]["TEXCOORD_0"])
        tris_n = get_prim_triangles(gltf, bin_data, nail_prim, len(uv_n))
        for col in range(2):
            for row in range(5):
                # Blender UV (x0, y0) -> glTF UV (x0, 1.0 - y1)
                u0_b = 0.69 + col * 0.15 + 0.006
                u1_b = 0.69 + (col + 1) * 0.15 - 0.006
                v0_b = 0.49 + row * 0.10 + 0.006
                v1_b = 0.49 + (row + 1) * 0.10 - 0.006
                # In glTF image coords (top-down V = 1 - v_blender):
                gx0, gx1 = int(u0_b * (W - 1)), int(u1_b * (W - 1))
                gy0, gy1 = int((1.0 - v1_b) * (H - 1)), int((1.0 - v0_b) * (H - 1))
                if gx1 <= gx0 or gy1 <= gy0:
                    continue
                yy, xx = np.mgrid[gy0:gy1, gx0:gx1].astype(np.float32)
                lu = (xx - gx0) / max(1, gx1 - gx0)  # 0..1 across nail
                lv = 1.0 - (yy - gy0) / max(1, gy1 - gy0)  # 0=cuticle -> 1=free edge

                # Nail bed rose-pink + cuticle lunula crescent + ivory pearl free edge
                lunula = np.exp(-0.5 * (((lv - 0.10) / 0.12) ** 2 + ((lu - 0.5) / 0.34) ** 2))
                free_edge = np.clip((lv - 0.76) / 0.12, 0.0, 1.0)
                side_sheen = np.exp(-0.5 * ((lu - 0.32) / 0.12) ** 2) * 0.35

                bed_col = np.array([248.0, 200.0, 206.0], dtype=np.float32)
                lun_col = np.array([255.0, 238.0, 236.0], dtype=np.float32)
                tip_col = np.array([255.0, 246.0, 244.0], dtype=np.float32)

                ncol = bed_col * (1.0 - lunula[:, :, None] * 0.65) + lun_col[None, None, :] * (lunula[:, :, None] * 0.65)
                ncol = ncol * (1.0 - free_edge[:, :, None]) + tip_col[None, None, :] * free_edge[:, :, None]
                ncol = np.clip(ncol + side_sheen[:, :, None] * 14.0, 0.0, 255.0)
                diff[gy0:gy1, gx0:gx1, :3] = ncol

                # Also shade texture nail bed
                sgx0, sgx1 = int(u0_b * (WS - 1)), int(u1_b * (WS - 1))
                sgy0, sgy1 = int((1.0 - v1_b) * (HS - 1)), int((1.0 - v0_b) * (HS - 1))
                if sgx1 > sgx0 and sgy1 > sgy0:
                    shade[sgy0:sgy1, sgx0:sgx1] = np.array([232.0, 182.0, 188.0], dtype=np.float32)

    buf_d = io.BytesIO()
    Image.fromarray(np.clip(diff, 0, 255).astype(np.uint8), "RGBA").save(buf_d, "PNG")
    diff_tex_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_body_hands_2k.png", buf_d.getvalue())

    buf_s = io.BytesIO()
    Image.fromarray(np.clip(shade, 0, 255).astype(np.uint8), "RGB").save(buf_s, "PNG")
    shade_tex_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_body_hands_shade_1k.png", buf_s.getvalue())

    for mat in gltf.get("materials", []):
        mname = (mat.get("name") or "").lower()
        if "body_skin" in mname or "body_nails" in mname:
            mat.setdefault("pbrMetallicRoughness", {})["baseColorTexture"] = {"index": diff_tex_idx}
            exts = mat.setdefault("extensions", {}).setdefault("VRMC_materials_mtoon", {"specVersion": "1.0"})
            exts["shadeMultiplyTexture"] = {"index": shade_tex_idx}

    print(f"  [Char2.0 Texture] Baked dedicated 2K Body/Hand atlas ({W}x{H}) + smooth ShadeTex ({WS}x{HS})")


def bake_tangents_and_smooth_outline_normals(gltf: dict, bin_data: bytearray) -> None:
    """
    Computes MikkTSpace-compatible Lengyel TANGENT (VEC4) and weld-averaged tangent-space
    smooth outline normals (COLOR_0.rgb) + anatomical outline width weights (COLOR_0.a) on every primitive.
    """
    def append_vec4_accessor(arr: np.ndarray) -> int:
        arr32 = np.ascontiguousarray(arr.astype(np.float32))
        pad4_bytes(bin_data, 0x00)
        off = len(bin_data)
        bin_data.extend(arr32.tobytes())
        bv_idx = len(gltf["bufferViews"])
        gltf["bufferViews"].append({
            "buffer": 0,
            "byteOffset": off,
            "byteLength": len(arr32.tobytes()),
            "target": 34962,
        })
        acc_idx = len(gltf["accessors"])
        gltf["accessors"].append({
            "bufferView": bv_idx,
            "componentType": 5126,
            "count": int(len(arr32)),
            "type": "VEC4",
            "min": [float(v) for v in arr32.min(axis=0)],
            "max": [float(v) for v in arr32.max(axis=0)],
        })
        return acc_idx

    total_prims = 0
    for mesh in gltf.get("meshes", []):
        # Weld positions across ALL primitives in this mesh so outline normals stay smooth across material seams
        weld_accum = {}
        prim_cache = []
        for prim in mesh.get("primitives", []):
            pos = read_accessor_array(gltf, bin_data, prim["attributes"]["POSITION"])
            nrm = read_accessor_array(gltf, bin_data, prim["attributes"]["NORMAL"])
            uv = read_accessor_array(gltf, bin_data, prim["attributes"]["TEXCOORD_0"])
            tris = get_prim_triangles(gltf, bin_data, prim, len(pos))

            # Area-weighted triangle normals
            p0 = pos[tris[:, 0]]
            p1 = pos[tris[:, 1]]
            p2 = pos[tris[:, 2]]
            fn = np.cross(p1 - p0, p2 - p0)

            v_nrm = np.zeros_like(pos)
            np.add.at(v_nrm, tris[:, 0], fn)
            np.add.at(v_nrm, tris[:, 1], fn)
            np.add.at(v_nrm, tris[:, 2], fn)

            keys = np.round(pos * 10000.0).astype(np.int64)
            for i in range(len(pos)):
                k = (int(keys[i, 0]), int(keys[i, 1]), int(keys[i, 2]))
                if k in weld_accum:
                    weld_accum[k] += v_nrm[i]
                else:
                    weld_accum[k] = v_nrm[i].copy()
            prim_cache.append((prim, pos, nrm, uv, tris, keys))

        for prim, pos, nrm, uv, tris, keys in prim_cache:
            nv = len(pos)
            mat_idx = prim.get("material")
            mname = (gltf["materials"][mat_idx].get("name") or "").lower() if mat_idx is not None else ""

            # 1. Compute Lengyel tangents (T, B, w)
            tan1 = np.zeros((nv, 3), dtype=np.float32)
            tan2 = np.zeros((nv, 3), dtype=np.float32)
            i0, i1, i2 = tris[:, 0], tris[:, 1], tris[:, 2]
            v0, v1, v2 = pos[i0], pos[i1], pos[i2]
            w0, w1, w2 = uv[i0], uv[i1], uv[i2]
            x1 = v1[:, 0] - v0[:, 0]; x2 = v2[:, 0] - v0[:, 0]
            y1 = v1[:, 1] - v0[:, 1]; y2 = v2[:, 1] - v0[:, 1]
            z1 = v1[:, 2] - v0[:, 2]; z2 = v2[:, 2] - v0[:, 2]
            s1 = w1[:, 0] - w0[:, 0]; s2 = w2[:, 0] - w0[:, 0]
            t1 = w1[:, 1] - w0[:, 1]; t2 = w2[:, 1] - w0[:, 1]
            denom = s1 * t2 - s2 * t1
            r = np.where(np.abs(denom) > 1e-8, 1.0 / np.where(np.abs(denom) > 1e-8, denom, 1.0), 0.0)
            sdir = np.stack([(t2 * x1 - t1 * x2) * r, (t2 * y1 - t1 * y2) * r, (t2 * z1 - t1 * z2) * r], axis=1)
            tdir = np.stack([(s1 * x2 - s2 * x1) * r, (s1 * y2 - s2 * y1) * r, (s1 * z2 - s2 * z1) * r], axis=1)
            np.add.at(tan1, i0, sdir); np.add.at(tan1, i1, sdir); np.add.at(tan1, i2, sdir)
            np.add.at(tan2, i0, tdir); np.add.at(tan2, i1, tdir); np.add.at(tan2, i2, tdir)

            n_len = np.linalg.norm(nrm, axis=1, keepdims=True)
            N = nrm / np.maximum(1e-6, n_len)
            dot_nt = np.sum(N * tan1, axis=1, keepdims=True)
            T = tan1 - N * dot_nt
            t_len = np.linalg.norm(T, axis=1, keepdims=True)
            # Fallback tangent if degenerate UV
            fallback_t = np.where(np.abs(N[:, 0:1]) < 0.9, np.array([1.0, 0.0, 0.0], dtype=np.float32), np.array([0.0, 1.0, 0.0], dtype=np.float32))
            fallback_t = np.cross(fallback_t, N)
            fallback_t = fallback_t / np.maximum(1e-6, np.linalg.norm(fallback_t, axis=1, keepdims=True))
            T = np.where(t_len > 1e-6, T / np.maximum(1e-6, t_len), fallback_t)
            c_nt = np.cross(N, T)
            w_sign = np.where(np.sum(c_nt * tan2, axis=1) < 0.0, -1.0, 1.0).astype(np.float32)
            tangents = np.concatenate([T, w_sign[:, None]], axis=1)

            # 2. Weld-averaged smooth normal projected into tangent space (T, B, N)
            B = c_nt * w_sign[:, None]
            n_smooth = np.zeros((nv, 3), dtype=np.float32)
            for i in range(nv):
                k = (int(keys[i, 0]), int(keys[i, 1]), int(keys[i, 2]))
                ns = weld_accum[k]
                nl = np.linalg.norm(ns)
                n_smooth[i] = ns / nl if nl > 1e-6 else N[i]

            ts_x = np.sum(n_smooth * T, axis=1)
            ts_y = np.sum(n_smooth * B, axis=1)
            ts_z = np.sum(n_smooth * N, axis=1)
            ts = np.stack([ts_x, ts_y, ts_z], axis=1)
            ts_norm = np.linalg.norm(ts, axis=1, keepdims=True)
            ts = np.where(ts_norm > 1e-6, ts / np.maximum(1e-6, ts_norm), np.array([0.0, 0.0, 1.0], dtype=np.float32))

            # 3. Anatomical outline width weights in COLOR_0.a
            if any(tok in mname for tok in ("eye_highlight", "mouth_interior", "face_eye", "lash", "brow", "blush", "sheer", "glasses_lens", "crystal_ribbon")):
                width_a = np.zeros(nv, dtype=np.float32)
            elif "glasses_frame" in mname:
                width_a = np.full(nv, 0.28, dtype=np.float32)
            elif "hairpin" in mname or "crest_metallic" in mname:
                width_a = np.full(nv, 0.30, dtype=np.float32)
            elif "headphones_emblem" in mname or "crystal_brooch" in mname:
                width_a = np.full(nv, 0.35, dtype=np.float32)
            elif "headphones_body" in mname:
                width_a = np.full(nv, 0.42, dtype=np.float32)
            elif "outfit_crystal_idol" in mname:
                width_a = np.full(nv, 0.34, dtype=np.float32)
            elif "outfit_cozy_knit" in mname:
                width_a = np.full(nv, 0.42, dtype=np.float32)
            elif "boots_leather" in mname:
                width_a = np.full(nv, 0.55, dtype=np.float32)
            elif "outfit_" in mname:
                width_a = np.full(nv, 0.85, dtype=np.float32)
            elif "face" in mname:
                # 0.0 on interior face features (eyes/nose/lips/forehead), 0.25 on jawline/chin/ears
                ax = np.abs(pos[:, 0])
                y = pos[:, 1]
                z = pos[:, 2]
                is_interior = (ax < 0.056) & (y > 1.405) & (y < 1.545) & (z > 0.055)
                width_a = np.where(is_interior, 0.0, 0.25).astype(np.float32)
            elif "body_nails" in mname:
                width_a = np.full(nv, 0.20, dtype=np.float32)
            elif "body" in mname:
                ax = np.abs(pos[:, 0])
                width_a = np.where(ax > 0.56, 0.25, 0.75).astype(np.float32)
            elif "hair_bangs" in mname:
                width_a = np.full(nv, 0.28, dtype=np.float32)
            elif "hair" in mname:
                width_a = np.full(nv, 0.60, dtype=np.float32)
            else:
                width_a = np.ones(nv, dtype=np.float32)

            colors = np.stack([
                np.clip(ts[:, 0] * 0.5 + 0.5, 0.0, 1.0),
                np.clip(ts[:, 1] * 0.5 + 0.5, 0.0, 1.0),
                np.clip(ts[:, 2] * 0.5 + 0.5, 0.0, 1.0),
                width_a,
            ], axis=1).astype(np.float32)

            prim["attributes"]["TANGENT"] = append_vec4_accessor(tangents)
            prim["attributes"]["COLOR_0"] = append_vec4_accessor(colors)
            total_prims += 1

    print(f"[Char2.0] Baked MikkTSpace-compatible TANGENT + tangent-space smooth COLOR_0 normals on {total_prims} primitive(s)")


def bake_wardrobe_3_0_textures(gltf: dict, bin_data: bytearray) -> None:
    """Bakes dedicated 2K diffuse + 1K smooth _ShadeTex + knit weave normal map for Wardrobe 3.0 outfits."""
    mats_by_name = {(m.get("name") or "").lower(): m for m in gltf.get("materials", [])}

    def encode_png(arr: np.ndarray, mode: str) -> bytes:
        buf = io.BytesIO()
        Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode).save(buf, "PNG")
        return buf.getvalue()

    def bind_tex_pair(mat_name: str, diff_idx: int, shade_idx: int, nml_idx: int | None = None):
        m = mats_by_name.get(mat_name)
        if m is None:
            return
        m.setdefault("pbrMetallicRoughness", {})["baseColorTexture"] = {"index": diff_idx}
        exts = m.setdefault("extensions", {}).setdefault("VRMC_materials_mtoon", {"specVersion": "1.0"})
        exts["shadeMultiplyTexture"] = {"index": shade_idx}
        if nml_idx is not None:
            m["normalTexture"] = {"index": nml_idx, "scale": 0.45}

    # 1. Academy Study Mode - Jacket Off (`miyuki.outfit_dress_shirt`, 2048x2048)
    if "miyuki.outfit_dress_shirt" in mats_by_name:
        m = mats_by_name["miyuki.outfit_dress_shirt"]
        bct = m.get("pbrMetallicRoughness", {}).get("baseColorTexture", {})
        src_tex = bct.get("index")
        W, H = 2048, 2048
        diff = np.full((H, W, 4), [244.0, 247.0, 252.0, 255.0], dtype=np.float32)
        if src_tex is not None:
            img_idx = gltf["textures"][src_tex]["source"]
            bv = gltf["bufferViews"][gltf["images"][img_idx]["bufferView"]]
            raw = bytes(bin_data[bv["byteOffset"] : bv["byteOffset"] + bv["byteLength"]])
            src_img = Image.open(io.BytesIO(raw)).convert("RGBA").resize((W // 2, H), Image.Resampling.BILINEAR)
            diff[:, : W // 2, :] = np.array(src_img, dtype=np.float32)

        # Right half [0.50..1.00]:
        # Top [0.54..0.74, v_bl=0.45..0.95 -> gy=102..1126]: Crisp cotton white dress shirt sleeves with delicate vertical seam shading
        yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
        u_norm = xx / (W - 1)
        v_gl = yy / (H - 1)
        v_bl = 1.0 - v_gl

        # Scrub any residual emerald bolero collar pixels in the left-half uniform remap (keep black tie intact at v_gl >= 0.26)
        green_residual = (u_norm < 0.50) & (diff[:, :, 1] > diff[:, :, 0] + 6.0) & (diff[:, :, 0] < 165.0)
        collar_dark = (u_norm >= 0.35) & (u_norm < 0.50) & (v_gl < 0.255) & (diff[:, :, :3].mean(axis=2) < 195.0)
        scrub_m = green_residual | collar_dark
        diff[scrub_m, :3] = np.array([244.0, 247.0, 252.0], dtype=np.float32)

        # Fitted white sleeves with soft cotton weave
        cotton_shade = 1.0 - 0.035 * (0.5 + 0.5 * np.sin(u_norm * 180.0))
        sl_m = (u_norm >= 0.50) & (v_bl >= 0.42)
        diff[sl_m, 0] = 244.0 * cotton_shade[sl_m]
        diff[sl_m, 1] = 247.0 * cotton_shade[sl_m]
        diff[sl_m, 2] = 252.0 * cotton_shade[sl_m]

        # Tailored button cuffs & waistband [0.50..1.00, v_bl < 0.42] -> crisp white cuff with single clean emerald edge trim
        cuff_m = (u_norm >= 0.50) & (v_bl < 0.42)
        diff[cuff_m, :3] = np.array([242.0, 246.0, 251.0], dtype=np.float32)
        emerald_trim = (u_norm >= 0.50) & (((u_norm <= 0.74) & (v_bl >= 0.26) & (v_bl <= 0.36)) | ((u_norm > 0.74) & (v_bl < 0.40)))
        diff[emerald_trim, :3] = np.array([32.0, 96.0, 78.0], dtype=np.float32)
        # Pearl buttons [0.76..0.84, v_bl=0.82..0.92]
        btn_m = (u_norm >= 0.75) & (u_norm <= 0.85) & (v_bl >= 0.80) & (v_bl <= 0.94)
        diff[btn_m, :3] = np.array([224.0, 242.0, 238.0], dtype=np.float32)

        shade = np.full((1024, 1024, 3), [194.0, 206.0, 224.0], dtype=np.float32)
        su = np.linspace(0, 1, 1024)[None, :]
        sv_bl = 1.0 - np.linspace(0, 1, 1024)[:, None]
        s_trim = (su >= 0.50) & (((su <= 0.74) & (sv_bl >= 0.26) & (sv_bl <= 0.36)) | ((su > 0.74) & (sv_bl < 0.40)))
        shade[s_trim] = np.array([22.0, 68.0, 56.0], dtype=np.float32)

        d_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_dress_shirt_2k.png", encode_png(diff, "RGBA"))
        s_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_dress_shirt_shade_1k.png", encode_png(shade, "RGB"))
        bind_tex_pair("miyuki.outfit_dress_shirt", d_idx, s_idx)
        print("  [Wardrobe3.0 Texture] Baked 2K Dress Shirt atlas + smooth 1K ShadeTex")

    # 2. Cozy Knit Loungewear (`miyuki.outfit_cozy_knit`, 2048x2048 + knit weave normal 512x512)
    if "miyuki.outfit_cozy_knit" in mats_by_name:
        W, H = 2048, 2048
        yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
        u_norm = xx / (W - 1)
        v_bl = 1.0 - (yy / (H - 1))

        # Cozy cable-knit weave pattern (vertical braids + horizontal purl stitches)
        cable = 0.5 + 0.5 * np.cos(u_norm * math.pi * 48.0 + 0.9 * np.sin(v_bl * math.pi * 140.0))
        rib = 0.5 + 0.5 * np.cos(u_norm * math.pi * 96.0)
        knit_ao = 0.90 + 0.10 * cable

        diff = np.zeros((H, W, 4), dtype=np.float32)
        diff[:, :, 3] = 255.0
        # Top-Left: Warm cream cable-knit sweater
        cream = np.array([242.0, 234.0, 222.0], dtype=np.float32)
        diff[:, :, :3] = cream[None, None, :] * knit_ao[:, :, None]

        # Top-Right [u >= 0.50, v_bl >= 0.50]: Soft sage-cream pleated lounge skirt with gentle plaid stripes
        skirt_m = (u_norm >= 0.50) & (v_bl >= 0.50)
        sage_skirt = np.array([152.0, 178.0, 168.0], dtype=np.float32)
        plaid_h = np.exp(-0.5 * (((v_bl * 16.0) % 1.0 - 0.5) / 0.08) ** 2)
        plaid_v = np.exp(-0.5 * (((u_norm * 24.0) % 1.0 - 0.5) / 0.07) ** 2)
        plaid_col = np.array([228.0, 226.0, 214.0], dtype=np.float32)
        p_mix = np.clip((plaid_h + plaid_v) * 0.28, 0.0, 0.45) * skirt_m
        diff[skirt_m, :3] = sage_skirt * (1.0 - p_mix[skirt_m, None]) + plaid_col * p_mix[skirt_m, None]

        # Bottom-Left [u < 0.50, v_bl < 0.50]: Oatmeal knit knee socks + ribbed sage collar/cuff trim + wooden buttons
        socks_m = (u_norm < 0.50) & (v_bl < 0.30)
        oatmeal = np.array([228.0, 221.0, 210.0], dtype=np.float32)
        diff[socks_m, :3] = oatmeal * (0.91 + 0.09 * rib[socks_m, None])
        trim_m = (u_norm < 0.45) & (v_bl >= 0.30) & (v_bl < 0.50)
        sage_rib = np.array([128.0, 162.0, 148.0], dtype=np.float32)
        diff[trim_m, :3] = sage_rib * (0.88 + 0.12 * rib[trim_m, None])
        btn_m = (u_norm >= 0.455) & (u_norm <= 0.495) & (v_bl >= 0.31) & (v_bl <= 0.45)
        diff[btn_m, :3] = np.array([164.0, 122.0, 94.0], dtype=np.float32)

        # Bottom-Right [u >= 0.50, v_bl < 0.50]: Cozy indoor fleece slippers (warm cream top + sage cushioned sole)
        slip_m = (u_norm >= 0.50) & (v_bl < 0.50)
        diff[slip_m, :3] = np.array([238.0, 228.0, 214.0], dtype=np.float32)
        sole_m = (u_norm >= 0.50) & (v_bl < 0.14)
        diff[sole_m, :3] = np.array([136.0, 166.0, 154.0], dtype=np.float32)

        shade = np.array(Image.fromarray(np.clip(diff[:, :, :3] * 0.78, 0, 255).astype(np.uint8)).resize((1024, 1024), Image.Resampling.BILINEAR), dtype=np.float32)
        shade[:, :, 0] = np.clip(shade[:, :, 0] * 0.96, 0, 255)
        shade[:, :, 2] = np.clip(shade[:, :, 2] * 1.04, 0, 255)

        # 512x512 knit weave tangent-space normal map
        ny_g, nx_g = np.mgrid[0:512, 0:512].astype(np.float32) / 511.0
        du = np.sin(nx_g * math.pi * 48.0 + 0.9 * np.sin(ny_g * math.pi * 140.0)) * 24.0
        dv = np.cos(ny_g * math.pi * 140.0) * 14.0
        nml = np.zeros((512, 512, 3), dtype=np.float32)
        nml[:, :, 0] = np.clip(128.0 + du, 64, 192)
        nml[:, :, 1] = np.clip(128.0 + dv, 64, 192)
        nml[:, :, 2] = 246.0

        d_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_cozy_knit_2k.png", encode_png(diff, "RGBA"))
        s_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_cozy_knit_shade_1k.png", encode_png(shade, "RGB"))
        n_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_cozy_knit_nml_512.png", encode_png(nml, "RGB"))
        bind_tex_pair("miyuki.outfit_cozy_knit", d_idx, s_idx, n_idx)
        print("  [Wardrobe3.0 Texture] Baked 2K Cozy Knit atlas + knit-weave Normal + 1K ShadeTex")

    # 3. Crystal Idol Stage Dress (`miyuki.outfit_crystal_idol`, 2048x2048)
    if "miyuki.outfit_crystal_idol" in mats_by_name:
        W, H = 2048, 2048
        yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
        u_norm = xx / (W - 1)
        v_bl = 1.0 - (yy / (H - 1))

        diff = np.zeros((H, W, 4), dtype=np.float32)
        diff[:, :, 3] = 255.0

        # Ice-crystal gradient: pearl ice-white top -> glacial cyan -> royal sapphire hem
        grad_t = np.clip((0.96 - v_bl) / 0.44, 0.0, 1.0)
        ice_white = np.array([234.0, 247.0, 255.0], dtype=np.float32)
        cyan_mid = np.array([104.0, 204.0, 248.0], dtype=np.float32)
        sapphire = np.array([42.0, 74.0, 162.0], dtype=np.float32)
        low_t = np.clip((grad_t - 0.45) / 0.55, 0.0, 1.0)
        high_t = np.clip(grad_t / 0.45, 0.0, 1.0)
        grad_col = ice_white * (1.0 - high_t[:, :, None]) + cyan_mid * high_t[:, :, None]
        grad_col = grad_col * (1.0 - low_t[:, :, None]) + sapphire * low_t[:, :, None]
        diff[:, :, :3] = grad_col

        # Crisp silver-white idol piping lines near bodice top & skirt hem
        piping = ((v_bl > 0.93) & (v_bl < 0.96)) | ((v_bl > 0.54) & (v_bl < 0.57))
        diff[piping, :3] = np.array([245.0, 250.0, 255.0], dtype=np.float32)

        # Petticoat white ruffle strip [u >= 0.50, v_bl < 0.25]
        pet_m = (u_norm >= 0.50) & (v_bl < 0.28)
        diff[pet_m, :3] = np.array([244.0, 249.0, 255.0], dtype=np.float32)

        # Idol boots [u < 0.50, v_bl < 0.48]: pearl white shaft + ice-cyan cuff + midnight sole/heel
        boot_m = (u_norm < 0.50) & (v_bl < 0.48)
        diff[boot_m, :3] = np.array([240.0, 247.0, 255.0], dtype=np.float32)
        boot_cuff = (u_norm < 0.50) & (v_bl >= 0.40) & (v_bl < 0.48)
        diff[boot_cuff, :3] = np.array([96.0, 198.0, 245.0], dtype=np.float32)
        boot_sole = (u_norm < 0.50) & (v_bl < 0.16)
        diff[boot_sole, :3] = np.array([32.0, 44.0, 86.0], dtype=np.float32)

        # Subtle sparkle facets across skirt
        sparkle = ((np.sin(u_norm * 90.0) * np.cos(v_bl * 90.0)) > 0.92) & (v_bl >= 0.54)
        diff[sparkle, :3] = np.clip(diff[sparkle, :3] + 45.0, 0, 255)

        shade = np.array(Image.fromarray(np.clip(diff[:, :, :3] * 0.72, 0, 255).astype(np.uint8)).resize((1024, 1024), Image.Resampling.BILINEAR), dtype=np.float32)
        shade[:, :, 2] = np.clip(shade[:, :, 2] * 1.12, 0, 255)

        d_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_crystal_idol_2k.png", encode_png(diff, "RGBA"))
        s_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_crystal_idol_shade_1k.png", encode_png(shade, "RGB"))
        bind_tex_pair("miyuki.outfit_crystal_idol", d_idx, s_idx)
        print("  [Wardrobe3.0 Texture] Baked 2K Crystal Idol atlas + 1K ShadeTex")


def upgrade_mtoon_materials_v2(gltf: dict, matcap_tex_idx: int, outline_mask_tex_idx: int, blush_tex_idx: int) -> int:
    upgraded = 0
    for mat in gltf.get("materials", []):
        mname = (mat.get("name") or "").lower()
        alpha_mode = mat.get("alphaMode", "OPAQUE")
        exts = mat.setdefault("extensions", {})
        mtoon = exts.setdefault("VRMC_materials_mtoon", {"specVersion": "1.0"})
        mtoon["specVersion"] = "1.0"

        if "cheek_blush" in mname:
            mat["alphaMode"] = "BLEND"
            mat.setdefault("pbrMetallicRoughness", {})["baseColorTexture"] = {"index": blush_tex_idx}
            mat["pbrMetallicRoughness"]["baseColorFactor"] = [1.0, 1.0, 1.0, 0.92]
            mtoon["shadeColorFactor"] = [1.0, 0.72, 0.76]
            mtoon["shadingToonyFactor"] = 0.72
            mtoon["outlineWidthMode"] = "none"
            mtoon["outlineWidthFactor"] = 0.0
            mtoon["renderQueueOffsetNumber"] = 1
            upgraded += 1
            continue

        if "eye_highlight" in mname:
            mat["alphaMode"] = "BLEND"
            mtoon["outlineWidthMode"] = "none"
            mtoon["outlineWidthFactor"] = 0.0
            mtoon["shadingToonyFactor"] = 0.0
            mtoon["shadeColorFactor"] = [1.0, 1.0, 1.0]
            mtoon["giEqualizationFactor"] = 1.0
            mtoon["renderQueueOffsetNumber"] = 3
            upgraded += 1
            continue

        if "mouth_interior" in mname:
            mat["alphaMode"] = "OPAQUE"
            mtoon["outlineWidthMode"] = "none"
            mtoon["outlineWidthFactor"] = 0.0
            mtoon["shadingToonyFactor"] = 0.15
            mtoon["shadeColorFactor"] = [0.92, 0.85, 0.88]
            mtoon["giEqualizationFactor"] = 0.95
            upgraded += 1
            continue

        if "brow_lash" in mname or "eyelash" in mname:
            mat["alphaMode"] = "BLEND"
            mat["doubleSided"] = True
            mtoon["outlineWidthMode"] = "none"
            mtoon["outlineWidthFactor"] = 0.0
            mtoon["shadingToonyFactor"] = 0.85
            mtoon["renderQueueOffsetNumber"] = 2 if "brow_lash" in mname else 1
            upgraded += 1
            continue

        if "face_eye" in mname:
            mat["alphaMode"] = "OPAQUE"
            mtoon["outlineWidthMode"] = "none"
            mtoon["outlineWidthFactor"] = 0.0
            mtoon["shadingToonyFactor"] = 0.55
            mtoon["shadeColorFactor"] = [0.88, 0.90, 0.96]
            mtoon["giEqualizationFactor"] = 0.78
            upgraded += 1
            continue

        if alpha_mode == "BLEND" or "sheer" in mname or "highlight" in mname:
            mat["doubleSided"] = True
            mtoon["outlineWidthMode"] = "none"
            mtoon["outlineWidthFactor"] = 0.0
            mtoon["shadingToonyFactor"] = 0.76
            mtoon["shadeColorFactor"] = [0.78, 0.88, 0.96]
            upgraded += 1
            continue

        if "crest_metallic" in mname or "tassel_metallic" in mname or "hairpin_metallic" in mname:
            mat["alphaMode"] = "OPAQUE"
            mtoon["shadingToonyFactor"] = 0.88
            mtoon["shadingShiftFactor"] = -0.05
            mtoon["shadeColorFactor"] = [0.62, 0.68, 0.78]
            mtoon["giEqualizationFactor"] = 0.45
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00045
            mtoon["outlineColorFactor"] = [0.16, 0.14, 0.10] if "tassel" in mname else [0.06, 0.20, 0.28]
            mtoon["parametricRimColorFactor"] = [0.34, 0.48, 0.56]
            mtoon["parametricRimFresnelPowerFactor"] = 3.6
            mtoon["parametricRimLiftFactor"] = 0.04
        elif "face" in mname:
            mat["alphaMode"] = "OPAQUE"
            mtoon["shadingToonyFactor"] = 0.86
            mtoon["shadingShiftFactor"] = -0.06
            mtoon["shadeColorFactor"] = [0.93, 0.74, 0.71]
            mtoon["giEqualizationFactor"] = 0.42
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00075
            mtoon["outlineColorFactor"] = [0.38, 0.19, 0.17]
            mtoon["outlineWidthMultiplyTexture"] = {"index": outline_mask_tex_idx}
            mtoon["parametricRimColorFactor"] = [0.18, 0.25, 0.34]
            mtoon["parametricRimFresnelPowerFactor"] = 4.8
            mtoon["parametricRimLiftFactor"] = 0.025
        elif "body_nails" in mname:
            mat["alphaMode"] = "OPAQUE"
            mtoon["shadingToonyFactor"] = 0.82
            mtoon["shadingShiftFactor"] = -0.04
            mtoon["shadeColorFactor"] = [0.92, 0.76, 0.76]
            mtoon["giEqualizationFactor"] = 0.45
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00032
            mtoon["outlineColorFactor"] = [0.42, 0.24, 0.24]
            mtoon["parametricRimColorFactor"] = [0.28, 0.24, 0.28]
            mtoon["parametricRimFresnelPowerFactor"] = 3.6
            mtoon["parametricRimLiftFactor"] = 0.04
        elif "skin" in mname or "body" in mname:
            mtoon["shadingToonyFactor"] = 0.86
            mtoon["shadingShiftFactor"] = -0.06
            mtoon["shadeColorFactor"] = [0.92, 0.73, 0.70]
            mtoon["giEqualizationFactor"] = 0.42
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00085
            mtoon["outlineColorFactor"] = [0.38, 0.19, 0.17]
            mtoon["parametricRimColorFactor"] = [0.18, 0.25, 0.34]
            mtoon["parametricRimFresnelPowerFactor"] = 4.8
            mtoon["parametricRimLiftFactor"] = 0.02
        elif "boot" in mname or "shoe" in mname:
            mtoon["shadingToonyFactor"] = 0.88
            mtoon["shadingShiftFactor"] = -0.05
            # _ShadeTex is already darkened 0.62..0.82x vs base albedo; keep shadeColorFactor high so shadows never double-crush to flat black!
            mtoon["shadeColorFactor"] = [0.68, 0.72, 0.86]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.0010
            mtoon["outlineColorFactor"] = [0.04, 0.05, 0.09]
            mtoon.pop("matcapTexture", None)
            mtoon["matcapFactor"] = [0.0, 0.0, 0.0]
            mtoon["parametricRimColorFactor"] = [0.24, 0.34, 0.50]
            mtoon["parametricRimFresnelPowerFactor"] = 4.6
            mtoon["parametricRimLiftFactor"] = 0.025
        elif "outfit_cozy_knit" in mname:
            mat["doubleSided"] = True
            mtoon["shadingToonyFactor"] = 0.84
            mtoon["shadingShiftFactor"] = -0.04
            mtoon["shadeColorFactor"] = [0.80, 0.78, 0.76]
            mtoon["giEqualizationFactor"] = 0.44
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00085
            mtoon["outlineColorFactor"] = [0.24, 0.22, 0.20]
            mtoon["parametricRimColorFactor"] = [0.28, 0.34, 0.30]
            mtoon["parametricRimFresnelPowerFactor"] = 4.6
            mtoon["parametricRimLiftFactor"] = 0.03
        elif "outfit_crystal_idol" in mname:
            mat["doubleSided"] = True
            mtoon["shadingToonyFactor"] = 0.88
            mtoon["shadingShiftFactor"] = -0.05
            mtoon["shadeColorFactor"] = [0.58, 0.76, 0.96]
            mtoon["giEqualizationFactor"] = 0.38
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00085
            mtoon["outlineColorFactor"] = [0.08, 0.16, 0.34]
            mtoon["parametricRimColorFactor"] = [0.36, 0.78, 0.98]
            mtoon["parametricRimFresnelPowerFactor"] = 3.8
            mtoon["parametricRimLiftFactor"] = 0.04
        elif "crystal_brooch" in mname or "headphones_emblem" in mname:
            mat["alphaMode"] = "OPAQUE"
            mat["emissiveFactor"] = [0.22, 0.78, 0.98]
            mtoon["shadingToonyFactor"] = 0.85
            mtoon["shadeColorFactor"] = [0.40, 0.82, 0.98]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00045
            mtoon["outlineColorFactor"] = [0.06, 0.28, 0.42]
            mtoon["parametricRimColorFactor"] = [0.45, 0.90, 1.0]
            mtoon["parametricRimFresnelPowerFactor"] = 3.2
            mtoon["parametricRimLiftFactor"] = 0.05
        elif "glasses_frame" in mname or "headphones_body" in mname:
            mat["alphaMode"] = "OPAQUE"
            mtoon["shadingToonyFactor"] = 0.88
            mtoon["shadeColorFactor"] = [0.54, 0.60, 0.72]
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00050
            mtoon["outlineColorFactor"] = [0.10, 0.14, 0.22]
            mtoon["parametricRimColorFactor"] = [0.32, 0.42, 0.56]
            mtoon["parametricRimFresnelPowerFactor"] = 3.6
            mtoon["parametricRimLiftFactor"] = 0.04
        elif "hair" in mname:
            mat["doubleSided"] = True
            mtoon["shadingToonyFactor"] = 0.85
            mtoon["shadingShiftFactor"] = -0.04
            mtoon["shadeColorFactor"] = [0.24, 0.28, 0.45]
            mtoon["giEqualizationFactor"] = 0.35
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00050
            mtoon["outlineColorFactor"] = [0.04, 0.05, 0.14]
            mtoon["matcapFactor"] = [0.20, 0.26, 0.44]
            mtoon["matcapTexture"] = {"index": matcap_tex_idx}
            mtoon["parametricRimColorFactor"] = [0.16, 0.30, 0.50]
            mtoon["parametricRimFresnelPowerFactor"] = 4.5
            mtoon["parametricRimLiftFactor"] = 0.03
        else:
            mtoon["shadingToonyFactor"] = 0.88
            mtoon["shadingShiftFactor"] = -0.05
            mtoon["shadeColorFactor"] = [0.70, 0.80, 0.88]
            mtoon["giEqualizationFactor"] = 0.40
            mtoon["outlineWidthMode"] = "worldCoordinates"
            mtoon["outlineWidthFactor"] = 0.00095
            mtoon["outlineColorFactor"] = [0.08, 0.20, 0.22]
            mtoon["parametricRimColorFactor"] = [0.18, 0.38, 0.36]
            mtoon["parametricRimFresnelPowerFactor"] = 4.6
            mtoon["parametricRimLiftFactor"] = 0.03

        upgraded += 1
    return upgraded


def register_custom_vrm_expressions(gltf: dict) -> None:
    """Binds all Character 2.0 micro-expressions, seated drape morphs, and body morphs in VRMC_vrm."""
    mesh_to_node = {}
    for n_idx, node in enumerate(gltf.get("nodes", [])):
        if isinstance(node.get("mesh"), int):
            mesh_to_node[node["mesh"]] = n_idx

    vrm_ext = gltf.setdefault("extensions", {}).setdefault("VRMC_vrm", {})
    custom_exprs = vrm_ext.setdefault("expressions", {}).setdefault("custom", {})

    for expr_name in CUSTOM_EXPRESSION_NAMES:
        binds = []
        for m_idx, mesh in enumerate(gltf.get("meshes", [])):
            n_idx = mesh_to_node.get(m_idx)
            if n_idx is None:
                continue
            t_names = mesh.get("extras", {}).get("targetNames", [])
            if expr_name in t_names:
                binds.append({"node": n_idx, "index": t_names.index(expr_name), "weight": 1.0})
        if binds:
            custom_exprs[expr_name] = {
                "isBinary": False,
                "overrideBlink": "none",
                "overrideLookAt": "none",
                "overrideMouth": "none",
                "morphTargetBinds": binds,
            }
            print(f"  [Expr] Registered custom VRM1 expression '{expr_name}' ({len(binds)} mesh bind(s))")


def ensure_seated_chair_desk_colliders(gltf: dict) -> None:
    """Adds hip, chair-back/seat, and desk-edge VRMC_springBone colliders for seated draping."""
    vrm = gltf.get("extensions", {}).get("VRMC_vrm", {})
    sb = gltf.get("extensions", {}).get("VRMC_springBone")
    if not sb:
        return

    human_bones = vrm.get("humanoid", {}).get("humanBones", {})
    hips_node = human_bones.get("hips", {}).get("node")
    spine_node = human_bones.get("spine", {}).get("node")
    colliders = sb.setdefault("colliders", [])
    cgroups = sb.setdefault("colliderGroups", [])

    def find_or_add_sphere(node_idx, offset, radius, name):
        for idx, c in enumerate(colliders):
            sp = c.get("shape", {}).get("sphere")
            if c.get("node") == node_idx and sp and abs(sp.get("radius", 0) - radius) < 0.01:
                off = sp.get("offset", [0, 0, 0])
                if sum((off[k] - offset[k]) ** 2 for k in range(3)) < 0.002:
                    return idx
        idx = len(colliders)
        colliders.append({"node": node_idx, "shape": {"sphere": {"offset": offset, "radius": radius}}})
        cg_idx = len(cgroups)
        cgroups.append({"name": name, "colliders": [idx]})
        return cg_idx

    extra_cgroups = []
    if hips_node is not None:
        # Hip collider
        extra_cgroups.append(("hip", find_or_add_sphere(hips_node, [0.0, 0.0, 0.0], 0.135, "CG_MiyukiHips")))
        # Chair backrest & seat clearance
        extra_cgroups.append(("chair", find_or_add_sphere(hips_node, [0.0, 0.02, -0.15], 0.17, "CG_ChairBack")))
        extra_cgroups.append(("chair", find_or_add_sphere(hips_node, [0.0, -0.10, 0.03], 0.18, "CG_ChairSeat")))
    if spine_node is not None:
        # Desk edge front clearance
        extra_cgroups.append(("desk", find_or_add_sphere(spine_node, [0.0, 0.06, 0.24], 0.15, "CG_DeskEdge")))

    for sp in sb.get("springs", []):
        sname = (sp.get("name") or "").lower()
        scgs = sp.setdefault("colliderGroups", [])
        for kind, cg_idx in extra_cgroups:
            if kind == "hip" and ("skirt" in sname or "back" in sname or "tie" in sname or "idolrib" in sname):
                if cg_idx not in scgs:
                    scgs.append(cg_idx)
            elif kind == "chair" and ("skirt" in sname or "back" in sname or "idolrib" in sname):
                if cg_idx not in scgs:
                    scgs.append(cg_idx)
            elif kind == "desk" and ("tie" in sname or "skirt_f" in sname):
                if cg_idx not in scgs:
                    scgs.append(cg_idx)

    print(f"[Char2.0] Verified VRMC_springBone: {len(sb.get('springs', []))} chains, {len(colliders)} colliders, {len(cgroups)} groups")


def verify_vrm_integrity(path: str) -> None:
    gltf, bin_data = load_glb(path)
    assert gltf["buffers"][0]["byteLength"] == len(bin_data), "Buffer byteLength mismatch"

    vrm = gltf["extensions"]["VRMC_vrm"]
    presets = vrm["expressions"]["preset"]
    custom = vrm["expressions"]["custom"]
    for p in REQUIRED_PRESETS:
        assert p in presets, f"Missing preset expression: {p}"
    for c in CUSTOM_EXPRESSION_NAMES:
        assert c in custom, f"Missing custom expression: {c}"

    mat_names = {m.get("name", "") for m in gltf.get("materials", [])}
    for req_mat in (
        "miyuki.hair_main",
        "miyuki.hair_bangs",
        "miyuki.face_brow_lash",
        "miyuki.eye_highlight",
        "miyuki.mouth_interior",
        "miyuki.face_eye",
        "miyuki.body_skin",
        "miyuki.body_nails",
        "miyuki.cheek_blush",
        "miyuki.boots_leather",
        "miyuki.crest_metallic",
        "miyuki.tassel_metallic",
    ):
        assert req_mat in mat_names, f"Missing Character 2.0 material: {req_mat}"

    mesh_names = {m.get("name", "") for m in gltf.get("meshes", [])}
    if "Miyuki_Outfit_DressShirt" in mesh_names:
        for req_wardrobe_mesh in (
            "Miyuki_Boots_Honor",
            "Body_Skin_Calves",
            "Body_Skin_KnitThighs",
            "Body_Skin_IdolLimbs",
            "Miyuki_Outfit_DressShirt",
            "Miyuki_Outfit_CozyKnit",
            "Miyuki_Outfit_CrystalIdol",
            "Miyuki_Acc_Glasses",
            "Miyuki_Acc_Headphones",
        ):
            assert req_wardrobe_mesh in mesh_names, f"Missing Wardrobe 3.0 mesh: {req_wardrobe_mesh}"

    img_names = {im.get("name", "") for im in gltf.get("images", [])}
    assert "miyuki_body_hands_2k.png" in img_names, "Missing dedicated 2K body/hands atlas"
    assert "miyuki_body_hands_shade_1k.png" in img_names, "Missing 1K body/hands shade texture"

    for mesh in gltf.get("meshes", []):
        for prim in mesh.get("primitives", []):
            attrs = prim.get("attributes", {})
            assert "TANGENT" in attrs, f"Missing TANGENT on {mesh.get('name')}"
            assert "COLOR_0" in attrs, f"Missing COLOR_0 outline normals on {mesh.get('name')}"

    sb = gltf["extensions"]["VRMC_springBone"]
    spring_names = {s.get("name", "") for s in sb.get("springs", [])}
    for req_sp in ("HairWisp_L", "HairWisp_R", "HairAhoge"):
        assert req_sp in spring_names, f"Missing SpringBone chain: {req_sp}"
    if "Miyuki_Outfit_CrystalIdol" in mesh_names:
        for req_idol_sp in ("IdolRibbon_L", "IdolRibbon_R", "IdolSkirt_F", "IdolSkirt_B"):
            assert req_idol_sp in spring_names, f"Missing Crystal Idol SpringBone chain: {req_idol_sp}"

    # Verify zero unweighted / neutral_bone vertices in sculpted Wardrobe 3.0 meshes
    skins_by_mesh = {n["mesh"]: n.get("skin") for n in gltf.get("nodes", []) if "mesh" in n}
    for mi, mesh in enumerate(gltf.get("meshes", [])):
        mname = mesh.get("name", "")
        if not (mname.startswith("Miyuki_Outfit_") or mname.startswith("Body_Skin_") or mname.startswith("Miyuki_Acc_")):
            continue
        si = skins_by_mesh.get(mi)
        if si is None:
            continue
        jnodes = gltf["skins"][si]["joints"]
        neutral_cols = {k for k, ni in enumerate(jnodes) if "neutral" in gltf["nodes"][ni].get("name", "").lower()}
        if not neutral_cols:
            continue
        for prim in mesh.get("primitives", []):
            attrs = prim.get("attributes", {})
            if "JOINTS_0" not in attrs or "WEIGHTS_0" not in attrs:
                continue
            jnt = read_accessor_array(gltf, bin_data, attrs["JOINTS_0"])
            wgt = read_accessor_array(gltf, bin_data, attrs["WEIGHTS_0"])
            for c in range(4):
                mask = np.isin(jnt[:, c], list(neutral_cols)) & (wgt[:, c] > 0.001)
                assert not mask.any(), f"Found {int(mask.sum())} neutral_bone vertices in {mname}"

    print(f"ALL CHARACTER 2.0 + WARDROBE 3.0 VRM INTEGRITY CHECKS PASSED ({os.path.getsize(path) / (1024*1024):.2f} MB)")


def _process_single_baked_part(
    maps: dict,
    delight_k: float,
    target_w: int,
    target_h: int,
    outfit_style: str = "",
    part_name: str = "",
) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """
    Loads one Cycles-baked part (Albedo/AO/Normal/Roughness/Metallic), cleans UV gutters,
    applies MToon de-lighting + style color calibration, and returns (delit_rgb[0..1], nml_rgb[0..255], specmask_rgb[0..255], ao_clean[0..1]).
    """
    alb_path = maps.get("albedo_raw")
    ao_path = maps.get("ao")
    nml_path = maps.get("normal")
    rgh_path = maps.get("roughness")
    met_path = maps.get("metallic")

    alb = np.array(Image.open(alb_path).convert("RGB").resize((target_w, target_h), Image.Resampling.LANCZOS), dtype=np.float32) / 255.0
    if ao_path and os.path.exists(ao_path):
        ao = np.array(Image.open(ao_path).convert("L").resize((target_w, target_h), Image.Resampling.BILINEAR), dtype=np.float32) / 255.0
    else:
        ao = np.ones((target_h, target_w), dtype=np.float32)

    lum_raw = 0.299 * alb[:, :, 0] + 0.587 * alb[:, :, 1] + 0.114 * alb[:, :, 2]
    valid_px = (lum_raw > 0.015) | (ao > 0.02)
    gutter_px = ~valid_px
    if np.any(valid_px):
        med_rgb = np.median(alb[valid_px], axis=0)
        med_ao = float(np.median(ao[valid_px]))
    else:
        med_rgb = np.array([0.80, 0.82, 0.86], dtype=np.float32)
        med_ao = 0.90
    alb_clean = alb.copy()
    ao_clean = ao.copy()
    if np.any(gutter_px):
        alb_clean[gutter_px] = med_rgb
        ao_clean[gutter_px] = max(0.85, med_ao)

    # Clean local AO floor so hollow boots/garments NEVER crush _SpecMaskMap.B or albedo to pitch black!
    ao_raw_clean = ao_clean.copy()
    ao_clean = np.clip(0.58 + 0.42 * ao_raw_clean, 0.58, 1.0).astype(np.float32)

    # MToon De-Lighting: divide out crushed baked Cycles AO shadows gently while preserving hue & crisp contrast
    ao_safe = np.clip(ao_clean, 0.62, 1.0)
    delit = alb_clean / np.power(ao_safe[:, :, None], delight_k * 0.45)
    lum = 0.299 * delit[:, :, 0] + 0.587 * delit[:, :, 1] + 0.114 * delit[:, :, 2]
    median_lum = float(np.median(lum[valid_px])) if np.any(valid_px) else 0.55

    if outfit_style == "crystal_idol" and part_name == "dress":
        # Protect luminous HSR royal-sapphire indigo tones so navy bodice/skirt never crush to flat black on Holo-Stage!
        gain = min(1.24, max(1.02, 0.64 / max(0.24, median_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k), 0.0, 1.0)
        dark_navy = (lum < 0.24) & valid_px
        if np.any(dark_navy):
            lift = np.clip((0.24 - lum) / 0.24, 0.0, 1.0)
            delit[:, :, 0] = np.clip(delit[:, :, 0] + lift * 0.045, 0.0, 1.0)
            delit[:, :, 1] = np.clip(delit[:, :, 1] + lift * 0.085, 0.0, 1.0)
            delit[:, :, 2] = np.clip(delit[:, :, 2] + lift * 0.220, 0.0, 1.0)
        # Keep crisp white petticoat ruffles sparkling bright pearl-white
        white_ruffle = (delit[:, :, 0] > 0.58) & (delit[:, :, 1] > 0.58) & (delit[:, :, 2] > 0.60) & (np.max(delit, axis=2) - np.min(delit, axis=2) < 0.16)
        delit[white_ruffle] = np.clip(delit[white_ruffle] * 1.06 + 0.04, 0.0, 1.0)
    elif outfit_style == "crystal_idol" and part_name == "boots":
        # Crisp pearl-white anime idol boots with vivid pastel ice-blue cuff trim & silver-sapphire snowflake clasp!
        gain = min(1.16, max(0.98, 0.80 / max(0.35, median_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k * 0.65), 0.0, 1.0)
        # Gently boost pastel ice-blue cuff trim & snowflake clasp contrast so boot details read cleanly from stage distance
        blue_diff = delit[:, :, 2] - delit[:, :, 0]
        is_ice_trim = (blue_diff > 0.045) & (lum > 0.25) & valid_px
        if np.any(is_ice_trim):
            delit[is_ice_trim, 0] = np.clip(delit[is_ice_trim, 0] * 0.82, 0.0, 1.0)
            delit[is_ice_trim, 1] = np.clip(delit[is_ice_trim, 1] * 0.96 + 0.03, 0.0, 1.0)
            delit[is_ice_trim, 2] = np.clip(delit[is_ice_trim, 2] * 1.10 + 0.06, 0.0, 1.0)
        # Keep pearl-white boot shaft luminous and clean
        is_white_shaft = (lum > 0.58) & (~is_ice_trim) & valid_px
        if np.any(is_white_shaft):
            pearl_lift = np.array([0.96, 0.97, 0.99], dtype=np.float32)
            delit[is_white_shaft] = np.clip(delit[is_white_shaft] * 0.78 + pearl_lift * 0.22, 0.0, 1.0)
    elif outfit_style == "cozy_knit" and part_name == "cardigan":
        # Initial gentle de-light; exact 3D-masked wool/collar/button/skirt harmonization runs right after compositing!
        gain = min(1.22, max(1.02, 0.78 / max(0.35, median_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k), 0.0, 1.0)
    elif outfit_style == "cozy_knit" and part_name == "slippers":
        # Harmonize seed_82679's harsh orange-brown open-toe footbed/trim into warm cream-oatmeal plush fleece + muted sage-charcoal sole!
        gain = min(1.18, max(1.00, 0.80 / max(0.35, median_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k * 0.6), 0.0, 1.0)
        sl_lum = 0.299 * delit[:, :, 0] + 0.587 * delit[:, :, 1] + 0.114 * delit[:, :, 2]
        # Dark sole bottom (lum < 0.28) -> soft muted sage-charcoal sole matching CozyKnit palette
        is_sole = (sl_lum < 0.28) & valid_px
        # Warm orange/brown leather/wood footbed (R - B > 0.12 and lum >= 0.28) -> cozy warm oatmeal fleece!
        is_tan_footbed = (delit[:, :, 0] - delit[:, :, 2] > 0.11) & (~is_sole) & valid_px
        is_plush_upper = valid_px & (~is_sole) & (~is_tan_footbed)
        if np.any(is_sole):
            sole_tgt = np.array([0.34, 0.42, 0.39], dtype=np.float32)
            delit[is_sole] = np.clip(delit[is_sole] * 0.25 + sole_tgt * 0.75, 0.0, 1.0)
        if np.any(is_tan_footbed):
            oat_tgt = np.array([0.87, 0.82, 0.75], dtype=np.float32)
            rel_l = np.clip(0.86 + 0.22 * (sl_lum[is_tan_footbed] - 0.42) / 0.35, 0.78, 1.04)
            delit[is_tan_footbed] = np.clip(oat_tgt[None, :] * rel_l[:, None], 0.0, 1.0)
        if np.any(is_plush_upper):
            plush_tgt = np.array([0.945, 0.910, 0.845], dtype=np.float32)
            delit[is_plush_upper] = np.clip(delit[is_plush_upper] * 0.45 + plush_tgt * 0.55, 0.0, 1.0)
        if np.any(gutter_px):
            delit[gutter_px] = np.array([0.92, 0.88, 0.82], dtype=np.float32)
    elif outfit_style == "honor_boots":
        # Rich readable HSR/ZZZ dark charcoal-navy academy leather (visible creases & welt in Unity Linear!) + crisp silver buckle/zipper
        gain = min(1.42, max(1.08, 0.50 / max(0.10, median_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k * 0.78), 0.0, 1.0)
        b_lum = 0.299 * delit[:, :, 0] + 0.587 * delit[:, :, 1] + 0.114 * delit[:, :, 2]
        sat = np.max(delit, axis=2) - np.min(delit, axis=2)
        # Bright metallic silver buckle / zipper teeth / eyelets (high luminance, low saturation)
        is_silver_hw = (b_lum > 0.34) & (sat < 0.22) & valid_px
        # Warm brown/taupe inner collar lining islands (catch ALL warm R>B or R>G patches!)
        is_tan_lining = ((delit[:, :, 0] > delit[:, :, 2] + 0.003) | (delit[:, :, 0] > delit[:, :, 1] + 0.006)) & valid_px & (~is_silver_hw)
        is_leather = valid_px & (~is_silver_hw) & (~is_tan_lining)
        if np.any(is_leather):
            # Calibrate leather to readable midnight charcoal-navy sRGB [0.13..0.40] (never crushed flat #000000!)
            obs_tgt = np.array([0.195, 0.215, 0.278], dtype=np.float32)
            rel = np.clip(0.78 + 1.30 * b_lum[is_leather], 0.78, 1.48)
            delit[is_leather] = np.clip(delit[is_leather] * 0.24 + (obs_tgt[None, :] * rel[:, None]) * 0.76, 0.135, 0.44)
        if np.any(is_tan_lining):
            lin_tgt = np.array([0.155, 0.172, 0.225], dtype=np.float32)
            delit[is_tan_lining] = np.clip(delit[is_tan_lining] * 0.08 + lin_tgt * 0.92, 0.0, 1.0)
        if np.any(is_silver_hw):
            silv_tgt = np.array([0.84, 0.89, 0.96], dtype=np.float32)
            delit[is_silver_hw] = np.clip(delit[is_silver_hw] * 0.36 + silv_tgt * 0.64, 0.0, 1.0)
        if np.any(gutter_px):
            delit[gutter_px] = np.array([0.165, 0.182, 0.238], dtype=np.float32)
    else:
        gain = min(1.22, max(0.96, 0.78 / max(0.32, median_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k), 0.0, 1.0)

    # Blend 10% crisp local Cycles AO back into micro-creases so sculpted braids, pleats & folds pop cleanly
    delit = np.clip(delit * (0.90 + 0.10 * ao_clean[:, :, None]), 0.0, 1.0)
    lum = 0.299 * delit[:, :, 0] + 0.587 * delit[:, :, 1] + 0.114 * delit[:, :, 2]

    # Tangent-Space Normal Map with strict ray-miss/backface sanitization (ZERO inverted Z/rainbow artifacts!)
    if nml_path and os.path.exists(nml_path):
        nml_f = (np.array(Image.open(nml_path).convert("RGB").resize((target_w, target_h), Image.Resampling.BILINEAR), dtype=np.float32) / 127.5) - 1.0
        # Any pixel with nz < 0.48 or gutter is a ray-miss / cross-wall backface hit -> smoothly replace with flat [0, 0, 1]
        nml_bad = (nml_f[:, :, 2] < 0.48) | gutter_px
        nml_f[nml_bad] = np.array([0.0, 0.0, 1.0], dtype=np.float32)
        # Soften noisy micro-spikes slightly for silky HSR/ZZZ cel-shaded folds
        nml_f[:, :, 0] = np.clip(nml_f[:, :, 0] * 0.82, -0.68, 0.68)
        nml_f[:, :, 1] = np.clip(nml_f[:, :, 1] * 0.82, -0.68, 0.68)
        nml_f[:, :, 2] = np.sqrt(np.clip(1.0 - nml_f[:, :, 0] ** 2 - nml_f[:, :, 1] ** 2, 0.25, 1.0))
        nlen = np.sqrt(np.maximum(1e-6, np.sum(nml_f * nml_f, axis=2, keepdims=True)))
        nml_f /= nlen
        nml = np.clip(nml_f * 127.5 + 128.0, 0, 255).astype(np.uint8)
    else:
        nml = np.full((target_h, target_w, 3), [128, 128, 255], dtype=np.uint8)

    # ZZZ _SpecMaskMap (R=Metallic, G=Gloss=1-Roughness, B=Crease AO)
    if met_path and os.path.exists(met_path):
        met = np.array(Image.open(met_path).convert("L").resize((target_w, target_h), Image.Resampling.BILINEAR), dtype=np.float32) / 255.0
    else:
        met = np.zeros((target_h, target_w), dtype=np.float32)
    if rgh_path and os.path.exists(rgh_path):
        rgh = np.array(Image.open(rgh_path).convert("L").resize((target_w, target_h), Image.Resampling.BILINEAR), dtype=np.float32) / 255.0
        gloss = np.clip(1.0 - rgh, 0.14, 0.90)
    else:
        gloss = np.full((target_h, target_w), 0.42, dtype=np.float32)

    if outfit_style == "crystal_idol":
        if part_name == "dress":
            # Crisp gold piping & clasps -> sharp ZZZ metallic!
            # Royal sapphire velvet bodice & pearl-white ruffles -> pure matte/silky cel cloth (ZERO clearcoat glare!)
            is_gold = (delit[:, :, 0] > 0.48) & (delit[:, :, 1] > 0.34) & (delit[:, :, 0] > delit[:, :, 2] * 1.38)
            met = np.where(is_gold, 0.88, 0.00).astype(np.float32)
            gloss = np.where(is_gold, 0.86, 0.015).astype(np.float32)
        else:
            # Idol boots: sleek pearl-white anime leather + metallic silver snowflake clasp & pastel ice-blue cuff trim!
            is_trim = ((delit[:, :, 2] - delit[:, :, 0]) > 0.045) | ((lum < 0.55) & (lum > 0.22))
            met = np.where(is_trim, 0.66, 0.08).astype(np.float32)
            gloss = np.where(is_trim, 0.80, 0.45).astype(np.float32)
    elif outfit_style == "cozy_knit":
        if part_name == "cardigan":
            is_green_skirt = (delit[:, :, 1] > delit[:, :, 0] * 1.10) & (delit[:, :, 1] > 0.14)
            is_button = (lum < 0.26) & (~is_green_skirt)
            met = np.where(is_button, 0.12, 0.02).astype(np.float32)
            gloss = np.where(is_button, 0.56, np.where(is_green_skirt, 0.26, 0.14)).astype(np.float32)
        else:
            # Plush cream fleece slippers: soft matte fleece upper, semi-matte muted sage sole
            met = np.full((target_h, target_w), 0.02, dtype=np.float32)
            gloss = np.where(lum < 0.48, 0.28, 0.14).astype(np.float32)
    elif outfit_style == "honor_boots":
        # ZZZ sharp hardware metallic on silver buckle/zipper vs satin polished academy leather vs matte rubber welt sole
        sat = np.max(delit, axis=2) - np.min(delit, axis=2)
        is_hw = (lum > 0.36) & (sat < 0.22) & valid_px
        is_sole_dark = (lum < 0.075) & (~is_hw) & valid_px
        met = np.where(is_hw, 0.90, np.where(is_sole_dark, 0.02, 0.08)).astype(np.float32)
        gloss = np.where(is_hw, 0.88, np.where(is_sole_dark, 0.22, 0.54)).astype(np.float32)

    if np.any(gutter_px):
        met[gutter_px] = float(np.median(met[valid_px])) if np.any(valid_px) else 0.06
        gloss[gutter_px] = float(np.median(gloss[valid_px])) if np.any(valid_px) else 0.24

    spec = np.stack([
        np.clip(met * 255.0, 0, 255),
        np.clip(gloss * 255.0, 0, 255),
        np.clip(ao_clean * 255.0, 0, 255),
    ], axis=2).astype(np.uint8)
    return delit, nml, spec, ao_clean


def _paste_with_margin_pad(canvas: np.ndarray, patch: np.ndarray, x0: int, y0: int, pad: int = 10) -> None:
    """Pastes `patch` into `canvas[y0:y0+ph, x0:x0+pw]` and replicates edge pixels `pad` px outward to prevent mipmap bleed."""
    H, W = canvas.shape[:2]
    ph, pw = patch.shape[:2]
    x1, y1 = min(W, x0 + pw), min(H, y0 + ph)
    canvas[y0:y1, x0:x1] = patch[: y1 - y0, : x1 - x0]
    # Horizontal & vertical edge extrusion
    lx0 = max(0, x0 - pad)
    rx1 = min(W, x1 + pad)
    ty0 = max(0, y0 - pad)
    by1 = min(H, y1 + pad)
    if x0 > lx0:
        canvas[y0:y1, lx0:x0] = canvas[y0:y1, x0 : x0 + 1]
    if rx1 > x1:
        canvas[y0:y1, x1:rx1] = canvas[y0:y1, x1 - 1 : x1]
    if y0 > ty0:
        canvas[ty0:y0, lx0:rx1] = canvas[y0 : y0 + 1, lx0:rx1]
    if by1 > y1:
        canvas[y1:by1, lx0:rx1] = canvas[y1 - 1 : y1, lx0:rx1]


def embed_aaa_stage2_baked_textures(gltf: dict, bin_data: bytearray, aaa_bakes_dir: str) -> None:
    """
    Loads Cycles-baked 1K/2K Albedo/AO/Normal/Roughness/Metallic maps from Stage 2,
    applies MToon de-lighting (neutralizing baked directional shadows so Unity cel-shading owns lighting),
    composites multi-part Round 2 2048x2048 outfit atlases (`miyuki_crystal_idol_*`, `miyuki_cozy_knit_*`),
    embeds Albedo + ShadeTex + Normal into the VRM materials, and writes ZZZ _SpecMaskMap PNGs
    (R=Metallic, G=Gloss, B=AO) into <aaa_bakes_dir>/specmasks/ for Unity Desktop & Studio sync.
    """
    manifest_path = os.path.join(aaa_bakes_dir, "bake_manifest.json")
    if not os.path.exists(manifest_path):
        print(f"  [AAA Bakes] No bake_manifest.json found in {aaa_bakes_dir}; skipping")
        return

    with open(manifest_path, "r", encoding="utf-8") as f:
        bake_manifest = json.load(f)

    mats_by_name = {(m.get("name") or "").lower(): m for m in gltf.get("materials", [])}
    specmask_dir = os.path.join(aaa_bakes_dir, "specmasks")
    os.makedirs(specmask_dir, exist_ok=True)

    for aid, entry in bake_manifest.items():
        mat_name = (entry.get("material") or "").lower()
        mat = mats_by_name.get(mat_name)
        if mat is None:
            print(f"  [AAA Bakes] Material '{mat_name}' not found for '{aid}'; skipping")
            continue

        delight_k = float(entry.get("delight_strength", 0.60))

        # --- Multi-Part Unified 2048x2048 Outfit Atlas (Round 2 CrystalIdol & CozyKnit) ---
        if entry.get("mode") == "unified_2k_outfit":
            W, H = 2048, 2048
            outfit_style = entry.get("outfit_style", "")
            prefix = entry.get("texture_prefix", f"aaa_{aid}")
            normal_scale = float(entry.get("normal_scale", 0.56))

            bg_col = [0.92, 0.89, 0.84] if outfit_style == "cozy_knit" else [0.16, 0.24, 0.46]
            alb_atlas = np.full((H, W, 3), bg_col, dtype=np.float32)
            nml_atlas = np.full((H, W, 3), [128, 128, 255], dtype=np.uint8)
            spec_atlas = np.full((H, W, 3), [15, 65, 235], dtype=np.uint8)

            # 1. Composite Cycles-baked high-to-low parts into exact Blender-UV -> PIL pixel boxes
            for part in entry.get("parts", []):
                u0, v0, u1, v1 = part["uv_box"]
                px0, px1 = int(round(u0 * W)), int(round(u1 * W))
                py0, py1 = int(round((1.0 - v1) * H)), int(round((1.0 - v0) * H))
                pw, ph = max(8, px1 - px0), max(8, py1 - py0)
                p_alb, p_nml, p_spec, _ = _process_single_baked_part(
                    part["maps"], delight_k, pw, ph, outfit_style=outfit_style, part_name=part["name"]
                )
                _paste_with_margin_pad(alb_atlas, p_alb, px0, py0, pad=12)
                _paste_with_margin_pad(nml_atlas, p_nml, px0, py0, pad=12)
                _paste_with_margin_pad(spec_atlas, p_spec, px0, py0, pad=12)

            # 1B. 3D-Aware Region Harmonization for CozyKnit (eliminates collar smudge, front-hem green bleed, white skirt streaks & dark slipper toe-puddle!)
            if outfit_style == "cozy_knit":
                knit_mesh = next((m for m in gltf.get("meshes", []) if (m.get("name") or "").lower() == "miyuki_outfit_cozyknit"), None)
                if knit_mesh is not None and knit_mesh.get("primitives"):
                    kp = knit_mesh["primitives"][0]
                    kpos = read_accessor_array(gltf, bin_data, kp["attributes"]["POSITION"])
                    kuv = read_accessor_array(gltf, bin_data, kp["attributes"]["TEXCOORD_0"])
                    ktris = get_prim_triangles(gltf, bin_data, kp, len(kpos))
                    kcen = kpos[ktris].mean(axis=1)
                    # Restrict to cardigan+skirt UV quadrant (u < 0.66, v_gl < 0.66 -> v_bl > 0.34)
                    kuv_c = kuv[ktris].mean(axis=1)
                    in_card_tile = (kuv_c[:, 0] < 0.665) & (kuv_c[:, 1] < 0.665)
                    # Exact glTF Y-up coordinates: y=height, x=left-right, z=front(+)/back(-)
                    # Protect 100% of upper/mid cardigan & button UV islands (y >= 0.785) from ANY skirt dilation bleed!
                    w_upper_wool_tri = ((kcen[:, 1] >= 0.785) & in_card_tile).astype(np.float32)
                    skirt_ceil = np.where(kcen[:, 2] > 0.02, 0.770, 0.790)
                    w_skirt_tri = ((kcen[:, 1] < skirt_ceil) & in_card_tile).astype(np.float32)
                    # Deep skirt zone (y < 0.742 everywhere -> ZERO brown-cream bleed on front pleats & ZERO white specks on back pleats!)
                    w_skirt_deep_tri = ((kcen[:, 1] < 0.742) & in_card_tile).astype(np.float32)
                    w_btn_tri = (
                        in_card_tile
                        & (kcen[:, 1] >= 0.742) & (kcen[:, 1] <= 1.185)
                        & (np.abs(kcen[:, 0]) < 0.036)
                        & (kcen[:, 2] > 0.030)
                    ).astype(np.float32)
                    mask_upper_wool = _rasterize_mesh_weights(kpos, kuv, ktris, w_upper_wool_tri, W, H, blur_r=2.0)
                    mask_skirt = _rasterize_mesh_weights(kpos, kuv, ktris, w_skirt_tri, W, H, blur_r=3.0)
                    mask_skirt_deep = _rasterize_mesh_weights(kpos, kuv, ktris, w_skirt_deep_tri, W, H, blur_r=3.0)
                    mask_btn_zone = _rasterize_mesh_weights(kpos, kuv, ktris, w_btn_tri, W, H, blur_r=4.5)

                    # Operate strictly inside cardigan tile [0..1360, 0..1360]
                    cy0, cy1 = 0, int(round(0.664 * H))
                    cx0, cx1 = 0, int(round(0.664 * W))
                    sub = alb_atlas[cy0:cy1, cx0:cx1]
                    sub_lum = 0.299 * sub[:, :, 0] + 0.587 * sub[:, :, 1] + 0.114 * sub[:, :, 2]
                    m_upw = mask_upper_wool[cy0:cy1, cx0:cx1]
                    m_sk = mask_skirt[cy0:cy1, cx0:cx1]
                    m_sk_deep = mask_skirt_deep[cy0:cy1, cx0:cx1]
                    m_bt = mask_btn_zone[cy0:cy1, cx0:cx1]

                    # Catch both bright emerald pleats AND deep dark-emerald pleat creases (strict green chroma near waist)
                    is_bright_green = (sub[:, :, 1] > sub[:, :, 0] * 1.12) & (sub[:, :, 1] > 0.07) & (sub[:, :, 0] < 0.25)
                    is_dark_skirt_crease = (m_sk > 0.25) & (sub_lum < 0.26) & (sub[:, :, 1] >= sub[:, :, 0] * 0.94) & (sub[:, :, 1] >= sub[:, :, 2] * 0.80)
                    is_green_color = is_bright_green | is_dark_skirt_crease
                    # Dilate deep-skirt mask into empty UV gutters ONLY (strictly blocked from touching upper cardigan/button UV islands!)
                    m_sk_deep_dil_raw = np.array(
                        Image.fromarray(np.clip(m_sk_deep * 255.0, 0, 255).astype(np.uint8), "L").filter(ImageFilter.MaxFilter(9)),
                        dtype=np.float32,
                    ) / 255.0
                    m_sk_deep_dil = np.where(m_upw > 0.08, 0.0, m_sk_deep_dil_raw)
                    # TRUE skirt pixels: clearly green pixels in skirt zone (not upper cardigan) OR dilated deep skirt (blocked from upper cardigan!)
                    is_true_skirt = (((m_sk > 0.22) & (m_upw < 0.15) & is_green_color) | (m_sk_deep_dil > 0.16)) & (m_bt < 0.25)
                    # Any pale, desaturated, or white/grey UV seam bleed inside deep skirt -> scrub cleanly to rich emerald!
                    is_pale_seam = (sub_lum > 0.30) | (sub[:, :, 0] > 0.22) | ((sub[:, :, 1] - sub[:, :, 0]) < 0.055)
                    is_skirt_speck = (m_sk_deep_dil > 0.16) & ((~is_green_color) | is_pale_seam) & (m_bt < 0.25)
                    # TRUE front wooden buttons: dark warm-brown spots strictly inside front button placket!
                    is_true_button = (m_bt > 0.20) & (sub_lum < 0.30) & (~is_true_skirt)
                    # ALL OTHER pixels in the cardigan tile -> clean harmonized warm ivory wool!
                    is_wool = (~is_true_skirt) & (~is_true_button)

                    ivory_target = np.array([0.935, 0.892, 0.818], dtype=np.float32)
                    rel_detail = np.clip(0.88 + 0.18 * (sub_lum - 0.45) / 0.42, 0.82, 1.04)
                    scar_fix = np.clip((0.40 - sub_lum) / 0.25, 0.0, 1.0)
                    rel_detail = rel_detail * (1.0 - scar_fix * 0.65) + 0.89 * (scar_fix * 0.65)
                    harmonized_wool = np.clip(ivory_target[None, None, :] * rel_detail[:, :, None], 0.0, 1.0)

                    # Pull any stray greenish hem bleed & terracotta scars 99% to clean ivory; pull clean wool 82% to unified ivory!
                    any_greenish = (sub[:, :, 1] > sub[:, :, 0] * 1.02)
                    artifact_strength = np.clip(
                        np.maximum(
                            (any_greenish & (~is_true_skirt)).astype(np.float32),
                            np.maximum(scar_fix, np.clip(((sub[:, :, 0] - sub[:, :, 2]) - 0.10) / 0.18, 0.0, 1.0)),
                        ),
                        0.0,
                        1.0,
                    )
                    wool_blend = np.clip(0.80 + 0.19 * artifact_strength, 0.80, 0.99) * is_wool.astype(np.float32)
                    sub[:, :, :] = sub * (1.0 - wool_blend[:, :, None]) + harmonized_wool * wool_blend[:, :, None]

                    # Enrich true emerald-sage pleated skirt & scrub ALL white/grey seam streaks inside deep skirt!
                    if np.any(is_true_skirt):
                        good_skirt = is_true_skirt & (~is_skirt_speck)
                        sub[good_skirt, 0] = np.clip(sub[good_skirt, 0] * 1.10 + 0.025, 0.0, 1.0)
                        sub[good_skirt, 1] = np.clip(sub[good_skirt, 1] * 1.18 + 0.035, 0.0, 1.0)
                        sub[good_skirt, 2] = np.clip(sub[good_skirt, 2] * 1.14 + 0.025, 0.0, 1.0)
                    if np.any(is_skirt_speck):
                        emerald_fill = np.array([0.068, 0.335, 0.225], dtype=np.float32)
                        rel_sk = np.clip(0.76 + 0.22 * np.minimum(sub_lum[is_skirt_speck], 0.45), 0.72, 0.96)
                        sub[is_skirt_speck] = np.clip(emerald_fill[None, :] * rel_sk[:, None], 0.0, 1.0)
                    # Ensure true wooden buttons stay rich warm walnut brown (never muddy black)
                    if np.any(is_true_button):
                        walnut = np.array([0.28, 0.15, 0.09], dtype=np.float32)
                        sub[is_true_button] = np.clip(sub[is_true_button] * 0.45 + walnut * 0.55, 0.0, 1.0)

                    alb_atlas[cy0:cy1, cx0:cx1] = sub
                    sp_sub = spec_atlas[cy0:cy1, cx0:cx1]
                    sp_sub[:, :, 0] = np.where(is_true_button, 34, 4).astype(np.uint8)
                    sp_sub[:, :, 1] = np.where(is_true_button, 145, np.where(is_true_skirt, 48, 24)).astype(np.uint8)
                    spec_atlas[cy0:cy1, cx0:cx1] = sp_sub

                    # 3D-Masked CozyKnit Slipper Tile [u: 0.665..1.00, v_gl: 0.00..0.335]:
                    # Keep ONLY the bottom rubber sole (y < 0.011m AND downward/sideways face normal, NEVER upward-facing open-toe footbed!)
                    in_slip_tile = (kuv_c[:, 0] >= 0.665) & (kuv_c[:, 1] <= 0.335)
                    ke1 = kpos[ktris[:, 1]] - kpos[ktris[:, 0]]
                    ke2 = kpos[ktris[:, 2]] - kpos[ktris[:, 0]]
                    kfn = np.cross(ke1, ke2)
                    kfn_y = kfn[:, 1] / np.maximum(1e-7, np.linalg.norm(kfn, axis=1))
                    w_sole_tri = (in_slip_tile & (kcen[:, 1] < 0.011) & (kfn_y < 0.35)).astype(np.float32)
                    mask_sole = _rasterize_mesh_weights(kpos, kuv, ktris, w_sole_tri, W, H, blur_r=2.0)
                    sy0, sy1 = 0, int(round(0.336 * H))
                    sx0, sx1 = int(round(0.664 * W)), W
                    sl_sub = alb_atlas[sy0:sy1, sx0:sx1]
                    sl_lum = 0.299 * sl_sub[:, :, 0] + 0.587 * sl_sub[:, :, 1] + 0.114 * sl_sub[:, :, 2]
                    m_sl_sole = mask_sole[sy0:sy1, sx0:sx1]
                    is_true_sole = m_sl_sole > 0.35
                    is_upper_fleece = ~is_true_sole
                    if np.any(is_true_sole):
                        sole_col = np.array([0.34, 0.42, 0.39], dtype=np.float32)
                        sl_sub[is_true_sole] = np.clip(sl_sub[is_true_sole] * 0.20 + sole_col * 0.80, 0.0, 1.0)
                    if np.any(is_upper_fleece):
                        # Soft warm oatmeal-cream plush fleece everywhere above bottom sole (ZERO dark grey/green toe-puddle!)
                        fleece_col = np.array([0.935, 0.896, 0.828], dtype=np.float32)
                        rel_fl = np.clip(0.88 + 0.14 * (sl_lum[is_upper_fleece] - 0.35) / 0.50, 0.85, 1.02)
                        sl_sub[is_upper_fleece] = np.clip(fleece_col[None, :] * rel_fl[:, None], 0.0, 1.0)
                    alb_atlas[sy0:sy1, sx0:sx1] = sl_sub
                    sp_sl = spec_atlas[sy0:sy1, sx0:sx1]
                    sp_sl[:, :, 0] = 2
                    sp_sl[:, :, 1] = np.where(is_true_sole, 48, 16).astype(np.uint8)
                    spec_atlas[sy0:sy1, sx0:sx1] = sp_sl
                    print("  [AAA Bakes] Applied 3D-masked CozyKnit harmonization (zero front-hem green bleed, zero skirt streaks, cozy cream fleece slippers)")

            # 1C. 3D-Aware Region Cleanup for CrystalIdol (removes front bodice brownish/grey waist smudge & upper white ruffle dark specks!)
            if outfit_style == "crystal_idol":
                idol_mesh = next((m for m in gltf.get("meshes", []) if (m.get("name") or "").lower() == "miyuki_outfit_crystalidol"), None)
                if idol_mesh is not None and idol_mesh.get("primitives"):
                    ip = idol_mesh["primitives"][0]
                    ipos = read_accessor_array(gltf, bin_data, ip["attributes"]["POSITION"])
                    iuv = read_accessor_array(gltf, bin_data, ip["attributes"]["TEXCOORD_0"])
                    itris = get_prim_triangles(gltf, bin_data, ip, len(ipos))
                    icen = ipos[itris].mean(axis=1)
                    iuv_c = iuv[itris].mean(axis=1)
                    in_dress_tile = (iuv_c[:, 0] < 0.662) & (iuv_c[:, 1] < 0.662)

                    # Bodice region (y in [0.96..1.25], |x| < 0.125) and front bodice panel (y in [0.96..1.22], |x| < 0.105, z > 0.02)
                    w_bodice_tri = (in_dress_tile & (icen[:, 1] >= 0.960) & (icen[:, 1] <= 1.245) & (np.abs(icen[:, 0]) < 0.125)).astype(np.float32)
                    w_waist_front_tri = (in_dress_tile & (icen[:, 1] >= 0.960) & (icen[:, 1] <= 1.215) & (np.abs(icen[:, 0]) < 0.105) & (icen[:, 2] > 0.020)).astype(np.float32)
                    # Upper white waist ruffle band (y in [0.892..0.972], outer radius > 0.088)
                    r_xz = np.hypot(icen[:, 0], icen[:, 2])
                    w_upper_ruffle_tri = (in_dress_tile & (icen[:, 1] >= 0.892) & (icen[:, 1] <= 0.972) & (r_xz > 0.088)).astype(np.float32)

                    m_bod = _rasterize_mesh_weights(ipos, iuv, itris, w_bodice_tri, W, H, blur_r=3.0)
                    m_wf = _rasterize_mesh_weights(ipos, iuv, itris, w_waist_front_tri, W, H, blur_r=3.5)
                    m_uruf = _rasterize_mesh_weights(ipos, iuv, itris, w_upper_ruffle_tri, W, H, blur_r=2.5)

                    cy0, cy1 = 0, int(round(0.664 * H))
                    cx0, cx1 = 0, int(round(0.664 * W))
                    sub = alb_atlas[cy0:cy1, cx0:cx1]
                    sub_lum = 0.299 * sub[:, :, 0] + 0.587 * sub[:, :, 1] + 0.114 * sub[:, :, 2]
                    sub_sat = np.max(sub, axis=2) - np.min(sub, axis=2)
                    mb = m_bod[cy0:cy1, cx0:cx1]
                    mwf = m_wf[cy0:cy1, cx0:cx1]
                    mur = m_uruf[cy0:cy1, cx0:cx1]

                    is_crisp_gold = (sub[:, :, 0] > 0.50) & (sub[:, :, 1] > 0.35) & (sub[:, :, 0] > sub[:, :, 2] * 1.42)
                    is_crisp_white = (sub_lum > 0.56) & (sub[:, :, 2] >= sub[:, :, 0] * 0.94) & (sub_sat < 0.22)
                    is_vivid_blue = (sub[:, :, 2] > sub[:, :, 0] * 1.38) & (sub[:, :, 2] > 0.24)

                    # 1) Scrub ANY muddy brownish/greyish discoloration on the navy bodice into clean luminous HSR midnight-sapphire
                    is_muddy_bodice = (mb > 0.24) & (~is_crisp_gold) & (~is_crisp_white) & (~is_vivid_blue) & (sub_lum > 0.04) & (sub_lum < 0.64)
                    if np.any(is_muddy_bodice):
                        navy_tgt = np.array([0.056, 0.108, 0.295], dtype=np.float32)
                        rel_n = np.clip(0.78 + 0.34 * sub_lum[is_muddy_bodice], 0.78, 1.06)
                        sub[is_muddy_bodice] = np.clip(sub[is_muddy_bodice] * 0.12 + (navy_tgt[None, :] * rel_n[:, None]) * 0.88, 0.0, 1.0)
                        sp_sub = spec_atlas[cy0:cy1, cx0:cx1]
                        sp_sub[is_muddy_bodice, 0] = 0
                        sp_sub[is_muddy_bodice, 1] = 4
                        spec_atlas[cy0:cy1, cx0:cx1] = sp_sub

                    # Velvety-smooth front bodice normals (75% flatten) so front key light NEVER catches faceted bumps above waist snowflake!
                    wf_mask = (mwf > 0.26) & (~is_crisp_gold)
                    if np.any(wf_mask):
                        n_sub = nml_atlas[cy0:cy1, cx0:cx1].astype(np.float32)
                        flat_n = np.array([128.0, 128.0, 255.0], dtype=np.float32)
                        n_sub[wf_mask] = n_sub[wf_mask] * 0.25 + flat_n * 0.75
                        nml_atlas[cy0:cy1, cx0:cx1] = np.clip(n_sub, 0, 255).astype(np.uint8)

                    # 2) Scrub dark/brownish stray specks on the upper white waist ruffle into clean pearl-white organza
                    is_ruffle_speck = (mur > 0.40) & (sub_lum < 0.50) & (~is_vivid_blue) & (~is_crisp_gold)
                    if np.any(is_ruffle_speck):
                        pearl_ruf = np.array([0.89, 0.92, 0.97], dtype=np.float32)
                        sub[is_ruffle_speck] = np.clip(sub[is_ruffle_speck] * 0.12 + pearl_ruf * 0.88, 0.0, 1.0)
                        sp_sub = spec_atlas[cy0:cy1, cx0:cx1]
                        sp_sub[is_ruffle_speck, 0] = 0
                        sp_sub[is_ruffle_speck, 1] = 4
                        spec_atlas[cy0:cy1, cx0:cx1] = sp_sub

                    alb_atlas[cy0:cy1, cx0:cx1] = sub
                    print("  [AAA Bakes] Applied 3D-masked CrystalIdol cleanup (velvet matte navy bodice + upper white ruffle speck scrub)")

            # 2. Synthesize high-detail cable-knit sleeves, knee socks & ribbed sage ASMR cuff tiles if declared
            for ptile in entry.get("procedural_tiles", []):
                u0, v0, u1, v1 = ptile["uv_box"]
                px0, px1 = int(round(u0 * W)), int(round(u1 * W))
                py0, py1 = int(round((1.0 - v1) * H)), int(round((1.0 - v0) * H))
                pw, ph = max(8, px1 - px0), max(8, py1 - py0)
                yy, xx = np.mgrid[0:ph, 0:pw].astype(np.float32)
                lu = xx / max(1.0, float(pw - 1))
                lv = yy / max(1.0, float(ph - 1))
                if ptile["kind"] == "cream_knit_sleeves":
                    # Soft, organic chunky vertical cable-knit wool matching Hunyuan3D 82067 harmonized ivory-cream torso!
                    # (Eliminates noisy waffle/checkerboard frequency clash at shoulder seam!)
                    cable = 0.5 + 0.5 * np.cos(lu * math.pi * 16.0 + 0.45 * np.sin(lv * math.pi * 14.0))
                    rib = 0.5 + 0.5 * np.cos(lu * math.pi * 32.0)
                    soft_stitch = 0.5 + 0.5 * np.cos(lv * math.pi * 44.0)
                    h_field = 0.62 * cable + 0.24 * rib + 0.14 * soft_stitch
                    ao_t = 0.90 + 0.10 * h_field
                    base_cream = np.array([0.935, 0.892, 0.818], dtype=np.float32)
                    p_alb = np.clip(base_cream[None, None, :] * ao_t[:, :, None], 0.0, 1.0)
                    dh_u = np.clip(-np.gradient(h_field, axis=1) * 3.0, -0.26, 0.26)
                    dh_v = np.clip(np.gradient(h_field, axis=0) * 2.2, -0.20, 0.20)
                    nz = np.sqrt(np.clip(1.0 - dh_u * dh_u - dh_v * dh_v, 0.5, 1.0))
                    p_nml = np.stack([
                        np.clip(dh_u * 127.5 + 128.0, 0, 255),
                        np.clip(dh_v * 127.5 + 128.0, 0, 255),
                        np.clip(nz * 127.5 + 128.0, 0, 255),
                    ], axis=2).astype(np.uint8)
                    p_spec = np.stack([
                        np.full((ph, pw), 6, dtype=np.uint8),
                        np.full((ph, pw), 36, dtype=np.uint8),
                        np.clip((0.78 + 0.22 * h_field) * 255.0, 0, 255).astype(np.uint8),
                    ], axis=2)
                elif ptile["kind"] == "oatmeal_knit_socks":
                    # Warm oatmeal-cream vertical cable-knit weave matching 82067 sweater wool!
                    rib = 0.5 + 0.5 * np.cos(lu * math.pi * 44.0)
                    braid = 0.5 + 0.5 * np.cos(lu * math.pi * 22.0 + 0.55 * np.sin(lv * math.pi * 38.0))
                    purl = 0.5 + 0.5 * np.cos(lv * math.pi * 64.0)
                    h_field = 0.58 * braid + 0.28 * rib + 0.14 * purl
                    ao_t = 0.89 + 0.11 * h_field
                    base_oat = np.array([0.925, 0.888, 0.822], dtype=np.float32)
                    p_alb = np.clip(base_oat[None, None, :] * ao_t[:, :, None], 0.0, 1.0)
                    dh_u = np.clip(-np.gradient(h_field, axis=1) * 3.4, -0.30, 0.30)
                    dh_v = np.clip(np.gradient(h_field, axis=0) * 2.4, -0.24, 0.24)
                    nz = np.sqrt(np.clip(1.0 - dh_u * dh_u - dh_v * dh_v, 0.45, 1.0))
                    p_nml = np.stack([
                        np.clip(dh_u * 127.5 + 128.0, 0, 255),
                        np.clip(dh_v * 127.5 + 128.0, 0, 255),
                        np.clip(nz * 127.5 + 128.0, 0, 255),
                    ], axis=2).astype(np.uint8)
                    p_spec = np.stack([
                        np.full((ph, pw), 6, dtype=np.uint8),
                        np.full((ph, pw), 38, dtype=np.uint8),
                        np.clip((0.78 + 0.22 * h_field) * 255.0, 0, 255).astype(np.uint8),
                    ], axis=2)
                elif ptile["kind"] == "idol_petticoat_white":
                    # Soft cool-pearl fluted organza petticoat matched precisely to seed_81011 white ruffles!
                    pleat = 0.5 + 0.5 * np.cos(lu * math.pi * 24.0)
                    fine_lace = 0.5 + 0.5 * np.cos(lu * math.pi * 64.0) * np.cos(lv * math.pi * 24.0)
                    h_field = 0.78 * pleat + 0.22 * fine_lace
                    ao_t = 0.88 + 0.12 * h_field
                    base_pearl = np.array([0.865, 0.892, 0.950], dtype=np.float32)
                    p_alb = np.clip(base_pearl[None, None, :] * ao_t[:, :, None], 0.0, 1.0)
                    dh_u = np.clip(-np.gradient(h_field, axis=1) * 2.8, -0.24, 0.24)
                    dh_v = np.clip(np.gradient(h_field, axis=0) * 1.4, -0.14, 0.14)
                    nz = np.sqrt(np.clip(1.0 - dh_u * dh_u - dh_v * dh_v, 0.6, 1.0))
                    p_nml = np.stack([
                        np.clip(dh_u * 127.5 + 128.0, 0, 255),
                        np.clip(dh_v * 127.5 + 128.0, 0, 255),
                        np.clip(nz * 127.5 + 128.0, 0, 255),
                    ], axis=2).astype(np.uint8)
                    p_spec = np.stack([
                        np.full((ph, pw), 0, dtype=np.uint8),
                        np.full((ph, pw), 4, dtype=np.uint8),
                        np.clip((0.84 + 0.16 * h_field) * 255.0, 0, 255).astype(np.uint8),
                    ], axis=2)
                else:
                    # Ribbed sage-emerald cozy knit cuffs (matching pleated skirt & Option 1 ASMR wrists!)
                    rib = 0.5 + 0.5 * np.cos(lu * math.pi * 56.0)
                    stitch = 0.5 + 0.5 * np.cos(lv * math.pi * 84.0)
                    h_field = 0.78 * rib + 0.22 * stitch
                    ao_t = 0.84 + 0.16 * h_field
                    base_sage = np.array([0.46, 0.62, 0.55], dtype=np.float32)
                    p_alb = np.clip(base_sage[None, None, :] * ao_t[:, :, None], 0.0, 1.0)
                    dh_u = np.clip(-np.gradient(h_field, axis=1) * 4.2, -0.36, 0.36)
                    dh_v = np.clip(np.gradient(h_field, axis=0) * 2.4, -0.24, 0.24)
                    nz = np.sqrt(np.clip(1.0 - dh_u * dh_u - dh_v * dh_v, 0.4, 1.0))
                    p_nml = np.stack([
                        np.clip(dh_u * 127.5 + 128.0, 0, 255),
                        np.clip(dh_v * 127.5 + 128.0, 0, 255),
                        np.clip(nz * 127.5 + 128.0, 0, 255),
                    ], axis=2).astype(np.uint8)
                    p_spec = np.stack([
                        np.full((ph, pw), 6, dtype=np.uint8),
                        np.full((ph, pw), 42, dtype=np.uint8),
                        np.clip((0.76 + 0.24 * h_field) * 255.0, 0, 255).astype(np.uint8),
                    ], axis=2)
                _paste_with_margin_pad(alb_atlas, p_alb, px0, py0, pad=12)
                _paste_with_margin_pad(nml_atlas, p_nml, px0, py0, pad=12)
                _paste_with_margin_pad(spec_atlas, p_spec, px0, py0, pad=12)

            # 2B. Embed dedicated luminous translucent ice-crystal organza texture onto `miyuki.outfit_crystal_ribbon`!
            if outfit_style == "crystal_idol" and "miyuki.outfit_crystal_ribbon" in mats_by_name:
                rmat = mats_by_name["miyuki.outfit_crystal_ribbon"]
                rsz = 512
                ryy, rxx = np.mgrid[0:rsz, 0:rsz].astype(np.float32)
                ru = rxx / (rsz - 1)  # across ribbon width [0..1]
                rv = ryy / (rsz - 1)  # top waist (0) -> sheer fluttering tip (1)
                # Edge coordinate [0 at center .. 1 at outer border]
                edge_d = np.abs(ru - 0.5) * 2.0
                # Royal-ice-cyan luminous core transitioning to shimmering silver-white satin border lines!
                core_col = np.array([115.0, 212.0, 255.0], dtype=np.float32)
                tip_col = np.array([218.0, 244.0, 255.0], dtype=np.float32)
                gold_trim_col = np.array([248.0, 224.0, 162.0], dtype=np.float32)
                grad_col = core_col[None, None, :] * (1.0 - rv[:, :, None] * 0.65) + tip_col[None, None, :] * (rv[:, :, None] * 0.65)
                # Fine metallic pearl-gold border piping along ribbon edges (edge_d in 0.80..0.92)
                border_band = np.exp(-0.5 * ((edge_d - 0.86) / 0.045) ** 2)
                rib_rgb = grad_col * (1.0 - border_band[:, :, None] * 0.72) + gold_trim_col[None, None, :] * (border_band[:, :, None] * 0.72)
                # Subtle diamond starlight shimmer dots down center
                sparkle = (np.sin(ru * math.pi * 10.0) * np.cos(rv * math.pi * 24.0)) > 0.90
                rib_rgb[sparkle] = np.clip(rib_rgb[sparkle] + 48.0, 0, 255)
                # Graceful sheer organza alpha: 0.84 at waist bow -> 0.42 wispy translucent tips, slightly crisper along border trim!
                rib_alpha = np.clip((0.84 - 0.42 * (rv ** 1.15)) + 0.14 * border_band, 0.36, 0.92) * 255.0
                rib_rgba = np.concatenate([np.clip(rib_rgb, 0, 255), rib_alpha[:, :, None]], axis=2).astype(np.uint8)
                rbuf = io.BytesIO()
                Image.fromarray(rib_rgba, "RGBA").save(rbuf, "PNG", optimize=True)
                r_tex_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_crystal_ribbon_512.png", rbuf.getvalue())
                rmat.setdefault("pbrMetallicRoughness", {})["baseColorTexture"] = {"index": r_tex_idx}
                rmat["pbrMetallicRoughness"]["baseColorFactor"] = [1.0, 1.0, 1.0, 1.0]
                rmat["alphaMode"] = "BLEND"
                rmat["doubleSided"] = True
                print("  [AAA Bakes] Embedded translucent ice-crystal organza texture -> 'miyuki.outfit_crystal_ribbon'")

            # 3. Synthesize smooth 1K anime ShadeTex & encode 2K Albedo + 2K Normal + 2K Linear ZZZ SpecMask
            shade_tint = np.array([0.74, 0.78, 0.90], dtype=np.float32) if outfit_style == "crystal_idol" else np.array([0.78, 0.76, 0.78], dtype=np.float32)
            shade_1k = np.array(
                Image.fromarray(np.clip(alb_atlas * shade_tint[None, None, :] * 255.0, 0, 255).astype(np.uint8), "RGB")
                .resize((1024, 1024), Image.Resampling.BILINEAR),
                dtype=np.uint8,
            )

            buf_d = io.BytesIO()
            Image.fromarray(np.clip(alb_atlas * 255.0, 0, 255).astype(np.uint8), "RGB").save(buf_d, "PNG", optimize=True)
            d_idx = append_png_image_and_texture(gltf, bin_data, f"{prefix}_2k.png", buf_d.getvalue())

            buf_s = io.BytesIO()
            Image.fromarray(shade_1k, "RGB").save(buf_s, "PNG", optimize=True)
            s_idx = append_png_image_and_texture(gltf, bin_data, f"{prefix}_shade_1k.png", buf_s.getvalue())

            buf_n = io.BytesIO()
            Image.fromarray(nml_atlas, "RGB").save(buf_n, "PNG", optimize=True)
            n_idx = append_png_image_and_texture(gltf, bin_data, f"{prefix}_nml_2k.png", buf_n.getvalue())

            mat.setdefault("pbrMetallicRoughness", {})["baseColorTexture"] = {"index": d_idx}
            mat["pbrMetallicRoughness"]["baseColorFactor"] = [1.0, 1.0, 1.0, 1.0]
            exts = mat.setdefault("extensions", {}).setdefault("VRMC_materials_mtoon", {"specVersion": "1.0"})
            exts["shadeMultiplyTexture"] = {"index": s_idx}
            mat["normalTexture"] = {"index": n_idx, "scale": normal_scale}

            clean_key = mat_name.replace(".", "_").strip()
            spec_out = os.path.join(specmask_dir, f"{clean_key}_specmask.png")
            Image.fromarray(spec_atlas, "RGB").save(spec_out, "PNG", optimize=True)
            # Also save preview copies in aaa_bakes_dir for easy visual inspection
            os.makedirs(os.path.join(aaa_bakes_dir, aid), exist_ok=True)
            Image.fromarray(np.clip(alb_atlas * 255.0, 0, 255).astype(np.uint8), "RGB").save(os.path.join(aaa_bakes_dir, aid, f"{prefix}_2k.png"))
            Image.fromarray(nml_atlas, "RGB").save(os.path.join(aaa_bakes_dir, aid, f"{prefix}_nml_2k.png"))
            print(f"  [AAA Bakes] Embedded unified 2K Albedo/Normal ({prefix}_nml_2k.png) + 1K Shade + 2K ZZZ SpecMask -> '{mat_name}'")
            continue

        # --- Phase 3A Sculpted Honor Academy Boots (1K Albedo/Shade/Normal + ZZZ SpecMask) ---
        if entry.get("mode") == "honor_boots_1k":
            maps = entry.get("maps", {})
            W, H = 1024, 1024
            normal_scale = float(entry.get("normal_scale", 0.58))
            p_alb, p_nml, p_spec, _ = _process_single_baked_part(
                maps, delight_k, W, H, outfit_style="honor_boots", part_name="honor_boots"
            )
            shade_1k = np.clip(p_alb * np.array([0.62, 0.66, 0.82], dtype=np.float32)[None, None, :] * 255.0, 0, 255).astype(np.uint8)

            buf_d = io.BytesIO()
            Image.fromarray(np.clip(p_alb * 255.0, 0, 255).astype(np.uint8), "RGB").save(buf_d, "PNG", optimize=True)
            d_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_boots_honor_1k.png", buf_d.getvalue())

            buf_s = io.BytesIO()
            Image.fromarray(shade_1k, "RGB").save(buf_s, "PNG", optimize=True)
            s_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_boots_honor_shade_1k.png", buf_s.getvalue())

            buf_n = io.BytesIO()
            Image.fromarray(p_nml, "RGB").save(buf_n, "PNG", optimize=True)
            n_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_boots_honor_nml_1k.png", buf_n.getvalue())

            mat.setdefault("pbrMetallicRoughness", {})["baseColorTexture"] = {"index": d_idx}
            mat["pbrMetallicRoughness"]["baseColorFactor"] = [1.0, 1.0, 1.0, 1.0]
            exts = mat.setdefault("extensions", {}).setdefault("VRMC_materials_mtoon", {"specVersion": "1.0"})
            exts["shadeMultiplyTexture"] = {"index": s_idx}
            mat["normalTexture"] = {"index": n_idx, "scale": normal_scale}

            clean_key = mat_name.replace(".", "_").strip()
            spec_out = os.path.join(specmask_dir, f"{clean_key}_specmask.png")
            Image.fromarray(p_spec, "RGB").save(spec_out, "PNG", optimize=True)
            os.makedirs(os.path.join(aaa_bakes_dir, aid), exist_ok=True)
            Image.fromarray(np.clip(p_alb * 255.0, 0, 255).astype(np.uint8), "RGB").save(os.path.join(aaa_bakes_dir, aid, "miyuki_boots_honor_1k.png"))
            Image.fromarray(p_nml, "RGB").save(os.path.join(aaa_bakes_dir, aid, "miyuki_boots_honor_nml_1k.png"))
            print(f"  [AAA Bakes] Embedded Honor Boots 1K Albedo/Shade/Normal + ZZZ SpecMask -> '{mat_name}'")
            continue

        maps = entry.get("maps", {})

        # 1. Load baked maps (Round 1 single-mesh accessories)
        alb_path = maps.get("albedo_raw")
        ao_path = maps.get("ao")
        nml_path = maps.get("normal")
        rgh_path = maps.get("roughness")
        met_path = maps.get("metallic")

        if alb_path and os.path.exists(alb_path):
            alb = np.array(Image.open(alb_path).convert("RGB"), dtype=np.float32) / 255.0
            H, W, _ = alb.shape
            if ao_path and os.path.exists(ao_path):
                ao = np.array(Image.open(ao_path).convert("L").resize((W, H), Image.Resampling.BILINEAR), dtype=np.float32) / 255.0
            else:
                ao = np.ones((H, W), dtype=np.float32)

            # Identify true exterior black UV gutter pixels (beyond Cycles 16px margin) so mipmapping never bleeds black
            lum_raw = 0.299 * alb[:, :, 0] + 0.587 * alb[:, :, 1] + 0.114 * alb[:, :, 2]
            valid_px = (lum_raw > 0.015) | (ao > 0.02)
            gutter_px = ~valid_px
            if np.any(valid_px):
                med_rgb = np.median(alb[valid_px], axis=0)
                med_ao = float(np.median(ao[valid_px]))
            else:
                med_rgb = np.array([0.72, 0.76, 0.84], dtype=np.float32)
                med_ao = 0.90
            alb_clean = alb.copy()
            ao_clean = ao.copy()
            if np.any(gutter_px):
                alb_clean[gutter_px] = med_rgb
                ao_clean[gutter_px] = max(0.85, med_ao)

            # MToon De-Lighting: divide out crushed baked AO shadows gently & brighten dark cavities
            # while preserving hue saturation and clean anime highlight contrast
            ao_safe = np.clip(ao_clean, 0.42, 1.0)
            delit = alb_clean / np.power(ao_safe[:, :, None], delight_k * 0.55)
            # Soft luminance normalization & gentle anime color lift
            lum = 0.299 * delit[:, :, 0] + 0.587 * delit[:, :, 1] + 0.114 * delit[:, :, 2]
            median_lum = float(np.median(lum[valid_px])) if np.any(valid_px) else 0.55
            gain = min(1.26, max(0.94, 0.72 / max(0.28, median_lum)))
            delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k), 0.0, 1.0)

            # Blend 12% crisp AO back into micro-creases so beveled details pop in cel lighting
            delit = np.clip(delit * (0.88 + 0.12 * ao_clean[:, :, None]), 0.0, 1.0)

            # Synthesize smooth cool-tinted anime ShadeTex
            shade = np.clip(delit * np.array([0.74, 0.78, 0.88], dtype=np.float32)[None, None, :], 0.0, 1.0)

            buf_d = io.BytesIO()
            Image.fromarray(np.clip(delit * 255.0, 0, 255).astype(np.uint8), "RGB").save(buf_d, "PNG", optimize=True)
            d_idx = append_png_image_and_texture(gltf, bin_data, f"aaa_{aid}_albedo_1k.png", buf_d.getvalue())

            buf_s = io.BytesIO()
            Image.fromarray(np.clip(shade * 255.0, 0, 255).astype(np.uint8), "RGB").save(buf_s, "PNG", optimize=True)
            s_idx = append_png_image_and_texture(gltf, bin_data, f"aaa_{aid}_shade_1k.png", buf_s.getvalue())

            mat.setdefault("pbrMetallicRoughness", {})["baseColorTexture"] = {"index": d_idx}
            mat["pbrMetallicRoughness"]["baseColorFactor"] = [1.0, 1.0, 1.0, 1.0]
            exts = mat.setdefault("extensions", {}).setdefault("VRMC_materials_mtoon", {"specVersion": "1.0"})
            exts["shadeMultiplyTexture"] = {"index": s_idx}

            # Pack ZZZ _SpecMaskMap (R=Metallic, G=Gloss=1-Roughness, B=AO) with gutter-safe fills
            is_metallic_surface = any(t in mat_name for t in ("crest", "metal", "glasses_frame", "hairpin"))
            if met_path and os.path.exists(met_path):
                met = np.array(Image.open(met_path).convert("L").resize((W, H), Image.Resampling.BILINEAR), dtype=np.float32) / 255.0
            else:
                met = np.zeros((H, W), dtype=np.float32)

            if is_metallic_surface and float(met.max()) < 0.08:
                # Derive ZZZ gold/silver metallic vs sapphire-crystal contrast when TRELLIS.2 left metallic channel near zero
                is_blue_gem = (delit[:, :, 2] > delit[:, :, 0] * 1.15) & (delit[:, :, 2] > 0.30)
                met = np.where(is_blue_gem, 0.28, 0.84).astype(np.float32)
            elif is_metallic_surface:
                met = np.clip(met * 1.15, 0.18, 0.96)
            if np.any(gutter_px):
                met[gutter_px] = float(np.median(met[valid_px])) if np.any(valid_px) else (0.75 if is_metallic_surface else 0.20)

            if rgh_path and os.path.exists(rgh_path):
                rgh = np.array(Image.open(rgh_path).convert("L").resize((W, H), Image.Resampling.BILINEAR), dtype=np.float32) / 255.0
                if np.any(gutter_px):
                    rgh[gutter_px] = float(np.median(rgh[valid_px])) if np.any(valid_px) else 0.35
                gloss = np.clip(1.0 - rgh, 0.22, 0.95)
            else:
                gloss = np.full((H, W), 0.72, dtype=np.float32)
            if is_metallic_surface:
                is_blue_gem = (delit[:, :, 2] > delit[:, :, 0] * 1.15) & (delit[:, :, 2] > 0.30)
                gloss = np.where(is_blue_gem, np.maximum(gloss, 0.90), np.maximum(gloss, 0.65)).astype(np.float32)

            specmask = np.stack([
                np.clip(met * 255.0, 0, 255),
                np.clip(gloss * 255.0, 0, 255),
                np.clip(ao_clean * 255.0, 0, 255),
            ], axis=2).astype(np.uint8)
            clean_key = mat_name.replace(".", "_").strip()
            spec_out = os.path.join(specmask_dir, f"{clean_key}_specmask.png")
            Image.fromarray(specmask, "RGB").save(spec_out, "PNG", optimize=True)

        if nml_path and os.path.exists(nml_path):
            with open(nml_path, "rb") as nf:
                nml_bytes = nf.read()
            n_idx = append_png_image_and_texture(gltf, bin_data, f"aaa_{aid}_normal_1k.png", nml_bytes)
            mat["normalTexture"] = {"index": n_idx, "scale": 0.58}

        print(f"  [AAA Bakes] Embedded de-lit 1K Albedo/Shade/Normal + ZZZ SpecMask for '{aid}' -> '{mat_name}'")


def polish_honor_uniform_sheer_and_dress_shirt(gltf: dict, bin_data: bytearray, aaa_bakes_dir: str = "") -> None:
    """
    Phase 3A AAA Honor Uniform, Sheer Lace & Dress Shirt Polish:
      1. Upgrades `Miyuki_Uniform` (`miyuki.uniform`) to 2048x2048 `miyuki_uniform_nml_2k.png` +
         2048x2048 linear ZZZ `miyuki_uniform_specmask.png` (pleated wool-blend twill weave, emerald
         satin piping + raised top-stitch bumps, glossy silk tie, tailored collar/placket/button micro-normals).
      2. Polishes `Miyuki_Sheer` (`miyuki.sheer_gown`) crystalline snowflake lace embroidery alpha
         (scrubbing muddy grey halo & edge color fringe, adding delicate frosty scalloped lace hem).
      3. Gives `Miyuki_Outfit_DressShirt` (`miyuki.outfit_dress_shirt`) its own dedicated 2048x2048
         Oxford cotton weave + emerald cuff seam normal map (`miyuki_dress_shirt_nml_2k.png`) +
         linear ZZZ `miyuki_outfit_dress_shirt_specmask.png`.
    """
    mats_by_name = {(m.get("name") or "").lower(): m for m in gltf.get("materials", [])}
    specmask_dir = os.path.join(aaa_bakes_dir, "specmasks") if aaa_bakes_dir else ""
    if specmask_dir:
        os.makedirs(specmask_dir, exist_ok=True)

    def _height_to_normal_u8(h_field: np.ndarray, gain_u: float = 3.6, gain_v: float = 3.6, clamp_xy: float = 0.42) -> np.ndarray:
        du = np.clip(-np.gradient(h_field, axis=1) * gain_u, -clamp_xy, clamp_xy)
        dv = np.clip(np.gradient(h_field, axis=0) * gain_v, -clamp_xy, clamp_xy)
        nz = np.sqrt(np.clip(1.0 - du * du - dv * dv, 0.35, 1.0))
        inv = 1.0 / np.maximum(1e-6, np.sqrt(du * du + dv * dv + nz * nz))
        out = np.zeros((h_field.shape[0], h_field.shape[1], 3), dtype=np.uint8)
        out[:, :, 0] = np.clip(du * inv * 127.5 + 128.0, 0, 255).astype(np.uint8)
        out[:, :, 1] = np.clip(dv * inv * 127.5 + 128.0, 0, 255).astype(np.uint8)
        out[:, :, 2] = np.clip(nz * inv * 127.5 + 128.0, 0, 255).astype(np.uint8)
        return out

    # 1. Miyuki_Uniform: 2K Normal Map (`miyuki_uniform_nml_2k.png`) + 2K ZZZ SpecMask
    uni_mat = mats_by_name.get("miyuki.uniform")
    if uni_mat is not None:
        W, H = 2048, 2048
        yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
        u = xx / (W - 1)
        v = yy / (H - 1)  # glTF top-down v in [0..1]

        # Base height field for 2K uniform normal map
        h = np.zeros((H, W), dtype=np.float32)

        # Region masks matching verified Miyuki_Uniform UV atlas
        m_bolero = (u < 0.50) & (v < 0.50)                        # Emerald wool-blend bolero jacket
        m_dress = (u < 0.50) & (v >= 0.50)                        # White pleated academy dress
        m_stripe = (u >= 0.50) & (u < 0.75) & (v < 0.50)          # Forest-emerald satin piping stripes + stitch lines
        m_wtrim = (u >= 0.75) & (v < 0.25)                        # White lapel/cuff piping trim
        m_tie = (u >= 0.75) & (v >= 0.25) & (v < 0.75)            # Black silk ribbon tie
        m_lining = (u >= 0.50) & (u < 0.75) & (v >= 0.75)         # Inner lining
        m_placket = (u >= 0.75) & (v >= 0.75)                     # Front shirt collar & placket

        # Subtle worsted wool-blend micro-weave on bolero (anti-moire low amplitude so full-body renders stay silky!)
        twill_bolero = (
            0.55 * np.sin((u * 140.0 + v * 140.0) * math.pi)
            + 0.30 * np.cos((u * 90.0 - v * 90.0) * math.pi)
        ) * 0.045
        # Tailored border seam / pocket welt & lapel crease relief near bolero tile edges
        bol_edge = (
            np.exp(-0.5 * ((u - 0.045) / 0.0045) ** 2)
            + np.exp(-0.5 * ((u - 0.455) / 0.0045) ** 2)
            + np.exp(-0.5 * ((v - 0.045) / 0.0045) ** 2)
            + np.exp(-0.5 * ((v - 0.455) / 0.0045) ** 2)
        ) * 0.28
        h = np.where(m_bolero, twill_bolero + bol_edge, h)

        # Crisp pleated wool-blend weave on white academy dress + gentle vertical box-pleat modulation
        twill_dress = (
            0.50 * np.sin((u * 150.0 + v * 150.0) * math.pi)
            + 0.30 * np.cos(u * 110.0 * math.pi)
        ) * 0.038
        pleat_wave = np.cos(u * 24.0 * math.pi) * 0.24 * np.clip((v - 0.54) / 0.38, 0.0, 1.0)
        hem_seam = np.exp(-0.5 * ((v - 0.955) / 0.004) ** 2) * 0.26
        h = np.where(m_dress, twill_dress + pleat_wave + hem_seam, h)

        # Dark forest-emerald piping stripes: silky smooth satin bevel + subtle refined top-stitch edge (zero moire bands!)
        stitch_l = np.exp(-0.5 * ((u - 0.538) / 0.0024) ** 2)
        stitch_r = np.exp(-0.5 * ((u - 0.731) / 0.0024) ** 2)
        pipe_bevel = (
            np.exp(-0.5 * ((u - 0.526) / 0.0036) ** 2)
            + np.exp(-0.5 * ((u - 0.743) / 0.0036) ** 2)
        ) * 0.24
        h = np.where(m_stripe, (stitch_l + stitch_r) * 0.22 + pipe_bevel, h)

        # White satin piping trim: smooth tailored satin
        trim_weave = 0.032 * np.sin((u * 140.0 - v * 140.0) * math.pi)
        h = np.where(m_wtrim, trim_weave, h)

        # Black silk tie: sleek anti-moire silk sheen with subtle vertical drape fold (zero diagonal zebra aliasing!)
        silk_tie = 0.06 * np.cos((u - 0.875) * 16.0 * math.pi)
        h = np.where(m_tie, silk_tie, h)

        # Front collar & placket: clean fine Oxford cotton (no hard diagonal seam lines across collar fold!)
        oxford_pl = 0.035 * (np.sin(u * 160.0 * math.pi) * np.cos(v * 160.0 * math.pi))
        btn_r = np.sqrt(((u - 0.918) / 0.009) ** 2 + ((v - 0.805) / 0.009) ** 2)
        btn_dome = np.clip(1.0 - btn_r * btn_r, 0.0, 1.0) * 0.45
        h = np.where(m_placket, oxford_pl + btn_dome, h)

        # Smooth normal map generation
        nml_2k = _height_to_normal_u8(h, gain_u=2.4, gain_v=2.4, clamp_xy=0.22)

        # Compute 3D-rasterized Crease AO for Miyuki_Uniform into _SpecMaskMap.B!
        ao_b = np.full((H, W), 0.92, dtype=np.float32)
        uni_mesh = next((m for m in gltf.get("meshes", []) if (m.get("name") or "").lower() == "miyuki_uniform"), None)
        if uni_mesh is not None and uni_mesh.get("primitives"):
            up = uni_mesh["primitives"][0]
            upos = read_accessor_array(gltf, bin_data, up["attributes"]["POSITION"])
            uuv = read_accessor_array(gltf, bin_data, up["attributes"]["TEXCOORD_0"])
            utris = get_prim_triangles(gltf, bin_data, up, len(upos))
            ucen = upos[utris].mean(axis=1)
            ue1 = upos[utris[:, 1]] - upos[utris[:, 0]]
            ue2 = upos[utris[:, 2]] - upos[utris[:, 0]]
            unrm = np.cross(ue1, ue2)
            unrm = unrm / np.maximum(1e-6, np.linalg.norm(unrm, axis=1, keepdims=True))

            uy, ux, uz = ucen[:, 1], ucen[:, 0], ucen[:, 2]
            waist_ao = np.exp(-0.5 * ((uy - 1.07) / 0.055) ** 2) * (np.abs(ux) < 0.22)
            collar_ao = np.exp(-0.5 * ((uy - 1.34) / 0.032) ** 2) * (np.abs(ux) < 0.09)
            armpit_ao = np.exp(-0.5 * ((uy - 1.18) / 0.08) ** 2) * (np.abs(ux) > 0.11) * np.clip(-unrm[:, 0] * np.sign(ux), 0.0, 1.0)
            sleeve_zone = (np.abs(ux) > 0.16) & (uy > 1.15) & (uy < 1.42)
            cuff_ao = np.exp(-0.5 * ((np.abs(ux) - 0.48) / 0.028) ** 2) * sleeve_zone * 0.55
            skirt_low = np.clip((1.05 - uy) / 0.55, 0.0, 1.0)
            ang = np.arctan2(ux, np.where(np.abs(uz) < 0.005, 0.005, uz))
            pleat_ao = np.clip(0.5 + 0.5 * np.cos(ang * 14.0), 0.0, 1.0) * skirt_low * 0.46
            raw_ao_w = np.clip(waist_ao * 0.72 + collar_ao * 0.65 + armpit_ao * 0.85 + cuff_ao + pleat_ao, 0.0, 1.0)
            w_ao_map = _rasterize_mesh_weights(upos, uuv, utris, raw_ao_w, W, H, blur_r=9.0)
            ao_b = np.clip(1.0 - w_ao_map * 0.32, 0.66, 1.0)

        # ZZZ _SpecMaskMap (R=Metallic, G=Gloss, B=Crease AO)
        met = np.full((H, W), 0.02, dtype=np.float32)
        gloss = np.full((H, W), 0.20, dtype=np.float32)
        # Bolero emerald wool-blend: crisp subtle wool satin sheen
        gloss = np.where(m_bolero, 0.26, gloss)
        # Pleated white dress: clean luminous matte-satin wool blend (zero plasticky glare!)
        gloss = np.where(m_dress, 0.18 + 0.06 * (0.5 + 0.5 * np.cos(u * 24.0 * math.pi)), gloss)
        # Forest-emerald piping stripes: higher satin ribbon sheen + subtle metallic thread sparkle on stitch dashes!
        met = np.where(m_stripe & ((stitch_l + stitch_r) > 0.35), 0.48, np.where(m_stripe, 0.08, met))
        gloss = np.where(m_stripe, 0.54, gloss)
        # White piping trim: crisp tailored satin sheen
        met = np.where(m_wtrim, 0.06, met)
        gloss = np.where(m_wtrim, 0.40, gloss)
        # Black silk tie: vivid silk-satin specular contrast
        met = np.where(m_tie, 0.06, met)
        gloss = np.where(m_tie, 0.72, gloss)
        # Inner lining: soft dark matte
        met = np.where(m_lining, 0.0, met)
        gloss = np.where(m_lining, 0.08, gloss)
        ao_b = np.where(m_lining, np.minimum(ao_b, 0.76), ao_b)
        # Collar placket & subtle gold/pearl top clasp
        met = np.where(m_placket & (btn_dome > 0.25), 0.78, np.where(m_placket, 0.03, met))
        gloss = np.where(m_placket & (btn_dome > 0.25), 0.88, np.where(m_placket, 0.24, gloss))

        # Embed 2K Normal Map onto miyuki.uniform (replaces blurry 512px normal!)
        buf_un = io.BytesIO()
        Image.fromarray(nml_2k, "RGB").save(buf_un, "PNG", optimize=True)
        un_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_uniform_nml_2k.png", buf_un.getvalue())
        uni_mat["normalTexture"] = {"index": un_idx, "scale": 0.26}

        if specmask_dir:
            uni_spec = np.stack([
                np.clip(met * 255.0, 0, 255),
                np.clip(gloss * 255.0, 0, 255),
                np.clip(ao_b * 255.0, 0, 255),
            ], axis=2).astype(np.uint8)
            Image.fromarray(uni_spec, "RGB").save(os.path.join(specmask_dir, "miyuki_uniform_specmask.png"), "PNG", optimize=True)
            os.makedirs(os.path.join(aaa_bakes_dir, "honor_uniform"), exist_ok=True)
            Image.fromarray(nml_2k, "RGB").save(os.path.join(aaa_bakes_dir, "honor_uniform", "miyuki_uniform_nml_2k.png"))
        print("  [Phase3A Polish] Upgraded 'miyuki.uniform' -> 2K tailored fabric/piping Normal + 2K ZZZ SpecMask")

    # 2. Miyuki_Sheer: Crisp Crystalline Lace Embroidery Alpha + Fringe Cleanup + Scalloped Frost Hem
    sheer_mat = mats_by_name.get("miyuki.sheer_gown")
    if sheer_mat is not None:
        bct = sheer_mat.get("pbrMetallicRoughness", {}).get("baseColorTexture")
        if bct is not None:
            img_idx = gltf["textures"][bct["index"]]["source"]
            bv = gltf["bufferViews"][gltf["images"][img_idx]["bufferView"]]
            raw = bytes(bin_data[bv["byteOffset"] : bv["byteOffset"] + bv["byteLength"]])
            pil = Image.open(io.BytesIO(raw)).convert("RGBA")
            SW, SH = pil.size
            sarr = np.array(pil, dtype=np.float32)

            rgb = sarr[:, :, :3]
            alpha = sarr[:, :, 3] / 255.0
            s_lum = 0.299 * rgb[:, :, 0] + 0.587 * rgb[:, :, 1] + 0.114 * rgb[:, :, 2]

            # A. Scrub stray yellow-green/magenta compression specks near sheer tile borders
            is_bad_fringe = ((rgb[:, :, 1] - rgb[:, :, 2] > 14.0) | (rgb[:, :, 0] - rgb[:, :, 1] > 18.0)) & (alpha > 0.02)
            if np.any(is_bad_fringe):
                rgb[is_bad_fringe] = np.array([232.0, 244.0, 255.0], dtype=np.float32)
                alpha[is_bad_fringe] *= 0.25

            # B. Replace muddy grey drop-shadow halos around snowflakes with luminous crystalline ice-blue embroidery!
            # Detect grey shadow halo pixels inside bottom skirt & top-left cuff (excluding top-right vibrant cyan snowflake hair ornament!)
            sy, sx = np.mgrid[0:SH, 0:SW].astype(np.float32)
            su = sx / max(1.0, SW - 1)
            sv = sy / max(1.0, SH - 1)
            in_lace_zones = (sv >= 0.32) | (su < 0.53)
            # Catch ALL dark/grey fringe & shadow pixels (including lum<=45 and low-alpha 0.02..0.12!) so _Cutoff=0.04 never reveals dark specks!
            is_muddy_halo = in_lace_zones & (s_lum < 215.0) & (alpha > 0.02)
            if np.any(is_muddy_halo):
                # Transform grey/dark halo into crisp frosted ice-cyan outline glow!
                frost_tint = np.array([196.0, 232.0, 255.0], dtype=np.float32)
                rgb[is_muddy_halo] = rgb[is_muddy_halo] * 0.15 + frost_tint * 0.85

            # C. Boost crisp white crystalline snowflake embroidery spokes (high lum, high alpha) to sparkling pearl-ice
            is_embroidery = in_lace_zones & (s_lum >= 220.0) & (alpha > 0.45)
            if np.any(is_embroidery):
                pearl_ice = np.array([246.0, 251.0, 255.0], dtype=np.float32)
                rgb[is_embroidery] = np.clip(rgb[is_embroidery] * 0.45 + pearl_ice * 0.55, 0.0, 255.0)
                alpha[is_embroidery] = np.clip(alpha[is_embroidery] * 1.12, 0.0, 0.96)

            # D. Add delicate crystalline scalloped lace border & micro frost dots near bottom hem of skirt sheer [sv in 0.915..0.955]
            scallop_v = 0.942 - 0.012 * np.abs(np.sin(su * math.pi * 24.0))
            lace_band = np.exp(-0.5 * ((sv - scallop_v) / 0.0032) ** 2) * (su > 0.02) * (su < 0.98)
            lace_band2 = np.exp(-0.5 * ((sv - (scallop_v - 0.016)) / 0.0022) ** 2) * (0.5 + 0.5 * np.cos(su * math.pi * 96.0)) * (su > 0.02) * (su < 0.98)
            lace_trim = np.clip(lace_band * 0.68 + lace_band2 * 0.45, 0.0, 0.78)
            lace_col = np.array([234.0, 248.0, 255.0], dtype=np.float32)
            rgb = rgb * (1.0 - lace_trim[:, :, None] * 0.75) + lace_col[None, None, :] * (lace_trim[:, :, None] * 0.75)
            alpha = np.maximum(alpha, lace_trim * 0.74)

            sarr[:, :, :3] = np.clip(rgb, 0, 255)
            sarr[:, :, 3] = np.clip(alpha * 255.0, 0, 255)
            out_buf = io.BytesIO()
            Image.fromarray(sarr.astype(np.uint8), "RGBA").save(out_buf, "PNG", optimize=True)
            new_bytes = out_buf.getvalue()
            pad4_bytes(bin_data, 0x00)
            new_off = len(bin_data)
            bin_data.extend(new_bytes)
            bv["byteOffset"] = new_off
            bv["byteLength"] = len(new_bytes)
            print(f"  [Phase3A Polish] Refined 'miyuki.sheer_gown' crystalline snowflake lace embroidery alpha ({SW}x{SH})")

    # 3. Miyuki_Outfit_DressShirt: Dedicated 2K Oxford Cotton Weave Normal + ZZZ SpecMask (detached from Uniform!)
    ds_mat = mats_by_name.get("miyuki.outfit_dress_shirt")
    if ds_mat is not None:
        W, H = 2048, 2048
        yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
        u = xx / (W - 1)
        v_gl = yy / (H - 1)
        v_bl = 1.0 - v_gl

        # Fine Oxford cotton basketweave across shirt & sleeves (anti-moire low amplitude!)
        oxford = (
            0.55 * np.sin(u * 150.0 * math.pi) * np.cos(v_gl * 150.0 * math.pi)
            + 0.30 * np.sin((u * 110.0 + v_gl * 110.0) * math.pi)
        ) * 0.038
        h_ds = oxford.copy()

        # Silk tie zone inside remapped left half (u in [0.375..0.50], v_gl in [0.25..0.75]): sleek anti-moire silk drape
        m_ds_tie = (u >= 0.375) & (u < 0.50) & (v_gl >= 0.25) & (v_gl < 0.75)
        h_ds = np.where(m_ds_tie, 0.05 * np.cos((u - 0.4375) * 32.0 * math.pi), h_ds)

        # Tailored emerald cuff & waistband edge seam relief (matches bake_wardrobe_3_0_textures coordinates!)
        m_ds_emerald = (u >= 0.50) & (((u <= 0.74) & (v_bl >= 0.26) & (v_bl <= 0.36)) | ((u > 0.74) & (v_bl < 0.40)))
        cuff_seam = (
            np.exp(-0.5 * ((v_bl - 0.36) / 0.0045) ** 2)
            + np.exp(-0.5 * ((v_bl - 0.26) / 0.0045) ** 2)
        ) * ((u >= 0.50) & (u <= 0.74)).astype(np.float32) * 0.32
        waist_seam = np.exp(-0.5 * ((v_bl - 0.40) / 0.0045) ** 2) * (u > 0.74).astype(np.float32) * 0.32
        # Pearl cuff buttons [u: 0.75..0.85, v_bl: 0.80..0.94]
        m_ds_btn = (u >= 0.75) & (u <= 0.85) & (v_bl >= 0.80) & (v_bl <= 0.94)
        btn_d = np.sqrt(((u - 0.80) / 0.042) ** 2 + ((v_bl - 0.87) / 0.055) ** 2)
        btn_h = np.clip(1.0 - btn_d * btn_d, 0.0, 1.0) * 0.50
        h_ds = h_ds + cuff_seam + waist_seam + np.where(m_ds_btn, btn_h, 0.0)

        ds_nml = _height_to_normal_u8(h_ds, gain_u=2.4, gain_v=2.4, clamp_xy=0.22)
        buf_dsn = io.BytesIO()
        Image.fromarray(ds_nml, "RGB").save(buf_dsn, "PNG", optimize=True)
        dsn_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_dress_shirt_nml_2k.png", buf_dsn.getvalue())
        ds_mat["normalTexture"] = {"index": dsn_idx, "scale": 0.26}

        if specmask_dir:
            ds_met = np.where(m_ds_btn, 0.28, np.where(m_ds_emerald, 0.08, np.where(m_ds_tie, 0.06, 0.01))).astype(np.float32)
            ds_gls = np.where(m_ds_btn, 0.86, np.where(m_ds_tie, 0.70, np.where(m_ds_emerald, 0.46, 0.16))).astype(np.float32)
            ds_ao = np.full((H, W), 0.92, dtype=np.float32)
            ds_spec = np.stack([
                np.clip(ds_met * 255.0, 0, 255),
                np.clip(ds_gls * 255.0, 0, 255),
                np.clip(ds_ao * 255.0, 0, 255),
            ], axis=2).astype(np.uint8)
            Image.fromarray(ds_spec, "RGB").save(os.path.join(specmask_dir, "miyuki_outfit_dress_shirt_specmask.png"), "PNG", optimize=True)
        print("  [Phase3A Polish] Baked dedicated 2K Oxford Cotton Normal + Emerald Cuff ZZZ SpecMask -> 'miyuki.outfit_dress_shirt'")


def parse_args():
    parser = argparse.ArgumentParser(description="Bake and verify Shiba Miyuki Character 2.0 + Wardrobe 3.0 VRM")
    parser.add_argument("--input", required=True, help="Intermediate VRM path from Blender")
    parser.add_argument("--output", required=True, help="Final output VRM path")
    parser.add_argument("--aaa-bakes-dir", default="", help="Optional Stage 2 Cycles bakes directory")
    parser.add_argument(
        "--profile",
        choices=("desktop", "mobile"),
        default="desktop",
        help="Target profile: 'desktop' (Unity Desktop/Studio) or 'mobile' (<12 MB Android Mobile VRM)",
    )
    return parser.parse_args()


def main() -> int:
    import tempfile
    from pathlib import Path

    args = parse_args()
    scripts_dir = os.path.dirname(os.path.abspath(__file__))
    if scripts_dir not in sys.path:
        sys.path.insert(0, scripts_dir)
    from export_mobile_vrm import assert_output_not_locked_android_vrm, export_mobile_vrm

    assert_output_not_locked_android_vrm(Path(args.output))
    gltf, bin_data = load_glb(args.input)

    matcap_idx = append_png_image_and_texture(gltf, bin_data, "aaa_hair_angelring_matcap_256.png", make_hair_angelring_matcap_png())
    mask_idx = append_png_image_and_texture(gltf, bin_data, "aaa_outline_mask_512.png", make_face_outline_mask_png(gltf, bin_data))
    blush_idx = append_png_image_and_texture(gltf, bin_data, "miyuki_cheek_blush_256.png", make_cheek_blush_png())

    fix_hair_normal_map(gltf, bin_data)
    enhance_face_gem_iris_and_subsurface(gltf, bin_data)
    enhance_uniform_and_hair_ao_gradients(gltf, bin_data)
    bake_body_hands_2k_atlas(gltf, bin_data)
    bake_wardrobe_3_0_textures(gltf, bin_data)
    if args.aaa_bakes_dir:
        embed_aaa_stage2_baked_textures(gltf, bin_data, args.aaa_bakes_dir)
    polish_honor_uniform_sheer_and_dress_shirt(gltf, bin_data, args.aaa_bakes_dir)
    upgraded = upgrade_mtoon_materials_v2(gltf, matcap_idx, mask_idx, blush_idx)
    bake_tangents_and_smooth_outline_normals(gltf, bin_data)
    register_custom_vrm_expressions(gltf)
    ensure_seated_chair_desk_colliders(gltf)

    if args.profile == "mobile":
        with tempfile.TemporaryDirectory(prefix="bake_mobile_") as tmp_dir:
            tmp_desktop = os.path.join(tmp_dir, "shiba_miyuki_desktop_tmp.vrm")
            total_len = save_glb(tmp_desktop, gltf, bin_data)
            print(f"[Bake2.0] Intermediate desktop bake {tmp_desktop} ({total_len} bytes, {upgraded} MToon10 materials upgraded)")
            verify_vrm_integrity(tmp_desktop)
            export_mobile_vrm(Path(tmp_desktop), Path(args.output))
        print(f"[Bake2.0] Mobile profile complete -> {args.output} (skipped Unity Desktop/Studio copy)")
        return 0

    total_len = save_glb(args.output, gltf, bin_data)
    print(f"[Bake2.0] Wrote {args.output} ({total_len} bytes, {upgraded} MToon10 materials upgraded)")
    verify_vrm_integrity(args.output)

    # Sync ONLY to Unity desktop & Unity studio (leave android-companion-app mobile VRM lightweight!)
    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    sync_targets = [
        os.path.join(repo_root, "unity-miyuki-desktop", "Assets", "Models", "shiba_miyuki.vrm"),
        os.path.join(repo_root, "unity-miyuki-studio", "Assets", "Models", "shiba_miyuki.vrm"),
    ]
    for dst in sync_targets:
        if os.path.abspath(dst) != os.path.abspath(args.output) and os.path.isdir(os.path.dirname(dst)):
            shutil.copy2(args.output, dst)
            print(f"[Bake2.0] Synced to {dst}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
