"""Upgrades Miyuki's 9 ZZZ SpecMasks to backward-compatible 4-channel RGBA ILM masks.

Channel Contract (Layout 0 = Miyuki ZZZ RGBA):
  R: Metallic / Specular Intensity (preserved byte-for-byte from existing SpecMasks)
  G: Specular Gloss / Smoothness  (preserved byte-for-byte from existing SpecMasks)
  B: Crease AO / Shadow Lock      (preserved byte-for-byte from existing SpecMasks)
  A: Ramp Row ID encoded at (row + 0.5) / 9.0 -> [0..230] for rows 0..7.
     RGB-only textures default to A = 1.0 (>= 0.95) which tells MiyukiAAAAnimeToon.shader
     to fall back to the material's default _RampRowId without breaking legacy assets.

Syncs byte-for-byte identical copies across:
  - renders/aaa_stage2_bakes/specmasks/
  - unity-miyuki-desktop/Assets/Resources/Textures/SpecMasks/
  - unity-miyuki-studio/Assets/Resources/Textures/SpecMasks/
"""

from __future__ import annotations

import argparse
import io
import json
import shutil
import struct
from pathlib import Path
from typing import Dict, Optional, Sequence, Tuple

import numpy as np
from PIL import Image

from generate_anime_ramp_lut import (
    ROW_CRYSTAL_IDOL,
    ROW_DARK_LEATHER,
    ROW_EMERALD_UNIFORM,
    ROW_GOLD_METAL,
    ROW_SHEER_KNIT,
    ROW_WHITE_FABRIC,
)

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
SPECMASK_SRC_DIR = REPO_ROOT / "renders" / "aaa_stage2_bakes" / "specmasks"
DESKTOP_SPECMASK_DIR = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Resources" / "Textures" / "SpecMasks"
STUDIO_SPECMASK_DIR = REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Resources" / "Textures" / "SpecMasks"
DEFAULT_VRM_PATH = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"

SPECMASK_TO_VRM_MATERIAL: Dict[str, str] = {
    "miyuki_uniform_specmask.png": "miyuki.uniform",
    "miyuki_outfit_dress_shirt_specmask.png": "miyuki.outfit_dress_shirt",
    "miyuki_outfit_cozy_knit_specmask.png": "miyuki.outfit_cozy_knit",
    "miyuki_outfit_crystal_idol_specmask.png": "miyuki.outfit_crystal_idol",
}

EXPECTED_SPECMASK_FILES: Tuple[str, ...] = (
    "miyuki_acc_glasses_frame_specmask.png",
    "miyuki_acc_headphones_body_specmask.png",
    "miyuki_boots_leather_specmask.png",
    "miyuki_crest_metallic_specmask.png",
    "miyuki_hairpin_metallic_specmask.png",
    "miyuki_outfit_cozy_knit_specmask.png",
    "miyuki_outfit_crystal_idol_specmask.png",
    "miyuki_outfit_dress_shirt_specmask.png",
    "miyuki_uniform_specmask.png",
)


def encode_ramp_row_alpha(row_id: int) -> int:
    """Encodes material row 0..7 cleanly at the center of bin r/9 so A >= 0.95 stays reserved for RGB fallback."""
    clamped = max(0, min(7, int(row_id)))
    return int(round(((clamped + 0.5) / 9.0) * 255.0))


def decode_ramp_row_alpha(alpha_u8: int) -> Optional[int]:
    """Decodes an encoded Ramp Row ID, or None if alpha >= 242 (material default fallback)."""
    a = alpha_u8 / 255.0
    if a >= 0.95:
        return None
    return max(0, min(7, int(a * 9.0)))


def extract_vrm_base_textures(vrm_path: Path, material_names: Sequence[str]) -> Dict[str, Image.Image]:
    """Reads baseColorTexture RGB images from a VRM/GLB file (strictly read-only)."""
    if not vrm_path.is_file():
        return {}
    data = vrm_path.read_bytes()
    if len(data) < 20 or data[:4] != b"glTF":
        return {}
    json_len = struct.unpack_from("<I", data, 12)[0]
    gltf = json.loads(data[20 : 20 + json_len].decode("utf-8"))
    bin_off = 20 + json_len
    bin_len = struct.unpack_from("<I", data, bin_off)[0]
    bin_data = data[bin_off + 8 : bin_off + 8 + bin_len]

    wanted = set(material_names)
    result: Dict[str, Image.Image] = {}
    for mat in gltf.get("materials", []):
        mname = mat.get("name", "")
        if mname not in wanted:
            continue
        bct = mat.get("pbrMetallicRoughness", {}).get("baseColorTexture")
        if not bct:
            continue
        tex = gltf["textures"][bct["index"]]
        img_def = gltf["images"][tex["source"]]
        bv = gltf["bufferViews"][img_def["bufferView"]]
        off = bv.get("byteOffset", 0)
        raw = bin_data[off : off + bv["byteLength"]]
        result[mname] = Image.open(io.BytesIO(raw)).convert("RGB")
    return result


def build_ramp_row_alpha_channel(
    specmask_name: str,
    rgb_arr: np.ndarray,
    albedo_img: Optional[Image.Image] = None,
) -> np.ndarray:
    """Computes uint8 alpha channel encoding per-pixel Ramp Row ID (0..7) without touching RGB."""
    h, w, _ = rgb_arr.shape
    metal_r = rgb_arr[:, :, 0]

    albedo_arr: Optional[np.ndarray] = None
    if albedo_img is not None:
        resized = albedo_img.resize((w, h), Image.Resampling.BILINEAR) if albedo_img.size != (w, h) else albedo_img
        albedo_arr = np.asarray(resized, dtype=np.float32) / 255.0
        r = albedo_arr[:, :, 0]
        g = albedo_arr[:, :, 1]
        b = albedo_arr[:, :, 2]
        lum = 0.2126 * r + 0.7152 * g + 0.0722 * b
        mx = np.maximum(np.maximum(r, g), b)
        mn = np.minimum(np.minimum(r, g), b)
        sat = (mx - mn) / np.maximum(1e-4, mx)

    if specmask_name == "miyuki_uniform_specmask.png":
        rows = np.full((h, w), ROW_EMERALD_UNIFORM, dtype=np.int32)
        if albedo_arr is not None:
            white_mask = (lum > 0.64) & (sat < 0.24)
            dark_mask = (lum < 0.22) & (sat < 0.35)
            rows[white_mask] = ROW_WHITE_FABRIC
            rows[dark_mask] = ROW_DARK_LEATHER
        rows[metal_r >= 115] = ROW_GOLD_METAL
    elif specmask_name == "miyuki_outfit_dress_shirt_specmask.png":
        rows = np.full((h, w), ROW_WHITE_FABRIC, dtype=np.int32)
        rows[metal_r >= 115] = ROW_GOLD_METAL
    elif specmask_name == "miyuki_outfit_cozy_knit_specmask.png":
        rows = np.full((h, w), ROW_SHEER_KNIT, dtype=np.int32)
        rows[metal_r >= 115] = ROW_GOLD_METAL
    elif specmask_name == "miyuki_outfit_crystal_idol_specmask.png":
        rows = np.full((h, w), ROW_CRYSTAL_IDOL, dtype=np.int32)
        if albedo_arr is not None:
            white_mask = (lum > 0.72) & (sat < 0.18)
            rows[white_mask] = ROW_WHITE_FABRIC
        rows[metal_r >= 115] = ROW_GOLD_METAL
    elif specmask_name == "miyuki_boots_leather_specmask.png":
        rows = np.full((h, w), ROW_DARK_LEATHER, dtype=np.int32)
        rows[metal_r >= 140] = ROW_GOLD_METAL
    elif specmask_name == "miyuki_acc_headphones_body_specmask.png":
        rows = np.full((h, w), ROW_DARK_LEATHER, dtype=np.int32)
        rows[metal_r >= 140] = ROW_GOLD_METAL
    else:
        # Crest, Hairpin, Glasses Frame -> metallic ramp row
        rows = np.full((h, w), ROW_GOLD_METAL, dtype=np.int32)

    alpha = np.zeros((h, w), dtype=np.uint8)
    for row_id in range(8):
        alpha[rows == row_id] = encode_ramp_row_alpha(row_id)
    return alpha


def upgrade_all_specmasks(
    src_dir: Path = SPECMASK_SRC_DIR,
    desktop_dir: Path = DESKTOP_SPECMASK_DIR,
    studio_dir: Path = STUDIO_SPECMASK_DIR,
    vrm_path: Path = DEFAULT_VRM_PATH,
    sync_unity: bool = True,
) -> Dict[str, Dict[str, float]]:
    if not src_dir.is_dir():
        raise FileNotFoundError(f"SpecMasks directory missing: {src_dir}")

    albedo_maps = extract_vrm_base_textures(vrm_path, list(SPECMASK_TO_VRM_MATERIAL.values()))
    summary: Dict[str, Dict[str, float]] = {}

    if sync_unity:
        desktop_dir.mkdir(parents=True, exist_ok=True)
        studio_dir.mkdir(parents=True, exist_ok=True)

    for fname in EXPECTED_SPECMASK_FILES:
        src_path = src_dir / fname
        if not src_path.is_file():
            raise FileNotFoundError(f"Expected SpecMask missing: {src_path}")

        with Image.open(src_path) as im:
            rgb_arr = np.asarray(im.convert("RGB"), dtype=np.uint8)

        mat_name = SPECMASK_TO_VRM_MATERIAL.get(fname)
        albedo_img = albedo_maps.get(mat_name) if mat_name else None
        alpha_arr = build_ramp_row_alpha_channel(fname, rgb_arr, albedo_img)

        rgba = np.dstack([rgb_arr, alpha_arr])
        out_img = Image.fromarray(rgba, mode="RGBA")
        out_img.save(src_path, format="PNG", compress_level=6)

        if sync_unity:
            shutil.copy2(src_path, desktop_dir / fname)
            shutil.copy2(src_path, studio_dir / fname)

        unique_vals, counts = np.unique(alpha_arr, return_counts=True)
        total = float(alpha_arr.size)
        summary[fname] = {
            f"row_{decode_ramp_row_alpha(int(v))}": round(float(c) / total * 100.0, 2)
            for v, c in zip(unique_vals, counts)
        }

    return summary


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Upgrade Miyuki ZZZ SpecMasks to backward-compatible 4-channel RGBA ILM masks.")
    parser.add_argument("--src-dir", type=Path, default=SPECMASK_SRC_DIR)
    parser.add_argument("--vrm", type=Path, default=DEFAULT_VRM_PATH)
    parser.add_argument("--no-sync", action="store_true", help="Do not copy upgraded masks to Desktop/Studio Assets.")
    args = parser.parse_args(argv)

    summary = upgrade_all_specmasks(
        src_dir=args.src_dir,
        vrm_path=args.vrm,
        sync_unity=not args.no_sync,
    )
    for fname, dist in summary.items():
        print(f"[LookDev ILM] {fname}: {dist}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
