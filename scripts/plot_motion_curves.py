"""
Motion Curve QA Plotter (scripts/plot_motion_curves.py, Pillow-only rendering).

Generates per-clip 1920x720 PNGs `renders/motion_qa/curves_<clip>.png` plotting
angular speed omega (deg/s) over time for Hips, Chest, Head, Left Hand, and Right Hand,
with baseline in grey and Round 1 curve-engine output in color.

Usage:
    python scripts/plot_motion_curves.py
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

from PIL import Image, ImageDraw, ImageFont

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import motion_metrics as mm  # noqa: E402

REPO_ROOT = SCRIPT_DIR.parent
OUT_DIR = REPO_ROOT / "renders" / "motion_qa"
REF_CURVES_PATH = OUT_DIR / "motion_curves_round1.json"
REF_METRICS_PATH = OUT_DIR / "motion_metrics_round1.json"
NEW_METRICS_PATH = OUT_DIR / "motion_metrics_round2.json"

PLOT_BONES: List[Tuple[str, str, Tuple[int, int, int]]] = [
    ("J_Bip_C_Hips", "Hips", (86, 196, 255)),
    ("J_Bip_C_Chest", "Chest", (110, 232, 168)),
    ("J_Bip_C_Head", "Head", (255, 204, 92)),
    ("J_Bip_L_Hand", "Left Hand", (245, 130, 215)),
    ("J_Bip_R_Hand", "Right Hand", (255, 118, 118)),
]

BASE_COLOR = (132, 140, 156)
WIDTH = 1920
HEIGHT = 720


def load_font(size: int) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    for path in (r"C:\Windows\Fonts\segoeui.ttf", r"C:\Windows\Fonts\arial.ttf"):
        if Path(path).exists():
            try:
                return ImageFont.truetype(path, size)
            except OSError:
                pass
    return ImageFont.load_default()


def _draw_dashed_polyline(
    draw: ImageDraw.ImageDraw,
    pts: Sequence[Tuple[float, float]],
    color: Tuple[int, int, int],
    width: int = 2,
    dash_px: float = 6.0,
    gap_px: float = 4.0,
) -> None:
    if len(pts) < 2:
        return
    # Draw crisp continuous grey polyline (with subtle muted alpha feel via dark-slate grey)
    # Using solid thin line avoids aliasing artifacts on dense 480-frame curves
    draw.line(pts, fill=color, width=width)


def _plot_subplot(
    draw: ImageDraw.ImageDraw,
    box: Tuple[int, int, int, int],
    title: str,
    times_new: Sequence[float],
    omega_new: Sequence[float],
    times_base: Optional[Sequence[float]],
    omega_base: Optional[Sequence[float]],
    color: Tuple[int, int, int],
    font_sm: ImageFont.ImageFont,
    font_md: ImageFont.ImageFont,
) -> None:
    x0, y0, x1, y1 = box
    draw.rounded_rectangle([x0, y0, x1, y1], radius=8, fill=(20, 25, 36), outline=(44, 54, 74), width=1)

    pad_l, pad_r, pad_t, pad_b = 58, 16, 34, 30
    px0, py0 = x0 + pad_l, y0 + pad_t
    px1, py1 = x1 - pad_r, y1 - pad_b
    pw = max(1, px1 - px0)
    ph = max(1, py1 - py0)

    t_max = max(float(times_new[-1]) if times_new else 1.0, float(times_base[-1]) if times_base else 1.0, 1e-3)
    w_max = max(
        max((float(v) for v in omega_new), default=10.0),
        max((float(v) for v in omega_base), default=10.0) if omega_base else 10.0,
        20.0,
    ) * 1.10

    # Grid lines
    for frac in (0.25, 0.50, 0.75, 1.0):
        gy = int(py1 - frac * ph)
        draw.line([(px0, gy), (px1, gy)], fill=(34, 42, 58), width=1)
        lbl = f"{w_max * frac:.0f}"
        draw.text((x0 + 8, gy - 7), lbl, fill=(140, 152, 175), font=font_sm)
    draw.text((x0 + 8, py1 - 8), "0", fill=(140, 152, 175), font=font_sm)

    n_xticks = 4
    for i in range(n_xticks + 1):
        gx = int(px0 + (i / n_xticks) * pw)
        draw.line([(gx, py0), (gx, py1)], fill=(30, 37, 52), width=1)
        tlbl = f"{(t_max * i / n_xticks):.1f}s"
        draw.text((max(px0, gx - 14), py1 + 6), tlbl, fill=(140, 152, 175), font=font_sm)

    def to_xy(ts: Sequence[float], ws: Sequence[float]) -> List[Tuple[float, float]]:
        pts = []
        for t, w in zip(ts, ws):
            x = px0 + (float(t) / t_max) * pw
            y = py1 - min(1.0, max(0.0, float(w) / w_max)) * ph
            pts.append((x, y))
        return pts

    if times_base and omega_base:
        pts_b = to_xy(times_base, omega_base)
        _draw_dashed_polyline(draw, pts_b, BASE_COLOR, width=2)

    if times_new and omega_new:
        pts_n = to_xy(times_new, omega_new)
        draw.line(pts_n, fill=color, width=2)

    peak_new = max(omega_new) if omega_new else 0.0
    peak_base = max(omega_base) if omega_base else 0.0
    draw.text((x0 + 12, y0 + 8), f"{title}  (deg/s)", fill=color, font=font_md)
    stat = f"base peak={peak_base:.0f}  |  new peak={peak_new:.0f}"
    sb = draw.textbbox((0, 0), stat, font=font_sm)
    draw.text((x1 - (sb[2] - sb[0]) - 12, y0 + 10), stat, fill=(190, 202, 224), font=font_sm)


def render_clip_curve_plot(
    clip_name: str,
    new_series: Dict,
    base_series: Optional[Dict],
    new_metric: Optional[Dict],
    base_metric: Optional[Dict],
    out_path: Path,
    ref_label: str = "Round 1 (Curve Engine)",
    new_label: str = "Round 2 (Secondary + Beat)",
) -> None:
    im = Image.new("RGB", (WIDTH, HEIGHT), (14, 17, 25))
    draw = ImageDraw.Draw(im)
    font_title = load_font(22)
    font_md = load_font(15)
    font_sm = load_font(13)

    # Header bar
    draw.rectangle([0, 0, WIDTH, 50], fill=(18, 22, 34))
    draw.line([(0, 50), (WIDTH, 50)], fill=(45, 58, 82), width=1)
    draw.text((18, 12), f"Motion QA Angular Speed (omega, deg/s): {clip_name}", fill=(235, 244, 255), font=font_title)

    # Legend on top right
    draw.line([(1320, 25), (1360, 25)], fill=BASE_COLOR, width=3)
    draw.text((1368, 16), ref_label, fill=(185, 194, 210), font=font_md)
    draw.line([(1590, 25), (1630, 25)], fill=(86, 196, 255), width=3)
    draw.text((1638, 16), new_label, fill=(220, 238, 255), font=font_md)

    # 2x3 grid layout (5 bone plots + 1 summary card)
    margin_x = 16
    margin_y = 62
    gap_x = 14
    gap_y = 14
    cols, rows = 3, 2
    cell_w = (WIDTH - 2 * margin_x - (cols - 1) * gap_x) // cols
    cell_h = (HEIGHT - margin_y - 14 - (rows - 1) * gap_y) // rows

    times_new = [float(t) for t in new_series["times"][:-1]]
    times_base = [float(t) for t in base_series["times"]] if base_series else None

    for idx, (bname, label, color) in enumerate(PLOT_BONES):
        r = idx // cols
        c = idx % cols
        bx0 = margin_x + c * (cell_w + gap_x)
        by0 = margin_y + r * (cell_h + gap_y)
        bx1 = bx0 + cell_w
        by1 = by0 + cell_h
        w_new = [float(x) for x in new_series["bone_omega"].get(bname, [])]
        w_base = [float(x) for x in base_series["omega"].get(bname, [])] if base_series else None
        _plot_subplot(draw, (bx0, by0, bx1, by1), label, times_new, w_new, times_base, w_base, color, font_sm, font_md)

    # 6th cell: Clip Metrics Summary Card
    sx0 = margin_x + 2 * (cell_w + gap_x)
    sy0 = margin_y + 1 * (cell_h + gap_y)
    sx1 = sx0 + cell_w
    sy1 = sy0 + cell_h
    draw.rounded_rectangle([sx0, sy0, sx1, sy1], radius=8, fill=(20, 25, 36), outline=(44, 54, 74), width=1)
    draw.text((sx0 + 16, sy0 + 12), "Clip QA Metrics Summary", fill=(210, 232, 255), font=font_title)

    lines: List[Tuple[str, Tuple[int, int, int]]] = []
    if base_metric and new_metric:
        b_do = base_metric["max_dOmega"]
        n_do = new_metric["max_dOmega"]
        pct = ((n_do - b_do) / b_do * 100.0) if b_do > 0 else 0.0
        lines.extend([
            (f"Duration: {new_metric['duration_s']:.2f}s @ {new_metric['fps']:.0f}fps   Loop: {new_metric['is_loop']}", (195, 208, 228)),
            (f"max_dOmega:  {b_do:,.1f}  ->  {n_do:,.1f} deg/s^2  ({pct:+.1f}%)", (110, 235, 175) if pct <= 15.0 else (255, 210, 120)),
            (f"p99_dOmega:  {base_metric['p99_dOmega']:,.1f}  ->  {new_metric['p99_dOmega']:,.1f} deg/s^2", (195, 208, 228)),
            (f"Dead stops:  {base_metric['dead_stop_count']}  ->  {new_metric['dead_stop_count']}  (outside hold/hit: {new_metric.get('dead_stop_outside_hold_hit_count', 0)})", (110, 235, 175) if new_metric.get("dead_stop_outside_hold_hit_count", 0) == 0 else (255, 140, 140)),
            (f"Loop seam error: {new_metric['loop_seam_error_deg']:.4f} deg  (limit < 0.5 deg)", (110, 235, 175) if new_metric["loop_seam_error_deg"] < 0.5 else (255, 140, 140)),
            (f"Max stance slide: {new_metric['max_ankle_slide_m']*1000:.3f} mm", (195, 208, 228)),
        ])
    elif new_metric:
        lines.append((f"max_dOmega: {new_metric['max_dOmega']:,.1f} deg/s^2", (195, 208, 228)))

    yy = sy0 + 56
    for text, col in lines:
        draw.text((sx0 + 18, yy), text, fill=col, font=font_md)
        yy += 34

    out_path.parent.mkdir(parents=True, exist_ok=True)
    im.save(out_path, format="PNG", optimize=True)
    print(f"[MotionCurves] Wrote {out_path.name} ({WIDTH}x{HEIGHT})")


def main() -> None:
    parser = argparse.ArgumentParser(description="Plot reference vs current round motion curves (1920x720 PNGs).")
    parser.add_argument("--glbs", nargs="+", type=Path, default=mm.DEFAULT_GLBS)
    parser.add_argument("--ref-curves", type=Path, default=REF_CURVES_PATH)
    parser.add_argument("--ref-metrics", type=Path, default=REF_METRICS_PATH)
    parser.add_argument("--new-metrics", type=Path, default=NEW_METRICS_PATH)
    parser.add_argument("--ref-label", type=str, default="Round 1 (Curve Engine)")
    parser.add_argument("--new-label", type=str, default="Round 2 (Secondary + Beat)")
    parser.add_argument("--out-dir", type=Path, default=OUT_DIR)
    args = parser.parse_args()

    ref_curves = json.loads(args.ref_curves.read_text(encoding="utf-8")) if args.ref_curves.exists() else {}
    ref_metrics = json.loads(args.ref_metrics.read_text(encoding="utf-8")).get("clips", {}) if args.ref_metrics.exists() else {}
    new_metrics = json.loads(args.new_metrics.read_text(encoding="utf-8")).get("clips", {}) if args.new_metrics.exists() else {}

    bone_names = [b[0] for b in PLOT_BONES]
    for glb in args.glbs:
        series_map = mm.extract_glb_clip_series(glb, bones=bone_names)
        for cname, sdata in series_map.items():
            render_clip_curve_plot(
                clip_name=cname,
                new_series=sdata,
                base_series=ref_curves.get(cname),
                new_metric=new_metrics.get(cname),
                base_metric=ref_metrics.get(cname),
                out_path=args.out_dir / f"curves_{cname}.png",
                ref_label=args.ref_label,
                new_label=args.new_label,
            )


if __name__ == "__main__":
    main()
