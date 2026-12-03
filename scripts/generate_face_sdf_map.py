"""
Generates a 1024x1024 symmetric Anime Face SDF Shadow Threshold Map + Blush/Forehead Masks
calibrated to Shiba Miyuki's Face.baked.001 top-left UV quadrant ([0..0.5, 0..0.5]).

Channels:
- R: Face SDF shadow threshold [0..1] for light sweeping from right (+X) across face.
     (Mirror u_face -> 1 - u_face in shader when light comes from left.)
- G: Soft tapered coral cheek & nose-bridge blush mask [0..1].
- B: Forehead & temple bang-shadow receiver mask [0..1].
"""

import os
import numpy as np
from PIL import Image, ImageFilter


def generate_face_sdf_map(size: int = 1024) -> Image.Image:
    y_idx, x_idx = np.mgrid[0:size, 0:size].astype(np.float32)
    u = x_idx / (size - 1)  # 0 (left ear) -> 0.5 (midline) -> 1.0 (right ear)
    v = y_idx / (size - 1)  # 0 (top forehead) -> 0.53 (eyes) -> 0.70 (nose) -> 0.81 (chin)

    # 1. Base cylindrical/ellipsoidal lateral gradient across face (light from right -> right half stays lit longer)
    # At front light (t=0.0): entire front face lit; as t rises toward 0.5 (90 deg side light), midline splits shadow;
    # as t rises toward 1.0 (back light), even right cheek falls into shadow.
    lat = np.clip(u, 0.0, 1.0)

    # Sculpted anime shadow contour modulation:
    # - Keep eye sockets & central nose bridge slightly brighter on lit side, sharper nose shadow wedge on leeward side
    brow_ridge = np.exp(-0.5 * ((v - 0.48) / 0.07) ** 2) * np.exp(-0.5 * ((u - 0.50) / 0.14) ** 2)
    nose_wedge = np.exp(-0.5 * ((v - 0.64) / 0.065) ** 2) * np.exp(-0.5 * ((u - 0.475) / 0.032) ** 2)
    cheek_curve = np.exp(-0.5 * ((v - 0.64) / 0.14) ** 2) * np.exp(-0.5 * ((u - 0.62) / 0.14) ** 2)
    chin_curve = np.exp(-0.5 * ((v - 0.82) / 0.08) ** 2) * np.exp(-0.5 * ((u - 0.50) / 0.12) ** 2)
    ear_far = np.clip((0.18 - u) / 0.18, 0.0, 1.0)

    # Smooth anime threshold field: 0.08 at far left ear -> 0.52 at midline -> 0.92 at far right
    sdf = 0.08 + 0.84 * lat
    sdf = sdf + 0.06 * brow_ridge + 0.05 * cheek_curve + 0.04 * chin_curve - 0.14 * nose_wedge - 0.06 * ear_far
    # Soften extreme top/bottom skull edges slightly
    sdf = np.clip(sdf, 0.02, 0.98)

    # 2. Tapered coral cheek + nose-bridge blush mask (G)
    cheek_l = np.exp(-0.5 * (((u - 0.645) / 0.072) ** 2 + ((v - 0.635) / 0.042) ** 2))
    cheek_r = np.exp(-0.5 * (((u - 0.355) / 0.072) ** 2 + ((v - 0.635) / 0.042) ** 2))
    nose_bridge_blush = np.exp(-0.5 * (((u - 0.500) / 0.042) ** 2 + ((v - 0.585) / 0.032) ** 2)) * 0.55
    blush = np.clip(np.maximum(cheek_l, cheek_r) + nose_bridge_blush, 0.0, 1.0)

    # 3. Forehead & temple bang-shadow receiver mask (B)
    # Active on upper face / forehead / brow / temples (v < 0.56), fading smoothly toward cheekbones (v = 0.56..0.68)
    forehead_v = np.clip((0.64 - v) / 0.16, 0.0, 1.0)
    temple_u = np.exp(-0.5 * ((u - 0.50) / 0.34) ** 2)
    bang_mask = np.clip(forehead_v * temple_u, 0.0, 1.0)

    rgb = np.stack([
        np.clip(sdf * 255.0, 0, 255),
        np.clip(blush * 255.0, 0, 255),
        np.clip(bang_mask * 255.0, 0, 255),
    ], axis=2).astype(np.uint8)

    img = Image.fromarray(rgb, "RGB").filter(ImageFilter.GaussianBlur(radius=3.5))
    return img


def main() -> int:
    img = generate_face_sdf_map(1024)
    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    targets = [
        os.path.join(repo_root, "unity-miyuki-desktop", "Assets", "Resources", "Textures", "MiyukiFaceSdfMap.png"),
        os.path.join(repo_root, "unity-miyuki-studio", "Assets", "Resources", "Textures", "MiyukiFaceSdfMap.png"),
    ]
    for path in targets:
        os.makedirs(os.path.dirname(path), exist_ok=True)
        img.save(path, "PNG")
        print(f"[FaceSDF] Wrote {path} ({img.size[0]}x{img.size[1]})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
