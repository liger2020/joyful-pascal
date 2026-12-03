"""
Prepare a 5-minute VRoid Studio Co-Pilot Kit from a character JSON spec.

Generates custom 2K iris/blush PNG textures, a color swatch card, and a tailored
step-by-step VRoid Studio checklist, and optionally launches VRoid Studio.
"""

import argparse
import json
import math
import os
import subprocess
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont


DEFAULT_VROID_PATHS = [
    r"C:\Program Files (x86)\Steam\steamapps\common\VRoid Studio\VRoidStudio.exe",
    r"C:\Program Files\VRoidStudio\VRoidStudio.exe",
    os.path.expandvars(r"%LOCALAPPDATA%\Programs\VRoidStudio\VRoidStudio.exe"),
]


def hex_to_rgb(hex_str: str, fallback=(128, 128, 128)) -> tuple[int, int, int]:
    cleaned = (hex_str or "").strip().lstrip("#")
    if len(cleaned) == 6:
        try:
            return (int(cleaned[0:2], 16), int(cleaned[2:4], 16), int(cleaned[4:6], 16))
        except ValueError:
            pass
    return fallback


def lerp_rgb(c1: tuple, c2: tuple, t: float) -> tuple[int, int, int]:
    t = max(0.0, min(1.0, float(t)))
    return tuple(int(round(c1[i] * (1.0 - t) + c2[i] * t)) for i in range(3))


def load_font(size: int):
    for candidate in ("seguisb.ttf", "segoeui.ttf", "arialbd.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(candidate, size)
        except OSError:
            continue
    return ImageFont.load_default()


def build_palette_swatches(cfg: dict, out_path: str) -> None:
    colors = cfg.get("colors", {})
    entries = [
        ("Skin Tone", colors.get("skin_tone", "#FFEADF")),
        ("Hair Color", colors.get("hair_color", "#161B2E")),
        ("Eye Iris", colors.get("eye_color", "#4F6DF5")),
        ("Outfit Primary", colors.get("outfit_primary", "#F8FAFC")),
        ("Outfit Accent", colors.get("outfit_accent", "#6EE7B7")),
    ]

    w, h = 1200, 420
    img = Image.new("RGB", (w, h), (15, 20, 32))
    draw = ImageDraw.Draw(img)

    title_font = load_font(28)
    sub_font = load_font(17)
    label_font = load_font(20)
    hex_font = load_font(18)

    char_name = cfg.get("character_name", "Anime Character")
    draw.text((36, 26), f"{char_name} — VRoid Studio Co-Pilot Palette", fill=(241, 245, 249), font=title_font)

    props = cfg.get("body_proportions", {})
    prop_line = (
        f"Target Height: {props.get('height_in_heads', 7.5)} heads | "
        f"Waist: {props.get('waist_slimness', 0.8)} | "
        f"Shoulders: {props.get('shoulder_width', 0.9)}"
    )
    draw.text((36, 66), prop_line, fill=(148, 163, 184), font=sub_font)

    card_w = 210
    card_h = 260
    gap = 20
    start_x = 36
    top_y = 116

    for idx, (label, hex_val) in enumerate(entries):
        rgb = hex_to_rgb(hex_val)
        x0 = start_x + idx * (card_w + gap)
        x1 = x0 + card_w
        y0 = top_y
        y1 = y0 + card_h

        draw.rounded_rectangle([x0, y0, x1, y1], radius=16, fill=(24, 32, 48), outline=(51, 65, 85), width=2)
        draw.rounded_rectangle([x0 + 14, y0 + 14, x1 - 14, y0 + 158], radius=12, fill=rgb, outline=(71, 85, 105), width=1)
        draw.text((x0 + 16, y0 + 174), label, fill=(226, 232, 240), font=label_font)
        draw.text((x0 + 16, y0 + 206), hex_val.upper(), fill=(110, 231, 183), font=hex_font)
        draw.text((x0 + 16, y0 + 230), f"RGB {rgb}", fill=(148, 163, 184), font=sub_font)

    img.save(out_path, "PNG")


def render_single_iris(size: int, eye_rgb: tuple[int, int, int]) -> np.ndarray:
    """Renders a crisp anime iris tile (size x size RGBA) with layered highlights."""
    y_idx, x_idx = np.mgrid[0:size, 0:size].astype(np.float32)
    cx = (size - 1) * 0.5
    cy = (size - 1) * 0.5
    rx = size * 0.34
    ry = size * 0.41

    nx = (x_idx - cx) / rx
    ny = (y_idx - cy) / ry
    r = np.sqrt(nx * nx + ny * ny)
    theta = np.arctan2(ny, nx)

    deep_col = np.array(lerp_rgb(eye_rgb, (14, 18, 46), 0.72), dtype=np.float32)
    mid_col = np.array(eye_rgb, dtype=np.float32)
    bright_col = np.array(lerp_rgb(eye_rgb, (215, 235, 255), 0.58), dtype=np.float32)
    pupil_col = np.array([12.0, 14.0, 32.0], dtype=np.float32)

    # Fine radial iris fibers
    fibers = (
        0.5
        + 0.3 * np.sin(theta * 36.0)
        + 0.2 * np.cos(theta * 64.0 + r * 6.0)
    )
    t_vert = np.clip((ny + 1.0) * 0.5, 0.0, 1.0)

    rgb = (
        deep_col[None, None, :] * (1.0 - t_vert[:, :, None]) * 0.85
        + mid_col[None, None, :] * (0.45 + 0.55 * t_vert[:, :, None])
    )
    rgb = rgb + (bright_col[None, None, :] - rgb) * np.clip((ny - 0.15) * 1.1, 0.0, 1.0)[:, :, None]
    rgb = rgb * (0.88 + 0.18 * fibers[:, :, None])

    # Lower luminous anime crescent
    crescent_dist = np.sqrt(nx * nx * 1.1 + (ny - 0.48) ** 2 * 2.2)
    crescent_mask = np.clip(1.0 - crescent_dist / 0.55, 0.0, 1.0) ** 1.7
    rgb = rgb * (1.0 - 0.55 * crescent_mask[:, :, None]) + bright_col[None, None, :] * (0.75 * crescent_mask[:, :, None])

    # Upper eyelash shadow over top third of iris
    top_shadow = np.clip((-ny - 0.12) / 0.55, 0.0, 1.0)
    rgb = rgb * (1.0 - 0.52 * top_shadow[:, :, None])

    # Dark limbal outer ring
    rim_mask = np.clip((r - 0.84) / 0.16, 0.0, 1.0)
    rgb = rgb * (1.0 - 0.78 * rim_mask[:, :, None]) + deep_col[None, None, :] * (0.78 * rim_mask[:, :, None])

    # Crisp dark pupil
    pupil_mask = np.clip((0.31 - r) / 0.04, 0.0, 1.0)
    rgb = rgb * (1.0 - pupil_mask[:, :, None]) + pupil_col[None, None, :] * pupil_mask[:, :, None]

    # Specular anime catchlights (upper-right primary + lower-left sparkle)
    hl1 = np.clip((0.18 - np.sqrt((nx - 0.34) ** 2 + (ny + 0.34) ** 2)) / 0.03, 0.0, 1.0)
    hl2 = np.clip((0.085 - np.sqrt((nx + 0.30) ** 2 + (ny - 0.30) ** 2)) / 0.02, 0.0, 1.0)
    hl_total = np.maximum(hl1, hl2 * 0.9)
    rgb = rgb * (1.0 - hl_total[:, :, None]) + 255.0 * hl_total[:, :, None]

    alpha = np.clip((1.0 - r) / 0.035, 0.0, 1.0) * 255.0
    rgba = np.dstack([np.clip(rgb, 0, 255), np.clip(alpha, 0, 255)]).astype(np.uint8)
    return rgba


def build_iris_texture(eye_hex: str, out_path: str) -> None:
    """Creates a 2048x1024 RGBA twin-iris sheet compatible with VRoid Studio."""
    eye_rgb = hex_to_rgb(eye_hex, (79, 109, 245))
    single = render_single_iris(1024, eye_rgb)
    sheet = np.concatenate([single, single], axis=1)
    Image.fromarray(sheet, "RGBA").save(out_path, "PNG")


def build_blush_texture(skin_hex: str, out_path: str) -> None:
    """Creates a 2048x2048 transparent soft anime cheek blush + highlight overlay."""
    size = 2048
    skin_rgb = hex_to_rgb(skin_hex, (255, 234, 223))
    blush_rgb = lerp_rgb(skin_rgb, (255, 138, 152), 0.72)

    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    arr = np.zeros((size, size, 4), dtype=np.float32)

    y_idx, x_idx = np.mgrid[0:size, 0:size].astype(np.float32)
    arr[:, :, 0] = blush_rgb[0]
    arr[:, :, 1] = blush_rgb[1]
    arr[:, :, 2] = blush_rgb[2]

    for cx_norm in (0.37, 0.63):
        cx = cx_norm * size
        cy = 0.625 * size
        dx = (x_idx - cx) / (0.075 * size)
        dy = (y_idx - cy) / (0.038 * size)
        g = np.exp(-0.5 * (dx * dx + dy * dy))
        arr[:, :, 3] = np.maximum(arr[:, :, 3], g * 120.0)

    for cx_norm in (0.37, 0.63):
        cx = cx_norm * size
        cy = 0.625 * size
        # Tiny outer-cheek specular anime dot
        sx = cx + (0.042 * size if cx_norm > 0.5 else -0.042 * size)
        sy = cy - 0.012 * size
        sg = np.exp(-0.5 * (((x_idx - sx) / 8.0) ** 2 + ((y_idx - sy) / 5.5) ** 2))
        arr[:, :, 0] = arr[:, :, 0] * (1.0 - sg) + 255.0 * sg
        arr[:, :, 1] = arr[:, :, 1] * (1.0 - sg) + 250.0 * sg
        arr[:, :, 2] = arr[:, :, 2] * (1.0 - sg) + 252.0 * sg
        arr[:, :, 3] = np.maximum(arr[:, :, 3], sg * 150.0)

    canvas = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA")
    canvas.filter(ImageFilter.GaussianBlur(radius=2.0)).save(out_path, "PNG")


def build_copilot_checklist(cfg: dict, out_dir: str) -> None:
    colors = cfg.get("colors", {})
    name = cfg.get("character_name", "Character")
    desc = cfg.get("style_description", "")
    props = cfg.get("body_proportions", {})

    content = f"""# 5-Minute VRoid Studio Co-Pilot Checklist — {name}

**Target Design:** {desc}

## Prepared Assets in This Folder
- `palette_swatches.png` — Exact color swatches to copy into VRoid Studio
- `iris_aaa_2k.png` — Custom 2048x1024 anime iris texture with catchlights & limbal ring
- `blush_makeup_2k.png` — Soft 2048x2048 anime cheek blush & cheek highlight overlay

## Quick VRoid Studio Setup (~5 Minutes)
1. **Start Base:** Open **Create New -> Female**, then immediately **File -> Save** your `.vroid` project.
2. **Face & Eyes (`{colors.get('skin_tone', '#FFEADF')}`, `{colors.get('eye_color', '#4F6DF5')}`):**
   - Shape refined anime jawline & delicate nose (orbit to **Side** view to verify nose profile).
   - Under **Face -> Eye Iris -> Custom -> Edit Texture -> Import**, load `iris_aaa_2k.png`.
   - Under **Face -> Cheek**, optionally import `blush_makeup_2k.png` (or adjust built-in blush softly).
   - *Tip:* Click numeric slider boxes to type values beyond default bounds if needed.
3. **Layered Hair (`{colors.get('hair_color', '#161B2E')}`):**
   - Build in 4 layers: **Front** (bangs), **Side** (hime-cut cheek locks), **Back** (long hair), plus **Extra Strands** (thin wispy strands near temples & tips).
   - Open **Hairstyle -> Hair Bounce** and confirm long hair bone groups are assigned.
4. **Body Proportions:**
   - Target height `{props.get('height_in_heads', 7.5)}` heads, slim waist `{props.get('waist_slimness', 0.75)}`, slender shoulders `{props.get('shoulder_width', 0.88)}`.
   - *(Dynamic `Body_Bust_Size`, `Body_Waist_Slim`, `Body_Hip_Width`, `Body_Thigh_Full` sliders will be auto-baked after export.)*
5. **Base Outfit (`{colors.get('outfit_primary', '#F8FAFC')}`, `{colors.get('outfit_accent', '#6EE7B7')}`):**
   - Pick a fitted white blazer/top + mint-accented pleated skirt + dark thigh-high stockings + loafers.
   - *(Custom 3D shoulder capelet and crystal snowflake hairpins can be added automatically in Blender afterward.)*

## CRITICAL Export as VRM Settings
Click **Export (top-right) -> Export as VRM** with these exact toggles:
- **VRM Version:** `VRM 1.0`
- **Reduce Polygons:** `OFF`
- **Delete Transparent Meshes:** `ON`
- **Combine Hair Meshes:** `ON`
- **Reduce Materials / Merge All:** `OFF` *(Crucial so Face, Body, Hair, Eyelash, and Outfit stay separate!)*
- **Texture Size:** `Original (2048x2048)`

Save the exported file to `refs/shiba_miyuki_vroid.vrm` (or your target `refs/<character>_vroid.vrm`) and tell Antigravity **"Exported"**.
"""
    with open(os.path.join(out_dir, "COPILOT_STEPS.md"), "w", encoding="utf-8") as f:
        f.write(content)


def is_process_running(exe_name: str) -> bool:
    try:
        res = subprocess.run(
            ["tasklist", "/FI", f"IMAGENAME eq {exe_name}"],
            capture_output=True,
            text=True,
            check=False,
        )
        return exe_name.lower() in res.stdout.lower()
    except OSError:
        return False


def launch_vroid_studio(explicit_exe: str | None) -> str:
    if is_process_running("VRoidStudio.exe"):
        return "already_running"

    candidates = [explicit_exe] if explicit_exe else []
    candidates.extend(DEFAULT_VROID_PATHS)
    exe_path = next((p for p in candidates if p and os.path.exists(p)), None)
    if not exe_path:
        return "not_found"

    creation_flags = getattr(subprocess, "DETACHED_PROCESS", 0) | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
    steam_exe = r"C:\Program Files (x86)\Steam\steam.exe"
    if "\\steam\\steamapps\\common\\" in exe_path.lower() and os.path.exists(steam_exe):
        subprocess.Popen([steam_exe, "-applaunch", "1486350"], creationflags=creation_flags, close_fds=True)
        return f"launched_via_steam:{steam_exe} -applaunch 1486350"

    subprocess.Popen([exe_path], cwd=os.path.dirname(exe_path), creationflags=creation_flags, close_fds=True)
    return f"launched:{exe_path}"


def main() -> int:
    parser = argparse.ArgumentParser(description="Prepare VRoid Studio Co-Pilot Kit from character config JSON.")
    parser.add_argument("--config", required=True, help="Path to character_config.json")
    parser.add_argument("--out-dir", required=True, help="Output directory for generated textures and checklist")
    parser.add_argument("--launch-vroid", action="store_true", help="Launch VRoidStudio.exe detached if not running")
    parser.add_argument("--vroid-exe", default=None, help="Optional explicit path to VRoidStudio.exe")
    args = parser.parse_args()

    with open(args.config, "r", encoding="utf-8-sig") as f:
        cfg = json.load(f)

    os.makedirs(args.out_dir, exist_ok=True)
    colors = cfg.get("colors", {})

    swatches_path = os.path.join(args.out_dir, "palette_swatches.png")
    iris_path = os.path.join(args.out_dir, "iris_aaa_2k.png")
    blush_path = os.path.join(args.out_dir, "blush_makeup_2k.png")

    build_palette_swatches(cfg, swatches_path)
    build_iris_texture(colors.get("eye_color", "#4F6DF5"), iris_path)
    build_blush_texture(colors.get("skin_tone", "#FFEADF"), blush_path)
    build_copilot_checklist(cfg, args.out_dir)

    print(f"Generated VRoid Co-Pilot Kit in: {args.out_dir}")
    print(f"  - {swatches_path}")
    print(f"  - {iris_path}")
    print(f"  - {blush_path}")
    print(f"  - {os.path.join(args.out_dir, 'COPILOT_STEPS.md')}")

    if args.launch_vroid:
        status = launch_vroid_studio(args.vroid_exe)
        print(f"VRoid Studio status: {status}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
