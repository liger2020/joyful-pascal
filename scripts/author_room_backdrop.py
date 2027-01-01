#!/usr/bin/env python3
"""
Authoring script for miyuki_studio_room.glb.
Generates a lightweight (<500KB) glTF 2.0 binary companion room backdrop
for Shiba Miyuki with genuine 3D geometry, PBR materials, and embedded
procedural PNG textures (wood parquet, wallpaper, emerald filigree rug,
twilight window sky vista, Magic CAD display, books atlas, and wall crest).
"""

import json
import math
import os
import struct
import zlib

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUTPUT_PATHS = [
    os.path.join(REPO_ROOT, "android-companion-app", "app", "src", "main", "assets", "models", "miyuki_studio_room.glb"),
    os.path.join(REPO_ROOT, "unity-miyuki-desktop", "Assets", "Models", "miyuki_studio_room.glb"),
    os.path.join(REPO_ROOT, "unity-miyuki-studio", "Assets", "Models", "miyuki_studio_room.glb"),
]


def _clamp8(v):
    return 0 if v < 0 else (255 if v > 255 else int(v))


def encode_png_rgb(width, height, pixel_fn):
    """Encodes an RGB PNG using stdlib zlib + Sub filter (no Pillow needed)."""
    raw = bytearray()
    for y in range(height):
        raw.append(1)  # Filter type 1: Sub (very compact for smooth gradients & planks)
        prev_r = prev_g = prev_b = 0
        for x in range(width):
            r, g, b = pixel_fn(x, y, width, height)
            r = _clamp8(r)
            g = _clamp8(g)
            b = _clamp8(b)
            raw.append((r - prev_r) & 0xFF)
            raw.append((g - prev_g) & 0xFF)
            raw.append((b - prev_b) & 0xFF)
            prev_r, prev_g, prev_b = r, g, b

    def chunk(tag, payload):
        return (
            struct.pack(">I", len(payload))
            + tag
            + payload
            + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF)
        )

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    idat = zlib.compress(bytes(raw), level=9)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b"")


def _hash2(x, y):
    n = math.sin(x * 12.9898 + y * 78.233) * 43758.5453
    return n - math.floor(n)


def build_textures():
    """Creates procedural PNG textures embedded cleanly inside the GLB."""

    def floor_px(x, y, w, h):
        u = x / w
        v = y / h
        plank_rows = 8
        row = int(v * plank_rows)
        row_v = (v * plank_rows) - row
        stagger = 0.5 if (row % 2 == 1) else 0.0
        col_u = (u * 2.0 + stagger) % 1.0
        col_id = int((u * 2.0 + stagger)) % 2

        # Plank groove seam
        seam = min(row_v, 1.0 - row_v) * (h / plank_rows)
        v_seam = min(col_u, 1.0 - col_u) * (w / 2.0)
        seam_factor = 1.0
        if seam < 1.8 or v_seam < 1.8:
            seam_factor = 0.52

        tone = ((row * 37 + col_id * 19) % 11) / 10.0 - 0.5
        grain = math.sin(u * 28.0 + row * 1.9 + math.sin(v * 52.0) * 1.2) * 0.5 + 0.5
        fine = math.sin(v * 140.0 + u * 22.0) * 0.5 + 0.5

        r = (92 + tone * 14 + grain * 12 + fine * 4) * seam_factor
        g = (63 + tone * 10 + grain * 9 + fine * 3) * seam_factor
        b = (44 + tone * 7 + grain * 6 + fine * 2) * seam_factor
        return (r, g, b)

    def rug_px(x, y, w, h):
        nx = (x / (w - 1)) * 2.0 - 1.0
        ny = (y / (h - 1)) * 2.0 - 1.0
        rad = math.sqrt(nx * nx + ny * ny)
        ang = math.atan2(ny, nx)
        weave = ((x + y) % 2) * 3 - 1 + math.sin(x * 0.8) * 1.5

        # Rich First High emerald base
        r, g, b = 18.0 + weave, 78.0 + weave * 1.2, 62.0 + weave

        # Soft darker outer vignette & fringe
        if rad > 0.94:
            r, g, b = 15.0, 56.0, 44.0
        elif 0.84 <= rad <= 0.90 or 0.75 <= rad <= 0.775:
            # Concentric gold border bands
            r, g, b = 212.0 + weave, 178.0 + weave, 84.0
        elif 0.36 <= rad <= 0.385:
            r, g, b = 188.0, 158.0, 76.0
        else:
            # 8-point geometric First High snowflake crest in center
            spoke = abs(math.sin(ang * 4.0))
            if rad < 0.34 and (spoke < 0.14 or abs(rad - 0.20) < 0.022):
                r, g, b = 175.0, 212.0, 198.0
            elif rad < 0.07:
                r, g, b = 216.0, 184.0, 92.0
            else:
                # Subtle tonal medallion pattern
                r += max(0.0, (1.0 - rad) * 8.0)
                g += max(0.0, (1.0 - rad) * 16.0)
                b += max(0.0, (1.0 - rad) * 13.0)
        return (r, g, b)

    def wall_px(x, y, w, h):
        v = 1.0 - (y / (h - 1))  # 0 at floor, 1 at ceiling
        stripe = math.sin(x * (math.pi * 2.0 / 16.0)) * 0.5 + 0.5
        if v < 0.31:
            # Deep slate wainscoting with top bevel highlight
            bevel = 1.08 if v > 0.295 else (0.85 if v < 0.03 else 1.0)
            panel_groove = 0.88 if (x % 64 < 3 or x % 64 > 61) and 0.05 < v < 0.27 else 1.0
            r = 46.0 * bevel * panel_groove
            g = 58.0 * bevel * panel_groove
            b = 82.0 * bevel * panel_groove
        else:
            # Calm academy twilight-slate wallpaper with subtle pinstripe + soft ceiling/floor AO
            ao = 0.82 + 0.18 * math.sin(min(1.0, (v - 0.31) / 0.69) * math.pi * 0.85)
            r = (66.0 + stripe * 5.0) * ao
            g = (79.0 + stripe * 5.5) * ao
            b = (106.0 + stripe * 6.5) * ao
        return (r, g, b)

    def sky_px(x, y, w, h):
        u = x / (w - 1)
        v = 1.0 - (y / (h - 1))  # 0 bottom, 1 top
        # Evening First High sky transitioning from soft peach-lavender horizon to deep indigo
        if v < 0.16 + 0.03 * math.sin(u * 14.0) + 0.02 * math.cos(u * 31.0):
            # Distant academy campus skyline silhouettes with tiny warm lights
            win = ((x // 3) * 17 + (y // 3) * 29) % 23 == 0 and v > 0.03 and v < 0.12
            if win:
                return (255, 224, 145)
            return (28, 36, 58)

        # Sky gradient
        r = 34.0 + (1.0 - v) * 95.0
        g = 52.0 + (1.0 - v) * 85.0
        b = 102.0 + (1.0 - v) * 92.0

        # Soft twilight clouds
        cloud = math.sin(u * 7.5 + 0.6) * math.cos(v * 9.0 - 1.2)
        if 0.22 < v < 0.62 and cloud > 0.25:
            blend = min(0.45, (cloud - 0.25) * 0.7)
            r = r * (1.0 - blend) + 185.0 * blend
            g = g * (1.0 - blend) + 175.0 * blend
            b = b * (1.0 - blend) + 215.0 * blend

        # Crisp anti-aliased crescent moon + soft halo
        mx, my = u - 0.72, v - 0.74
        md = math.sqrt(mx * mx + my * my)
        moon_cov = max(0.0, min(1.0, (0.068 - md) / 0.009))
        glow = max(0.0, 1.0 - md / 0.22) ** 2 * 48.0 if md < 0.22 else 0.0
        r += glow
        g += glow * 0.95
        b += glow * 0.85
        if moon_cov > 0.0:
            r = r * (1.0 - moon_cov) + 248.0 * moon_cov
            g = g * (1.0 - moon_cov) + 245.0 * moon_cov
            b = b * (1.0 - moon_cov) + 225.0 * moon_cov

        # Soft pinpoint stars
        if v > 0.52 and _hash2(x, y) > 0.994:
            return (238, 244, 255)
        return (r, g, b)

    def books_px(x, y, w, h):
        # 8 distinct book spines across U with gold foil spine bands along V
        spines = [
            (132, 42, 52),   # Crimson grimoire
            (38, 68, 128),   # First High navy
            (28, 108, 82),   # Emerald treatise
            (92, 56, 108),   # Plum volume
            (178, 162, 136), # Ivory binder
            (48, 92, 108),   # Teal manual
            (116, 74, 48),   # Leather bound
            (62, 66, 86),    # Slate index
        ]
        cols = len(spines)
        col = min(cols - 1, int((x / w) * cols))
        local_u = ((x / w) * cols) - col
        v = y / (h - 1)
        r, g, b = spines[col]
        # Edge rounding shadow between books
        if local_u < 0.08 or local_u > 0.92:
            r, g, b = r * 0.55, g * 0.55, b * 0.55
        # Gold foil bands
        elif 0.14 < v < 0.18 or 0.78 < v < 0.82 or (col % 2 == 0 and 0.45 < v < 0.50):
            r, g, b = 216, 182, 86
        return (r, g, b)

    def cad_px(x, y, w, h):
        nx = (x / (w - 1)) * 2.0 - 1.0
        ny = (y / (h - 1)) * 2.0 - 1.0
        rad = math.sqrt(nx * nx + ny * ny)
        ang = math.atan2(ny, nx)
        r, g, b = 10.0, 24.0, 32.0
        # Anti-aliased glowing First High CAD magic activation rings
        ring1 = max(0.0, min(1.0, (0.028 - abs(rad - 0.72)) / 0.015))
        ring2 = max(0.0, min(1.0, (0.022 - abs(rad - 0.46)) / 0.014))
        ring3 = max(0.0, min(1.0, (0.018 - abs(rad - 0.18)) / 0.012))
        spoke = 0.0
        if 0.48 < rad < 0.70:
            spoke = max(0.0, min(1.0, (abs(math.sin(ang * 6.0)) - 0.88) / 0.08))
        glow = max(ring1, ring2, ring3, spoke * 0.75)
        if glow > 0.0:
            r = r * (1.0 - glow) + 64.0 * glow
            g = g * (1.0 - glow) + 240.0 * glow
            b = b * (1.0 - glow) + 224.0 * glow
        # Telemetry wave bar on bottom
        if 0.78 < (y / h) < 0.88 and ((x // 6) % 2 == 0):
            bar_h = 0.5 + 0.4 * math.sin(x * 0.25)
            if (y / h) > 0.88 - bar_h * 0.10:
                return (82, 232, 200)
        return (r, g, b)

    def art_px(x, y, w, h):
        nx = (x / (w - 1)) * 2.0 - 1.0
        ny = (y / (h - 1)) * 2.0 - 1.0
        rad = math.sqrt(nx * nx + ny * ny)
        ang = math.atan2(ny, nx)
        # Anti-aliased cream & sage botanical First High emblem painting
        r, g, b = 236.0, 234.0, 224.0
        if abs(nx) > 0.84 or abs(ny) > 0.84:
            r, g, b = 24.0, 68.0, 56.0
        elif rad < 0.65:
            petal = math.cos(ang * 8.0) * 0.5 + 0.5
            target_r = 0.20 + 0.35 * petal
            petal_cov = max(0.0, min(1.0, (target_r - rad) / 0.025))
            if petal_cov > 0.0:
                r = r * (1.0 - petal_cov) + 44.0 * petal_cov
                g = g * (1.0 - petal_cov) + 148.0 * petal_cov
                b = b * (1.0 - petal_cov) + 124.0 * petal_cov
            core_cov = max(0.0, min(1.0, (0.16 - rad) / 0.020))
            if core_cov > 0.0:
                r = r * (1.0 - core_cov) + 212.0 * core_cov
                g = g * (1.0 - core_cov) + 178.0 * core_cov
                b = b * (1.0 - core_cov) + 82.0 * core_cov
        return (r, g, b)

    def oak_px(x, y, w, h):
        u = x / w
        v = y / h
        grain = math.sin(u * 40.0 + math.sin(v * 14.0) * 1.5) * 0.5 + 0.5
        fine = math.sin(v * 90.0) * 0.5 + 0.5
        r = 104.0 + grain * 20.0 + fine * 5.0
        g = 68.0 + grain * 14.0 + fine * 4.0
        b = 44.0 + grain * 9.0 + fine * 2.0
        return (r, g, b)

    return {
        "tex_floor": encode_png_rgb(256, 256, floor_px),
        "tex_rug": encode_png_rgb(256, 256, rug_px),
        "tex_wall": encode_png_rgb(256, 256, wall_px),
        "tex_sky": encode_png_rgb(192, 192, sky_px),
        "tex_books": encode_png_rgb(128, 128, books_px),
        "tex_cad": encode_png_rgb(256, 256, cad_px),
        "tex_art": encode_png_rgb(256, 256, art_px),
        "tex_oak": encode_png_rgb(128, 128, oak_px),
    }


class MeshBuilder:
    def __init__(self):
        self.positions = []
        self.normals = []
        self.uvs = []
        self.indices = []

    def add_quad(self, v0, v1, v2, v3, normal=None, uv0=(0, 0), uv1=(1, 0), uv2=(1, 1), uv3=(0, 1)):
        if normal is None:
            e1 = (v1[0] - v0[0], v1[1] - v0[1], v1[2] - v0[2])
            e2 = (v2[0] - v0[0], v2[1] - v0[1], v2[2] - v0[2])
            nx = e1[1] * e2[2] - e1[2] * e2[1]
            ny = e1[2] * e2[0] - e1[0] * e2[2]
            nz = e1[0] * e2[1] - e1[1] * e2[0]
            length = math.sqrt(nx * nx + ny * ny + nz * nz)
            normal = (nx / length, ny / length, nz / length) if length > 1e-6 else (0.0, 1.0, 0.0)

        base_idx = len(self.positions)
        self.positions.extend([v0, v1, v2, v3])
        self.normals.extend([normal, normal, normal, normal])
        self.uvs.extend([uv0, uv1, uv2, uv3])
        self.indices.extend([base_idx, base_idx + 1, base_idx + 2, base_idx, base_idx + 2, base_idx + 3])

    def add_box(self, x_min, x_max, y_min, y_max, z_min, z_max, u_scale=1.0, v_scale=1.0, u_range=(0.0, 1.0)):
        u0, u1 = u_range
        us0, us1 = u0 * u_scale, u1 * u_scale
        self.add_quad((x_min, y_min, z_max), (x_max, y_min, z_max), (x_max, y_max, z_max), (x_min, y_max, z_max),
                      (0, 0, 1), (us0, 0), (us1, 0), (us1, v_scale), (us0, v_scale))
        self.add_quad((x_max, y_min, z_min), (x_min, y_min, z_min), (x_min, y_max, z_min), (x_max, y_max, z_min),
                      (0, 0, -1), (us0, 0), (us1, 0), (us1, v_scale), (us0, v_scale))
        self.add_quad((x_min, y_max, z_max), (x_max, y_max, z_max), (x_max, y_max, z_min), (x_min, y_max, z_min),
                      (0, 1, 0), (us0, 0), (us1, 0), (us1, v_scale), (us0, v_scale))
        self.add_quad((x_min, y_min, z_min), (x_max, y_min, z_min), (x_max, y_min, z_max), (x_min, y_min, z_max),
                      (0, -1, 0), (us0, 0), (us1, 0), (us1, v_scale), (us0, v_scale))
        self.add_quad((x_max, y_min, z_max), (x_max, y_min, z_min), (x_max, y_max, z_min), (x_max, y_max, z_max),
                      (1, 0, 0), (us0, 0), (us1, 0), (us1, v_scale), (us0, v_scale))
        self.add_quad((x_min, y_min, z_min), (x_min, y_min, z_max), (x_min, y_max, z_max), (x_min, y_max, z_min),
                      (-1, 0, 0), (us0, 0), (us1, 0), (us1, v_scale), (us0, v_scale))

    def add_cylinder(self, cx, cz, r_bot, r_top, y_min, y_max, segments=16):
        top_center = (cx, y_max, cz)
        for i in range(segments):
            a0 = 2 * math.pi * i / segments
            a1 = 2 * math.pi * (i + 1) / segments
            s0, c0 = math.sin(a0), math.cos(a0)
            s1, c1 = math.sin(a1), math.cos(a1)
            n0 = (s0, 0.0, c0)
            n1 = (s1, 0.0, c1)

            idx = len(self.positions)
            self.positions.extend([
                (cx + r_bot * s0, y_min, cz + r_bot * c0),
                (cx + r_bot * s1, y_min, cz + r_bot * c1),
                (cx + r_top * s1, y_max, cz + r_top * c1),
                (cx + r_top * s0, y_max, cz + r_top * c0),
            ])
            self.normals.extend([n0, n1, n1, n0])
            self.uvs.extend([(i / segments, 0), ((i + 1) / segments, 0), ((i + 1) / segments, 1), (i / segments, 1)])
            self.indices.extend([idx, idx + 1, idx + 2, idx, idx + 2, idx + 3])

            t_idx = len(self.positions)
            self.positions.extend([
                top_center,
                (cx + r_top * s0, y_max, cz + r_top * c0),
                (cx + r_top * s1, y_max, cz + r_top * c1),
            ])
            self.normals.extend([(0, 1, 0), (0, 1, 0), (0, 1, 0)])
            self.uvs.extend([(0.5, 0.5), (0.5 + 0.5 * s0, 0.5 + 0.5 * c0), (0.5 + 0.5 * s1, 0.5 + 0.5 * c1)])
            self.indices.extend([t_idx, t_idx + 1, t_idx + 2])


def build_studio_room():
    meshes_data = []

    # 1. Parquet Floor (Walnut Planks Texture, tiled 3.5x3.5)
    b_floor = MeshBuilder()
    b_floor.add_box(-2.5, 2.5, -0.05, 0.0, -2.5, 2.5, u_scale=3.5, v_scale=3.5)
    meshes_data.append({
        "name": "Room_Floor",
        "builder": b_floor,
        "tex_key": "tex_floor",
        "material": {
            "name": "Mat_Floor_Walnut",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.04, "roughnessFactor": 0.42}
        }
    })

    # 2. First High Emerald & Gold Medallion Rug (36-segment smooth disc)
    b_rug = MeshBuilder()
    rug_segs = 36
    rug_r = 1.18
    for i in range(rug_segs):
        a0 = 2 * math.pi * i / rug_segs
        a1 = 2 * math.pi * (i + 1) / rug_segs
        s0, c0 = math.sin(a0), math.cos(a0)
        s1, c1 = math.sin(a1), math.cos(a1)
        idx = len(b_rug.positions)
        b_rug.positions.extend([(0, 0.003, 0), (rug_r * s0, 0.003, rug_r * c0), (rug_r * s1, 0.003, rug_r * c1)])
        b_rug.normals.extend([(0, 1, 0), (0, 1, 0), (0, 1, 0)])
        b_rug.uvs.extend([(0.5, 0.5), (0.5 + 0.5 * s0, 0.5 + 0.5 * c0), (0.5 + 0.5 * s1, 0.5 + 0.5 * c1)])
        b_rug.indices.extend([idx, idx + 1, idx + 2])
    meshes_data.append({
        "name": "Room_Rug",
        "builder": b_rug,
        "tex_key": "tex_rug",
        "material": {
            "name": "Mat_Rug_Emerald",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.08, "roughnessFactor": 0.84}
        }
    })

    # 3. Wainscoted Study Walls (Back, Left, Right)
    b_walls = MeshBuilder()
    b_walls.add_quad((-2.5, 0.0, -2.45), (2.5, 0.0, -2.45), (2.5, 3.0, -2.45), (-2.5, 3.0, -2.45), (0, 0, 1), (0, 0), (2.5, 0), (2.5, 1.0), (0, 1.0))
    b_walls.add_quad((-2.45, 0.0, 2.5), (-2.45, 0.0, -2.45), (-2.45, 3.0, -2.45), (-2.45, 3.0, 2.5), (1, 0, 0), (0, 0), (2.5, 0), (2.5, 1.0), (0, 1.0))
    b_walls.add_quad((2.45, 0.0, -2.45), (2.45, 0.0, 2.5), (2.45, 3.0, 2.5), (2.45, 3.0, -2.45), (-1, 0, 0), (0, 0), (2.5, 0), (2.5, 1.0), (0, 1.0))
    meshes_data.append({
        "name": "Room_Walls",
        "builder": b_walls,
        "tex_key": "tex_wall",
        "material": {
            "name": "Mat_Wall_Slate",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.05, "roughnessFactor": 0.72}
        }
    })

    # 4. Gold & Brass Moldings + Curtain Rod
    b_trim = MeshBuilder()
    b_trim.add_box(-2.45, 2.45, 0.0, 0.10, -2.45, -2.41)
    b_trim.add_box(-2.45, -2.41, 0.0, 0.10, -2.41, 2.45)
    b_trim.add_box(2.41, 2.45, 0.0, 0.10, -2.41, 2.45)
    b_trim.add_box(-2.45, 2.45, 0.89, 0.94, -2.45, -2.40)
    b_trim.add_box(-2.45, -2.40, 0.89, 0.94, -2.41, 2.45)
    b_trim.add_box(2.40, 2.45, 0.89, 0.94, -2.41, 2.45)
    b_trim.add_box(-2.45, 2.45, 2.86, 2.96, -2.46, -2.41)
    # Curtain rod above window
    b_trim.add_box(-1.82, -0.18, 2.52, 2.56, -2.37, -2.33)
    meshes_data.append({
        "name": "Room_BrassTrim",
        "builder": b_trim,
        "material": {
            "name": "Mat_Brass_Gold",
            "pbrMetallicRoughness": {"baseColorFactor": [0.85, 0.72, 0.34, 1.0], "metallicFactor": 0.78, "roughnessFactor": 0.28}
        }
    })

    # 5. Window Twilight Sky Vista + Mullioned Frame + Translucent Glass + Draped Curtains
    b_sky = MeshBuilder()
    b_sky.add_quad((-1.62, 1.25, -2.445), (-0.38, 1.25, -2.445), (-0.38, 2.46, -2.445), (-1.62, 2.46, -2.445),
                   (0, 0, 1), (0, 0), (1, 0), (1, 1), (0, 1))
    meshes_data.append({
        "name": "Room_WindowSky",
        "builder": b_sky,
        "tex_key": "tex_sky",
        "emissive_tex_key": "tex_sky",
        "material": {
            "name": "Mat_Window_Sky",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.9},
            "emissiveFactor": [0.68, 0.72, 0.88]
        }
    })

    b_window = MeshBuilder()
    # Window outer perimeter + mullions + sill
    b_window.add_box(-1.66, -1.60, 1.24, 2.47, -2.44, -2.39)
    b_window.add_box(-0.40, -0.34, 1.24, 2.47, -2.44, -2.39)
    b_window.add_box(-1.66, -0.34, 2.43, 2.49, -2.44, -2.39)
    b_window.add_box(-1.68, -0.32, 1.21, 1.26, -2.45, -2.31)  # deeper window sill
    b_window.add_box(-1.025, -0.975, 1.25, 2.45, -2.44, -2.39)
    b_window.add_box(-1.62, -0.38, 1.82, 1.87, -2.44, -2.39)
    meshes_data.append({
        "name": "Room_WindowFrame",
        "builder": b_window,
        "material": {
            "name": "Mat_Window_Frame",
            "pbrMetallicRoughness": {"baseColorFactor": [0.90, 0.91, 0.95, 1.0], "metallicFactor": 0.15, "roughnessFactor": 0.38}
        }
    })

    b_glass = MeshBuilder()
    b_glass.add_quad((-1.60, 1.26, -2.425), (-0.40, 1.26, -2.425), (-0.40, 2.43, -2.425), (-1.60, 2.43, -2.425),
                     (0, 0, 1), (0, 0), (1, 0), (1, 1), (0, 1))
    meshes_data.append({
        "name": "Room_WindowGlass",
        "builder": b_glass,
        "material": {
            "name": "Mat_Window_Glass",
            "alphaMode": "BLEND",
            "pbrMetallicRoughness": {"baseColorFactor": [0.65, 0.84, 1.0, 0.22], "metallicFactor": 0.1, "roughnessFactor": 0.10}
        }
    })

    # Pleated curtains flanking the window
    b_curtains = MeshBuilder()
    for pleat in range(3):
        px_l = -1.78 + pleat * 0.085
        px_r = -0.46 + pleat * 0.085
        z_f = -2.34 + (pleat % 2) * 0.025
        b_curtains.add_box(px_l, px_l + 0.075, 0.95, 2.53, z_f - 0.04, z_f)
        b_curtains.add_box(px_r, px_r + 0.075, 0.95, 2.53, z_f - 0.04, z_f)
    meshes_data.append({
        "name": "Room_Curtains",
        "builder": b_curtains,
        "material": {
            "name": "Mat_Curtain_NavyEmerald",
            "pbrMetallicRoughness": {"baseColorFactor": [0.12, 0.22, 0.28, 1.0], "metallicFactor": 0.04, "roughnessFactor": 0.82}
        }
    })

    # 6. Study Desk & Wall Bookshelves (Textured Warm Oak)
    b_wood = MeshBuilder()
    # Desk top & bevel
    b_wood.add_box(0.45, 1.88, 0.72, 0.77, -2.36, -1.46, u_scale=1.5, v_scale=1.0)
    b_wood.add_box(0.50, 0.57, 0.0, 0.72, -2.31, -2.23)
    b_wood.add_box(1.75, 1.82, 0.0, 0.72, -2.31, -2.23)
    b_wood.add_box(0.50, 0.57, 0.0, 0.72, -1.55, -1.48)
    b_wood.add_box(1.75, 1.82, 0.0, 0.72, -1.55, -1.48)
    b_wood.add_box(0.55, 1.78, 0.36, 0.72, -2.29, -2.26)
    b_wood.add_box(1.36, 1.80, 0.12, 0.72, -2.22, -1.54)
    # Wall bookshelves
    b_wood.add_box(-1.62, -0.28, 0.85, 0.89, -2.44, -2.05)
    b_wood.add_box(-1.62, -0.28, 0.45, 0.49, -2.44, -2.05)
    b_wood.add_box(-1.64, -1.59, 0.40, 0.96, -2.44, -2.04)
    b_wood.add_box(-0.31, -0.26, 0.40, 0.96, -2.44, -2.04)
    meshes_data.append({
        "name": "Room_DeskAndShelves",
        "builder": b_wood,
        "tex_key": "tex_oak",
        "material": {
            "name": "Mat_Desk_Oak",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.06, "roughnessFactor": 0.48}
        }
    })

    # 7. Cushioned Study Chair (Tucked near Desk)
    b_chair = MeshBuilder()
    b_chair.add_box(0.76, 1.24, 0.42, 0.48, -1.48, -1.04)
    b_chair.add_box(0.78, 1.22, 0.48, 0.94, -1.12, -1.04)
    b_chair.add_box(0.78, 0.83, 0.0, 0.44, -1.46, -1.41)
    b_chair.add_box(1.17, 1.22, 0.0, 0.44, -1.46, -1.41)
    b_chair.add_box(0.78, 0.83, 0.0, 0.44, -1.11, -1.06)
    b_chair.add_box(1.17, 1.22, 0.0, 0.44, -1.11, -1.06)
    meshes_data.append({
        "name": "Room_Chair",
        "builder": b_chair,
        "material": {
            "name": "Mat_Chair_Emerald",
            "pbrMetallicRoughness": {"baseColorFactor": [0.10, 0.28, 0.24, 1.0], "metallicFactor": 0.06, "roughnessFactor": 0.74}
        }
    })

    # 8. Multi-Colored Book Spines Atlas on Both Shelves
    b_books = MeshBuilder()
    bx = -1.52
    for i in range(11):
        w = 0.036 + (i % 3) * 0.011
        h = 0.23 + (i % 4) * 0.028
        slice_idx = i % 8
        b_books.add_box(bx, bx + w, 0.89, 0.89 + h, -2.38, -2.12, u_range=(slice_idx / 8.0, (slice_idx + 1) / 8.0))
        bx += w + 0.005
    bx2 = -1.48
    for i in range(9):
        w = 0.042 + (i % 2) * 0.012
        h = 0.22 + (i % 3) * 0.035
        slice_idx = (i + 3) % 8
        b_books.add_box(bx2, bx2 + w, 0.49, 0.49 + h, -2.38, -2.12, u_range=(slice_idx / 8.0, (slice_idx + 1) / 8.0))
        bx2 += w + 0.007
    meshes_data.append({
        "name": "Room_Books",
        "builder": b_books,
        "tex_key": "tex_books",
        "material": {
            "name": "Mat_Books_Atlas",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.12, "roughnessFactor": 0.56}
        }
    })

    # 9. Magic CAD Terminal Frame & Glowing Interface Display
    b_cad_frame = MeshBuilder()
    b_cad_frame.add_box(0.92, 1.32, 0.77, 0.79, -1.96, -1.80)
    b_cad_frame.add_box(1.09, 1.15, 0.79, 0.94, -1.91, -1.87)
    b_cad_frame.add_box(0.82, 1.44, 0.94, 1.28, -1.89, -1.86)
    b_cad_frame.add_box(0.89, 1.35, 0.77, 0.785, -1.76, -1.61)
    meshes_data.append({
        "name": "Room_CadFrame",
        "builder": b_cad_frame,
        "material": {
            "name": "Mat_Cad_Chassis",
            "pbrMetallicRoughness": {"baseColorFactor": [0.12, 0.16, 0.22, 1.0], "metallicFactor": 0.72, "roughnessFactor": 0.30}
        }
    })

    b_cad_screen = MeshBuilder()
    b_cad_screen.add_quad((0.84, 0.96, -1.855), (1.42, 0.96, -1.855), (1.42, 1.26, -1.855), (0.84, 1.26, -1.855),
                          (0, 0, 1), (0, 0), (1, 0), (1, 1), (0, 1))
    meshes_data.append({
        "name": "Room_CadTerminal",
        "builder": b_cad_screen,
        "tex_key": "tex_cad",
        "emissive_tex_key": "tex_cad",
        "material": {
            "name": "Mat_Cad_Cyan",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.15, "roughnessFactor": 0.18},
            "emissiveFactor": [0.40, 0.95, 0.92]
        }
    })

    # 10. Desk Lamp (Brass Stem + Warm Glowing Shade) + Porcelain Teacup + Potted Plant
    b_lamp_stem = MeshBuilder()
    b_lamp_stem.add_cylinder(1.62, -2.08, 0.08, 0.075, 0.77, 0.79, 16)
    b_lamp_stem.add_cylinder(1.62, -2.08, 0.015, 0.014, 0.79, 1.04, 10)
    meshes_data.append({
        "name": "Room_LampBase",
        "builder": b_lamp_stem,
        "material": {
            "name": "Mat_Lamp_Brass",
            "pbrMetallicRoughness": {"baseColorFactor": [0.86, 0.72, 0.34, 1.0], "metallicFactor": 0.80, "roughnessFactor": 0.26}
        }
    })

    b_lamp_shade = MeshBuilder()
    b_lamp_shade.add_cylinder(1.62, -2.08, 0.125, 0.075, 1.02, 1.16, 18)
    meshes_data.append({
        "name": "Room_DeskLamp",
        "builder": b_lamp_shade,
        "material": {
            "name": "Mat_Lamp_Glow",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 0.92, 0.76, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.55},
            "emissiveFactor": [0.95, 0.78, 0.48]
        }
    })

    b_teacup = MeshBuilder()
    b_teacup.add_cylinder(0.64, -1.70, 0.068, 0.072, 0.77, 0.782, 16)
    b_teacup.add_cylinder(0.64, -1.70, 0.032, 0.042, 0.782, 0.845, 16)
    meshes_data.append({
        "name": "Room_Teacup",
        "builder": b_teacup,
        "material": {
            "name": "Mat_Porcelain_White",
            "pbrMetallicRoughness": {"baseColorFactor": [0.94, 0.96, 0.98, 1.0], "metallicFactor": 0.05, "roughnessFactor": 0.18}
        }
    })

    b_plant_pot = MeshBuilder()
    b_plant_pot.add_cylinder(-0.50, -2.20, 0.052, 0.068, 0.89, 1.02, 14)
    meshes_data.append({
        "name": "Room_PlantPot",
        "builder": b_plant_pot,
        "material": {
            "name": "Mat_Ceramic_Pot",
            "pbrMetallicRoughness": {"baseColorFactor": [0.80, 0.52, 0.36, 1.0], "metallicFactor": 0.05, "roughnessFactor": 0.45}
        }
    })

    b_leaves = MeshBuilder()
    for li in range(5):
        ang = li * (2 * math.pi / 5.0)
        dx = math.cos(ang) * 0.055
        dz = math.sin(ang) * 0.055
        b_leaves.add_box(-0.50 + dx - 0.025, -0.50 + dx + 0.025, 1.01, 1.12 + (li % 2) * 0.04, -2.20 + dz - 0.02, -2.20 + dz + 0.02)
    meshes_data.append({
        "name": "Room_PlantLeaves",
        "builder": b_leaves,
        "material": {
            "name": "Mat_Foliage_Green",
            "pbrMetallicRoughness": {"baseColorFactor": [0.16, 0.46, 0.28, 1.0], "metallicFactor": 0.02, "roughnessFactor": 0.62}
        }
    })

    # 11. First High Wall Crest Frame + Canvas Artwork Above Desk
    b_frame = MeshBuilder()
    b_frame.add_box(0.70, 1.60, 1.45, 2.25, -2.44, -2.40)
    meshes_data.append({
        "name": "Room_WallFrame",
        "builder": b_frame,
        "material": {
            "name": "Mat_Frame_Gold",
            "pbrMetallicRoughness": {"baseColorFactor": [0.88, 0.74, 0.34, 1.0], "metallicFactor": 0.76, "roughnessFactor": 0.28}
        }
    })

    b_art = MeshBuilder()
    b_art.add_quad((0.75, 1.50, -2.395), (1.55, 1.50, -2.395), (1.55, 2.20, -2.395), (0.75, 2.20, -2.395),
                   (0, 0, 1), (0, 0), (1, 0), (1, 1), (0, 1))
    meshes_data.append({
        "name": "Room_WallArt",
        "builder": b_art,
        "tex_key": "tex_art",
        "material": {
            "name": "Mat_Wall_EmblemCanvas",
            "pbrMetallicRoughness": {"baseColorFactor": [1.0, 1.0, 1.0, 1.0], "metallicFactor": 0.05, "roughnessFactor": 0.62}
        }
    })

    return meshes_data


def pack_glb(meshes_data, textures_map, output_paths):
    bin_buffer = bytearray()
    buffer_views = []
    accessors = []
    materials = []
    meshes = []
    nodes = []
    images = []
    textures = []
    samplers = [{
        "magFilter": 9729,  # LINEAR
        "minFilter": 9987,  # LINEAR_MIPMAP_LINEAR
        "wrapS": 10497,     # REPEAT
        "wrapT": 10497,     # REPEAT
    }]

    tex_index_by_key = {}
    for key, png_bytes in textures_map.items():
        padded = bytearray(png_bytes)
        while len(padded) % 4 != 0:
            padded.append(0)
        bv_img = len(buffer_views)
        buffer_views.append({
            "buffer": 0,
            "byteOffset": len(bin_buffer),
            "byteLength": len(png_bytes),
        })
        bin_buffer.extend(padded)
        img_idx = len(images)
        images.append({
            "name": key,
            "bufferView": bv_img,
            "mimeType": "image/png",
        })
        tex_idx = len(textures)
        textures.append({
            "name": key,
            "sampler": 0,
            "source": img_idx,
        })
        tex_index_by_key[key] = tex_idx

    for m_item in meshes_data:
        b = m_item["builder"]
        mat_def = dict(m_item["material"])
        tex_key = m_item.get("tex_key")
        if tex_key and tex_key in tex_index_by_key:
            pbr = dict(mat_def.get("pbrMetallicRoughness", {}))
            pbr["baseColorTexture"] = {"index": tex_index_by_key[tex_key]}
            mat_def["pbrMetallicRoughness"] = pbr
        em_key = m_item.get("emissive_tex_key")
        if em_key and em_key in tex_index_by_key:
            mat_def["emissiveTexture"] = {"index": tex_index_by_key[em_key]}

        mat_idx = len(materials)
        materials.append(mat_def)

        # Indices (uint16)
        idx_bytes = bytearray()
        for idx in b.indices:
            idx_bytes.extend(struct.pack('<H', idx))
        while len(idx_bytes) % 4 != 0:
            idx_bytes.append(0)
        bv_idx = len(buffer_views)
        buffer_views.append({
            "buffer": 0,
            "byteOffset": len(bin_buffer),
            "byteLength": len(idx_bytes),
            "target": 34963
        })
        bin_buffer.extend(idx_bytes)
        acc_idx = len(accessors)
        accessors.append({
            "bufferView": bv_idx,
            "byteOffset": 0,
            "componentType": 5123,
            "count": len(b.indices),
            "type": "SCALAR",
            "max": [max(b.indices) if b.indices else 0],
            "min": [min(b.indices) if b.indices else 0]
        })

        # Positions
        pos_bytes = bytearray()
        min_pos = [float('inf'), float('inf'), float('inf')]
        max_pos = [float('-inf'), float('-inf'), float('-inf')]
        for p in b.positions:
            pos_bytes.extend(struct.pack('<fff', p[0], p[1], p[2]))
            for c in range(3):
                min_pos[c] = min(min_pos[c], p[c])
                max_pos[c] = max(max_pos[c], p[c])
        bv_pos = len(buffer_views)
        buffer_views.append({
            "buffer": 0,
            "byteOffset": len(bin_buffer),
            "byteLength": len(pos_bytes),
            "target": 34962
        })
        bin_buffer.extend(pos_bytes)
        acc_pos = len(accessors)
        accessors.append({
            "bufferView": bv_pos,
            "byteOffset": 0,
            "componentType": 5126,
            "count": len(b.positions),
            "type": "VEC3",
            "max": max_pos,
            "min": min_pos
        })

        # Normals
        norm_bytes = bytearray()
        for n in b.normals:
            norm_bytes.extend(struct.pack('<fff', n[0], n[1], n[2]))
        bv_norm = len(buffer_views)
        buffer_views.append({
            "buffer": 0,
            "byteOffset": len(bin_buffer),
            "byteLength": len(norm_bytes),
            "target": 34962
        })
        bin_buffer.extend(norm_bytes)
        acc_norm = len(accessors)
        accessors.append({
            "bufferView": bv_norm,
            "byteOffset": 0,
            "componentType": 5126,
            "count": len(b.normals),
            "type": "VEC3"
        })

        # UVs
        uv_bytes = bytearray()
        for u in b.uvs:
            uv_bytes.extend(struct.pack('<ff', u[0], u[1]))
        bv_uv = len(buffer_views)
        buffer_views.append({
            "buffer": 0,
            "byteOffset": len(bin_buffer),
            "byteLength": len(uv_bytes),
            "target": 34962
        })
        bin_buffer.extend(uv_bytes)
        acc_uv = len(accessors)
        accessors.append({
            "bufferView": bv_uv,
            "byteOffset": 0,
            "componentType": 5126,
            "count": len(b.uvs),
            "type": "VEC2"
        })

        mesh_idx = len(meshes)
        meshes.append({
            "name": m_item["name"],
            "primitives": [{
                "attributes": {
                    "POSITION": acc_pos,
                    "NORMAL": acc_norm,
                    "TEXCOORD_0": acc_uv
                },
                "indices": acc_idx,
                "material": mat_idx
            }]
        })

        nodes.append({"name": m_item["name"], "mesh": mesh_idx})

    gltf_dict = {
        "asset": {"generator": "MiyukiStudioRoomBaker v2.0", "version": "2.0"},
        "scene": 0,
        "scenes": [{"name": "MiyukiStudioRoomScene", "nodes": list(range(len(nodes)))}],
        "nodes": nodes,
        "meshes": meshes,
        "materials": materials,
        "textures": textures,
        "images": images,
        "samplers": samplers,
        "accessors": accessors,
        "bufferViews": buffer_views,
        "buffers": [{"byteLength": len(bin_buffer)}]
    }

    json_str = json.dumps(gltf_dict, separators=(',', ':'))
    json_bytes = bytearray(json_str.encode('utf-8'))
    while len(json_bytes) % 4 != 0:
        json_bytes.append(0x20)
    while len(bin_buffer) % 4 != 0:
        bin_buffer.append(0x00)

    total_length = 12 + 8 + len(json_bytes) + 8 + len(bin_buffer)
    glb_payload = (
        struct.pack('<III', 0x46546C67, 2, total_length)
        + struct.pack('<II', len(json_bytes), 0x4E4F534A)
        + json_bytes
        + struct.pack('<II', len(bin_buffer), 0x004E4942)
        + bin_buffer
    )

    for out_path in output_paths:
        os.makedirs(os.path.dirname(out_path), exist_ok=True)
        with open(out_path, 'wb') as f:
            f.write(glb_payload)
        print(f"Successfully baked: {out_path} ({total_length / 1024:.2f} KB)")

    print(f"Total size: {total_length} bytes ({total_length / 1024:.2f} KB), Meshes={len(meshes)}, Textures={len(textures)}")


if __name__ == '__main__':
    textures_data = build_textures()
    room_meshes = build_studio_room()
    pack_glb(room_meshes, textures_data, OUTPUT_PATHS)
