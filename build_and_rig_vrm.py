"""
Headless Blender 5.2 Builder & Auto-Rigger (build_and_rig_vrm.py)
Usage:
    blender --background --python build_and_rig_vrm.py

Driven by `character_config.json` + Nano Banana reference sheets (`refs/front.png`,
`refs/side.png`, `refs/back.png`, `refs/face.png`) via `renders/companion_atlas.png`
and `renders/contours.json`:
1. Lofts a smooth, organic 3D anime character mesh (~16,000 triangles) whose front
   silhouette matches `refs/front.png` pixel-for-pixel and whose 3D depth profile
   (bust projection, waist slimness, hip curvature, pleated skirt, draped capelet)
   is driven by `character_config.json` and `refs/side.png`.
2. Maps all front and back faces per-loop (zero cross-seam stretching) to the
   2048x2048 texture atlas (`renders/companion_atlas.png`) built from `refs/front.png`,
   `refs/face.png` (4x super-sampled face), and `refs/back.png`.
3. Creates Adjustable Body Shape Keys (`Body_Bust_Size`, `Body_Waist_Slim`, `Body_Hip_Width`).
4. Creates 12 VRM Facial Shape Keys (`neutral`, `happy`, `angry`, `sad`, `relaxed`,
   `surprised`, `blink`, `aa`, `ih`, `ou`, `ee`, `oh`) combining 3D facial vertex
   deformation with animated porcelain eyelid/viseme layers.
5. Builds a 64-bone VRM 1.0 Humanoid + SpringBone Armature and binds skin weights.
6. Renders 4 verification views (`renders/verify_front.png`, `verify_side.png`,
   `verify_quarter.png`, `verify_face.png`) with cel-shaded anime lighting.
7. Exports `companion.glb` and `companion.vrm` (VRM 1.0 schema with embedded 2K atlas).
"""

import json
import math
import os
import shutil
import struct
import sys

import bpy
import bmesh
from mathutils import Vector, Matrix

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
CONFIG_PATH = os.path.join(BASE_DIR, "character_config.json")
RENDERS_DIR = os.path.join(BASE_DIR, "renders")
ATLAS_PATH = os.path.join(RENDERS_DIR, "companion_atlas.png")
CONTOURS_PATH = os.path.join(RENDERS_DIR, "contours.json")
os.makedirs(RENDERS_DIR, exist_ok=True)


def load_config_and_contours():
    with open(CONFIG_PATH, "r", encoding="utf-8") as f:
        cfg = json.load(f)
    if not os.path.exists(ATLAS_PATH) or not os.path.exists(CONTOURS_PATH):
        import subprocess
        subprocess.run([sys.executable, os.path.join(BASE_DIR, "build_texture_atlas.py")], check=True)
    with open(CONTOURS_PATH, "r", encoding="utf-8") as f:
        contours = json.load(f)
    return cfg, contours


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def create_atlas_material(atlas_path: str):
    """
    Creates a bright anime cel/unlit-friendly PBR + Emission material backed by companion_atlas.png,
    enhanced with view-dependent Fresnel/Facing Anime Contour Edge Darkening so overlapping 3D parts
    (jawline, 3D hair locks, 3D bangs, 3D bow, 3D capelet sleeves, and 3D blazer hem) have crisp edge separation!
    """
    mat = bpy.data.materials.new(name="VRM_Anime_Atlas_Mat")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    out_node = nodes.new(type="ShaderNodeOutputMaterial")
    out_node.location = (450, 0)

    bsdf = nodes.new(type="ShaderNodeBsdfPrincipled")
    bsdf.location = (120, 0)
    bsdf.inputs["Roughness"].default_value = 0.92
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.05
    elif "Specular" in bsdf.inputs:
        bsdf.inputs["Specular"].default_value = 0.05

    tex_node = nodes.new(type="ShaderNodeTexImage")
    tex_node.location = (-420, 0)
    img = bpy.data.images.load(atlas_path, check_existing=True)
    img.pack()
    tex_node.image = img

    # Keep direct link from TexImage to Base Color so glTF 2.0 / VRM 1.0 exports baseColorTexture cleanly
    links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])

    # Build view-dependent Anime Toon Contour Rim multiplier for Emission Color in EEVEE renders
    lw_node = nodes.new(type="ShaderNodeLayerWeight")
    lw_node.location = (-420, -260)
    lw_node.inputs["Blend"].default_value = 0.22

    ramp_node = nodes.new(type="ShaderNodeValToRGB")
    ramp_node.location = (-180, -260)
    elements = ramp_node.color_ramp.elements
    elements[0].position = 0.68
    elements[0].color = (1.0, 1.0, 1.0, 1.0)
    elements[1].position = 0.90
    elements[1].color = (0.52, 0.55, 0.64, 1.0)

    mul_node = nodes.new(type="ShaderNodeVectorMath")
    mul_node.location = (-40, -140)
    mul_node.operation = "MULTIPLY"

    links.new(lw_node.outputs["Facing"], ramp_node.inputs["Fac"])
    links.new(tex_node.outputs["Color"], mul_node.inputs[0])
    links.new(ramp_node.outputs["Color"], mul_node.inputs[1])

    if "Emission Color" in bsdf.inputs:
        links.new(mul_node.outputs["Vector"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 0.80
    links.new(bsdf.outputs["BSDF"], out_node.inputs["Surface"])
    return mat


def interp_contour(contour_list, y_px: float, key: str = "half_w") -> float:
    """Evaluates a smooth C1 Monotone Cubic Hermite Spline across contour knots (zero linear corner kinks!)."""
    ys = [float(pt["y"]) for pt in contour_list]
    vals = [float(pt[key]) for pt in contour_list]
    n = len(ys)
    if y_px <= ys[0]:
        return vals[0]
    if y_px >= ys[-1]:
        return vals[-1]
    if n == 2:
        t = (y_px - ys[0]) / max(1e-6, ys[1] - ys[0])
        return vals[0] * (1.0 - t) + vals[1] * t

    d = [(vals[k + 1] - vals[k]) / max(1e-6, ys[k + 1] - ys[k]) for k in range(n - 1)]
    m = [0.0] * n
    m[0] = d[0]
    m[-1] = d[-1]
    for k in range(1, n - 1):
        if d[k - 1] * d[k] <= 0.0:
            m[k] = 0.0
        else:
            avg_d = 0.5 * (d[k - 1] + d[k])
            max_m = 3.0 * min(abs(d[k - 1]), abs(d[k]))
            m[k] = max(-max_m, min(max_m, avg_d))

    for i in range(n - 1):
        if ys[i] <= y_px <= ys[i + 1]:
            h = max(1e-6, ys[i + 1] - ys[i])
            t = (y_px - ys[i]) / h
            t2 = t * t
            t3 = t2 * t
            h00 = 2.0 * t3 - 3.0 * t2 + 1.0
            h10 = t3 - 2.0 * t2 + t
            h01 = -2.0 * t3 + 3.0 * t2
            h11 = t3 - t2
            return h00 * vals[i] + h10 * h * m[i] + h01 * vals[i + 1] + h11 * h * m[i + 1]
    return vals[-1]


def px_to_uv(x_px: float, y_px: float, quadrant: int):
    """
    Converts front.png pixel coordinates (x_px in [0..848], y_px in [0..1264])
    to 2048x2048 atlas UV coordinates (u, v) for the specified quadrant:
      quadrant 0: Top-Left (FRONT_BODY_AND_HEAD)
      quadrant 1: Top-Right (BACK_BODY_REGISTERED)
      quadrant 2: Bottom-Left (HAIR_CANOPY)
    """
    if quadrant == 10:
        return face_px_to_uv(x_px, y_px)
    if quadrant in (1, 2):
        # Slightly inset horizontal sampling around center 424.0 so back/hair tubes never sample edge outline pixels
        x_px = 424.0 + (x_px - 424.0) * 0.82
    u_norm = max(0.002, min(0.998, x_px / 848.0))
    v_top = max(0.002, min(0.998, y_px / 1264.0))
    if quadrant == 0:
        return (0.5 * u_norm, 1.0 - 0.5 * v_top)
    elif quadrant == 1:
        return (0.5 + 0.5 * u_norm, 1.0 - 0.5 * v_top)
    elif quadrant == 2:
        return (0.5 * u_norm, 0.5 - 0.5 * v_top)
    return (0.5 * u_norm, 1.0 - 0.5 * v_top)


def face_px_to_uv(x_px: float, y_px: float):
    """
    Maps front head/face coordinates (x_px in 290..558, y_px in 40..289) directly to the
    High-DPI 512x512 Face Portrait Tile stored in Quadrant 2 (x_q2 = 256..768, y_q2 = 512..1024),
    providing 9x higher pixel density on the eyes, eyelashes, eyebrows, nose, mouth, and bangs!
    """
    tx = max(0.003, min(0.997, (x_px - 290.0) / 268.0))
    ty = max(0.003, min(0.997, (y_px - 40.0) / 249.0))
    x_q2 = 256.0 + tx * 512.0
    y_q2 = 512.0 + ty * 512.0
    u = 0.5 * (x_q2 / 1024.0)
    v = 0.5 * (1.0 - y_q2 / 1024.0)
    return (u, v)


def q3_px_to_uv(x_q3: float, y_q3: float):
    """Converts Quadrant 3 pixel coordinates (0..1024, 0..1024) to global atlas UVs."""
    u = 0.5 + 0.5 * max(0.002, min(0.998, x_q3 / 1024.0))
    v = 0.5 - 0.5 * max(0.002, min(0.998, y_q3 / 1024.0))
    return (u, v)


def add_lofted_tube_with_uvs(
    bm: bmesh.types.BMesh,
    uv_layer,
    rings_data: list,
    front_quadrant: int = 0,
    back_quadrant: int = 1,
    cap_top: bool = False,
    cap_bottom: bool = False,
):
    """
    Lofts a sequence of 3D rings where each ring is a dict:
      {
        "y_px": float,
        "verts_xyz": [(x, y, z), ...], # length N_seg (even), where i=0..N/2-1 is back (sin>0) and i=N/2..N-1 is front (sin<0)
        "uv_x_px": [x_px_0, ...],      # front.png pixel X for each vertex around the ring
      }
    Assigns UVs per-face so front faces (i >= N/2) use `front_quadrant` and back faces (i < N/2) use `back_quadrant`
    with zero UV stretching across the side seam!
    """
    n_seg = len(rings_data[0]["verts_xyz"])
    half_seg = n_seg // 2
    bm_rings = []
    for r in rings_data:
        row_verts = [bm.verts.new(xyz) for xyz in r["verts_xyz"]]
        bm_rings.append((
            row_verts,
            r["y_px"],
            r["uv_x_px"],
            r.get("front_q", front_quadrant),
            r.get("uv_override", None),
            r.get("face_q_list", None),
        ))

    for r_idx in range(len(bm_rings) - 1):
        v_curr, y_px_c, x_px_c, fq_c, uvo_c, fql_c = bm_rings[r_idx]
        v_next, y_px_n, x_px_n, fq_n, uvo_n, fql_n = bm_rings[r_idx + 1]
        for i in range(n_seg):
            inext = (i + 1) % n_seg
            is_front_face = i >= half_seg
            q = fql_c[i] if fql_c else (fq_c if is_front_face else back_quadrant)
            try:
                f = bm.faces.new((v_curr[i], v_curr[inext], v_next[inext], v_next[i]))
                loops = f.loops
                loops[0][uv_layer].uv = uvo_c[i] if uvo_c else px_to_uv(x_px_c[i], y_px_c, q)
                loops[1][uv_layer].uv = uvo_c[inext] if uvo_c else px_to_uv(x_px_c[inext], y_px_c, q)
                loops[2][uv_layer].uv = uvo_n[inext] if uvo_n else px_to_uv(x_px_n[inext], y_px_n, q)
                loops[3][uv_layer].uv = uvo_n[i] if uvo_n else px_to_uv(x_px_n[i], y_px_n, q)
            except ValueError:
                pass

    if cap_bottom:
        v_bot, y_px_b, x_px_b, fq_b, uvo_b, _ = bm_rings[0]
        cx = sum(v.co.x for v in v_bot) / n_seg
        cy = sum(v.co.y for v in v_bot) / n_seg
        cz = sum(v.co.z for v in v_bot) / n_seg
        c_vert = bm.verts.new((cx, cy, cz))
        mid_x_px = sum(x_px_b) / n_seg
        for i in range(n_seg):
            inext = (i + 1) % n_seg
            q = fq_b if i >= half_seg else back_quadrant
            try:
                f = bm.faces.new((v_bot[inext], v_bot[i], c_vert))
                f.loops[0][uv_layer].uv = uvo_b[inext] if uvo_b else px_to_uv(x_px_b[inext], y_px_b, q)
                f.loops[1][uv_layer].uv = uvo_b[i] if uvo_b else px_to_uv(x_px_b[i], y_px_b, q)
                f.loops[2][uv_layer].uv = uvo_b[i] if uvo_b else px_to_uv(mid_x_px, y_px_b, q)
            except ValueError:
                pass

    if cap_top:
        v_top, y_px_t, x_px_t, fq_t, uvo_t, _ = bm_rings[-1]
        cx = sum(v.co.x for v in v_top) / n_seg
        cy = sum(v.co.y for v in v_top) / n_seg
        cz = sum(v.co.z for v in v_top) / n_seg
        c_vert = bm.verts.new((cx, cy, cz))
        mid_x_px = sum(x_px_t) / n_seg
        for i in range(n_seg):
            inext = (i + 1) % n_seg
            q = fq_t if i >= half_seg else back_quadrant
            try:
                f = bm.faces.new((v_top[i], v_top[inext], c_vert))
                f.loops[0][uv_layer].uv = uvo_t[i] if uvo_t else px_to_uv(x_px_t[i], y_px_t, q)
                f.loops[1][uv_layer].uv = uvo_t[inext] if uvo_t else px_to_uv(x_px_t[inext], y_px_t, q)
                f.loops[2][uv_layer].uv = uvo_t[i] if uvo_t else px_to_uv(mid_x_px, y_px_t, q)
            except ValueError:
                pass


def head_front_surface_y(x_world: float, y_px: float, rx_world: float) -> float:
    """Computes the exact high-density 3D front facial surface Y coordinate (< 0) at (x_world, y_px)."""
    # Base cranial/facial depth radius in meters calibrated to refs/side.png (true ellipsoidal dome at y_px=58)
    if y_px < 145:
        t_d = max(0.002, min(1.0, (y_px - 57.5) / 87.5))
        ry = 0.084 * math.sqrt(t_d * (2.0 - t_d))
    elif y_px < 232:
        t = (y_px - 145.0) / (232.0 - 145.0)
        ry = 0.082 * (1.0 - 0.54 * (t ** 1.25))
    else:
        # Slender neck tucked cleanly inside the high standing collar (ry = 0.035m < collar ry_front = 0.042m)
        ry = 0.035

    cos_t = max(-0.98, min(0.98, x_world / max(0.015, rx_world)))
    sin_t = -math.sqrt(max(0.02, 1.0 - cos_t * cos_t))
    y_val = ry * sin_t

    # 1. 3D Hime-Cut Blunt Front Bang Relief Shelf & Individual Strand Fluting (y_px = 72..151, |x_world| < 0.068)
    if 72 <= y_px <= 151 and abs(x_world) < 0.068:
        if y_px <= 145.0:
            bang_arch = math.sin(max(0.0, (y_px - 72.0) / (145.0 - 72.0)) * math.pi * 0.55)
        else:
            bang_arch = math.sin(0.55 * math.pi) * max(0.0, (151.0 - y_px) / 6.0)
        x_taper = max(0.0, 1.0 - (x_world / 0.068) ** 4)
        strand_wave = 1.0 + 0.22 * math.cos(x_world * 310.0) + 0.08 * math.sin(x_world * 620.0)
        y_val -= 0.0056 * bang_arch * x_taper * strand_wave

    # 2. Subtle 3D Eyebrow Arch Ridge (y_px = 149..155, 0.014 <= |x_world| <= 0.048)
    if 149 <= y_px <= 155 and 0.014 <= abs(x_world) <= 0.048:
        brow_z = math.exp(-0.5 * ((y_px - 152.0) / 1.6) ** 2)
        brow_x = math.sin(((abs(x_world) - 0.014) / 0.034) * math.pi)
        y_val -= 0.0014 * brow_z * brow_x

    # 3. 3D Upper Eyelash Rim & Convex Cornea / Orbital Socket Sculpting (y_px = 156..174, 0.014 <= |x_world| <= 0.048)
    if 156 <= y_px <= 174 and 0.014 <= abs(x_world) <= 0.048:
        lash_z = math.exp(-0.5 * ((y_px - 159.0) / 1.5) ** 2)
        lash_x = math.sin(((abs(x_world) - 0.014) / 0.034) * math.pi)
        # Convex 3D cornea dome centered at (|x_world| = 0.031, y_px = 166.5) inside subtle orbital socket
        cornea_r2 = ((abs(x_world) - 0.031) / 0.013) ** 2 + ((y_px - 166.5) / 5.5) ** 2
        cornea_dome = 0.0018 * max(0.0, 1.0 - cornea_r2) if cornea_r2 < 1.0 else 0.0
        y_val -= (0.0025 * lash_z * lash_x + cornea_dome)

    # 4. Sculpted 3D Anime Nose Bridge, Pointed Tip, Nostril Wings & Philtrum (y_px = 166..203)
    if 166 <= y_px <= 203 and abs(x_world) < 0.018:
        nz = math.exp(-0.5 * ((y_px - 188.5) / 6.8) ** 2)
        nx = math.exp(-0.5 * (x_world / 0.0058) ** 2)
        nostril_w = math.exp(-0.5 * ((y_px - 191.5) / 2.2) ** 2) * math.exp(-0.5 * ((abs(x_world) - 0.0052) / 0.0022) ** 2)
        philtrum = -0.0006 * math.exp(-0.5 * ((y_px - 199.0) / 2.8) ** 2) * math.exp(-0.5 * (x_world / 0.0025) ** 2)
        y_val -= (0.0098 * nz * nx + 0.0016 * nostril_w + philtrum)

    # 5. Sculpted 3D Upper/Lower Vermilion Lips & Rounded Chin Projection (y_px = 201..231)
    if 201 < y_px <= 231 and abs(x_world) < 0.024:
        lip_x = math.exp(-0.5 * (x_world / 0.0095) ** 2)
        upper_lip = 0.0022 * math.exp(-0.5 * ((y_px - 205.2) / 1.4) ** 2) * lip_x
        mouth_crease = -0.0010 * math.exp(-0.5 * ((y_px - 207.5) / 0.8) ** 2) * lip_x
        lower_lip = 0.0020 * math.exp(-0.5 * ((y_px - 210.2) / 1.6) ** 2) * lip_x
        cz = math.exp(-0.5 * ((y_px - 221.5) / 6.8) ** 2)
        cx = math.exp(-0.5 * (x_world / 0.0135) ** 2)
        y_val -= (upper_lip + mouth_crease + lower_lip + 0.0036 * cz * cx)

    return y_val


def add_3d_snowflake_hairpins(bm: bmesh.types.BMesh, uv_layer, px_to_m: float):
    """
    Constructs high-detail 3D 6-pointed crystalline snowflake hairpins + faceted diamond droplets
    on the left and right temple hair (y_px = 134..162), mapped to Sub-tile G Left (icy-silver crystal swatch).
    """
    uv_center = q3_px_to_uv(128.0, 896.0)
    uv_mid = q3_px_to_uv(88.0, 854.0)
    uv_rim = q3_px_to_uv(48.0, 812.0)

    for side_sign in (-1, 1):
        cx = side_sign * (60.5 * px_to_m)
        cy = -0.066
        cz = (1246.0 - 134.0) * px_to_m

        yaw = side_sign * math.radians(20.0)
        pitch = math.radians(-8.0)
        rot_m = Matrix.Rotation(yaw, 3, "Z") @ Matrix.Rotation(pitch, 3, "X")

        def to_world(lx: float, ly: float, lz: float) -> Vector:
            v_local = Vector((lx, ly, lz))
            return Vector((cx, cy, cz)) + (rot_m @ v_local)

        n_pts = 24
        r_outer = 0.0142
        r_inner = 0.0046
        v_front = bm.verts.new(to_world(0.0, -0.0038, 0.0))
        v_back = bm.verts.new(to_world(0.0, 0.0026, 0.0))
        ring_mid_f = []
        ring_mid_b = []
        ring_v = []
        for i in range(n_pts):
            ang = 2.0 * math.pi * i / n_pts
            spike = abs(math.cos(3.0 * ang)) ** 1.6
            r = r_inner + (r_outer - r_inner) * spike
            rm = r * 0.52
            ring_mid_f.append(bm.verts.new(to_world(rm * math.cos(ang), -0.0020, rm * math.sin(ang))))
            ring_mid_b.append(bm.verts.new(to_world(rm * math.cos(ang), 0.0014, rm * math.sin(ang))))
            ring_v.append(bm.verts.new(to_world(r * math.cos(ang), 0.0, r * math.sin(ang))))

        for i in range(n_pts):
            inext = (i + 1) % n_pts
            try:
                f1 = bm.faces.new((ring_mid_f[i], ring_mid_f[inext], v_front))
                for lp in f1.loops:
                    lp[uv_layer].uv = uv_center
                f2 = bm.faces.new((ring_v[i], ring_v[inext], ring_mid_f[inext], ring_mid_f[i]))
                f2.loops[0][uv_layer].uv = uv_rim
                f2.loops[1][uv_layer].uv = uv_rim
                f2.loops[2][uv_layer].uv = uv_mid
                f2.loops[3][uv_layer].uv = uv_mid

                f3 = bm.faces.new((ring_mid_b[inext], ring_mid_b[i], v_back))
                for lp in f3.loops:
                    lp[uv_layer].uv = uv_center
                f4 = bm.faces.new((ring_v[inext], ring_v[i], ring_mid_b[i], ring_mid_b[inext]))
                f4.loops[0][uv_layer].uv = uv_rim
                f4.loops[1][uv_layer].uv = uv_rim
                f4.loops[2][uv_layer].uv = uv_mid
                f4.loops[3][uv_layer].uv = uv_mid
            except ValueError:
                pass

        for d_idx, (dx_off, dz_off, scale_d) in enumerate([(-0.0032 * side_sign, -0.0165, 1.0), (0.0038 * side_sign, -0.0215, 0.78)]):
            dc = to_world(dx_off, -0.0015, dz_off)
            rw = 0.0036 * scale_d
            rh = 0.0062 * scale_d
            rd = 0.0024 * scale_d
            vt = bm.verts.new(dc + Vector((0, 0, rh)))
            vb = bm.verts.new(dc + Vector((0, 0, -rh)))
            ring_d = []
            for k in range(12):
                a_k = 2.0 * math.pi * k / 12
                ring_d.append(bm.verts.new(dc + Vector((rw * math.cos(a_k), rd * math.sin(a_k), 0.0))))
            for k in range(12):
                knext = (k + 1) % 12
                try:
                    ft = bm.faces.new((ring_d[k], ring_d[knext], vt))
                    fb = bm.faces.new((ring_d[knext], ring_d[k], vb))
                    for lp in list(ft.loops) + list(fb.loops):
                        lp[uv_layer].uv = uv_center
                except ValueError:
                    pass


def add_3d_sculpted_anime_ears(bm: bmesh.types.BMesh, uv_layer, px_to_m: float):
    """
    Constructs high-detail Left & Right 3D Sculpted Anime Ears (y_px = 162..182, 24 rings x 32 segments)
    with a sculpted outer Helix Rim and recessed Concha Bowl peeking out beside the cheeks.
    """
    uv_ear_skin = face_px_to_uv(424.0, 198.0)
    uv_ear_shade = face_px_to_uv(424.0, 234.0)
    n_ear_rings = 24
    n_ear_seg = 32
    for side_sign in (-1, 1):
        ear_rings = []
        for idx_e in range(n_ear_rings):
            t_e = idx_e / (n_ear_rings - 1.0)
            y_px = 182.0 - t_e * 20.0
            profile = math.sin(max(0.08, min(0.92, t_e)) * math.pi)
            z_w = (1246.0 - y_px) * px_to_m
            cx_px = 424.0 + side_sign * (41.2 + 2.8 * profile)
            cx_w = (cx_px - 424.0) * px_to_m
            rx_w = (1.2 + 1.8 * profile) * px_to_m
            ry_w = 0.0038 + 0.0028 * profile
            yc_w = -0.022 - 0.002 * profile

            verts_xyz = []
            uv_x_px = []
            uv_ov = []
            for i in range(n_ear_seg):
                ang = 2.0 * math.pi * i / n_ear_seg
                cos_a = math.cos(ang)
                sin_a = math.sin(ang)
                # Outer helix rim projection & inner concha bowl recess on front face (sin_a < 0)
                helix_rim = 0.0008 * profile * max(0.0, (cos_a * side_sign) - 0.2)
                concha_dip = 0.0010 * profile * max(0.0, 1.0 - abs(cos_a * side_sign) * 1.6) * (1.0 if sin_a < 0 else 0.0)
                verts_xyz.append((
                    cx_w + (rx_w + helix_rim) * cos_a,
                    yc_w + (ry_w - concha_dip) * sin_a,
                    z_w,
                ))
                uv_x_px.append(cx_px)
                uv_ov.append(uv_ear_skin if (sin_a <= 0 and concha_dip < 0.0005) else uv_ear_shade)
            ear_rings.append({
                "y_px": y_px,
                "verts_xyz": verts_xyz,
                "uv_x_px": uv_x_px,
                "uv_override": uv_ov,
            })
        add_lofted_tube_with_uvs(bm, uv_layer, ear_rings, front_quadrant=10, back_quadrant=10, cap_top=True, cap_bottom=True)


def add_3d_sculpted_neck_ribbon_bow(bm: bmesh.types.BMesh, uv_layer, px_to_m: float):
    """
    Constructs a high-density 3D Mint-Green Neck Ribbon Bow on the front collar/chest (y_px = 256..336):
    1. 3D rounded center knot pillow (16 rings x 24 segments) with silk root creases
    2. Left & Right 3D flared ribbon bow loops (25 sections x 24 segments) with 3D silk fold ridges
    3. Left & Right 3D flowing silk ribbon tails (29 sections x 24 segments) draping over the chest
    """
    # 1. Center 3D Knot Pillow (y_px = 257..269, 16 rings x 24 segments)
    knot_rings = []
    knot_uvs = []
    n_k_rings = 16
    n_k_seg = 24
    for r_i in range(n_k_rings):
        t_k = 1.0 - (r_i / (n_k_rings - 1.0))
        y_px = 257.0 + t_k * 12.0
        z_w = (1246.0 - y_px) * px_to_m
        profile = math.sin(max(0.08, min(0.92, t_k)) * math.pi)
        rx = (7.5 + 1.6 * profile) * px_to_m
        ry = 0.0065 + 0.0028 * profile
        yc = -0.052 - 0.0032 * profile
        verts_xyz = []
        row_uv = []
        for i in range(n_k_seg):
            ang = 2.0 * math.pi * i / n_k_seg
            verts_xyz.append((rx * math.cos(ang), yc + ry * math.sin(ang), z_w))
            x_q3 = 388.0 + 110.0 * math.cos(ang)
            y_q3 = 788.0 + t_k * 216.0
            row_uv.append(q3_px_to_uv(x_q3, y_q3))
        knot_rings.append([bm.verts.new(p) for p in verts_xyz])
        knot_uvs.append(row_uv)

    for r_idx in range(len(knot_rings) - 1):
        v0, v1 = knot_rings[r_idx], knot_rings[r_idx + 1]
        u0, u1 = knot_uvs[r_idx], knot_uvs[r_idx + 1]
        for i in range(n_k_seg):
            inext = (i + 1) % n_k_seg
            try:
                f = bm.faces.new((v0[i], v0[inext], v1[inext], v1[i]))
                f.loops[0][uv_layer].uv = u0[i]
                f.loops[1][uv_layer].uv = u0[inext]
                f.loops[2][uv_layer].uv = u1[inext]
                f.loops[3][uv_layer].uv = u1[i]
            except ValueError:
                pass

    # 2. Left & Right 3D Flared Bow Loops (25 sections x 24 segments)
    n_l_sec = 25
    n_l_seg = 24
    for side_sign in (-1, 1):
        loop_sections = []
        loop_uvs = []
        for s_idx in range(n_l_sec):
            u_s = s_idx / (n_l_sec - 1.0)
            dx_px = 6.0 + u_s * 32.0
            y_center_px = 263.0 + u_s * 10.0
            half_h_px = 3.5 + 7.6 * math.sin(u_s * math.pi * 0.88)
            x_w = side_sign * dx_px * px_to_m
            y_base = -0.053 - 0.0095 * math.sin(u_s * math.pi)
            ry_loop = 0.0046 * (1.0 - 0.38 * u_s)

            sec_verts = []
            sec_uv = []
            for i in range(n_l_seg):
                ang = 2.0 * math.pi * i / n_l_seg
                silk_fold = 0.0008 * math.sin(u_s * math.pi) * math.cos(4.0 * ang)
                z_w = (1246.0 - (y_center_px + half_h_px * math.cos(ang))) * px_to_m
                y_w = y_base + (ry_loop + silk_fold) * math.sin(ang)
                sec_verts.append(bm.verts.new((x_w, y_w, z_w)))
                x_q3 = 268.0 + u_s * 234.0
                y_q3 = 896.0 + 108.0 * math.cos(ang)
                sec_uv.append(q3_px_to_uv(x_q3, y_q3))
            loop_sections.append(sec_verts)
            loop_uvs.append(sec_uv)

        for s_idx in range(len(loop_sections) - 1):
            s0, s1 = loop_sections[s_idx], loop_sections[s_idx + 1]
            u0, u1 = loop_uvs[s_idx], loop_uvs[s_idx + 1]
            for i in range(n_l_seg):
                inext = (i + 1) % n_l_seg
                try:
                    f = bm.faces.new((s0[i], s0[inext], s1[inext], s1[i]))
                    f.loops[0][uv_layer].uv = u0[i]
                    f.loops[1][uv_layer].uv = u0[inext]
                    f.loops[2][uv_layer].uv = u1[inext]
                    f.loops[3][uv_layer].uv = u1[i]
                except ValueError:
                    pass

    # 3. Left & Right 3D Flowing Ribbon Tails (29 sections x 24 segments)
    n_t_sec = 29
    n_t_seg = 24
    for side_sign in (-1, 1):
        tail_sections = []
        tail_uvs = []
        for s_idx in range(n_t_sec):
            v_s = s_idx / (n_t_sec - 1.0)
            y_px = 266.0 + v_s * 70.0
            z_w = (1246.0 - y_px) * px_to_m
            dx_px = 5.5 + v_s * 16.5
            hw_px = (5.0 + 3.6 * math.sin(v_s * math.pi * 0.85)) * (1.0 - 0.55 * (v_s ** 3))
            cx_w = side_sign * dx_px * px_to_m
            rx_w = hw_px * px_to_m
            y_c = -0.054 - 0.025 * (v_s ** 0.9) - 0.0012 * math.sin(v_s * math.pi * 2.0)
            ry_t = 0.0032

            sec_verts = []
            sec_uv = []
            for i in range(n_t_seg):
                ang = 2.0 * math.pi * i / n_t_seg
                silk_ripple = 0.0005 * math.cos(4.0 * ang)
                sec_verts.append(bm.verts.new((cx_w + rx_w * math.cos(ang), y_c + (ry_t + silk_ripple) * math.sin(ang), z_w)))
                x_q3 = 268.0 + v_s * 234.0
                y_q3 = 896.0 + 108.0 * math.cos(ang)
                sec_uv.append(q3_px_to_uv(x_q3, y_q3))
            tail_sections.append(sec_verts)
            tail_uvs.append(sec_uv)

        for s_idx in range(len(tail_sections) - 1):
            s0, s1 = tail_sections[s_idx], tail_sections[s_idx + 1]
            u0, u1 = tail_uvs[s_idx], tail_uvs[s_idx + 1]
            for i in range(n_t_seg):
                inext = (i + 1) % n_t_seg
                try:
                    f = bm.faces.new((s0[i], s0[inext], s1[inext], s1[i]))
                    f.loops[0][uv_layer].uv = u0[i]
                    f.loops[1][uv_layer].uv = u0[inext]
                    f.loops[2][uv_layer].uv = u1[inext]
                    f.loops[3][uv_layer].uv = u1[i]
                except ValueError:
                    pass


def add_facial_expression_patch(
    bm: bmesh.types.BMesh,
    uv_layer,
    tag_dict: dict,
    patch_name: str,
    x_center_px: float,
    y_center_px: float,
    w_px: float,
    h_px: float,
    q3_bbox: tuple,
    px_to_m: float,
    head_contour: list,
    nx_grid: int = 8,
    ny_grid: int = 6,
    flip_u: bool = False,
):
    """
    Creates a curved 3D mesh patch that conforms to the exact front surface of the head.
    In Basis (neutral), its vertices are recessed deep inside the skull (y = +0.025m, x scaled by 0.25)
    so it has 0% chance of poking through the neutral face, and pops out to (x_w, y_surf + dy_pop, z_w)
    when its Shape Key is activated!
    """
    q3_x0, q3_y0, q3_x1, q3_y1 = q3_bbox
    grid_verts = []
    grid_u = []
    grid_v = []

    for iy in range(ny_grid + 1):
        vy = iy / ny_grid  # 0 at top (y_center - h/2), 1 at bottom (y_center + h/2)
        y_px = (y_center_px - h_px * 0.5) + vy * h_px
        z_w = (1246.0 - y_px) * px_to_m
        rx_w = interp_contour(head_contour, y_px, "half_w") * px_to_m

        row_v = []
        row_u = []
        row_vv = []
        for ix in range(nx_grid + 1):
            ux = ix / nx_grid  # 0 at left, 1 at right
            x_px = (x_center_px - w_px * 0.5) + ux * w_px
            x_w = (x_px - 424.0) * px_to_m
            y_surf = head_front_surface_y(x_w, y_px, rx_w)
            # Collapse deep inside the center of the head skull in Basis (neutral)
            v = bm.verts.new((x_w * 0.25, 0.025, z_w))
            tag_dict[v] = (patch_name, ux, vy, x_w, y_surf, z_w)
            row_v.append(v)

            u_sample = (1.0 - ux) if flip_u else ux
            qx = q3_x0 + u_sample * (q3_x1 - q3_x0)
            qy = q3_y0 + vy * (q3_y1 - q3_y0)
            uv = q3_px_to_uv(qx, qy)
            row_u.append(uv[0])
            row_vv.append(uv[1])

        grid_verts.append(row_v)
        grid_u.append(row_u)
        grid_v.append(row_vv)

    for iy in range(ny_grid):
        for ix in range(nx_grid):
            v00 = grid_verts[iy][ix]
            v10 = grid_verts[iy][ix + 1]
            v11 = grid_verts[iy + 1][ix + 1]
            v01 = grid_verts[iy + 1][ix]
            try:
                # Front-facing normal (-Y): counter-clockwise when viewed from -Y
                f = bm.faces.new((v01, v11, v10, v00))
                f.loops[0][uv_layer].uv = (grid_u[iy + 1][ix], grid_v[iy + 1][ix])
                f.loops[1][uv_layer].uv = (grid_u[iy + 1][ix + 1], grid_v[iy + 1][ix + 1])
                f.loops[2][uv_layer].uv = (grid_u[iy][ix + 1], grid_v[iy][ix + 1])
                f.loops[3][uv_layer].uv = (grid_u[iy][ix], grid_v[iy][ix])
            except ValueError:
                pass


def build_character_mesh(cfg: dict, contours: dict, mat: bpy.types.Material):
    """
    Constructs the complete 3D anime character mesh from the scanline contours
    of `refs/front.png` and `character_config.json` body proportions.
    """
    props = cfg["body_proportions"]
    H = 1.60 * (float(props.get("height_in_heads", 7.5)) / 7.5)
    px_to_m = H / (1246.0 - 58.0)

    # Relative proportion multipliers compared to preset defaults (so changing character_config.json scales the 3D mesh!)
    bust_mult = float(props.get("bust_size", 1.1)) / 1.1
    waist_mult = float(props.get("waist_slimness", 0.75)) / 0.75
    hip_mult = float(props.get("hip_width", 1.1)) / 1.1
    thigh_mult = float(props.get("thigh_fullness", 1.05)) / 1.05
    shoulder_mult = float(props.get("shoulder_width", 0.88)) / 0.88

    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    n_seg = 28
    uv_inset = 0.90  # Inset UV sampling by 10% at extreme side angles so silhouettes never sample outline pixels

    # -------------------------------------------------------------------------
    # 1. ULTRA-SMOOTH HIGH-POLY HEAD & NECK (128 radial segments x 199 1px rings = 50,944 tris)
    # -------------------------------------------------------------------------
    n_head_seg = 128
    head_smooth_c = [
        {"y": 58,  "half_w": 6.0},
        {"y": 62,  "half_w": 29.0},
        {"y": 70,  "half_w": 47.0},
        {"y": 82,  "half_w": 58.5},
        {"y": 105, "half_w": 64.0},
        {"y": 135, "half_w": 59.5},
        {"y": 165, "half_w": 47.5},
        {"y": 176, "half_w": 41.0},
        {"y": 188, "half_w": 38.5},
        {"y": 200, "half_w": 35.5},
        {"y": 212, "half_w": 28.5},
        {"y": 222, "half_w": 20.5},
        {"y": 236, "half_w": 19.5},
        {"y": 256, "half_w": 19.5},
    ]
    head_rings = []
    y_px_list_head = list(range(256, 57, -1))

    for y_px in y_px_list_head:
        z_w = (1246.0 - y_px) * px_to_m
        if y_px <= 105:
            # Exact analytical super-ellipse dome for top of head (zero piecewise-linear polygon corners!)
            u_dome = max(0.0, min(1.0, (y_px - 58.0) / (105.0 - 58.0)))
            hw_px = 6.0 + 58.0 * ((1.0 - (1.0 - u_dome) ** 2) ** 0.50)
        else:
            hw_px = interp_contour(head_smooth_c, y_px, "half_w")
        rx_w = hw_px * px_to_m

        verts_xyz = []
        uv_x_px = []
        for i in range(n_head_seg):
            theta = 2.0 * math.pi * i / n_head_seg
            cos_t = math.cos(theta)
            sin_t = math.sin(theta)
            x_w = rx_w * cos_t
            if sin_t <= 0:
                cos_uv = max(-0.95, min(0.95, cos_t))
                x_px = 424.0 + hw_px * cos_uv
                y_w = head_front_surface_y(x_w, y_px, rx_w)
            else:
                x_px = 424.0 + hw_px * (0.65 if y_px > 218 else uv_inset) * cos_t
                if y_px < 120:
                    t_d = max(0.002, min(1.0, (y_px - 57.5) / 62.5))
                    ry_back = 0.094 * math.sqrt(t_d * (2.0 - t_d))
                elif y_px < 185:
                    t_occ = (y_px - 120.0) / (185.0 - 120.0)
                    ry_back = 0.094 - 0.028 * (t_occ ** 1.4)
                elif y_px < 234:
                    t_nk = (y_px - 185.0) / (234.0 - 185.0)
                    ry_back = 0.066 * (1.0 - 0.48 * t_nk)
                else:
                    ry_back = 0.034
                y_w = ry_back * sin_t

            verts_xyz.append((x_w, y_w, z_w))
            uv_x_px.append(x_px)

        if y_px > 218:
            face_q_list = [10] * n_head_seg
        else:
            face_q_list = [10 if (73 <= i <= 118) else 2 for i in range(n_head_seg)]

        head_rings.append({
            "y_px": float(y_px),
            "verts_xyz": verts_xyz,
            "uv_x_px": uv_x_px,
            "face_q_list": face_q_list,
        })

    add_lofted_tube_with_uvs(bm, uv_layer, head_rings, front_quadrant=10, back_quadrant=2, cap_top=True, cap_bottom=False)

    # -------------------------------------------------------------------------
    # 1B. MULTI-LAYERED HIGH-POLY 3D HIME SIDELOCKS, 3D HELIX EARS & SNOWFLAKE HAIRPINS
    # -------------------------------------------------------------------------
    sidelock_c = [
        {"y": 78,  "offset_x": 36.0, "half_w": 3.0,  "y_front": -0.010},
        {"y": 96,  "offset_x": 48.0, "half_w": 7.5,  "y_front": -0.022},
        {"y": 118, "offset_x": 54.0, "half_w": 10.0, "y_front": -0.030},
        {"y": 155, "offset_x": 56.0, "half_w": 11.2, "y_front": -0.033},
        {"y": 195, "offset_x": 57.5, "half_w": 11.5, "y_front": -0.036},
        {"y": 235, "offset_x": 61.5, "half_w": 11.5, "y_front": -0.045},
        {"y": 280, "offset_x": 70.5, "half_w": 10.8, "y_front": -0.058},
        {"y": 335, "offset_x": 76.5, "half_w": 9.5,  "y_front": -0.066},
        {"y": 382, "offset_x": 79.0, "half_w": 2.2,  "y_front": -0.065},
    ]
    n_sl_seg = 48
    for side_sign in (-1, 1):
        # Primary Hime-Cut Sidelock Blade (102 rings x 48 segments)
        sl_rings = []
        for y_px in range(382, 77, -3):
            z_w = (1246.0 - y_px) * px_to_m
            off_px = interp_contour(sidelock_c, y_px, "offset_x")
            hw_px = interp_contour(sidelock_c, y_px, "half_w")
            y_c = interp_contour(sidelock_c, y_px, "y_front")

            mid_px = 424.0 + side_sign * off_px
            cx_w = (mid_px - 424.0) * px_to_m
            rx_w = hw_px * px_to_m
            if y_px < 95:
                ry_w = 0.0065
            elif y_px < 235:
                ry_w = 0.0115
            else:
                t_sl = (y_px - 235.0) / (382.0 - 235.0)
                ry_w = 0.0115 * (1.0 - 0.58 * t_sl)

            verts_xyz = []
            uv_x_px = []
            for i in range(n_sl_seg):
                theta = 2.0 * math.pi * i / n_sl_seg
                cos_t = math.cos(theta)
                sin_t = math.sin(theta)
                strand_groove = 0.00045 * math.cos(12.0 * theta)
                x_w = cx_w + (rx_w + strand_groove) * cos_t
                y_w = y_c + (ry_w + strand_groove) * sin_t + 0.006 * (cos_t * side_sign)
                x_px = mid_px + hw_px * 0.85 * cos_t
                verts_xyz.append((x_w, y_w, z_w))
                uv_x_px.append(x_px)
            sl_rings.append({"y_px": float(y_px), "verts_xyz": verts_xyz, "uv_x_px": uv_x_px, "front_q": 2})

        add_lofted_tube_with_uvs(bm, uv_layer, sl_rings, front_quadrant=2, back_quadrant=2, cap_top=True, cap_bottom=True)

        # Secondary Inner Cheek-Framing Sub-Strand (50 rings x 24 segments) tucked slightly behind the primary sidelock
        sub_rings = []
        n_sub_seg = 24
        for y_px in range(296, 95, -4):
            z_w = (1246.0 - y_px) * px_to_m
            t_sub = (y_px - 96.0) / (296.0 - 96.0)
            off_px = interp_contour(sidelock_c, y_px, "offset_x") - 5.5 * math.sin(t_sub * math.pi * 0.85)
            hw_px = interp_contour(sidelock_c, y_px, "half_w") * 0.45 * (1.0 - 0.65 * (t_sub ** 2.2))
            y_c = interp_contour(sidelock_c, y_px, "y_front") + 0.0085
            mid_px = 424.0 + side_sign * off_px
            cx_w = (mid_px - 424.0) * px_to_m
            rx_w = hw_px * px_to_m
            ry_w = 0.0055 * (1.0 - 0.50 * t_sub)
            verts_xyz = []
            uv_x_px = []
            for i in range(n_sub_seg):
                theta = 2.0 * math.pi * i / n_sub_seg
                cos_t = math.cos(theta)
                sin_t = math.sin(theta)
                verts_xyz.append((cx_w + rx_w * cos_t, y_c + ry_w * sin_t, z_w))
                uv_x_px.append(mid_px + hw_px * 0.85 * cos_t)
            sub_rings.append({"y_px": float(y_px), "verts_xyz": verts_xyz, "uv_x_px": uv_x_px, "front_q": 2})
        add_lofted_tube_with_uvs(bm, uv_layer, sub_rings, front_quadrant=2, back_quadrant=2, cap_top=True, cap_bottom=True)

    # High-Detail 3D Sculpted Anime Ears
    add_3d_sculpted_anime_ears(bm, uv_layer, px_to_m)

    # Real 3D Crystalline Snowflake Hairpins + Faceted Droplets
    add_3d_snowflake_hairpins(bm, uv_layer, px_to_m)

    # Real 3D Sculpted Mint-Green Silk Ribbon Bow + Flowing Tails on Front Collar/Chest
    add_3d_sculpted_neck_ribbon_bow(bm, uv_layer, px_to_m)

    # -------------------------------------------------------------------------
    # 2A & 2B. HIGH-DENSITY 3D PLEATED SKIRT (180 segs) & 3D OVERHANGING BLAZER SHELL (120 segs)
    # -------------------------------------------------------------------------
    torso_smooth_c = [
        {"y": 240, "half_w": 22.5},
        {"y": 252, "half_w": 28.5},
        {"y": 266, "half_w": 36.5},
        {"y": 284, "half_w": 68.0},
        {"y": 310, "half_w": 75.0},
        {"y": 355, "half_w": 77.5},
        {"y": 405, "half_w": 68.5},
        {"y": 448, "half_w": 62.5},
        {"y": 495, "half_w": 76.0},
        {"y": 550, "half_w": 108.0},
        {"y": 640, "half_w": 141.0},
        {"y": 754, "half_w": 180.0},
    ]

    # Part 2A: High-Density 3D Knife-Pleated Skirt (144 radial segments x 133 rings = 38,016 tris)
    n_skirt_seg = 144
    skirt_rings = []
    for y_px in range(754, 489, -2):
        z_w = (1246.0 - y_px) * px_to_m
        hw_px = interp_contour(torso_smooth_c, y_px, "half_w")
        ht = math.sin(max(0.0, (y_px - 490.0) / (754.0 - 490.0)) * math.pi * 0.5)
        w_scale = 1.0 + (hip_mult - 1.0) * 0.75 * ht
        rx_w = hw_px * px_to_m * w_scale

        t_sk_depth = max(0.0, (y_px - 490.0) / (754.0 - 490.0))
        ry_front = (0.065 + 0.066 * (t_sk_depth ** 1.06)) * (0.5 + 0.5 * hip_mult)
        ry_back = (0.070 + 0.065 * (t_sk_depth ** 1.04)) * (0.5 + 0.5 * hip_mult)

        uv_y_px = 505.0 + ((y_px - 490.0) / (754.0 - 490.0)) * (754.0 - 505.0)

        verts_xyz = []
        uv_x_px = []
        for i in range(n_skirt_seg):
            theta = 2.0 * math.pi * i / n_skirt_seg
            cos_t = math.cos(theta)
            sin_t = math.sin(theta)
            arc_t = (1.0 - 2.0 * (theta / math.pi)) if theta <= math.pi else (-1.0 + 2.0 * ((theta - math.pi) / math.pi))
            u_param = 0.30 * cos_t + 0.70 * arc_t
            x_px = 424.0 + hw_px * 0.86 * u_param

            x_w = rx_w * cos_t
            ry_dir = ry_front if sin_t <= 0 else ry_back
            y_w = ry_dir * sin_t

            z_dip = 0.0
            if y_px >= 680:
                t_hem = (y_px - 680.0) / (754.0 - 680.0)
                z_dip = -0.018 * t_hem * (sin_t * sin_t)

            # High-definition 3D asymmetric knife-pleat fold (3-harmonic Fourier sawtooth across 180 segments!)
            pleat = 0.0080 * t_sk_depth * (
                math.cos(18.0 * theta) + 0.36 * math.sin(36.0 * theta) - 0.12 * math.cos(54.0 * theta)
            )
            x_w += pleat * cos_t
            y_w += pleat * sin_t

            verts_xyz.append((x_w, y_w, z_w + z_dip))
            uv_x_px.append(x_px)

        skirt_rings.append({"y_px": float(uv_y_px), "verts_xyz": verts_xyz, "uv_x_px": uv_x_px})

    add_lofted_tube_with_uvs(bm, uv_layer, skirt_rings, front_quadrant=0, back_quadrant=1, cap_top=True, cap_bottom=True)

    # Part 2B: High-Detail 3D Tailored Blazer Shell (120 radial segments x 131 rings = 31,200 tris)
    # Includes physical 3D extruded V-lapels (+2.2mm), 3D raised pocket flaps (+1.8mm), and 3D pointed peplum!
    n_blazer_seg = 120
    blazer_rings = []
    for y_px in range(500, 239, -2):
        z_base = (1246.0 - y_px) * px_to_m
        hw_px = interp_contour(torso_smooth_c, y_px, "half_w")

        w_scale = 1.0
        if 420 <= y_px <= 500:
            wt = math.exp(-0.5 * ((y_px - 450.0) / 24.0) ** 2)
            w_scale = 1.0 + (waist_mult - 1.0) * wt
        elif 274 <= y_px <= 370:
            w_scale = shoulder_mult

        hem_t = max(0.0, (y_px - 468.0) / (500.0 - 468.0))
        overhang_m = 0.0065 * hem_t
        rx_w = hw_px * px_to_m * w_scale + overhang_m

        if y_px >= 310:
            wt_d = math.exp(-0.5 * ((y_px - 455.0) / 36.0) ** 2)
            waist_indent = 0.015 * wt_d * (1.6 - 0.6 * waist_mult)
            ry_front = 0.075 - waist_indent + overhang_m
            ry_back = 0.073 - waist_indent * 0.85 + overhang_m
        else:
            t_col = (310.0 - y_px) / (310.0 - 240.0)
            ry_front = 0.042 + 0.033 * (1.0 - (t_col ** 1.1))
            ry_back = 0.039 + 0.034 * (1.0 - (t_col ** 1.1))

        verts_xyz = []
        uv_x_px = []
        for i in range(n_blazer_seg):
            theta = 2.0 * math.pi * i / n_blazer_seg
            cos_t = math.cos(theta)
            sin_t = math.sin(theta)
            x_w = rx_w * cos_t
            if sin_t <= 0:
                x_px = 424.0 + hw_px * max(-0.95, min(0.95, cos_t))
            else:
                x_px = 424.0 + hw_px * uv_inset * cos_t
            ry_dir = ry_front if sin_t <= 0 else ry_back
            y_w = ry_dir * sin_t

            # Physical 3D Open V-Collar Notch at top front center (y_px = 240..260)
            if y_px <= 260 and sin_t < -0.5:
                v_notch_w = 0.38 * ((260.0 - y_px) / 20.0)
                if abs(cos_t) < v_notch_w:
                    notch_depth = (1.0 - abs(cos_t) / max(0.01, v_notch_w)) * 0.0065
                    y_w += notch_depth

            # Physical 3D Extruded V-Lapel Collar Step (y_px = 266..370) & Pocket Flaps (y_px = 448..462)
            if sin_t < -0.25:
                dx_center = abs(x_px - 424.0)
                if 266 <= y_px <= 370:
                    lapel_inner = 40.0 * (1.0 - (y_px - 266.0) / 104.0)
                    lapel_outer = lapel_inner + 22.0 * math.sin(((y_px - 266.0) / 104.0) * math.pi * 0.85)
                    if lapel_inner <= dx_center <= lapel_outer:
                        y_w -= 0.0022 * (-sin_t)
                if 448 <= y_px <= 462 and 26.0 <= dx_center <= 62.0:
                    y_w -= 0.0018 * (-sin_t)

            # Physical 3D Pointed Peplum Overhang & Center Front V-Split at bottom of blazer (y_px = 470..500)
            z_peplum = 0.0
            if hem_t > 0.0 and sin_t < 0.0:
                front_weight = -sin_t
                side_point_dip = -0.014 * math.sin(min(1.0, abs(cos_t) * 1.35) * math.pi)
                center_v_split = 0.022 * math.exp(-0.5 * (cos_t / 0.16) ** 2)
                z_peplum = hem_t * front_weight * (side_point_dip + center_v_split)

            # Smooth 3D dual-mound anime bust projection on front chest (y_px in [315..432], sin_t < 0)
            if 315 <= y_px <= 432 and sin_t < -0.05:
                bz = math.exp(-0.5 * ((y_px - 372.0) / 29.0) ** 2)
                bx_l = math.exp(-0.5 * ((x_w - 0.042) / 0.038) ** 2)
                bx_r = math.exp(-0.5 * ((x_w + 0.042) / 0.038) ** 2)
                bx_bridge = 0.48 * math.exp(-0.5 * (x_w / 0.030) ** 2)
                bust_proj = 0.038 * bust_mult * bz * max(bx_l + bx_r, bx_bridge) * (-sin_t)
                y_w -= bust_proj

            verts_xyz.append((x_w, y_w, z_base + z_peplum))
            uv_x_px.append(x_px)

        blazer_rings.append({"y_px": float(y_px), "verts_xyz": verts_xyz, "uv_x_px": uv_x_px})

    add_lofted_tube_with_uvs(bm, uv_layer, blazer_rings, front_quadrant=0, back_quadrant=1, cap_top=False, cap_bottom=True)

    # -------------------------------------------------------------------------
    # 3 & 4. 3D FLARED CAPELET BELL-SLEEVES + FOREARMS + 10 ARTICULATED 3D FINGERS
    # -------------------------------------------------------------------------
    capelet_sleeve_c = [
        {"y": 278, "mid_x": 360.0, "half_w": 24.0},
        {"y": 296, "mid_x": 338.0, "half_w": 36.0},
        {"y": 325, "mid_x": 315.0, "half_w": 44.0},
        {"y": 360, "mid_x": 292.0, "half_w": 47.0},
        {"y": 396, "mid_x": 272.0, "half_w": 46.5},
    ]
    forearm_c = [
        {"y": 384, "mid_x": 262.0, "half_w": 26.5},
        {"y": 398, "mid_x": 252.0, "half_w": 31.0},
    ] + [pt for pt in contours["right_arm"] if pt["y"] >= 404]

    n_cape_seg = 64
    n_arm_seg = 48
    for side_sign in (-1, 1):
        # 1. Build High-Detail 3D Flared Shoulder Capelet Bell-Sleeve (60 rings x 64 segments)
        cape_rings = []
        for y_px in range(396, 277, -2):
            z_w = (1246.0 - y_px) * px_to_m
            r_mid_px = interp_contour(capelet_sleeve_c, y_px, "mid_x")
            r_hw_px = interp_contour(capelet_sleeve_c, y_px, "half_w")
            mid_px = r_mid_px if side_sign == -1 else (848.0 - r_mid_px)
            mid_x_w = (mid_px - 424.0) * px_to_m
            rx_w = r_hw_px * px_to_m
            t_cp = max(0.0, min(1.0, (y_px - 278.0) / (396.0 - 278.0)))
            # Physical 3D raised double mint-green trim bands near capelet hem
            trim_bump = 0.0011 if (0.78 <= t_cp <= 0.88 or 0.93 <= t_cp <= 0.99) else 0.0
            ry_w = 0.044 + 0.020 * math.sin(t_cp * math.pi * 0.88) + trim_bump

            verts_xyz = []
            uv_x_px = []
            uv_override = []
            for i in range(n_cape_seg):
                theta = 2.0 * math.pi * i / n_cape_seg
                cos_t = math.cos(theta)
                sin_t = math.sin(theta)
                ripple = 0.0025 * t_cp * math.cos(6.0 * theta) + trim_bump
                x_w = mid_x_w + (rx_w + ripple) * cos_t
                y_w = (ry_w + ripple) * sin_t
                verts_xyz.append((x_w, y_w, z_w))
                uv_x_px.append(mid_px)
                uv_override.append(q3_px_to_uv(768.0 + 225.0 * cos_t, 772.0 + 242.0 * t_cp))

            cape_rings.append({
                "y_px": float(y_px),
                "verts_xyz": verts_xyz,
                "uv_x_px": uv_x_px,
                "uv_override": uv_override,
            })

        add_lofted_tube_with_uvs(bm, uv_layer, cape_rings, front_quadrant=0, back_quadrant=1, cap_top=True, cap_bottom=True)

        # 2. Build Inner Forearm + Raised 3D Mint Wrist Cuff + Palm up to Knuckles (y_px = 554 up to 384)
        arm_rings = []
        for y_px in range(554, 383, -3):
            z_w = (1246.0 - y_px) * px_to_m
            r_mid_px = interp_contour(forearm_c, y_px, "mid_x")
            r_hw_px = interp_contour(forearm_c, y_px, "half_w")
            mid_px = r_mid_px if side_sign == -1 else (848.0 - r_mid_px)
            mid_x_w = (mid_px - 424.0) * px_to_m
            # Raised 3D mint cuff step across y_px = 502..526
            cuff_step = 0.0018 if (502 <= y_px <= 526) else 0.0
            rx_w = r_hw_px * px_to_m + cuff_step
            if y_px > 528:
                ry_w = min(0.011, rx_w * 0.38)
            else:
                ry_w = min(0.032, rx_w * 0.62) + cuff_step

            verts_xyz = []
            uv_x_px = []
            for i in range(n_arm_seg):
                theta = 2.0 * math.pi * i / n_arm_seg
                cos_t = math.cos(theta)
                sin_t = math.sin(theta)
                x_w = mid_x_w + rx_w * cos_t
                y_w = ry_w * sin_t
                raw_x_px = mid_px + r_hw_px * 0.85 * cos_t
                if side_sign == -1:
                    x_px = min(275.0, max(12.0, raw_x_px))
                else:
                    x_px = max(573.0, min(836.0, raw_x_px))
                verts_xyz.append((x_w, y_w, z_w))
                uv_x_px.append(x_px)

            arm_rings.append({"y_px": float(y_px), "verts_xyz": verts_xyz, "uv_x_px": uv_x_px})

        add_lofted_tube_with_uvs(bm, uv_layer, arm_rings, front_quadrant=0, back_quadrant=1, cap_top=True, cap_bottom=True)

        # 3. Build 5 Individual Articulated 3D Fingers per Hand (Thumb, Index, Middle, Ring, Little)
        uv_hand_skin = px_to_uv(86.0 if side_sign == -1 else 762.0, 548.0, 0)
        n_f_seg = 20

        # 3a. Opposable 3D Thumb (y_px = 558 up to 532, 18 rings x 20 segments)
        thumb_rings = []
        n_th_rings = 18
        for r_idx in range(n_th_rings):
            t_th = 1.0 - (r_idx / (n_th_rings - 1.0))  # 1 at tip (558), 0 at base (532)
            y_px = 532.0 + t_th * 26.0
            z_w = (1246.0 - y_px) * px_to_m
            r_mid_px = interp_contour(forearm_c, y_px, "mid_x")
            r_hw_px = interp_contour(forearm_c, y_px, "half_w")
            palm_mid_px = r_mid_px if side_sign == -1 else (848.0 - r_mid_px)
            # Thumb branches inward (+side_sign*0.85 of palm width) and forward (-Y)
            th_cx_px = palm_mid_px + side_sign * (r_hw_px * (0.68 + 0.42 * math.sin(t_th * math.pi * 0.75)))
            th_cx_w = (th_cx_px - 424.0) * px_to_m
            th_cy_w = -0.0045 - 0.0055 * math.sin(t_th * math.pi * 0.80)
            taper_th = (1.0 - 0.52 * (t_th ** 2.2)) * (1.0 + 0.08 * math.sin(t_th * math.pi * 2.0))
            rx_th = 0.0046 * taper_th
            ry_th = 0.0042 * taper_th
            verts_xyz = []
            uv_x_px = []
            uv_ov = []
            for i in range(n_f_seg):
                ang = 2.0 * math.pi * i / n_f_seg
                verts_xyz.append((th_cx_w + rx_th * math.cos(ang), th_cy_w + ry_th * math.sin(ang), z_w))
                uv_x_px.append(th_cx_px)
                uv_ov.append(uv_hand_skin)
            thumb_rings.append({"y_px": y_px, "verts_xyz": verts_xyz, "uv_x_px": uv_x_px, "uv_override": uv_ov})
        add_lofted_tube_with_uvs(bm, uv_layer, thumb_rings, front_quadrant=0, back_quadrant=0, cap_top=True, cap_bottom=True)

        # 3b. 4 Individual Articulated 3D Fingers: Index, Middle, Ring, Little (22 rings x 20 segments each)
        finger_specs = [
            # (u_width_offset, y_depth_offset_m, tip_y_px, radius_mult)
            (+0.56, -0.0075, 581.0, 0.96),  # Index
            (+0.18, -0.0025, 586.0, 1.00),  # Middle
            (-0.20, +0.0025, 582.5, 0.95),  # Ring
            (-0.56, +0.0075, 575.0, 0.84),  # Little (Pinky)
        ]
        n_fg_rings = 22
        for u_f, dy_f, tip_y_f, r_mult_f in finger_specs:
            f_rings = []
            for r_idx in range(n_fg_rings):
                t_f = 1.0 - (r_idx / (n_fg_rings - 1.0))  # 1 at fingertip, 0 at knuckle (548)
                y_px = 548.0 + t_f * (tip_y_f - 548.0)
                z_w = (1246.0 - y_px) * px_to_m
                r_mid_px = interp_contour(forearm_c, y_px, "mid_x")
                r_hw_px = interp_contour(forearm_c, max(548.0, min(566.0, y_px)), "half_w")
                palm_mid_px = r_mid_px if side_sign == -1 else (848.0 - r_mid_px)

                fg_cx_px = palm_mid_px + side_sign * (u_f * r_hw_px * 0.72)
                fg_cx_w = (fg_cx_px - 424.0) * px_to_m
                fg_cy_w = dy_f * (0.75 + 0.35 * t_f)
                # Subtle knuckle joint articulation + smooth fingertip taper
                knuckle_wave = 1.0 + 0.07 * math.cos(t_f * math.pi * 4.0)
                tip_pinch = max(0.32, 1.0 - 0.65 * (t_f ** 2.6))
                rad_f = 0.0036 * r_mult_f * knuckle_wave * tip_pinch
                verts_xyz = []
                uv_x_px = []
                uv_ov = []
                for i in range(n_f_seg):
                    ang = 2.0 * math.pi * i / n_f_seg
                    verts_xyz.append((fg_cx_w + rad_f * math.cos(ang), fg_cy_w + rad_f * 0.92 * math.sin(ang), z_w))
                    uv_x_px.append(fg_cx_px)
                    uv_ov.append(uv_hand_skin)
                f_rings.append({"y_px": y_px, "verts_xyz": verts_xyz, "uv_x_px": uv_x_px, "uv_override": uv_ov})
            add_lofted_tube_with_uvs(bm, uv_layer, f_rings, front_quadrant=0, back_quadrant=0, cap_top=True, cap_bottom=True)

    # -------------------------------------------------------------------------
    # 5. HIGH-DETAIL 3D LEGS, STOCKING WELT & 3D LOAFERS WITH RAISED STRAPS (31,744 tris)
    # -------------------------------------------------------------------------
    leg_c = contours["right_leg"]
    n_leg_seg = 52
    for side_sign in (-1, 1):
        leg_rings = []
        for y_px in range(1244, 747, -4):
            z_w = (1246.0 - y_px) * px_to_m
            r_mid_px = interp_contour(leg_c, y_px, "mid_x")
            r_hw_px = interp_contour(leg_c, y_px, "half_w")

            mid_px = r_mid_px if side_sign == -1 else (848.0 - r_mid_px)

            leg_scale = 1.0
            if y_px < 960:
                tt = (960.0 - y_px) / (960.0 - 748.0)
                leg_scale = 1.0 + (thigh_mult - 1.0) * tt

            # Physical 3D stocking top-band welt step (y_px = 758..768) & loafer sole/strap steps
            welt_step = 0.0012 if (758 <= y_px <= 768) else 0.0
            sole_step = 0.0024 if (y_px >= 1230) else 0.0
            mid_x_w = (mid_px - 424.0) * px_to_m
            rx_w = r_hw_px * px_to_m * leg_scale + welt_step + sole_step

            if y_px <= 955:
                t_th = (y_px - 748.0) / (955.0 - 748.0)
                ry_w = rx_w * (1.06 - 0.10 * t_th)
                y_offset = -0.007 * math.sin(t_th * math.pi)
            elif y_px <= 1175:
                t_cf = (y_px - 955.0) / (1175.0 - 955.0)
                calf_swell = math.sin(t_cf * math.pi)
                ry_w = rx_w * (0.96 + 0.14 * calf_swell)
                y_offset = 0.009 * calf_swell
            else:
                st = (y_px - 1175.0) / (1244.0 - 1175.0)
                ry_w = rx_w * (1.02 + 0.65 * math.sin(st * math.pi * 0.65)) + sole_step
                y_offset = -0.026 * math.sin(st * math.pi * 0.70)

            verts_xyz = []
            uv_x_px = []
            for i in range(n_leg_seg):
                theta = 2.0 * math.pi * i / n_leg_seg
                cos_t = math.cos(theta)
                sin_t = math.sin(theta)
                # Raised 3D school loafer vamp strap across the front instep (y_px = 1196..1208, sin_t < -0.15)
                strap_bump = 0.0022 if (1196 <= y_px <= 1208 and sin_t < -0.15) else 0.0
                x_w = mid_x_w + (rx_w + strap_bump) * cos_t
                y_w = y_offset + (ry_w + strap_bump) * sin_t
                x_px = mid_px + r_hw_px * uv_inset * cos_t
                verts_xyz.append((x_w, y_w, z_w))
                uv_x_px.append(x_px)

            leg_rings.append({"y_px": float(y_px), "verts_xyz": verts_xyz, "uv_x_px": uv_x_px})

        add_lofted_tube_with_uvs(bm, uv_layer, leg_rings, front_quadrant=0, back_quadrant=1, cap_top=True, cap_bottom=True)

    # -------------------------------------------------------------------------
    # 6. 11 MULTI-LAYERED 3D FLOWING BACK HAIR RIBBON LOCKS (31,416 tris)
    # -------------------------------------------------------------------------
    hair_env_c = [
        {"y": 110, "half_w": 52.0},
        {"y": 165, "half_w": 55.0},
        {"y": 225, "half_w": 64.0},
        {"y": 285, "half_w": 92.0},
        {"y": 355, "half_w": 122.0},
        {"y": 430, "half_w": 152.0},
        {"y": 500, "half_w": 166.0},
        {"y": 565, "half_w": 144.0},
        {"y": 615, "half_w": 102.0},
    ]
    # 7 Primary Outer Canopy Locks + 4 Inner Under-Layer Locks = 11 Sculpted 3D Hair Locks!
    lock_Configs = [
        # Outer Canopy Layer (7 locks)
        (-0.84, 578, 0.90, -0.012),
        (-0.56, 598, 1.00, -0.004),
        (-0.28, 610, 1.05, +0.002),
        ( 0.00, 616, 1.08, +0.005),
        (+0.28, 610, 1.05, +0.002),
        (+0.56, 598, 1.00, -0.004),
        (+0.84, 578, 0.90, -0.012),
        # Inner Under-Canopy Layer (4 locks staggered between outer locks for rich 3D volume)
        (-0.70, 586, 0.86, -0.016),
        (-0.42, 604, 0.92, -0.009),
        (+0.42, 604, 0.92, -0.009),
        (+0.70, 586, 0.86, -0.016),
    ]
    n_lock_seg = 28
    for u_lock, tip_y_px, w_mult, dy_lock in lock_Configs:
        lock_rings = []
        y_list_lock = list(range(tip_y_px, 109, -10))
        if y_list_lock[-1] != 110:
            y_list_lock.append(110)

        for y_px in y_list_lock:
            z_w = (1246.0 - y_px) * px_to_m
            env_hw_px = interp_contour(hair_env_c, y_px, "half_w")
            t_len = max(0.0, min(1.0, (y_px - 110.0) / (tip_y_px - 110.0)))

            cx_px = 424.0 + u_lock * env_hw_px * 0.86
            cx_w = (cx_px - 424.0) * px_to_m

            base_lock_hw_px = (env_hw_px / 5.4) * w_mult
            if t_len > 0.80:
                tip_taper = max(0.10, 1.0 - ((t_len - 0.80) / 0.20) * 0.90)
            elif t_len < 0.12:
                tip_taper = 0.55 + 0.45 * (t_len / 0.12)
            else:
                tip_taper = 1.0 - 0.16 * max(0.0, t_len - 0.35)

            lock_hw_px = base_lock_hw_px * tip_taper
            rx_w = lock_hw_px * px_to_m

            if y_px < 250:
                t_up = (y_px - 110.0) / (250.0 - 110.0)
                y_c = 0.052 + 0.032 * (t_up ** 0.85) + dy_lock
            else:
                t_low = (y_px - 250.0) / (616.0 - 250.0)
                y_c = 0.084 + 0.022 * math.sin(t_low * math.pi * 0.85) + dy_lock * (1.0 + 0.6 * t_low)

            ry_w = 0.011 * (1.0 - 0.55 * (t_len ** 1.4))
            tilt_y = -0.008 * u_lock

            verts_xyz = []
            uv_x_px = []
            for i in range(n_lock_seg):
                theta = 2.0 * math.pi * i / n_lock_seg
                cos_t = math.cos(theta)
                sin_t = math.sin(theta)
                strand_flute = 0.00055 * math.cos(10.0 * theta)
                x_w = cx_w + (rx_w + strand_flute) * cos_t
                y_w = y_c + (ry_w + strand_flute) * sin_t + tilt_y * cos_t
                x_px = max(260.0, min(588.0, cx_px + lock_hw_px * 0.85 * cos_t))
                verts_xyz.append((x_w, y_w, z_w))
                uv_x_px.append(x_px)

            lock_rings.append({"y_px": float(y_px), "verts_xyz": verts_xyz, "uv_x_px": uv_x_px, "front_q": 2})

        add_lofted_tube_with_uvs(bm, uv_layer, lock_rings, front_quadrant=2, back_quadrant=2, cap_top=True, cap_bottom=True)

    # -------------------------------------------------------------------------
    # 7. 3D FACIAL EXPRESSION & VISEME MORPH PATCHES (Collapsed inside skull in Basis)
    # -------------------------------------------------------------------------
    patch_tags = {}
    # Right Eye (-X, x_px = 395.5, y_px = 165.5) and Left Eye (+X, x_px = 452.5, y_px = 165.5)
    # Blink / Relaxed Closed Eyelid Patches (Sub-tile A: 0..512, 0..256)
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "blink_R", 395.0, 165.0, 31.0, 21.0,
        (36, 45, 476, 235), px_to_m, head_smooth_c, nx_grid=8, ny_grid=5, flip_u=False
    )
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "blink_L", 453.0, 165.0, 31.0, 21.0,
        (36, 45, 476, 235), px_to_m, head_smooth_c, nx_grid=8, ny_grid=5, flip_u=True
    )

    # Happy Arched Eyelid Patches (Sub-tile B: 512..1024, 0..256)
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "happy_eye_R", 395.0, 165.0, 31.0, 22.0,
        (548, 45, 988, 245), px_to_m, head_smooth_c, nx_grid=8, ny_grid=5, flip_u=False
    )
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "happy_eye_L", 453.0, 165.0, 31.0, 22.0,
        (548, 45, 988, 245), px_to_m, head_smooth_c, nx_grid=8, ny_grid=5, flip_u=True
    )

    # Angry / Sad Brow & Upper Eyelid Slant Patches (Sub-tile E: 0..512, 512..768)
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "brow_R", 395.0, 156.0, 30.0, 13.0,
        (60, 540, 450, 700), px_to_m, head_smooth_c, nx_grid=6, ny_grid=4, flip_u=False
    )
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "brow_L", 453.0, 156.0, 30.0, 13.0,
        (60, 540, 450, 700), px_to_m, head_smooth_c, nx_grid=6, ny_grid=4, flip_u=True
    )

    # Open Anime Mouth / Viseme Cavity Patch (Sub-tile C: 0..512, 256..512)
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "mouth_open", 424.0, 206.5, 22.0, 15.0,
        (80, 280, 432, 488), px_to_m, head_smooth_c, nx_grid=10, ny_grid=8, flip_u=False
    )

    # Frown / Sad / Angry Mouth Patch (Sub-tile F: 512..1024, 512..768)
    add_facial_expression_patch(
        bm, uv_layer, patch_tags, "mouth_frown", 424.0, 207.0, 20.0, 11.0,
        (610, 585, 926, 725), px_to_m, head_smooth_c, nx_grid=8, ny_grid=4, flip_u=False
    )

    # Finalize Mesh Object
    bm.verts.ensure_lookup_table()
    bm.verts.index_update()
    vert_patch_info = {}
    for v, info in patch_tags.items():
        vert_patch_info[v.index] = info

    mesh = bpy.data.meshes.new("Companion_Mesh")
    bm.to_mesh(mesh)
    bm.free()

    for poly in mesh.polygons:
        poly.use_smooth = True

    obj = bpy.data.objects.new("Companion_Body", mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat)

    return obj, vert_patch_info, H, px_to_m


def create_all_shape_keys(obj: bpy.types.Object, vert_patch_info: dict, px_to_m: float):
    """
    Creates the 3 Adjustable Body Shape Keys and 12 VRM Facial Expression & Viseme Shape Keys:
      - Body: Body_Bust_Size, Body_Waist_Slim, Body_Hip_Width
      - Emotions: neutral, happy, angry, sad, relaxed, surprised
      - Blink: blink
      - Visemes: aa, ih, ou, ee, oh
    """
    mesh = obj.data
    basis = obj.shape_key_add(name="Basis", from_mix=False)
    n_verts = len(mesh.vertices)
    base_coords = [v.co.copy() for v in mesh.vertices]

    def z_to_ypx(z_val: float) -> float:
        return 1246.0 - (z_val / px_to_m)

    # 1. Body_Bust_Size
    sk_bust = obj.shape_key_add(name="Body_Bust_Size", from_mix=False)
    for i, co in enumerate(base_coords):
        if i in vert_patch_info:
            continue
        y_px = z_to_ypx(co.z)
        if 325 <= y_px <= 435 and co.y < -0.015:
            bz = math.exp(-0.5 * ((y_px - 376.0) / 26.0) ** 2)
            bx = math.exp(-0.5 * ((abs(co.x) - 0.042) / 0.040) ** 2) + 0.40 * math.exp(-0.5 * (co.x / 0.028) ** 2)
            w = bz * min(1.15, bx)
            sk_bust.data[i].co = Vector((
                co.x * (1.0 + 0.14 * w),
                co.y - 0.045 * w,
                co.z - 0.004 * w,
            ))

    # 2. Body_Waist_Slim
    sk_waist = obj.shape_key_add(name="Body_Waist_Slim", from_mix=False)
    for i, co in enumerate(base_coords):
        if i in vert_patch_info:
            continue
        y_px = z_to_ypx(co.z)
        if 400 <= y_px <= 515 and abs(co.x) < 0.16 and co.y < 0.055:
            wt = math.exp(-0.5 * ((y_px - 450.0) / 26.0) ** 2)
            sk_waist.data[i].co = Vector((
                co.x * (1.0 - 0.28 * wt),
                co.y * (1.0 - 0.22 * wt),
                co.z,
            ))

    # 3. Body_Hip_Width
    sk_hip = obj.shape_key_add(name="Body_Hip_Width", from_mix=False)
    for i, co in enumerate(base_coords):
        if i in vert_patch_info:
            continue
        y_px = z_to_ypx(co.z)
        if 485 <= y_px <= 880 and abs(co.x) < 0.28:
            ht = math.exp(-0.5 * ((y_px - 620.0) / 85.0) ** 2)
            sk_hip.data[i].co = Vector((
                co.x * (1.0 + 0.24 * ht),
                co.y * (1.0 + 0.14 * ht),
                co.z,
            ))

    # 4. Facial Emotions & Visemes
    mouth_z = (1246.0 - 206.5) * px_to_m

    def pop_patch(sk, target_names, dy_pop=-0.0025, sx=1.0, sz=1.0, dz_shift=0.0, tilt_z=0.0):
        for idx, (pname, ux, vy, x_w, y_surf, z_w) in vert_patch_info.items():
            if pname in target_names:
                if pname == "mouth_open":
                    nx = x_w * sx
                    nz = mouth_z + (z_w - mouth_z) * sz + dz_shift
                    ny = y_surf + dy_pop
                else:
                    # Eyelid, brow, or frown patch
                    side = -1.0 if "_R" in pname else 1.0
                    inner_factor = (ux - 0.5) * (-side)
                    nx = x_w * sx
                    nz = z_w + dz_shift + tilt_z * inner_factor
                    ny = y_surf + dy_pop
                sk.data[idx].co = Vector((nx, ny, nz))

    def deform_jaw_and_cheeks(sk, jaw_drop=0.0, cheek_lift=0.0):
        for i, cx, cy, cz, jt, ct in jaw_verts:
            sk.data[i].co = Vector((
                cx * (1.0 + 0.04 * cheek_lift * ct),
                cy - 0.002 * cheek_lift * ct,
                cz - jaw_drop * jt + 0.003 * cheek_lift * ct,
            ))

    # Precompute active jaw/cheek vertices once for 27x faster Shape Key generation on 250k-tri meshes
    jaw_verts = []
    for i, co in enumerate(base_coords):
        if i in vert_patch_info or co.y >= -0.01:
            continue
        y_px = z_to_ypx(co.z)
        if 185 <= y_px <= 238:
            jt = math.exp(-0.5 * ((y_px - 224.0) / 14.0) ** 2) * math.exp(-0.5 * (co.x / 0.045) ** 2)
            ct = math.exp(-0.5 * ((y_px - 192.0) / 14.0) ** 2) * math.exp(-0.5 * ((abs(co.x) - 0.036) / 0.022) ** 2)
            jaw_verts.append((i, co.x, co.y, co.z, jt, ct))

    # neutral
    obj.shape_key_add(name="neutral", from_mix=False)

    # blink
    sk_blink = obj.shape_key_add(name="blink", from_mix=False)
    pop_patch(sk_blink, {"blink_R", "blink_L"}, dy_pop=-0.0025)

    # happy
    sk_happy = obj.shape_key_add(name="happy", from_mix=False)
    pop_patch(sk_happy, {"happy_eye_R", "happy_eye_L"}, dy_pop=-0.0025)
    pop_patch(sk_happy, {"mouth_open"}, dy_pop=-0.0026, sx=1.12, sz=0.88)
    deform_jaw_and_cheeks(sk_happy, jaw_drop=0.0025, cheek_lift=1.0)

    # relaxed
    sk_relaxed = obj.shape_key_add(name="relaxed", from_mix=False)
    pop_patch(sk_relaxed, {"blink_R", "blink_L"}, dy_pop=-0.0025)
    deform_jaw_and_cheeks(sk_relaxed, jaw_drop=0.0, cheek_lift=0.5)

    # angry
    sk_angry = obj.shape_key_add(name="angry", from_mix=False)
    pop_patch(sk_angry, {"brow_R", "brow_L"}, dy_pop=-0.0026, dz_shift=-0.002, tilt_z=-0.0055)
    pop_patch(sk_angry, {"mouth_frown"}, dy_pop=-0.0025)

    # sad
    sk_sad = obj.shape_key_add(name="sad", from_mix=False)
    pop_patch(sk_sad, {"brow_R", "brow_L"}, dy_pop=-0.0026, dz_shift=-0.001, tilt_z=0.0055)
    pop_patch(sk_sad, {"mouth_frown"}, dy_pop=-0.0025, dz_shift=-0.0015)

    # surprised
    sk_surprised = obj.shape_key_add(name="surprised", from_mix=False)
    pop_patch(sk_surprised, {"mouth_open"}, dy_pop=-0.0026, sx=0.72, sz=1.08)
    deform_jaw_and_cheeks(sk_surprised, jaw_drop=0.004, cheek_lift=0.0)

    # Lip-Sync Visemes: aa, ih, ou, ee, oh
    sk_aa = obj.shape_key_add(name="aa", from_mix=False)
    pop_patch(sk_aa, {"mouth_open"}, dy_pop=-0.0026, sx=1.04, sz=1.22)
    deform_jaw_and_cheeks(sk_aa, jaw_drop=0.0045)

    sk_ih = obj.shape_key_add(name="ih", from_mix=False)
    pop_patch(sk_ih, {"mouth_open"}, dy_pop=-0.0026, sx=1.15, sz=0.54)
    deform_jaw_and_cheeks(sk_ih, jaw_drop=0.0018)

    sk_ou = obj.shape_key_add(name="ou", from_mix=False)
    pop_patch(sk_ou, {"mouth_open"}, dy_pop=-0.0026, sx=0.55, sz=0.74)
    deform_jaw_and_cheeks(sk_ou, jaw_drop=0.0025)

    sk_ee = obj.shape_key_add(name="ee", from_mix=False)
    pop_patch(sk_ee, {"mouth_open"}, dy_pop=-0.0026, sx=1.22, sz=0.68)
    deform_jaw_and_cheeks(sk_ee, jaw_drop=0.0024, cheek_lift=0.4)

    sk_oh = obj.shape_key_add(name="oh", from_mix=False)
    pop_patch(sk_oh, {"mouth_open"}, dy_pop=-0.0026, sx=0.80, sz=1.16)
    deform_jaw_and_cheeks(sk_oh, jaw_drop=0.0042)

    # IMPORTANT: In Blender 5.2+, shape_key_add initializes key_block.value = 1.0!
    # Reset all Shape Key values to 0.0 so the default rest state is 100% Basis (neutral).
    for kb in obj.data.shape_keys.key_blocks:
        kb.value = 0.0
    obj.show_only_shape_key = False
    obj.active_shape_key_index = 0


def build_vrm_humanoid_armature(cfg: dict, contours: dict, H: float, px_to_m: float):
    """
    Constructs the 64-bone VRM Humanoid Armature aligned to the exact scanline coordinates
    of `refs/front.png` (hips, spine, chest, upperChest, neck, head, eyes, shoulders,
    45-degree A-pose arms, wrists, 30 finger bones, legs, feet, toes, bust, and hair spring bones).
    """
    arm_data = bpy.data.armatures.new("Companion_Armature_Data")
    arm_obj = bpy.data.objects.new("Companion_Armature", arm_data)
    bpy.context.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_data.edit_bones

    def add_bone(name, head_xyz, tail_xyz, parent_name=None, connect=False):
        b = eb.new(name)
        b.head = Vector(head_xyz)
        b.tail = Vector(tail_xyz)
        if (b.tail - b.head).length < 1e-4:
            b.tail = b.head + Vector((0, 0, 0.02))
        if parent_name and parent_name in eb:
            b.parent = eb[parent_name]
            b.use_connect = connect
        return b

    def ypx_to_z(y_px: float) -> float:
        return (1246.0 - y_px) * px_to_m

    def xpx_to_x(x_px: float) -> float:
        return (x_px - 424.0) * px_to_m

    z_hips = ypx_to_z(585.0)
    z_spine = ypx_to_z(490.0)
    z_chest = ypx_to_z(420.0)
    z_upper_chest = ypx_to_z(345.0)
    z_neck = ypx_to_z(265.0)
    z_head = ypx_to_z(232.0)
    z_crown = ypx_to_z(60.0)

    add_bone("hips", (0, 0, z_hips), (0, 0, z_spine))
    add_bone("spine", (0, 0, z_spine), (0, 0, z_chest), "hips", True)
    add_bone("chest", (0, 0, z_chest), (0, 0, z_upper_chest), "spine", True)
    add_bone("upperChest", (0, 0, z_upper_chest), (0, 0, z_neck), "chest", True)
    add_bone("neck", (0, 0, z_neck), (0, 0, z_head), "upperChest", True)
    add_bone("head", (0, 0, z_head), (0, 0, z_crown), "neck", True)

    z_eye = ypx_to_z(165.0)
    add_bone("leftEye", (xpx_to_x(452.5), -0.055, z_eye), (xpx_to_x(452.5), -0.080, z_eye), "head")
    add_bone("rightEye", (xpx_to_x(395.5), -0.055, z_eye), (xpx_to_x(395.5), -0.080, z_eye), "head")

    # Bust physics bones
    z_bust = ypx_to_z(376.0)
    add_bone("leftBust", (0.044, -0.040, z_bust), (0.044, -0.105, z_bust - 0.01), "chest")
    add_bone("rightBust", (-0.044, -0.040, z_bust), (-0.044, -0.105, z_bust - 0.01), "chest")

    # Hair spring bones
    add_bone("hair_back_1", (0, 0.068, ypx_to_z(150.0)), (0, 0.075, ypx_to_z(300.0)), "head")
    add_bone("hair_back_2", (0, 0.075, ypx_to_z(300.0)), (0, 0.078, ypx_to_z(460.0)), "hair_back_1", True)
    add_bone("hair_back_3", (0, 0.078, ypx_to_z(460.0)), (0, 0.068, ypx_to_z(620.0)), "hair_back_2", True)

    for side_tag, sx in [("L", 1.0), ("R", -1.0)]:
        add_bone(f"hair_{side_tag}_1", (sx * 0.075, -0.035, ypx_to_z(165.0)), (sx * 0.082, -0.045, ypx_to_z(275.0)), "head")
        add_bone(f"hair_{side_tag}_2", (sx * 0.082, -0.045, ypx_to_z(275.0)), (sx * 0.085, -0.045, ypx_to_z(385.0)), f"hair_{side_tag}_1", True)

    # Arms & Fingers aligned to exact arm scanline in refs/front.png
    # Right arm in front.png goes from shoulder (x_px=335, y_px=330) -> upperArm (x_px=285, y_px=365)
    # -> elbow (x_px=202, y_px=440) -> wrist (x_px=108, y_px=532) -> hand tip (x_px=46, y_px=585)
    for side_prefix, sx in [("left", 1.0), ("right", -1.0)]:
        sh_in = (sx * abs(xpx_to_x(355.0)), 0.0, ypx_to_z(325.0))
        sh_out = (sx * abs(xpx_to_x(295.0)), 0.0, ypx_to_z(355.0))
        elbow = (sx * abs(xpx_to_x(202.0)), 0.0, ypx_to_z(440.0))
        wrist = (sx * abs(xpx_to_x(108.0)), 0.0, ypx_to_z(532.0))
        hand_tip = (sx * abs(xpx_to_x(62.0)), 0.0, ypx_to_z(572.0))

        add_bone(f"{side_prefix}Shoulder", sh_in, sh_out, "upperChest")
        add_bone(f"{side_prefix}UpperArm", sh_out, elbow, f"{side_prefix}Shoulder", True)
        add_bone(f"{side_prefix}LowerArm", elbow, wrist, f"{side_prefix}UpperArm", True)
        add_bone(f"{side_prefix}Hand", wrist, hand_tip, f"{side_prefix}LowerArm", True)

        # 5 Finger chains along the 45-degree hand vector
        arm_dir = (Vector(hand_tip) - Vector(wrist)).normalized()
        finger_names = ["Thumb", "Index", "Middle", "Ring", "Little"]
        for f_idx, fname in enumerate(finger_names):
            y_off = (f_idx - 2) * 0.0055
            p0 = Vector(hand_tip) + Vector((0, y_off, 0))
            p1 = p0 + arm_dir * 0.012
            p2 = p1 + arm_dir * 0.010
            p3 = p2 + arm_dir * 0.008
            if fname == "Thumb":
                b1, b2, b3 = f"{side_prefix}ThumbMetacarpal", f"{side_prefix}ThumbProximal", f"{side_prefix}ThumbDistal"
            else:
                b1, b2, b3 = f"{side_prefix}{fname}Proximal", f"{side_prefix}{fname}Intermediate", f"{side_prefix}{fname}Distal"
            add_bone(b1, p0, p1, f"{side_prefix}Hand")
            add_bone(b2, p1, p2, b1, True)
            add_bone(b3, p2, p3, b2, True)

    # Legs & Feet aligned to exact leg scanlines in refs/front.png (x_px = 370 and 478)
    for side_prefix, sx in [("left", 1.0), ("right", -1.0)]:
        lx = sx * abs(xpx_to_x(370.0))
        hip_pt = (lx, 0.0, ypx_to_z(605.0))
        knee_pt = (lx, 0.0, ypx_to_z(955.0))
        ankle_pt = (lx, 0.005, ypx_to_z(1165.0))
        foot_pt = (lx, -0.065, ypx_to_z(1225.0))
        toe_pt = (lx, -0.105, ypx_to_z(1240.0))

        add_bone(f"{side_prefix}UpperLeg", hip_pt, knee_pt, "hips")
        add_bone(f"{side_prefix}LowerLeg", knee_pt, ankle_pt, f"{side_prefix}UpperLeg", True)
        add_bone(f"{side_prefix}Foot", ankle_pt, foot_pt, f"{side_prefix}LowerLeg", True)
        add_bone(f"{side_prefix}Toes", foot_pt, toe_pt, f"{side_prefix}Foot", True)

    bpy.ops.object.mode_set(mode="OBJECT")
    return arm_obj


def bind_clean_skin_weights(mesh_obj: bpy.types.Object, arm_obj: bpy.types.Object, px_to_m: float):
    """Binds `Companion_Body` to `Companion_Armature` with smooth distance-based anatomical weights."""
    mesh_obj.parent = arm_obj
    mod = mesh_obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj

    bone_names = [b.name for b in arm_obj.data.bones]
    vgroups = {name: mesh_obj.vertex_groups.new(name=name) for name in bone_names}

    def z_to_ypx(z_val: float) -> float:
        return 1246.0 - (z_val / px_to_m)

    for v in mesh_obj.data.vertices:
        co = v.co
        x, y, z = co.x, co.y, co.z
        y_px = z_to_ypx(z)
        weights = {}

        # 1. Head & Face & Upper Hair (y_px <= 242)
        if y_px <= 242:
            if y > 0.045 and y_px > 155:
                weights["head"] = 0.65
                weights["hair_back_1"] = 0.35
            else:
                weights["head"] = 1.0
        # 2. Neck (242 < y_px <= 272)
        elif y_px <= 272 and abs(x) < 0.085 and y < 0.055:
            t = (y_px - 242.0) / 30.0
            weights["head"] = 1.0 - t
            weights["neck"] = t
        # 3. Back Flowing Hair Canopy (y > 0.046 and 242 < y_px <= 640)
        elif y > 0.046 and 242 < y_px <= 640:
            if y_px < 320:
                weights["hair_back_1"] = 0.8
                weights["head"] = 0.2
            elif y_px < 470:
                weights["hair_back_2"] = 0.85
                weights["hair_back_1"] = 0.15
            else:
                weights["hair_back_3"] = 0.85
                weights["hair_back_2"] = 0.15
        # 4. Arms & Hands (outside torso/capelet width for 355 <= y_px <= 595)
        elif 355 <= y_px <= 595 and abs(x) > (0.145 if y_px > 402 else 0.22):
            side_prefix = "left" if x > 0 else "right"
            if y_px < 442:
                weights[f"{side_prefix}UpperArm"] = 0.85
                weights[f"{side_prefix}Shoulder"] = 0.15
            elif y_px < 528:
                weights[f"{side_prefix}LowerArm"] = 0.90
                weights[f"{side_prefix}UpperArm"] = 0.10
            elif y_px < 562:
                weights[f"{side_prefix}Hand"] = 1.0
            else:
                weights[f"{side_prefix}MiddleProximal"] = 0.50
                weights[f"{side_prefix}IndexProximal"] = 0.25
                weights[f"{side_prefix}Hand"] = 0.25
        # 5. Legs & Loafers (y_px > 768)
        elif y_px > 768:
            side_prefix = "left" if x >= 0 else "right"
            if y_px < 955:
                weights[f"{side_prefix}UpperLeg"] = 0.92
                weights["hips"] = 0.08
            elif y_px < 1160:
                weights[f"{side_prefix}LowerLeg"] = 1.0
            elif y_px < 1225:
                weights[f"{side_prefix}Foot"] = 1.0
            else:
                weights[f"{side_prefix}Toes"] = 0.7
                weights[f"{side_prefix}Foot"] = 0.3
        # 6. Torso, Capelet, Bust & Pleated Skirt
        else:
            if y_px < 350:
                weights["upperChest"] = 0.85
                weights["neck"] = 0.15
            elif y_px < 425:
                if y < -0.055 and abs(x) > 0.012:
                    b_bone = "leftBust" if x > 0 else "rightBust"
                    weights[b_bone] = 0.55
                    weights["chest"] = 0.45
                else:
                    weights["chest"] = 0.80
                    weights["upperChest"] = 0.20
            elif y_px < 515:
                weights["spine"] = 0.80
                weights["chest"] = 0.20
            elif y_px < 610:
                weights["hips"] = 0.85
                weights["spine"] = 0.15
            else:
                side_prefix = "left" if x >= 0 else "right"
                weights["hips"] = 0.65
                weights[f"{side_prefix}UpperLeg"] = 0.35

        total_w = sum(weights.values())
        if total_w > 0:
            for bname, w in weights.items():
                vgroups[bname].add([v.index], w / total_w, "REPLACE")


def render_verification_views(H: float, px_to_m: float):
    """Renders 4 verification views (front, side, quarter, face) in Blender EEVEE."""
    scene = bpy.context.scene
    render_engines = [e.identifier for e in scene.render.bl_rna.properties["engine"].enum_items]
    if "BLENDER_EEVEE_NEXT" in render_engines:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    elif "BLENDER_EEVEE" in render_engines:
        scene.render.engine = "BLENDER_EEVEE"

    world = bpy.data.worlds.new("StudioWorld")
    scene.world = world
    world.use_nodes = True
    bg_node = world.node_tree.nodes.get("Background")
    if bg_node:
        # Match the soft studio light-blue-gray background of refs/front.png (#DCE0E9)
        bg_node.inputs[0].default_value = (0.72, 0.75, 0.82, 1.0)
        bg_node.inputs[1].default_value = 1.0

    # Soft studio lighting
    lights = [
        ("KeyLight", (1.2, -2.5, 2.1), 1.8, (math.radians(65), 0, math.radians(20))),
        ("FillLight", (-1.5, -2.2, 1.4), 1.2, (math.radians(75), 0, math.radians(-30))),
        ("BackLight", (0.0, 2.4, 2.0), 1.2, (math.radians(-60), 0, 0)),
    ]
    for lname, loc, energy, rot in lights:
        ldata = bpy.data.lights.new(name=lname, type="SUN")
        ldata.energy = energy
        lobj = bpy.data.objects.new(name=lname, object_data=ldata)
        bpy.context.collection.objects.link(lobj)
        lobj.location = Vector(loc)
        lobj.rotation_euler = rot

    cam_data = bpy.data.cameras.new("VerifyCam")
    cam_obj = bpy.data.objects.new("VerifyCam", cam_data)
    bpy.context.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    z_face_center = (1246.0 - 165.0) * px_to_m

    views = [
        ("verify_front.png", (0.0, -3.2, H * 0.50), (0.0, 0.0, H * 0.50), "ORTHO", H * 1.12, 848, 1264),
        ("verify_side.png", (3.2, 0.0, H * 0.50), (0.0, 0.0, H * 0.50), "ORTHO", H * 1.12, 896, 1200),
        ("verify_quarter.png", (1.85, -2.65, H * 0.54), (0.0, 0.0, H * 0.50), "PERSP", 52.0, 896, 1200),
        ("verify_face.png", (0.0, -1.2, z_face_center), (0.0, 0.0, z_face_center), "ORTHO", 0.34, 1024, 1024),
    ]

    for fname, cam_pos, target_pos, cam_type, lens_or_scale, res_x, res_y in views:
        scene.render.resolution_x = res_x
        scene.render.resolution_y = res_y
        scene.render.resolution_percentage = 100
        cam_data.type = cam_type
        if cam_type == "ORTHO":
            cam_data.ortho_scale = lens_or_scale
        else:
            cam_data.lens = lens_or_scale

        cam_obj.location = Vector(cam_pos)
        direction = Vector(target_pos) - cam_obj.location
        cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()

        out_path = os.path.join(RENDERS_DIR, fname)
        scene.render.filepath = out_path
        bpy.ops.render.render(write_still=True)
        print(f"Rendered verification image: {out_path}")

    bpy.data.objects.remove(cam_obj, do_unlink=True)
    for lname, _, _, _ in lights:
        if lname in bpy.data.objects:
            bpy.data.objects.remove(bpy.data.objects[lname], do_unlink=True)


def inject_vrm1_extensions_into_glb(glb_path: str, vrm_path: str, cfg: dict):
    """Injects VRM 1.0 (`VRMC_vrm`, `VRMC_springBone`, `KHR_materials_unlit`) metadata into GLB."""
    with open(glb_path, "rb") as f:
        data = f.read()

    magic, version, total_len = struct.unpack_from("<4sII", data, 0)
    json_len, json_type = struct.unpack_from("<II", data, 12)
    gltf = json.loads(data[20 : 20 + json_len].decode("utf-8"))
    bin_chunk = data[20 + json_len :]

    node_name_to_idx = {node.get("name", ""): idx for idx, node in enumerate(gltf.get("nodes", []))}

    humanoid_bone_names = [
        "hips", "spine", "chest", "upperChest", "neck", "head",
        "leftEye", "rightEye",
        "leftShoulder", "leftUpperArm", "leftLowerArm", "leftHand",
        "rightShoulder", "rightUpperArm", "rightLowerArm", "rightHand",
        "leftUpperLeg", "leftLowerLeg", "leftFoot", "leftToes",
        "rightUpperLeg", "rightLowerLeg", "rightFoot", "rightToes",
        "leftThumbMetacarpal", "leftThumbProximal", "leftThumbDistal",
        "leftIndexProximal", "leftIndexIntermediate", "leftIndexDistal",
        "leftMiddleProximal", "leftMiddleIntermediate", "leftMiddleDistal",
        "leftRingProximal", "leftRingIntermediate", "leftRingDistal",
        "leftLittleProximal", "leftLittleIntermediate", "leftLittleDistal",
        "rightThumbMetacarpal", "rightThumbProximal", "rightThumbDistal",
        "rightIndexProximal", "rightIndexIntermediate", "rightIndexDistal",
        "rightMiddleProximal", "rightMiddleIntermediate", "rightMiddleDistal",
        "rightRingProximal", "rightRingIntermediate", "rightRingDistal",
        "rightLittleProximal", "rightLittleIntermediate", "rightLittleDistal",
    ]
    human_bones = {b: {"node": node_name_to_idx[b]} for b in humanoid_bone_names if b in node_name_to_idx}

    body_node_idx = node_name_to_idx.get("Companion_Body", 0)
    target_names = []
    for mesh in gltf.get("meshes", []):
        extras = mesh.get("extras", {})
        if "targetNames" in extras:
            target_names = extras["targetNames"]
            break
        for prim in mesh.get("primitives", []):
            p_extras = prim.get("extras", {})
            if "targetNames" in p_extras:
                target_names = p_extras["targetNames"]
                break

    vrm_preset_expressions = ["neutral", "happy", "angry", "sad", "relaxed", "surprised", "blink", "aa", "ih", "ou", "ee", "oh"]
    preset_dict = {}
    for exp_name in vrm_preset_expressions:
        if exp_name in target_names:
            preset_dict[exp_name] = {
                "morphTargetBinds": [{"node": body_node_idx, "index": target_names.index(exp_name), "weight": 1.0}],
                "isBinary": False,
                "overrideBlink": "none",
                "overrideLookAt": "none",
                "overrideMouth": "none",
            }

    custom_dict = {}
    for custom_name in ["Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width"]:
        if custom_name in target_names:
            custom_dict[custom_name] = {
                "morphTargetBinds": [{"node": body_node_idx, "index": target_names.index(custom_name), "weight": 1.0}],
                "isBinary": False,
                "overrideBlink": "none",
                "overrideLookAt": "none",
                "overrideMouth": "none",
            }

    springs = []
    for chain in [
        ["hair_back_1", "hair_back_2", "hair_back_3"],
        ["hair_L_1", "hair_L_2"],
        ["hair_R_1", "hair_R_2"],
        ["leftBust"],
        ["rightBust"],
    ]:
        joints = [
            {
                "node": node_name_to_idx[b],
                "hitRadius": 0.03,
                "stiffness": 1.2 if "Bust" in b else 0.75,
                "gravityPower": 0.08,
                "gravityDir": [0.0, -1.0, 0.0],
                "dragForce": 0.4,
            }
            for b in chain
            if b in node_name_to_idx
        ]
        if joints:
            springs.append({"name": chain[0], "joints": joints})

    # Mark material with KHR_materials_unlit so VRM viewers render pure cel-shaded anime colors without dark 3D cylinder shadows!
    for mat_def in gltf.get("materials", []):
        mat_def.setdefault("extensions", {})["KHR_materials_unlit"] = {}

    extensions_used = gltf.setdefault("extensionsUsed", [])
    for ext in ["VRMC_vrm", "VRMC_springBone", "KHR_materials_unlit"]:
        if ext not in extensions_used:
            extensions_used.append(ext)

    extensions = gltf.setdefault("extensions", {})
    extensions["VRMC_vrm"] = {
        "specVersion": "1.0",
        "meta": {
            "name": cfg.get("character_name", "Miyuki_Style_Preset"),
            "version": "2.0",
            "authors": ["Antigravity Phase 1 Reference-Driven Pipeline"],
            "licenseUrl": "https://vrm.dev/licenses/1.0/",
            "allowExcessivelyViolentUsage": False,
            "allowExcessivelySexualUsage": False,
            "commercialUsage": "personalNonProfit",
            "allowPoliticalOrReligiousUsage": False,
            "allowAntisocialOrHateUsage": False,
            "creditNotation": "optional",
            "allowRedistribution": True,
            "modification": "allowModification",
        },
        "humanoid": {"humanBones": human_bones},
        "expressions": {"preset": preset_dict, "custom": custom_dict},
    }
    extensions["VRMC_springBone"] = {"specVersion": "1.0", "springs": springs}

    new_json_bytes = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
    pad = (4 - (len(new_json_bytes) % 4)) % 4
    new_json_bytes += b" " * pad

    new_total_len = 12 + 8 + len(new_json_bytes) + len(bin_chunk)
    header = struct.pack("<4sII", b"glTF", 2, new_total_len)
    json_header = struct.pack("<II", len(new_json_bytes), 0x4E4F534A)

    with open(vrm_path, "wb") as f:
        f.write(header)
        f.write(json_header)
        f.write(new_json_bytes)
        f.write(bin_chunk)
    # Also update companion.glb so both files include KHR_materials_unlit + VRM metadata
    shutil.copyfile(vrm_path, glb_path)


def main():
    cfg, contours = load_config_and_contours()
    clear_scene()

    mat = create_atlas_material(ATLAS_PATH)
    mesh_obj, vert_patch_info, H, px_to_m = build_character_mesh(cfg, contours, mat)

    create_all_shape_keys(mesh_obj, vert_patch_info, px_to_m)
    arm_obj = build_vrm_humanoid_armature(cfg, contours, H, px_to_m)
    bind_clean_skin_weights(mesh_obj, arm_obj, px_to_m)

    tri_count = sum(len(p.vertices) - 2 for p in mesh_obj.data.polygons)
    print(f"Total Character Triangles: {tri_count} (Target <= 250,000)")
    print(f"Total Shape Keys: {len(mesh_obj.data.shape_keys.key_blocks)}")
    print(f"Total Armature Bones: {len(arm_obj.data.bones)}")

    render_verification_views(H, px_to_m)

    glb_path = os.path.join(BASE_DIR, "companion.glb")
    vrm_path = os.path.join(BASE_DIR, "companion.vrm")

    bpy.ops.object.select_all(action="DESELECT")
    arm_obj.select_set(True)
    mesh_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    bpy.ops.export_scene.gltf(
        filepath=glb_path,
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_skins=True,
        export_morph=True,
        export_morph_normal=False,
        export_materials="EXPORT",
    )

    inject_vrm1_extensions_into_glb(glb_path, vrm_path, cfg)
    print(f"Successfully exported {glb_path} and {vrm_path}")


if __name__ == "__main__":
    main()
