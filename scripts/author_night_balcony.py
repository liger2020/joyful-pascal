"""Blender 5.3 Architectural Authoring Script: Night Balcony Stage (miyuki_night_balcony.glb).

Design:
  - Architectural dark slate paver deck strictly at y = 0.000m with recessed warm LED perimeter strips
  - Chamfered concrete safety curb & brushed-steel + smoked-glass rooftop balustrade (z = -2.30m)
  - Warm cedar rooftop pergola posts & cross-beams framing an open panoramic starry night sky
  - Draped catenary festoon wire with 15 warm-gold glowing Edison fairy bulbs
  - Twin concrete planter troughs with 3D olive/bamboo foliage + side teak lounge bench & warm floor lantern
  - Layered 3D Tokyo-inspired distant skyline towers with glowing window grids & rooftop beacons (open sky above!)
  - Strictly clear 5-dancer MV performance zone: X in [-1.90, 1.90], Z in [-1.55, 1.10]
  - Cycles OIDN Day / Sunset / Night GI lightmaps baked onto UVLightmap (TEXCOORD_1)

Usage:
    blender --background --python scripts/author_night_balcony.py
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

STAGE_NAME = "NightBalcony"


def build_night_balcony() -> None:
    sau.clear_scene()

    tex_deck = sau.gen_slate_paver_pbr(STAGE_NAME, "Balcony_SlateDeck", tint=(0.24, 0.27, 0.34), size=512)
    tex_concrete = sau.gen_plaster_pbr(STAGE_NAME, "Balcony_Concrete", tint=(0.48, 0.50, 0.55), size=512)
    tex_cedar = sau.gen_parquet_pbr(STAGE_NAME, "Balcony_CedarWood", tint=(0.44, 0.28, 0.18), size=256)
    tex_cushion = sau.gen_fabric_pbr(STAGE_NAME, "Balcony_BenchCushion", tint=(0.26, 0.32, 0.44), size=256)
    sau.gen_skyline_emission_tex(STAGE_NAME, "Balcony_Skyline_Emissive.png", theme="night", size=512)

    mat_deck = sau.make_pbr_mat("Mat_Balcony_SlateDeck", (0.24, 0.27, 0.34, 1.0), metallic=0.05, roughness=0.42)
    mat_concrete = sau.make_pbr_mat("Mat_Balcony_Concrete", (0.48, 0.50, 0.55, 1.0), metallic=0.0, roughness=0.72)
    mat_cedar = sau.make_pbr_mat("Mat_Balcony_Cedar", (0.44, 0.28, 0.18, 1.0), metallic=0.0, roughness=0.52)
    mat_steel = sau.make_pbr_mat("Mat_Balcony_BrushedSteel", (0.22, 0.25, 0.30, 1.0), metallic=0.82, roughness=0.30)
    mat_cushion = sau.make_pbr_mat("Mat_Balcony_Cushion", (0.26, 0.32, 0.44, 1.0), metallic=0.0, roughness=0.80)
    mat_foliage = sau.make_pbr_mat("Mat_Balcony_Foliage", (0.18, 0.42, 0.26, 1.0), metallic=0.0, roughness=0.54)
    mat_glass = sau.make_pbr_mat("Mat_Balcony_GlassRail", (0.58, 0.74, 0.92, 0.26), metallic=0.0, roughness=0.10)
    mat_fairy_glow = sau.make_pbr_mat("Mat_Balcony_FairyGlow", (1.0, 0.90, 0.66, 1.0), metallic=0.0, roughness=0.22, emission=(1.0, 0.80, 0.46), emission_strength=3.2)
    mat_deck_led = sau.make_pbr_mat("Mat_Balcony_DeckLed", (0.45, 0.82, 1.0, 1.0), metallic=0.0, roughness=0.25, emission=(0.45, 0.78, 1.0), emission_strength=1.8)
    mat_lantern_glow = sau.make_pbr_mat("Mat_Balcony_LanternGlow", (1.0, 0.82, 0.48, 1.0), metallic=0.0, roughness=0.25, emission=(1.0, 0.72, 0.34), emission_strength=2.8)
    mat_skyline = sau.make_pbr_mat("Mat_Balcony_Skyline", (0.09, 0.11, 0.20, 1.0), metallic=0.10, roughness=0.82, emission=(0.92, 0.86, 0.74), emission_strength=0.95)
    mat_beacon = sau.make_pbr_mat("Mat_Balcony_RedBeacon", (1.0, 0.22, 0.32, 1.0), metallic=0.0, roughness=0.20, emission=(1.0, 0.22, 0.32), emission_strength=3.5)

    stage_root = bpy.data.objects.new("NightBalconyStageAsset", None)
    bpy.context.collection.objects.link(stage_root)

    # 1. Architectural Slate Paver Deck (strictly y = 0.000m) + Chamfered Concrete Perimeter Curb + Recessed LEDs
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_beveled_box_u(bm, uv, 0, Vector((-3.80, -0.10, -2.55)), Vector((3.80, 0.000, 2.95)), bevel=0.006, uv_scale=0.58)
    # Raised perimeter safety curb strictly behind z <= -2.26 or |x| >= 2.52
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.72, 0.0, -2.52)), Vector((2.72, 0.16, -2.26)), bevel=0.012, uv_scale=0.8)
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.72, 0.0, -2.52)), Vector((-2.52, 0.16, 1.95)), bevel=0.012, uv_scale=0.8)
    sau.add_beveled_box_u(bm, uv, 1, Vector((2.52, 0.0, -2.52)), Vector((2.72, 0.16, 1.95)), bevel=0.012, uv_scale=0.8)
    # Recessed warm-cyan architectural LED cove strip under back curb
    sau.add_beveled_box_u(bm, uv, 2, Vector((-2.48, 0.02, -2.27)), Vector((2.48, 0.055, -2.23)), bevel=0.003)
    deck_obj = sau.create_mesh_obj("Balcony_Deck", bm, [mat_deck, mat_concrete, mat_deck_led], stage_root)

    # 2. Modern Steel & Smoked-Glass Balustrade + Open Cedar Rooftop Pergola Framing the Sky
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    # Back top & bottom brushed-steel handrails (z = -2.36)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.62, 1.02, -2.40)), Vector((2.62, 1.08, -2.32)), bevel=0.008)
    sau.add_beveled_box_u(bm, uv, 0, Vector((-2.60, 0.20, -2.39)), Vector((2.60, 0.24, -2.33)), bevel=0.005)
    for px in (-2.58, -1.72, -0.86, 0.0, 0.86, 1.72, 2.58):
        sau.add_beveled_box_u(bm, uv, 0, Vector((px - 0.028, 0.14, -2.39)), Vector((px + 0.028, 1.04, -2.33)), bevel=0.005)
    # Side balustrade handrails (|x| = 2.60)
    for sx in (-2.60, 2.60):
        sau.add_beveled_box_u(bm, uv, 0, Vector((sx - 0.035, 1.02, -2.38)), Vector((sx + 0.035, 1.08, 1.65)), bevel=0.007)
        for pz in (-1.50, -0.50, 0.50, 1.50):
            sau.add_beveled_box_u(bm, uv, 0, Vector((sx - 0.028, 0.14, pz - 0.028)), Vector((sx + 0.028, 1.04, pz + 0.028)), bevel=0.005)

    # Cedar rooftop pergola corner columns & open overhead framing beams (keeps central sky wide open!)
    for sx in (-2.58, 2.58):
        for pz in (-2.34, 0.85):
            sau.add_beveled_box_u(bm, uv, 1, Vector((sx - 0.075, 0.12, pz - 0.075)), Vector((sx + 0.075, 2.98, pz + 0.075)), bevel=0.010, uv_scale=0.8)
        sau.add_beveled_box_u(bm, uv, 1, Vector((sx - 0.085, 2.86, -2.46)), Vector((sx + 0.085, 3.04, 1.05)), bevel=0.010, uv_scale=0.8)
    # Back header pergola beam & accent side louvers (high at y = 2.96 so sightlines stay sweeping)
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.72, 2.88, -2.42)), Vector((2.72, 3.06, -2.26)), bevel=0.010, uv_scale=0.8)
    railing_obj = sau.create_mesh_obj("Balcony_RailingAndPergola", bm, [mat_steel, mat_cedar], stage_root)

    # Smoked glass balustrade panels (separate object for clean alpha blending)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    sau.add_quad_u(bm, uv, 0, Vector((-2.56, 0.24, -2.36)), Vector((2.56, 0.24, -2.36)), Vector((2.56, 1.02, -2.36)), Vector((-2.56, 1.02, -2.36)), Vector((0, 0, 1)))
    glass_obj = sau.create_mesh_obj("Balcony_GlassRail", bm, [mat_glass], stage_root)

    # 3. Draped Catenary Festoon Fairy String Lights (15 warm glowing Edison bulbs cleanly framing upper sky!)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    n_bulbs = 15
    strand_pts = []
    for i in range(25):
        t = i / 24.0
        x = -2.54 + t * 5.08
        sag = 4.0 * t * (1.0 - t) * 0.34
        y = 2.38 - sag
        z = -2.22 + 4.0 * t * (1.0 - t) * 0.14
        strand_pts.append(Vector((x, y, z)))
    sau.add_curved_tube_u(bm, uv, 0, strand_pts, [0.006] * len(strand_pts), segs=6)
    for bi in range(n_bulbs):
        t = (bi + 0.5) / n_bulbs
        x = -2.46 + t * 4.92
        sag = 4.0 * t * (1.0 - t) * 0.34
        y = 2.38 - sag
        z = -2.22 + 4.0 * t * (1.0 - t) * 0.14
        sau.add_cylinder_u(bm, uv, 0, Vector((x, y - 0.045, z)), 0.011, 0.008, 0.045, segs=10)
        sau.add_uv_sphere_u(bm, uv, 1, Vector((x, y - 0.072, z)), 0.036, Vector((1.0, 1.25, 1.0)), segs=12, rings=8)
    fairy_obj = sau.create_mesh_obj("Balcony_FairyLights", bm, [mat_steel, mat_fairy_glow], stage_root)

    # 4. Architectural Concrete Planters, Lush 3D Foliage, Teak Side Bench & Warm Floor Lantern
    #    (ALL strictly outside X in [-1.90, 1.90], Z in [-1.55, 1.10] for 5-dancer MV clearance!)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    for sx in (-2.26, 2.26):
        # Architectural concrete planter trough at |x| = 2.26, z in [-2.18, -1.56]
        sau.add_beveled_box_u(bm, uv, 0, Vector((sx - 0.22, 0.0, -2.18)), Vector((sx + 0.22, 0.46, -1.58)), bevel=0.014, uv_scale=1.1)
        # Multi-stem ornamental olive / bamboo greenery
        for si, dz in enumerate((-0.18, 0.0, 0.18)):
            sau.add_curved_tube_u(bm, uv, 1, [Vector((sx, 0.42, -1.88 + dz)), Vector((sx - math.copysign(0.05, sx), 0.92 + si * 0.12, -1.86 + dz)), Vector((sx - math.copysign(0.02, sx), 1.38 + (si % 2) * 0.18, -1.84 + dz))], [0.016, 0.013, 0.009], segs=8)
            for li in range(8):
                ang = li * 45.0 + si * 28.0
                sau.add_arched_leaf_u(
                    bm, uv, 3,
                    Vector((sx, 0.72 + (li % 4) * 0.18, -1.88 + dz)),
                    yaw_deg=ang, pitch_deg=28.0 + (li % 3) * 16.0, length=0.26, max_width=0.095,
                )

    # Low teak lounge bench tucked along left perimeter (x in [-2.48, -2.04], z in [-1.25, 0.35])
    sau.add_beveled_box_u(bm, uv, 1, Vector((-2.48, 0.28, -1.25)), Vector((-2.04, 0.35, 0.35)), bevel=0.008)
    for lz in (-1.16, 0.26):
        sau.add_beveled_box_u(bm, uv, 1, Vector((-2.44, 0.0, lz - 0.035)), Vector((-2.08, 0.29, lz + 0.035)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 2, Vector((-2.46, 0.35, -1.20)), Vector((-2.06, 0.46, 0.30)), bevel=0.028, segments=2, smooth=True)
    sau.add_beveled_box_u(bm, uv, 2, Vector((-2.50, 0.44, -1.16)), Vector((-2.34, 0.78, 0.26)), bevel=0.028, segments=2, smooth=True)

    # Warm outdoor architectural floor lantern at (2.22, 0.0, -0.88)
    lx, lz = 2.22, -0.88
    sau.add_beveled_box_u(bm, uv, 4, Vector((lx - 0.13, 0.0, lz - 0.13)), Vector((lx + 0.13, 0.04, lz + 0.13)), bevel=0.006)
    sau.add_beveled_box_u(bm, uv, 4, Vector((lx - 0.12, 0.42, lz - 0.12)), Vector((lx + 0.12, 0.46, lz + 0.12)), bevel=0.006)
    for dx in (-0.11, 0.11):
        for dz in (-0.11, 0.11):
            sau.add_cylinder_u(bm, uv, 4, Vector((lx + dx, 0.04, lz + dz)), 0.008, 0.008, 0.38, segs=8)
    sau.add_lathe_u(bm, uv, 5, Vector((lx, 0.05, lz)), [(0.052, 0.0), (0.058, 0.12), (0.052, 0.26), (0.022, 0.32)], segs=18)

    furn_obj = sau.create_mesh_obj(
        "Balcony_FurnitureAndPlanters",
        bm,
        [mat_concrete, mat_cedar, mat_cushion, mat_foliage, mat_steel, mat_lantern_glow],
        stage_root,
    )

    # 5. Layered 3D Tokyo-Inspired Distant Skyline Silhouette (horizon below upper HDRI starry sky!)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    # Lower horizon base skirt so camera never sees void under railing
    sau.add_beveled_box_u(bm, uv, 0, Vector((-14.0, -4.2, -9.8)), Vector((14.0, -0.15, -4.6)), bevel=0.02, uv_scale=0.25)
    towers = [
        (-6.2, -7.2, 1.35, 2.35, False), (-4.6, -6.5, 1.15, 2.95, True), (-3.1, -7.8, 1.45, 2.15, False),
        (-1.8, -6.9, 1.05, 3.25, True), (-0.4, -8.2, 1.50, 2.40, False), (0.9, -6.7, 1.10, 3.10, True),
        (2.3, -7.5, 1.35, 2.55, False), (3.8, -6.6, 1.20, 3.35, True), (5.3, -7.4, 1.40, 2.25, False),
        (6.8, -7.0, 1.30, 2.75, False),
    ]
    for tx, tz, tw, th, has_beacon in towers:
        sau.add_beveled_box_u(bm, uv, 0, Vector((tx - tw * 0.5, -2.5, tz - 0.55)), Vector((tx + tw * 0.5, th, tz + 0.55)), bevel=0.02, uv_scale=0.45)
        if has_beacon:
            sau.add_cylinder_u(bm, uv, 0, Vector((tx, th, tz)), 0.03, 0.015, 0.45, segs=8)
            sau.add_uv_sphere_u(bm, uv, 1, Vector((tx, th + 0.46, tz)), 0.055, segs=10, rings=8)
    skyline_obj = sau.create_mesh_obj("Balcony_Skyline", bm, [mat_skyline, mat_beacon], stage_root)

    # 6. Bake Cycles OIDN Day / Sunset / Night GI Lightmaps
    def setup_balcony_lights(mode: str, w_bg, add_area, add_point):
        if mode == "Day":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.68, 0.82, 1.0, 1.0)
                w_bg.inputs["Strength"].default_value = 0.82
            add_area("GI_BalcSun", Vector((-1.5, 3.6, -2.2)), Vector((0.2, 0.2, 0.2)), 210.0, (1.0, 0.96, 0.88), 2.0)
            add_area("GI_BalcFill", Vector((0.0, 2.4, 2.4)), Vector((0.0, 0.5, -1.6)), 55.0, (0.86, 0.92, 1.0), 3.0)
        elif mode == "Sunset":
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.72, 0.42, 0.62, 1.0)
                w_bg.inputs["Strength"].default_value = 0.58
            add_area("GI_BalcSunset", Vector((-1.8, 2.2, -3.4)), Vector((0.4, 0.4, 0.3)), 185.0, (1.0, 0.58, 0.32), 2.4)
            add_point("GI_BalcLantern", Vector((2.22, 0.26, -0.88)), 28.0, (1.0, 0.72, 0.36), 0.16)
            for fx in (-1.6, 0.0, 1.6):
                add_point(f"GI_BalcFairyS_{fx:.1f}", Vector((fx, 2.48, -2.08)), 22.0, (1.0, 0.80, 0.48), 0.22)
        else:
            if w_bg:
                w_bg.inputs["Color"].default_value = (0.14, 0.20, 0.44, 1.0)
                w_bg.inputs["Strength"].default_value = 0.44
            add_area("GI_BalcMoon", Vector((-1.2, 3.4, -3.0)), Vector((0.0, 0.4, 0.2)), 84.0, (0.46, 0.64, 1.0), 2.8)
            add_point("GI_BalcLanternN", Vector((2.22, 0.26, -0.88)), 42.0, (1.0, 0.72, 0.36), 0.18)
            for fx in (-1.8, -0.6, 0.6, 1.8):
                add_point(f"GI_BalcFairyN_{fx:.1f}", Vector((fx, 2.48, -2.08)), 30.0, (1.0, 0.82, 0.48), 0.24)
            add_area("GI_BalcRimBounce", Vector((0.0, 1.8, 2.2)), Vector((0.0, 0.5, -1.8)), 26.0, (0.42, 0.50, 0.82), 2.8)

    sau.bake_stage_gi_lightmaps(
        STAGE_NAME,
        [
            (deck_obj, (0.02, 0.02, 0.48, 0.48)),
            (railing_obj, (0.52, 0.02, 0.98, 0.48)),
            (furn_obj, (0.02, 0.52, 0.98, 0.98)),
        ],
        [glass_obj, fairy_obj, skyline_obj],
        setup_balcony_lights,
        gi_size=1024,
        samples=96,
        material_albedo_paths={
            mat_deck: tex_deck["albedo"],
            mat_concrete: tex_concrete["albedo"],
            mat_cedar: tex_cedar["albedo"],
            mat_cushion: tex_cushion["albedo"],
        },
    )

    sau.export_stage_glb_dual("miyuki_night_balcony.glb", STAGE_NAME)


if __name__ == "__main__":
    build_night_balcony()
