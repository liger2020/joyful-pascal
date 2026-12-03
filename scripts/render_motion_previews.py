r"""
Motion Preview MP4 Encoder (scripts/render_motion_previews.py).

Reads 960x540 PNG frame sequences captured by
`Phase34RenderCapture.CaptureMotionPreviewSequences` in
`%TEMP%\motion_preview_frames\<clip>\` and encodes each to
`renders/motion_qa/preview_<clip>.mp4` (H.264 @ 30 fps via PyAV).

Usage:
    python scripts/render_motion_previews.py
"""

from __future__ import annotations

import argparse
import json
import os
import re
from pathlib import Path
from typing import Dict, List, Optional, Tuple

import av
import numpy as np
from PIL import Image, ImageDraw, ImageFont

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = REPO_ROOT / "renders" / "motion_qa"
DEFAULT_FRAMES_ROOT = Path(os.environ.get("TEMP", "/tmp")) / "motion_preview_frames"
DEFAULT_METRICS_PATH = OUT_DIR / "motion_metrics_round2.json"

PREVIEW_TO_METRIC_CLIP: Dict[str, str] = {
    "Stretch_Yawn": "Seated_Overhead_Stretch_Yawn",
    "StandUp_Wave": "StandUp_Wave_And_Sit",
    "Sip_Tea": "Seated_Sip_Tea",
    "Typing_CAD": "Seated_Typing_CAD",
    "Dance_Cozy_Pop_Groove": "Dance_Cozy_Pop_Groove",
    "Dance_Crystal_Idol_Step": "Dance_Crystal_Idol_Step",
    "Dance_Mellow_Sway": "Dance_Mellow_Sway",
}

EXPECTED_CLIPS = [
    "Stretch_Yawn",
    "StandUp_Wave",
    "Sip_Tea",
    "Typing_CAD",
    "Dance_Cozy_Pop_Groove",
    "Dance_Crystal_Idol_Step",
    "Dance_Mellow_Sway",
    "Standing_Gestures",
]


def _frame_sort_key(p: Path) -> int:
    m = re.search(r"(\d+)$", p.stem)
    return int(m.group(1)) if m else 0


def encode_clip_mp4(clip_dir: Path, out_mp4: Path, fps: int = 30) -> int:
    frames: List[Path] = sorted(clip_dir.glob("frame_*.png"), key=_frame_sort_key)
    if not frames:
        raise FileNotFoundError(f"No PNG frames found in {clip_dir}")

    with Image.open(frames[0]) as im0:
        w, h = im0.size
    if w % 2 != 0 or h % 2 != 0:
        raise ValueError(f"Video dimensions must be even for yuv420p: {w}x{h}")

    out_mp4.parent.mkdir(parents=True, exist_ok=True)
    container = av.open(str(out_mp4), mode="w")
    try:
        stream = container.add_stream("libx264", rate=fps)
        stream.width = w
        stream.height = h
        stream.pix_fmt = "yuv420p"
        stream.options = {"crf": "19", "preset": "medium", "movflags": "+faststart"}

        for fp in frames:
            with Image.open(fp) as im:
                rgb = im.convert("RGB")
                if rgb.size != (w, h):
                    rgb = rgb.resize((w, h), Image.Resampling.LANCZOS)
                vframe = av.VideoFrame.from_image(rgb)
                for packet in stream.encode(vframe):
                    container.mux(packet)

        for packet in stream.encode():
            container.mux(packet)
    finally:
        container.close()

    size_kb = out_mp4.stat().st_size / 1024.0
    print(f"[MotionPreview] Encoded {out_mp4.name} ({w}x{h} @ {fps}fps, {len(frames)} frames, {size_kb:.1f} KB)")
    return len(frames)


def _load_font(size: int) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    for path in (r"C:\Windows\Fonts\segoeui.ttf", r"C:\Windows\Fonts\arial.ttf"):
        if Path(path).exists():
            try:
                return ImageFont.truetype(path, size)
            except OSError:
                pass
    return ImageFont.load_default()


def decode_mp4_frames(mp4_path: Path) -> Tuple[List[Image.Image], float]:
    container = av.open(str(mp4_path), mode="r")
    try:
        stream = container.streams.video[0]
        fps = float(stream.average_rate) if stream.average_rate else 30.0
        frames = [frame.to_image().convert("RGB") for frame in container.decode(video=0)]
    finally:
        container.close()
    return frames, fps


def _find_pixel_peak_accel_frame(frames: List[Image.Image]) -> int:
    if len(frames) < 4:
        return 0
    small = [np.asarray(im.resize((96, 54), Image.Resampling.BILINEAR), dtype=np.float32) for im in frames]
    diffs = np.array([np.mean(np.abs(small[i + 1] - small[i])) for i in range(len(small) - 1)])
    accel = np.abs(np.diff(diffs))
    return int(np.argmax(accel)) + 1 if len(accel) > 0 else 0


def render_contact_sheet(
    clip_key: str,
    mp4_path: Path,
    out_png: Path,
    metrics_by_clip: Optional[Dict[str, dict]] = None,
) -> Path:
    frames, fps = decode_mp4_frames(mp4_path)
    n_frames = len(frames)
    if n_frames == 0:
        raise RuntimeError(f"Decoded 0 frames from {mp4_path}")

    peak_frame: Optional[int] = None
    m_name = PREVIEW_TO_METRIC_CLIP.get(clip_key)
    if metrics_by_clip and m_name and m_name in metrics_by_clip:
        m = metrics_by_clip[m_name]
        pf = m.get("preview_peak_dOmega_frame", m.get("max_dOmega_frame"))
        if pf is not None:
            peak_frame = max(0, min(n_frames - 1, int(pf)))
    if peak_frame is None:
        peak_frame = _find_pixel_peak_accel_frame(frames)

    win_start = max(0, min(max(0, n_frames - 8), peak_frame - 3))
    peak_indices = [min(n_frames - 1, win_start + i) for i in range(8)]
    even_indices = [round(i * (n_frames - 1) / 7.0) for i in range(8)] if n_frames > 1 else [0] * 8

    sheet_w, sheet_h = 1920, 1080
    cols, rows = 4, 4
    cell_w = sheet_w // cols  # 480
    cell_h = sheet_h // rows  # 270
    canvas = Image.new("RGB", (sheet_w, sheet_h), (12, 14, 20))
    draw = ImageDraw.Draw(canvas)
    font = _load_font(15)

    cells = [(idx, "PEAK") for idx in peak_indices] + [(idx, "EVEN") for idx in even_indices]
    for pos, (fidx, tag) in enumerate(cells):
        r = pos // cols
        c = pos % cols
        x0 = c * cell_w
        y0 = r * cell_h
        tile = frames[fidx].resize((cell_w - 2, cell_h - 2), Image.Resampling.LANCZOS)
        canvas.paste(tile, (x0 + 1, y0 + 1))

        border_col = (255, 196, 84) if tag == "PEAK" else (96, 180, 255)
        draw.rectangle([x0, y0, x0 + cell_w - 1, y0 + cell_h - 1], outline=border_col, width=1)
        t_sec = fidx / max(fps, 1.0)
        lbl = f"{clip_key} [{tag}] f={fidx:03d} t={t_sec:.2f}s"
        tb = draw.textbbox((0, 0), lbl, font=font)
        bw = (tb[2] - tb[0]) + 10
        bh = (tb[3] - tb[1]) + 6
        draw.rectangle([x0 + 4, y0 + 4, x0 + 4 + bw, y0 + 4 + bh], fill=(10, 12, 18))
        draw.text((x0 + 9, y0 + 6), lbl, fill=border_col, font=font)

    out_png.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(out_png, format="PNG", optimize=True)
    print(f"[MotionPreview] Wrote contact sheet {out_png.name} (1920x1080, peak_frame={peak_frame})")
    return out_png


def main() -> None:
    parser = argparse.ArgumentParser(description="Encode 960x540 motion preview PNG sequences to H.264 MP4 and optional 1920x1080 contact sheets.")
    parser.add_argument("--frames-root", type=Path, default=DEFAULT_FRAMES_ROOT)
    parser.add_argument("--out-dir", type=Path, default=OUT_DIR)
    parser.add_argument("--fps", type=int, default=30)
    parser.add_argument("--contact-sheets", action="store_true", help="Generate 1920x1080 4x4 contact sheets from preview_<clip>.mp4.")
    parser.add_argument("--metrics", type=Path, default=DEFAULT_METRICS_PATH, help="Metrics JSON path for peak dOmega frame selection.")
    args = parser.parse_args()

    if args.contact_sheets:
        metrics_by_clip: Dict[str, dict] = {}
        if args.metrics.exists():
            metrics_by_clip = json.loads(args.metrics.read_text(encoding="utf-8")).get("clips", {})
        rendered = 0
        for clip_key in EXPECTED_CLIPS:
            mp4 = args.out_dir / f"preview_{clip_key}.mp4"
            if not mp4.exists():
                raise FileNotFoundError(f"Expected MP4 missing for contact sheet: {mp4}")
            render_contact_sheet(
                clip_key=clip_key,
                mp4_path=mp4,
                out_png=args.out_dir / f"preview_{clip_key}_contact.png",
                metrics_by_clip=metrics_by_clip,
            )
            rendered += 1
        print(f"[MotionPreview] Generated {rendered} contact sheets in {args.out_dir}")
        return

    if not args.frames_root.exists():
        raise FileNotFoundError(
            f"Missing frames root: {args.frames_root}. Run Phase34RenderCapture.CaptureMotionPreviewSequences first."
        )

    encoded = 0
    for clip_key in EXPECTED_CLIPS:
        cdir = args.frames_root / clip_key
        if not cdir.exists():
            raise FileNotFoundError(f"Expected preview frames directory missing: {cdir}")
        encode_clip_mp4(cdir, args.out_dir / f"preview_{clip_key}.mp4", fps=args.fps)
        encoded += 1

    for extra_dir in sorted(p for p in args.frames_root.iterdir() if p.is_dir() and p.name not in EXPECTED_CLIPS):
        encode_clip_mp4(extra_dir, args.out_dir / f"preview_{extra_dir.name}.mp4", fps=args.fps)
        encoded += 1

    print(f"[MotionPreview] Encoded {encoded} H.264 MP4 previews into {args.out_dir}")


if __name__ == "__main__":
    main()
