"""
Motion Filmstrip QA Stitcher (scripts/render_motion_filmstrips.py).

Reads 6-frame key-moment GPU renders captured by
`Phase34RenderCapture.CaptureMotionFilmstrips` from `renders/motion_qa/frames/`
and stitches each clip into a crisp, annotated 3x2 `1920x720` motion filmstrip:
    - renders/motion_qa/filmstrip_Stretch_Yawn.png
    - renders/motion_qa/filmstrip_StandUp_Wave.png
    - renders/motion_qa/filmstrip_Sip_Tea.png
    - renders/motion_qa/filmstrip_Typing_CAD.png
    - renders/motion_qa/filmstrip_Dance_Cozy_Pop_Groove.png
    - renders/motion_qa/filmstrip_Dance_Crystal_Idol_Step.png
    - renders/motion_qa/filmstrip_Dance_Mellow_Sway.png

Usage:
    py -3.12 scripts/render_motion_filmstrips.py
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Dict, List

import numpy as np
from PIL import Image, ImageDraw, ImageFont


REPO_ROOT = Path(__file__).resolve().parent.parent
QA_DIR = REPO_ROOT / "renders" / "motion_qa"
FRAMES_DIR = QA_DIR / "frames"
MANIFEST_PATH = FRAMES_DIR / "manifest.json"

OUT_W = 1920
OUT_H = 720
COLS = 3
ROWS = 2
TILE_W = OUT_W // COLS  # 640
TILE_H = OUT_H // ROWS  # 360

EXPECTED_CLIPS = [
    "Stretch_Yawn",
    "StandUp_Wave",
    "Sip_Tea",
    "Typing_CAD",
    "Dance_Cozy_Pop_Groove",
    "Dance_Crystal_Idol_Step",
    "Dance_Mellow_Sway",
]


def load_font(size: int) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    candidates = [
        r"C:\Windows\Fonts\segoeui.ttf",
        r"C:\Windows\Fonts\segoeuib.ttf",
        r"C:\Windows\Fonts\arial.ttf",
    ]
    for path in candidates:
        if Path(path).exists():
            try:
                return ImageFont.truetype(path, size)
            except OSError:
                pass
    return ImageFont.load_default()


def stitch_filmstrip(clip_key: str, entry: Dict, frames_dir: Path = FRAMES_DIR, out_dir: Path = QA_DIR) -> Path:
    frames: List[Dict] = entry.get("frames", [])
    if len(frames) != 6:
        raise ValueError(f"Clip '{clip_key}' expected 6 frames, found {len(frames)}")

    title = entry.get("title", clip_key)
    canvas = Image.new("RGBA", (OUT_W, OUT_H), (14, 16, 24, 255))
    font_badge = load_font(16)
    font_title = load_font(18)

    for idx, fmeta in enumerate(frames):
        frame_path = frames_dir / fmeta["file"]
        if not frame_path.exists():
            raise FileNotFoundError(f"Missing captured frame: {frame_path}")

        with Image.open(frame_path) as raw_im:
            tile = raw_im.convert("RGBA").resize((TILE_W, TILE_H), Image.Resampling.LANCZOS)

        row = idx // COLS
        col = idx % COLS
        ox = col * TILE_W
        oy = row * TILE_H
        canvas.paste(tile, (ox, oy))

        # Overlay subtle dark glass badge on each tile
        overlay = Image.new("RGBA", (TILE_W, TILE_H), (0, 0, 0, 0))
        odraw = ImageDraw.Draw(overlay)
        t_val = float(fmeta.get("t", 0.0))
        label = str(fmeta.get("label", f"Frame {idx + 1}"))
        badge_text = f"#{idx + 1}  t={t_val:.2f}s  |  {label}"
        tb = odraw.textbbox((0, 0), badge_text, font=font_badge)
        bw = (tb[2] - tb[0]) + 20
        bh = (tb[3] - tb[1]) + 12
        odraw.rounded_rectangle([10, 10, 10 + bw, 10 + bh], radius=8, fill=(12, 16, 28, 198), outline=(120, 195, 255, 165), width=1)
        odraw.text((20, 15), badge_text, fill=(240, 246, 255, 255), font=font_badge)

        if idx == 0:
            ttb = odraw.textbbox((0, 0), title, font=font_title)
            tw = (ttb[2] - ttb[0]) + 22
            th = (ttb[3] - ttb[1]) + 12
            rx = TILE_W - tw - 10
            odraw.rounded_rectangle([rx, TILE_H - th - 10, TILE_W - 10, TILE_H - 10], radius=8, fill=(10, 14, 24, 210), outline=(168, 224, 255, 190), width=1)
            odraw.text((rx + 11, TILE_H - th - 5), title, fill=(215, 240, 255, 255), font=font_title)

        canvas.alpha_composite(overlay, (ox, oy))

    # Crisp 2px tile grid dividers
    draw = ImageDraw.Draw(canvas)
    for c in range(1, COLS):
        x = c * TILE_W
        draw.line([(x, 0), (x, OUT_H)], fill=(26, 34, 52, 255), width=2)
    for r in range(1, ROWS):
        y = r * TILE_H
        draw.line([(0, y), (OUT_W, y)], fill=(26, 34, 52, 255), width=2)

    out_path = out_dir / f"filmstrip_{clip_key}.png"
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_rgb = canvas.convert("RGB")
    out_rgb.save(out_path, format="PNG", optimize=True)

    # Sanity check: exact dimensions & non-blank pixel variance
    arr = np.asarray(out_rgb)
    assert arr.shape == (OUT_H, OUT_W, 3), f"Unexpected filmstrip shape: {arr.shape}"
    std = float(arr.std())
    assert std > 8.0, f"Filmstrip '{clip_key}' looks blank/flat (std={std:.2f})"
    print(f"[MotionQA] Stitched {out_path.name} ({OUT_W}x{OUT_H}, std={std:.1f})")
    return out_path


def main() -> None:
    parser = argparse.ArgumentParser(description="Stitch 6-frame GPU captures into 1920x720 QA filmstrips.")
    parser.add_argument("--frames-dir", type=Path, default=FRAMES_DIR, help="Directory containing frame PNGs and manifest.json.")
    parser.add_argument("--out-dir", type=Path, default=QA_DIR, help="Output directory for stitched filmstrip PNGs.")
    args = parser.parse_args()

    manifest_path = args.frames_dir / "manifest.json"
    if not manifest_path.exists():
        raise FileNotFoundError(
            f"Missing {manifest_path}. Run Unity Phase34RenderCapture.CaptureMotionFilmstrips first."
        )
    manifest = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    stitched = 0
    if args.frames_dir == FRAMES_DIR:
        for clip_key in EXPECTED_CLIPS:
            if clip_key not in manifest:
                raise KeyError(f"Expected clip '{clip_key}' missing from {manifest_path}")
            stitch_filmstrip(clip_key, manifest[clip_key], frames_dir=args.frames_dir, out_dir=args.out_dir)
            stitched += 1
        for extra_key in manifest:
            if extra_key not in EXPECTED_CLIPS:
                stitch_filmstrip(extra_key, manifest[extra_key], frames_dir=args.frames_dir, out_dir=args.out_dir)
                stitched += 1
    else:
        for key, entry in manifest.items():
            stitch_filmstrip(key, entry, frames_dir=args.frames_dir, out_dir=args.out_dir)
            stitched += 1
    print(f"[MotionQA] Successfully stitched all {stitched} 1920x720 filmstrips into {args.out_dir}")


if __name__ == "__main__":
    main()
