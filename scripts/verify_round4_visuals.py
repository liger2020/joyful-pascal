#!/usr/bin/env python3
"""
Round 4 numeric visual verification helper (4B.2 & 4B.5):
- Standing_Gestures character-region luma std-dev vs baseline (0.2123, >= +15%) with < 1% clipped pixels.
- Cozy Desk lamp region clipped pixel ratio (< 2% vs baseline 6.87% / 7.75%).
"""
from __future__ import annotations

import glob
import os
import sys
import numpy as np
from PIL import Image

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASELINE_STANDING_STD_LUMA = 0.2123
BASELINE_LAMP_CLIP_80 = 0.0775
BASELINE_LAMP_CLIP_82 = 0.0687


def load_rgb01(path: str) -> np.ndarray:
    with Image.open(path) as img:
        arr = np.asarray(img.convert("RGB"), dtype=np.float32) / 255.0
    return arr


def luma_rec709(rgb: np.ndarray) -> np.ndarray:
    return 0.2126 * rgb[..., 0] + 0.7152 * rgb[..., 1] + 0.0722 * rgb[..., 2]


def check_standing_gestures() -> bool:
    pattern = os.path.join(REPO_ROOT, "renders", "motion_qa", "frames", "Standing_Gestures", "frame_*.png")
    frames = sorted(glob.glob(pattern))
    if not frames:
        print(f"[4B.2] ERROR: No frames found at {pattern}")
        return False

    stds = []
    clip_ratios = []
    p5s = []
    for f in frames:
        rgb = load_rgb01(f)
        crop = rgb[40:700, 450:760, :]
        lum = luma_rec709(crop)
        stds.append(float(np.std(lum)))
        p5s.append(float(np.percentile(lum, 5)))
        clipped = float(np.mean(np.max(crop, axis=-1) >= 0.995))
        clip_ratios.append(clipped)

    mean_std = float(np.mean(stds))
    max_clip = float(np.max(clip_ratios))
    mean_p5 = float(np.mean(p5s))
    pct_increase = ((mean_std - BASELINE_STANDING_STD_LUMA) / BASELINE_STANDING_STD_LUMA) * 100.0
    ok = (pct_increase >= 15.0) and (max_clip < 0.01)

    print(
        f"[4B.2] Standing_Gestures ({len(frames)} frames): "
        f"baseline_std={BASELINE_STANDING_STD_LUMA:.4f} -> after_std={mean_std:.4f} "
        f"(delta={pct_increase:+.2f}%, target>=+15.0%), "
        f"p5={mean_p5:.4f}, max_clipped={max_clip * 100.0:.3f}% (target<1.0%), PASS={ok}"
    )
    return ok


def check_cozy_desk_lamp() -> bool:
    desk_path = os.path.join(REPO_ROOT, "renders", "phase2_cozy_desk_full.png")
    if not os.path.isfile(desk_path):
        print(f"[4B.5] ERROR: Missing {desk_path}")
        return False

    rgb = load_rgb01(desk_path)
    lamp_crop = rgb[280:580, 0:520, :]
    mx = np.max(lamp_crop, axis=-1)
    clip_80 = float(np.mean(mx > 0.80))
    clip_82 = float(np.mean(mx > 0.82))
    clip_98 = float(np.mean(mx > 0.98))
    ok = (clip_80 < 0.02) and (clip_82 < 0.02)

    print(
        f"[4B.5] Cozy Desk lamp region: "
        f"before(>0.80={BASELINE_LAMP_CLIP_80 * 100:.2f}%, >0.82={BASELINE_LAMP_CLIP_82 * 100:.2f}%) -> "
        f"after(>0.80={clip_80 * 100:.2f}%, >0.82={clip_82 * 100:.2f}%, >0.98={clip_98 * 100:.2f}%, target<2.0%), "
        f"PASS={ok}"
    )
    return ok


def main() -> int:
    ok_standing = check_standing_gestures()
    ok_lamp = check_cozy_desk_lamp()
    return 0 if (ok_standing and ok_lamp) else 1


if __name__ == "__main__":
    sys.exit(main())
