"""
Prepares image-generator anime vistas, prop textures, and alpha-keyed holographic displays
into unity-miyuki-desktop/Assets/Art/MellowArt and unity-miyuki-studio/Assets/Art/MellowArt.
"""

import os
import glob
import math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ARTIFACT_DIR = os.environ.get("MELLOW_ARTIFACT_DIR", os.path.join(REPO_ROOT, "renders", "_desk_art_cache"))
OUT_DIRS = [
    os.path.join(REPO_ROOT, "unity-miyuki-desktop", "Assets", "Art", "MellowArt"),
    os.path.join(REPO_ROOT, "unity-miyuki-studio", "Assets", "Art", "MellowArt"),
]


def find_latest_artifact(prefix: str) -> str:
    matches = sorted(glob.glob(os.path.join(ARTIFACT_DIR, f"{prefix}*.jpg")), key=os.path.getmtime)
    if not matches:
        matches = sorted(glob.glob(os.path.join(ARTIFACT_DIR, f"{prefix}*.png")), key=os.path.getmtime)
    if not matches:
        raise FileNotFoundError(f"Missing generated art matching '{prefix}' in {ARTIFACT_DIR}")
    return matches[-1]


def save_to_all(img: Image.Image, filename: str) -> None:
    for d in OUT_DIRS:
        os.makedirs(d, exist_ok=True)
        out_path = os.path.join(d, filename)
        img.save(out_path, "PNG", optimize=True)
        print(f"  [MellowArt] Wrote {out_path} ({img.size[0]}x{img.size[1]}, {img.mode})")


def process_vista(prefix: str, out_name: str, target_size=(2048, 1152)) -> None:
    src = Image.open(find_latest_artifact(prefix)).convert("RGB")
    resized = src.resize(target_size, Image.Resampling.LANCZOS)
    save_to_all(resized, out_name)


def process_square_tex(prefix: str, out_name: str, target_size=(1024, 1024), zoom: float = 1.0) -> None:
    src = Image.open(find_latest_artifact(prefix)).convert("RGB")
    if zoom > 1.0:
        w, h = src.size
        cw, ch = int(w / zoom), int(h / zoom)
        x0, y0 = (w - cw) // 2, (h - ch) // 2
        src = src.crop((x0, y0, x0 + cw, y0 + ch))
    resized = src.resize(target_size, Image.Resampling.LANCZOS)
    save_to_all(resized, out_name)


def process_holo_cad() -> None:
    src = Image.open(find_latest_artifact("holo_magiccadsheet")).convert("RGB")
    w, h = 1408, 792
    src = src.resize((w, h), Image.Resampling.LANCZOS)
    arr = np.array(src, dtype=np.float32)

    lum = np.max(arr, axis=2) / 255.0
    # Smooth transparent glass backdrop inside rounded screen border
    y_idx, x_idx = np.mgrid[0:h, 0:w].astype(np.float32)
    nx = np.abs((x_idx / (w - 1)) * 2.0 - 1.0)
    ny = np.abs((y_idx / (h - 1)) * 2.0 - 1.0)
    # Soft chamfered rectangle SDF
    qx = np.maximum(nx - 0.94, 0.0)
    qy = np.maximum(ny - 0.92, 0.0)
    corner_d = np.sqrt(qx * qx + qy * qy)
    in_glass = np.clip(1.0 - (corner_d - 0.03) / 0.02, 0.0, 1.0)

    # Glass tint + boosted glow luminance
    glass_tint = np.array([18.0, 96.0, 118.0], dtype=np.float32)
    glow_boost = np.clip((lum - 0.05) / 0.95, 0.0, 1.0) ** 0.72
    rgb = glass_tint[None, None, :] * 0.45 + arr * (1.28 * glow_boost[:, :, None] + 0.35)
    # Crisp luminous glass edge border
    edge_band = np.exp(-((np.maximum(nx, ny) - 0.965) / 0.012) ** 2) * in_glass
    rgb[:, :, 0] += 72.0 * edge_band
    rgb[:, :, 1] += 238.0 * edge_band
    rgb[:, :, 2] += 232.0 * edge_band

    alpha = np.clip((0.18 + glow_boost * 0.80 + edge_band * 0.65) * in_glass, 0.0, 0.98) * 255.0
    rgba = np.dstack([np.clip(rgb, 0, 255), alpha]).astype(np.uint8)
    save_to_all(Image.fromarray(rgba, "RGBA"), "Holo_MagicCadAlpha.png")


def build_highres_holo_keyboard() -> None:
    w, h = 1024, 384
    base = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d_base = ImageDraw.Draw(base)
    d_glow = ImageDraw.Draw(glow)

    # Outer translucent holographic slab
    d_base.rounded_rectangle([12, 12, w - 13, h - 13], radius=24, fill=(14, 72, 92, 74), outline=(92, 245, 232, 210), width=4)
    d_glow.rounded_rectangle([12, 12, w - 13, h - 13], radius=24, outline=(80, 240, 224, 180), width=6)

    # Left glowing crystal CAD dial ring
    cx, cy = 128, h // 2
    for r, col in [(76, (90, 248, 232, 220)), (52, (98, 240, 192, 210)), (26, (255, 132, 186, 200))]:
        d_base.ellipse([cx - r, cy - r, cx + r, cy + r], outline=col, width=3)
        d_glow.ellipse([cx - r, cy - r, cx + r, cy + r], outline=col, width=4)
    for k in range(6):
        a = k * math.pi / 3.0
        x1, y1 = cx + math.cos(a) * 28, cy + math.sin(a) * 28
        x2, y2 = cx + math.cos(a) * 74, cy + math.sin(a) * 74
        d_base.line([(x1, y1), (x2, y2)], fill=(96, 246, 228, 195), width=2)

    # Holographic keycap grid
    kx0, ky0, kw, kh = 246, 46, 728, 292
    rows = 5
    cols = 14
    gap = 7
    cell_w = (kw - gap * (cols - 1)) / cols
    cell_h = (kh - gap * (rows - 1)) / rows
    for r in range(rows):
        c = 0
        while c < cols:
            span = 4 if (r == rows - 1 and c == 4) else (2 if (r == 2 and c == 0) else 1)
            if r == rows - 1 and 5 <= c <= 7:
                c += 1
                continue
            x0 = int(kx0 + c * (cell_w + gap))
            y0 = int(ky0 + r * (cell_h + gap))
            x1 = int(x0 + span * cell_w + (span - 1) * gap)
            y1 = int(y0 + cell_h)
            fill_col = (24, 128, 148, 118) if (r != rows - 1 or c != 4) else (34, 152, 168, 136)
            edge_col = (104, 248, 234, 220) if (c % 5 != 0) else (112, 245, 196, 220)
            d_base.rounded_rectangle([x0, y0, x1, y1], radius=7, fill=fill_col, outline=edge_col, width=2)
            d_glow.rounded_rectangle([x0, y0, x1, y1], radius=7, outline=edge_col, width=3)
            c += span

    glow = glow.filter(ImageFilter.GaussianBlur(radius=4.5))
    merged = Image.alpha_composite(glow, base)
    save_to_all(merged, "Holo_KeyboardAlpha.png")


def build_holo_sub_telemetry() -> None:
    """Distinct secondary hologram layout: Magic-Clock telemetry, Pomodoro status, and Audio Equalizer."""
    w, h = 1408, 792
    base = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    db = ImageDraw.Draw(base)
    dg = ImageDraw.Draw(glow)

    # Rounded glass frame with chamfered teal-violet border
    db.rounded_rectangle([18, 18, w - 19, h - 19], radius=28, fill=(14, 52, 78, 78), outline=(96, 238, 255, 215), width=4)
    dg.rounded_rectangle([18, 18, w - 19, h - 19], radius=28, outline=(82, 224, 255, 175), width=7)
    db.rounded_rectangle([34, 34, w - 35, h - 35], radius=18, outline=(120, 244, 210, 110), width=2)

    # Header bar & status pills
    db.rectangle([58, 56, w - 58, 102], fill=(20, 88, 120, 115), outline=(105, 242, 240, 175), width=2)
    for px, col in [(82, (112, 255, 214, 230)), (108, (112, 230, 255, 230)), (134, (255, 176, 218, 230))]:
        db.ellipse([px - 7, 72, px + 7, 86], fill=col)
    # Header segmented telemetry bars
    for bx in range(210, 780, 34):
        bh = 12 + ((bx * 7) % 14)
        db.rectangle([bx, 79 - bh // 2, bx + 20, 79 + bh // 2], fill=(120, 248, 236, 170))
    db.rounded_rectangle([w - 290, 64, w - 76, 94], radius=10, fill=(28, 128, 148, 160), outline=(140, 255, 236, 220), width=2)

    # Left Panel: Celestial Magic-Clock Backing Face (outer frame + hour ticks + hands; spinning rune ring overlays here!)
    cx, cy = 340, 425
    for r, col, wid in [(215, (86, 226, 255, 195), 3), (176, (124, 248, 212, 165), 2), (118, (176, 160, 255, 175), 2), (24, (255, 212, 142, 220), 3)]:
        db.ellipse([cx - r, cy - r, cx + r, cy + r], outline=col, width=wid)
        dg.ellipse([cx - r, cy - r, cx + r, cy + r], outline=col, width=wid + 2)
    for k in range(12):
        ang = k * (math.pi / 6.0) - math.pi / 2.0
        r_in = 178 if k % 3 == 0 else 192
        r_out = 212
        x1, y1 = cx + math.cos(ang) * r_in, cy + math.sin(ang) * r_in
        x2, y2 = cx + math.cos(ang) * r_out, cy + math.sin(ang) * r_out
        db.line([(x1, y1), (x2, y2)], fill=(150, 252, 242, 225), width=4 if k % 3 == 0 else 2)
    # Clock hands (9:40 study session pose)
    db.line([(cx, cy), (cx - 95, cy - 35)], fill=(255, 226, 152, 235), width=6)
    db.line([(cx, cy), (cx + 128, cy - 88)], fill=(126, 252, 242, 235), width=4)
    db.ellipse([cx - 10, cy - 10, cx + 10, cy + 10], fill=(255, 240, 190, 245))

    # Center-Right Upper Panel: Audio Spectrum Equalizer Bars
    eq_x0, eq_y0, eq_w, eq_h = 620, 142, 710, 278
    db.rounded_rectangle([eq_x0, eq_y0, eq_x0 + eq_w, eq_y0 + eq_h], radius=14, fill=(14, 62, 92, 95), outline=(96, 230, 245, 175), width=2)
    n_bars = 24
    bar_gap = 7
    bw = (eq_w - 44 - bar_gap * (n_bars - 1)) / n_bars
    base_y = eq_y0 + eq_h - 30
    for i in range(n_bars):
        env = math.sin((i + 1) / (n_bars + 1) * math.pi)
        mag = 0.28 + 0.68 * env * (0.55 + 0.45 * abs(math.sin(i * 0.85 + 0.4)))
        bh = int(mag * (eq_h - 68))
        bx0 = int(eq_x0 + 22 + i * (bw + bar_gap))
        bx1 = int(bx0 + bw)
        by0 = base_y - bh
        col = (98, 245, 228, 220) if i % 3 != 0 else (168, 176, 255, 220)
        db.rounded_rectangle([bx0, by0, bx1, base_y], radius=4, fill=col)
        dg.rounded_rectangle([bx0, by0, bx1, base_y], radius=4, outline=col, width=2)
        # Peak cap dot
        db.rectangle([bx0, by0 - 10, bx1, by0 - 5], fill=(255, 224, 156, 235))

    # Center-Right Lower Panel: Dual Telemetry Gauges & Waveform Trace
    w_x0, w_y0, w_w, w_h = 620, 444, 710, 278
    db.rounded_rectangle([w_x0, w_y0, w_x0 + w_w, w_y0 + w_h], radius=14, fill=(14, 62, 92, 95), outline=(96, 230, 245, 175), width=2)
    # Horizontal grid lines
    for gy in range(w_y0 + 36, w_y0 + w_h - 20, 38):
        db.line([(w_x0 + 20, gy), (w_x0 + w_w - 20, gy)], fill=(70, 176, 200, 75), width=1)
    # Smooth crystal resonance waveform
    pts = []
    for sx in range(0, w_w - 48, 8):
        t = sx / float(w_w - 48)
        sy = w_y0 + w_h * 0.46 + math.sin(t * math.pi * 6.0) * 46.0 * math.sin(t * math.pi) + math.cos(t * math.pi * 14.0) * 14.0
        pts.append((w_x0 + 24 + sx, sy))
    if len(pts) >= 2:
        db.line(pts, fill=(128, 252, 224, 235), width=4)
        dg.line(pts, fill=(96, 245, 220, 195), width=6)
    # Bottom progress telemetry bars
    for row_i, (label_w, fill_frac, bar_col) in enumerate([(0.82, 0.78, (104, 245, 232, 225)), (0.64, 0.92, (255, 196, 134, 225))]):
        ry = w_y0 + w_h - 62 + row_i * 26
        db.rounded_rectangle([w_x0 + 26, ry, w_x0 + w_w - 26, ry + 14], radius=5, fill=(18, 72, 98, 150), outline=(90, 215, 235, 150), width=1)
        fill_x = int(w_x0 + 26 + (w_w - 52) * fill_frac)
        db.rounded_rectangle([w_x0 + 26, ry, fill_x, ry + 14], radius=5, fill=bar_col)

    glow = glow.filter(ImageFilter.GaussianBlur(radius=5.0))
    merged = Image.alpha_composite(glow, base)
    save_to_all(merged, "Holo_SubTelemetryAlpha.png")


def build_holo_sub_ring() -> None:
    """Concentric rotating arcane rune & tick ring for HoloMonitor_Sub."""
    s = 512
    base = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    glow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    db = ImageDraw.Draw(base)
    dg = ImageDraw.Draw(glow)
    c = s // 2

    for r, col, wid in [(236, (124, 252, 238, 230), 4), (206, (160, 192, 255, 210), 2), (180, (112, 245, 210, 200), 3)]:
        db.ellipse([c - r, c - r, c + r, c + r], outline=col, width=wid)
        dg.ellipse([c - r, c - r, c + r, c + r], outline=col, width=wid + 3)

    for k in range(36):
        ang = k * (2.0 * math.pi / 36.0)
        r0 = 208 if k % 3 == 0 else 218
        r1 = 234
        x0, y0 = c + math.cos(ang) * r0, c + math.sin(ang) * r0
        x1, y1 = c + math.cos(ang) * r1, c + math.sin(ang) * r1
        db.line([(x0, y0), (x1, y1)], fill=(156, 255, 242, 225), width=3 if k % 3 == 0 else 2)

    # 6 geometric snowflake/hex rune diamonds around the ring
    for k in range(6):
        ang = k * (math.pi / 3.0)
        rx, ry = c + math.cos(ang) * 193, c + math.sin(ang) * 193
        pts = [(rx + math.cos(ang + j * math.pi / 2.0) * 12, ry + math.sin(ang + j * math.pi / 2.0) * 12) for j in range(4)]
        db.polygon(pts, fill=(255, 218, 146, 230), outline=(140, 255, 242, 245))
        dg.polygon(pts, outline=(255, 218, 146, 200))

    glow = glow.filter(ImageFilter.GaussianBlur(radius=4.0))
    merged = Image.alpha_composite(glow, base)
    save_to_all(merged, "Holo_SubRingAlpha.png")


def save_prop_atlas_dir(img: Image.Image, filename: str) -> None:
    prop_dir = os.path.join(REPO_ROOT, "renders", "_desk_art_cache")
    os.makedirs(prop_dir, exist_ok=True)
    out_path = os.path.join(prop_dir, filename)
    img.save(out_path, "PNG", optimize=True)
    print(f"  [PropAtlas] Wrote {out_path} ({img.size[0]}x{img.size[1]}, {img.mode})")


def build_prop_atlases() -> None:
    # 1. Snow-Bunny Plushie Atlas (512x512: Q0=Face front, Q1=InnerEar/Pink, Q2=Cream Fleece, Q3=Caramel trim)
    pw, ph = 512, 512
    y_i, x_i = np.mgrid[0:ph, 0:pw].astype(np.float32)
    fleece = 248.0 + np.sin(x_i * 0.45) * np.cos(y_i * 0.45) * 3.5
    plush_arr = np.zeros((ph, pw, 3), dtype=np.float32)
    plush_arr[:, :, 0] = fleece
    plush_arr[:, :, 1] = fleece * 0.96
    plush_arr[:, :, 2] = fleece * 0.91
    mask_ear = (y_i < 256) & (x_i >= 256)
    plush_arr[mask_ear, 0] = 248.0
    plush_arr[mask_ear, 1] = 192.0
    plush_arr[mask_ear, 2] = 204.0
    mask_car = (y_i >= 256) & (x_i >= 256)
    plush_arr[mask_car, 0] = 216.0
    plush_arr[mask_car, 1] = 158.0
    plush_arr[mask_car, 2] = 122.0

    plush_img = Image.fromarray(np.clip(plush_arr, 0, 255).astype(np.uint8), "RGB")
    cheek_mask = Image.new("L", (pw, ph), 0)
    dcm = ImageDraw.Draw(cheek_mask)
    dcm.ellipse([54, 134, 96, 158], fill=185)
    dcm.ellipse([160, 134, 202, 158], fill=185)
    cheek_mask = cheek_mask.filter(ImageFilter.GaussianBlur(radius=9))
    plush_img = Image.composite(Image.new("RGB", (pw, ph), (255, 136, 164)), plush_img, cheek_mask)

    ear_mask = Image.new("L", (pw, ph), 0)
    dem = ImageDraw.Draw(ear_mask)
    dem.ellipse([284, 32, 484, 224], fill=205)
    ear_mask = ear_mask.filter(ImageFilter.GaussianBlur(radius=10))
    plush_img = Image.composite(Image.new("RGB", (pw, ph), (254, 172, 194)), plush_img, ear_mask)

    dp = ImageDraw.Draw(plush_img)
    for ex in (86, 170):
        dp.ellipse([ex - 13, 98, ex + 13, 132], fill=(42, 28, 48))
        dp.ellipse([ex - 6, 103, ex + 2, 113], fill=(255, 255, 255))
        dp.ellipse([ex + 2, 119, ex + 8, 125], fill=(255, 226, 240))
    dp.polygon([(122, 129), (134, 129), (128, 137)], fill=(236, 118, 146))
    dp.arc([114, 134, 128, 146], start=0, end=180, fill=(68, 46, 58), width=3)
    dp.arc([128, 134, 142, 146], start=0, end=180, fill=(68, 46, 58), width=3)
    save_prop_atlas_dir(plush_img, "plush_atlas.png")

    # 2. Botanical Leaf Blade Texture (512x512)
    lw, lh = 512, 512
    ly, lx = np.mgrid[0:lh, 0:lw].astype(np.float32)
    u = lx / (lw - 1)
    v = 1.0 - ly / (lh - 1)
    dist_c = np.abs(u - 0.5) * 2.0
    leaf = np.zeros((lh, lw, 3), dtype=np.float32)
    leaf[:, :, 0] = 36.0 + v * 58.0 + (dist_c ** 1.4) * 24.0
    leaf[:, :, 1] = 114.0 + v * 72.0 + (dist_c ** 1.4) * 22.0
    leaf[:, :, 2] = 66.0 + v * 32.0
    mid_vein = np.exp(-((u - 0.5) / 0.032) ** 2) * (1.0 - v * 0.45)
    diag_phase = (v * 6.5 - dist_c * 2.1) * math.pi
    lat_vein = (np.clip(np.cos(diag_phase), 0.0, 1.0) ** 14.0) * (1.0 - dist_c * 0.4) * 0.65
    vein = np.clip(mid_vein + lat_vein, 0.0, 1.0)
    leaf[:, :, 0] = leaf[:, :, 0] * (1.0 - vein) + 158.0 * vein
    leaf[:, :, 1] = leaf[:, :, 1] * (1.0 - vein) + 218.0 * vein
    leaf[:, :, 2] = leaf[:, :, 2] * (1.0 - vein) + 132.0 * vein
    save_prop_atlas_dir(Image.fromarray(np.clip(leaf, 0, 255).astype(np.uint8), "RGB"), "foliage_atlas.png")

    # 3. Flower-Petal Glass Lamp Gradient (256x256)
    fw, fh = 256, 256
    fy, fx = np.mgrid[0:fh, 0:fw].astype(np.float32)
    fv = 1.0 - fy / (fh - 1)
    fu = np.abs(fx / (fw - 1) - 0.5) * 2.0
    petal = np.zeros((fh, fw, 3), dtype=np.float32)
    petal[:, :, 0] = 255.0
    petal[:, :, 1] = np.clip(242.0 - fv * 76.0 - fu * 22.0, 120, 250)
    petal[:, :, 2] = np.clip(186.0 - fv * 98.0 - fu * 20.0, 65, 220)
    save_prop_atlas_dir(Image.fromarray(np.clip(petal, 0, 255).astype(np.uint8), "RGB"), "lamp_petal_atlas.png")

    # 4. Warm Slate-Indigo Wall (512x512)
    ww, wh = 512, 512
    wy, wx = np.mgrid[0:wh, 0:ww].astype(np.float32)
    wv = 1.0 - wy / (wh - 1)
    stripe = 0.5 + 0.5 * np.cos(wx * (2.0 * math.pi / 32.0))
    wall = np.zeros((wh, ww, 3), dtype=np.float32)
    ao_v = 0.80 + 0.20 * np.sin(np.clip(wv, 0, 1) * math.pi * 0.82)
    wall[:, :, 0] = (72.0 + stripe * 5.0 + wv * 14.0) * ao_v
    wall[:, :, 1] = (84.0 + stripe * 6.0 + wv * 18.0) * ao_v
    wall[:, :, 2] = (116.0 + stripe * 8.0 + wv * 22.0) * ao_v
    save_prop_atlas_dir(Image.fromarray(np.clip(wall, 0, 255).astype(np.uint8), "RGB"), "wall_atlas.png")

    # 5. Soft Staggered Walnut Floor Texture (512x512)
    flw, flh = 512, 512
    fly, flx = np.mgrid[0:flh, 0:flw].astype(np.float32)
    u_f = flx / flw
    v_f = fly / flh
    row = np.floor(v_f * 8.0)
    rv = (v_f * 8.0) - row
    stagger = np.where((row.astype(np.int32) % 2) == 1, 0.5, 0.0)
    cu = (u_f * 2.0 + stagger) % 1.0
    cid = np.floor(u_f * 2.0 + stagger).astype(np.int32) % 2
    seam_mask = (np.minimum(rv, 1.0 - rv) * (flh / 8.0) < 2.2) | (np.minimum(cu, 1.0 - cu) * (flw / 2.0) < 2.2)
    seam = np.where(seam_mask, 0.58, 1.0)
    tone = (((row * 37 + cid * 19) % 11) / 10.0) - 0.5
    grain = 0.5 + 0.5 * np.sin(u_f * 28.0 + row * 1.9 + np.sin(v_f * 42.0) * 1.4)
    fl = np.zeros((flh, flw, 3), dtype=np.float32)
    fl[:, :, 0] = (118.0 + tone * 14.0 + grain * 14.0) * seam
    fl[:, :, 1] = (82.0 + tone * 10.0 + grain * 10.0) * seam
    fl[:, :, 2] = (56.0 + tone * 7.0 + grain * 7.0) * seam
    save_prop_atlas_dir(Image.fromarray(np.clip(fl, 0, 255).astype(np.uint8), "RGB"), "floor_walnut.png")

    # 6. Framed Academy Art Print Atlas (1024x512 -> 3 distinct prints side-by-side: [0..1/3], [1/3..2/3], [2/3..1])
    aw, ah = 1024, 512
    art = Image.new("RGB", (aw, ah), (242, 238, 228))
    da = ImageDraw.Draw(art)
    # Panel 1 (0..341): Magic Academy Snowflake Crest on Deep Indigo Night
    da.rectangle([16, 16, 325, ah - 16], fill=(28, 38, 68), outline=(218, 186, 114), width=5)
    c1x, c1y = 170, 236
    for r, col in [(105, (112, 220, 226)), (82, (224, 194, 126)), (48, (148, 238, 232))]:
        da.ellipse([c1x - r, c1y - r, c1x + r, c1y + r], outline=col, width=3)
    for k in range(6):
        a = k * math.pi / 3.0
        da.line([(c1x, c1y), (c1x + math.cos(a) * 100, c1y + math.sin(a) * 100)], fill=(182, 246, 244), width=3)
        bx, by = c1x + math.cos(a) * 66, c1y + math.sin(a) * 66
        da.line([(bx, by), (bx + math.cos(a + 0.7) * 24, by + math.sin(a + 0.7) * 24)], fill=(182, 246, 244), width=2)
        da.line([(bx, by), (bx + math.cos(a - 0.7) * 24, by + math.sin(a - 0.7) * 24)], fill=(182, 246, 244), width=2)
    da.rectangle([62, 388, 278, 434], fill=(42, 58, 92), outline=(218, 186, 114), width=2)

    # Panel 2 (341..682): Moonlit Sakura Branch Botanical Study
    da.rectangle([357, 16, 666, ah - 16], fill=(246, 240, 230), outline=(176, 148, 108), width=4)
    da.rectangle([377, 36, 646, ah - 36], fill=(38, 52, 86))
    da.ellipse([518, 72, 608, 162], fill=(252, 244, 210))
    da.line([(392, 376), (484, 272), (596, 198)], fill=(86, 58, 52), width=8)
    da.line([(484, 272), (558, 296)], fill=(86, 58, 52), width=5)
    for px, py, pr in [(462, 260, 18), (508, 232, 21), (552, 214, 17), (592, 196, 19), (538, 286, 16), (434, 308, 15)]:
        da.ellipse([px - pr, py - pr, px + pr, py + pr], fill=(252, 184, 206))
        da.ellipse([px - pr // 2, py - pr // 2, px + pr // 2, py + pr // 2], fill=(255, 224, 236))

    # Panel 3 (682..1024): Sunset Academy Tower Sketch
    da.rectangle([698, 16, 1007, ah - 16], fill=(244, 236, 224), outline=(176, 148, 108), width=4)
    for sy in range(42, 410, 4):
        t = (sy - 42) / 368.0
        col = (int(94 + 148 * t), int(78 + 94 * t), int(146 - 24 * t))
        da.rectangle([718, sy, 987, sy + 4], fill=col)
    da.ellipse([812, 180, 892, 260], fill=(255, 212, 142))
    da.polygon([(718, 410), (718, 304), (776, 274), (820, 318), (854, 232), (892, 312), (948, 280), (987, 326), (987, 410)], fill=(44, 36, 62))
    da.rectangle([718, 410, 987, 470], fill=(64, 58, 92))
    save_prop_atlas_dir(art, "academy_art_atlas.png")

    # 7. Open Stitched Notebook Atlas (512x512: left page = CAD diagrams, right page = ruled notes)
    nw, nh = 512, 512
    nb = Image.new("RGB", (nw, nh), (248, 243, 232))
    dn = ImageDraw.Draw(nb)
    # Center stitched spine shadow & thread ticks
    for dx in range(-18, 19):
        shade = int(248 - (1.0 - abs(dx) / 18.0) * 42)
        dn.line([(256 + dx, 0), (256 + dx, nh)], fill=(shade, int(shade * 0.96), int(shade * 0.89)), width=1)
    for sy in range(28, nh - 20, 36):
        dn.line([(250, sy), (262, sy)], fill=(120, 92, 74), width=3)
    # Ruled lines on both pages
    for ly in range(48, nh - 28, 22):
        dn.line([(24, ly), (236, ly)], fill=(208, 218, 228), width=1)
        dn.line([(276, ly), (nw - 24, ly)], fill=(208, 218, 228), width=1)
    # Left page geometric CAD magic-circle sketch
    dn.ellipse([66, 98, 194, 226], outline=(56, 108, 128), width=3)
    dn.ellipse([86, 118, 174, 206], outline=(56, 108, 128), width=2)
    dn.polygon([(130, 102), (186, 196), (74, 196)], outline=(146, 86, 112), width=2)
    for wy in range(264, 440, 22):
        wlen = 135 + ((wy * 13) % 45)
        dn.line([(36, wy), (36 + wlen, wy)], fill=(78, 86, 106), width=2)
    # Right page neatly written notes + highlighted formula box
    dn.rounded_rectangle([292, 68, 468, 148], radius=8, fill=(232, 246, 244), outline=(64, 148, 138), width=2)
    for wy in range(180, 446, 22):
        wlen = 120 + ((wy * 17) % 62)
        dn.line([(292, wy), (292 + wlen, wy)], fill=(74, 82, 102), width=2)
    save_prop_atlas_dir(nb, "notebook_atlas.png")

    # 8. Snowflake Cork Coaster Atlas (256x256)
    cw, ch = 256, 256
    cy_i, cx_i = np.mgrid[0:ch, 0:cw].astype(np.float32)
    grain_c = np.sin(cx_i * 0.7 + np.cos(cy_i * 0.4) * 2.0) * 7.0 + np.cos(cy_i * 0.85) * 5.0
    cork = np.zeros((ch, cw, 3), dtype=np.float32)
    cork[:, :, 0] = np.clip(174.0 + grain_c, 0, 255)
    cork[:, :, 1] = np.clip(134.0 + grain_c * 0.8, 0, 255)
    cork[:, :, 2] = np.clip(92.0 + grain_c * 0.6, 0, 255)
    cork_img = Image.fromarray(cork.astype(np.uint8), "RGB")
    dc = ImageDraw.Draw(cork_img)
    cc = cw // 2
    dc.ellipse([18, 18, cw - 18, ch - 18], outline=(112, 78, 46), width=5)
    for k in range(6):
        a = k * math.pi / 3.0
        dc.line([(cc, cc), (cc + math.cos(a) * 74, cc + math.sin(a) * 74)], fill=(122, 86, 52), width=4)
        bx, by = cc + math.cos(a) * 46, cc + math.sin(a) * 46
        dc.line([(bx, by), (bx + math.cos(a + 0.75) * 20, by + math.sin(a + 0.75) * 20)], fill=(122, 86, 52), width=3)
        dc.line([(bx, by), (bx + math.cos(a - 0.75) * 20, by + math.sin(a - 0.75) * 20)], fill=(122, 86, 52), width=3)
    save_prop_atlas_dir(cork_img, "coaster_atlas.png")


def main() -> None:
    print("[prepare_mellow_art] Processing 2K anime vistas and studio textures...")
    process_vista("vista_morning", "Vista_Morning.png")
    process_vista("vista_noon", "Vista_Noon.png")
    process_vista("vista_sunset", "Vista_Sunset.png")
    process_vista("vista_night", "Vista_Night.png")
    process_square_tex("tex_warmhoneyoak", "Tex_WarmHoneyOak.png", (1024, 1024))
    process_square_tex("tex_bookshelfspines", "Tex_BookshelfSpines.png", (1024, 1024))
    # Zoom 1.18 crops out outer dark margin so the circular rug fills UV rad~0.92 cleanly
    process_square_tex("tex_emeraldmedallionrug", "Tex_EmeraldMedallionRug.png", (1024, 1024), zoom=1.18)
    process_holo_cad()
    build_highres_holo_keyboard()
    build_holo_sub_telemetry()
    build_holo_sub_ring()
    build_prop_atlases()
    print("[prepare_mellow_art] Done!")


if __name__ == "__main__":
    main()
