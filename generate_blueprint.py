#!/usr/bin/env python3
"""
Reusable Phase 1 Blueprint Proportion Generator.
Reads `character_config.json` and generates `refs/blueprint_proportions.png`
(front & side 2D A-pose mannequin guide with exact head-grid markings, bust
projection, waist slimness taper, hip width, shoulder width, thigh fullness,
and leg-length ratio) plus outputs dynamic Nano Banana prompts.
"""

import json
import math
import os
import sys
from PIL import Image, ImageDraw, ImageFont


def describe_proportions(props: dict) -> dict:
    """Derive explicit natural-language proportion descriptors from numeric config."""
    h_heads = float(props.get("height_in_heads", 7.5))
    bust = float(props.get("bust_size", 1.1))
    waist = float(props.get("waist_slimness", 0.75))
    hips = float(props.get("hip_width", 1.1))
    thighs = float(props.get("thigh_fullness", 1.05))
    shoulders = float(props.get("shoulder_width", 0.88))
    leg_ratio = float(props.get("leg_length_ratio", 0.53))

    if h_heads <= 3.5:
        height_desc = f"chibi {h_heads:.1f}-heads-tall proportions"
    elif h_heads <= 6.2:
        height_desc = f"petite {h_heads:.1f}-heads-tall anime proportions"
    elif h_heads <= 7.2:
        height_desc = f"standard {h_heads:.1f}-heads-tall anime proportions"
    else:
        height_desc = f"tall, graceful {h_heads:.1f}-heads-tall anime proportions"

    if bust < 0.75:
        bust_desc = f"petite/flat bust (bust_size={bust:.2f})"
    elif bust < 1.05:
        bust_desc = f"medium balanced anime bust (bust_size={bust:.2f})"
    elif bust < 1.25:
        bust_desc = f"full, shapely medium-large anime bust with clear side projection (bust_size={bust:.2f})"
    else:
        bust_desc = f"large, curvy anime bust with prominent forward projection (bust_size={bust:.2f})"

    if waist < 0.70:
        waist_desc = f"ultra-slim hourglass waist taper (waist_slimness={waist:.2f})"
    elif waist < 0.88:
        waist_desc = f"slender, cinch-tapered hourglass anime waist (waist_slimness={waist:.2f})"
    elif waist < 1.08:
        waist_desc = f"natural standard waist width (waist_slimness={waist:.2f})"
    else:
        waist_desc = f"broad waist profile (waist_slimness={waist:.2f})"

    if hips < 0.90:
        hip_desc = f"narrow slender hips (hip_width={hips:.2f})"
    elif hips < 1.05:
        hip_desc = f"balanced feminine hips (hip_width={hips:.2f})"
    elif hips < 1.25:
        hip_desc = f"curvy, softly flared feminine hips (hip_width={hips:.2f})"
    else:
        hip_desc = f"wide, pronounced curvy hip silhouette (hip_width={hips:.2f})"

    return {
        "height_desc": height_desc,
        "bust_desc": bust_desc,
        "waist_desc": waist_desc,
        "hip_desc": hip_desc,
        "summary": (
            f"{height_desc}, {bust_desc}, {waist_desc}, {hip_desc}, "
            f"shoulder_width={shoulders:.2f}, thigh_fullness={thighs:.2f}, "
            f"leg_length_ratio={leg_ratio:.2f} ({leg_ratio*100:.0f}% leg-to-height ratio)"
        ),
    }


def generate_blueprint(config_path: str = "character_config.json", out_path: str = "refs/blueprint_proportions.png"):
    with open(config_path, "r", encoding="utf-8") as f:
        cfg = json.load(f)

    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    props = cfg["body_proportions"]
    colors = cfg.get("colors", {})

    h_heads = float(props.get("height_in_heads", 7.5))
    bust = float(props.get("bust_size", 1.1))
    waist = float(props.get("waist_slimness", 0.75))
    hips = float(props.get("hip_width", 1.1))
    thighs = float(props.get("thigh_fullness", 1.05))
    shoulders = float(props.get("shoulder_width", 0.88))
    leg_ratio = float(props.get("leg_length_ratio", 0.53))

    W, H = 1600, 1200
    img = Image.new("RGB", (W, H), (16, 22, 36))
    draw = ImageDraw.Draw(img)

    # Subtle blueprint grid
    for gx in range(0, W, 40):
        col = (26, 36, 58) if (gx % 200 != 0) else (38, 54, 86)
        draw.line([(gx, 0), (gx, H)], fill=col, width=1)
    for gy in range(0, H, 40):
        col = (26, 36, 58) if (gy % 200 != 0) else (38, 54, 86)
        draw.line([(0, gy), (W, gy)], fill=col, width=1)

    top_y = 130
    bot_y = 1070
    total_px = bot_y - top_y
    head_px = total_px / h_heads

    # Draw head grid lines from top (crown = 0) to bottom (soles = h_heads)
    whole_heads = int(math.floor(h_heads))
    for i in range(whole_heads + 1):
        y = int(round(top_y + i * head_px))
        draw.line([(80, y), (W - 80, y)], fill=(65, 95, 145), width=1)
        draw.text((90, y - 16), f"{i}.0 H", fill=(130, 175, 235))
    # Fractional bottom line
    draw.line([(80, bot_y), (W - 80, bot_y)], fill=(90, 160, 220), width=2)
    draw.text((90, bot_y - 18), f"{h_heads:.2f} H (Ground / Soles)", fill=(160, 220, 255))
    draw.line([(80, top_y), (W - 80, top_y)], fill=(90, 160, 220), width=2)
    draw.text((90, top_y - 20), "0.0 H (Crown)", fill=(160, 220, 255))

    # Key vertical landmarks (measured from top_y)
    y_crown = top_y
    y_chin = top_y + 1.0 * head_px
    crotch_from_bottom = leg_ratio * total_px
    y_crotch = bot_y - crotch_from_bottom
    torso_len = y_crotch - y_chin

    y_neck_base = y_chin + 0.14 * torso_len
    y_shoulder = y_chin + 0.18 * torso_len
    y_bust = y_chin + 0.42 * torso_len
    y_waist = y_chin + 0.66 * torso_len
    y_hip = y_chin + 0.92 * torso_len
    y_knee = y_crotch + 0.48 * crotch_from_bottom
    y_ankle = bot_y - 0.06 * crotch_from_bottom

    # Highlight landmark horizontal dashed lines
    landmarks = [
        (y_chin, "Chin (1.0H)", (110, 200, 255)),
        (y_shoulder, f"Shoulders (width={shoulders:.2f})", (120, 220, 190)),
        (y_bust, f"Bust Line (bust_size={bust:.2f})", (255, 150, 200)),
        (y_waist, f"Waist Taper (waist_slimness={waist:.2f})", (255, 215, 110)),
        (y_hip, f"Hip / Pelvis (hip_width={hips:.2f}, leg_ratio={leg_ratio:.2f})", (180, 160, 255)),
        (y_knee, "Knee Joint", (130, 180, 220)),
    ]
    for ly, label, lcol in landmarks:
        ly_i = int(round(ly))
        for x0 in range(220, W - 120, 16):
            draw.line([(x0, ly_i), (x0 + 8, ly_i)], fill=lcol, width=1)
        draw.text((W - 430, ly_i - 16), label, fill=lcol)

    # ================= FRONT VIEW (Center X = 500) =================
    cx_front = 500
    draw.line([(cx_front, top_y - 30), (cx_front, bot_y + 20)], fill=(80, 120, 170), width=1)
    draw.text((cx_front - 95, top_y - 60), "FRONT VIEW (A-POSE 45°)", fill=(220, 240, 255))

    head_rx = 0.36 * head_px
    head_ry = 0.50 * head_px
    # Head oval
    draw.ellipse(
        [cx_front - head_rx, y_crown, cx_front + head_rx, y_chin],
        outline=(220, 240, 255),
        width=3,
    )
    # Eye line & face cross
    y_eyes = y_crown + 0.54 * head_px
    draw.line([(cx_front - head_rx * 0.85, y_eyes), (cx_front + head_rx * 0.85, y_eyes)], fill=(120, 200, 255), width=2)

    # Widths in front view
    neck_w = head_rx * 0.42
    sh_w = head_px * 0.78 * shoulders
    rib_w = head_px * 0.56 * (0.88 + 0.12 * bust)
    waist_w = head_px * 0.46 * waist
    hip_w = head_px * 0.68 * hips
    thigh_w = head_px * 0.31 * thighs
    knee_w = head_px * 0.19
    ankle_w = head_px * 0.13

    # Neck
    draw.line([(cx_front - neck_w, y_chin - 4), (cx_front - neck_w * 1.1, y_shoulder)], fill=(200, 230, 255), width=3)
    draw.line([(cx_front + neck_w, y_chin - 4), (cx_front + neck_w * 1.1, y_shoulder)], fill=(200, 230, 255), width=3)

    # Torso contour polygon (Front)
    torso_front_pts = [
        (cx_front - neck_w * 1.1, y_neck_base),
        (cx_front - sh_w, y_shoulder),
        (cx_front - rib_w, y_bust),
        (cx_front - waist_w, y_waist),
        (cx_front - hip_w, y_hip),
        (cx_front - hip_w * 0.88, y_crotch),
        (cx_front, y_crotch + 6),
        (cx_front + hip_w * 0.88, y_crotch),
        (cx_front + hip_w, y_hip),
        (cx_front + waist_w, y_waist),
        (cx_front + rib_w, y_bust),
        (cx_front + sh_w, y_shoulder),
        (cx_front + neck_w * 1.1, y_neck_base),
    ]
    draw.polygon(torso_front_pts, outline=(120, 235, 255), width=3)

    # Bust circles in Front View
    bust_r = head_px * 0.25 * bust
    bust_sep = head_px * 0.25
    for sign in (-1, 1):
        bx = cx_front + sign * bust_sep
        by = y_bust + bust_r * 0.12
        draw.ellipse(
            [bx - bust_r, by - bust_r * 0.88, bx + bust_r, by + bust_r * 0.95],
            outline=(255, 145, 200),
            width=3,
        )

    # Legs (Front View, subtle stance)
    hip_joint_dx = hip_w * 0.52
    foot_dx = hip_w * 0.48
    for sign in (-1, 1):
        hx = cx_front + sign * hip_joint_dx
        kx = cx_front + sign * (hip_joint_dx * 0.94 + foot_dx * 0.06)
        ax = cx_front + sign * foot_dx
        # Outer & inner leg contour
        leg_pts = [
            (hx + sign * thigh_w * 0.95, y_hip),
            (kx + sign * knee_w, y_knee),
            (ax + sign * ankle_w, y_ankle),
            (ax + sign * ankle_w * 1.3, bot_y),
            (ax - sign * ankle_w * 0.9, bot_y),
            (ax - sign * ankle_w, y_ankle),
            (kx - sign * knee_w, y_knee),
            (hx - sign * thigh_w * 0.72, y_crotch),
        ]
        draw.polygon(leg_pts, outline=(120, 235, 255), width=3)

    # Symmetrical A-Pose Arms (45 degrees from torso)
    arm_len = torso_len * 0.98
    angle_rad = math.radians(45.0)
    upper_arm_w = head_px * 0.16
    wrist_w = head_px * 0.11
    for sign in (-1, 1):
        sx = cx_front + sign * sh_w
        sy = y_shoulder + 6
        ex = sx + sign * math.sin(angle_rad) * (arm_len * 0.50)
        ey = sy + math.cos(angle_rad) * (arm_len * 0.50)
        wx = sx + sign * math.sin(angle_rad) * arm_len
        wy = sy + math.cos(angle_rad) * arm_len
        hx_end = sx + sign * math.sin(angle_rad) * (arm_len * 1.18)
        hy_end = sy + math.cos(angle_rad) * (arm_len * 1.18)

        nx = math.cos(angle_rad)
        ny = -sign * math.sin(angle_rad)
        arm_poly = [
            (sx + nx * upper_arm_w, sy + ny * upper_arm_w),
            (wx + nx * wrist_w, wy + ny * wrist_w),
            (hx_end, hy_end),
            (wx - nx * wrist_w, wy - ny * wrist_w),
            (sx - nx * upper_arm_w, sy - ny * upper_arm_w),
        ]
        draw.polygon(arm_poly, outline=(150, 220, 255), width=3)
        draw.ellipse([ex - 5, ey - 5, ex + 5, ey + 5], fill=(255, 215, 110))

    # ================= SIDE VIEW (Center X = 980, facing left) =================
    cx_side = 980
    draw.line([(cx_side, top_y - 30), (cx_side, bot_y + 20)], fill=(80, 120, 170), width=1)
    draw.text((cx_side - 105, top_y - 60), "SIDE PROFILE (BUST & WAIST)", fill=(220, 240, 255))

    # Head side profile
    head_depth_r = 0.43 * head_px
    draw.ellipse(
        [cx_side - head_depth_r, y_crown, cx_side + head_depth_r, y_chin],
        outline=(220, 240, 255),
        width=3,
    )

    # Side depths
    rib_depth = head_px * 0.36
    bust_proj = head_px * (0.18 + 0.24 * bust)  # Explicit bust forward projection
    waist_depth = head_px * 0.32 * waist
    hip_depth = head_px * 0.42 * hips
    glute_proj = head_px * (0.20 + 0.16 * hips)
    thigh_depth = head_px * 0.33 * thighs
    calf_depth = head_px * 0.24 * thighs

    # Side contour (facing left: front is -X, back is +X)
    side_torso_pts = [
        (cx_side - head_px * 0.16, y_chin),
        (cx_side - head_px * 0.18, y_shoulder),
        (cx_side - rib_depth * 0.65, y_shoulder + (y_bust - y_shoulder) * 0.45),
        (cx_side - bust_proj, y_bust),  # Bust apex
        (cx_side - bust_proj * 0.82, y_bust + (y_waist - y_bust) * 0.42),  # Underbust curve
        (cx_side - waist_depth * 0.55, y_waist),
        (cx_side - hip_depth * 0.52, y_hip),
        (cx_side - thigh_depth * 0.48, y_crotch),
        # Back profile going up
        (cx_side + glute_proj, y_hip + 8),
        (cx_side + waist_depth * 0.48, y_waist),
        (cx_side + rib_depth * 0.55, y_bust),
        (cx_side + head_px * 0.20, y_shoulder),
        (cx_side + head_px * 0.15, y_chin),
    ]
    draw.polygon(side_torso_pts, outline=(120, 235, 255), width=3)

    # Highlight bust projection curve in pink
    draw.line(
        [
            (cx_side - rib_depth * 0.65, y_shoulder + (y_bust - y_shoulder) * 0.45),
            (cx_side - bust_proj, y_bust),
            (cx_side - bust_proj * 0.82, y_bust + (y_waist - y_bust) * 0.42),
            (cx_side - waist_depth * 0.55, y_waist),
        ],
        fill=(255, 145, 200),
        width=4,
    )
    # Dimension arrow for bust projection
    draw.line([(cx_side, y_bust), (cx_side - bust_proj, y_bust)], fill=(255, 145, 200), width=2)
    draw.text((cx_side - bust_proj - 135, y_bust - 18), f"Bust Proj: {bust:.2f}x", fill=(255, 165, 210))

    # Side leg contour
    side_leg_pts = [
        (cx_side - thigh_depth * 0.55, y_hip),
        (cx_side - knee_w * 0.85, y_knee),
        (cx_side - ankle_w * 0.8, y_ankle),
        (cx_side - head_px * 0.34, bot_y),
        (cx_side + ankle_w * 1.0, bot_y),
        (cx_side + ankle_w * 0.85, y_ankle),
        (cx_side + calf_depth, y_knee + (y_ankle - y_knee) * 0.35),
        (cx_side + knee_w * 0.9, y_knee),
        (cx_side + glute_proj * 0.88, y_crotch),
    ]
    draw.polygon(side_leg_pts, outline=(120, 235, 255), width=3)

    # Header & Config Callout Box
    draw.rectangle([40, 20, W - 40, 72], fill=(22, 33, 56), outline=(80, 140, 210), width=2)
    title_str = (
        f"CHARACTER PROPORTION BLUEPRINT  |  Preset: {cfg.get('character_name', 'Custom')}  |  "
        f"Height: {h_heads:.1f} Heads  |  Bust: {bust:.2f}  |  Waist: {waist:.2f}  |  "
        f"Hips: {hips:.2f}  |  Thighs: {thighs:.2f}  |  Shoulders: {shoulders:.2f}  |  Leg Ratio: {leg_ratio:.2f}"
    )
    draw.text((65, 38), title_str, fill=(235, 245, 255))

    # Color Swatches Box at bottom right
    swatch_x = W - 410
    swatch_y = H - 250
    draw.rectangle([swatch_x, swatch_y, W - 50, H - 35], fill=(22, 33, 56), outline=(80, 140, 210), width=2)
    draw.text((swatch_x + 16, swatch_y + 12), "CONFIG COLOR PALETTE", fill=(220, 240, 255))
    sy_off = swatch_y + 42
    for k, hex_val in colors.items():
        hv = hex_val.lstrip("#")
        rgb = tuple(int(hv[i : i + 2], 16) for i in (0, 2, 4))
        draw.rectangle([swatch_x + 18, sy_off, swatch_x + 54, sy_off + 24], fill=rgb, outline=(220, 230, 245))
        draw.text((swatch_x + 68, sy_off + 4), f"{k}: {hex_val}", fill=(210, 225, 245))
        sy_off += 32

    img.save(out_path)
    desc = describe_proportions(props)
    print(f"Saved blueprint guide to {out_path}")
    print("Derived proportion summary:", desc["summary"])
    return cfg, desc


if __name__ == "__main__":
    cfg_file = sys.argv[1] if len(sys.argv) > 1 else "character_config.json"
    generate_blueprint(cfg_file)
