"""Blender 5.3 Architectural Authoring Script: Modern Loft Stage (miyuki_modern_loft.glb).

Design:
  - Herringbone oak parquet floor strictly at y = 0.000m + flush woven boucle rug (y = 0.0012m)
  - Left exposed-brick loft feature wall, right Venetian plaster gallery wall with framed art & floating shelf
  - Industrial matte-black steel ceiling I-beams & tall arched-header loft mullioned window (z = -2.30m)
  - Sculpted mid-century boucle sofa, walnut credenza, vinyl deck, stacked art books, arched brass floor lamp,
    three suspended Edison brass pendant lights, and potted fiddle-leaf fig with 3D curved leaves
  - Strictly clear standing/dance zone: X in [-2.00, 2.00], Z in [-0.75, 1.15]
  - Cycles OIDN Day / Sunset / Night GI lightmaps baked onto UVLightmap (TEXCOORD_1)

Usage:
    blender --background --python scripts/author_modern_loft.py
"""

from __future__ import annotations

import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

_SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if _SCRIPT_DIR not in sys.path:
    sys.path.insert(0, _SCRIPT_DIR)
import stage_art_utils as sau  # noqa: E402

STAGE_NAME = "ModernLoft"


def build_modern_loft() -> None:
    sau.clear_scene()

    # 1. Synthesize tactile PBR texture maps + sync high-res 3-time painted anime city panoramas
    tex_parquet = sau.gen_parquet_pbr(STAGE_NAME, "Loft_Parquet", tint=(0.62, 0.43, 0.27), size=512)
    tex_brick = sau.gen_brick_pbr(STAGE_NAME, "Loft_Brick", size=512)
    tex_plaster = sau.gen_plaster_pbr(STAGE_NAME, "Loft_Plaster", tint=(0.82, 0.79, 0.74), size=512)
    tex_rug = sau.gen_fabric_pbr(STAGE_NAME, "Loft_RugFabric", tint=(0.84, 0.79, 0.71), size=256)
    tex_sofa = sau.gen_fabric_pbr(STAGE_NAME, "Loft_SofaFabric", tint=(0.30, 0.34, 0.40), size=256)
    sau.ensure_stage_vista_panoramas(STAGE_NAME, "Loft", "Loft_Skyline_Emissive.png", stage_theme="loft", compat_mode="Night")

    # 2. Define cleanly named PBR materials (wired in Unity to MiyukiArchitecturalStage)
    mat_parquet = sau.make_pbr_mat("Mat_Loft_Parquet", (0.62, 0.44, 0.28, 1.0), metallic=0.0, roughness=0.45)
    mat_rug = sau.make_pbr_mat("Mat_Loft_Rug", (0.82, 0.77, 0.70, 1.0), metallic=0.0, roughness=0.86)
    mat_brick = sau.make_pbr_mat("Mat_Loft_Brick", (0.50, 0.28, 0.22, 1.0), metallic=0.0, roughness=0.82)
    mat_plaster = sau.make_pbr_mat("Mat_Loft_Plaster", (0.83, 0.80, 0.75, 1.0), metallic=0.0, roughness=0.74)
    mat_steel = sau.make_pbr_mat("Mat_Loft_BlackSteel", (0.14, 0.15, 0.18, 1.0), metallic=0.72, roughness=0.38)
    mat_walnut = sau.make_pbr_mat("Mat_Loft_Walnut", (0.34, 0.22, 0.15, 1.0), metallic=0.0, roughness=0.42)
    mat_brass = sau.make_pbr_mat("Mat_Loft_Brass", (0.82, 0.66, 0.34, 1.0), metallic=0.86, roughness=0.28)
    mat_sofa = sau.make_pbr_mat("Mat_Loft_SofaFabric", (0.32, 0.36, 0.42, 1.0), metallic=0.0, roughness=0.84)
    mat_pillow = sau.make_pbr_mat("Mat_Loft_AccentPillow", (0.76, 0.46, 0.32, 1.0), metallic=0.0, roughness=0.82)
    mat_ceramic = sau.make_pbr_mat("Mat_Loft_Ceramic", (0.90, 0.87, 0.82, 1.0), metallic=0.0, roughness=0.28)
    mat_terracotta = sau.make_pbr_mat("Mat_Loft_Terracotta", (0.68, 0.38, 0.25, 1.0), metallic=0.0, roughness=0.74)
    mat_foliage = sau.make_pbr_mat("Mat_Loft_Foliage", (0.20, 0.44, 0.24, 1.0), metallic=0.0, roughness=0.52)
    mat_art_frame = sau.make_pbr_mat("Mat_Loft_ArtCanvas", (0.78, 0.65, 0.52, 1.0), metallic=0.0, roughness=0.65)
    mat_lamp_glow = sau.make_pbr_mat("Mat_Loft_LampGlow", (1.0, 0.90, 0.72, 1.0), metallic=0.0, roughness=0.35, emission=(1.0, 0.84, 0.56), emission_strength=2.2)
    mat_cove_glow = sau.make_pbr_mat("Mat_Loft_CoveGlow", (1.0, 0.88, 0.66, 1.0), metallic=0.0, roughness=0.35, emission=(1.0, 0.82, 0.50), emission_strength=1.9)
    mat_sheer = sau.make_pbr_mat("Mat_Loft_SheerCurtain", (0.94, 0.92, 0.88, 0.42), metallic=0.0, roughness=0.88)
    mat_glass = sau.make_pbr_mat("Mat_Loft_WindowGlass", (0.68, 0.80, 0.92, 0.24), metallic=0.0, roughness=0.08)
    mat_veil = sau.make_pbr_mat("Mat_Loft_WindowVeil", (1.0, 0.94, 0.86, 0.09), metallic=0.0, roughness=0.90)
    mat_ext_sil = sau.make_pbr_mat("Mat_Loft_ExteriorSilhouette", (0.032, 0.038, 0.052, 1.0), metallic=0.08, roughness=0.86)
    mat_ext_glow = sau.make_pbr_mat("Mat_Loft_ExteriorWarmGlow", (1.0, 0.84, 0.56, 1.0), metallic=0.0, roughness=0.35, emission=(1.0, 0.78, 0.44), emission_strength=1.4)
    mat_skyline = sau.make_pbr_mat("Mat_Loft_Skyline", (0.94, 0.95, 0.98, 1.0), metallic=0.0, roughness=0.92, emission=(0.90, 0.86, 0.80), emission_strength=0.45)

    stage_root = bpy.data.objects.new("ModernLoftStageAsset", None)
    bpy.context.collection.objects.link(stage_root)

    # 3. Floor & Flush Woven Rug (top strictly at y = 0.000m, rug y = 0.0012m)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_beveled_box_u(bm, uv, 0, Vector((-3.60, -0.06, -2.65)), Vector((3.60, 0.000, 2.95)), bevel=0.004, uv_scale=0.68)
    # Flush woven rug centered gently behind/under character feet (y = 0.0012m <= 0.0015m)
    sau.add_beveled_box_u(bm, uv, 1, Vector((-1.75, 0.000, -1.65)), Vector((1.75, 0.0012, 0.45)), bevel=0.0004, uv_scale=1.4)
    # Subtle rug woven edge border bands
    sau.add_beveled_box_u(bm, uv, 2, Vector((-1.75, 0.0002, -1.65)), Vector((1.75, 0.0013, -1.56)), bevel=0.0003, uv_scale=2.0)
    sau.add_beveled_box_u(bm, uv, 2, Vector((-1.75, 0.0002, 0.36)), Vector((1.75, 0.0013, 0.45)), bevel=0.0003, uv_scale=2.0)
    floor_obj = sau.create_mesh_obj("Loft_FloorAndRug", bm, [mat_parquet, mat_rug, mat_pillow], stage_root)

    # 4. Loft Architecture: Brick Left Wall, Plaster Right Wall, Ceiling I-Beams, Mullioned Window Wall
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    # Left exposed brick wall (x = -2.85) + structural brick pilasters
    sau.add_beveled_box_u(bm, uv, 0, Vector((-3.05, 0.0, -2.55)), Vector((-2.82, 3.35, 2.40)), bevel=0.006, uv_scale=0.62)
    for pz in (-2.05, -0.55, 0.95):
        sau.add_beveled_box_u(bm, uv, 0, Vector((-2.85, 0.0, pz - 0.14)), Vector((-2.66, 3.35, pz + 0.14)), bevel=0.010, uv_scale=0.62)
    # Right Venetian plaster gallery wall (x = +2.85) + baseboards + chair molding
    sau.add_beveled_box_u(bm, uv, 1, Vector((2.82, 0.0, -2.55)), Vector((3.05, 3.35, 2.40)), bevel=0.006, uv_scale=0.55)
    sau.add_beveled_box_u(bm, uv, 2, Vector((2.78, 0.0, -2.50)), Vector((2.83, 0.12, 2.35)), bevel=0.006, uv_scale=1.0)
    sau.add_beveled_box_u(bm, uv, 2, Vector((-2.83, 0.0, -2.50)), Vector((-2.78, 0.12, 2.35)), bevel=0.006, uv_scale=1.0)

    # Back wall piers flanking huge industrial loft window (opening X in [-1.95, 1.95], Y in [0.24, 2.96])
    sau.add_beveled_box_u(bm, uv, 0, Vector((-3.05, 0.0, -2.55)), Vector((-1.95, 3.35, -2.25)), bevel=0.008, uv_scale=0.62)
    sau.add_beveled_box_u(bm, uv, 1, Vector((1.95, 0.0, -2.55)), Vector((3.05, 3.35, -2.25)), bevel=0.008, uv_scale=0.55)
    # Low dado under window + concrete sill
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.02, 0.0, -2.52)), Vector((2.02, 0.24, -2.25)), bevel=0.008, uv_scale=0.6)
    sau.add_beveled_box_u(bm, uv, 3, Vector((-2.04, 0.23, -2.56)), Vector((2.04, 0.29, -2.14)), bevel=0.010, uv_scale=1.0)
    # Upper header lintel over window
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.02, 2.94, -2.55)), Vector((2.02, 3.35, -2.24)), bevel=0.008, uv_scale=0.6)
    # Ceiling slab
    sau.add_beveled_box_u(bm, uv, 1, Vector((-3.10, 3.30, -2.60)), Vector((3.10, 3.45, 2.50)), bevel=0.005, uv_scale=0.45)

    # Industrial black-steel window frame + beveled casing trim + grid mullions (4x3 loft muntins)
    sau.add_beveled_box_u(bm, uv, 2, Vector((-1.98, 0.27, -2.36)), Vector((-1.91, 2.96, -2.22)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 2, Vector((1.91, 0.27, -2.36)), Vector((1.98, 2.96, -2.22)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 2, Vector((-1.98, 2.90, -2.36)), Vector((1.98, 2.97, -2.22)), bevel=0.006)
    # Recessed warm architectural LED cove strip tucked inside upper window lintel
    sau.add_beveled_box_u(bm, uv, 5, Vector((-1.90, 2.92, -2.23)), Vector((1.90, 2.945, -2.19)), bevel=0.003)
    # Brushed-brass sheer curtain rod & wall mounting brackets above window opening
    sau.add_curved_tube_u(bm, uv, 6, [Vector((-2.06, 2.96, -2.17)), Vector((2.06, 2.96, -2.17))], [0.011, 0.011], segs=12)
    for bx in (-1.98, 1.98):
        sau.add_beveled_box_u(bm, uv, 6, Vector((bx - 0.015, 2.94, -2.25)), Vector((bx + 0.015, 2.98, -2.16)), bevel=0.003)
    for mx in (-0.98, 0.0, 0.98):
        sau.add_beveled_box_u(bm, uv, 2, Vector((mx - 0.026, 0.28, -2.35)), Vector((mx + 0.026, 2.94, -2.24)), bevel=0.005)
    for my in (1.12, 2.02):
        sau.add_beveled_box_u(bm, uv, 2, Vector((-1.96, my - 0.022, -2.34)), Vector((1.96, my + 0.022, -2.25)), bevel=0.005)

    # Exposed industrial steel ceiling I-beams & track lighting rail
    for bz in (-1.65, -0.25, 1.15):
        sau.add_beveled_box_u(bm, uv, 2, Vector((-2.88, 3.12, bz - 0.06)), Vector((2.88, 3.31, bz + 0.06)), bevel=0.006)
        sau.add_beveled_box_u(bm, uv, 2, Vector((-2.88, 3.09, bz - 0.11)), Vector((2.88, 3.13, bz + 0.11)), bevel=0.004)
    # Gallery framed abstract canvas prints on right wall
    for ay, az, w_art, h_art in ((1.68, -1.15, 0.62, 0.78), (1.72, -0.20, 0.50, 0.64)):
        sau.add_beveled_box_u(bm, uv, 3, Vector((2.76, ay - h_art * 0.5, az - w_art * 0.5)), Vector((2.83, ay + h_art * 0.5, az + w_art * 0.5)), bevel=0.006)
        sau.add_beveled_box_u(bm, uv, 4, Vector((2.74, ay - h_art * 0.44, az - w_art * 0.44)), Vector((2.77, ay + h_art * 0.44, az + w_art * 0.44)), bevel=0.002)
    arch_obj = sau.create_mesh_obj("Loft_Architecture", bm, [mat_brick, mat_plaster, mat_steel, mat_walnut, mat_art_frame, mat_cove_glow, mat_brass], stage_root)

    # 5. Sculpted Furniture & Decor (ALL strictly behind z <= -0.95 or |x| >= 2.05!)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    # A. Mid-century sculpted boucle sofa at x in [-1.92, -0.32], z in [-1.88, -1.04]
    sx0, sx1, sz0, sz1 = -1.92, -0.32, -1.88, -1.04
    # Walnut plinth base + 4 tapered legs
    sau.add_beveled_box_u(bm, uv, 0, Vector((sx0 + 0.04, 0.14, sz0 + 0.05)), Vector((sx1 - 0.04, 0.22, sz1 - 0.05)), bevel=0.008)
    for lx in (sx0 + 0.12, sx1 - 0.12):
        for lz in (sz0 + 0.12, sz1 - 0.12):
            sau.add_cylinder_u(bm, uv, 0, Vector((lx, 0.0, lz)), 0.018, 0.030, 0.15, segs=16)
    # Sculpted rounded backrest + two plush armrests + two plump seat cushions
    sau.add_beveled_box_u(bm, uv, 1, Vector((sx0, 0.21, sz0)), Vector((sx1, 0.78, sz0 + 0.22)), bevel=0.048, segments=3, smooth=True)
    sau.add_beveled_box_u(bm, uv, 1, Vector((sx0, 0.21, sz0)), Vector((sx0 + 0.17, 0.62, sz1)), bevel=0.038, segments=3, smooth=True)
    sau.add_beveled_box_u(bm, uv, 1, Vector((sx1 - 0.17, 0.21, sz0)), Vector((sx1, 0.62, sz1)), bevel=0.038, segments=3, smooth=True)
    for cx0, cx1 in ((sx0 + 0.17, -1.125), (-1.115, sx1 - 0.17)):
        sau.add_beveled_box_u(bm, uv, 1, Vector((cx0, 0.22, sz0 + 0.20)), Vector((cx1, 0.43, sz1 + 0.02)), bevel=0.045, segments=3, smooth=True)
        sau.add_beveled_box_u(bm, uv, 1, Vector((cx0 + 0.02, 0.41, sz0 + 0.18)), Vector((cx1 - 0.02, 0.80, sz0 + 0.34)), bevel=0.042, segments=3, smooth=True)
    # Accent terracotta throw pillows
    sau.add_uv_sphere_u(bm, uv, 2, Vector((sx0 + 0.30, 0.56, sz0 + 0.36)), 0.15, Vector((1.15, 0.95, 0.48)))
    sau.add_uv_sphere_u(bm, uv, 2, Vector((sx1 - 0.30, 0.54, sz0 + 0.36)), 0.14, Vector((1.10, 0.92, 0.46)))

    # B. Walnut & Brass Credenza Sideboard at x in [0.55, 1.98], z in [-2.05, -1.52]
    sau.add_beveled_box_u(bm, uv, 0, Vector((0.55, 0.18, -2.05)), Vector((1.98, 0.72, -1.52)), bevel=0.012)
    for lx in (0.66, 1.87):
        for lz in (-1.96, -1.61):
            sau.add_cylinder_u(bm, uv, 3, Vector((lx, 0.0, lz)), 0.014, 0.020, 0.19, segs=14)
    # Brass drawer pulls + ceramic sculptural vase + beveled tableware coffee tray + vinyl deck & art books
    for px in (0.85, 1.26, 1.68):
        sau.add_beveled_box_u(bm, uv, 3, Vector((px - 0.07, 0.55, -1.52)), Vector((px + 0.07, 0.58, -1.49)), bevel=0.004)
    sau.add_lathe_u(bm, uv, 4, Vector((0.88, 0.72, -1.78)), [(0.055, 0.0), (0.095, 0.09), (0.088, 0.21), (0.042, 0.29), (0.048, 0.34), (0.038, 0.34)], segs=28)
    sau.add_lathe_u(bm, uv, 5, Vector((1.06, 0.72, -1.72)), [(0.042, 0.0), (0.064, 0.06), (0.052, 0.15), (0.032, 0.19)], segs=24)
    # Beveled walnut coffee tray + ceramic pour-over carafe & mug
    sau.add_beveled_box_u(bm, uv, 0, Vector((1.14, 0.72, -1.94)), Vector((1.40, 0.736, -1.66)), bevel=0.004)
    sau.add_lathe_u(bm, uv, 4, Vector((1.22, 0.736, -1.82)), [(0.046, 0.0), (0.052, 0.045), (0.030, 0.115), (0.036, 0.145), (0.032, 0.145)], segs=20, cap_top=False)
    sau.add_lathe_u(bm, uv, 4, Vector((1.33, 0.736, -1.74)), [(0.030, 0.0), (0.032, 0.062), (0.029, 0.064)], segs=18, cap_top=False)
    # Minimalist vinyl turntable plinth + platter + brass tonearm alongside art books
    sau.add_beveled_box_u(bm, uv, 8, Vector((1.46, 0.72, -1.96)), Vector((1.88, 0.768, -1.64)), bevel=0.006)
    sau.add_cylinder_u(bm, uv, 3, Vector((1.63, 0.768, -1.80)), 0.132, 0.130, 0.012, segs=28)
    sau.add_cylinder_u(bm, uv, 8, Vector((1.63, 0.780, -1.80)), 0.122, 0.122, 0.004, segs=28)
    sau.add_curved_tube_u(bm, uv, 3, [Vector((1.81, 0.782, -1.90)), Vector((1.79, 0.790, -1.78)), Vector((1.72, 0.786, -1.72))], [0.006, 0.005, 0.005], segs=8)
    sau.add_beveled_box_u(bm, uv, 2, Vector((0.60, 0.72, -1.92)), Vector((0.82, 0.752, -1.68)), bevel=0.004)
    sau.add_beveled_box_u(bm, uv, 4, Vector((0.62, 0.752, -1.90)), Vector((0.80, 0.780, -1.70)), bevel=0.004)

    # C. Arched Brushed-Brass Floor Lamp at (2.26, 0, -1.42) curving gracefully over right corner
    sau.add_cylinder_u(bm, uv, 4, Vector((2.26, 0.0, -1.42)), 0.17, 0.16, 0.055, segs=28)
    arc_pts = [
        Vector((2.26, 0.05, -1.42)), Vector((2.26, 1.10, -1.42)),
        Vector((2.22, 1.85, -1.36)), Vector((2.05, 2.24, -1.24)),
        Vector((1.76, 2.30, -1.14)), Vector((1.62, 2.15, -1.08)),
    ]
    sau.add_curved_tube_u(bm, uv, 3, arc_pts, [0.015, 0.014, 0.013, 0.012, 0.011, 0.010], segs=12)
    sau.add_lathe_u(bm, uv, 7, Vector((1.62, 1.92, -1.08)), [(0.19, 0.0), (0.17, 0.13), (0.12, 0.23), (0.03, 0.25)], segs=28, cap_bottom=False)

    # D. Suspended Industrial 3-Pendant Brass Chandelier Bar (gracefully visible in upper loft frame)
    sau.add_beveled_box_u(bm, uv, 8, Vector((-1.15, 2.98, -1.28)), Vector((1.15, 3.04, -1.22)), bevel=0.006)
    for px in (-0.82, 0.0, 0.82):
        sau.add_cylinder_u(bm, uv, 8, Vector((px, 2.18, -1.25)), 0.008, 0.008, 0.82, segs=10)
        sau.add_lathe_u(bm, uv, 3, Vector((px, 2.06, -1.25)), [(0.145, 0.0), (0.120, 0.06), (0.048, 0.13), (0.025, 0.17)], segs=24, cap_bottom=False)
        sau.add_uv_sphere_u(bm, uv, 7, Vector((px, 2.05, -1.25)), 0.048, segs=14, rings=10)

    # E. Potted Botanical Fiddle-Leaf Fig in Fluted Terracotta Planter at (-2.26, 0, -1.58)
    sau.add_lathe_u(bm, uv, 5, Vector((-2.26, 0.0, -1.58)), [(0.14, 0.0), (0.18, 0.16), (0.20, 0.34), (0.215, 0.37), (0.195, 0.38)], segs=28, cap_top=False)
    sau.add_curved_tube_u(bm, uv, 0, [Vector((-2.26, 0.30, -1.58)), Vector((-2.22, 0.72, -1.54)), Vector((-2.28, 1.18, -1.52))], [0.022, 0.017, 0.012], segs=10)
    for li in range(15):
        ang = li * (360.0 / 15.0) + (li % 3) * 14.0
        h_l = 0.62 + (li % 5) * 0.14
        sau.add_arched_leaf_u(
            bm, uv, 6,
            Vector((-2.25 + math.cos(math.radians(ang)) * 0.04, h_l, -1.55 + math.sin(math.radians(ang)) * 0.04)),
            yaw_deg=ang, pitch_deg=24.0 + (li % 3) * 15.0, length=0.32 + (li % 2) * 0.06, max_width=0.17,
        )

    furn_obj = sau.create_mesh_obj(
        "Loft_Furniture",
        bm,
        [mat_walnut, mat_sofa, mat_pillow, mat_brass, mat_ceramic, mat_terracotta, mat_foliage, mat_lamp_glow, mat_steel],
        stage_root,
    )

    # 6. Tall Loft Window Glass Pane + Soft Sheer Pleated Side Curtains + Exterior Bloom Veil
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_quad_u(bm, uv, 0, Vector((-1.96, 0.28, -2.30)), Vector((1.96, 0.28, -2.30)), Vector((1.96, 2.94, -2.30)), Vector((-1.96, 2.94, -2.30)), Vector((0, 0, 1)))
    glass_obj = sau.create_mesh_obj("Loft_Window_Glass", bm, [mat_glass], stage_root, recalc_normals=False)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_sheer_curtain_drape_u(bm, uv, 0, -1.96, -1.44, 0.26, 2.95, -2.17, pleats=6, amp=0.030, pinch_side=-1.0)
    sau.add_sheer_curtain_drape_u(bm, uv, 0, 1.44, 1.96, 0.26, 2.95, -2.17, pleats=6, amp=0.030, pinch_side=1.0)
    sheer_obj = sau.create_mesh_obj("Loft_SheerCurtains", bm, [mat_sheer], stage_root, recalc_normals=False)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_quad_u(bm, uv, 0, Vector((3.40, 0.15, -4.45)), Vector((-3.40, 0.15, -4.45)), Vector((-3.40, 3.25, -4.45)), Vector((3.40, 3.25, -4.45)), Vector((0, 0, 1)))
    veil_obj = sau.create_mesh_obj("Loft_Window_BloomVeil", bm, [mat_veil], stage_root, recalc_normals=False)

    # 7A. Layer 1 Foreground Exterior Architectural Silhouettes (Juliet balcony ledge, flanking rooftop gables & HVAC units)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    # Exterior steel Juliet balcony coping & slender rail just outside tall loft window
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.25, 0.14, -2.72)), Vector((2.25, 0.26, -2.38)), bevel=0.008)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.15, 0.54, -2.70)), Vector((2.15, 0.58, -2.65)), bevel=0.004)
    for rx in (-2.0, -1.0, 0.0, 1.0, 2.0):
        sau.add_beveled_box_u(bm, uv, 0, Vector((rx - 0.015, 0.24, -2.69)), Vector((rx + 0.015, 0.56, -2.66)), bevel=0.002)
    # Neighboring rooftop gable silhouettes + flat parapet ledges & dark louvered AC units framing far outer vista flanks
    sau.add_gable_roof_silhouette_u(bm, uv, 0, -4.65, -2.55, -0.60, 0.72, 1.06, -4.25, -3.20)
    sau.add_gable_roof_silhouette_u(bm, uv, 0, 2.55, 4.65, -0.60, 0.68, 1.02, -4.15, -3.15)
    # Flat stepped rooftop mechanical ledges holding AC condenser units cleanly in front of gables (dark metal grilles, never emissive!)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-3.20, -0.50, -3.20)), Vector((-2.35, 0.52, -2.84)), bevel=0.010)
    sau.add_beveled_box_u(bm, uv, 0, Vector((2.35, -0.50, -3.18)), Vector((3.20, 0.48, -2.82)), bevel=0.010)
    sau.add_rooftop_ac_unit_u(bm, uv, 0, 0, Vector((-2.72, 0.52, -3.02)), width=0.40, height=0.28, depth=0.22)
    sau.add_rooftop_ac_unit_u(bm, uv, 0, 0, Vector((2.72, 0.48, -3.00)), width=0.38, height=0.26, depth=0.22)
    # Subtle warm interior stairwell accent peeking on distant flanking rooftop wall
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.88, 0.22, -2.83)), Vector((-2.68, 0.40, -2.81)), bevel=0.002)
    sau.add_beveled_box_u(bm, uv, 1, Vector((2.68, 0.20, -2.81)), Vector((2.88, 0.38, -2.79)), bevel=0.002)
    # Exterior balcony foliage accents near far window edge
    for li in range(7):
        ang = li * 48.0 - 20.0
        sau.add_arched_leaf_u(bm, uv, 2, Vector((-1.78, 0.30 + (li % 3) * 0.08, -2.56)), yaw_deg=ang, pitch_deg=35.0 + (li % 2) * 18.0, length=0.24, max_width=0.09)
    fg_ext_obj = sau.create_mesh_obj("Loft_Exterior_Foreground", bm, [mat_ext_sil, mat_ext_glow, mat_foliage], stage_root)

    # 7B. Layer 2 Midground High-Res Painted Day/Sunset/Night Anime City Panorama Arc (zero dot-grid boxes!)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_curved_vista_arc_u(bm, uv, 0, Vector((0.0, 0.0, -0.35)), radius=6.6, y_min=-0.65, y_max=5.10, half_angle_deg=64.0, segs_u=36, segs_v=6)
    skyline_obj = sau.create_mesh_obj("Loft_Exterior_Skyline", bm, [mat_skyline], stage_root, recalc_normals=False)

    # 8. Bake Cycles OIDN Day / Sunset / Night GI Lightmaps onto TEXCOORD_1 (UVLightmap)
    def setup_loft_lights(mode: str, w_bg, add_area, add_point):
        if mode == "Day":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.72, 0.84, 1.0, 1.0)
                w_bg.inputs["Strength"].default_value = 0.72
            add_area("GI_LoftWinSky", Vector((0.0, 1.75, -2.85)), Vector((0.0, 0.95, 0.45)), 195.0, (0.90, 0.96, 1.0), 2.8)
            add_area("GI_LoftSun", Vector((-1.4, 2.45, -3.50)), Vector((0.4, 0.45, 0.35)), 210.0, (1.0, 0.94, 0.84), 0.9)
            add_area("GI_LoftFill", Vector((0.0, 2.05, 2.30)), Vector((0.0, 1.0, -1.8)), 52.0, (0.92, 0.94, 1.0), 2.8)
        elif mode == "Sunset":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.76, 0.46, 0.56, 1.0)
                w_bg.inputs["Strength"].default_value = 0.55
            add_area("GI_LoftWinSunset", Vector((0.0, 1.65, -2.85)), Vector((0.0, 0.95, 0.45)), 165.0, (1.0, 0.62, 0.36), 2.8)
            add_point("GI_LoftArcLamp", Vector((1.62, 1.98, -1.08)), 45.0, (1.0, 0.78, 0.46), 0.20)
            add_point("GI_LoftPendant", Vector((0.0, 2.32, -1.25)), 38.0, (1.0, 0.82, 0.54), 0.24)
            add_area("GI_LoftFill", Vector((0.0, 1.95, 2.25)), Vector((0.0, 1.0, -1.8)), 34.0, (0.90, 0.72, 0.78), 2.8)
        else:
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.16, 0.22, 0.44, 1.0)
                w_bg.inputs["Strength"].default_value = 0.36
            add_area("GI_LoftMoon", Vector((-0.6, 1.85, -2.85)), Vector((0.0, 0.90, 0.35)), 68.0, (0.48, 0.66, 1.0), 2.6)
            add_point("GI_LoftArcLamp", Vector((1.62, 1.98, -1.08)), 62.0, (1.0, 0.76, 0.42), 0.22)
            for px in (-0.82, 0.0, 0.82):
                add_point(f"GI_LoftPend_{px:.1f}", Vector((px, 2.32, -1.25)), 34.0, (1.0, 0.80, 0.52), 0.18)
            add_area("GI_LoftFill", Vector((0.0, 1.95, 2.25)), Vector((0.0, 1.0, -1.8)), 22.0, (0.46, 0.52, 0.74), 2.8)

    sau.bake_stage_gi_lightmaps(
        STAGE_NAME,
        [
            (floor_obj, (0.02, 0.02, 0.48, 0.48)),
            (arch_obj, (0.52, 0.02, 0.98, 0.98)),
            (furn_obj, (0.02, 0.52, 0.48, 0.98)),
        ],
        [glass_obj, sheer_obj, veil_obj, fg_ext_obj, skyline_obj],
        setup_loft_lights,
        gi_size=1024,
        samples=96,
        material_albedo_paths={
            mat_parquet: tex_parquet["albedo"],
            mat_brick: tex_brick["albedo"],
            mat_plaster: tex_plaster["albedo"],
            mat_rug: tex_rug["albedo"],
            mat_sofa: tex_sofa["albedo"],
        },
    )

    sau.export_stage_glb_dual("miyuki_modern_loft.glb", STAGE_NAME)


if __name__ == "__main__":
    build_modern_loft()
