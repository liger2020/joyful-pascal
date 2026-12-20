"""
Blender 5.2 Art & Cycles GI Lightmap Authoring Script for the 3D "Cozy CAD Study Desk" Stage.

Phase 5-6 Upgrades:
  - Lived-in room architecture: baseboards, chair rail, crown molding, ceiling, beveled window mullions,
    floor-length pleated curtains with brass rod/finials/rings/tiebacks, framed academy art prints,
    floating wall shelf, and warm header fairy string lights
  - 42 individual 3D beveled upright/leaning/stacked bookshelf books + crystal snow globe + storage boxes
  - Voxel-welded single-manifold bunny plushie (zero internal sphere outline seams) + vertex-color
    outline suppression on plushie creases and wood bevels
  - 48-segment porcelain teacup & saucer with translucent amber sencha liquid disc
  - Smooth cubic-Bezier gooseneck & 12x5 curved petals on flower desk lamp
  - Solidified 3D-thickness desk plant clear of HoloMonitor_Main
  - Distinct HoloMonitor_Sub telemetry/clock layout + rotating UV ring + emitter light cones
  - Open stitched notebook, fountain pen, and snowflake cork coaster strictly outside |x| < 0.24m
  - OpenImageDenoise Cycles Full-Room Day / Sunset / Night Indirect GI + AO Lightmaps (TEXCOORD_1)
    across Room_Architecture, Window_FrameAndCurtains, Desk_Chair, Desk_Body, and Room_FloorAndRug

Usage:
    blender --background --python scripts/author_cozy_study_desk.py
"""

import json
import math
import os
import shutil
import struct
import sys
import zlib

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

_SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if _SCRIPT_DIR not in sys.path:
    sys.path.insert(0, _SCRIPT_DIR)
import desk_constants as dc  # noqa: E402

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ART_DIR = os.path.join(REPO_ROOT, "unity-miyuki-desktop", "Assets", "Art", "MellowArt")
STUDIO_ART_DIR = os.path.join(REPO_ROOT, "unity-miyuki-studio", "Assets", "Art", "MellowArt")
PROP_CACHE_DIR = os.path.join(REPO_ROOT, "renders", "_desk_art_cache")
DESK_PROPS_BAKE_MANIFEST = os.path.join(REPO_ROOT, "renders", "aaa_stage2_bakes", "desk_props", "desk_props_manifest.json")
TEX_DIR = os.path.join(REPO_ROOT, "renders", "_desk_tex_tmp")
OUT_PATHS = [
    os.path.join(REPO_ROOT, "unity-miyuki-desktop", "Assets", "Models", "miyuki_cozy_study_desk.glb"),
    os.path.join(REPO_ROOT, "unity-miyuki-studio", "Assets", "Models", "miyuki_cozy_study_desk.glb"),
]


def save_rgb_png_numpy(path: str, arr_u8: np.ndarray) -> str:
    """Fast pure-Python + zlib PNG encoder (no PIL dependency inside Blender)."""
    h, w, _ = arr_u8.shape
    rows = [b"\x00" + arr_u8[y].tobytes() for y in range(h)]
    raw = b"".join(rows)

    def chunk(tag, payload):
        return struct.pack(">I", len(payload)) + tag + payload + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)
    idat = zlib.compress(raw, level=5)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b""))
    return path


def load_image_rgb_numpy(path: str, w: int, h: int) -> np.ndarray:
    """Loads an image via Blender bpy.data.images, scales to (w, h), and returns flipped float32 RGB array."""
    img = bpy.data.images.load(path)
    img.scale(w, h)
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
    rgb = np.flipud(px[:, :, :3]) * 255.0
    bpy.data.images.remove(img)
    return np.clip(rgb, 0, 255).astype(np.float32)


def u2b(x_u: float, y_u: float, z_u: float) -> Vector:
    """Converts Unity target coordinates (X right/left, Y up, Z toward camera) to Blender (X, Y, Z)."""
    return Vector((-x_u, -z_u, y_u))


def b2u(v_bl: Vector) -> Vector:
    return Vector((-v_bl.x, v_bl.z, -v_bl.y))


def clear_scene():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        bpy.data.meshes.remove(m)
    for mat in list(bpy.data.materials):
        bpy.data.materials.remove(mat)
    for lgt in list(bpy.data.lights):
        bpy.data.lights.remove(lgt)
    for img in list(bpy.data.images):
        bpy.data.images.remove(img)


def generate_prop_atlases() -> dict[str, str]:
    os.makedirs(TEX_DIR, exist_ok=True)
    paths = {}
    for key, fname in [
        ("plush", "plush_atlas.png"),
        ("foliage", "foliage_atlas.png"),
        ("lamp_petal", "lamp_petal_atlas.png"),
        ("wall", "wall_atlas.png"),
        ("floor", "floor_walnut.png"),
        ("academy_art", "academy_art_atlas.png"),
        ("notebook", "notebook_atlas.png"),
        ("coaster", "coaster_atlas.png"),
    ]:
        p = os.path.join(PROP_CACHE_DIR, fname)
        if not os.path.exists(p):
            raise FileNotFoundError(f"Missing cached prop atlas (run prepare_mellow_art.py first): {p}")
        paths[key] = p

    for key, fname in [
        ("oak", "Tex_WarmHoneyOak.png"),
        ("rug", "Tex_EmeraldMedallionRug.png"),
        ("books", "Tex_BookshelfSpines.png"),
        ("skyline", "Vista_Night.png"),
        ("holo_cad", "Holo_MagicCadAlpha.png"),
        ("holo_kbd", "Holo_KeyboardAlpha.png"),
        ("holo_sub", "Holo_SubTelemetryAlpha.png"),
        ("holo_ring", "Holo_SubRingAlpha.png"),
    ]:
        p = os.path.join(ART_DIR, fname)
        if not os.path.exists(p):
            raise FileNotFoundError(f"Missing generated MellowArt texture: {p}")
        paths[key] = p

    return paths


def make_mat(name: str, rgba=(0.8, 0.8, 0.8, 1.0), tex_path: str | None = None,
             emissive_rgb=None, emissive_tex_path: str | None = None, blend: bool = False,
             tiled_uv: tuple[float, float] | None = None, normal_path: str | None = None):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = rgba
        bsdf.inputs["Roughness"].default_value = 0.65
        if "Alpha" in bsdf.inputs:
            bsdf.inputs["Alpha"].default_value = rgba[3]
        if tex_path:
            tex_node = nt.nodes.new("ShaderNodeTexImage")
            tex_node.image = bpy.data.images.load(tex_path)
            if tiled_uv is not None:
                map_node = nt.nodes.new("ShaderNodeMapping")
                map_node.inputs["Scale"].default_value = (tiled_uv[0], tiled_uv[1], 1.0)
                tex_coord = nt.nodes.new("ShaderNodeTexCoord")
                nt.links.new(tex_coord.outputs["UV"], map_node.inputs["Vector"])
                nt.links.new(map_node.outputs["Vector"], tex_node.inputs["Vector"])
            nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
            if blend and "Alpha" in bsdf.inputs:
                nt.links.new(tex_node.outputs["Alpha"], bsdf.inputs["Alpha"])
        if normal_path and os.path.exists(normal_path):
            nml_tex = nt.nodes.new("ShaderNodeTexImage")
            nml_tex.image = bpy.data.images.load(normal_path)
            nml_tex.image.colorspace_settings.name = "Non-Color"
            nml_map = nt.nodes.new("ShaderNodeNormalMap")
            nml_map.inputs["Strength"].default_value = 1.0
            nt.links.new(nml_tex.outputs["Color"], nml_map.inputs["Color"])
            nt.links.new(nml_map.outputs["Normal"], bsdf.inputs["Normal"])
        if emissive_rgb is not None:
            if "Emission Color" in bsdf.inputs:
                bsdf.inputs["Emission Color"].default_value = (*emissive_rgb, 1.0)
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = 1.25
        if emissive_tex_path:
            em_node = nt.nodes.new("ShaderNodeTexImage")
            em_node.image = bpy.data.images.load(emissive_tex_path)
            if "Emission Color" in bsdf.inputs:
                nt.links.new(em_node.outputs["Color"], bsdf.inputs["Emission Color"])
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = 1.25
    if blend:
        mat.blend_method = "BLEND" if hasattr(mat, "blend_method") else "OPAQUE"
    return mat


def ensure_color_layer(bm):
    col_layer = bm.loops.layers.color.get("Color")
    if col_layer is None:
        col_layer = bm.loops.layers.color.new("Color")
    return col_layer


def set_face_outline_alpha(faces, col_layer, alpha: float):
    a = max(0.0, min(1.0, alpha))
    for f in faces:
        if not f.is_valid:
            continue
        for loop in f.loops:
            loop[col_layer] = (1.0, 1.0, 1.0, a)


def add_uv_box(bm, uv_layer, mat_idx: int, min_u: Vector, max_u: Vector, uv_scale=(1.0, 1.0),
               bevel_width: float = 0.0, col_layer=None, outline_alpha: float = 1.0, bevel_outline_alpha: float = 0.30):
    p0 = u2b(min_u.x, min_u.y, min_u.z)
    p1 = u2b(max_u.x, max_u.y, max_u.z)
    lo = Vector((min(p0.x, p1.x), min(p0.y, p1.y), min(p0.z, p1.z)))
    hi = Vector((max(p0.x, p1.x), max(p0.y, p1.y), max(p0.z, p1.z)))
    center = 0.5 * (lo + hi)
    size = hi - lo
    ret = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation(center) @ Matrix.Diagonal((size.x, size.y, size.z, 1.0)))
    verts = ret["verts"]
    orig_faces = list({f for v in verts for f in v.link_faces})
    bev_faces = []
    if bevel_width > 0.0:
        edges = list({e for f in orig_faces for e in f.edges if e.is_valid})
        bev = bmesh.ops.bevel(bm, geom=edges, offset=bevel_width, segments=2, affect="EDGES")
        bev_faces = [f for f in bev.get("faces", []) if f.is_valid]
        faces = [f for f in (set(orig_faces) | set(bev_faces)) if f.is_valid]
    else:
        faces = orig_faces
    bev_set = set(bev_faces)
    for f in faces:
        f.material_index = mat_idx
        f.smooth = bevel_width > 0.0
        n = f.normal
        face_alpha = bevel_outline_alpha if f in bev_set else outline_alpha
        for loop in f.loops:
            co = loop.vert.co
            if abs(n.z) > 0.7:
                u = (co.x - lo.x) / max(1e-4, size.x) * uv_scale[0]
                v = (co.y - lo.y) / max(1e-4, size.y) * uv_scale[1]
            elif abs(n.y) > 0.7:
                u = (co.x - lo.x) / max(1e-4, size.x) * uv_scale[0]
                v = (co.z - lo.z) / max(1e-4, size.z) * uv_scale[1]
            else:
                u = (co.y - lo.y) / max(1e-4, size.y) * uv_scale[0]
                v = (co.z - lo.z) / max(1e-4, size.z) * uv_scale[1]
            loop[uv_layer].uv = (u, v)
            if col_layer is not None:
                loop[col_layer] = (1.0, 1.0, 1.0, face_alpha)
    return faces


def add_beveled_book_u(bm, uv_layer, col_layer, cover_mat_idx: int, page_mat_idx: int,
                       base_center_u: Vector, width_x: float, height_y: float, depth_z: float,
                       spine_col_idx: int, tilt_z_deg: float = 0.0, rot_y_deg: float = 0.0,
                       horizontal_stack: bool = False):
    """Creates a real 3D beveled hardcover book with spine UVs + recessed cream page block."""
    # Spine atlas column mapping (8 rich distinct spine columns in Tex_BookshelfSpines.png)
    col_u0 = 0.03 + (spine_col_idx % 8) * 0.118
    col_u1 = col_u0 + 0.095
    row_v0 = 0.04 if (spine_col_idx // 8) % 2 == 0 else 0.52
    row_v1 = row_v0 + 0.43

    # Build in local book coords (origin at bottom center of book)
    # Book upright: X = thickness, Y = height, Z = depth (front spine faces +Z toward room)
    hx = width_x * 0.5
    hz = depth_z * 0.5
    board_t = min(0.0038, width_x * 0.15)
    overhang = 0.004

    rot_m = Euler((0.0, math.radians(tilt_z_deg), 0.0), "XYZ").to_matrix().to_4x4()
    if horizontal_stack:
        # Rotate 90 deg around Z_u (which is Y_bl in our helper? Let's build in Unity coords and transform!)
        pass

    def xform_pt(lx: float, ly: float, lz: float) -> Vector:
        p = Vector((lx, ly, lz))
        if horizontal_stack:
            p = Euler((0.0, 0.0, math.radians(90.0)), "XYZ").to_matrix() @ p
            p += Vector((0.0, width_x * 0.5, 0.0))
        if abs(tilt_z_deg) > 1e-3:
            p = Euler((0.0, 0.0, math.radians(tilt_z_deg)), "XYZ").to_matrix() @ p
        if abs(rot_y_deg) > 1e-3:
            p = Euler((0.0, math.radians(rot_y_deg), 0.0), "XYZ").to_matrix() @ p
        return base_center_u + p

    def add_local_box(lmin: Vector, lmax: Vector, m_idx: int, uv_rect, bev: float, out_a: float):
        corners = [
            xform_pt(lmin.x, lmin.y, lmin.z),
            xform_pt(lmax.x, lmin.y, lmin.z),
            xform_pt(lmax.x, lmax.y, lmin.z),
            xform_pt(lmin.x, lmax.y, lmin.z),
            xform_pt(lmin.x, lmin.y, lmax.z),
            xform_pt(lmax.x, lmin.y, lmax.z),
            xform_pt(lmax.x, lmax.y, lmax.z),
            xform_pt(lmin.x, lmax.y, lmax.z),
        ]
        bverts = [bm.verts.new(u2b(c.x, c.y, c.z)) for c in corners]
        # 6 faces
        quad_defs = [
            ([0, 1, 2, 3], True),   # back (-Z)
            ([5, 4, 7, 6], True),   # front spine (+Z)
            ([4, 0, 3, 7], False),  # left (-X)
            ([1, 5, 6, 2], False),  # right (+X)
            ([3, 2, 6, 7], False),  # top (+Y)
            ([4, 5, 1, 0], False),  # bottom (-Y)
        ]
        created = []
        u0, v0, u1, v1 = uv_rect
        for idxs, is_spine in quad_defs:
            f = bm.faces.new([bverts[i] for i in idxs])
            f.material_index = m_idx
            f.smooth = True
            uvs = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)] if is_spine else [
                (u0 + 0.01, v0 + 0.01), (u0 + 0.02, v0 + 0.01), (u0 + 0.02, v0 + 0.02), (u0 + 0.01, v0 + 0.02)
            ]
            for li, loop in enumerate(f.loops):
                loop[uv_layer].uv = uvs[li]
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, out_a)
            created.append(f)
        bmesh.ops.recalc_face_normals(bm, faces=created)
        if bev > 0.0:
            edges = list({e for f in created for e in f.edges if e.is_valid})
            res = bmesh.ops.bevel(bm, geom=edges, offset=bev, segments=1, affect="EDGES")
            for bf in res.get("faces", []):
                if bf.is_valid:
                    bf.material_index = m_idx
                    bf.smooth = True
                    for loop in bf.loops:
                        loop[uv_layer].uv = (u0 + 0.015, v0 + 0.015)
                        if col_layer is not None:
                            loop[col_layer] = (1.0, 1.0, 1.0, 0.28)

    # Outer cover shell (spine + left/right boards)
    add_local_box(Vector((-hx, 0.0, -hz)), Vector((-hx + board_t, height_y, hz)), cover_mat_idx, (col_u0, row_v0, col_u1, row_v1), 0.0012, 0.42)
    add_local_box(Vector((hx - board_t, 0.0, -hz)), Vector((hx, height_y, hz)), cover_mat_idx, (col_u0, row_v0, col_u1, row_v1), 0.0012, 0.42)
    # Rounded-look beveled spine strip at front (+hz)
    add_local_box(Vector((-hx, 0.0, hz - 0.009)), Vector((hx, height_y, hz + 0.003)), cover_mat_idx, (col_u0, row_v0, col_u1, row_v1), 0.0022, 0.45)
    # Recessed cream page block inside boards
    add_local_box(
        Vector((-hx + board_t * 0.9, overhang, -hz + overhang)),
        Vector((hx - board_t * 0.9, height_y - overhang, hz - 0.008)),
        page_mat_idx,
        (0.05, 0.05, 0.95, 0.95),
        0.001,
        0.22,
    )


def add_cylinder_u(bm, uv_layer, mat_idx: int, base_u: Vector, r_bot: float, r_top: float, height: float,
                   segs: int = 24, radial_top_uv: bool = False, cap_ends: bool = True, col_layer=None, outline_alpha: float = 1.0):
    b_pos = u2b(base_u.x, base_u.y + height * 0.5, base_u.z)
    ret = bmesh.ops.create_cone(
        bm, cap_ends=cap_ends, cap_tris=False, segments=segs,
        radius1=r_bot, radius2=r_top, depth=height,
        matrix=Matrix.Translation(b_pos),
    )
    verts = ret["verts"]
    for f in {f for v in verts for f in v.link_faces}:
        f.material_index = mat_idx
        f.smooth = True
        for loop in f.loops:
            co = loop.vert.co
            if radial_top_uv:
                u = 0.5 + (co.x - b_pos.x) / max(0.01, 2.0 * max(r_bot, r_top))
                v = 0.5 + (co.y - b_pos.y) / max(0.01, 2.0 * max(r_bot, r_top))
                loop[uv_layer].uv = (u, v)
            else:
                loop[uv_layer].uv = (
                    0.5 + (co.x - b_pos.x) / max(0.01, 2.0 * max(r_bot, r_top)),
                    (co.z - (b_pos.z - height * 0.5)) / max(0.01, height),
                )
            if col_layer is not None:
                loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)


def add_lathe_u(bm, uv_layer, mat_idx: int, base_u: Vector, profile_ry: list[tuple[float, float]],
                segs: int = 48, col_layer=None, outline_alpha: float = 1.0, radial_cap_uv: bool = False,
                cap_bottom: bool = True, cap_top: bool = True):
    """Revolves a smooth radial profile [(radius, y_offset), ...] around vertical axis at base_u."""
    rings = []
    max_r = max(1e-4, max(r for r, _ in profile_ry))
    for r, dy in profile_ry:
        ring = []
        for s in range(segs):
            ang = s * (2.0 * math.pi / segs)
            p_u = Vector((base_u.x + math.cos(ang) * r, base_u.y + dy, base_u.z + math.sin(ang) * r))
            ring.append(bm.verts.new(u2b(p_u.x, p_u.y, p_u.z)))
        rings.append(ring)

    created_faces = []
    n_rings = len(rings)
    for ri in range(n_rings - 1):
        v0_uv = ri / max(1, n_rings - 1)
        v1_uv = (ri + 1) / max(1, n_rings - 1)
        for s in range(segs):
            sn = (s + 1) % segs
            face = bm.faces.new([rings[ri][s], rings[ri + 1][s], rings[ri + 1][sn], rings[ri][sn]])
            face.material_index = mat_idx
            face.smooth = True
            uvs = [(s / segs, v0_uv), (s / segs, v1_uv), ((s + 1) / segs, v1_uv), ((s + 1) / segs, v0_uv)]
            for li, loop in enumerate(face.loops):
                loop[uv_layer].uv = uvs[li]
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
            created_faces.append(face)

    if cap_bottom and profile_ry[0][0] > 1e-4:
        bot = bm.faces.new(rings[0])
        bot.material_index = mat_idx
        bot.smooth = False
        for loop in bot.loops:
            if radial_cap_uv:
                pu = b2u(loop.vert.co)
                loop[uv_layer].uv = (0.5 + (pu.x - base_u.x) / (2.0 * max_r), 0.5 + (pu.z - base_u.z) / (2.0 * max_r))
            else:
                loop[uv_layer].uv = (0.5, 0.0)
            if col_layer is not None:
                loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
        created_faces.append(bot)
    if cap_top and profile_ry[-1][0] > 1e-4:
        top = bm.faces.new(list(reversed(rings[-1])))
        top.material_index = mat_idx
        top.smooth = True
        for loop in top.loops:
            if radial_cap_uv:
                pu = b2u(loop.vert.co)
                loop[uv_layer].uv = (0.5 + (pu.x - base_u.x) / (2.0 * max_r), 0.5 + (pu.z - base_u.z) / (2.0 * max_r))
            else:
                loop[uv_layer].uv = (0.5, 1.0)
            if col_layer is not None:
                loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
        created_faces.append(top)

    if created_faces:
        bmesh.ops.recalc_face_normals(bm, faces=created_faces)


def orient_face_normal_bl(face, desired_dir_bl: Vector):
    face.normal_update()
    if face.normal.dot(desired_dir_bl) < 0.0:
        face.normal_flip()


def eval_catmull_rom(pts: list[Vector], subdivisions: int) -> list[Vector]:
    if len(pts) < 2:
        return pts
    out = []
    padded = [pts[0]] + list(pts) + [pts[-1]]
    for i in range(1, len(padded) - 2):
        p0, p1, p2, p3 = padded[i - 1], padded[i], padded[i + 1], padded[i + 2]
        steps = subdivisions if i < len(padded) - 3 else subdivisions + 1
        for s in range(steps):
            t = s / subdivisions
            t2, t3 = t * t, t * t * t
            pt = 0.5 * (
                (2.0 * p1)
                + (-p0 + p2) * t
                + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
                + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3
            )
            out.append(pt)
    return out


def add_curved_tube_u(
    bm, uv_layer, mat_idx: int, points_u: list[Vector], radii: list[float],
    segs: int = 16, cap_end: bool = False, uv_box=(0.0, 0.0, 1.0, 1.0),
    col_layer=None, outline_alpha: float = 1.0,
):
    """Sweeps a smooth circular cross-section along an organic 3D curve with outward-facing normals."""
    rings = []
    for i, pt_u in enumerate(points_u):
        if i == 0:
            tan_u = (points_u[1] - points_u[0]).normalized()
        elif i == len(points_u) - 1:
            tan_u = (points_u[-1] - points_u[-2]).normalized()
        else:
            tan_u = (points_u[i + 1] - points_u[i - 1]).normalized()
        up_ref = Vector((0, 0, 1)) if abs(tan_u.z) < 0.92 else Vector((1, 0, 0))
        binorm_u = tan_u.cross(up_ref).normalized()
        norm_u = binorm_u.cross(tan_u).normalized()
        r = radii[i]
        ring = []
        for s in range(segs):
            ang = s * (2.0 * math.pi / segs)
            p_u = pt_u + (norm_u * math.cos(ang) + binorm_u * math.sin(ang)) * r
            ring.append(bm.verts.new(u2b(p_u.x, p_u.y, p_u.z)))
        rings.append(ring)

    u0, v0_box, u1, v1_box = uv_box
    u_mid = 0.5 * (u0 + u1)
    v_mid = 0.5 * (v0_box + v1_box)
    created_faces = []
    for i in range(len(rings) - 1):
        t0 = i / max(1, len(rings) - 1)
        t1 = (i + 1) / max(1, len(rings) - 1)
        va = v0_box + t0 * (v1_box - v0_box)
        vb = v0_box + t1 * (v1_box - v0_box)
        for s in range(segs):
            sn = (s + 1) % segs
            ua = u0 + (s / segs) * (u1 - u0)
            ub = u0 + ((s + 1) / segs) * (u1 - u0)
            f = bm.faces.new([rings[i][s], rings[i + 1][s], rings[i + 1][sn], rings[i][sn]])
            f.material_index = mat_idx
            f.smooth = True
            uvs = [(ua, va), (ua, vb), (ub, vb), (ub, va)]
            for li, loop in enumerate(f.loops):
                loop[uv_layer].uv = uvs[li]
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
            created_faces.append(f)
    if cap_end and len(rings) > 0:
        for ring_verts in (rings[0], list(reversed(rings[-1]))):
            fc = bm.faces.new(ring_verts)
            fc.material_index = mat_idx
            fc.smooth = True
            for loop in fc.loops:
                loop[uv_layer].uv = (u_mid, v_mid)
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
            created_faces.append(fc)

    if created_faces:
        bmesh.ops.recalc_face_normals(bm, faces=created_faces)


def add_sphere_u(bm, uv_layer, mat_idx: int, center_u: Vector, radii_u: Vector, subdiv: int = 3,
                 rot_euler_deg=(0, 0, 0), uv_box=(0.0, 0.0, 0.5, 0.5), col_layer=None, outline_alpha: float = 1.0):
    b_pos = u2b(center_u.x, center_u.y, center_u.z)
    rot_m = Euler([math.radians(a) for a in rot_euler_deg], "XYZ").to_matrix().to_4x4()
    scale_m = Matrix.Diagonal((radii_u.x, radii_u.z, radii_u.y, 1.0))
    xform = Matrix.Translation(b_pos) @ rot_m @ scale_m
    ret = bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0, matrix=xform)
    u0, v0, u1, v1 = uv_box
    for f in {f for v in ret["verts"] for f in v.link_faces}:
        f.material_index = mat_idx
        f.smooth = True
        for loop in f.loops:
            co = loop.vert.co
            dx = (co.x - b_pos.x) / max(1e-4, radii_u.x)
            dz_u = (co.z - b_pos.z) / max(1e-4, radii_u.y)
            u = u0 + (0.5 + dx * 0.4) * (u1 - u0)
            v = v0 + (0.5 + dz_u * 0.4) * (v1 - v0)
            loop[uv_layer].uv = (u, v)
            if col_layer is not None:
                loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)


def add_solid_arched_leaf_u(bm, uv_layer, col_layer, mat_idx: int, root_u: Vector, yaw_deg: float, pitch_deg: float,
                            length: float, max_width: float):
    """Builds a closed watertight solidified curved botanical leaf blade with perimeter thickness edges."""
    yaw = math.radians(yaw_deg)
    pitch = math.radians(pitch_deg)
    dir_x, dir_z = math.cos(yaw), math.sin(yaw)
    side_x, side_z = -math.sin(yaw), math.cos(yaw)

    segs = 8
    rows_top = []
    rows_bot = []
    thickness = 0.0022
    for i in range(segs + 1):
        t = i / segs
        width_env = (math.sin(t * math.pi) ** 0.72) * (1.0 - 0.14 * t)
        w = max(0.0012, max_width * 0.5 * width_env)
        arch_y = math.sin(t * math.pi * 0.85) * length * 0.24 * math.sin(pitch) - (t ** 2) * length * 0.18
        dist_r = t * length * math.cos(pitch * 0.5)
        cx = root_u.x + dir_x * dist_r
        cy = root_u.y + arch_y + t * length * 0.38 * math.sin(pitch)
        cz = root_u.z + dir_z * dist_r
        rows_top.append((
            bm.verts.new(u2b(cx - side_x * w, cy + w * 0.16, cz - side_z * w)),
            bm.verts.new(u2b(cx, cy, cz)),
            bm.verts.new(u2b(cx + side_x * w, cy + w * 0.16, cz + side_z * w)),
            t,
        ))
        rows_bot.append((
            bm.verts.new(u2b(cx - side_x * w, cy + w * 0.16 - thickness, cz - side_z * w)),
            bm.verts.new(u2b(cx, cy - thickness * 1.15, cz)),
            bm.verts.new(u2b(cx + side_x * w, cy + w * 0.16 - thickness, cz + side_z * w)),
            t,
        ))

    created = []
    for i in range(segs):
        l0, m0, r0, t0 = rows_top[i]
        l1, m1, r1, t1 = rows_top[i + 1]
        bl0, bm0, br0, _ = rows_bot[i]
        bl1, bm1, br1, _ = rows_bot[i + 1]
        for (face_v, uvs, want_dir) in [
            ([l0, m0, m1, l1], [(0.05, t0), (0.50, t0), (0.50, t1), (0.05, t1)], Vector((0.0, 0.0, 1.0))),
            ([m0, r0, r1, m1], [(0.50, t0), (0.95, t0), (0.95, t1), (0.50, t1)], Vector((0.0, 0.0, 1.0))),
            ([bl1, bm1, bm0, bl0], [(0.05, t1), (0.50, t1), (0.50, t0), (0.05, t0)], Vector((0.0, 0.0, -1.0))),
            ([bm1, br1, br0, bm0], [(0.50, t1), (0.95, t1), (0.95, t0), (0.50, t0)], Vector((0.0, 0.0, -1.0))),
            # Side perimeter solid walls
            ([l0, l1, bl1, bl0], [(0.04, t0), (0.04, t1), (0.04, t1), (0.04, t0)], None),
            ([r1, r0, br0, br1], [(0.96, t1), (0.96, t0), (0.96, t0), (0.96, t1)], None),
        ]:
            f = bm.faces.new(face_v)
            f.material_index = mat_idx
            f.smooth = True
            if want_dir is not None:
                orient_face_normal_bl(f, want_dir)
            for li, loop in enumerate(f.loops):
                loop[uv_layer].uv = uvs[li]
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, 0.55)
            created.append(f)

    # Cap root & tip edges
    for end_row_t, end_row_b in ((rows_top[0], rows_bot[0]), (rows_top[-1], rows_bot[-1])):
        for f_verts in ([end_row_t[0], end_row_t[1], end_row_b[1], end_row_b[0]], [end_row_t[1], end_row_t[2], end_row_b[2], end_row_b[1]]):
            fc = bm.faces.new(f_verts)
            fc.material_index = mat_idx
            fc.smooth = True
            for loop in fc.loops:
                loop[uv_layer].uv = (0.5, 0.1)
                if col_layer is not None:
                    loop[col_layer] = (1.0, 1.0, 1.0, 0.45)
            created.append(fc)
    bmesh.ops.recalc_face_normals(bm, faces=created)


def add_quad_u(bm, uv_layer, mat_idx: int, v0_u: Vector, v1_u: Vector, v2_u: Vector, v3_u: Vector,
               uv_min=(0.0, 0.0), uv_max=(1.0, 1.0), col_layer=None, outline_alpha: float = 1.0):
    vs = [bm.verts.new(u2b(p.x, p.y, p.z)) for p in (v0_u, v1_u, v2_u, v3_u)]
    f = bm.faces.new(vs)
    f.material_index = mat_idx
    f.smooth = False
    uvs = [(uv_min[0], uv_min[1]), (uv_max[0], uv_min[1]), (uv_max[0], uv_max[1]), (uv_min[0], uv_max[1])]
    for li, loop in enumerate(f.loops):
        loop[uv_layer].uv = uvs[li]
        if col_layer is not None:
            loop[col_layer] = (1.0, 1.0, 1.0, outline_alpha)
    return f


def create_mesh_obj(name: str, bm, materials: list, parent=None, loc_u: Vector | None = None):
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    for m in materials:
        obj.data.materials.append(m)
    if parent is not None:
        obj.parent = parent
    if loc_u is not None:
        obj.location = u2b(loc_u.x, loc_u.y, loc_u.z)
    return obj


def build_voxel_welded_plushie(mat_plush_atlas, mat_plush_mint, stage_root):
    """
    Constructs Prop_Plushie as a SINGLE continuous watertight manifold mesh via Blender Voxel Remesh + Smooth,
    eliminating internal intersecting-sphere black outline seams, with crisp atlas UVs and vertex-color
    outline suppression along limb/neck/ear creases.
    """
    parts = []

    def make_temp_part(name: str, builder_fn):
        bm_t = bmesh.new()
        builder_fn(bm_t)
        m = bpy.data.meshes.new(name)
        bm_t.to_mesh(m)
        bm_t.free()
        o = bpy.data.objects.new(name, m)
        bpy.context.collection.objects.link(o)
        parts.append(o)
        return o

    # Plump pear-shaped body + round head
    make_temp_part("plush_body", lambda bm_t: bmesh.ops.create_icosphere(
        bm_t, subdivisions=4, radius=1.0,
        matrix=Matrix.Translation(u2b(0.0, 0.050, 0.0)) @ Matrix.Diagonal((0.056, 0.050, 0.054, 1.0)),
    ))
    make_temp_part("plush_head", lambda bm_t: bmesh.ops.create_icosphere(
        bm_t, subdivisions=4, radius=1.0,
        matrix=Matrix.Translation(u2b(0.0, 0.130, 0.004)) @ Matrix.Diagonal((0.065, 0.058, 0.059, 1.0)),
    ))

    # Sculpted rounded floppy ears (smooth interpolated curve, tapered capsule tips)
    for sgn, droopy in ((-1.0, 1.0), (1.0, 0.72)):
        def build_ear(bm_t, sgn=sgn, droopy=droopy):
            ctrl = [
                Vector((sgn * 0.032, 0.168, -0.004)),
                Vector((sgn * 0.052, 0.214, -0.006)),
                Vector((sgn * 0.068, 0.218 - 0.012 * droopy, 0.004)),
                Vector((sgn * 0.077, 0.186 - 0.020 * droopy, 0.018)),
                Vector((sgn * 0.075, 0.155 - 0.024 * droopy, 0.025)),
            ]
            pts = eval_catmull_rom(ctrl, 6)
            rads = []
            for idx in range(len(pts)):
                t = idx / max(1, len(pts) - 1)
                r = 0.017 * (1.0 - 0.15 * t) + 0.006 * math.sin(t * math.pi)
                if t > 0.85:
                    r *= max(0.28, (1.0 - (t - 0.85) / 0.15 * 0.72))
                rads.append(r)
            uv_t = bm_t.loops.layers.uv.verify()
            add_curved_tube_u(bm_t, uv_t, 0, pts, rads, segs=18, cap_end=True)
            # Rounded ear tip cap sphere
            add_sphere_u(bm_t, uv_t, 0, pts[-1], Vector((rads[-1] * 1.15, rads[-1] * 1.15, rads[-1] * 1.15)), subdiv=3)

        make_temp_part(f"plush_ear_{sgn}", build_ear)

    # Stubby arms & seated paws
    for sgn in (-1.0, 1.0):
        make_temp_part(f"plush_arm_{sgn}", lambda bm_t, sgn=sgn: bmesh.ops.create_icosphere(
            bm_t, subdivisions=3, radius=1.0,
            matrix=Matrix.Translation(u2b(sgn * 0.048, 0.064, 0.028))
            @ Euler((math.radians(24), math.radians(sgn * 20), 0.0), "XYZ").to_matrix().to_4x4()
            @ Matrix.Diagonal((0.018, 0.022, 0.019, 1.0)),
        ))
        make_temp_part(f"plush_foot_{sgn}", lambda bm_t, sgn=sgn: bmesh.ops.create_icosphere(
            bm_t, subdivisions=3, radius=1.0,
            matrix=Matrix.Translation(u2b(sgn * 0.033, 0.015, 0.043))
            @ Euler((0.0, math.radians(sgn * 14), 0.0), "XYZ").to_matrix().to_4x4()
            @ Matrix.Diagonal((0.020, 0.026, 0.015, 1.0)),
        ))

    # Join all body parts into one object
    bpy.ops.object.select_all(action="DESELECT")
    for o in parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    plush_body_obj = bpy.context.view_layer.objects.active

    # Voxel Remesh into a single continuous watertight manifold mesh + Smooth + Decimate
    mod_remesh = plush_body_obj.modifiers.new(name="VoxelWeld", type="REMESH")
    mod_remesh.mode = "VOXEL"
    mod_remesh.voxel_size = 0.0024
    mod_remesh.use_smooth_shade = True

    mod_smooth = plush_body_obj.modifiers.new(name="VelvetSmooth", type="SMOOTH")
    mod_smooth.factor = 0.50
    mod_smooth.iterations = 5

    mod_dec = plush_body_obj.modifiers.new(name="CleanDecimate", type="DECIMATE")
    mod_dec.ratio = 0.42

    bpy.ops.object.convert(target="MESH")

    # Project crisp UVs onto plush_atlas.png & bake crease outline suppression into COLOR_0.a
    me = plush_body_obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    uv_layer = bm.loops.layers.uv.verify()
    col_layer = ensure_color_layer(bm)

    # Junction centers in Unity local space where limbs/ears/head meet body (suppress inner crease lines!)
    crease_centers = [
        (Vector((0.0, 0.086, 0.0)), 0.046),     # neck seam
        (Vector((-0.044, 0.064, 0.020)), 0.026), # arm L
        (Vector((0.044, 0.064, 0.020)), 0.026),  # arm R
        (Vector((-0.031, 0.018, 0.032)), 0.024), # foot L
        (Vector((0.031, 0.018, 0.032)), 0.024),  # foot R
        (Vector((-0.036, 0.172, -0.003)), 0.024),# ear L root
        (Vector((0.036, 0.172, -0.003)), 0.024), # ear R root
    ]

    bm.faces.ensure_lookup_table()
    bm.normal_update()
    for f in bm.faces:
        f.material_index = 0
        f.smooth = True
        pc = b2u(f.calc_center_median())
        fn = b2u(f.normal).normalized()
        # Classify per-face (centroid + normal) so zero triangles straddle atlas quadrants
        head_r2 = (pc.x / 0.067) ** 2 + ((pc.y - 0.130) / 0.060) ** 2 + ((pc.z - 0.004) / 0.061) ** 2
        if 0.090 <= pc.y <= 0.180 and pc.z > 0.022 and abs(pc.x) < 0.052 and fn.z > 0.25:
            quad = "face"
        elif head_r2 > 1.04 and pc.y > 0.125 and abs(pc.x) > 0.035 and pc.z > -0.008 and fn.z > 0.10:
            quad = "ear_pink"
        elif pc.y < 0.030 and pc.z > 0.024 and abs(pc.x) > 0.014:
            quad = "caramel"
        else:
            quad = "cream"

        for loop in f.loops:
            pu = b2u(loop.vert.co)
            if quad == "face":
                fx = 0.5 + (pu.x / 0.132)
                fy = 0.5 + ((pu.y - 0.130) / 0.118)
                u = max(0.02, min(0.48, fx * 0.50))
                v = 0.50 + max(0.02, min(0.48, fy * 0.50))
            elif quad == "ear_pink":
                u, v = 0.75, 0.75
            elif quad == "caramel":
                u, v = 0.75, 0.25
            else:
                u, v = 0.22, 0.22
            loop[uv_layer].uv = (u, v)

            # Vertex-color outline suppression near limb/neck/ear creases
            out_w = 0.85
            for cc, rad in crease_centers:
                d = (pu - cc).length
                if d < rad:
                    t = d / rad
                    out_w = min(out_w, 0.10 + 0.75 * (t * t))
            # Also suppress outlines across the flat front face center so face painting stays clean
            if 0.095 <= pu.y <= 0.172 and pu.z > 0.038 and abs(pu.x) < 0.045:
                out_w = min(out_w, 0.12)
            loop[col_layer] = (1.0, 1.0, 1.0, out_w)

    # Add separate mint ribbon collar + bow submesh (material slot 1) with clean subtle outline
    add_lathe_u(
        bm, uv_layer, 1, Vector((0.0, 0.077, 0.001)),
        [(0.049, 0.0), (0.052, 0.004), (0.050, 0.011), (0.046, 0.015)],
        segs=28, col_layer=col_layer, outline_alpha=0.25,
    )
    add_sphere_u(bm, uv_layer, 1, Vector((-0.018, 0.084, 0.049)), Vector((0.015, 0.011, 0.008)), subdiv=3, rot_euler_deg=(0, 18, 12), col_layer=col_layer, outline_alpha=0.25)
    add_sphere_u(bm, uv_layer, 1, Vector((0.018, 0.084, 0.049)), Vector((0.015, 0.011, 0.008)), subdiv=3, rot_euler_deg=(0, -18, -12), col_layer=col_layer, outline_alpha=0.25)
    add_sphere_u(bm, uv_layer, 1, Vector((0.0, 0.084, 0.052)), Vector((0.007, 0.007, 0.007)), subdiv=2, col_layer=col_layer, outline_alpha=0.25)

    plush_body_obj.name = "Prop_Plushie"
    me.name = "Prop_Plushie"
    me.materials.clear()
    me.materials.append(mat_plush_atlas)
    me.materials.append(mat_plush_mint)
    bm.to_mesh(me)
    bm.free()

    plush_body_obj.parent = stage_root
    plush_body_obj.location = u2b(*dc.PLUSHIE_POS_U)
    plush_body_obj.rotation_euler = Euler((0.0, 0.0, math.radians(16.0)), "XYZ")
    return plush_body_obj


def load_desk_props_manifest() -> dict:
    if not os.path.exists(DESK_PROPS_BAKE_MANIFEST):
        return {}
    try:
        with open(DESK_PROPS_BAKE_MANIFEST, "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception as exc:
        print(f"[CozyStudyDesk] Warning: failed to load desk props manifest: {exc}")
        return {}


def import_baked_prop_to_bmesh(glb_path: str):
    """Imports a baked low-poly TRELLIS.2 prop GLB and returns a clean BMesh in Blender local coordinates."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=glb_path)
    new_objs = [o for o in bpy.data.objects if o not in before]
    mesh_objs = [o for o in new_objs if o.type == "MESH"]
    empties = [o for o in new_objs if o.type != "MESH"]
    if not mesh_objs:
        for e in empties:
            bpy.data.objects.remove(e, do_unlink=True)
        raise RuntimeError(f"No mesh found in baked prop GLB: {glb_path}")

    bpy.ops.object.select_all(action="DESELECT")
    for o in mesh_objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = mesh_objs[0]
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(mesh_objs) > 1:
        bpy.ops.object.join()
    tmp_obj = bpy.context.view_layer.objects.active
    for e in empties:
        if e.name in bpy.data.objects:
            bpy.data.objects.remove(e, do_unlink=True)

    bm = bmesh.new()
    bm.from_mesh(tmp_obj.data)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    mesh_data = tmp_obj.data
    bpy.data.objects.remove(tmp_obj, do_unlink=True)
    if mesh_data.users == 0:
        bpy.data.meshes.remove(mesh_data)
    return bm


def append_bmesh_into(dst_bm, dst_uv, dst_col, src_bm, mat_idx: int, outline_fn):
    src_uv = src_bm.loops.layers.uv.verify()
    vmap = {}
    for sv in src_bm.verts:
        vmap[sv.index] = dst_bm.verts.new(sv.co.copy())
    for sf in src_bm.faces:
        try:
            nf = dst_bm.faces.new([vmap[v.index] for v in sf.verts])
            nf.material_index = mat_idx
            nf.smooth = True
            for lp_s, lp_d in zip(sf.loops, nf.loops):
                lp_d[dst_uv].uv = lp_s[src_uv].uv.copy()
                if dst_col is not None:
                    lp_d[dst_col] = (1.0, 1.0, 1.0, float(outline_fn(lp_d.vert.co)))
        except ValueError:
            pass


def _bm_bounds(bm):
    xs = [v.co.x for v in bm.verts]
    ys = [v.co.y for v in bm.verts]
    zs = [v.co.z for v in bm.verts]
    mn = Vector((min(xs), min(ys), min(zs)))
    mx = Vector((max(xs), max(ys), max(zs)))
    return mn, mx, 0.5 * (mn + mx), mx - mn


def _bm_transform(bm, mat4: Matrix):
    for v in bm.verts:
        v.co = mat4 @ v.co


def build_trellis_saucer_into_bm(bm_dst, uv_dst, col_dst, prop_info: dict, mat_idx: int = 0) -> bool:
    glb = prop_info.get("baked_glb", "")
    if not glb or not os.path.exists(glb):
        return False
    sbm = import_baked_prop_to_bmesh(glb)
    mn, mx, ctr, dims = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation(-ctr))
    # Shortest axis = vertical Z (saucer thickness!)
    if dims.y < dims.z * 0.85 and dims.y <= dims.x:
        _bm_transform(sbm, Matrix.Rotation(math.radians(90.0), 4, "X"))
    elif dims.x < dims.z * 0.85 and dims.x <= dims.y:
        _bm_transform(sbm, Matrix.Rotation(math.radians(90.0), 4, "Y"))
    mn, mx, ctr, dims = _bm_bounds(sbm)
    # Orient concave dish opening upward (+Z): check outer rim Z average vs inner center Z average
    r_max = max(dims.x, dims.y, 1e-4) * 0.5
    outer_zs = [v.co.z for v in sbm.verts if math.hypot(v.co.x - ctr.x, v.co.y - ctr.y) > r_max * 0.72]
    inner_zs = [v.co.z for v in sbm.verts if math.hypot(v.co.x - ctr.x, v.co.y - ctr.y) < r_max * 0.35]
    if outer_zs and inner_zs and (sum(outer_zs) / len(outer_zs)) < (sum(inner_zs) / len(inner_zs)):
        _bm_transform(sbm, Matrix.Rotation(math.radians(180.0), 4, "X"))
        mn, mx, ctr, dims = _bm_bounds(sbm)

    # Fit precisely to radius 0.076m (diameter 0.152m), height 0.0155m, bottom grounded at z=0.000
    s_xy = 0.152 / max(dims.x, dims.y, 1e-4)
    s_z = 0.0155 / max(dims.z, 1e-4)
    _bm_transform(sbm, Matrix.Diagonal((s_xy, s_xy, s_z, 1.0)))
    mn, mx, ctr, _ = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation((-ctr.x, -ctr.y, -mn.z)))

    bmesh.ops.triangulate(sbm, faces=sbm.faces[:])
    append_bmesh_into(
        bm_dst, uv_dst, col_dst, sbm, mat_idx,
        outline_fn=lambda co: 0.30 if math.hypot(co.x, co.y) > 0.058 else 0.08,
    )
    sbm.free()
    print("[CozyStudyDesk] Integrated TRELLIS.2 Prop_Saucer (152mm snowflake porcelain saucer)")
    return True


def build_trellis_teacup_into_bm(bm_dst, uv_dst, col_dst, prop_info: dict, mat_cup_idx: int = 0, mat_tea_idx: int = 1) -> bool:
    glb = prop_info.get("baked_glb", "")
    if not glb or not os.path.exists(glb):
        return False
    sbm = import_baked_prop_to_bmesh(glb)
    mn, mx, ctr, dims = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation(-ctr))

    # Ensure open cup rim faces +Z (top ring wider than bottom footed base!)
    top_r = [math.hypot(v.co.x, v.co.y) for v in sbm.verts if v.co.z > dims.z * 0.28]
    bot_r = [math.hypot(v.co.x, v.co.y) for v in sbm.verts if v.co.z < -dims.z * 0.28]
    if top_r and bot_r and (sum(top_r) / len(top_r)) < (sum(bot_r) / len(bot_r)) * 0.92:
        _bm_transform(sbm, Matrix.Rotation(math.radians(180.0), 4, "X"))
        mn, mx, ctr, dims = _bm_bounds(sbm)

    # Detect cup body axis vs protruding ear handle in mid-Z band, rotate handle strictly toward -X Blender (+X Unity!)
    mid_vs = [v.co for v in sbm.verts if mn.z + 0.20 * dims.z <= v.co.z <= mn.z + 0.85 * dims.z]
    # Cup body centroid approximated from top rim ring (excluding handle!)
    rim_vs = [v.co for v in sbm.verts if v.co.z > mx.z - 0.16 * dims.z]
    cx_cup = sum(p.x for p in rim_vs) / max(1, len(rim_vs)) if rim_vs else ctr.x
    cy_cup = sum(p.y for p in rim_vs) / max(1, len(rim_vs)) if rim_vs else ctr.y
    r_rims = sorted(math.hypot(p.x - cx_cup, p.y - cy_cup) for p in rim_vs) if rim_vs else [0.5 * min(dims.x, dims.y)]
    r_cup_raw = r_rims[int(len(r_rims) * 0.72)] if r_rims else 0.5 * min(dims.x, dims.y)

    handle_pts = [p for p in mid_vs if math.hypot(p.x - cx_cup, p.y - cy_cup) > r_cup_raw * 1.15]
    if handle_pts:
        hx = sum(p.x - cx_cup for p in handle_pts) / len(handle_pts)
        hy = sum(p.y - cy_cup for p in handle_pts) / len(handle_pts)
        cur_ang = math.atan2(hy, hx)
        # Rotate handle to point along -X Blender (angle = pi -> +X Unity screen-left for Sip_Tea right-hand grip!)
        rot_z = math.pi - cur_ang
        _bm_transform(sbm, Matrix.Translation((-cx_cup, -cy_cup, 0.0)))
        _bm_transform(sbm, Matrix.Rotation(rot_z, 4, "Z"))
        mn, mx, ctr, dims = _bm_bounds(sbm)
        rim_vs = [v.co for v in sbm.verts if v.co.z > mx.z - 0.16 * dims.z]
        r_rims = sorted(math.hypot(p.x, p.y) for p in rim_vs) if rim_vs else [r_cup_raw]
        r_cup_raw = r_rims[int(len(r_rims) * 0.72)] if r_rims else r_cup_raw

    # Scale cup bowl radius to 0.0445m (89mm diameter) & height to 0.066m (exact match for SippingTea + steam!)
    s_xy = 0.0445 / max(1e-4, r_cup_raw)
    s_z = 0.066 / max(1e-4, dims.z)
    _bm_transform(sbm, Matrix.Diagonal((s_xy, s_xy, s_z, 1.0)))
    mn, mx, _, _ = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation((0.0, 0.0, -mn.z)))

    # Measure inner top rim radius at z ~ 0.056m for flush translucent amber sencha tea disc
    upper_r = sorted(math.hypot(v.co.x, v.co.y) for v in sbm.verts if v.co.z >= 0.048 and v.co.x > -0.048)
    r_tea = max(0.028, min(0.037, (upper_r[int(len(upper_r) * 0.25)] * 0.92) if upper_r else 0.035))

    append_bmesh_into(
        bm_dst, uv_dst, col_dst, sbm, mat_cup_idx,
        # Delicate gold handle (x < -0.044) & upper inner cup get whisper-thin outlines so gold handle never turns black!
        outline_fn=lambda co: 0.14 if co.x < -0.044 else (0.24 if (math.hypot(co.x, co.y) > 0.039 or co.z < 0.015) else 0.06),
    )
    sbm.free()

    # Translucent warm amber sencha tea liquid surface disc cleanly inside hollow teacup (slot 1)
    add_lathe_u(
        bm_dst, uv_dst, mat_tea_idx, Vector((0.0, 0.0, 0.0)),
        [(r_tea * 0.96, 0.0565), (r_tea, 0.0580)],
        segs=48, col_layer=col_dst, outline_alpha=0.0, radial_cap_uv=True, cap_bottom=False, cap_top=True,
    )
    # Triangulate Prop_Teacup so Blender glTF exports exact MikkTSpace TANGENT attributes for the porcelain normal map!
    bmesh.ops.triangulate(bm_dst, faces=bm_dst.faces[:])
    print(f"[CozyStudyDesk] Integrated TRELLIS.2 Prop_Teacup (h=66mm, handle=+X Unity, tea_r={r_tea*1000:.1f}mm)")
    return True


def build_trellis_plushie_obj(prop_info: dict, stage_root):
    glb = prop_info.get("baked_glb", "")
    if not glb or not os.path.exists(glb):
        return None
    sbm = import_baked_prop_to_bmesh(glb)
    mn, mx, ctr, dims = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation(-ctr))

    yaw_deg = float(prop_info.get("yaw_offset_deg", 0.0))
    if abs(yaw_deg) > 1e-3:
        _bm_transform(sbm, Matrix.Rotation(math.radians(yaw_deg), 4, "Z"))
        mn, mx, ctr, dims = _bm_bounds(sbm)

    # Scale uniformly to cozy chibi height ~0.192m (clamped width <= 0.168m) sitting flat at z=0.000
    s_uni = 0.192 / max(1e-4, dims.z)
    if dims.x * s_uni > 0.168:
        s_uni = 0.168 / max(1e-4, dims.x)
    _bm_transform(sbm, Matrix.Diagonal((s_uni, s_uni, s_uni, 1.0)))
    mn, mx, ctr, _ = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation((-ctr.x, -ctr.y, -mn.z)))

    mat_plush = make_mat(
        "Mat_Plush_ShibaMascot",
        (1.0, 1.0, 1.0, 1.0),
        tex_path=prop_info.get("albedo_delit"),
        normal_path=prop_info.get("normal_clean"),
    )

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    bmesh.ops.triangulate(sbm, faces=sbm.faces[:])
    append_bmesh_into(
        bm, uv, col, sbm, 0,
        # Suppress interior crease outlines across front chibi face, forehead, inner ears & neck so plushie stays silky clean!
        outline_fn=lambda co: 0.14 if (co.y < -0.012 and 0.065 <= co.z <= 0.185 and abs(co.x) < 0.068) else 0.34,
    )
    sbm.free()

    obj = create_mesh_obj("Prop_Plushie", bm, [mat_plush], stage_root, loc_u=Vector(dc.PLUSHIE_POS_U))
    obj.rotation_euler = Euler((0.0, 0.0, math.radians(16.0)), "XYZ")
    print(f"[CozyStudyDesk] Integrated TRELLIS.2 Prop_Plushie (h={(mx.z - mn.z)*1000:.0f}mm chibi Shiba mascot, yaw={yaw_deg:.0f} deg)")
    return obj


def build_trellis_cad_pedestal_into_bm(bm_dst, uv_dst, col_dst, prop_info: dict, mat_idx: int = 0, diameter: float = 0.148, height: float = 0.028) -> bool:
    glb = prop_info.get("baked_glb", "")
    if not glb or not os.path.exists(glb):
        return False
    sbm = import_baked_prop_to_bmesh(glb)
    mn, mx, ctr, dims = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation(-ctr))
    # Shortest axis = vertical Z (low-profile CAD terminal disc!)
    if dims.y < dims.z * 0.85 and dims.y <= dims.x:
        _bm_transform(sbm, Matrix.Rotation(math.radians(90.0), 4, "X"))
    elif dims.x < dims.z * 0.85 and dims.x <= dims.y:
        _bm_transform(sbm, Matrix.Rotation(math.radians(90.0), 4, "Y"))
    mn, mx, ctr, dims = _bm_bounds(sbm)

    yaw_deg = float(prop_info.get("yaw_offset_deg", 0.0))
    if abs(yaw_deg) > 1e-3:
        _bm_transform(sbm, Matrix.Rotation(math.radians(yaw_deg), 4, "Z"))
        mn, mx, ctr, dims = _bm_bounds(sbm)

    s_xy = diameter / max(dims.x, dims.y, 1e-4)
    s_z = height / max(dims.z, 1e-4)
    _bm_transform(sbm, Matrix.Diagonal((s_xy, s_xy, s_z, 1.0)))
    mn, mx, ctr, _ = _bm_bounds(sbm)
    _bm_transform(sbm, Matrix.Translation((-ctr.x, -ctr.y, -mn.z)))

    bmesh.ops.triangulate(sbm, faces=sbm.faces[:])
    append_bmesh_into(
        bm_dst, uv_dst, col_dst, sbm, mat_idx,
        outline_fn=lambda co: 0.26,
    )
    sbm.free()
    print(f"[CozyStudyDesk] Integrated TRELLIS.2 Academy CAD Terminal pedestal (d={diameter*1000:.0f}mm, h={height*1000:.0f}mm)")
    return True


def bake_desk_and_rug_contact_ao(tex_paths: dict[str, str], desk_obj, floor_rug_obj):
    """Bakes sharp local contact AO onto Desk_Body and Room_FloorAndRug diffuse maps."""
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 24
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.use_denoising = True
    try:
        scene.cycles.denoiser = "OPENIMAGEDENOISE"
    except Exception:
        pass
    if scene.world is None:
        scene.world = bpy.data.worlds.new("BakeWorld")
    scene.world.light_settings.distance = 0.75

    def bake_ao_map(obj, out_png: str, w: int, h: int, bounds_min_u: Vector, bounds_max_u: Vector,
                    composite_targets: list[tuple[int, str | None, tuple[float, float], tuple[float, float, float] | None]]):
        me = obj.data
        orig_uv_name = me.uv_layers[0].name
        uv_bake = me.uv_layers.new(name="UVBake")
        span_x = max(0.01, bounds_max_u.x - bounds_min_u.x)
        span_z = max(0.01, bounds_max_u.z - bounds_min_u.z)
        span_y = max(0.01, bounds_max_u.y - bounds_min_u.y)
        for poly in me.polygons:
            is_top_surface = poly.normal.z > 0.50
            for li in poly.loop_indices:
                vco = obj.matrix_world @ me.vertices[me.loops[li].vertex_index].co
                xu, yu, zu = -vco.x, vco.z, -vco.y
                u = max(0.02, min(0.98, (xu - bounds_min_u.x) / span_x))
                z_norm = max(0.0, min(1.0, (zu - bounds_min_u.z) / span_z))
                if is_top_surface:
                    v = 0.22 + 0.76 * z_norm
                else:
                    y_norm = max(0.0, min(1.0, (yu - bounds_min_u.y) / span_y))
                    v = 0.01 + 0.16 * y_norm
                uv_bake.data[li].uv = (u, v)

        me.uv_layers.active = uv_bake
        ao_img = bpy.data.images.new(os.path.basename(out_png) + "_raw", width=w, height=h)
        temp_nodes = []
        for mat in me.materials:
            if mat is None or not mat.use_nodes:
                continue
            nt = mat.node_tree
            img_node = nt.nodes.new("ShaderNodeTexImage")
            img_node.image = ao_img
            img_node.select = True
            nt.nodes.active = img_node
            temp_nodes.append((nt, img_node))

        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.bake(type="AO", uv_layer="UVBake", margin=6)

        ao_raw = np.array(ao_img.pixels[:], dtype=np.float32).reshape(h, w, 4)
        ao_gray = np.flipud(ao_raw[:, :, 0])
        ao_factor = np.clip(ao_gray ** 0.85, 0.24, 1.0)
        ao_tint = np.array([0.62, 0.56, 0.72], dtype=np.float32)

        for nt, node in temp_nodes:
            nt.nodes.remove(node)
        bpy.data.images.remove(ao_img)

        me.uv_layers.active = me.uv_layers[orig_uv_name]
        for mat_slot, src_tex_path, tile_xy, flat_rgb in composite_targets:
            base_canvas = np.zeros((h, w, 3), dtype=np.float32)
            if src_tex_path and os.path.exists(src_tex_path):
                tile_w = max(64, int(round(w / tile_xy[0])))
                tile_h = max(64, int(round(h / tile_xy[1])))
                tiled_one = load_image_rgb_numpy(src_tex_path, tile_w, tile_h)
                rep_x = int(math.ceil(w / tile_w))
                rep_y = int(math.ceil(h / tile_h))
                base_canvas = np.tile(tiled_one, (rep_y, rep_x, 1))[:h, :w, :]
            else:
                base_canvas[:, :, :] = np.array(flat_rgb or (180.0, 180.0, 180.0), dtype=np.float32)

            shadow_color = base_canvas * ao_tint[None, None, :]
            blended = shadow_color * (1.0 - ao_factor[:, :, None]) * 0.62 + base_canvas * (0.38 + 0.62 * ao_factor[:, :, None])
            baked_path = f"{out_png}_slot{mat_slot}.png"
            save_rgb_png_numpy(baked_path, np.clip(blended, 0, 255).astype(np.uint8))

            mat = me.materials[mat_slot]
            nt = mat.node_tree
            bsdf = nt.nodes.get("Principled BSDF")
            for n in list(nt.nodes):
                if n.type in ("TEX_IMAGE", "MAPPING", "UVMAP", "TEX_COORD"):
                    nt.nodes.remove(n)
            tex_node = nt.nodes.new("ShaderNodeTexImage")
            tex_node.image = bpy.data.images.load(baked_path)
            nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])

        target_slots = {t[0] for t in composite_targets}
        uv_main = me.uv_layers[orig_uv_name]
        for poly in me.polygons:
            if poly.material_index in target_slots:
                for li in poly.loop_indices:
                    uv_main.data[li].uv = uv_bake.data[li].uv
        me.uv_layers.remove(uv_bake)

    bake_ao_map(
        desk_obj,
        os.path.join(TEX_DIR, "baked_desk"),
        1536, 1024,
        Vector((-0.96, 0.0, 0.20)), Vector((0.96, 0.72, 0.86)),
        [
            (0, tex_paths["oak"], (2.2, 1.4), None),
            (2, None, (1.0, 1.0), (36.0, 66.0, 68.0)),
        ],
    )
    bake_ao_map(
        floor_rug_obj,
        os.path.join(TEX_DIR, "baked_floor"),
        1024, 1024,
        Vector((-2.6, -0.05, -2.5)), Vector((2.6, 0.02, 2.5)),
        [
            (0, tex_paths["floor"], (3.5, 3.5), None),
        ],
    )


def bake_full_room_gi_lightmaps(room_objs_with_tiles: list[tuple[object, tuple[float, float, float, float]]],
                                sky_obj, glass_obj, holo_objs: list):
    """
    Bakes 3 OpenImageDenoise Cycles indirect GI + AO lightmaps (Day, Sunset, Night) across ALL room
    architecture into a shared 1024x1024 UVLightmap (TEXCOORD_1) atlas, exported to both Desktop & Studio.
    """
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.use_denoising = True
    try:
        scene.cycles.denoiser = "OPENIMAGEDENOISE"
    except Exception as exc:
        print(f"[CozyStudyDesk] Warning: OPENIMAGEDENOISE fallback: {exc}")
    scene.cycles.max_bounces = 4
    scene.cycles.diffuse_bounces = 3
    scene.cycles.glossy_bounces = 1
    scene.cycles.transmission_bounces = 0
    scene.cycles.transparent_max_bounces = 2

    # 1. Assign non-overlapping UVLightmap (TEXCOORD_1) tiles onto the 5 room objects
    for obj, (u0, v0, u1, v1) in room_objs_with_tiles:
        me = obj.data
        uv_lm = me.uv_layers.get("UVLightmap") or me.uv_layers.new(name="UVLightmap")
        me.uv_layers.active = uv_lm
        uv_lm.active_render = True

        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.02, correct_aspect=True)
        bpy.ops.object.mode_set(mode="OBJECT")

        # Pack UVs tightly inside assigned disjoint tile [u0..u1, v0..v1]
        uv_lm = me.uv_layers["UVLightmap"]
        su = u1 - u0
        sv = v1 - v0
        for poly in me.polygons:
            for li in poly.loop_indices:
                uv = uv_lm.data[li].uv
                uv_lm.data[li].uv = (u0 + uv.x * su, v0 + uv.y * sv)

    # Temporarily hide Window_Skyline & Window_Glass & Holo monitors during GI light entry so window sunlight pours in cleanly
    hidden_state = []
    for o in [sky_obj, glass_obj] + holo_objs:
        if o is not None:
            hidden_state.append((o, o.hide_render))
            o.hide_render = True

    if scene.world is None:
        scene.world = bpy.data.worlds.new("GiWorld")
    scene.world.use_nodes = True
    w_nt = scene.world.node_tree
    w_bg = w_nt.nodes.get("Background")

    # Helper to create/update temporary GI bake lights
    temp_lights = []

    def add_area_light(name, loc_u: Vector, target_u: Vector, energy: float, color, size: float):
        ldata = bpy.data.lights.new(name=name, type="AREA")
        ldata.energy = energy
        ldata.color = color
        ldata.size = size
        lobj = bpy.data.objects.new(name, ldata)
        bpy.context.collection.objects.link(lobj)
        lobj.location = u2b(loc_u.x, loc_u.y, loc_u.z)
        direction = (u2b(target_u.x, target_u.y, target_u.z) - lobj.location).normalized()
        lobj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        temp_lights.append((lobj, ldata))
        return lobj

    def add_spot_light(name, loc_u: Vector, target_u: Vector, energy: float, color, spot_deg: float = 95.0):
        ldata = bpy.data.lights.new(name=name, type="SPOT")
        ldata.energy = energy
        ldata.color = color
        ldata.spot_size = math.radians(spot_deg)
        ldata.spot_blend = 0.55
        ldata.shadow_soft_size = 0.06
        lobj = bpy.data.objects.new(name, ldata)
        bpy.context.collection.objects.link(lobj)
        lobj.location = u2b(loc_u.x, loc_u.y, loc_u.z)
        direction = (u2b(target_u.x, target_u.y, target_u.z) - lobj.location).normalized()
        lobj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        temp_lights.append((lobj, ldata))
        return lobj

    def clear_temp_lights():
        for lobj, ldata in temp_lights:
            bpy.data.objects.remove(lobj, do_unlink=True)
            bpy.data.lights.remove(ldata)
        temp_lights.clear()

    gi_w, gi_h = 1024, 1024
    presets = [
        ("Day", "GI_Lightmap_Day.png"),
        ("Sunset", "GI_Lightmap_Sunset.png"),
        ("Night", "GI_Lightmap_Night.png"),
    ]

    for mode, fname in presets:
        clear_temp_lights()
        if mode == "Day":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.62, 0.76, 0.96, 1.0)
                w_bg.inputs["Strength"].default_value = 0.70
            # Bright window sky portal + angled daylight sun outside window
            add_area_light("GI_WinSky", Vector((0.0, 1.65, -2.55)), Vector((0.0, 0.90, 0.25)), 110.0, (0.86, 0.94, 1.0), 2.1)
            add_area_light("GI_Sun", Vector((-1.10, 2.35, -3.20)), Vector((0.15, 0.65, 0.35)), 165.0, (1.0, 0.95, 0.86), 0.75)
            # Subtle front room bounce so back-of-room corners stay airy anime daylight
            add_area_light("GI_RoomFill", Vector((0.0, 1.85, 2.10)), Vector((0.0, 0.90, -1.80)), 42.0, (0.88, 0.92, 1.0), 2.4)
        elif mode == "Sunset":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.65, 0.42, 0.68, 1.0)
                w_bg.inputs["Strength"].default_value = 0.50
            add_area_light("GI_WinSky", Vector((0.0, 1.60, -2.55)), Vector((0.0, 0.90, 0.25)), 88.0, (0.98, 0.64, 0.44), 2.1)
            add_area_light("GI_SunsetSun", Vector((-1.25, 1.55, -3.10)), Vector((0.20, 0.68, 0.35)), 155.0, (1.0, 0.56, 0.28), 0.75)
            add_spot_light("GI_Lamp", Vector((0.66, 0.96, 0.56)), Vector((0.10, 0.71, 0.40)), 22.0, (1.0, 0.72, 0.34), 95.0)
            add_area_light("GI_RoomFill", Vector((0.0, 1.75, 2.05)), Vector((0.0, 0.90, -1.80)), 26.0, (0.84, 0.66, 0.82), 2.4)
        else:  # Night
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.16, 0.22, 0.46, 1.0)
                w_bg.inputs["Strength"].default_value = 0.38
            add_area_light("GI_MoonWin", Vector((-0.75, 1.85, -2.65)), Vector((0.0, 0.95, 0.25)), 56.0, (0.44, 0.62, 1.0), 2.0)
            add_spot_light("GI_NightDeskLamp", Vector((0.66, 0.96, 0.56)), Vector((0.10, 0.71, 0.40)), 48.0, (1.0, 0.74, 0.36), 98.0)
            # Subtle cyan holo monitor bounce on desk & chair
            add_area_light("GI_HoloBounce", Vector((-0.45, 0.92, 0.42)), Vector((-0.25, 0.72, 0.48)), 7.5, (0.30, 0.94, 0.90), 0.40)
            add_area_light("GI_NightRoomFill", Vector((0.0, 1.80, 2.05)), Vector((0.0, 0.90, -1.80)), 18.0, (0.38, 0.48, 0.78), 2.4)

        gi_img = bpy.data.images.new(f"GI_{mode}", width=gi_w, height=gi_h, alpha=False)
        # Bake into GI_img sequentially across the 5 disjoint-tile objects
        for idx, (obj, _) in enumerate(room_objs_with_tiles):
            me = obj.data
            temp_nodes = []
            for mat in me.materials:
                if mat is None or not mat.use_nodes:
                    continue
                nt = mat.node_tree
                img_node = nt.nodes.new("ShaderNodeTexImage")
                img_node.image = gi_img
                img_node.select = True
                nt.nodes.active = img_node
                temp_nodes.append((nt, img_node))

            bpy.ops.object.select_all(action="DESELECT")
            obj.select_set(True)
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.bake(
                type="DIFFUSE",
                pass_filter={"DIRECT", "INDIRECT"},
                uv_layer="UVLightmap",
                margin=4,
                use_clear=(idx == 0),
            )

            for nt, node in temp_nodes:
                nt.nodes.remove(node)

        raw = np.array(gi_img.pixels[:], dtype=np.float32).reshape(gi_h, gi_w, 4)
        rgb = np.flipud(raw[:, :, :3])
        # Tone-compress irradiance gracefully into [0..1] sRGB-ready range preserving subtle hue & AO
        rgb = rgb / (1.0 + rgb * 0.55)
        # Edge-preserving 3x3 cross-bilateral filter (2 passes) to eliminate remaining Cycles bake speckles cleanly
        for _ in range(2):
            pad = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode="edge")
            acc = np.zeros_like(rgb)
            wsum = np.zeros((gi_h, gi_w, 1), dtype=np.float32)
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    nbr = pad[1 + dy:1 + dy + gi_h, 1 + dx:1 + dx + gi_w]
                    diff = np.sum((nbr - rgb) ** 2, axis=2, keepdims=True)
                    wt = np.exp(-diff * 32.0) * (1.0 if (dx == 0 and dy == 0) else 0.7)
                    acc += nbr * wt
                    wsum += wt
            rgb = acc / np.maximum(1e-5, wsum)
        # Gentle ambient lift so no dark corners clip to pure black in anime toon shading
        floor_lift = 0.24 if mode == "Day" else (0.18 if mode == "Sunset" else 0.14)
        rgb = np.clip(rgb * 0.88 + floor_lift, 0.0, 1.0) * 255.0
        rgb_u8 = rgb.astype(np.uint8)
        for out_dir in (ART_DIR, STUDIO_ART_DIR):
            save_rgb_png_numpy(os.path.join(out_dir, fname), rgb_u8)
        bpy.data.images.remove(gi_img)
        print(f"[CozyStudyDesk] Baked OpenImageDenoise Cycles GI Lightmap: {fname}")

    clear_temp_lights()
    for obj, _ in room_objs_with_tiles:
        me = obj.data
        if len(me.uv_layers) > 0:
            me.uv_layers.active = me.uv_layers[0]
            me.uv_layers[0].active_render = True
    for o, was_hidden in hidden_state:
        o.hide_render = was_hidden


def build_stage():
    clear_scene()
    tex = generate_prop_atlases()

    mat_floor = make_mat("Mat_Desk_FloorWalnut", tex_path=tex["floor"], tiled_uv=(3.5, 3.5))
    mat_rug = make_mat("Mat_Desk_EmeraldRug", tex_path=tex["rug"])
    mat_wall = make_mat("Mat_Desk_WallSlate", tex_path=tex["wall"])
    mat_trim = make_mat("Mat_Trim_CreamWood", (0.95, 0.94, 0.91, 1.0))
    mat_oak = make_mat("Mat_Desk_WarmOak", tex_path=tex["oak"], tiled_uv=(2.2, 1.2))
    mat_brass = make_mat("Mat_Desk_BrassGold", (0.90, 0.76, 0.42, 1.0))
    mat_desk_mat = make_mat("Mat_Desk_SageMat", (0.14, 0.26, 0.27, 1.0))
    mat_chair_fabric = make_mat("Mat_Chair_SlateTeal", (0.16, 0.23, 0.32, 1.0))
    mat_chair_accent = make_mat("Mat_Chair_EmeraldTrim", (0.24, 0.62, 0.50, 1.0))
    mat_chair_metal = make_mat("Mat_Chair_CharcoalMetal", (0.18, 0.21, 0.26, 1.0))
    mat_win_frame = make_mat("Mat_Window_CreamFrame", (0.78, 0.76, 0.74, 1.0))
    mat_win_glass = make_mat("Mat_Window_Glass", (0.68, 0.86, 1.0, 0.14), blend=True)
    mat_win_sky = make_mat("Mat_Window_Skyline", tex_path=tex["skyline"], emissive_rgb=(0.68, 0.72, 0.88), emissive_tex_path=tex["skyline"])
    mat_curtain = make_mat("Mat_Curtain_TealNavy", (0.16, 0.29, 0.38, 1.0))
    mat_books = make_mat("Mat_Books_Atlas", tex_path=tex["books"])
    mat_pages = make_mat("Mat_Book_PagesCream", (0.95, 0.91, 0.82, 1.0))
    mat_storage = make_mat("Mat_Storage_LinenBox", (0.86, 0.82, 0.74, 1.0))
    mat_crystal = make_mat("Mat_Crystal_Glass", (0.76, 0.92, 1.0, 0.48), blend=True)
    mat_art_print = make_mat("Mat_ArtPrint_Atlas", tex_path=tex["academy_art"])
    mat_fairy_glow = make_mat("Mat_FairyLight_Glow", (1.0, 0.92, 0.70, 1.0), emissive_rgb=(1.0, 0.78, 0.36))
    mat_cad_chassis = make_mat("Mat_Holo_Chassis", (0.10, 0.16, 0.22, 1.0))
    mat_holo_cad = make_mat("Mat_Holo_CadScreen", (0.78, 0.92, 0.94, 0.90), tex_path=tex["holo_cad"], emissive_rgb=(0.43, 0.90, 0.84), emissive_tex_path=tex["holo_cad"], blend=True)
    mat_holo_sub = make_mat("Mat_Holo_SubScreen", (0.78, 0.92, 0.94, 0.90), tex_path=tex["holo_sub"], emissive_rgb=(0.43, 0.86, 0.92), emissive_tex_path=tex["holo_sub"], blend=True)
    mat_holo_ring = make_mat("Mat_Holo_SubRing", (0.84, 0.94, 0.96, 0.90), tex_path=tex["holo_ring"], emissive_rgb=(0.50, 0.90, 0.86), emissive_tex_path=tex["holo_ring"], blend=True)
    mat_holo_cone = make_mat("Mat_Holo_EmitterCone", (0.32, 0.86, 0.90, 0.24), emissive_rgb=(0.30, 0.76, 0.78), blend=True)
    mat_holo_kbd = make_mat("Mat_Holo_Keyboard", (0.78, 0.92, 0.94, 0.90), tex_path=tex["holo_kbd"], emissive_rgb=(0.39, 0.84, 0.80), emissive_tex_path=tex["holo_kbd"], blend=True)
    mat_win_shaft = make_mat("Mat_Window_LightShaft", (1.0, 0.94, 0.80, 0.16), emissive_rgb=(1.0, 0.92, 0.76), blend=True)
    mat_porcelain = make_mat("Mat_Porcelain_Ivory", (0.97, 0.97, 0.99, 1.0))
    mat_tea = make_mat("Mat_Tea_Amber", (0.76, 0.42, 0.08, 0.84), blend=True)
    mat_lamp_shade = make_mat("Mat_Lamp_WarmShade", (0.74, 0.58, 0.42, 1.0), tex_path=tex["lamp_petal"], emissive_rgb=(0.22, 0.14, 0.06))
    mat_plush_atlas = make_mat("Mat_Plush_Cream", (1.0, 1.0, 1.0, 1.0), tex_path=tex["plush"])
    mat_plush_mint = make_mat("Mat_Plush_MintRibbon", (0.44, 0.88, 0.72, 1.0))
    mat_pot = make_mat("Mat_Terracotta_Pot", (0.82, 0.49, 0.34, 1.0))
    mat_soil = make_mat("Mat_Plant_Soil", (0.24, 0.17, 0.13, 1.0))
    mat_foliage = make_mat("Mat_Foliage_LushGreen", (1.0, 1.0, 1.0, 1.0), tex_path=tex["foliage"])
    mat_notebook = make_mat("Mat_Notebook_Pages", tex_path=tex["notebook"])
    mat_nb_cover = make_mat("Mat_Notebook_CoverNavy", (0.18, 0.26, 0.38, 1.0))
    mat_coaster = make_mat("Mat_Coaster_Cork", tex_path=tex["coaster"])

    stage_root = bpy.data.objects.new("CozyStudyDesk_Stage", None)
    bpy.context.collection.objects.link(stage_root)

    # 1. Floor & Medallion Rug
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_uv_box(bm, uv, 0, Vector((-2.6, -0.05, -2.5)), Vector((2.6, 0.0, 2.5)), uv_scale=(3.5, 3.5), col_layer=col, outline_alpha=0.0)
    add_cylinder_u(bm, uv, 1, Vector((0.0, 0.001, 0.12)), 1.28, 1.28, 0.006, segs=48, radial_top_uv=True, col_layer=col, outline_alpha=0.35)
    floor_rug_obj = create_mesh_obj("Room_FloorAndRug", bm, [mat_floor, mat_rug], stage_root)

    # 2. Lived-In Study Walls, Ceiling, Baseboards, Chair Rail, Crown Molding, Bookshelf Frame, Wall Shelf & Framed Prints
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    # Walls (inward normals) + ceiling
    add_quad_u(bm, uv, 0, Vector((2.5, 0.0, -2.20)), Vector((-2.5, 0.0, -2.20)), Vector((-2.5, 0.82, -2.20)), Vector((2.5, 0.82, -2.20)), (0, 0), (1.0, 0.32), col, 0.0)
    add_quad_u(bm, uv, 0, Vector((2.5, 2.38, -2.20)), Vector((-2.5, 2.38, -2.20)), Vector((-2.5, 2.72, -2.20)), Vector((2.5, 2.72, -2.20)), (0, 0), (1.0, 0.25), col, 0.0)
    add_quad_u(bm, uv, 0, Vector((-1.16, 0.82, -2.20)), Vector((-2.5, 0.82, -2.20)), Vector((-2.5, 2.38, -2.20)), Vector((-1.16, 2.38, -2.20)), (0, 0), (0.6, 0.55), col, 0.0)
    add_quad_u(bm, uv, 0, Vector((2.5, 0.82, -2.20)), Vector((1.16, 0.82, -2.20)), Vector((1.16, 2.38, -2.20)), Vector((2.5, 2.38, -2.20)), (0, 0), (0.6, 0.55), col, 0.0)
    add_quad_u(bm, uv, 0, Vector((-2.48, 0.0, -2.20)), Vector((-2.48, 0.0, 2.5)), Vector((-2.48, 2.72, 2.5)), Vector((-2.48, 2.72, -2.20)), (0, 0), (1.0, 1.0), col, 0.0)
    add_quad_u(bm, uv, 0, Vector((2.48, 0.0, 2.5)), Vector((2.48, 0.0, -2.20)), Vector((2.48, 2.72, -2.20)), Vector((2.48, 2.72, 2.5)), (0, 0), (1.0, 1.0), col, 0.0)
    # Ceiling (faces downward)
    add_quad_u(bm, uv, 4, Vector((-2.50, 2.70, -2.20)), Vector((2.50, 2.70, -2.20)), Vector((2.50, 2.70, 2.50)), Vector((-2.50, 2.70, 2.50)), (0, 0), (1.0, 1.0), col, 0.0)

    # Cream Wood Baseboards (back + side walls)
    add_uv_box(bm, uv, 4, Vector((-2.48, 0.0, -2.20)), Vector((2.48, 0.11, -2.165)), bevel_width=0.004, col_layer=col, outline_alpha=0.35, bevel_outline_alpha=0.18)
    add_uv_box(bm, uv, 4, Vector((-2.48, 0.0, -2.20)), Vector((-2.445, 0.11, 2.40)), bevel_width=0.004, col_layer=col, outline_alpha=0.35, bevel_outline_alpha=0.18)
    add_uv_box(bm, uv, 4, Vector((2.445, 0.0, -2.20)), Vector((2.48, 0.11, 2.40)), bevel_width=0.004, col_layer=col, outline_alpha=0.35, bevel_outline_alpha=0.18)

    # Chair-rail molding + Brass accent bead
    add_uv_box(bm, uv, 4, Vector((-2.48, 0.77, -2.20)), Vector((-1.20, 0.83, -2.155)), bevel_width=0.004, col_layer=col, outline_alpha=0.35, bevel_outline_alpha=0.18)
    add_uv_box(bm, uv, 4, Vector((1.20, 0.77, -2.20)), Vector((2.48, 0.83, -2.155)), bevel_width=0.004, col_layer=col, outline_alpha=0.35, bevel_outline_alpha=0.18)
    add_uv_box(bm, uv, 1, Vector((-2.48, 0.785, -2.16)), Vector((-1.22, 0.805, -2.145)), bevel_width=0.002, col_layer=col, outline_alpha=0.25)
    add_uv_box(bm, uv, 1, Vector((1.22, 0.785, -2.16)), Vector((2.48, 0.805, -2.145)), bevel_width=0.002, col_layer=col, outline_alpha=0.25)

    # Stepped Crown Molding along ceiling perimeter + decorative upper header cornice
    add_uv_box(bm, uv, 4, Vector((-2.48, 2.57, -2.20)), Vector((2.48, 2.68, -2.14)), bevel_width=0.006, col_layer=col, outline_alpha=0.35, bevel_outline_alpha=0.15)
    add_uv_box(bm, uv, 4, Vector((-2.48, 2.52, -2.20)), Vector((2.48, 2.58, -2.16)), bevel_width=0.005, col_layer=col, outline_alpha=0.30, bevel_outline_alpha=0.15)
    add_uv_box(bm, uv, 4, Vector((-2.48, 2.57, -2.20)), Vector((-2.42, 2.68, 2.40)), bevel_width=0.006, col_layer=col, outline_alpha=0.30)
    add_uv_box(bm, uv, 4, Vector((2.42, 2.57, -2.20)), Vector((2.48, 2.68, 2.40)), bevel_width=0.006, col_layer=col, outline_alpha=0.30)

    # Beveled Bookshelf Frame (screen-left x_u in [1.26, 2.26], y in [0.0, 1.28])
    for sy in (0.0, 0.44, 0.86, 1.24):
        add_uv_box(bm, uv, 2, Vector((1.26, sy, -2.18)), Vector((2.26, sy + 0.038, -1.84)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.22)
    add_uv_box(bm, uv, 2, Vector((1.25, 0.0, -2.18)), Vector((1.30, 1.28, -1.82)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.22)
    add_uv_box(bm, uv, 2, Vector((2.22, 0.0, -2.18)), Vector((2.27, 1.28, -1.82)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.22)
    add_uv_box(bm, uv, 2, Vector((1.28, 0.0, -2.18)), Vector((2.24, 1.26, -2.155)), col_layer=col, outline_alpha=0.25)

    # Screen-right Floating Wall Shelf + Brass Brackets (x in [-2.18, -1.56], y=1.38)
    add_uv_box(bm, uv, 2, Vector((-2.18, 1.375, -2.18)), Vector((-1.56, 1.405, -1.96)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.20)
    for bx in (-2.06, -1.68):
        add_uv_box(bm, uv, 1, Vector((bx - 0.014, 1.28, -2.18)), Vector((bx + 0.014, 1.375, -2.02)), bevel_width=0.002, col_layer=col, outline_alpha=0.35)

    # 3 Framed Academy Art Prints on Background Wall
    art_frames = [
        # (x0, x1, y0, y1, panel_idx)
        (-2.14, -1.84, 1.44, 1.90, 0),
        (-1.78, -1.50, 1.48, 1.88, 1),
        (1.48, 2.02, 1.38, 1.96, 2),
    ]
    for fx0, fx1, fy0, fy1, pidx in art_frames:
        # Outer oak frame + brass inner fillet
        add_uv_box(bm, uv, 2, Vector((fx0, fy0, -2.19)), Vector((fx1, fy1, -2.16)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.20)
        add_uv_box(bm, uv, 1, Vector((fx0 + 0.020, fy0 + 0.020, -2.17)), Vector((fx1 - 0.020, fy1 - 0.020, -2.155)), bevel_width=0.002, col_layer=col, outline_alpha=0.25)
        u0_p = pidx / 3.0 + 0.008
        u1_p = (pidx + 1) / 3.0 - 0.008
        # Quad faces +Z (note v0->v1 X direction keeps print upright & un-mirrored)
        add_quad_u(
            bm, uv, 3,
            Vector((fx1 - 0.026, fy0 + 0.026, -2.152)),
            Vector((fx0 + 0.026, fy0 + 0.026, -2.152)),
            Vector((fx0 + 0.026, fy1 - 0.026, -2.152)),
            Vector((fx1 - 0.026, fy1 - 0.026, -2.152)),
            (u0_p, 0.02), (u1_p, 0.98), col_layer=col, outline_alpha=0.0,
        )

    arch_obj = create_mesh_obj("Room_Architecture", bm, [mat_wall, mat_brass, mat_oak, mat_art_print, mat_trim], stage_root)

    # 2B. 42 Individual 3D Beveled Bookshelf Books + Shelf Keepsakes (Crystal Snow Globe & Storage Boxes)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)

    # Bottom shelf (y=0.038): 2 storage boxes on left + 12 upright/leaning books on right
    for bx0, bx1 in ((1.33, 1.56), (1.58, 1.79)):
        add_uv_box(bm, uv, 2, Vector((bx0, 0.038, -2.13)), Vector((bx1, 0.20, -1.87)), bevel_width=0.005, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.22)
        add_uv_box(bm, uv, 2, Vector((bx0 - 0.005, 0.195, -2.135)), Vector((bx1 + 0.005, 0.222, -1.865)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.22)
        add_uv_box(bm, uv, 3, Vector((0.5 * (bx0 + bx1) - 0.032, 0.105, -1.872)), Vector((0.5 * (bx0 + bx1) + 0.032, 0.145, -1.863)), bevel_width=0.001, col_layer=col, outline_alpha=0.30)

    cx = 1.825
    for idx in range(11):
        bw = 0.026 + (idx % 3) * 0.006
        bh = 0.22 + ((idx * 5) % 4) * 0.022
        bd = 0.19 + (idx % 2) * 0.025
        tilt = 15.0 if idx == 10 else 0.0
        x_pos = cx + bw * 0.5 + (0.018 if idx == 10 else 0.0)
        add_beveled_book_u(bm, uv, col, 0, 1, Vector((x_pos, 0.038, -2.01 + (idx % 3) * 0.006)), bw, bh, bd, idx, tilt_z_deg=tilt)
        cx += bw + 0.003

    # Middle shelf (y=0.478): 15 upright + leaning books
    cx = 1.325
    for idx in range(15):
        bw = 0.027 + ((idx * 2) % 4) * 0.005
        bh = 0.225 + ((idx * 3) % 5) * 0.019
        bd = 0.19 + ((idx + 1) % 3) * 0.018
        tilt = -16.0 if idx == 9 else (14.0 if idx == 14 else 0.0)
        gap = 0.030 if idx == 10 else (0.018 if idx == 14 else 0.002)
        cx += gap
        add_beveled_book_u(bm, uv, col, 0, 1, Vector((cx + bw * 0.5, 0.478, -2.00 + (idx % 3) * 0.007)), bw, bh, bd, idx + 3, tilt_z_deg=tilt)
        cx += bw

    # Top shelf (y=0.898): 13 upright/leaning + 2 horizontal stacked books
    cx = 1.325
    for idx in range(13):
        bw = 0.028 + (idx % 3) * 0.006
        bh = 0.215 + ((idx * 7) % 4) * 0.020
        bd = 0.19 + (idx % 2) * 0.020
        tilt = 13.0 if idx == 12 else 0.0
        add_beveled_book_u(bm, uv, col, 0, 1, Vector((cx + bw * 0.5, 0.898, -2.00 + (idx % 2) * 0.008)), bw, bh, bd, idx + 7, tilt_z_deg=tilt)
        cx += bw + 0.003
    add_beveled_book_u(bm, uv, col, 0, 1, Vector((1.98, 0.898, -2.00)), 0.036, 0.24, 0.19, 2, horizontal_stack=True)
    add_beveled_book_u(bm, uv, col, 0, 1, Vector((1.99, 0.936, -2.00)), 0.032, 0.22, 0.18, 5, horizontal_stack=True, rot_y_deg=8.0)

    # Top of Bookshelf (y=1.278): Crystal Snow Globe + 2 Stacked Art Books + Wall Shelf Journals
    # Crystal Snow Globe at (1.54, 1.278, -1.96)
    sg_pos = Vector((1.54, 1.278, -1.96))
    add_lathe_u(bm, uv, 3, sg_pos, [(0.068, 0.0), (0.066, 0.014), (0.056, 0.030), (0.058, 0.038)], segs=32, col_layer=col, outline_alpha=0.45)
    add_sphere_u(bm, uv, 4, sg_pos + Vector((0.0, 0.088, 0.0)), Vector((0.062, 0.062, 0.062)), subdiv=3, col_layer=col, outline_alpha=0.0)
    # Miniature crystal snowflake spire inside globe
    add_cylinder_u(bm, uv, 3, sg_pos + Vector((0.0, 0.042, 0.0)), 0.018, 0.004, 0.060, segs=12, col_layer=col, outline_alpha=0.25)
    # Top stacked books
    add_beveled_book_u(bm, uv, col, 0, 1, Vector((1.88, 1.278, -1.98)), 0.038, 0.26, 0.20, 4, horizontal_stack=True)
    add_beveled_book_u(bm, uv, col, 0, 1, Vector((1.89, 1.318, -1.98)), 0.032, 0.23, 0.19, 6, horizontal_stack=True, rot_y_deg=-10.0)
    # Wall shelf stacked journals (screen-right at y=1.405)
    add_beveled_book_u(bm, uv, col, 0, 1, Vector((-1.94, 1.405, -2.07)), 0.032, 0.23, 0.17, 1, horizontal_stack=True)
    add_beveled_book_u(bm, uv, col, 0, 1, Vector((-1.93, 1.438, -2.07)), 0.028, 0.21, 0.16, 7, horizontal_stack=True, rot_y_deg=12.0)

    create_mesh_obj("Bookshelf_BooksAndKeepsakes", bm, [mat_books, mat_pages, mat_storage, mat_brass, mat_crystal], stage_root)

    # 3. Panoramic Skyline Window, Beveled Mullions, Brass Rod/Finials/Rings/Tiebacks & Floor-Length Pleated Curtains
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_uv_box(bm, uv, 0, Vector((-1.20, 0.80, -2.20)), Vector((-1.14, 2.40, -2.13)), bevel_width=0.005, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.20)
    add_uv_box(bm, uv, 0, Vector((1.14, 0.80, -2.20)), Vector((1.20, 2.40, -2.13)), bevel_width=0.005, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.20)
    add_uv_box(bm, uv, 0, Vector((-1.22, 2.36, -2.20)), Vector((1.22, 2.43, -2.12)), bevel_width=0.006, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.20)
    add_uv_box(bm, uv, 0, Vector((-1.26, 0.77, -2.22)), Vector((1.26, 0.83, -2.00)), bevel_width=0.006, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.20)
    for mx in (-0.42, 0.42):
        add_uv_box(bm, uv, 0, Vector((mx - 0.019, 0.82, -2.19)), Vector((mx + 0.019, 2.38, -2.145)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.18)
    add_uv_box(bm, uv, 0, Vector((-1.16, 1.90, -2.19)), Vector((1.16, 1.935, -2.145)), bevel_width=0.004, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.18)

    # Brass Curtain Rod, Finials, Wall Brackets & Curtain Rings
    add_curved_tube_u(bm, uv, 2, [Vector((-1.62, 2.51, -2.03)), Vector((1.62, 2.51, -2.03))], [0.014, 0.014], segs=16, cap_end=True, col_layer=col, outline_alpha=0.40)
    for sx in (-1.0, 1.0):
        # Finials
        add_sphere_u(bm, uv, 2, Vector((sx * 1.64, 2.51, -2.03)), Vector((0.028, 0.026, 0.026)), subdiv=3, col_layer=col, outline_alpha=0.40)
        add_sphere_u(bm, uv, 2, Vector((sx * 1.68, 2.51, -2.03)), Vector((0.016, 0.014, 0.014)), subdiv=2, col_layer=col, outline_alpha=0.40)
        # Wall mounting brackets
        add_curved_tube_u(bm, uv, 2, [Vector((sx * 1.50, 2.51, -2.19)), Vector((sx * 1.50, 2.51, -2.03))], [0.010, 0.010], segs=12, cap_end=True, col_layer=col, outline_alpha=0.35)

    # Floor-length pleated curtains (y = 0.01 .. 2.48) with waist tiebacks at y = 0.88 + 11 brass rings/side
    for side in (-1, 1):
        nx = 24
        ny = 20
        x_start = -1.52 if side < 0 else 1.02
        x_end = -1.02 if side < 0 else 1.52
        grid = []
        for iy in range(ny + 1):
            ty = iy / ny
            yu = 0.01 + ty * 2.46
            # Gathered tieback waist around ty = 0.36 (y ~ 0.89m), softly flared at floor (ty < 0.25)
            tie_pinch = 0.30 * math.exp(-((ty - 0.36) / 0.11) ** 2)
            floor_flare = 0.08 * math.exp(-(ty / 0.16) ** 2)
            pinch = 1.0 - tie_pinch + floor_flare
            row_v = []
            for ix in range(nx + 1):
                tx = ix / nx
                xu_mid = 0.5 * (x_start + x_end)
                # Slightly pull curtain outward toward wall near tieback
                outer_pull = side * 0.06 * math.exp(-((ty - 0.36) / 0.14) ** 2)
                xu = xu_mid + outer_pull + (x_start + tx * (x_end - x_start) - xu_mid) * pinch
                pleat_amp = 0.036 * (0.72 + 0.28 * (1.0 - ty))
                zu = -2.05 + math.sin(tx * math.pi * 8.0) * pleat_amp
                row_v.append(bm.verts.new(u2b(xu, yu, zu)))
            grid.append(row_v)
        for iy in range(ny):
            for ix in range(nx):
                v00, v10 = grid[iy][ix], grid[iy][ix + 1]
                v11, v01 = grid[iy + 1][ix + 1], grid[iy + 1][ix]
                f = bm.faces.new([v00, v10, v11, v01])
                f.material_index = 1
                f.smooth = True
                for li, loop in enumerate(f.loops):
                    loop[uv].uv = (ix / nx, iy / ny)
                    loop[col] = (1.0, 1.0, 1.0, 0.35)

        # 11 brass curtain rings along top edge
        for rk in range(11):
            rx = x_start + (rk / 10.0) * (x_end - x_start)
            ring_pts = []
            for rs in range(15):
                ang = rs * (2.0 * math.pi / 14.0)
                ring_pts.append(Vector((rx, 2.505 + math.sin(ang) * 0.022, -2.03 + math.cos(ang) * 0.022)))
            add_curved_tube_u(bm, uv, 2, ring_pts, [0.004] * len(ring_pts), segs=8, col_layer=col, outline_alpha=0.25)

        # Braided brass curtain tieback band wrapping the waist gather at y=0.89
        tie_cx = 0.5 * (x_start + x_end) + side * 0.06
        tie_pts = []
        for ts in range(19):
            ang = ts * (2.0 * math.pi / 18.0)
            tie_pts.append(Vector((tie_cx + math.cos(ang) * 0.175, 0.89 + math.sin(ang) * 0.012, -2.05 + math.sin(ang) * 0.056)))
        add_curved_tube_u(bm, uv, 2, tie_pts, [0.010] * len(tie_pts), segs=10, col_layer=col, outline_alpha=0.35)

    win_curtains_obj = create_mesh_obj("Window_FrameAndCurtains", bm, [mat_win_frame, mat_curtain, mat_brass], stage_root)

    # 3B. Warm Header Fairy String Lights
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    wire_pts = []
    bulb_positions = []
    swags = 3
    total_pts = 48
    for i in range(total_pts + 1):
        t = i / total_pts
        xu = -1.48 + t * 2.96
        swag_t = (t * swags) % 1.0
        sag = 0.28 * 4.0 * swag_t * (1.0 - swag_t)
        yu = 2.18 - sag
        zu = -2.00 + 0.02 * math.sin(t * math.pi * 2.0)
        pt = Vector((xu, yu, zu))
        wire_pts.append(pt)
        if i % 2 == 1 and 1 <= i <= total_pts - 1:
            bulb_positions.append(pt + Vector((0.0, -0.018, 0.0)))
    add_curved_tube_u(bm, uv, 0, wire_pts, [0.003] * len(wire_pts), segs=8, col_layer=col, outline_alpha=0.0)
    for bp in bulb_positions:
        add_sphere_u(bm, uv, 1, bp, Vector((0.012, 0.015, 0.012)), subdiv=2, col_layer=col, outline_alpha=0.0)
    create_mesh_obj("Window_HeaderFairyLights", bm, [mat_chair_metal, mat_fairy_glow], stage_root)

    # 3C. Subtle Window-Mullion Light Shafts (angled sun/moonlight beams into the desk & floor)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    for sx_c, w_beam in ((-0.78, 0.56), (0.0, 0.66), (0.78, 0.56)):
        hw = w_beam * 0.5
        add_quad_u(
            bm, uv, 0,
            Vector((sx_c + 0.34 - hw, 0.72, -0.35)),
            Vector((sx_c + 0.34 + hw, 0.72, -0.35)),
            Vector((sx_c + hw * 0.85, 2.25, -2.14)),
            Vector((sx_c - hw * 0.85, 2.25, -2.14)),
            (0.0, 0.0), (1.0, 1.0), col_layer=col, outline_alpha=0.0,
        )
    shafts_obj = create_mesh_obj("WindowLightShafts_Desk", bm, [mat_win_shaft], stage_root)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    add_quad_u(bm, uv, 0, Vector((-1.16, 0.82, -2.17)), Vector((1.16, 0.82, -2.17)), Vector((1.16, 2.38, -2.17)), Vector((-1.16, 2.38, -2.17)))
    glass_obj = create_mesh_obj("Window_Glass", bm, [mat_win_glass], stage_root)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    add_quad_u(bm, uv, 0, Vector((-1.52, 0.60, -2.42)), Vector((1.52, 0.60, -2.42)), Vector((1.52, 2.60, -2.42)), Vector((-1.52, 2.60, -2.42)))
    sky_obj = create_mesh_obj("Window_Skyline", bm, [mat_win_sky], stage_root)

    # 4. Ergonomic Study Chair (seat top y = 0.45m)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_cylinder_u(bm, uv, 2, Vector((0.0, 0.07, -0.10)), 0.055, 0.045, 0.31, segs=20, col_layer=col, outline_alpha=0.45)
    for k in range(5):
        ang = k * (2 * math.pi / 5.0)
        ex, ez = math.sin(ang) * 0.28, -0.10 + math.cos(ang) * 0.28
        add_uv_box(bm, uv, 2, Vector((min(0, ex) - 0.02, 0.045, min(-0.10, ez) - 0.02)), Vector((max(0, ex) + 0.02, 0.075, max(-0.10, ez) + 0.02)), bevel_width=0.008, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.22)
        add_cylinder_u(bm, uv, 2, Vector((ex, 0.0, ez)), 0.024, 0.024, 0.048, segs=14, col_layer=col, outline_alpha=0.45)
    add_uv_box(bm, uv, 0, Vector((-0.24, 0.39, -0.32)), Vector((0.24, 0.45, 0.16)), bevel_width=0.024, col_layer=col, outline_alpha=0.55, bevel_outline_alpha=0.25)
    add_uv_box(bm, uv, 1, Vector((-0.25, 0.38, -0.33)), Vector((0.25, 0.405, 0.17)), bevel_width=0.009, col_layer=col, outline_alpha=0.50, bevel_outline_alpha=0.25)
    add_uv_box(bm, uv, 2, Vector((-0.04, 0.38, -0.34)), Vector((0.04, 0.88, -0.29)), bevel_width=0.009, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.22)
    add_sphere_u(bm, uv, 0, Vector((0.0, 0.76, -0.265)), Vector((0.215, 0.31, 0.052)), subdiv=3, col_layer=col, outline_alpha=0.55)
    add_sphere_u(bm, uv, 1, Vector((0.0, 0.765, -0.282)), Vector((0.232, 0.325, 0.042)), subdiv=3, col_layer=col, outline_alpha=0.55)
    add_sphere_u(bm, uv, 1, Vector((0.0, 1.00, -0.225)), Vector((0.125, 0.068, 0.038)), subdiv=3, col_layer=col, outline_alpha=0.45)
    for sx in (-0.28, 0.28):
        add_uv_box(bm, uv, 2, Vector((sx - 0.015, 0.41, -0.14)), Vector((sx + 0.015, 0.60, -0.10)), col_layer=col, outline_alpha=0.45)
        add_uv_box(bm, uv, 1, Vector((sx - 0.032, 0.60, -0.22)), Vector((sx + 0.032, 0.63, 0.04)), bevel_width=0.012, col_layer=col, outline_alpha=0.50, bevel_outline_alpha=0.22)
    chair_obj = create_mesh_obj("Desk_Chair", bm, [mat_chair_fabric, mat_chair_accent, mat_chair_metal], stage_root)

    # 5. Cozy Foreground Study Desk & Sage Mat (top at y=0.710m, mat y=0.715m)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_uv_box(bm, uv, 0, Vector((-0.94, 0.675, 0.22)), Vector((0.94, 0.710, 0.84)), uv_scale=(2.0, 1.0), bevel_width=0.012, col_layer=col, outline_alpha=0.60, bevel_outline_alpha=0.22)
    add_uv_box(bm, uv, 1, Vector((-0.946, 0.671, 0.218)), Vector((0.946, 0.681, 0.842)), bevel_width=0.003, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.18)
    for lx in (-0.86, 0.86):
        for lz in (0.28, 0.78):
            add_cylinder_u(bm, uv, 0, Vector((lx, 0.06, lz)), 0.020, 0.028, 0.615, segs=18, col_layer=col, outline_alpha=0.45)
            add_cylinder_u(bm, uv, 1, Vector((lx, 0.0, lz)), 0.022, 0.020, 0.06, segs=18, col_layer=col, outline_alpha=0.45)
    add_uv_box(bm, uv, 0, Vector((0.62, 0.44, 0.28)), Vector((0.90, 0.675, 0.78)), bevel_width=0.009, col_layer=col, outline_alpha=0.50, bevel_outline_alpha=0.20)
    add_uv_box(bm, uv, 1, Vector((0.72, 0.55, 0.268)), Vector((0.80, 0.57, 0.28)), bevel_width=0.002, col_layer=col, outline_alpha=0.35)
    add_uv_box(bm, uv, 2, Vector((-0.44, 0.710, 0.25)), Vector((0.44, 0.715, 0.60)), bevel_width=0.002, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.18)
    desk_obj = create_mesh_obj("Desk_Body", bm, [mat_oak, mat_brass, mat_desk_mat], stage_root)

    # 6. Frameless Floating Magic-CAD Holograms + Sculpted TRELLIS.2 Academy CAD Pedestals + Rotating UV Ring + Light Cones + Keyboard
    desk_props = load_desk_props_manifest()
    cad_info = desk_props.get("desk_prop_cad_terminal", {})
    mat_cad_pedestal = (
        make_mat(
            "Mat_CadTerminal_Metallic",
            (1.0, 1.0, 1.0, 1.0),
            tex_path=cad_info.get("albedo_delit"),
            normal_path=cad_info.get("normal_clean"),
        )
        if cad_info.get("baked_glb") and os.path.exists(cad_info.get("baked_glb", ""))
        else mat_cad_chassis
    )

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    has_cad_main = build_trellis_cad_pedestal_into_bm(bm, uv, col, cad_info, mat_idx=0, diameter=0.165, height=0.020)
    if not has_cad_main:
        add_cylinder_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), 0.052, 0.044, 0.012, segs=32, col_layer=col, outline_alpha=0.35)
    add_quad_u(bm, uv, 1, Vector((0.27, 0.062, 0.0)), Vector((-0.27, 0.062, 0.0)), Vector((-0.27, 0.367, 0.0)), Vector((0.27, 0.367, 0.0)), col_layer=col, outline_alpha=0.0)
    # Soft vertical emitter light cone radiating directly from CAD crystal core
    add_cylinder_u(bm, uv, 2, Vector((0.0, 0.018 if has_cad_main else 0.010, 0.0)), 0.042, 0.135, 0.072, segs=32, cap_ends=False, col_layer=col, outline_alpha=0.0)
    mon1 = create_mesh_obj("HoloMonitor_Main", bm, [mat_cad_pedestal, mat_holo_cad, mat_holo_cone], stage_root, loc_u=Vector((-0.46, 0.71, 0.34)))
    mon1.rotation_euler = Euler((0.0, 0.0, math.radians(-46.0)), "XYZ")

    # HoloMonitor_Sub: Distinct telemetry/equalizer/magic-clock layout + matching compact TRELLIS.2 CAD dock + rotating UV ring + emitter cone
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    has_cad_sub = build_trellis_cad_pedestal_into_bm(bm, uv, col, cad_info, mat_idx=0, diameter=0.136, height=0.017)
    if not has_cad_sub:
        add_cylinder_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), 0.044, 0.038, 0.010, segs=32, col_layer=col, outline_alpha=0.35)
    add_quad_u(bm, uv, 1, Vector((0.195, 0.052, 0.0)), Vector((-0.195, 0.052, 0.0)), Vector((-0.195, 0.272, 0.0)), Vector((0.195, 0.272, 0.0)), col_layer=col, outline_alpha=0.0)
    # Rotating UV Ring centered over the magic-clock dial (u=0.2415 -> x=+0.1008, v=0.4634 -> y=0.1539)
    rcx, rcy, rrad = 0.1008, 0.1539, 0.068
    add_quad_u(bm, uv, 2, Vector((rcx + rrad, rcy - rrad, 0.002)), Vector((rcx - rrad, rcy - rrad, 0.002)), Vector((rcx - rrad, rcy + rrad, 0.002)), Vector((rcx + rrad, rcy + rrad, 0.002)), col_layer=col, outline_alpha=0.0)
    add_cylinder_u(bm, uv, 3, Vector((0.0, 0.015 if has_cad_sub else 0.009, 0.0)), 0.036, 0.130, 0.062, segs=32, cap_ends=False, col_layer=col, outline_alpha=0.0)
    mon2 = create_mesh_obj("HoloMonitor_Sub", bm, [mat_cad_pedestal, mat_holo_sub, mat_holo_ring, mat_holo_cone], stage_root, loc_u=Vector((0.52, 0.71, 0.41)))
    mon2.rotation_euler = Euler((0.0, 0.0, math.radians(42.0)), "XYZ")

    # HoloKeyboard (un-mirrored +0.21->-0.21)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    add_uv_box(bm, uv, 0, Vector((-0.19, 0.0, 0.068)), Vector((0.19, 0.005, 0.078)), bevel_width=0.002)
    add_quad_u(bm, uv, 1, Vector((0.21, 0.008, 0.072)), Vector((-0.21, 0.008, 0.072)), Vector((-0.21, 0.008, -0.076)), Vector((0.21, 0.008, -0.076)))
    kbd = create_mesh_obj("HoloKeyboard", bm, [mat_cad_chassis, mat_holo_kbd], stage_root, loc_u=Vector(dc.HOLO_KEYBOARD_POS_U))
    kbd.rotation_euler = Euler((math.radians(-4.0), 0.0, 0.0), "XYZ")

    # 7. TRELLIS.2 Snowflake Porcelain Teacup & Matching Saucer + Translucent Warm Amber Sencha Liquid Disc
    saucer_info = desk_props.get("desk_prop_saucer", {})
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    if build_trellis_saucer_into_bm(bm, uv, col, saucer_info, mat_idx=0):
        mat_saucer_p = make_mat(
            "Mat_Porcelain_Saucer",
            (1.0, 1.0, 1.0, 1.0),
            tex_path=saucer_info.get("albedo_delit"),
            normal_path=saucer_info.get("normal_clean"),
        )
        create_mesh_obj("Prop_Saucer", bm, [mat_saucer_p], stage_root, loc_u=Vector(dc.SAUCER_POS_U))
    else:
        saucer_profile = [
            (0.032, 0.0), (0.044, 0.002), (0.056, 0.0045), (0.068, 0.0085),
            (0.074, 0.0120), (0.073, 0.0132), (0.066, 0.0112), (0.048, 0.0058),
            (0.030, 0.0042), (0.005, 0.0040),
        ]
        add_lathe_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), saucer_profile, segs=48, col_layer=col, outline_alpha=0.55)
        add_lathe_u(bm, uv, 1, Vector((0.0, 0.0, 0.0)), [(0.0715, 0.0115), (0.0745, 0.0124), (0.0720, 0.0133)], segs=48, col_layer=col, outline_alpha=0.30, cap_bottom=False, cap_top=False)
        create_mesh_obj("Prop_Saucer", bm, [mat_porcelain, mat_brass], stage_root, loc_u=Vector(dc.SAUCER_POS_U))

    teacup_info = desk_props.get("desk_prop_teacup", {})
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    if build_trellis_teacup_into_bm(bm, uv, col, teacup_info, mat_cup_idx=0, mat_tea_idx=1):
        mat_cup_p = make_mat(
            "Mat_Porcelain_Teacup",
            (1.0, 1.0, 1.0, 1.0),
            tex_path=teacup_info.get("albedo_delit"),
            normal_path=teacup_info.get("normal_clean"),
        )
        create_mesh_obj("Prop_Teacup", bm, [mat_cup_p, mat_tea], stage_root, loc_u=Vector(dc.TEACUP_POS_U))
    else:
        cup_profile = [
            (0.023, 0.0), (0.026, 0.003), (0.030, 0.012), (0.036, 0.026),
            (0.041, 0.044), (0.0445, 0.060), (0.0455, 0.0645), (0.0435, 0.0655),
            (0.0415, 0.0640), (0.0390, 0.052), (0.0340, 0.032), (0.0260, 0.014),
            (0.0160, 0.007), (0.004, 0.006),
        ]
        add_lathe_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), cup_profile, segs=48, col_layer=col, outline_alpha=0.60)
        add_lathe_u(bm, uv, 1, Vector((0.0, 0.0, 0.0)), [(0.0392, 0.0596), (0.0405, 0.0608)], segs=48, col_layer=col, outline_alpha=0.0, radial_cap_uv=True, cap_bottom=False, cap_top=True)
        add_lathe_u(bm, uv, 2, Vector((0.0, 0.0, 0.0)), [(0.0422, 0.0635), (0.0456, 0.0648), (0.0430, 0.0658), (0.0412, 0.0645)], segs=48, col_layer=col, outline_alpha=0.35, cap_bottom=False, cap_top=False)
        handle_ctrl = [
            Vector((0.039, 0.052, 0.0)),
            Vector((0.056, 0.054, 0.0)),
            Vector((0.063, 0.040, 0.0)),
            Vector((0.055, 0.023, 0.0)),
            Vector((0.034, 0.019, 0.0)),
        ]
        handle_pts = eval_catmull_rom(handle_ctrl, 5)
        handle_rads = [0.0044 + 0.0006 * math.sin((i / max(1, len(handle_pts) - 1)) * math.pi) for i in range(len(handle_pts))]
        add_curved_tube_u(bm, uv, 0, handle_pts, handle_rads, segs=16, col_layer=col, outline_alpha=0.45)
        create_mesh_obj("Prop_Teacup", bm, [mat_porcelain, mat_tea, mat_brass], stage_root, loc_u=Vector(dc.TEACUP_BASE_U))

    # 8. Smooth Flower-Petal Gooseneck Desk Lamp (outer screen-left (0.79, 0.71, 0.56))
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_lathe_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), [(0.084, 0.0), (0.082, 0.008), (0.068, 0.018), (0.042, 0.025), (0.020, 0.030)], segs=40, col_layer=col, outline_alpha=0.55)
    stem_ctrl = [
        Vector((0.0, 0.024, 0.0)),
        Vector((0.018, 0.14, -0.015)),
        Vector((-0.005, 0.28, -0.025)),
        Vector((-0.058, 0.37, -0.018)),
        Vector((-0.110, 0.345, -0.010)),
        Vector((-0.125, 0.295, -0.005)),
    ]
    stem_pts = eval_catmull_rom(stem_ctrl, 5)
    stem_rads = []
    for i in range(len(stem_pts)):
        t = i / max(1, len(stem_pts) - 1)
        r = 0.012 * (1.0 - t) + 0.0085 * t + (0.007 if t > 0.90 else 0.0)
        stem_rads.append(r)
    add_curved_tube_u(bm, uv, 0, stem_pts, stem_rads, segs=20, cap_end=True, col_layer=col, outline_alpha=0.50)

    bulb_center = Vector((-0.130, 0.270, -0.002))
    add_sphere_u(bm, uv, 1, bulb_center, Vector((0.027, 0.027, 0.027)), subdiv=3, uv_box=(0.1, 0.05, 0.9, 0.2), col_layer=col, outline_alpha=0.0)
    petal_axis = Vector((-0.24, -0.92, 0.05)).normalized()
    p_right = petal_axis.cross(Vector((0, 0, 1))).normalized()
    p_fwd = p_right.cross(petal_axis).normalized()
    n_len, n_wid = 11, 4
    for p_i in range(6):
        ang = p_i * (2.0 * math.pi / 6.0)
        rad_dir = p_right * math.cos(ang) + p_fwd * math.sin(ang)
        tan_dir = -p_right * math.sin(ang) + p_fwd * math.cos(ang)
        rad_dir_bl = u2b(rad_dir.x, rad_dir.y, rad_dir.z).normalized()
        grid_out, grid_in = [], []
        for s_t in range(n_len + 1):
            t = s_t / n_len
            r_out = 0.013 + math.sin(t * math.pi * 0.74) * 0.090
            d_along = t * 0.112
            half_w = 0.015 + (math.sin(t * math.pi) ** 0.78) * 0.045
            curl_o = petal_axis * (-0.014 * (1.0 - math.sin(t * math.pi * 0.85)))
            row_o, row_i = [], []
            for w_k in range(n_wid + 1):
                wt = (w_k / n_wid) * 2.0 - 1.0  # -1 .. +1
                cup = (1.0 - wt * wt) * 0.009
                pos_o = stem_pts[-1] + petal_axis * d_along + rad_dir * (r_out + cup) + tan_dir * (wt * half_w) + curl_o
                pos_i = pos_o - rad_dir * 0.0032
                row_o.append(bm.verts.new(u2b(*pos_o)))
                row_i.append(bm.verts.new(u2b(*pos_i)))
            grid_out.append((row_o, t))
            grid_in.append((row_i, t))
        for s_t in range(n_len):
            ro0, t0 = grid_out[s_t]
            ro1, t1 = grid_out[s_t + 1]
            ri0, _ = grid_in[s_t]
            ri1, _ = grid_in[s_t + 1]
            for w_k in range(n_wid):
                u0_p, u1_p = w_k / n_wid, (w_k + 1) / n_wid
                for fv, uvs, wdir in [
                    ([ro0[w_k], ro0[w_k + 1], ro1[w_k + 1], ro1[w_k]], [(u0_p, t0), (u1_p, t0), (u1_p, t1), (u0_p, t1)], rad_dir_bl),
                    ([ri1[w_k], ri1[w_k + 1], ri0[w_k + 1], ri0[w_k]], [(u0_p, t1), (u1_p, t1), (u1_p, t0), (u0_p, t0)], -rad_dir_bl),
                ]:
                    f = bm.faces.new(fv)
                    f.material_index = 1
                    f.smooth = True
                    orient_face_normal_bl(f, wdir)
                    for li, loop in enumerate(f.loops):
                        loop[uv].uv = uvs[li]
                        loop[col] = (1.0, 1.0, 1.0, 0.0)
    lamp_obj = create_mesh_obj("Prop_DeskLamp", bm, [mat_brass, mat_lamp_shade], stage_root, loc_u=Vector((0.79, 0.71, 0.56)))

    anchor = bpy.data.objects.new("DeskLampLightAnchor", None)
    bpy.context.collection.objects.link(anchor)
    anchor.parent = lamp_obj
    anchor.location = u2b(-0.130, 0.250, 0.0)

    # 9. TRELLIS.2 Chibi Shiba Mascot Plushie (falls back to procedural Snow-Bunny if unbaked)
    plush_info = desk_props.get("desk_prop_plushie", {})
    if not build_trellis_plushie_obj(plush_info, stage_root):
        build_voxel_welded_plushie(mat_plush_atlas, mat_plush_mint, stage_root)

    # 10. Solidified Botanical Desk Plant (clear of HoloMonitor_Main at (-0.86, 0.71, 0.74)) & Floor Plant
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_lathe_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), [(0.042, 0.0), (0.054, 0.035), (0.060, 0.088), (0.064, 0.098), (0.062, 0.104), (0.054, 0.104), (0.052, 0.092)], segs=32, col_layer=col, outline_alpha=0.55, cap_top=False)
    add_cylinder_u(bm, uv, 1, Vector((0.0, 0.086, 0.0)), 0.050, 0.052, 0.010, segs=24, col_layer=col, outline_alpha=0.20)
    for li in range(9):
        ang_deg = li * (360.0 / 9.0) + (li % 2) * 14.0
        tier = li % 2
        add_solid_arched_leaf_u(
            bm, uv, col, 2,
            Vector((math.cos(math.radians(ang_deg)) * 0.012, 0.094 + tier * 0.016, math.sin(math.radians(ang_deg)) * 0.012)),
            yaw_deg=ang_deg,
            pitch_deg=56.0 + tier * 16.0,
            length=0.076 - tier * 0.012,
            max_width=0.040,
        )
    create_mesh_obj("Prop_DeskPlant", bm, [mat_pot, mat_soil, mat_foliage], stage_root, loc_u=Vector((-0.86, 0.71, 0.74)))

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_lathe_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), [(0.105, 0.0), (0.135, 0.14), (0.148, 0.28), (0.156, 0.30), (0.150, 0.31), (0.136, 0.29)], segs=32, col_layer=col, outline_alpha=0.55, cap_top=False)
    add_cylinder_u(bm, uv, 1, Vector((0.0, 0.28, 0.0)), 0.130, 0.134, 0.018, segs=24, col_layer=col, outline_alpha=0.20)
    add_curved_tube_u(bm, uv, 3, [Vector((0.0, 0.28, 0.0)), Vector((0.02, 0.54, 0.01)), Vector((-0.01, 0.86, 0.02))], [0.018, 0.014, 0.010], segs=12, cap_end=True, col_layer=col, outline_alpha=0.35)
    for li in range(13):
        ang_deg = li * (360.0 / 13.0) + 12.0
        h_off = 0.54 + (li % 4) * 0.13
        add_solid_arched_leaf_u(
            bm, uv, col, 2,
            Vector((math.cos(math.radians(ang_deg)) * 0.03, h_off, math.sin(math.radians(ang_deg)) * 0.03)),
            yaw_deg=ang_deg,
            pitch_deg=30.0 + (li % 3) * 18.0,
            length=0.25 + (li % 2) * 0.04,
            max_width=0.135,
        )
    create_mesh_obj("Prop_FloorPlant", bm, [mat_porcelain, mat_soil, mat_foliage, mat_oak], stage_root, loc_u=Vector((-1.06, 0.0, -1.78)))

    # 11. Open Stitched Notebook, Fountain Pen & Snowflake Cork Coaster STRICTLY outside |x| < 0.24m
    # Prop_Notebook at (0.49, 0.714, 0.65), width 0.22m -> x in [0.37, 0.61] > 0.24m
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_uv_box(bm, uv, 0, Vector((-0.115, 0.0, -0.082)), Vector((0.115, 0.004, 0.082)), bevel_width=0.0015, col_layer=col, outline_alpha=0.45, bevel_outline_alpha=0.20)
    # Curved left & right open page gullies (8 strips across X so pages arch realistically from stitched spine)
    px_steps = 10
    for ix in range(px_steps):
        tx0 = ix / px_steps
        tx1 = (ix + 1) / px_steps
        x0_l = -0.108 + tx0 * 0.216
        x1_l = -0.108 + tx1 * 0.216
        arch0 = 0.008 + 0.006 * math.sin(abs(tx0 - 0.5) * 2.0 * math.pi)
        arch1 = 0.008 + 0.006 * math.sin(abs(tx1 - 0.5) * 2.0 * math.pi)
        if abs(tx0 - 0.5) < 0.06:
            arch0 = 0.0055
        if abs(tx1 - 0.5) < 0.06:
            arch1 = 0.0055
        # Un-mirrored top quad (screen-left = u0, screen-right = u1)
        add_quad_u(
            bm, uv, 1,
            Vector((x1_l, arch1, 0.076)),
            Vector((x0_l, arch0, 0.076)),
            Vector((x0_l, arch0, -0.076)),
            Vector((x1_l, arch1, -0.076)),
            (1.0 - tx1, 0.02), (1.0 - tx0, 0.98), col_layer=col, outline_alpha=0.20,
        )
    # Side page thickness block
    add_uv_box(bm, uv, 1, Vector((-0.108, 0.003, -0.076)), Vector((0.108, 0.009, 0.076)), bevel_width=0.001, col_layer=col, outline_alpha=0.30)
    # Gold bookmark ribbon tail
    add_uv_box(bm, uv, 2, Vector((-0.008, 0.005, -0.098)), Vector((0.008, 0.007, -0.074)), col_layer=col, outline_alpha=0.25)
    nb_obj = create_mesh_obj("Prop_Notebook", bm, [mat_nb_cover, mat_notebook, mat_brass], stage_root, loc_u=Vector((0.49, 0.713, 0.65)))
    nb_obj.rotation_euler = Euler((0.0, 0.0, math.radians(-14.0)), "XYZ")

    # Prop_FountainPen at (0.64, 0.719, 0.62) -> x in [0.57, 0.71] > 0.24m
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    pen_profile = [
        (0.0020, -0.068), (0.0052, -0.056), (0.0062, -0.020), (0.0064, 0.025),
        (0.0058, 0.042), (0.0046, 0.048), (0.0042, 0.060),
    ]
    # Build pen along +Z local, then rotate onto desk
    pen_pts = [Vector((0.0, 0.0, z)) for _, z in pen_profile]
    pen_rads = [r for r, _ in pen_profile]
    add_curved_tube_u(bm, uv, 0, pen_pts, pen_rads, segs=16, cap_end=True, col_layer=col, outline_alpha=0.45)
    # Gold trim ring & nib cone
    add_curved_tube_u(bm, uv, 1, [Vector((0.0, 0.0, 0.041)), Vector((0.0, 0.0, 0.046))], [0.0060, 0.0056], segs=16, col_layer=col, outline_alpha=0.35)
    add_curved_tube_u(bm, uv, 1, [Vector((0.0, 0.0, 0.060)), Vector((0.0, 0.0, 0.075))], [0.0040, 0.0005], segs=12, cap_end=True, col_layer=col, outline_alpha=0.35)
    pen_obj = create_mesh_obj("Prop_FountainPen", bm, [mat_nb_cover, mat_brass], stage_root, loc_u=Vector((0.64, 0.720, 0.62)))
    pen_obj.rotation_euler = Euler((0.0, 0.0, math.radians(-26.0)), "XYZ")

    # Prop_Coaster at (0.315, 0.715, 0.54), radius 0.056m -> x in [0.259, 0.371] > 0.24m
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    col = ensure_color_layer(bm)
    add_lathe_u(bm, uv, 0, Vector((0.0, 0.0, 0.0)), [(0.053, 0.0), (0.0545, 0.002), (0.0540, 0.0048), (0.0525, 0.0052)], segs=40, col_layer=col, outline_alpha=0.45, radial_cap_uv=True)
    # Open brass outer ring around coaster edge (must NOT cap top or it hides coaster_atlas.png!)
    add_lathe_u(bm, uv, 1, Vector((0.0, 0.0, 0.0)), [(0.0535, 0.0038), (0.0562, 0.0046), (0.0538, 0.0050)], segs=40, col_layer=col, outline_alpha=0.30, cap_bottom=False, cap_top=False)
    create_mesh_obj("Prop_Coaster", bm, [mat_coaster, mat_brass], stage_root, loc_u=Vector((0.315, 0.715, 0.54)))

    # 12. Bake local contact AO on Desk_Body & Room_FloorAndRug
    bake_desk_and_rug_contact_ao(tex, desk_obj, floor_rug_obj)

    # 13. Bake Full-Room OpenImageDenoise Cycles Indirect GI + AO Lightmaps (Day, Sunset, Night) onto TEXCOORD_1!
    room_gi_targets = [
        (arch_obj, (0.02, 0.52, 0.48, 0.98)),
        (desk_obj, (0.52, 0.52, 0.98, 0.98)),
        (floor_rug_obj, (0.02, 0.02, 0.48, 0.48)),
        (win_curtains_obj, (0.52, 0.02, 0.74, 0.48)),
        (chair_obj, (0.76, 0.02, 0.98, 0.48)),
    ]
    bake_full_room_gi_lightmaps(room_gi_targets, sky_obj, glass_obj, [mon1, mon2, kbd, shafts_obj])

    for out_path in OUT_PATHS:
        os.makedirs(os.path.dirname(out_path), exist_ok=True)
        bpy.ops.export_scene.gltf(
            filepath=out_path,
            export_format="GLB",
            export_yup=True,
            export_apply=True,
            export_texcoords=True,
            export_normals=True,
            export_tangents=True,
            export_attributes=True,
            export_materials="EXPORT",
        )
        print(f"[CozyStudyDesk] Exported GLB ({os.path.getsize(out_path) / 1024:.1f} KB): {out_path}")

    shutil.rmtree(TEX_DIR, ignore_errors=True)


if __name__ == "__main__":
    build_stage()
