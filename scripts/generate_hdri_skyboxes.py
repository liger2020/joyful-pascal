"""Generate 5 license-free 1K (1024x512) float16 .exr HDRI skyboxes via Blender 5.3.

Outputs identical byte copies to:
  - unity-miyuki-desktop/Assets/Resources/HDRI/HDRI_*.exr
  - unity-miyuki-studio/Assets/Resources/HDRI/HDRI_*.exr

Run:
  "C:\\Program Files\\Blender Foundation\\Blender 5.3\\blender.exe" --background --python scripts/generate_hdri_skyboxes.py
"""

from __future__ import annotations

import math
import shutil
import sys
from pathlib import Path

import bpy
import numpy as np


REPO_ROOT = Path(__file__).resolve().parent.parent
DESKTOP_HDRI_DIR = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Resources" / "HDRI"
STUDIO_HDRI_DIR = REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Resources" / "HDRI"
ANDROID_ENV_DIR = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "env"

WIDTH = 1024
HEIGHT = 512
MOBILE_WIDTH = 256
MOBILE_HEIGHT = 128


def _spherical_directions(w: int, h: int) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    u = (np.arange(w, dtype=np.float32) + 0.5) / w
    v = (np.arange(h, dtype=np.float32) + 0.5) / h
    uu, vv = np.meshgrid(u, v)  # shape (h, w), v=0 bottom (-Y), v=1 top (+Y)
    phi = (uu - 0.5) * (2.0 * math.pi)
    theta = (vv - 0.5) * math.pi
    cos_t = np.cos(theta)
    dx = cos_t * np.cos(phi)
    dy = np.sin(theta)
    dz = cos_t * np.sin(phi)
    return dx, dy, dz, uu, vv


def _add_lobe(
    img: np.ndarray,
    dx: np.ndarray,
    dy: np.ndarray,
    dz: np.ndarray,
    lobe_dir: tuple[float, float, float],
    color: tuple[float, float, float],
    power: float,
    intensity: float,
) -> None:
    lx, ly, lz = lobe_dir
    inv = 1.0 / math.sqrt(lx * lx + ly * ly + lz * lz)
    lx, ly, lz = lx * inv, ly * inv, lz * inv
    ndotl = np.clip(dx * lx + dy * ly + dz * lz, 0.0, 1.0)
    w = (ndotl ** power) * intensity
    img[:, :, 0] += w * color[0]
    img[:, :, 1] += w * color[1]
    img[:, :, 2] += w * color[2]


def _add_softbox(
    img: np.ndarray,
    dx: np.ndarray,
    dy: np.ndarray,
    dz: np.ndarray,
    center_dir: tuple[float, float, float],
    half_angle_rad: float,
    color: tuple[float, float, float],
    intensity: float,
) -> None:
    lx, ly, lz = center_dir
    inv = 1.0 / math.sqrt(lx * lx + ly * ly + lz * lz)
    lx, ly, lz = lx * inv, ly * inv, lz * inv
    cos_a = np.clip(dx * lx + dy * ly + dz * lz, -1.0, 1.0)
    ang = np.arccos(cos_a)
    edge = np.clip((half_angle_rad - ang) / max(0.04, half_angle_rad * 0.35), 0.0, 1.0)
    mask = edge * edge * (3.0 - 2.0 * edge) * intensity
    img[:, :, 0] += mask * color[0]
    img[:, :, 1] += mask * color[1]
    img[:, :, 2] += mask * color[2]


def _build_base_gradient(
    dy: np.ndarray,
    sky_top: tuple[float, float, float],
    horizon: tuple[float, float, float],
    ground: tuple[float, float, float],
) -> np.ndarray:
    h, w = dy.shape
    img = np.zeros((h, w, 4), dtype=np.float32)
    up = np.clip(dy, 0.0, 1.0) ** 0.72
    down = np.clip(-dy, 0.0, 1.0) ** 0.78
    for c in range(3):
        upper = horizon[c] * (1.0 - up) + sky_top[c] * up
        lower = horizon[c] * (1.0 - down) + ground[c] * down
        img[:, :, c] = np.where(dy >= 0.0, upper, lower)
    img[:, :, 3] = 1.0
    return img


def _add_city_horizon_lights(
    img: np.ndarray,
    dx: np.ndarray,
    dy: np.ndarray,
    dz: np.ndarray,
    uu: np.ndarray,
    palette: list[tuple[float, float, float]],
    strength: float,
) -> None:
    rng = np.random.default_rng(20261218)
    # Soft horizon city haze band
    band = np.exp(-((dy - 0.025) / 0.09) ** 2) * strength
    img[:, :, 0] += band * palette[0][0] * 0.35
    img[:, :, 1] += band * palette[0][1] * 0.35
    img[:, :, 2] += band * palette[0][2] * 0.35

    # Procedural distant glowing towers & bokeh windows
    for idx in range(42):
        u0 = float(rng.uniform(0.0, 1.0))
        tw = float(rng.uniform(0.008, 0.022))
        th = float(rng.uniform(0.025, 0.115))
        col = palette[idx % len(palette)]
        du = np.abs(((uu - u0 + 0.5) % 1.0) - 0.5)
        in_x = du < (tw * 0.5)
        in_y = (dy >= -0.01) & (dy <= th)
        mask = (in_x & in_y).astype(np.float32)
        if mask.any():
            win_u = np.sin(uu * 420.0 + idx * 1.7) > 0.25
            win_v = np.sin(dy * 260.0 + idx * 2.3) > 0.30
            lit = mask * (win_u & win_v).astype(np.float32) * (strength * 1.65)
            for c in range(3):
                img[:, :, c] += lit * col[c]


def _add_stars_and_milkyway(img: np.ndarray, dx: np.ndarray, dy: np.ndarray, dz: np.ndarray, strength: float) -> None:
    rng = np.random.default_rng(770128)
    h, w, _ = img.shape
    # Diagonal Milky Way dust glow
    mw_dist = np.abs(dx * 0.45 - dy * 0.62 + dz * 0.64)
    mw = np.exp(-((mw_dist / 0.22) ** 2)) * np.clip((dy - 0.04) * 2.2, 0.0, 1.0) * (0.28 * strength)
    img[:, :, 0] += mw * 0.55
    img[:, :, 1] += mw * 0.72
    img[:, :, 2] += mw * 1.15

    # Crisp pinpoint HDR stars
    star_count = 320
    ys = rng.integers(int(h * 0.54), h - 2, size=star_count)
    xs = rng.integers(1, w - 1, size=star_count)
    for y, x in zip(ys, xs):
        br = float(rng.uniform(0.6, 3.4)) * strength
        tint = (
            float(rng.uniform(0.85, 1.08)),
            float(rng.uniform(0.88, 1.05)),
            float(rng.uniform(0.95, 1.20)),
        )
        for c in range(3):
            img[y, x, c] += br * tint[c]


def _generate_preset(name: str) -> np.ndarray:
    dx, dy, dz, uu, _ = _spherical_directions(WIDTH, HEIGHT)

    if name == "HDRI_Morning_Clear":
        img = _build_base_gradient(dy, (0.48, 0.74, 1.15), (1.05, 0.86, 0.74), (0.34, 0.31, 0.30))
        _add_lobe(img, dx, dy, dz, (0.42, 0.48, 0.76), (1.0, 0.90, 0.74), 22.0, 2.8)
        _add_lobe(img, dx, dy, dz, (0.42, 0.48, 0.76), (1.0, 0.94, 0.82), 180.0, 7.5)
        _add_softbox(img, dx, dy, dz, (-0.55, 0.36, 0.72), 0.42, (0.72, 0.88, 1.10), 1.05)
        return img

    if name == "HDRI_Noon_Daylight":
        img = _build_base_gradient(dy, (0.42, 0.72, 1.25), (0.98, 0.99, 1.05), (0.38, 0.36, 0.36))
        _add_lobe(img, dx, dy, dz, (0.28, 0.76, 0.58), (1.0, 0.98, 0.94), 24.0, 2.4)
        _add_lobe(img, dx, dy, dz, (0.28, 0.76, 0.58), (1.0, 0.99, 0.95), 220.0, 8.5)
        _add_softbox(img, dx, dy, dz, (0.32, 0.35, 0.88), 0.48, (1.0, 0.97, 0.93), 1.35)
        _add_softbox(img, dx, dy, dz, (-0.65, 0.30, 0.68), 0.44, (0.78, 0.90, 1.08), 0.95)
        return img

    if name == "HDRI_Sunset_Golden":
        img = _build_base_gradient(dy, (0.32, 0.28, 0.62), (1.35, 0.62, 0.34), (0.32, 0.21, 0.20))
        _add_lobe(img, dx, dy, dz, (0.55, 0.22, 0.80), (1.0, 0.58, 0.28), 14.0, 3.2)
        _add_lobe(img, dx, dy, dz, (0.55, 0.22, 0.80), (1.0, 0.78, 0.48), 140.0, 9.0)
        _add_softbox(img, dx, dy, dz, (-0.52, 0.34, 0.78), 0.44, (0.72, 0.68, 1.05), 0.95)
        _add_city_horizon_lights(img, dx, dy, dz, uu, [(1.0, 0.68, 0.34), (0.98, 0.48, 0.56)], 0.55)
        return img

    if name == "HDRI_Night_CitySky":
        img = _build_base_gradient(dy, (0.06, 0.11, 0.26), (0.20, 0.27, 0.48), (0.14, 0.15, 0.22))
        _add_stars_and_milkyway(img, dx, dy, dz, 1.0)
        _add_city_horizon_lights(
            img, dx, dy, dz, uu,
            [(0.98, 0.78, 0.45), (0.38, 0.85, 1.0), (0.95, 0.56, 0.76)],
            0.95,
        )
        # Soft studio/window reflection panels so eyes & hair catch clean highlights at night
        _add_softbox(img, dx, dy, dz, (0.38, 0.42, 0.82), 0.34, (0.95, 0.90, 0.84), 2.1)
        _add_softbox(img, dx, dy, dz, (-0.62, 0.32, 0.72), 0.36, (0.52, 0.78, 1.15), 1.45)
        return img

    if name == "HDRI_Midnight_Neon":
        img = _build_base_gradient(dy, (0.08, 0.06, 0.24), (0.24, 0.18, 0.52), (0.14, 0.12, 0.24))
        _add_stars_and_milkyway(img, dx, dy, dz, 0.85)
        _add_city_horizon_lights(
            img, dx, dy, dz, uu,
            [(0.28, 0.92, 1.0), (0.98, 0.34, 0.82), (0.64, 0.46, 1.0)],
            1.25,
        )
        _add_softbox(img, dx, dy, dz, (0.48, 0.38, 0.78), 0.30, (0.38, 0.94, 1.10), 2.8)
        _add_softbox(img, dx, dy, dz, (-0.52, 0.42, 0.74), 0.30, (1.05, 0.42, 0.88), 2.5)
        _add_softbox(img, dx, dy, dz, (0.0, 0.62, 0.78), 0.34, (0.96, 0.94, 1.00), 1.65)
        return img

    raise ValueError(f"Unknown HDRI preset: {name}")


def _save_exr(pixels_rgba: np.ndarray, out_path: Path) -> None:
    out_path.parent.mkdir(parents=True, exist_ok=True)
    img_name = f"tmp_{out_path.stem}"
    if img_name in bpy.data.images:
        bpy.data.images.remove(bpy.data.images[img_name])

    bl_img = bpy.data.images.new(name=img_name, width=WIDTH, height=HEIGHT, alpha=False, float_buffer=True)
    bl_img.colorspace_settings.name = "Linear Rec.709"
    bl_img.pixels.foreach_set(pixels_rgba.ravel())

    scene = bpy.context.scene
    scene.render.image_settings.file_format = "OPEN_EXR"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "16"
    scene.render.image_settings.exr_codec = "ZIP"

    bl_img.save_render(str(out_path), scene=scene)
    bpy.data.images.remove(bl_img)


def _save_mobile_hdr(pixels_rgba: np.ndarray, out_path: Path) -> None:
    """Downsample 1024x512 linear HDRI via 4x4 energy-preserving box filter and save Radiance RLE .hdr."""
    out_path.parent.mkdir(parents=True, exist_ok=True)
    scale_y = pixels_rgba.shape[0] // MOBILE_HEIGHT
    scale_x = pixels_rgba.shape[1] // MOBILE_WIDTH
    small = pixels_rgba.reshape(MOBILE_HEIGHT, scale_y, MOBILE_WIDTH, scale_x, 4).mean(axis=(1, 3)).astype(np.float32)

    img_name = f"tmp_mobile_{out_path.stem}"
    if img_name in bpy.data.images:
        bpy.data.images.remove(bpy.data.images[img_name])

    bl_img = bpy.data.images.new(name=img_name, width=MOBILE_WIDTH, height=MOBILE_HEIGHT, alpha=False, float_buffer=True)
    bl_img.colorspace_settings.name = "Linear Rec.709"
    bl_img.pixels.foreach_set(small.ravel())

    scene = bpy.context.scene
    scene.render.image_settings.file_format = "HDR"
    scene.render.image_settings.color_mode = "RGB"

    bl_img.save_render(str(out_path), scene=scene)
    bpy.data.images.remove(bl_img)


def main() -> int:
    presets = [
        "HDRI_Morning_Clear",
        "HDRI_Noon_Daylight",
        "HDRI_Sunset_Golden",
        "HDRI_Night_CitySky",
        "HDRI_Midnight_Neon",
    ]
    mobile_only = "--mobile-only" in sys.argv
    ANDROID_ENV_DIR.mkdir(parents=True, exist_ok=True)
    if not mobile_only:
        DESKTOP_HDRI_DIR.mkdir(parents=True, exist_ok=True)
        STUDIO_HDRI_DIR.mkdir(parents=True, exist_ok=True)

    for name in presets:
        pixels = _generate_preset(name)
        if not mobile_only:
            desktop_out = DESKTOP_HDRI_DIR / f"{name}.exr"
            studio_out = STUDIO_HDRI_DIR / f"{name}.exr"
            _save_exr(pixels, desktop_out)
            shutil.copy2(desktop_out, studio_out)
            size_kb = desktop_out.stat().st_size / 1024.0
            print(f"[HDRI] Generated {name}.exr ({size_kb:.1f} KiB) -> Desktop & Studio")
        android_out = ANDROID_ENV_DIR / f"{name}.hdr"
        _save_mobile_hdr(pixels, android_out)
        hdr_kb = android_out.stat().st_size / 1024.0
        print(f"[HDRI] Generated {name}.hdr ({hdr_kb:.1f} KiB) -> Android assets/env/")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
