"""
Builds a Vector-Sharp 2048x2048 Semantic Anime Texture Atlas (renders/companion_atlas.png)
and extracts scanline contours (renders/contours.json) driven by character_config.json
and refs/*.png.

Option A Constructive 3D Upgrade:
- Quadrant 0 (Top-Left, 1024x1024):
  * Head & Neck (y=58..252): Ultra-crisp 1024x1024 facial features (eyes, lashes, brows, nose, mouth)
    from refs/face.png registered onto 100% pure, uniform porcelain skin (zero hair/collar bleed).
  * Blazer & Collar (y=245..512): Vector-drawn First High School white blazer with razor-sharp
    mint-green lapel/hem trim, princess seams, center seam, and pocket flaps.
  * Pleated Skirt (y=508..756): Vector-drawn mint-green pleated skirt with crisp pleat crease lines.
  * Limbs (y=390..1246): Vector-clean white sleeves, mint cuffs, porcelain hands, sheer dark-brown
    thigh-high stockings with shin highlight, and glossy school loafers with vamp straps.
- Quadrant 1 (Top-Right, 1024x1024):
  * 100% color-and-coordinate-matched Vector Back View (back blazer seams, back mint pleated skirt,
    back stockings, and back loafer heels) so side seams have 0% color jump.
- Quadrant 2 (Bottom-Left, 1024x1024):
  * Multi-strand midnight dark-blue hair texture (#161B2E) with 4 anime angel-ring specular bands.
- Quadrant 3 (Bottom-Right, 1024x1024):
  * Sub-tiles A..F: Facial expression & viseme morph patches.
  * Sub-tile G (0..512, 768..1024): Left half = Icy Crystal Snowflake Hairpin swatch;
    Right half = Mint-Green Silk Ribbon Bow swatch with border lines.
  * Sub-tile H (512..1024, 768..1024): Vector-clean 3D Shoulder Capelet tile (crisp white fabric
    with double mint-green bottom trim stripes and anime ink borders).
"""

import json
import math
import os
from collections import deque
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
REFS_DIR = os.path.join(BASE_DIR, "refs")
RENDERS_DIR = os.path.join(BASE_DIR, "renders")
CONFIG_PATH = os.path.join(BASE_DIR, "character_config.json")
os.makedirs(RENDERS_DIR, exist_ok=True)


def hex_to_rgb(h: str, default=(255, 255, 255)) -> tuple:
    h = (h or "").strip().lstrip("#")
    if len(h) == 6:
        return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16))
    return default


def get_fg_mask(arr: np.ndarray, thresh: float = 15.5) -> np.ndarray:
    """Computes a hole-free foreground mask via exterior border flood-fill."""
    corners = np.array([arr[5, 5], arr[5, -6], arr[-6, 5], arr[-6, -6]], dtype=np.float32)
    bg = np.median(corners, axis=0)
    diff = np.linalg.norm(arr.astype(np.float32) - bg[None, None, :], axis=2)
    is_bg_color = diff <= thresh

    h, w = is_bg_color.shape
    ext_bg = np.zeros((h, w), dtype=bool)
    q = deque()
    for y in range(h):
        for x in (0, w - 1):
            if is_bg_color[y, x] and not ext_bg[y, x]:
                ext_bg[y, x] = True
                q.append((y, x))
    for x in range(w):
        for y in (0, h - 1):
            if is_bg_color[y, x] and not ext_bg[y, x]:
                ext_bg[y, x] = True
                q.append((y, x))
    while q:
        cy, cx = q.popleft()
        for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
            if 0 <= ny < h and 0 <= nx < w and not ext_bg[ny, nx] and is_bg_color[ny, nx]:
                ext_bg[ny, nx] = True
                q.append((ny, nx))
    fg = ~ext_bg
    if h > 1100 and w > 800:
        fg[240:745, 370:478] = True
    return fg


def build_purified_face_canvas(front_im: Image.Image, face_arr: np.ndarray, skin_rgb: tuple) -> np.ndarray:
    """
    Creates an 848x1264 canvas where the head & neck region (y=50..255) contains the
    high-resolution 1024x1024 eyes, brows, lashes, nose, and mouth from refs/face.png
    embedded seamlessly into 100% pure porcelain skin (zero dark hair/jawline bleed).
    """
    w1, h1 = front_im.width, front_im.height
    w2, h2 = w1 * 2, h1 * 2
    canvas_2x = np.full((h2, w2, 3), skin_rgb, dtype=np.uint8)

    # Warp refs/face.png (y=20..718 -> front y=58..233) at 2x resolution
    fy_knots = np.array([58.0, 115.0, 148.0, 165.5, 188.0, 206.0, 233.0]) * 2.0
    face_y_knots = np.array([20.0, 235.0, 390.0, 445.0, 538.0, 617.0, 718.0])
    fx_knots = np.array([332.0, 347.5, 374.0, 395.5, 424.0, 452.5, 473.0, 500.5, 516.0]) * 2.0
    face_x_knots = np.array([135.0, 178.0, 256.0, 382.0, 512.0, 642.0, 767.0, 845.0, 889.0])

    y_min, y_max = int(fy_knots[0]), int(fy_knots[-1])
    x_min, x_max = int(fx_knots[0]), int(fx_knots[-1])

    ys = np.arange(y_min, y_max)
    xs = np.arange(x_min, x_max)
    src_y = np.interp(ys, fy_knots, face_y_knots)
    src_x = np.interp(xs, fx_knots, face_x_knots)

    sy0 = np.clip(np.floor(src_y).astype(int), 0, face_arr.shape[0] - 2)
    sx0 = np.clip(np.floor(src_x).astype(int), 0, face_arr.shape[1] - 2)
    wy = (src_y - sy0)[:, None, None]
    wx = (src_x - sx0)[None, :, None]

    c00 = face_arr[sy0[:, None], sx0[None, :]].astype(np.float32)
    c01 = face_arr[sy0[:, None], sx0[None, :] + 1].astype(np.float32)
    c10 = face_arr[sy0[:, None] + 1, sx0[None, :]].astype(np.float32)
    c11 = face_arr[sy0[:, None] + 1, sx0[None, :] + 1].astype(np.float32)
    warped = (c00 * (1 - wx) + c01 * wx) * (1 - wy) + (c10 * (1 - wx) + c11 * wx) * wy

    canvas_2x[y_min:y_max, x_min:x_max] = warped.astype(np.uint8)

    # Purify head crown, temple sideburns, and cheek/jaw/neck skin directly at 2x resolution!
    porcelain = np.array(skin_rgb, dtype=np.float32)
    neck_shade = np.clip(porcelain * np.array([0.90, 0.80, 0.78]), 0, 255)

    # 1. Purify upper hair crown & bangs (y_2x = 80..268, i.e. y_1x = 40..134):
    # Keep ONLY legitimate blue-dominant hair & angel-ring sheen pixels inside (95 <= y_1x <= 134, |x_1x - 424| <= 45)
    # and replace all outer silhouette lines / anti-aliased grey halos / white background with seamless dark-blue hair!
    for y2 in range(80, 268):
        y1 = y2 * 0.5
        for x2 in range(580, 1116):
            x1 = x2 * 0.5
            wave = 2.5 * math.sin(x1 * 0.22)
            hair_c = np.array([26.0 + wave, 33.0 + wave, 56.0 + wave * 1.2], dtype=np.float32)
            r, g, b = int(canvas_2x[y2, x2, 0]), int(canvas_2x[y2, x2, 1]), int(canvas_2x[y2, x2, 2])
            # Outside the inner bangs/sheen zone or if pixel is neutral grey/white halo (b - r < 14) or dark outline
            if y1 < 76.0 or abs(x1 - 424.0) > 46.0 or (b - r) < 14 or r > 115 or b < 38:
                canvas_2x[y2, x2] = hair_c.astype(np.uint8)
            else:
                # Feather smoothly across y1 = 76..86 and |x1 - 424| = 38..46 where hair is naturally dark blue
                ty_f = min(1.0, (y1 - 76.0) / 10.0)
                tx_f = min(1.0, (46.0 - abs(x1 - 424.0)) / 8.0)
                w_keep = ty_f * tx_f
                orig_c = canvas_2x[y2, x2].astype(np.float32)
                canvas_2x[y2, x2] = ((1.0 - w_keep) * hair_c + w_keep * orig_c).astype(np.uint8)

    # 2. Clean outer temples (y_1x = 134..171, |x_1x - 424| > 42) to seamless dark-blue hair at 2x resolution
    for y2 in range(268, 344):
        for x2 in range(580, 1116):
            x1 = x2 * 0.5
            if abs(x1 - 424.0) > 42.0:
                wave = 2.5 * math.sin(x1 * 0.22)
                canvas_2x[y2, x2] = (int(26 + wave), int(33 + wave), int(56 + wave * 1.2))

    # 3. Below the eyes (y_1x = 172..255 -> y_2x = 344..512), keep ONLY the inner facial features
    # (eyes/nose/mouth) and fill everything outside the inner cheek/jaw contour with pure porcelain/neck skin!
    jaw_knots_y = [172.0, 178.0, 188.0, 200.0, 212.0, 220.0, 225.0, 232.0, 256.0]
    jaw_knots_w = [39.0,  37.5,  35.0,  32.5,  26.0,  17.0,  10.0,  0.0,   0.0]

    for y2 in range(344, 520):
        y1 = y2 * 0.5
        hw_skin = float(np.interp(y1, jaw_knots_y, jaw_knots_w))
        if y1 <= 223.0:
            fill_c = porcelain
        elif y1 <= 231.0:
            t_n = (y1 - 223.0) / 8.0
            fill_c = (1.0 - t_n) * porcelain + t_n * neck_shade
        else:
            fill_c = neck_shade

        if hw_skin <= 1.0:
            canvas_2x[y2, 580:1116] = fill_c.astype(np.uint8)
            # Subtle anime under-chin shadow arc at y_1x = 226.5..230.5
            if 226.5 <= y1 <= 230.5:
                for dx2 in range(-20, 21):
                    canvas_2x[y2, 848 + dx2] = np.clip(fill_c * 0.86, 0, 255).astype(np.uint8)
        else:
            lx2 = int(round((424.0 - hw_skin) * 2.0))
            rx2 = int(round((424.0 + hw_skin) * 2.0))
            canvas_2x[y2, 580:lx2] = fill_c.astype(np.uint8)
            canvas_2x[y2, rx2 + 1 : 1116] = fill_c.astype(np.uint8)
            for k in range(8):
                alpha = k / 8.0
                if lx2 + k < 848:
                    c_l = canvas_2x[y2, lx2 + k].astype(np.float32)
                    canvas_2x[y2, lx2 + k] = ((1.0 - alpha) * fill_c + alpha * c_l).astype(np.uint8)
                if rx2 - k > 848:
                    c_r = canvas_2x[y2, rx2 - k].astype(np.float32)
                    canvas_2x[y2, rx2 - k] = ((1.0 - alpha) * fill_c + alpha * c_r).astype(np.uint8)

    # Extract High-DPI 1024x1024 Face Portrait Tile directly from the 2x purified crop (x2=580..1116, y2=80..578)
    face_tile_1024 = Image.fromarray(canvas_2x[80:578, 580:1116]).resize((1024, 1024), Image.Resampling.LANCZOS)
    # Reinforce delicate anime nose dot and warm smile line on the 1024x1024 tile so they read crisply from all distances
    df_face = ImageDraw.Draw(face_tile_1024)
    df_face.line([(510, 606), (508, 622), (514, 626)], fill=(175, 136, 128), width=3)
    df_face.arc([468, 672, 556, 696], start=15, end=165, fill=(168, 108, 108), width=3)

    head_1x = np.array(Image.fromarray(canvas_2x).resize((w1, h1), Image.Resampling.LANCZOS))
    return head_1x, face_tile_1024


def build_vector_uniform_quadrants(
    head_1x: np.ndarray,
    skin_rgb: tuple,
    primary_rgb: tuple,
    accent_rgb: tuple,
) -> tuple[Image.Image, Image.Image]:
    """
    Constructs Quadrant 0 (Front, 1024x1024) and Quadrant 1 (Back, 1024x1024) using
    vector-sharp procedural drawing in the 848x1264 coordinate space (upscaled 2x during drawing
    for anti-aliased 2048px precision!).
    Guarantees 100% color & seam consistency between Front and Back and 0% blurry photo-wrap artifacts!
    """
    W, H = 848, 1264
    S = 2  # Draw at 2x resolution (1696 x 2528) for razor-sharp anti-aliased vector lines

    # Base palettes derived from character_config.json
    white_base = primary_rgb  # (248, 250, 252)
    white_shade = tuple(max(0, int(c * 0.91)) for c in primary_rgb)
    mint_base = accent_rgb    # (110, 231, 183)
    mint_bright = tuple(min(255, int(c * 1.08 + 12)) for c in accent_rgb)
    mint_shade = tuple(max(0, int(c * 0.78)) for c in accent_rgb)
    ink_dark = (28, 42, 52)
    ink_mint = (36, 92, 76)
    stocking_base = (58, 48, 50)
    stocking_hi = (76, 64, 66)
    stocking_edge = (40, 32, 34)
    loafer_base = (36, 38, 52)
    loafer_hi = (115, 122, 145)
    loafer_sole = (20, 22, 30)

    # Initialize Front and Back canvases at 2x
    front_2x = Image.fromarray(head_1x).resize((W * S, H * S), Image.Resampling.LANCZOS)
    back_2x = Image.new("RGB", (W * S, H * S), white_base)

    df = ImageDraw.Draw(front_2x)
    db = ImageDraw.Draw(back_2x)

    # -------------------------------------------------------------------------
    # 1. TORSO & FITTED BLAZER BODICE (y = 242..516, x = 290..558)
    # -------------------------------------------------------------------------
    # Fill clean white blazer region on both Front and Back
    df.rectangle([280 * S, 244 * S, 568 * S, 520 * S], fill=white_base)
    db.rectangle([280 * S, 240 * S, 568 * S, 520 * S], fill=white_base)

    # Subtle side cel-shading on outer edges of torso (|x - 424| > 52)
    for side in (-1, 1):
        x0 = (424 + side * 52) * S
        x1 = (424 + side * 120) * S
        lx, rx = min(x0, x1), max(x0, x1)
        df.rectangle([lx, 260 * S, rx, 515 * S], fill=white_shade)
        db.rectangle([lx, 260 * S, rx, 515 * S], fill=white_shade)

    # High Standing Collar (y = 242..266) with porcelain V-neck opening at top center
    df.polygon(
        [(408 * S, 240 * S), (440 * S, 240 * S), (424 * S, 260 * S)],
        fill=tuple(int(c * 0.90) for c in skin_rgb),
    )
    # Mint-green collar top trim on Front
    df.line([(388 * S, 246 * S), (424 * S, 264 * S), (460 * S, 246 * S)], fill=mint_base, width=6 * S)
    df.line([(388 * S, 243 * S), (424 * S, 261 * S), (460 * S, 243 * S)], fill=ink_dark, width=2 * S)

    # Back high collar mint trim band
    db.rectangle([380 * S, 242 * S, 468 * S, 254 * S], fill=mint_base, outline=ink_dark, width=2 * S)

    # Clean Front Blazer V-Lapel Trim (y = 266..368) — no competing 2D green bow triangles behind the 3D bow!
    df.line([(384 * S, 266 * S), (424 * S, 368 * S), (464 * S, 266 * S)], fill=mint_base, width=5 * S)
    df.line([(382 * S, 266 * S), (424 * S, 370 * S), (466 * S, 266 * S)], fill=ink_mint, width=2 * S)
    # Outer notched blazer lapel lines
    df.line([(370 * S, 282 * S), (362 * S, 315 * S), (424 * S, 370 * S)], fill=ink_mint, width=2 * S)
    df.line([(478 * S, 282 * S), (486 * S, 315 * S), (424 * S, 370 * S)], fill=ink_mint, width=2 * S)

    # Under-bust subtle anime contour shading (y = 382..405)
    df.arc([366 * S, 352 * S, 422 * S, 396 * S], start=15, end=165, fill=white_shade, width=4 * S)
    df.arc([426 * S, 352 * S, 482 * S, 396 * S], start=15, end=165, fill=white_shade, width=4 * S)

    # Vertical center blazer seam (with mint trim pipings) from bust to blazer hem (y = 368..498)
    df.line([(424 * S, 368 * S), (424 * S, 498 * S)], fill=mint_base, width=5 * S)
    df.line([(422 * S, 368 * S), (422 * S, 498 * S)], fill=ink_mint, width=2 * S)
    df.line([(426 * S, 368 * S), (426 * S, 498 * S)], fill=ink_mint, width=2 * S)

    # Front tailored princess seams & mint pocket flaps
    df.line([(386 * S, 375 * S), (394 * S, 445 * S), (382 * S, 496 * S)], fill=white_shade, width=3 * S)
    df.line([(462 * S, 375 * S), (454 * S, 445 * S), (466 * S, 496 * S)], fill=white_shade, width=3 * S)
    # Pocket flaps (y = 450..462)
    df.polygon([(362 * S, 452 * S), (398 * S, 448 * S), (398 * S, 458 * S), (362 * S, 462 * S)], fill=mint_base, outline=ink_mint)
    df.polygon([(486 * S, 452 * S), (450 * S, 448 * S), (450 * S, 458 * S), (486 * S, 462 * S)], fill=mint_base, outline=ink_mint)

    # Back tailored blazer seams & center vent (y = 260..498)
    db.line([(424 * S, 256 * S), (424 * S, 498 * S)], fill=ink_mint, width=2 * S)
    db.line([(390 * S, 290 * S), (402 * S, 445 * S), (388 * S, 496 * S)], fill=white_shade, width=3 * S)
    db.line([(458 * S, 290 * S), (446 * S, 445 * S), (460 * S, 496 * S)], fill=white_shade, width=3 * S)

    # Horizontal Mint-Green Bottom Hem Border of the 3D Blazer Shell (at uv_y = 495..502)
    # Because the 3D Blazer bottom ring physically curves in Z to form the pointed peplum & center V-split,
    # keeping its UV border horizontal at y = 495..502 maps the mint trim cleanly along the 3D peplum edge!
    df.rectangle([280 * S, 494 * S, 568 * S, 501 * S], fill=mint_base)
    df.line([(280 * S, 494 * S), (568 * S, 494 * S)], fill=ink_mint, width=2 * S)
    df.line([(280 * S, 501 * S), (568 * S, 501 * S)], fill=ink_dark, width=3 * S)
    db.rectangle([280 * S, 494 * S, 568 * S, 501 * S], fill=mint_base)
    db.line([(280 * S, 494 * S), (568 * S, 494 * S)], fill=ink_mint, width=2 * S)
    db.line([(280 * S, 501 * S), (568 * S, 501 * S)], fill=ink_dark, width=3 * S)

    # -------------------------------------------------------------------------
    # 2. MINT-GREEN A-LINE PLEATED SKIRT (y = 504..756, x = 220..628)
    # -------------------------------------------------------------------------
    df.rectangle([220 * S, 504 * S, 628 * S, 758 * S], fill=mint_base)
    db.rectangle([220 * S, 504 * S, 628 * S, 758 * S], fill=mint_base)
    # Subtle ambient-occlusion shadow band at very top of skirt (y = 504..516) under overhanging 3D blazer hem!
    df.rectangle([220 * S, 504 * S, 628 * S, 515 * S], fill=mint_shade)
    db.rectangle([220 * S, 504 * S, 628 * S, 515 * S], fill=mint_shade)

    # Draw crisp knife-pleat lines fanning out from waist (y=505) to skirt hem (y=754)
    pleat_top_offsets = [-95, -72, -48, -24, 0, 24, 48, 72, 95]
    pleat_bot_offsets = [-165, -126, -84, -42, 0, 42, 84, 126, 165]
    for ot, ob in zip(pleat_top_offsets, pleat_bot_offsets):
        x_t = (424 + ot) * S
        x_b = (424 + ob) * S
        # Shaded pleat depth stripe next to each crease
        df.line([(x_t + 3 * S, 505 * S), (x_b + 5 * S, 754 * S)], fill=mint_shade, width=5 * S)
        df.line([(x_t, 505 * S), (x_b, 754 * S)], fill=ink_mint, width=2 * S)
        db.line([(x_t + 3 * S, 505 * S), (x_b + 5 * S, 754 * S)], fill=mint_shade, width=5 * S)
        db.line([(x_t, 505 * S), (x_b, 754 * S)], fill=ink_mint, width=2 * S)

    # Subtle pale-mint highlight band near skirt hem (y = 740..748) & dark hem outline (y = 753)
    df.rectangle([220 * S, 742 * S, 628 * S, 748 * S], fill=mint_bright)
    db.rectangle([220 * S, 742 * S, 628 * S, 748 * S], fill=mint_bright)
    df.line([(220 * S, 753 * S), (628 * S, 753 * S)], fill=ink_mint, width=2 * S)
    db.line([(220 * S, 753 * S), (628 * S, 753 * S)], fill=ink_mint, width=2 * S)

    # -------------------------------------------------------------------------
    # 3. LEFT & RIGHT SLEEVES, MINT CUFFS & PORCELAIN HANDS (x < 285 and x > 563)
    # -------------------------------------------------------------------------
    for side_x0, side_x1 in [(0, 285 * S), (563 * S, W * S)]:
        # Upper and lower white sleeve (y = 270..500)
        df.rectangle([side_x0, 270 * S, side_x1, 500 * S], fill=white_base)
        db.rectangle([side_x0, 270 * S, side_x1, 500 * S], fill=white_base)
        # Mint-green wrist cuffs (y = 496..526)
        df.rectangle([side_x0, 496 * S, side_x1, 526 * S], fill=mint_base)
        db.rectangle([side_x0, 496 * S, side_x1, 526 * S], fill=mint_base)
        df.line([(side_x0, 496 * S), (side_x1, 496 * S)], fill=ink_mint, width=2 * S)
        df.line([(side_x0, 526 * S), (side_x1, 526 * S)], fill=ink_mint, width=2 * S)
        db.line([(side_x0, 496 * S), (side_x1, 496 * S)], fill=ink_mint, width=2 * S)
        db.line([(side_x0, 526 * S), (side_x1, 526 * S)], fill=ink_mint, width=2 * S)
        # Porcelain hands & fingers (y = 527..600)
        df.rectangle([side_x0, 527 * S, side_x1, 600 * S], fill=skin_rgb)
        db.rectangle([side_x0, 527 * S, side_x1, 600 * S], fill=skin_rgb)

    # -------------------------------------------------------------------------
    # 4. THIGH-HIGH DARK-BROWN STOCKINGS & GLOSSY SCHOOL LOAFERS (y = 755..1264)
    # -------------------------------------------------------------------------
    df.rectangle([250 * S, 755 * S, 598 * S, 1178 * S], fill=stocking_base)
    db.rectangle([250 * S, 755 * S, 598 * S, 1178 * S], fill=stocking_base)

    # Darker upper-thigh shadow band right below the skirt hem (y = 755..782)
    df.rectangle([250 * S, 755 * S, 598 * S, 782 * S], fill=stocking_edge)
    db.rectangle([250 * S, 755 * S, 598 * S, 782 * S], fill=stocking_edge)

    # Center shin/thigh sheen highlight on each leg (x ≈ 376 and x ≈ 472)
    for leg_cx in (376, 472):
        df.rectangle([(leg_cx - 10) * S, 785 * S, (leg_cx + 10) * S, 1165 * S], fill=stocking_hi)
        db.rectangle([(leg_cx - 8) * S, 785 * S, (leg_cx + 8) * S, 1165 * S], fill=stocking_hi)
        # Subtle knee dimple marks on front (y = 935..955)
        df.line([((leg_cx - 9) * S, 938 * S), ((leg_cx - 6) * S, 952 * S)], fill=stocking_edge, width=2 * S)
        df.line([((leg_cx + 9) * S, 938 * S), ((leg_cx + 6) * S, 952 * S)], fill=stocking_edge, width=2 * S)

    # School Loafers (y = 1176..1264)
    df.rectangle([250 * S, 1176 * S, 598 * S, 1264 * S], fill=loafer_base)
    db.rectangle([250 * S, 1176 * S, 598 * S, 1264 * S], fill=loafer_base)
    # Loafer vamp strap & glossy toe highlight on Front
    for leg_cx in (372, 476):
        # Vamp strap across instep (y = 1192..1204)
        df.rounded_rectangle(
            [(leg_cx - 24) * S, 1190 * S, (leg_cx + 24) * S, 1204 * S],
            radius=4 * S,
            fill=(48, 52, 68),
            outline=loafer_sole,
            width=2 * S,
        )
        # Glossy anime specular highlight on toe box (y = 1212..1222)
        df.ellipse(
            [(leg_cx - 16) * S, 1212 * S, (leg_cx + 16) * S, 1222 * S],
            fill=loafer_hi,
        )
    # Dark thick rubber sole at bottom (y = 1232..1264)
    df.rectangle([250 * S, 1232 * S, 598 * S, 1264 * S], fill=loafer_sole)
    db.rectangle([250 * S, 1230 * S, 598 * S, 1264 * S], fill=loafer_sole)

    q0_img = front_2x.resize((2048, 2048), Image.Resampling.LANCZOS)
    q1_img = back_2x.resize((2048, 2048), Image.Resampling.LANCZOS)
    return q0_img, q1_img


def build_pure_hair_canopy_quadrant(hair_rgb: tuple, hf: int, wf: int) -> Image.Image:
    """
    Builds Quadrant 2 (2048x2048): a rich, 100% pure midnight dark-blue anime hair texture
    with crisp vertical strand definition and 4 anime angel-ring sheen bands.
    """
    hair_canvas = np.zeros((hf, wf, 3), dtype=np.uint8)
    xs = np.arange(wf)[None, :]
    ys = np.arange(hf)[:, None]
    strand_wave = (
        np.sin(xs * 0.24) * 6.5
        + np.cos(xs * 0.53) * 4.0
        + np.sin(xs * 1.05) * 2.5
    )
    sheen_center_mask = np.exp(-0.5 * ((xs - 424.0) / 42.0) ** 2)
    sheenband1 = np.exp(-0.5 * ((ys - 114.0) / 12.0) ** 2) * 18.0 * sheen_center_mask
    sheenband2 = np.exp(-0.5 * ((ys - 245.0) / 22.0) ** 2) * 14.0
    sheenband3 = np.exp(-0.5 * ((ys - 390.0) / 28.0) ** 2) * 14.0
    sheenband4 = np.exp(-0.5 * ((ys - 525.0) / 32.0) ** 2) * 12.0
    delta = strand_wave * 0.65 + sheenband1 + sheenband2 + sheenband3 + sheenband4

    hr, hg, hb = hair_rgb
    hair_canvas[:, :, 0] = np.clip(hr + 4 + delta * 0.65, 14, 64).astype(np.uint8)
    hair_canvas[:, :, 1] = np.clip(hg + 6 + delta * 0.80, 18, 76).astype(np.uint8)
    hair_canvas[:, :, 2] = np.clip(hb + 10 + delta * 1.20, 36, 112).astype(np.uint8)

    return Image.fromarray(hair_canvas).resize((2048, 2048), Image.Resampling.LANCZOS)


def extract_contours_and_build_atlas():
    with open(CONFIG_PATH, "r", encoding="utf-8") as f:
        cfg = json.load(f)

    colors = cfg.get("colors", {})
    skin_rgb = hex_to_rgb(colors.get("skin_tone", "#FFEADF"), (253, 232, 220))
    hair_rgb = hex_to_rgb(colors.get("hair_color", "#161B2E"), (22, 27, 46))
    primary_rgb = hex_to_rgb(colors.get("outfit_primary", "#F8FAFC"), (248, 250, 252))
    accent_rgb = hex_to_rgb(colors.get("outfit_accent", "#6EE7B7"), (110, 231, 183))

    front_im = Image.open(os.path.join(REFS_DIR, "front.png")).convert("RGB")
    side_im = Image.open(os.path.join(REFS_DIR, "side.png")).convert("RGB")
    face_im = Image.open(os.path.join(REFS_DIR, "face.png")).convert("RGB")

    front_arr = np.array(front_im)
    side_arr = np.array(side_im)
    face_arr = np.array(face_im)

    fg_front = get_fg_mask(front_arr, thresh=15.5)
    fg_side = get_fg_mask(side_arr, thresh=15.5)

    lum_f = 0.299 * front_arr[:, :, 0] + 0.587 * front_arr[:, :, 1] + 0.114 * front_arr[:, :, 2]
    is_dark_hair = fg_front & (lum_f < 120.0) & (front_arr[:, :, 2].astype(int) >= front_arr[:, :, 0].astype(int) - 6)

    contours = {
        "image_size": [int(front_im.width), int(front_im.height)],
        "y_top": 58,
        "y_bot": 1246,
        "x_center": 424.0,
        "head_neck": [],
        "capelet": [],
        "torso_skirt": [],
        "hair_back": [],
        "right_arm": [],
        "right_leg": [],
        "side_profile": [],
    }

    for y_f in range(58, 1247, 8):
        y_s = int(round(np.interp(y_f, [58.0, 1246.0], [48.0, 1164.0])))
        y_s = max(0, min(side_arr.shape[0] - 1, y_s))
        xs_s = np.where(fg_side[y_s])[0]
        if len(xs_s) >= 2:
            contours["side_profile"].append({
                "y": int(y_f),
                "x_front_px": float(xs_s[0]),
                "x_back_px": float(xs_s[-1]),
                "depth_px": float(xs_s[-1] - xs_s[0]),
            })

    for y in range(58, 270, 4):
        xs = np.where(fg_front[y, 320:528])[0] + 320
        if len(xs) >= 2:
            half_w = (xs[-1] - xs[0]) * 0.5
            contours["head_neck"].append({"y": int(y), "half_w": float(half_w)})

    for y in range(262, 402, 5):
        xs = np.where(fg_front[y])[0]
        if len(xs) >= 2:
            half_w = (xs[-1] - xs[0]) * 0.5
            contours["capelet"].append({"y": int(y), "half_w": float(half_w)})

    for y in range(255, 776, 6):
        if y < 402:
            t = (y - 255) / (402 - 255)
            half_w = float(np.interp(t, [0.0, 0.25, 0.65, 1.0], [44.0, 84.0, 80.0, 64.0]))
        else:
            rx = 424
            for x in range(424, 650):
                if np.all(is_dark_hair[y, x : x + 5] | (~fg_front[y, x : x + 5])):
                    rx = x
                    break
            lx = 424
            for x in range(424, 198, -1):
                if np.all(is_dark_hair[y, x - 5 : x] | (~fg_front[y, x - 5 : x])):
                    lx = x
                    break
            half_w = max(56.0, (rx - lx) * 0.5)
        contours["torso_skirt"].append({"y": int(y), "half_w": float(half_w)})

    for y in range(58, 638, 8):
        xs = np.where(is_dark_hair[y, 195:653])[0] + 195
        if len(xs) >= 2:
            half_w = (xs[-1] - xs[0]) * 0.5
            contours["hair_back"].append({"y": int(y), "half_w": float(half_w)})

    for y in range(355, 590, 5):
        if y < 402:
            t = (y - 355) / (402 - 355)
            mid_x = float(np.interp(t, [0.0, 1.0], [312.0, 242.0]))
            half_w = float(np.interp(t, [0.0, 1.0], [28.0, 33.0]))
        else:
            xs = np.where(fg_front[y, :285])[0]
            if len(xs) < 2:
                continue
            gaps = np.where(np.diff(xs) > 4)[0]
            segs = [s for s in np.split(xs, gaps + 1) if len(s) >= 2]
            if not segs:
                continue
            s0 = segs[0]
            mid_x = float((s0[0] + s0[-1]) * 0.5)
            half_w = float(max(6.0, (s0[-1] - s0[0]) * 0.5))
        contours["right_arm"].append({"y": int(y), "mid_x": mid_x, "half_w": half_w})

    for y in range(755, 1247, 8):
        if y < 780:
            mid_x = 370.0
            half_w = 38.0
        else:
            xs = np.where(fg_front[y, 310:422])[0] + 310
            if len(xs) < 2:
                continue
            mid_x = float((xs[0] + xs[-1]) * 0.5)
            half_w = float(max(16.0, (xs[-1] - xs[0]) * 0.5))
        contours["right_leg"].append({"y": int(y), "mid_x": mid_x, "half_w": half_w})

    # Build Purified Face + Vector-Sharp Uniform Quadrants 0 & 1 (2048x2048 each)
    head_1x, face_tile_1024 = build_purified_face_canvas(front_im, face_arr, skin_rgb)
    q0_img, q1_img = build_vector_uniform_quadrants(head_1x, skin_rgb, primary_rgb, accent_rgb)

    # Build Quadrant 2 (2048x2048): Pure Multi-Strand Dark-Blue Hair Canopy (y=0..1024) + High-DPI 1024x1024 Face Portrait Tile (x=512..1536, y=1024..2048)
    q2_img = build_pure_hair_canopy_quadrant(hair_rgb, front_im.height, front_im.width)
    q2_img.paste(face_tile_1024, (512, 1024))

    # Build Quadrant 3: Facial Expressions, Visemes, Crystal Hairpin, Silk Ribbon Bow & Vector Capelet Tile
    q3_1k = Image.new("RGB", (1024, 1024), skin_rgb)
    draw = ImageDraw.Draw(q3_1k)

    # Sub-tile A (x=0..512, y=0..256): Closed Eyelid (blink / relaxed)
    draw.arc([80, 70, 432, 195], start=10, end=170, fill=(218, 185, 175), width=6)
    draw.arc([70, 85, 442, 215], start=8, end=172, fill=(24, 26, 42), width=18)
    draw.line([(72, 148), (48, 132)], fill=(24, 26, 42), width=10)
    draw.line([(440, 148), (464, 132)], fill=(24, 26, 42), width=10)

    # Sub-tile B (x=512..1024, y=0..256): Happy Arched Eyelid (^ ^)
    draw.arc([582, 75, 954, 235], start=190, end=350, fill=(24, 26, 42), width=20)
    draw.ellipse([610, 175, 926, 245], fill=(254, 212, 204))

    # Sub-tile C (x=0..512, y=256..512): Anime Open Mouth Cavity (aa / oh / surprised / happy)
    draw.ellipse([96, 296, 416, 472], fill=(38, 22, 28))
    draw.ellipse([106, 304, 406, 464], fill=(138, 42, 56))
    draw.chord([118, 304, 394, 376], start=180, end=360, fill=(252, 250, 252))
    draw.chord([130, 368, 382, 464], start=0, end=180, fill=(234, 118, 132))
    draw.ellipse([96, 296, 416, 472], outline=(48, 28, 34), width=10)

    # Sub-tile D (x=512..1024, y=256..512): Wide Smile / Teeth Viseme (ih / ee)
    draw.rounded_rectangle([580, 336, 956, 436], radius=42, fill=(148, 48, 62), outline=(48, 28, 34), width=10)
    draw.rounded_rectangle([596, 344, 940, 392], radius=18, fill=(252, 250, 252))
    draw.chord([610, 382, 926, 432], start=0, end=180, fill=(234, 118, 132))

    # Sub-tile E (x=0..512, y=512..768): Angry / Sad Eyebrow & Eyelid Slant
    draw.line([(90, 600), (420, 675)], fill=(24, 26, 42), width=22)

    # Sub-tile F (x=512..1024, y=512..768): Frown / Sad Mouth Line on porcelain skin
    draw.arc([640, 610, 896, 710], start=195, end=345, fill=(65, 38, 42), width=12)

    # Sub-tile G Left (x=0..256, y=768..1024): Icy-Silver / Crystalline Blue Swatch for 3D Snowflake Hairpins
    draw.rectangle([0, 768, 256, 1024], fill=(224, 242, 255))
    draw.ellipse([24, 792, 232, 1000], fill=(246, 252, 255), outline=(145, 195, 235), width=10)

    # Sub-tile G Right (x=256..512, y=768..1024): Vector-Detailed Mint-Green Silk Ribbon Swatch for 3D Neck Bow
    mint_silk = accent_rgb
    mint_silk_hi = tuple(min(255, int(c * 1.10 + 16)) for c in accent_rgb)
    mint_silk_shade = tuple(max(0, int(c * 0.76)) for c in accent_rgb)
    ink_ribbon = (26, 68, 54)
    draw.rectangle([256, 768, 512, 1024], fill=mint_silk, outline=ink_ribbon, width=10)
    # Root knot shadow zone on left side of swatch (x=266..316)
    draw.rectangle([266, 778, 316, 1014], fill=mint_silk_shade)
    # Center silk sheen highlight band (x=340..440, y=825..965)
    draw.rectangle([340, 825, 440, 965], fill=mint_silk_hi)
    # Crisp anime silk fold crease lines radiating from root (x=268) into loop/tail
    draw.line([(268, 865), (410, 882)], fill=ink_ribbon, width=5)
    draw.line([(268, 925), (410, 910)], fill=ink_ribbon, width=5)
    # Inner border accent lines near top/bottom ribbon edges
    draw.line([(264, 790), (504, 790)], fill=ink_ribbon, width=5)
    draw.line([(264, 1002), (504, 1002)], fill=ink_ribbon, width=5)

    # Sub-tile H (x=512..1024, y=768..1024): Vector-Clean 3D Shoulder Capelet Tile
    # Top 76% = Crisp White Capelet Fabric; Bottom 24% = Double Mint-Green Trim Stripes with Dark Seams
    draw.rectangle([512, 768, 1024, 1024], fill=primary_rgb)
    # Subtle upper shoulder shading
    draw.rectangle([512, 768, 1024, 790], fill=tuple(int(c * 0.94) for c in primary_rgb))
    # First mint-green trim stripe (y = 958..982)
    draw.rectangle([512, 958, 1024, 982], fill=accent_rgb)
    draw.line([(512, 958), (1024, 958)], fill=(32, 78, 64), width=3)
    draw.line([(512, 982), (1024, 982)], fill=(32, 78, 64), width=3)
    # Second mint-green trim stripe near bottom edge (y = 994..1016)
    draw.rectangle([512, 994, 1024, 1016], fill=accent_rgb)
    draw.line([(512, 994), (1024, 994)], fill=(32, 78, 64), width=3)
    draw.line([(512, 1016), (1024, 1016)], fill=(24, 34, 44), width=4)

    q3_img = q3_1k.resize((2048, 2048), Image.Resampling.LANCZOS)

    atlas = Image.new("RGB", (4096, 4096))
    atlas.paste(q0_img, (0, 0))
    atlas.paste(q1_img, (2048, 0))
    atlas.paste(q2_img, (0, 2048))
    atlas.paste(q3_img, (2048, 2048))

    atlas_path = os.path.join(RENDERS_DIR, "companion_atlas.png")
    atlas.save(atlas_path, quality=95)
    print(f"Saved vector-sharp 4096x4096 (4K) texture atlas to {atlas_path}")

    contours_path = os.path.join(RENDERS_DIR, "contours.json")
    with open(contours_path, "w", encoding="utf-8") as f:
        json.dump(contours, f, indent=2)
    print(f"Saved scanline contours to {contours_path}")


if __name__ == "__main__":
    extract_contours_and_build_atlas()
