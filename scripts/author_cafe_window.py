"""Blender 5.3 Architectural Authoring Script: Cafe Window Stage (miyuki_cafe_window.glb).

Design:
  - Warm walnut plank & café floor strictly at y = 0.000m
  - Espresso oak wainscot paneling + warm cream stucco upper walls + timber rafters
  - Wide cafe picture window (z = -2.05m) with beveled mullions, deep oak sill, exterior cafe awning,
    rain-streaked glass pane, and twilight European/Tokyo street silhouette
  - Two marble-top brass bistro tables (strictly behind z <= -0.78m) with lathe-turned espresso cups,
    saucers, croissants, flower bud vases, and 4 sculpted bentwood cafe chairs
  - Three suspended ribbed-amber glass pendant lamps + chalkboard menu + mug shelf + sill herb planters
  - Strictly clear standing/dance zone: X in [-1.95, 1.95], Z in [-0.62, 1.15]
  - Cycles OIDN Day / Sunset / Night GI lightmaps baked onto UVLightmap (TEXCOORD_1)

Usage:
    blender --background --python scripts/author_cafe_window.py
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

STAGE_NAME = "CafeWindow"


def build_cafe_window() -> None:
    sau.clear_scene()

    tex_floor = sau.gen_parquet_pbr(STAGE_NAME, "Cafe_WoodFloor", tint=(0.50, 0.34, 0.22), size=512)
    tex_wall = sau.gen_plaster_pbr(STAGE_NAME, "Cafe_CreamWall", tint=(0.90, 0.84, 0.74), size=512)
    tex_wainscot = sau.gen_parquet_pbr(STAGE_NAME, "Cafe_EspressoWood", tint=(0.28, 0.18, 0.12), size=256)
    tex_cushion = sau.gen_fabric_pbr(STAGE_NAME, "Cafe_CushionFabric", tint=(0.58, 0.34, 0.24), size=256)
    sau.ensure_stage_vista_panoramas(STAGE_NAME, "Cafe", "Cafe_Street_Emissive.png", stage_theme="cafe", compat_mode="Sunset")

    mat_floor = sau.make_pbr_mat("Mat_Cafe_WoodFloor", (0.50, 0.34, 0.22, 1.0), metallic=0.0, roughness=0.46)
    mat_wall = sau.make_pbr_mat("Mat_Cafe_CreamWall", (0.90, 0.84, 0.74, 1.0), metallic=0.0, roughness=0.76)
    mat_wainscot = sau.make_pbr_mat("Mat_Cafe_EspressoWood", (0.28, 0.18, 0.12, 1.0), metallic=0.0, roughness=0.44)
    mat_marble = sau.make_pbr_mat("Mat_Cafe_Marble", (0.93, 0.90, 0.86, 1.0), metallic=0.0, roughness=0.22)
    mat_brass = sau.make_pbr_mat("Mat_Cafe_Brass", (0.84, 0.67, 0.34, 1.0), metallic=0.86, roughness=0.28)
    mat_cushion = sau.make_pbr_mat("Mat_Cafe_Cushion", (0.58, 0.34, 0.24, 1.0), metallic=0.0, roughness=0.82)
    mat_porcelain = sau.make_pbr_mat("Mat_Cafe_Porcelain", (0.96, 0.94, 0.90, 1.0), metallic=0.0, roughness=0.18)
    mat_pastry = sau.make_pbr_mat("Mat_Cafe_Pastry", (0.76, 0.50, 0.24, 1.0), metallic=0.0, roughness=0.62)
    mat_awning = sau.make_pbr_mat("Mat_Cafe_AwningGreen", (0.18, 0.38, 0.28, 1.0), metallic=0.0, roughness=0.78)
    mat_chalkboard = sau.make_pbr_mat("Mat_Cafe_Chalkboard", (0.14, 0.17, 0.16, 1.0), metallic=0.0, roughness=0.88)
    mat_foliage = sau.make_pbr_mat("Mat_Cafe_HerbFoliage", (0.24, 0.48, 0.24, 1.0), metallic=0.0, roughness=0.55)
    mat_pendant_glow = sau.make_pbr_mat("Mat_Cafe_PendantGlow", (1.0, 0.86, 0.58, 1.0), metallic=0.0, roughness=0.24, emission=(1.0, 0.76, 0.42), emission_strength=2.6)
    mat_cove_glow = sau.make_pbr_mat("Mat_Cafe_CoveGlow", (1.0, 0.86, 0.56, 1.0), metallic=0.0, roughness=0.30, emission=(1.0, 0.78, 0.42), emission_strength=2.0)
    mat_sheer = sau.make_pbr_mat("Mat_Cafe_SheerCurtain", (0.96, 0.93, 0.86, 0.44), metallic=0.0, roughness=0.88)
    mat_glass = sau.make_pbr_mat("Mat_Cafe_WindowGlass", (0.74, 0.82, 0.88, 0.22), metallic=0.0, roughness=0.08)
    mat_veil = sau.make_pbr_mat("Mat_Cafe_WindowVeil", (1.0, 0.90, 0.74, 0.09), metallic=0.0, roughness=0.90)
    mat_ext_sil = sau.make_pbr_mat("Mat_Cafe_ExteriorSilhouette", (0.036, 0.030, 0.038, 1.0), metallic=0.10, roughness=0.84)
    mat_lamp_ext = sau.make_pbr_mat("Mat_Cafe_StreetLampGlow", (1.0, 0.86, 0.52, 1.0), metallic=0.0, roughness=0.25, emission=(1.0, 0.78, 0.40), emission_strength=2.3)
    mat_street = sau.make_pbr_mat("Mat_Cafe_ExteriorStreet", (0.96, 0.94, 0.92, 1.0), metallic=0.0, roughness=0.90, emission=(0.98, 0.86, 0.72), emission_strength=0.45)

    stage_root = bpy.data.objects.new("CafeWindowStageAsset", None)
    bpy.context.collection.objects.link(stage_root)

    # 1. Warm Cafe Plank Floor (strictly y = 0.000m)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_beveled_box_u(bm, uv, 0, Vector((-3.40, -0.06, -2.35)), Vector((3.40, 0.000, 2.75)), bevel=0.004, uv_scale=0.72)
    floor_obj = sau.create_mesh_obj("Cafe_Floor", bm, [mat_floor], stage_root)

    # 2. Cafe Architecture: Wainscot, Cream Plaster, Timber Mullioned Picture Window, Rafters, Awning, Chalkboard
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    # Left & right walls (wainscot lower + cream plaster upper)
    for sx_lo, sx_hi in ((-2.85, -2.62), (2.62, 2.85)):
        sau.add_beveled_box_u(bm, uv, 0, Vector((sx_lo, 0.0, -2.25)), Vector((sx_hi, 0.94, 2.25)), bevel=0.006, uv_scale=0.9)
        sau.add_beveled_box_u(bm, uv, 1, Vector((sx_lo, 0.94, -2.25)), Vector((sx_hi, 3.25, 2.25)), bevel=0.006, uv_scale=0.55)
        rail_x = sx_hi if sx_hi < 0 else sx_lo
        sau.add_beveled_box_u(bm, uv, 0, Vector((rail_x - 0.035, 0.91, -2.22)), Vector((rail_x + 0.035, 0.98, 2.22)), bevel=0.008)

    # Back wall piers flanking wide cafe picture window (opening X in [-1.92, 1.92], Y in [0.84, 2.74], Z = -2.05)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.85, 0.0, -2.28)), Vector((-1.92, 0.94, -1.98)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.85, 0.94, -2.28)), Vector((-1.92, 3.25, -1.98)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 0, Vector((1.92, 0.0, -2.28)), Vector((2.85, 0.94, -1.98)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 1, Vector((1.92, 0.94, -2.28)), Vector((2.85, 3.25, -1.98)), bevel=0.006)
    # Under-window espresso paneling + deep warm oak window bar sill
    sau.add_beveled_box_u(bm, uv, 0, Vector((-1.96, 0.0, -2.24)), Vector((1.96, 0.84, -1.98)), bevel=0.008)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.02, 0.83, -2.26)), Vector((2.02, 0.89, -1.78)), bevel=0.010)
    # Upper window frieze & ceiling + exposed timber rafters
    sau.add_beveled_box_u(bm, uv, 1, Vector((-1.98, 2.74, -2.28)), Vector((1.98, 3.25, -1.98)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.90, 3.20, -2.30)), Vector((2.90, 3.34, 2.30)), bevel=0.004)
    for rz in (-1.55, -0.45, 0.65):
        sau.add_beveled_box_u(bm, uv, 0, Vector((-2.70, 3.04, rz - 0.065)), Vector((2.70, 3.22, rz + 0.065)), bevel=0.008)

    # Timber window mullions + classic European transom bar + recessed warm brass cove & curtain rod
    for mx in (-1.92, -0.96, 0.0, 0.96, 1.92):
        sau.add_beveled_box_u(bm, uv, 0, Vector((mx - 0.036, 0.86, -2.14)), Vector((mx + 0.036, 2.76, -2.01)), bevel=0.007)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-1.95, 2.24, -2.14)), Vector((1.95, 2.31, -2.01)), bevel=0.007)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-1.95, 2.71, -2.14)), Vector((1.95, 2.78, -1.99)), bevel=0.007)
    # Warm architectural LED cove strip tucked under upper transom & window header
    sau.add_beveled_box_u(bm, uv, 4, Vector((-1.88, 2.22, -2.03)), Vector((1.88, 2.245, -1.99)), bevel=0.002)
    sau.add_curved_tube_u(bm, uv, 5, [Vector((-2.02, 2.74, -1.96)), Vector((2.02, 2.74, -1.96))], [0.010, 0.010], segs=12)

    # Exterior cafe striped green-and-cream awning + scalloped front valance visible outside upper window
    for ai in range(9):
        ax0 = -2.05 + ai * (4.10 / 9.0)
        ax1 = ax0 + (4.10 / 9.0)
        m_idx = 2 if (ai % 2 == 0) else 1
        sau.add_beveled_box_u(bm, uv, m_idx, Vector((ax0, 2.52, -2.72)), Vector((ax1, 2.66, -2.20)), bevel=0.004)
        sau.add_beveled_box_u(bm, uv, m_idx, Vector((ax0 + 0.01, 2.44, -2.73)), Vector((ax1 - 0.01, 2.54, -2.69)), bevel=0.004)

    # Framed cafe chalkboard menu on left wall + floating espresso shelf on right wall
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.63, 1.32, -1.55)), Vector((-2.56, 2.26, -0.48)), bevel=0.008)
    sau.add_beveled_box_u(bm, uv, 3, Vector((-2.57, 1.38, -1.49)), Vector((-2.54, 2.20, -0.54)), bevel=0.003)
    sau.add_beveled_box_u(bm, uv, 0, Vector((2.38, 1.52, -1.55)), Vector((2.63, 1.56, -0.55)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 0, Vector((2.38, 1.94, -1.55)), Vector((2.63, 1.98, -0.55)), bevel=0.006)
    arch_obj = sau.create_mesh_obj("Cafe_Architecture", bm, [mat_wainscot, mat_wall, mat_awning, mat_chalkboard, mat_cove_glow, mat_brass], stage_root)

    # 3. Cafe Furniture & Props (Bistro tables & chairs strictly behind z <= -0.78m!)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    for side in (-1.0, 1.0):
        tx, tz = side * 1.24, -1.26
        # Round marble bistro tabletop + brass rim + turned cast-brass pedestal base
        sau.add_lathe_u(bm, uv, 0, Vector((tx, 0.72, tz)), [(0.36, 0.0), (0.37, 0.015), (0.365, 0.032), (0.35, 0.036)], segs=32)
        sau.add_lathe_u(bm, uv, 1, Vector((tx, 0.718, tz)), [(0.372, 0.002), (0.378, 0.018), (0.372, 0.032)], segs=32, cap_bottom=False, cap_top=False)
        sau.add_lathe_u(bm, uv, 1, Vector((tx, 0.0, tz)), [(0.23, 0.0), (0.21, 0.03), (0.06, 0.10), (0.036, 0.36), (0.048, 0.44), (0.032, 0.68), (0.14, 0.72)], segs=24)

        # Porcelain latte cup & saucer with sculpted handle + brass spoon + croissant plate + sugar jar + bud vase
        cup_x, cup_z = tx - side * 0.11, tz + 0.08
        sau.add_lathe_u(bm, uv, 4, Vector((cup_x, 0.756, cup_z)), [(0.044, 0.0), (0.066, 0.010), (0.062, 0.013)], segs=22)
        sau.add_lathe_u(bm, uv, 4, Vector((cup_x, 0.766, cup_z)), [(0.030, 0.0), (0.042, 0.038), (0.046, 0.062), (0.041, 0.064)], segs=22, cap_top=False)
        sau.add_curved_tube_u(bm, uv, 4, [
            Vector((cup_x - side * 0.042, 0.818, cup_z)),
            Vector((cup_x - side * 0.066, 0.812, cup_z)),
            Vector((cup_x - side * 0.064, 0.788, cup_z)),
            Vector((cup_x - side * 0.038, 0.782, cup_z)),
        ], [0.0045, 0.0045, 0.0045, 0.0045], segs=8)
        sau.add_beveled_box_u(bm, uv, 1, Vector((cup_x + side * 0.038, 0.766, cup_z + 0.018)), Vector((cup_x + side * 0.112, 0.771, cup_z + 0.028)), bevel=0.001)
        sau.add_lathe_u(bm, uv, 4, Vector((tx + side * 0.12, 0.756, tz - 0.04)), [(0.062, 0.0), (0.088, 0.010), (0.084, 0.014)], segs=22)
        sau.add_uv_sphere_u(bm, uv, 5, Vector((tx + side * 0.12, 0.785, tz - 0.04)), 0.042, Vector((1.45, 0.65, 0.85)), segs=14, rings=8)
        # Brass-lidded cafe sugar jar + bud vase with leafy stem
        sau.add_lathe_u(bm, uv, 4, Vector((tx - side * 0.16, 0.756, tz - 0.10)), [(0.028, 0.0), (0.034, 0.030), (0.030, 0.056)], segs=18)
        sau.add_lathe_u(bm, uv, 1, Vector((tx - side * 0.16, 0.812, tz - 0.10)), [(0.031, 0.0), (0.020, 0.014), (0.008, 0.024)], segs=16)
        sau.add_lathe_u(bm, uv, 1, Vector((tx, 0.756, tz - 0.14)), [(0.024, 0.0), (0.036, 0.045), (0.016, 0.115), (0.022, 0.135)], segs=18)
        sau.add_arched_leaf_u(bm, uv, 7, Vector((tx, 0.885, tz - 0.14)), yaw_deg=side * 42.0, pitch_deg=64.0, length=0.11, max_width=0.038)
        sau.add_arched_leaf_u(bm, uv, 7, Vector((tx, 0.885, tz - 0.14)), yaw_deg=-side * 120.0, pitch_deg=58.0, length=0.10, max_width=0.034)

        # Two sculpted bentwood cafe chairs tucked neatly beside each table (all z <= -0.96)
        for ch_dir in (-1.0, 1.0):
            cx = tx + ch_dir * 0.48
            cz = tz - 0.08
            sau.add_lathe_u(bm, uv, 3, Vector((cx, 0.43, cz)), [(0.19, 0.0), (0.205, 0.022), (0.195, 0.048), (0.16, 0.056)], segs=24)
            # Four tapered bentwood legs
            for lx_o, lz_o in ((-0.14, -0.14), (0.14, -0.14), (-0.14, 0.14), (0.14, 0.14)):
                sau.add_curved_tube_u(bm, uv, 2, [Vector((cx + lx_o * 1.15, 0.0, cz + lz_o * 1.15)), Vector((cx + lx_o, 0.44, cz + lz_o))], [0.013, 0.015], segs=8)
            # Bentwood curved backrest hoop
            hoop_pts = [
                Vector((cx + ch_dir * 0.14, 0.45, cz - 0.12)),
                Vector((cx + ch_dir * 0.18, 0.68, cz - 0.14)),
                Vector((cx + ch_dir * 0.20, 0.86, cz)),
                Vector((cx + ch_dir * 0.18, 0.68, cz + 0.14)),
                Vector((cx + ch_dir * 0.14, 0.45, cz + 0.12)),
            ]
            sau.add_curved_tube_u(bm, uv, 2, hoop_pts, [0.015, 0.015, 0.016, 0.015, 0.015], segs=10)

    # Three ribbed-amber glass cafe pendant lamps suspended at y = 2.28m, z = -1.24m
    for px in (-1.18, 0.0, 1.18):
        sau.add_cylinder_u(bm, uv, 2, Vector((px, 2.38, -1.24)), 0.007, 0.007, 0.85, segs=10)
        sau.add_lathe_u(bm, uv, 1, Vector((px, 2.34, -1.24)), [(0.042, 0.0), (0.032, 0.06), (0.022, 0.09)], segs=18)
        sau.add_lathe_u(bm, uv, 6, Vector((px, 2.15, -1.24)), [(0.145, 0.0), (0.155, 0.05), (0.125, 0.14), (0.048, 0.20)], segs=24, cap_bottom=False)
        sau.add_uv_sphere_u(bm, uv, 6, Vector((px, 2.21, -1.24)), 0.045, segs=12, rings=8)

    # Window-sill herb planter boxes + ceramic espresso cups on wall shelf
    for hx in (-1.42, 0.0, 1.42):
        sau.add_beveled_box_u(bm, uv, 2, Vector((hx - 0.22, 0.89, -1.99)), Vector((hx + 0.22, 1.03, -1.82)), bevel=0.008)
        for li in range(8):
            ang = li * 45.0 + hx * 20.0
            sau.add_arched_leaf_u(
                bm, uv, 7,
                Vector((hx + (li % 3 - 1) * 0.09, 1.02, -1.91)),
                yaw_deg=ang, pitch_deg=48.0 + (li % 2) * 18.0, length=0.14, max_width=0.065,
            )
    for my in (1.56, 1.98):
        for mz in (-1.36, -1.14, -0.92, -0.72):
            sau.add_lathe_u(bm, uv, 4, Vector((2.49, my, mz)), [(0.032, 0.0), (0.038, 0.055), (0.036, 0.088)], segs=16)

    furn_obj = sau.create_mesh_obj(
        "Cafe_Furniture",
        bm,
        [mat_marble, mat_brass, mat_wainscot, mat_cushion, mat_porcelain, mat_pastry, mat_pendant_glow, mat_foliage],
        stage_root,
    )

    # 4. Cafe Rain-Streaked Window Glass Pane + Soft Sheer Side Curtains + Exterior Bloom Veil
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_quad_u(bm, uv, 0, Vector((-1.92, 0.86, -2.06)), Vector((1.92, 0.86, -2.06)), Vector((1.92, 2.74, -2.06)), Vector((-1.92, 2.74, -2.06)), Vector((0, 0, 1)))
    glass_obj = sau.create_mesh_obj("Cafe_Window_Glass", bm, [mat_glass], stage_root, recalc_normals=False)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_sheer_curtain_drape_u(bm, uv, 0, -1.92, -1.56, 0.88, 2.73, -1.96, pleats=5, amp=0.024, pinch_side=-1.0)
    sau.add_sheer_curtain_drape_u(bm, uv, 0, 1.56, 1.92, 0.88, 2.73, -1.96, pleats=5, amp=0.024, pinch_side=1.0)
    sheer_obj = sau.create_mesh_obj("Cafe_SheerCurtains", bm, [mat_sheer], stage_root, recalc_normals=False)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_quad_u(bm, uv, 0, Vector((3.40, 0.50, -4.35)), Vector((-3.40, 0.50, -4.35)), Vector((-3.40, 3.10, -4.35)), Vector((3.40, 3.10, -4.35)), Vector((0, 0, 1)))
    veil_obj = sau.create_mesh_obj("Cafe_Window_BloomVeil", bm, [mat_veil], stage_root, recalc_normals=False)

    # 5A. Layer 1 Foreground Exterior Silhouettes (vintage wrought-iron streetlamps, far flanking gables & overhanging street foliage)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_vintage_streetlamp_u(bm, uv, 0, 1, Vector((-2.02, 0.0, -2.92)), height=2.24, arm_dir_x=1.0)
    sau.add_vintage_streetlamp_u(bm, uv, 0, 1, Vector((2.02, 0.0, -2.92)), height=2.24, arm_dir_x=-1.0)
    # Exterior wrought-iron window planter balustrade ledge + far flanking neighboring shopfront gables (never blocking window panes!)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.10, 0.78, -2.42)), Vector((2.10, 0.85, -2.18)), bevel=0.006)
    sau.add_gable_roof_silhouette_u(bm, uv, 0, -4.75, -2.70, -0.30, 1.48, 1.96, -4.25, -3.35)
    sau.add_gable_roof_silhouette_u(bm, uv, 0, 2.70, 4.75, -0.30, 1.44, 1.92, -4.25, -3.35)
    # Leafy street-tree branch silhouettes framing upper outer window corners
    for side in (-1.0, 1.0):
        for li in range(8):
            ang = (15.0 + li * 28.0) if side < 0 else (165.0 - li * 28.0)
            sau.add_arched_leaf_u(
                bm, uv, 2,
                Vector((side * (1.88 - (li % 3) * 0.14), 2.32 - (li % 2) * 0.14, -2.84)),
                yaw_deg=ang, pitch_deg=-8.0 + (li % 3) * 14.0, length=0.28, max_width=0.11,
            )
    fg_ext_obj = sau.create_mesh_obj("Cafe_Exterior_Foreground", bm, [mat_ext_sil, mat_lamp_ext, mat_foliage], stage_root)

    # 5B. Layer 2 Midground High-Res Painted Day/Sunset/Night Anime Cafe Street Panorama Arc (zero dot-grid boxes!)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_curved_vista_arc_u(bm, uv, 0, Vector((0.0, 0.0, -0.20)), radius=6.1, y_min=-0.10, y_max=4.80, half_angle_deg=64.0, segs_u=36, segs_v=6)
    street_obj = sau.create_mesh_obj("Cafe_Exterior_Street", bm, [mat_street], stage_root, recalc_normals=False)

    # 6. Bake Cycles OIDN GI Lightmaps (Day, Sunset, Night)
    def setup_cafe_lights(mode: str, w_bg, add_area, add_point):
        if mode == "Day":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.76, 0.86, 0.98, 1.0)
                w_bg.inputs["Strength"].default_value = 0.72
            add_area("GI_CafeWinDay", Vector((0.0, 1.85, -2.65)), Vector((0.0, 0.85, 0.45)), 180.0, (0.94, 0.96, 1.0), 2.6)
            add_area("GI_CafeFill", Vector((0.0, 2.0, 2.1)), Vector((0.0, 1.0, -1.6)), 48.0, (0.98, 0.94, 0.88), 2.6)
        elif mode == "Sunset":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.86, 0.52, 0.40, 1.0)
                w_bg.inputs["Strength"].default_value = 0.60
            add_area("GI_CafeWinSunset", Vector((-0.8, 1.65, -2.75)), Vector((0.2, 0.85, 0.35)), 195.0, (1.0, 0.64, 0.34), 2.5)
            for px in (-1.18, 0.0, 1.18):
                add_point(f"GI_CafePend_{px:.1f}", Vector((px, 2.12, -1.24)), 34.0, (1.0, 0.76, 0.42), 0.16)
            add_area("GI_CafeFill", Vector((0.0, 1.9, 2.0)), Vector((0.0, 0.95, -1.6)), 32.0, (0.96, 0.76, 0.66), 2.5)
        else:
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.18, 0.22, 0.40, 1.0)
                w_bg.inputs["Strength"].default_value = 0.34
            add_area("GI_CafeStreetGlow", Vector((0.0, 1.65, -2.65)), Vector((0.0, 0.90, 0.35)), 54.0, (0.64, 0.68, 0.92), 2.4)
            for px in (-1.18, 0.0, 1.18):
                add_point(f"GI_CafePendN_{px:.1f}", Vector((px, 2.12, -1.24)), 56.0, (1.0, 0.76, 0.40), 0.18)
            add_area("GI_CafeFillN", Vector((0.0, 1.9, 2.0)), Vector((0.0, 0.95, -1.6)), 20.0, (0.52, 0.48, 0.64), 2.5)

    sau.bake_stage_gi_lightmaps(
        STAGE_NAME,
        [
            (floor_obj, (0.02, 0.02, 0.48, 0.48)),
            (arch_obj, (0.52, 0.02, 0.98, 0.98)),
            (furn_obj, (0.02, 0.52, 0.48, 0.98)),
        ],
        [glass_obj, sheer_obj, veil_obj, fg_ext_obj, street_obj],
        setup_cafe_lights,
        gi_size=1024,
        samples=96,
        material_albedo_paths={
            mat_floor: tex_floor["albedo"],
            mat_wall: tex_wall["albedo"],
            mat_wainscot: tex_wainscot["albedo"],
            mat_cushion: tex_cushion["albedo"],
        },
    )

    sau.export_stage_glb_dual("miyuki_cafe_window.glb", STAGE_NAME)


if __name__ == "__main__":
    build_cafe_window()
