"""Shared Blender 5.3 geometry, PBR texture synthesis, and Cycles OIDN GI bake utilities
for Miyuki's authored architectural stages (ModernLoft, CafeWindow, NightBalcony).

Coordinate contract:
  - All authored dimensions are specified in Unity world space (X right, Y up, Z toward camera).
  - u2b(x, y, z) = (-x, -z, y) pairs with UniGLTF reverseAxis=UnityZ + Blender glTF export_yup=True.
  - Standing/dance floors are placed strictly at Unity y = 0.000m.
"""

from __future__ import annotations

import math
import os
import shutil
import struct
import sys
import zlib
from typing import Sequence

_SCRIPTS_DIR = os.path.dirname(os.path.abspath(__file__))
if _SCRIPTS_DIR not in sys.path:
    sys.path.insert(0, _SCRIPTS_DIR)

from io_utils import clear_scene  # noqa: E402, F401

try:
    import bmesh
    import bpy
    from mathutils import Matrix, Vector
except ImportError:  # Allow importing pure-numpy GI math helpers outside Blender (e.g. pytest)
    bmesh = None  # type: ignore[assignment]
    bpy = None  # type: ignore[assignment]
    Matrix = None  # type: ignore[assignment]
    Vector = lambda *args, **kwargs: args  # type: ignore[assignment,misc]
import numpy as np


REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DESKTOP_MODELS_DIR = os.path.join(REPO_ROOT, "unity-miyuki-desktop", "Assets", "Models")
STUDIO_MODELS_DIR = os.path.join(REPO_ROOT, "unity-miyuki-studio", "Assets", "Models")
DESKTOP_STAGES_ART_DIR = os.path.join(REPO_ROOT, "unity-miyuki-desktop", "Assets", "Art", "Stages")
STUDIO_STAGES_ART_DIR = os.path.join(REPO_ROOT, "unity-miyuki-studio", "Assets", "Art", "Stages")


def u2b(x_u: float, y_u: float, z_u: float) -> Vector:
    return Vector((-x_u, -z_u, y_u))


def b2u(v_bl: Vector) -> Vector:
    return Vector((-v_bl.x, v_bl.z, -v_bl.y))


def save_png_numpy(path: str, arr_u8: np.ndarray) -> str:
    """Pure-Python + zlib PNG encoder (RGB or RGBA) requiring no PIL inside Blender."""
    h, w, c = arr_u8.shape
    color_type = 2 if c == 3 else 6
    rows = [b"\x00" + arr_u8[y].tobytes() for y in range(h)]
    raw = b"".join(rows)

    def chunk(tag: bytes, payload: bytes) -> bytes:
        return struct.pack(">I", len(payload)) + tag + payload + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, color_type, 0, 0, 0)
    idat = zlib.compress(raw, level=6)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b""))
    return path


def save_stage_texture_dual(stage_name: str, filename: str, arr_u8: np.ndarray) -> str:
    """Writes identical texture PNG to both Desktop & Studio Assets/Art/Stages/<stage_name>/."""
    desktop_path = os.path.join(DESKTOP_STAGES_ART_DIR, stage_name, filename)
    studio_path = os.path.join(STUDIO_STAGES_ART_DIR, stage_name, filename)
    save_png_numpy(desktop_path, arr_u8)
    save_png_numpy(studio_path, arr_u8)
    return desktop_path


def height_to_normal_u8(height: np.ndarray, strength: float = 2.4) -> np.ndarray:
    """Converts a tileable [0..1] float32 heightfield into a tangent-space OpenGL normal map."""
    gx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5 * strength
    gy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5 * strength
    nx = -gx
    ny = -gy
    nz = np.ones_like(height)
    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    rgb = np.stack([(nx * inv_len) * 0.5 + 0.5, (ny * inv_len) * 0.5 + 0.5, (nz * inv_len) * 0.5 + 0.5], axis=-1)
    return np.clip(rgb * 255.0, 0, 255).astype(np.uint8)


def _fbm_tileable(size: int, seed: int = 1, octaves: int = 4) -> np.ndarray:
    """Fast deterministic tileable multi-octave smooth noise in [0, 1]."""
    rng = np.random.default_rng(seed)
    acc = np.zeros((size, size), dtype=np.float32)
    amp = 0.5
    norm = 0.0
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32)
    for oc in range(octaves):
        freq = 4 * (2 ** oc)
        grid = rng.random((freq, freq), dtype=np.float32)
        u = (xx / size) * freq
        v = (yy / size) * freq
        x0 = np.floor(u).astype(np.int32) % freq
        y0 = np.floor(v).astype(np.int32) % freq
        x1 = (x0 + 1) % freq
        y1 = (y0 + 1) % freq
        fx = u - np.floor(u)
        fy = v - np.floor(v)
        sx = fx * fx * (3.0 - 2.0 * fx)
        sy = fy * fy * (3.0 - 2.0 * fy)
        c00 = grid[y0, x0]
        c10 = grid[y0, x1]
        c01 = grid[y1, x0]
        c11 = grid[y1, x1]
        n = (c00 * (1 - sx) + c10 * sx) * (1 - sy) + (c01 * (1 - sx) + c11 * sx) * sy
        acc += n * amp
        norm += amp
        amp *= 0.5
    return acc / max(1e-5, norm)


def pack_metallic_ao_smooth_u8(metallic: np.ndarray, ao: np.ndarray, smoothness: np.ndarray) -> np.ndarray:
    """Packs R=Metallic, G=AO, B=0, A=Smoothness RGBA PNG for MiyukiArchitecturalStage."""
    rgba = np.stack([metallic, ao, np.zeros_like(metallic), smoothness], axis=-1)
    return np.clip(rgba * 255.0, 0, 255).astype(np.uint8)


def gen_parquet_pbr(stage_name: str, prefix: str, tint=(0.64, 0.45, 0.29), size: int = 512) -> dict[str, str]:
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) / size
    cols, rows = 8.0, 4.0
    col_id = np.floor(xx * cols)
    stagger = (col_id % 2) * 0.5
    row_id = np.floor(yy * rows + stagger)
    u = (xx * cols) % 1.0
    v = (yy * rows + stagger) % 1.0

    seam_u = np.minimum(u, 1.0 - u)
    seam_v = np.minimum(v, 1.0 - v)
    seam_mask = np.clip(np.minimum(seam_u * 42.0, seam_v * 24.0), 0.0, 1.0)

    plank_hash = np.sin(col_id * 127.1 + row_id * 311.7) * 43758.5453
    plank_hash = plank_hash - np.floor(plank_hash)

    noise = _fbm_tileable(size, seed=11, octaves=4)
    grain = 0.5 + 0.5 * np.sin((u * 18.0 + noise * 4.5 + plank_hash * 7.0) * math.pi * 2.0)
    fine = _fbm_tileable(size, seed=29, octaves=3)

    base = np.zeros((size, size, 3), dtype=np.float32)
    tone = (0.82 + 0.26 * plank_hash) * (0.88 + 0.14 * grain) * (0.94 + 0.08 * fine)
    for ch in range(3):
        base[:, :, ch] = tint[ch] * tone * (0.38 + 0.62 * seam_mask)

    height = seam_mask * (0.65 + 0.22 * grain + 0.13 * fine)
    ao = 0.52 + 0.48 * seam_mask
    smooth = (0.18 + 0.44 * seam_mask) * (0.88 + 0.16 * (1.0 - grain))
    met = np.zeros((size, size), dtype=np.float32)

    return {
        "albedo": save_stage_texture_dual(stage_name, f"{prefix}_Albedo.png", np.clip(base * 255, 0, 255).astype(np.uint8)),
        "normal": save_stage_texture_dual(stage_name, f"{prefix}_Normal.png", height_to_normal_u8(height, 2.8)),
        "mas": save_stage_texture_dual(stage_name, f"{prefix}_MAS.png", pack_metallic_ao_smooth_u8(met, ao, smooth)),
    }


def gen_brick_pbr(stage_name: str, prefix: str, size: int = 512) -> dict[str, str]:
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) / size
    rows, cols = 12.0, 6.0
    row_id = np.floor(yy * rows)
    stagger = (row_id % 2) * 0.5
    col_id = np.floor(xx * cols + stagger)
    u = (xx * cols + stagger) % 1.0
    v = (yy * rows) % 1.0

    mortar_u = np.minimum(u, 1.0 - u)
    mortar_v = np.minimum(v, 1.0 - v)
    brick_mask = np.clip(np.minimum((mortar_u - 0.025) * 32.0, (mortar_v - 0.055) * 20.0), 0.0, 1.0)

    bhash = np.sin(col_id * 91.7 + row_id * 271.3) * 19381.41
    bhash = bhash - np.floor(bhash)
    n1 = _fbm_tileable(size, seed=37, octaves=4)
    n2 = _fbm_tileable(size, seed=41, octaves=3)

    brick_col = np.stack([
        0.48 + 0.16 * bhash + 0.08 * n1,
        0.25 + 0.08 * bhash + 0.05 * n1,
        0.19 + 0.06 * bhash + 0.04 * n2,
    ], axis=-1)
    mortar_col = np.stack([
        0.44 + 0.06 * n2,
        0.41 + 0.06 * n2,
        0.37 + 0.05 * n2,
    ], axis=-1)
    base = mortar_col * (1.0 - brick_mask[:, :, None]) + brick_col * brick_mask[:, :, None]

    height = brick_mask * (0.72 + 0.28 * n1) + (1.0 - brick_mask) * (0.20 + 0.12 * n2)
    ao = 0.56 + 0.44 * brick_mask
    smooth = 0.16 + 0.16 * brick_mask * n2
    met = np.zeros((size, size), dtype=np.float32)

    return {
        "albedo": save_stage_texture_dual(stage_name, f"{prefix}_Albedo.png", np.clip(base * 255, 0, 255).astype(np.uint8)),
        "normal": save_stage_texture_dual(stage_name, f"{prefix}_Normal.png", height_to_normal_u8(height, 3.8)),
        "mas": save_stage_texture_dual(stage_name, f"{prefix}_MAS.png", pack_metallic_ao_smooth_u8(met, ao, smooth)),
    }


def gen_plaster_pbr(stage_name: str, prefix: str, tint=(0.82, 0.78, 0.73), size: int = 512) -> dict[str, str]:
    n1 = _fbm_tileable(size, seed=53, octaves=4)
    n2 = _fbm_tileable(size, seed=67, octaves=3)
    base = np.zeros((size, size, 3), dtype=np.float32)
    mod = 0.90 + 0.14 * n1 + 0.05 * n2
    for ch in range(3):
        base[:, :, ch] = tint[ch] * mod
    height = 0.5 + 0.35 * n1 + 0.15 * n2
    ao = 0.85 + 0.15 * n1
    smooth = 0.22 + 0.14 * n2
    met = np.zeros((size, size), dtype=np.float32)
    return {
        "albedo": save_stage_texture_dual(stage_name, f"{prefix}_Albedo.png", np.clip(base * 255, 0, 255).astype(np.uint8)),
        "normal": save_stage_texture_dual(stage_name, f"{prefix}_Normal.png", height_to_normal_u8(height, 1.4)),
        "mas": save_stage_texture_dual(stage_name, f"{prefix}_MAS.png", pack_metallic_ao_smooth_u8(met, ao, smooth)),
    }


def gen_slate_paver_pbr(stage_name: str, prefix: str, tint=(0.24, 0.27, 0.33), size: int = 512) -> dict[str, str]:
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) / size
    grid_n = 4.0
    row_id = np.floor(yy * grid_n)
    stagger = (row_id % 2) * 0.5
    col_id = np.floor(xx * grid_n + stagger)
    u = (xx * grid_n + stagger) % 1.0
    v = (yy * grid_n) % 1.0

    edge = np.minimum(np.minimum(u, 1.0 - u), np.minimum(v, 1.0 - v))
    tile_mask = np.clip((edge - 0.018) * 35.0, 0.0, 1.0)
    thash = np.sin(col_id * 53.1 + row_id * 197.9) * 31991.7
    thash = thash - np.floor(thash)
    n1 = _fbm_tileable(size, seed=71, octaves=4)
    n2 = _fbm_tileable(size, seed=83, octaves=3)

    base = np.zeros((size, size, 3), dtype=np.float32)
    tone = (0.82 + 0.24 * thash) * (0.86 + 0.22 * n1)
    for ch in range(3):
        base[:, :, ch] = tint[ch] * tone * (0.42 + 0.58 * tile_mask)

    height = tile_mask * (0.68 + 0.24 * n1 + 0.08 * n2)
    ao = 0.54 + 0.46 * tile_mask
    # Subtle evening dew sheen variation across slate pavers
    smooth = (0.16 + 0.42 * tile_mask) * (0.72 + 0.42 * n2)
    met = np.full((size, size), 0.05, dtype=np.float32)
    return {
        "albedo": save_stage_texture_dual(stage_name, f"{prefix}_Albedo.png", np.clip(base * 255, 0, 255).astype(np.uint8)),
        "normal": save_stage_texture_dual(stage_name, f"{prefix}_Normal.png", height_to_normal_u8(height, 2.9)),
        "mas": save_stage_texture_dual(stage_name, f"{prefix}_MAS.png", pack_metallic_ao_smooth_u8(met, ao, smooth)),
    }


def gen_fabric_pbr(stage_name: str, prefix: str, tint=(0.82, 0.78, 0.72), size: int = 256) -> dict[str, str]:
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) / size
    warp = 0.5 + 0.5 * np.sin(xx * math.pi * 64.0)
    weft = 0.5 + 0.5 * np.sin(yy * math.pi * 64.0)
    weave = 0.55 * warp + 0.45 * weft
    n = _fbm_tileable(size, seed=97, octaves=3)
    base = np.zeros((size, size, 3), dtype=np.float32)
    mod = 0.86 + 0.14 * weave + 0.08 * (n - 0.5)
    for ch in range(3):
        base[:, :, ch] = tint[ch] * mod
    height = 0.45 + 0.35 * weave + 0.20 * n
    ao = 0.78 + 0.22 * weave
    smooth = np.full((size, size), 0.14, dtype=np.float32)
    met = np.zeros((size, size), dtype=np.float32)
    return {
        "albedo": save_stage_texture_dual(stage_name, f"{prefix}_Albedo.png", np.clip(base * 255, 0, 255).astype(np.uint8)),
        "normal": save_stage_texture_dual(stage_name, f"{prefix}_Normal.png", height_to_normal_u8(height, 2.0)),
        "mas": save_stage_texture_dual(stage_name, f"{prefix}_MAS.png", pack_metallic_ao_smooth_u8(met, ao, smooth)),
    }


def generate_procedural_vista_panorama(
    mode: str = "Night",
    stage_theme: str = "loft",
    width: int = 1024,
    height: int = 576,
) -> np.ndarray:
    """Procedural painterly fallback anime cityscape panorama (zero uniform dot grids):
    layered sky gradient, atmospheric haze, varied silhouettes with gables/spires,
    and organic warm window clusters + distant bokeh lights."""
    yy, xx = np.mgrid[0:height, 0:width].astype(np.float32)
    u = xx / max(1, width - 1)
    v = 1.0 - yy / max(1, height - 1)  # v=0 bottom, v=1 top

    if mode == "Day":
        sky_top = np.array([0.24, 0.56, 0.92], dtype=np.float32)
        sky_mid = np.array([0.56, 0.78, 0.97], dtype=np.float32)
        sky_hor = np.array([0.96, 0.93, 0.85], dtype=np.float32)
        far_col = np.array([0.56, 0.66, 0.78], dtype=np.float32)
        mid_col = np.array([0.36, 0.44, 0.56], dtype=np.float32)
        near_col = np.array([0.24, 0.29, 0.38], dtype=np.float32)
        win_strength = 0.14
    elif mode == "Sunset":
        sky_top = np.array([0.24, 0.20, 0.46], dtype=np.float32)
        sky_mid = np.array([0.84, 0.46, 0.52], dtype=np.float32)
        sky_hor = np.array([1.00, 0.72, 0.42], dtype=np.float32)
        far_col = np.array([0.46, 0.34, 0.46], dtype=np.float32)
        mid_col = np.array([0.26, 0.21, 0.32], dtype=np.float32)
        near_col = np.array([0.15, 0.13, 0.22], dtype=np.float32)
        win_strength = 0.72
    else:
        sky_top = np.array([0.05, 0.08, 0.20], dtype=np.float32)
        sky_mid = np.array([0.11, 0.17, 0.36], dtype=np.float32)
        sky_hor = np.array([0.24, 0.31, 0.54], dtype=np.float32)
        far_col = np.array([0.13, 0.18, 0.32], dtype=np.float32)
        mid_col = np.array([0.09, 0.12, 0.24], dtype=np.float32)
        near_col = np.array([0.06, 0.08, 0.16], dtype=np.float32)
        win_strength = 0.95

    # Smooth 3-stop anime sky gradient + wispy cloud bands
    t_low = np.clip((v - 0.25) / 0.35, 0.0, 1.0)[:, :, None]
    t_hi = np.clip((v - 0.55) / 0.45, 0.0, 1.0)[:, :, None]
    sky = sky_hor * (1.0 - t_low) + sky_mid * t_low
    sky = sky * (1.0 - t_hi) + sky_top * t_hi

    cloud_wave = (
        np.sin(u * 11.0 + 0.7) * np.cos(v * 9.0 - 0.5)
        + 0.45 * np.sin(u * 23.0 - v * 7.0 + 1.3)
        + 0.25 * np.cos(u * 37.0 + v * 13.0)
    )
    cloud_mask = np.clip((cloud_wave - 0.18) * 1.15, 0.0, 1.0) * np.clip((v - 0.34) / 0.18, 0.0, 1.0) * np.clip((0.94 - v) / 0.24, 0.0, 1.0)
    cloud_tint = np.array([1.0, 0.97, 0.94] if mode == "Day" else ([1.0, 0.76, 0.58] if mode == "Sunset" else [0.24, 0.32, 0.52]), dtype=np.float32)
    rgb = sky * (1.0 - cloud_mask[:, :, None] * 0.42) + cloud_tint[None, None, :] * (cloud_mask[:, :, None] * 0.42)

    # 3 atmospheric depth silhouette bands with varied roof profiles (setbacks, gables, spires)
    seed_offset = {"loft": 17, "cafe": 43, "balcony": 79}.get(stage_theme, 17)
    rng = np.random.default_rng(seed_offset)
    horizon_scale = 0.42 if stage_theme == "cafe" else (0.34 if stage_theme == "balcony" else 0.38)
    layers = [
        (36, 0.20, horizon_scale + 0.16, far_col, 0.55),
        (26, 0.16, horizon_scale + 0.08, mid_col, 0.30),
        (18, 0.10, horizon_scale - 0.02, near_col, 0.12),
    ]
    for n_bldg, h_min, h_max, bcol, haze_mix in layers:
        edges = np.linspace(0.0, 1.0, n_bldg + 1)
        layer_mask = np.zeros((height, width), dtype=np.float32)
        for bi in range(n_bldg):
            x0, x1 = edges[bi], edges[bi + 1]
            bh = float(rng.uniform(h_min, h_max))
            in_x = (u >= x0) & (u <= x1)
            local_x = np.clip((u - x0) / max(1e-4, x1 - x0), 0.0, 1.0)
            if stage_theme == "cafe" and (bi % 2 == 0):
                # Pitched European/Tokyo townhouse gable
                roof = bh - 0.055 * np.abs(local_x - 0.5) * 2.0
            elif bi % 5 == 0:
                # Stepped tower with slender penthouse setback
                roof = np.where(np.abs(local_x - 0.5) < 0.22, bh + 0.05, bh)
            else:
                roof = bh
            b_mask = (in_x & (v <= roof)).astype(np.float32)
            layer_mask = np.maximum(layer_mask, b_mask)
            # Soft organic window accents (irregular clusters, never uniform grids)
            if win_strength > 0.2 and bi % 3 != 1:
                cx_w = float(rng.uniform(x0 + 0.006, max(x0 + 0.007, x1 - 0.006)))
                cy_w = float(rng.uniform(0.08, max(0.09, bh - 0.04)))
                rad = float(rng.uniform(0.004, 0.011))
                glow = np.exp(-(((u - cx_w) / rad) ** 2 + ((v - cy_w) / (rad * 1.4)) ** 2))
                w_col = np.array([1.0, 0.80, 0.44] if (bi % 4 != 0) else [0.64, 0.88, 1.0], dtype=np.float32)
                rgb += glow[:, :, None] * w_col[None, None, :] * (win_strength * 0.65 * (1.0 - haze_mix))

        shaded = bcol[None, None, :] * (1.0 - haze_mix * 0.55) + sky_hor[None, None, :] * (haze_mix * 0.55)
        rgb = rgb * (1.0 - layer_mask[:, :, None]) + shaded * layer_mask[:, :, None]

    # Soft atmospheric horizon mist glow + lower street-level city glow + distant circular bokeh orbs
    mist = np.exp(-((v - (horizon_scale * 0.72)) / 0.12) ** 2)[:, :, None]
    rgb = rgb * (1.0 - mist * 0.30) + sky_hor[None, None, :] * (mist * 0.30)
    if mode == "Night":
        city_glow = np.exp(-((v - 0.10) / 0.18) ** 2)[:, :, None]
        rgb += city_glow * np.array([0.16, 0.11, 0.06], dtype=np.float32)[None, None, :]
    for _ in range(36):
        bx = float(rng.uniform(0.04, 0.96))
        by = float(rng.uniform(0.03, horizon_scale + 0.06))
        br = float(rng.uniform(0.006, 0.016))
        bokeh = np.exp(-(((u - bx) / br) ** 2 + ((v - by) / (br * 1.78)) ** 2))
        tint = np.array([1.0, 0.82, 0.46] if rng.random() > 0.25 else [0.68, 0.88, 1.0], dtype=np.float32)
        rgb += bokeh[:, :, None] * tint[None, None, :] * (0.52 * win_strength)

    return np.clip(rgb * 255.0, 0, 255).astype(np.uint8)


def ensure_stage_vista_panoramas(
    stage_name: str,
    prefix: str,
    compat_emissive_name: str,
    stage_theme: str = "loft",
    compat_mode: str = "Night",
) -> dict[str, str]:
    """Preserves curated high-res painted Day/Sunset/Night anime panoramas with Desktop/Studio SHA-256 parity,
    falling back to procedural painterly synthesis only if a vista PNG is missing."""
    out: dict[str, str] = {}
    for mode in ("Day", "Sunset", "Night"):
        fname = f"{prefix}_Vista_{mode}.png"
        d_path = os.path.join(DESKTOP_STAGES_ART_DIR, stage_name, fname)
        s_path = os.path.join(STUDIO_STAGES_ART_DIR, stage_name, fname)
        if os.path.isfile(d_path):
            os.makedirs(os.path.dirname(s_path), exist_ok=True)
            shutil.copy2(d_path, s_path)
            out[mode] = d_path
        elif os.path.isfile(s_path):
            os.makedirs(os.path.dirname(d_path), exist_ok=True)
            shutil.copy2(s_path, d_path)
            out[mode] = d_path
        else:
            arr = generate_procedural_vista_panorama(mode=mode, stage_theme=stage_theme)
            out[mode] = save_stage_texture_dual(stage_name, fname, arr)

    # Keep legacy compat emissive filename synced cleanly (never reverting to dot-grid boxes)
    d_em = os.path.join(DESKTOP_STAGES_ART_DIR, stage_name, compat_emissive_name)
    s_em = os.path.join(STUDIO_STAGES_ART_DIR, stage_name, compat_emissive_name)
    if os.path.isfile(d_em):
        os.makedirs(os.path.dirname(s_em), exist_ok=True)
        shutil.copy2(d_em, s_em)
        out["compat_emissive"] = d_em
    else:
        src_vista = out.get(compat_mode, out["Night"])
        os.makedirs(os.path.dirname(d_em), exist_ok=True)
        os.makedirs(os.path.dirname(s_em), exist_ok=True)
        shutil.copy2(src_vista, d_em)
        shutil.copy2(src_vista, s_em)
        out["compat_emissive"] = d_em
    return out


def make_pbr_mat(
    name: str,
    color=(0.75, 0.75, 0.75, 1.0),
    metallic: float = 0.0,
    roughness: float = 0.55,
    emission=(0.0, 0.0, 0.0),
    emission_strength: float = 0.0,
) -> bpy.types.Material:
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], color[3] if len(color) > 3 else 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        if emission_strength > 0.0:
            if "Emission Color" in bsdf.inputs:
                bsdf.inputs["Emission Color"].default_value = (emission[0], emission[1], emission[2], 1.0)
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def _orient_face_normal_bl(face, desired_dir_bl: Vector) -> None:
    face.normal_update()
    if desired_dir_bl.length_squared > 1e-8 and face.normal.dot(desired_dir_bl) < 0.0:
        face.normal_flip()


orient_face_normal_bl = _orient_face_normal_bl


def _box_project_uv(bm, uv_layer, faces, uv_scale: float = 1.0) -> None:
    for f in faces:
        f.normal_update()
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in f.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                loop[uv_layer].uv = (co.x * uv_scale, co.y * uv_scale)
            elif ax >= ay:
                loop[uv_layer].uv = (co.y * uv_scale, co.z * uv_scale)
            else:
                loop[uv_layer].uv = (co.x * uv_scale, co.z * uv_scale)


def add_beveled_box_u(
    bm,
    uv_layer,
    mat_idx: int,
    pmin_u: Vector,
    pmax_u: Vector,
    bevel: float = 0.008,
    segments: int = 2,
    uv_scale: float = 1.0,
    smooth: bool = False,
) -> list:
    b0 = u2b(pmin_u.x, pmin_u.y, pmin_u.z)
    b1 = u2b(pmax_u.x, pmax_u.y, pmax_u.z)
    lo = Vector((min(b0.x, b1.x), min(b0.y, b1.y), min(b0.z, b1.z)))
    hi = Vector((max(b0.x, b1.x), max(b0.y, b1.y), max(b0.z, b1.z)))
    size = hi - lo
    center = (lo + hi) * 0.5
    existing_faces = set(bm.faces)
    mat = Matrix.Translation(center) @ Matrix.Diagonal((size.x, size.y, size.z, 1.0))
    ret = bmesh.ops.create_cube(bm, size=1.0, matrix=mat)
    verts = ret["verts"]
    edges = list({e for v in verts for e in v.link_edges})
    if bevel > 0.0005 and min(size.x, size.y, size.z) > bevel * 2.4:
        bmesh.ops.bevel(
            bm,
            geom=edges,
            offset=bevel,
            offset_type="OFFSET",
            segments=segments,
            profile=0.5,
            affect="EDGES",
            clamp_overlap=True,
        )
    # Capture ALL newly created faces (both shrunken flat faces and bevel strips!)
    faces = [f for f in bm.faces if f.is_valid and f not in existing_faces]
    for f in faces:
        f.material_index = mat_idx
        f.smooth = smooth
    _box_project_uv(bm, uv_layer, faces, uv_scale=uv_scale)
    return faces


def add_cylinder_u(
    bm,
    uv_layer,
    mat_idx: int,
    base_center_u: Vector,
    r_bottom: float,
    r_top: float,
    height: float,
    segs: int = 24,
    smooth: bool = True,
    *,
    cap_ends: bool = True,
    radial_top_uv: bool | None = None,
    col_layer=None,
    outline_alpha: float = 1.0,
) -> list:
    c_bl = u2b(base_center_u.x, base_center_u.y + height * 0.5, base_center_u.z)
    ret = bmesh.ops.create_cone(
        bm,
        cap_ends=cap_ends,
        cap_tris=False,
        segments=segs,
        radius1=r_bottom,
        radius2=r_top,
        depth=height,
        matrix=Matrix.Translation(c_bl),
    )
    faces = list({f for v in ret["verts"] for f in v.link_faces})
    for f in faces:
        f.material_index = mat_idx
        f.smooth = smooth
    if radial_top_uv is None and col_layer is None:
        _box_project_uv(bm, uv_layer, faces, uv_scale=2.0)
    else:
        max_d = max(0.01, 2.0 * max(r_bottom, r_top))
        for f in faces:
            for loop in f.loops:
                co = loop.vert.co
                if radial_top_uv:
                    loop[uv_layer].uv = (
                        0.5 + (co.x - c_bl.x) / max_d,
                        0.5 + (co.y - c_bl.y) / max_d,
                    )
                else:
                    loop[uv_layer].uv = (
                        0.5 + (co.x - c_bl.x) / max_d,
                        (co.z - (c_bl.z - height * 0.5)) / max(0.01, height),
                    )
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
    return faces


def add_lathe_u(
    bm,
    uv_layer,
    mat_idx: int,
    base_u: Vector,
    profile: Sequence[tuple[float, float]],
    segs: int = 28,
    cap_bottom: bool = True,
    cap_top: bool = True,
    smooth: bool = True,
    *,
    col_layer=None,
    outline_alpha: float = 1.0,
    radial_cap_uv: bool = False,
) -> list:
    """Revolves a (radius, y_offset) profile in Unity coords around vertical Y axis."""
    rings = []
    max_r = max(1e-4, max(r for r, _ in profile))
    for r, y_off in profile:
        ring = []
        for s in range(segs):
            ang = (s / segs) * math.pi * 2.0
            px = base_u.x + math.cos(ang) * r
            pz = base_u.z + math.sin(ang) * r
            py = base_u.y + y_off
            ring.append(bm.verts.new(u2b(px, py, pz)))
        rings.append((ring, y_off))

    faces = []
    for i in range(len(rings) - 1):
        r0, y0 = rings[i]
        r1, y1 = rings[i + 1]
        v0 = i / max(1, len(rings) - 1)
        v1 = (i + 1) / max(1, len(rings) - 1)
        for s in range(segs):
            sn = (s + 1) % segs
            f = bm.faces.new([r0[s], r0[sn], r1[sn], r1[s]])
            f.material_index = mat_idx
            f.smooth = smooth
            # Outward radial check
            mid_ang = ((s + 0.5) / segs) * math.pi * 2.0
            out_bl = u2b(math.cos(mid_ang), 0.0, math.sin(mid_ang))
            _orient_face_normal_bl(f, out_bl)
            u0, u1 = s / segs, (s + 1) / segs
            for li, loop in enumerate(f.loops):
                loop[uv_layer].uv = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)][li]
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
            faces.append(f)

    if cap_bottom and profile[0][0] > 1e-4:
        f = bm.faces.new(list(rings[0][0]))
        f.material_index = mat_idx
        _orient_face_normal_bl(f, Vector((0, 0, -1)))
        for loop in f.loops:
            if radial_cap_uv:
                pu = b2u(loop.vert.co)
                loop[uv_layer].uv = (0.5 + (pu.x - base_u.x) / (2.0 * max_r), 0.5 + (pu.z - base_u.z) / (2.0 * max_r))
            else:
                loop[uv_layer].uv = (0.5, 0.0)
            if col_layer is not None:
                loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
        faces.append(f)
    if cap_top and profile[-1][0] > 1e-4:
        f = bm.faces.new(list(reversed(rings[-1][0])))
        f.material_index = mat_idx
        f.smooth = smooth
        _orient_face_normal_bl(f, Vector((0, 0, 1)))
        for loop in f.loops:
            if radial_cap_uv:
                pu = b2u(loop.vert.co)
                loop[uv_layer].uv = (0.5 + (pu.x - base_u.x) / (2.0 * max_r), 0.5 + (pu.z - base_u.z) / (2.0 * max_r))
            else:
                loop[uv_layer].uv = (0.5, 1.0)
            if col_layer is not None:
                loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
        faces.append(f)
    return faces


def add_curved_tube_u(
    bm,
    uv_layer,
    mat_idx: int,
    pts_u: Sequence[Vector],
    radii: Sequence[float],
    segs: int = 12,
    cap_ends: bool = True,
    *,
    cap_end: bool | None = None,
    uv_box: tuple[float, float, float, float] = (0.0, 0.0, 1.0, 1.0),
    col_layer=None,
    outline_alpha: float = 1.0,
) -> list:
    do_cap = cap_ends if cap_end is None else cap_end
    pts_bl = [u2b(p.x, p.y, p.z) for p in pts_u]
    rings = []
    prev_up = Vector((0.0, 0.0, 1.0))
    for i, p in enumerate(pts_bl):
        if i == 0:
            tan = (pts_bl[1] - pts_bl[0]).normalized()
        elif i == len(pts_bl) - 1:
            tan = (pts_bl[-1] - pts_bl[-2]).normalized()
        else:
            tan = (pts_bl[i + 1] - pts_bl[i - 1]).normalized()
        if abs(tan.dot(prev_up)) > 0.95:
            prev_up = Vector((1.0, 0.0, 0.0))
        side = tan.cross(prev_up).normalized()
        up = side.cross(tan).normalized()
        prev_up = up
        r = radii[i]
        ring = []
        for s in range(segs):
            ang = (s / segs) * math.pi * 2.0
            offset = (side * math.cos(ang) + up * math.sin(ang)) * r
            ring.append(bm.verts.new(p + offset))
        rings.append(ring)

    u0_b, v0_b, u1_b, v1_b = uv_box
    u_mid, v_mid = 0.5 * (u0_b + u1_b), 0.5 * (v0_b + v1_b)
    n_seg_len = max(1, len(rings) - 1) if uv_box != (0.0, 0.0, 1.0, 1.0) or col_layer is not None else len(rings)
    faces = []
    for i in range(len(rings) - 1):
        r0, r1 = rings[i], rings[i + 1]
        va = v0_b + (i / n_seg_len) * (v1_b - v0_b)
        vb = v0_b + ((i + 1) / n_seg_len) * (v1_b - v0_b)
        for s in range(segs):
            sn = (s + 1) % segs
            ua = u0_b + (s / segs) * (u1_b - u0_b)
            ub = u0_b + ((s + 1) / segs) * (u1_b - u0_b)
            f = bm.faces.new([r0[s], r0[sn], r1[sn], r1[s]])
            f.material_index = mat_idx
            f.smooth = True
            for li, loop in enumerate(f.loops):
                loop[uv_layer].uv = [(ua, va), (ub, va), (ub, vb), (ua, vb)][li]
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
            faces.append(f)
    if do_cap and len(rings) > 0:
        for ring_verts in (list(reversed(rings[0])), list(rings[-1])):
            fc = bm.faces.new(ring_verts)
            fc.material_index = mat_idx
            fc.smooth = True
            for loop in fc.loops:
                loop[uv_layer].uv = (u_mid, v_mid)
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
            faces.append(fc)
    return faces


def add_arched_leaf_u(
    bm,
    uv_layer,
    mat_idx: int,
    origin_u: Vector,
    yaw_deg: float,
    pitch_deg: float,
    length: float,
    max_width: float,
    n_len: int = 5,
) -> list:
    yaw = math.radians(yaw_deg)
    pitch = math.radians(pitch_deg)
    fwd = Vector((math.cos(yaw) * math.cos(pitch), math.sin(pitch), math.sin(yaw) * math.cos(pitch)))
    right = Vector((-math.sin(yaw), 0.0, math.cos(yaw)))
    up = right.cross(fwd).normalized()

    rows = []
    for i in range(n_len + 1):
        t = i / n_len
        droop = -0.22 * length * (t * t)
        center = origin_u + fwd * (t * length) + Vector((0.0, droop, 0.0))
        half_w = max_width * 0.5 * math.sin(math.pow(t, 0.72) * math.pi)
        half_w = max(0.002, half_w)
        v_l = bm.verts.new(u2b(*(center - right * half_w + up * (half_w * 0.12))))
        v_c = bm.verts.new(u2b(*(center - up * (half_w * 0.06))))
        v_r = bm.verts.new(u2b(*(center + right * half_w + up * (half_w * 0.12))))
        rows.append((v_l, v_c, v_r, t))

    faces = []
    for i in range(n_len):
        l0, c0, r0, t0 = rows[i]
        l1, c1, r1, t1 = rows[i + 1]
        for quad, uvs in [
            ([l0, c0, c1, l1], [(0.0, t0), (0.5, t0), (0.5, t1), (0.0, t1)]),
            ([c0, r0, r1, c1], [(0.5, t0), (1.0, t0), (1.0, t1), (0.5, t1)]),
        ]:
            f = bm.faces.new(quad)
            f.material_index = mat_idx
            f.smooth = True
            for li, loop in enumerate(f.loops):
                loop[uv_layer].uv = uvs[li]
            faces.append(f)
    return faces


def add_uv_sphere_u(
    bm,
    uv_layer,
    mat_idx: int,
    center_u: Vector,
    radius: float,
    scale_u: Vector = Vector((1, 1, 1)),
    segs: int = 16,
    rings: int = 10,
) -> list:
    c_bl = u2b(center_u.x, center_u.y, center_u.z)
    mat = Matrix.Translation(c_bl) @ Matrix.Diagonal((scale_u.x, scale_u.z, scale_u.y, 1.0))
    ret = bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=radius, matrix=mat)
    faces = list({f for v in ret["verts"] for f in v.link_faces})
    for f in faces:
        f.material_index = mat_idx
        f.smooth = True
    _box_project_uv(bm, uv_layer, faces, uv_scale=2.0)
    return faces


def add_quad_u(
    bm,
    uv_layer,
    mat_idx: int,
    p0_u: Vector,
    p1_u: Vector,
    p2_u: Vector,
    p3_u: Vector,
    normal_hint_u: Vector | None = None,
    *,
    uv_min: tuple[float, float] = (0.0, 0.0),
    uv_max: tuple[float, float] = (1.0, 1.0),
    col_layer=None,
    outline_alpha: float = 1.0,
):
    vs = [bm.verts.new(u2b(p.x, p.y, p.z)) for p in (p0_u, p1_u, p2_u, p3_u)]
    uv_map = {
        vs[0]: (uv_min[0], uv_min[1]),
        vs[1]: (uv_max[0], uv_min[1]),
        vs[2]: (uv_max[0], uv_max[1]),
        vs[3]: (uv_min[0], uv_max[1]),
    }
    f = bm.faces.new(vs)
    f.material_index = mat_idx
    if normal_hint_u is not None:
        _orient_face_normal_bl(f, u2b(normal_hint_u.x, normal_hint_u.y, normal_hint_u.z))
    for loop in f.loops:
        loop[uv_layer].uv = uv_map[loop.vert]
        if col_layer is not None:
            loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
    return f


def add_curved_vista_arc_u(
    bm,
    uv_layer,
    mat_idx: int,
    center_u: Vector,
    radius: float,
    y_min: float,
    y_max: float,
    half_angle_deg: float = 56.0,
    segs_u: int = 32,
    segs_v: int = 6,
) -> list:
    """Creates a smooth concave panoramic cyclorama arc facing +Z toward the camera.
    Maps u=0 at screen-left (+X) to u=1 at screen-right (-X), v=0 bottom to v=1 top
    so 16:9 painted anime panoramas display upright and un-mirrored."""
    half_rad = math.radians(half_angle_deg)
    grid = []
    for iv in range(segs_v + 1):
        tv = iv / segs_v
        yu = y_min + tv * (y_max - y_min)
        row = []
        for iu in range(segs_u + 1):
            tu = iu / segs_u
            # +half_rad (+X, screen left) -> -half_rad (-X, screen right)
            ang = half_rad * (1.0 - 2.0 * tu)
            xu = center_u.x + math.sin(ang) * radius
            zu = center_u.z - math.cos(ang) * radius
            vtx = bm.verts.new(u2b(xu, yu, zu))
            row.append((vtx, tu, tv, ang))
        grid.append(row)

    faces = []
    for iv in range(segs_v):
        for iu in range(segs_u):
            v00, u00, tv00, a00 = grid[iv][iu]
            v10, u10, tv10, a10 = grid[iv][iu + 1]
            v11, u11, tv11, a11 = grid[iv + 1][iu + 1]
            v01, u01, tv01, a01 = grid[iv + 1][iu]
            uv_map = {v00: (u00, tv00), v10: (u10, tv10), v11: (u11, tv11), v01: (u01, tv01)}
            f = bm.faces.new([v00, v10, v11, v01])
            f.material_index = mat_idx
            f.smooth = True
            mid_ang = 0.5 * (a00 + a10)
            inward_u = Vector((-math.sin(mid_ang), 0.0, math.cos(mid_ang)))
            _orient_face_normal_bl(f, u2b(inward_u.x, inward_u.y, inward_u.z))
            for loop in f.loops:
                loop[uv_layer].uv = uv_map[loop.vert]
            faces.append(f)
    return faces


def add_sheer_curtain_drape_u(
    bm,
    uv_layer,
    mat_idx: int,
    x_start: float,
    x_end: float,
    y_bottom: float,
    y_top: float,
    z_plane: float,
    pleats: int = 6,
    amp: float = 0.030,
    nx: int = 20,
    ny: int = 24,
    pinch_side: float = 0.0,
) -> list:
    """Sculpts a gently pleated sheer curtain panel with optional subtle tieback waist gathering."""
    grid = []
    for iy in range(ny + 1):
        ty = iy / ny
        yu = y_bottom + ty * (y_top - y_bottom)
        waist = math.exp(-((ty - 0.36) / 0.16) ** 2) if abs(pinch_side) > 0.01 else 0.0
        pinch = 1.0 - 0.22 * waist
        row = []
        for ix in range(nx + 1):
            tx = ix / nx
            xm = 0.5 * (x_start + x_end)
            xu = xm + pinch_side * 0.05 * waist + (x_start + tx * (x_end - x_start) - xm) * pinch
            pleat_wave = math.sin(tx * math.pi * pleats) * amp * (0.72 + 0.28 * (1.0 - ty))
            zu = z_plane + pleat_wave
            vtx = bm.verts.new(u2b(xu, yu, zu))
            row.append((vtx, tx, ty))
        grid.append(row)

    faces = []
    for iy in range(ny):
        for ix in range(nx):
            v00, u00, tv00 = grid[iy][ix]
            v10, u10, tv10 = grid[iy][ix + 1]
            v11, u11, tv11 = grid[iy + 1][ix + 1]
            v01, u01, tv01 = grid[iy + 1][ix]
            uv_map = {v00: (u00, tv00), v10: (u10, tv10), v11: (u11, tv11), v01: (u01, tv01)}
            f = bm.faces.new([v00, v10, v11, v01])
            f.material_index = mat_idx
            f.smooth = True
            _orient_face_normal_bl(f, u2b(0.0, 0.0, 1.0))
            for loop in f.loops:
                loop[uv_layer].uv = uv_map[loop.vert]
            faces.append(f)
    return faces


def add_rooftop_ac_unit_u(
    bm,
    uv_layer,
    body_mat_idx: int,
    accent_mat_idx: int,
    base_center_u: Vector,
    width: float = 0.42,
    height: float = 0.32,
    depth: float = 0.24,
) -> list:
    """Adds a detailed rooftop HVAC/AC condenser silhouette with mounting feet and louvered fan ring."""
    faces = []
    cx, cy, cz = base_center_u.x, base_center_u.y, base_center_u.z
    faces.extend(add_beveled_box_u(bm, uv_layer, body_mat_idx, Vector((cx - width * 0.5, cy + 0.03, cz - depth * 0.5)), Vector((cx + width * 0.5, cy + height, cz + depth * 0.5)), bevel=0.008))
    # Mounting plinth feet
    for dx in (-width * 0.36, width * 0.36):
        faces.extend(add_beveled_box_u(bm, uv_layer, body_mat_idx, Vector((cx + dx - 0.04, cy, cz - depth * 0.45)), Vector((cx + dx + 0.04, cy + 0.035, cz + depth * 0.45)), bevel=0.003))
    # Front circular fan grille housing + side louver slats
    faces.extend(add_beveled_box_u(bm, uv_layer, accent_mat_idx, Vector((cx - width * 0.36, cy + height * 0.22, cz + depth * 0.48)), Vector((cx + width * 0.08, cy + height * 0.84, cz + depth * 0.54)), bevel=0.006))
    for li in range(3):
        ly = cy + height * (0.28 + li * 0.20)
        faces.extend(add_beveled_box_u(bm, uv_layer, accent_mat_idx, Vector((cx + width * 0.16, ly, cz + depth * 0.48)), Vector((cx + width * 0.42, ly + 0.025, cz + depth * 0.53)), bevel=0.002))
    return faces


def add_gable_roof_silhouette_u(
    bm,
    uv_layer,
    mat_idx: int,
    x0: float,
    x1: float,
    y_base: float,
    y_eave: float,
    y_ridge: float,
    z0: float,
    z1: float,
) -> list:
    """Adds a neighboring architectural building silhouette with sloped gable roof and overhanging eave."""
    faces = []
    faces.extend(add_beveled_box_u(bm, uv_layer, mat_idx, Vector((x0, y_base, z0)), Vector((x1, y_eave, z1)), bevel=0.012, uv_scale=0.5))
    # Overhanging roof eave cornice
    faces.extend(add_beveled_box_u(bm, uv_layer, mat_idx, Vector((x0 - 0.05, y_eave - 0.03, z0 - 0.04)), Vector((x1 + 0.05, y_eave + 0.03, z1 + 0.04)), bevel=0.006, uv_scale=0.5))
    # Pitched triangular gable prism (extruded along Z)
    xm = 0.5 * (x0 + x1)
    p_fl = bm.verts.new(u2b(x0 - 0.04, y_eave + 0.02, z1 + 0.03))
    p_fr = bm.verts.new(u2b(x1 + 0.04, y_eave + 0.02, z1 + 0.03))
    p_ft = bm.verts.new(u2b(xm, y_ridge, z1 + 0.03))
    p_bl = bm.verts.new(u2b(x0 - 0.04, y_eave + 0.02, z0 - 0.03))
    p_br = bm.verts.new(u2b(x1 + 0.04, y_eave + 0.02, z0 - 0.03))
    p_bt = bm.verts.new(u2b(xm, y_ridge, z0 - 0.03))
    gable_faces = [
        bm.faces.new([p_fl, p_fr, p_ft]),
        bm.faces.new([p_br, p_bl, p_bt]),
        bm.faces.new([p_fl, p_ft, p_bt, p_bl]),
        bm.faces.new([p_fr, p_br, p_bt, p_ft]),
        bm.faces.new([p_fl, p_bl, p_br, p_fr]),
    ]
    for f in gable_faces:
        f.material_index = mat_idx
        f.smooth = False
    _box_project_uv(bm, uv_layer, gable_faces, uv_scale=0.5)
    faces.extend(gable_faces)
    return faces


def add_vintage_streetlamp_u(
    bm,
    uv_layer,
    iron_mat_idx: int,
    glow_mat_idx: int,
    base_u: Vector,
    height: float = 2.45,
    arm_dir_x: float = 1.0,
) -> list:
    """Adds a classic wrought-iron Tokyo/European exterior streetlamp with curved scroll arm & warm lantern."""
    faces = []
    bx, by, bz = base_u.x, base_u.y, base_u.z
    # Fluted plinth + tapered cast-iron column
    faces.extend(add_lathe_u(bm, uv_layer, iron_mat_idx, Vector((bx, by, bz)), [(0.085, 0.0), (0.072, 0.18), (0.046, 0.36), (0.034, height * 0.55), (0.024, height)], segs=14))
    # Graceful curved bracket arm reaching slightly inward
    arm_pts = [
        Vector((bx, by + height - 0.14, bz)),
        Vector((bx + arm_dir_x * 0.14, by + height + 0.04, bz)),
        Vector((bx + arm_dir_x * 0.28, by + height + 0.06, bz)),
        Vector((bx + arm_dir_x * 0.34, by + height - 0.04, bz)),
    ]
    faces.extend(add_curved_tube_u(bm, uv_layer, iron_mat_idx, arm_pts, [0.014, 0.012, 0.011, 0.010], segs=8))
    lx = bx + arm_dir_x * 0.34
    ly = by + height - 0.22
    # Hexagonal lantern cap, glowing warm amber globe, and finial
    faces.extend(add_lathe_u(bm, uv_layer, iron_mat_idx, Vector((lx, ly + 0.14, bz)), [(0.095, 0.0), (0.062, 0.045), (0.012, 0.085)], segs=10))
    faces.extend(add_lathe_u(bm, uv_layer, glow_mat_idx, Vector((lx, ly, bz)), [(0.044, 0.0), (0.072, 0.06), (0.076, 0.12), (0.056, 0.145)], segs=12))
    faces.extend(add_lathe_u(bm, uv_layer, iron_mat_idx, Vector((lx, ly - 0.035, bz)), [(0.012, 0.0), (0.048, 0.035)], segs=10))
    return faces


def create_mesh_obj(
    name: str,
    bm,
    materials: Sequence[bpy.types.Material],
    parent=None,
    loc_u: Vector | None = Vector((0, 0, 0)),
    recalc_normals: bool = True,
    triangulate: bool = True,
) -> bpy.types.Object:
    if recalc_normals:
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if triangulate:
        bmesh.ops.triangulate(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in materials:
        me.materials.append(m)
    obj = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(obj)
    if parent is not None:
        obj.parent = parent
    if loc_u is not None:
        obj.location = u2b(loc_u.x, loc_u.y, loc_u.z)
    return obj


def linear_to_srgb(lin: np.ndarray) -> np.ndarray:
    """Exact IEC 61966-2-1 piecewise linear-to-sRGB transfer function."""
    lin_c = np.clip(np.asarray(lin, dtype=np.float32), 0.0, 1.0)
    return np.where(
        lin_c <= 0.0031308,
        lin_c * 12.92,
        1.055 * np.power(np.maximum(lin_c, 1e-12), 1.0 / 2.4) - 0.055,
    ).astype(np.float32)


def encode_linear_gi_to_srgb_u8(lin_rgb: np.ndarray, mode: str) -> np.ndarray:
    """Applies mode exposure trim, linear-HDR shoulder rolloff, dead-gutter fill,
    3x3 edge-preserving bilateral denoise in linear space, floor lift, and exact IEC sRGB OETF."""
    lin = np.nan_to_num(np.asarray(lin_rgb, dtype=np.float32), nan=0.0, posinf=100.0, neginf=0.0)
    h, w = lin.shape[:2]
    valid = np.max(lin, axis=2) > 1e-5

    gain = 1.00 if mode == "Day" else (1.15 if mode == "Sunset" else 1.45)
    rgb = np.maximum(lin, 0.0) * gain

    # Linear-HDR soft rolloff + peak-preserving shoulder (bounded < 1.0, preserves warm chroma ratios)
    rgb = rgb / (1.0 + rgb * 0.35)
    peak = np.max(rgb, axis=2, keepdims=True)
    rgb = rgb / (1.0 + peak * 0.65)

    # Fill dead UV atlas gutters with valid median so mipmaps never bleed black seams
    if np.any(valid):
        rgb = rgb.copy()
        rgb[~valid] = np.median(rgb[valid], axis=0)

    # Edge-preserving 3x3 cross-bilateral smoothing pass in linear HDR-rolled space
    pad = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode="edge")
    acc = np.zeros_like(rgb)
    wsum = np.zeros((h, w, 1), dtype=np.float32)
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            nbr = pad[1 + dy:1 + dy + h, 1 + dx:1 + dx + w]
            diff = np.sum((nbr - rgb) ** 2, axis=2, keepdims=True)
            wt = np.exp(-diff * 28.0) * (1.0 if (dx == 0 and dy == 0) else 0.7)
            acc += nbr * wt
            wsum += wt
    rgb = acc / np.maximum(1e-5, wsum)

    # Gentle linear floor lift + exact IEC 61966-2-1 sRGB encode (Unity imports GI maps with sRGBTexture=true)
    lin_floor = 0.06 if mode == "Day" else (0.06 if mode == "Sunset" else 0.09)
    rgb_lin = rgb * (0.94 - lin_floor) + lin_floor
    rgb_srgb = linear_to_srgb(rgb_lin)
    return np.clip(np.round(rgb_srgb * 255.0), 0, 255).astype(np.uint8)


def configure_cycles_gpu_optix(scene: bpy.types.Scene, stage_name: str, samples: int) -> str:
    """Activates Cycles GPU OPTIX with CUDA -> CPU fallback and OpenImageDenoise."""
    scene.render.engine = "CYCLES"
    active_backend = "CPU"
    try:
        prefs = bpy.context.preferences.addons["cycles"].preferences
        for backend in ("OPTIX", "CUDA"):
            try:
                prefs.compute_device_type = backend
                prefs.get_devices()
                matched = [d for d in prefs.devices if d.type == backend]
                if matched:
                    for d in prefs.devices:
                        d.use = (d.type == backend)
                    scene.cycles.device = "GPU"
                    active_backend = backend
                    break
            except Exception as exc:
                print(f"[{stage_name}] Cycles {backend} unavailable: {exc}")
        if active_backend == "CPU":
            try:
                prefs.compute_device_type = "NONE"
            except Exception:
                pass
            scene.cycles.device = "CPU"
    except Exception as exc:
        print(f"[{stage_name}] Cycles preferences fallback to CPU: {exc}")
        scene.cycles.device = "CPU"

    scene.cycles.samples = samples
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.use_denoising = True
    try:
        scene.cycles.denoiser = "OPENIMAGEDENOISE"
    except Exception as exc:
        print(f"[{stage_name}] OPENIMAGEDENOISE fallback: {exc}")
    scene.cycles.max_bounces = 4
    scene.cycles.diffuse_bounces = 3
    scene.cycles.glossy_bounces = 1
    scene.cycles.transmission_bounces = 0
    scene.cycles.transparent_max_bounces = 1
    print(f"[{stage_name}] Cycles backend={active_backend}, device={scene.cycles.device}, samples={samples}, denoiser={scene.cycles.denoiser}")
    return active_backend


def bake_stage_gi_lightmaps(
    stage_name: str,
    objs_with_tiles: Sequence[tuple[bpy.types.Object, tuple[float, float, float, float]]],
    hidden_objs: Sequence[bpy.types.Object],
    light_builder_fn,
    gi_size: int = 1024,
    samples: int = 96,
    material_albedo_paths: dict[bpy.types.Material, str] | None = None,
) -> None:
    """Bakes Day, Sunset, and Night linear-HDR Cycles OptiX OIDN GI lightmaps onto UVLightmap (TEXCOORD_1)."""
    scene = bpy.context.scene
    configure_cycles_gpu_optix(scene, stage_name, samples)

    # Assign disjoint UVLightmap (TEXCOORD_1) atlas tiles while keeping UV0 active_render for albedo sampling
    uv0_names: dict[bpy.types.Material, str] = {}
    for obj, (u0, v0, u1, v1) in objs_with_tiles:
        me = obj.data
        uv0_name = me.uv_layers[0].name if len(me.uv_layers) > 0 else "UVMap"
        for mat in me.materials:
            if mat is not None and mat not in uv0_names:
                uv0_names[mat] = uv0_name

        uv_lm = me.uv_layers.get("UVLightmap") or me.uv_layers.new(name="UVLightmap")
        me.uv_layers.active = uv_lm

        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.025, correct_aspect=True)
        bpy.ops.object.mode_set(mode="OBJECT")

        uv_lm = me.uv_layers["UVLightmap"]
        su, sv = u1 - u0, v1 - v0
        for poly in me.polygons:
            for li in poly.loop_indices:
                uv = uv_lm.data[li].uv
                uv_lm.data[li].uv = (u0 + uv.x * su, v0 + uv.y * sv)

        if len(me.uv_layers) > 0:
            me.uv_layers[0].active_render = True

    saved_hide = []
    for o in hidden_objs:
        if o is not None:
            saved_hide.append((o, o.hide_render))
            o.hide_render = True

    if scene.world is None:
        scene.world = bpy.data.worlds.new(f"{stage_name}_World")
    scene.world.use_nodes = True
    w_bg = scene.world.node_tree.nodes.get("Background")

    # Temporarily wire procedural sRGB albedo PNGs into Principled BSDF Base Color for true bounce chroma
    wired_albedos: list[tuple[bpy.types.NodeTree, list[bpy.types.Node], bpy.types.Image]] = []
    if material_albedo_paths:
        for mat, albedo_path in material_albedo_paths.items():
            if mat is None or not mat.use_nodes or not albedo_path or not os.path.isfile(albedo_path):
                continue
            nt = mat.node_tree
            bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
            if bsdf is None:
                continue
            img = bpy.data.images.load(albedo_path, check_existing=True)
            try:
                img.colorspace_settings.name = "sRGB"
            except Exception:
                pass
            uv_node = nt.nodes.new("ShaderNodeUVMap")
            uv_node.uv_map = uv0_names.get(mat, "Float2")
            tex_node = nt.nodes.new("ShaderNodeTexImage")
            tex_node.image = img
            nt.links.new(uv_node.outputs["UV"], tex_node.inputs["Vector"])
            nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
            wired_albedos.append((nt, [uv_node, tex_node], img))

    temp_lights: list[tuple[bpy.types.Object, bpy.types.Light]] = []

    def add_area(name: str, loc_u: Vector, target_u: Vector, energy: float, color, size: float):
        ld = bpy.data.lights.new(name=name, type="AREA")
        ld.energy = energy
        ld.color = color
        ld.size = size
        lo = bpy.data.objects.new(name, ld)
        bpy.context.collection.objects.link(lo)
        lo.location = u2b(loc_u.x, loc_u.y, loc_u.z)
        d = (u2b(target_u.x, target_u.y, target_u.z) - lo.location).normalized()
        lo.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
        temp_lights.append((lo, ld))

    def add_point(name: str, loc_u: Vector, energy: float, color, radius: float = 0.14):
        ld = bpy.data.lights.new(name=name, type="POINT")
        ld.energy = energy
        ld.color = color
        ld.shadow_soft_size = radius
        lo = bpy.data.objects.new(name, ld)
        bpy.context.collection.objects.link(lo)
        lo.location = u2b(loc_u.x, loc_u.y, loc_u.z)
        temp_lights.append((lo, ld))

    def clear_lights():
        for lo, ld in temp_lights:
            bpy.data.objects.remove(lo, do_unlink=True)
            bpy.data.lights.remove(ld)
        temp_lights.clear()

    bake_margin = max(4, gi_size // 64)
    try:
        for mode, fname in (
            ("Day", "GI_Lightmap_Day.png"),
            ("Sunset", "GI_Lightmap_Sunset.png"),
            ("Night", "GI_Lightmap_Night.png"),
        ):
            clear_lights()
            light_builder_fn(mode, w_bg, add_area, add_point)

            gi_img = bpy.data.images.new(
                f"{stage_name}_GI_{mode}",
                width=gi_size,
                height=gi_size,
                alpha=False,
                float_buffer=True,
            )
            for cs_name in ("Linear Rec.709", "Linear", "Non-Color"):
                try:
                    gi_img.colorspace_settings.name = cs_name
                    break
                except Exception:
                    continue

            try:
                for idx, (obj, _) in enumerate(objs_with_tiles):
                    me = obj.data
                    temp_nodes = []
                    for mat in me.materials:
                        if mat is None or not mat.use_nodes:
                            continue
                        nt = mat.node_tree
                        node = nt.nodes.new("ShaderNodeTexImage")
                        node.image = gi_img
                        node.select = True
                        nt.nodes.active = node
                        temp_nodes.append((nt, node))

                    bpy.ops.object.select_all(action="DESELECT")
                    obj.select_set(True)
                    bpy.context.view_layer.objects.active = obj
                    bpy.ops.object.bake(
                        type="DIFFUSE",
                        pass_filter={"DIRECT", "INDIRECT"},
                        uv_layer="UVLightmap",
                        margin=bake_margin,
                        use_clear=(idx == 0),
                    )
                    for nt, node in temp_nodes:
                        nt.nodes.remove(node)

                buf = np.empty(gi_size * gi_size * 4, dtype=np.float32)
                gi_img.pixels.foreach_get(buf)
                lin = np.flipud(buf.reshape(gi_size, gi_size, 4)[:, :, :3])
                rgb_u8 = encode_linear_gi_to_srgb_u8(lin, mode)
                save_stage_texture_dual(stage_name, fname, rgb_u8)
                med = float(np.median(rgb_u8) / 255.0)
                print(f"[{stage_name}] Baked Linear-HDR Cycles OIDN GI Lightmap ({gi_size}px, {samples}spp, med={med:.3f}): {fname}")
            finally:
                bpy.data.images.remove(gi_img)
    finally:
        clear_lights()
        for nt, nodes, img in wired_albedos:
            for n in nodes:
                try:
                    nt.nodes.remove(n)
                except Exception:
                    pass
            try:
                if img.users == 0:
                    bpy.data.images.remove(img)
            except Exception:
                pass
        for obj, _ in objs_with_tiles:
            me = obj.data
            if len(me.uv_layers) > 0:
                me.uv_layers.active = me.uv_layers[0]
                me.uv_layers[0].active_render = True
        for o, was_hidden in saved_hide:
            o.hide_render = was_hidden


def export_stage_glb_dual(glb_filename: str, stage_label: str) -> None:
    """Exports identical triangulated GLB (with UV0 + UV1 + tangents) to Desktop & Studio."""
    out_paths = [
        os.path.join(DESKTOP_MODELS_DIR, glb_filename),
        os.path.join(STUDIO_MODELS_DIR, glb_filename),
    ]
    for p in out_paths:
        os.makedirs(os.path.dirname(p), exist_ok=True)
        bpy.ops.export_scene.gltf(
            filepath=p,
            export_format="GLB",
            export_yup=True,
            export_apply=True,
            export_texcoords=True,
            export_normals=True,
            export_tangents=True,
            export_materials="EXPORT",
            export_image_format="NONE",
        )
        size_kb = os.path.getsize(p) / 1024.0
        print(f"[{stage_label}] Exported GLB ({size_kb:.1f} KB): {p}")
