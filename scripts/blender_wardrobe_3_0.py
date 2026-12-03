"""
Headless Blender 5.2 Wardrobe 3.0 Sculptor & Rigger for Shiba Miyuki (scripts/blender_wardrobe_3_0.py).

Takes the Character 2.0 intermediate VRM (`renders/_char2_tmp.vrm`) and builds:
1. 4 Built-In Outfits (`0 ms` instant toggle):
   - Academy Honor Uniform (`Miyuki_Uniform` + `Miyuki_Sheer` + `Miyuki_Boots_Honor` split from `Miyuki_HairBoots`)
   - Academy Study Mode - Jacket Off (`Miyuki_Outfit_DressShirt`)
   - Cozy Knit Loungewear (`Miyuki_Outfit_CozyKnit`)
   - Crystal Idol Stage Dress (`Miyuki_Outfit_CrystalIdol` + multi-chain VRMC_springBone ribbons/skirt)
2. 2 Mix-and-Match Modular Accessories (skinned to `J_Bip_C_Head`):
   - Half-Rim Silver Study Glasses (`Miyuki_Acc_Glasses`)
   - Snowflake Studio Headphones (`Miyuki_Acc_Headphones`)
3. Outfit-Scoped Body Occlusion (`Body_Skin_Calves`, `Body_Skin_KnitThighs`, `Body_Skin_IdolLimbs`)
   so inner skin never pokes through sleeves, torso, socks, boots, or swirling skirts.
4. LBS-exact `Sit_Chair_Drape`, `Lean_Desk_Drape`, and `Body_*` proportion morphs across all outfits.
"""

import argparse
import math
import os
import sys
from collections import defaultdict, deque

import addon_utils
import bmesh
import bpy
from mathutils import Matrix, Vector


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    parser = argparse.ArgumentParser(description="Blender 5.2 Shiba Miyuki Wardrobe 3.0 Sculptor")
    parser.add_argument("--input", required=True, help="Input Character 2.0 intermediate .vrm")
    parser.add_argument("--output", required=True, help="Output Wardrobe 3.0 intermediate .vrm")
    return parser.parse_args(argv)


def clear_scene_keep_addons():
    addon_utils.enable("bl_ext.blender_org.vrm", default_set=True)
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for mesh in list(bpy.data.meshes):
        if mesh.users == 0:
            bpy.data.meshes.remove(mesh)
    for mat in list(bpy.data.materials):
        if mat.users == 0:
            bpy.data.materials.remove(mat)
    for arm in list(bpy.data.armatures):
        if arm.users == 0:
            bpy.data.armatures.remove(arm)


def find_mesh_by_name(name_tok: str):
    tok = name_tok.lower()
    for obj in bpy.data.objects:
        if obj.type == "MESH" and tok in obj.name.lower():
            return obj
    return None


def make_mtoon_mat(
    name: str,
    base_rgba=(1.0, 1.0, 1.0, 1.0),
    shade_rgb=(0.74, 0.80, 0.88),
    alpha_mode="OPAQUE",
    double_sided=True,
    emissive_rgb=(0.0, 0.0, 0.0),
):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    ext = getattr(mat, "vrm_addon_extension", None)
    if ext is not None and hasattr(ext, "mtoon1"):
        m1 = ext.mtoon1
        m1.enabled = True
        m1.alpha_mode = alpha_mode
        m1.double_sided = double_sided
        m1.pbr_metallic_roughness.base_color_factor = base_rgba
        m1.emissive_factor = emissive_rgb
        mtoon = m1.extensions.vrmc_materials_mtoon
        mtoon.shade_color_factor = shade_rgb
        mtoon.shading_toony_factor = 0.88
        mtoon.shading_shift_factor = -0.05
        mtoon.gi_equalization_factor = 0.40
        mtoon.outline_width_mode = "none" if alpha_mode == "BLEND" else "worldCoordinates"
        mtoon.outline_width_factor = 0.0 if alpha_mode == "BLEND" else 0.00085
    return mat


def clone_mtoon_mat(src_mat, new_name: str, alpha_mode="OPAQUE", double_sided=True):
    mat = src_mat.copy()
    mat.name = new_name
    ext = getattr(mat, "vrm_addon_extension", None)
    if ext is not None and getattr(ext, "mtoon1", None) is not None:
        ext.mtoon1.alpha_mode = alpha_mode
        ext.mtoon1.double_sided = double_sided
    return mat


def bind_to_armature(obj, arm_obj):
    obj.parent = arm_obj
    for mod in list(obj.modifiers):
        if mod.type == "ARMATURE":
            obj.modifiers.remove(mod)
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj


def add_vert_weights(obj, bm, deform_layer, verts, weight_fn):
    mw = obj.matrix_world
    for v in verts:
        wco = mw @ v.co
        wdict = weight_fn(wco)
        total = sum(max(0.0, val) for val in wdict.values())
        if total <= 1e-6:
            continue
        for bname, val in wdict.items():
            if val <= 1e-6:
                continue
            vg = obj.vertex_groups.get(bname) or obj.vertex_groups.new(name=bname)
            v[deform_layer][vg.index] = val / total


def build_lofted_tube(
    bm,
    uv_layer,
    mat_idx: int,
    rings_pts: list[list[Vector]],
    u_range=(0.05, 0.95),
    v_range=(0.05, 0.95),
    closed_loop=True,
    cap_start=False,
    cap_end=False,
):
    """Builds a smooth lofted quad tube from ordered vertex rings and assigns clean grid UVs."""
    n_rings = len(rings_pts)
    n_seg = len(rings_pts[0])
    ring_verts = []
    for r in range(n_rings):
        ring_verts.append([bm.verts.new(p) for p in rings_pts[r]])

    created_faces = []
    cap_verts = []
    seg_count = n_seg if closed_loop else (n_seg - 1)
    for r in range(n_rings - 1):
        v0 = v_range[0] + (v_range[1] - v_range[0]) * (r / max(1, n_rings - 1))
        v1 = v_range[0] + (v_range[1] - v_range[0]) * ((r + 1) / max(1, n_rings - 1))
        for s in range(seg_count):
            sn = (s + 1) % n_seg
            u0 = u_range[0] + (u_range[1] - u_range[0]) * (s / max(1, seg_count))
            u1 = u_range[0] + (u_range[1] - u_range[0]) * ((s + 1) / max(1, seg_count))
            try:
                f = bm.faces.new((ring_verts[r][s], ring_verts[r][sn], ring_verts[r + 1][sn], ring_verts[r + 1][s]))
                f.material_index = mat_idx
                f.smooth = True
                uvs = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
                for lp, uv in zip(f.loops, uvs):
                    lp[uv_layer].uv = uv
                created_faces.append(f)
            except ValueError:
                pass

    if cap_start and n_seg >= 3:
        center = sum(rings_pts[0], Vector((0, 0, 0))) / n_seg
        cv = bm.verts.new(center)
        cap_verts.append(cv)
        for s in range(n_seg):
            sn = (s + 1) % n_seg
            try:
                f = bm.faces.new((ring_verts[0][sn], ring_verts[0][s], cv))
                f.material_index = mat_idx
                f.smooth = True
                for lp in f.loops:
                    lp[uv_layer].uv = (0.5 * (u_range[0] + u_range[1]), v_range[0])
                created_faces.append(f)
            except ValueError:
                pass

    if cap_end and n_seg >= 3:
        center = sum(rings_pts[-1], Vector((0, 0, 0))) / n_seg
        cv = bm.verts.new(center)
        cap_verts.append(cv)
        for s in range(n_seg):
            sn = (s + 1) % n_seg
            try:
                f = bm.faces.new((ring_verts[-1][s], ring_verts[-1][sn], cv))
                f.material_index = mat_idx
                f.smooth = True
                for lp in f.loops:
                    lp[uv_layer].uv = (0.5 * (u_range[0] + u_range[1]), v_range[1])
                created_faces.append(f)
            except ValueError:
                pass

    if created_faces:
        bmesh.ops.recalc_face_normals(bm, faces=created_faces)
    return [v for rv in ring_verts for v in rv] + cap_verts


def build_box_plate(bm, uv_layer, mat_idx: int, center: Vector, size: Vector, u_range=(0.1, 0.9), v_range=(0.1, 0.9), rot_euler=None):
    """Builds a beveled/smooth small detail box (buckle, button, strap, gem)."""
    hx, hy, hz = size.x * 0.5, size.y * 0.5, size.z * 0.5
    local_corners = [
        Vector((-hx, -hy, -hz)), Vector((hx, -hy, -hz)), Vector((hx, hy, -hz)), Vector((-hx, hy, -hz)),
        Vector((-hx, -hy,  hz)), Vector((hx, -hy,  hz)), Vector((hx, hy,  hz)), Vector((-hx, hy,  hz)),
    ]
    rot_m = Matrix.Identity(4) if rot_euler is None else rot_euler.to_matrix().to_4x4()
    vs = [bm.verts.new(center + (rot_m @ c)) for c in local_corners]
    quads = [
        (0, 3, 2, 1), (4, 5, 6, 7),
        (0, 1, 5, 4), (1, 2, 6, 5),
        (2, 3, 7, 6), (3, 0, 4, 7),
    ]
    faces = []
    for q in quads:
        try:
            f = bm.faces.new([vs[i] for i in q])
            f.material_index = mat_idx
            f.smooth = True
            uvs = [(u_range[0], v_range[0]), (u_range[1], v_range[0]), (u_range[1], v_range[1]), (u_range[0], v_range[1])]
            for lp, uv in zip(f.loops, uvs):
                lp[uv_layer].uv = uv
            faces.append(f)
        except ValueError:
            pass
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    return vs


def arm_bone_weights(wco: Vector, side_sgn: float):
    """Smooth LBS weights along J_Bip_C_UpperChest -> Shoulder -> UpperArm -> LowerArm -> Hand."""
    px = "L" if side_sgn > 0 else "R"
    ax = wco.x * side_sgn
    if ax < 0.085:
        t = max(0.0, min(1.0, (ax - 0.055) / 0.030))
        return {"J_Bip_C_UpperChest": 1.0 - t * 0.65, f"J_Bip_{px}_Shoulder": t * 0.65}
    if ax < 0.140:
        t = (ax - 0.085) / 0.055
        return {f"J_Bip_{px}_Shoulder": 1.0 - t, f"J_Bip_{px}_UpperArm": t}
    if ax < 0.295:
        return {f"J_Bip_{px}_UpperArm": 1.0}
    if ax < 0.360:
        t = (ax - 0.295) / 0.065
        return {f"J_Bip_{px}_UpperArm": 1.0 - t, f"J_Bip_{px}_LowerArm": t}
    if ax < 0.500:
        return {f"J_Bip_{px}_LowerArm": 1.0}
    t = max(0.0, min(1.0, (ax - 0.500) / 0.032))
    return {f"J_Bip_{px}_LowerArm": 1.0 - t * 0.85, f"J_Bip_{px}_Hand": t * 0.85}


def leg_bone_weights(wco: Vector):
    """Smooth LBS weights along Hips -> UpperLeg -> LowerLeg -> Foot -> ToeBase."""
    px = "L" if wco.x >= 0.0 else "R"
    z = wco.z
    if z > 0.88:
        t = max(0.0, min(1.0, (z - 0.88) / 0.07))
        return {"J_Bip_C_Hips": t * 0.85 + 0.15, f"J_Bip_{px}_UpperLeg": (1.0 - t) * 0.85}
    if z > 0.59:
        return {f"J_Bip_{px}_UpperLeg": 1.0}
    if z > 0.51:
        t = (0.59 - z) / 0.08
        return {f"J_Bip_{px}_UpperLeg": 1.0 - t, f"J_Bip_{px}_LowerLeg": t}
    if z > 0.155:
        return {f"J_Bip_{px}_LowerLeg": 1.0}
    if z > 0.115:
        t = (0.155 - z) / 0.04
        return {f"J_Bip_{px}_LowerLeg": 1.0 - t, f"J_Bip_{px}_Foot": t}
    if wco.y < -0.095:
        return {f"J_Bip_{px}_ToeBase": 0.75, f"J_Bip_{px}_Foot": 0.25}
    return {f"J_Bip_{px}_Foot": 1.0}


def torso_bone_weights(wco: Vector):
    """Smooth LBS weights along Hips -> Spine -> Chest -> UpperChest -> Neck (+ subtle Shoulder)."""
    z = wco.z
    ax = abs(wco.x)
    if ax > 0.112 and z > 1.21:
        return arm_bone_weights(wco, 1.0 if wco.x >= 0.0 else -1.0)
    if z < 0.96:
        return {"J_Bip_C_Hips": 1.0}
    if z < 1.05:
        t = (z - 0.96) / 0.09
        return {"J_Bip_C_Hips": 1.0 - t, "J_Bip_C_Spine": t}
    if z < 1.17:
        t = (z - 1.05) / 0.12
        return {"J_Bip_C_Spine": 1.0 - t, "J_Bip_C_Chest": t}
    if z < 1.29:
        t = (z - 1.17) / 0.12
        return {"J_Bip_C_Chest": 1.0 - t, "J_Bip_C_UpperChest": t}
    if z < 1.37:
        t = (z - 1.29) / 0.08
        return {"J_Bip_C_UpperChest": 1.0 - t * 0.45, "J_Bip_C_Neck": t * 0.45}
    return {"J_Bip_C_Neck": 0.85, "J_Bip_C_UpperChest": 0.15}


def offshoulder_knit_weights(wco: Vector):
    """Continuous UpperChest -> Shoulder -> UpperArm blend with zero 0.112 cliff so ASMR poses never clip skin."""
    z = wco.z
    ax = abs(wco.x)
    if z > 1.215 and ax > 0.095:
        px = "L" if wco.x >= 0.0 else "R"
        if ax < 0.165:
            t = (ax - 0.095) / 0.070
            return {"J_Bip_C_UpperChest": 1.0 - t * 0.72, f"J_Bip_{px}_Shoulder": t * 0.72}
        if ax < 0.220:
            t = (ax - 0.165) / 0.055
            return {
                "J_Bip_C_UpperChest": 0.28 * (1.0 - t),
                f"J_Bip_{px}_Shoulder": 0.72 * (1.0 - t) + 0.35 * t,
                f"J_Bip_{px}_UpperArm": 0.65 * t,
            }
        return arm_bone_weights(wco, 1.0 if wco.x >= 0.0 else -1.0)
    return torso_bone_weights(wco)


def skirt_bone_weights(wco: Vector):
    """Smooth hips/upper-leg blend so pleated skirts follow seated & dance leg swings naturally."""
    z = wco.z
    if z >= 0.885:
        return {"J_Bip_C_Hips": 1.0}
    leg_influence = max(0.0, min(0.72, (0.885 - z) / 0.34 * 0.72))
    if abs(wco.x) < 0.045:
        # Center front/back panels split gently between L/R UpperLeg and Hips
        side_t = abs(wco.x) / 0.045
        hl = 0.5 * (1.0 - side_t) + side_t * (1.0 if wco.x >= 0 else 0.0)
        hr = 1.0 - hl
        return {
            "J_Bip_C_Hips": 1.0 - leg_influence,
            "J_Bip_L_UpperLeg": leg_influence * hl,
            "J_Bip_R_UpperLeg": leg_influence * hr,
        }
    px = "L" if wco.x >= 0.0 else "R"
    return {"J_Bip_C_Hips": 1.0 - leg_influence, f"J_Bip_{px}_UpperLeg": leg_influence}


# ---------------------------------------------------------------------------
# 1. Split Honor Boots & Lower Calves for Clean Outfit Occlusion
# ---------------------------------------------------------------------------

def split_honor_boots_from_hair(arm_obj, hair_obj):
    """Extracts `miyuki.boots_leather` polys from Miyuki_HairBoots into `Miyuki_Boots_Honor`."""
    if hair_obj is None:
        return None
    mesh = hair_obj.data
    boot_slot = next(
        (i for i, s in enumerate(hair_obj.material_slots) if s.material and "boot" in s.material.name.lower()),
        None,
    )
    if boot_slot is None:
        return None

    boot_mat = hair_obj.material_slots[boot_slot].material
    bm_src = bmesh.new()
    bm_src.from_mesh(mesh)
    bm_src.verts.ensure_lookup_table()
    bm_src.faces.ensure_lookup_table()

    uv_src = bm_src.loops.layers.uv.verify()
    def_src = bm_src.verts.layers.deform.verify()

    boot_faces = [f for f in bm_src.faces if f.material_index == boot_slot]
    if not boot_faces:
        bm_src.free()
        return None

    bm_boot = bmesh.new()
    uv_boot = bm_boot.loops.layers.uv.verify()
    def_boot = bm_boot.verts.layers.deform.verify()

    boot_obj = bpy.data.objects.new("Miyuki_Boots_Honor", bpy.data.meshes.new("Miyuki_Boots_Honor"))
    bpy.context.collection.objects.link(boot_obj)
    boot_obj.matrix_world = hair_obj.matrix_world.copy()
    boot_obj.data.materials.append(boot_mat)
    for vg in hair_obj.vertex_groups:
        boot_obj.vertex_groups.new(name=vg.name)

    vmap = {}
    for f in boot_faces:
        new_vs = []
        for v in f.verts:
            nv = vmap.get(v.index)
            if nv is None:
                nv = bm_boot.verts.new(v.co.copy())
                for g_idx, w in v[def_src].items():
                    nv[def_boot][g_idx] = w
                vmap[v.index] = nv
            new_vs.append(nv)
        try:
            nf = bm_boot.faces.new(new_vs)
            nf.smooth = f.smooth
            nf.material_index = 0
            for lp_s, lp_d in zip(f.loops, nf.loops):
                lp_d[uv_boot].uv = lp_s[uv_src].uv.copy()
        except ValueError:
            pass

    bm_boot.to_mesh(boot_obj.data)
    bm_boot.free()
    boot_obj.data.update()
    bind_to_armature(boot_obj, arm_obj)

    # Remove boot faces and orphan vertices from Miyuki_HairBoots
    bmesh.ops.delete(bm_src, geom=boot_faces, context="FACES")
    orphan_vs = [v for v in bm_src.verts if not v.link_faces]
    if orphan_vs:
        bmesh.ops.delete(bm_src, geom=orphan_vs, context="VERTS")
    bm_src.to_mesh(mesh)
    bm_src.free()
    # Remove unused boot material slot from hair_obj
    hair_obj.data.materials.pop(index=boot_slot)
    mesh.update()
    print(f"[Wardrobe3.0] Split {len(boot_faces)} Honor Boots polys into 'Miyuki_Boots_Honor'")
    return boot_obj


def partition_body_calves(arm_obj, body_obj):
    """Partitions lower calves/ankles (z < 0.48m) from `Body.baked` into `Body_Skin_Calves` for outfit-scoped occlusion."""
    if body_obj is None:
        return None
    mesh = body_obj.data
    mw = body_obj.matrix_world
    skin_slot = next(
        (i for i, s in enumerate(body_obj.material_slots) if s.material and "skin" in s.material.name.lower()),
        0,
    )
    skin_mat = body_obj.material_slots[skin_slot].material

    # Extract shape key vertex positions before modifying Body.baked
    sk_names = [kb.name for kb in mesh.shape_keys.key_blocks[1:]] if mesh.shape_keys else []
    sk_coords = {}
    if mesh.shape_keys:
        for kb in mesh.shape_keys.key_blocks:
            sk_coords[kb.name] = [d.co.copy() for d in kb.data]

    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    uv_src = bm.loops.layers.uv.verify()
    def_src = bm.verts.layers.deform.verify()

    calf_faces = []
    for f in bm.faces:
        if f.material_index != skin_slot:
            continue
        cen = mw @ f.calc_center_median()
        if cen.z < 0.48:
            calf_faces.append(f)

    if not calf_faces:
        bm.free()
        return None

    bm_calf = bmesh.new()
    uv_calf = bm_calf.loops.layers.uv.verify()
    def_calf = bm_calf.verts.layers.deform.verify()

    calf_obj = bpy.data.objects.new("Body_Skin_Calves", bpy.data.meshes.new("Body_Skin_Calves"))
    bpy.context.collection.objects.link(calf_obj)
    calf_obj.matrix_world = body_obj.matrix_world.copy()
    calf_obj.data.materials.append(skin_mat)
    for vg in body_obj.vertex_groups:
        calf_obj.vertex_groups.new(name=vg.name)

    vmap = {}
    for f in calf_faces:
        nvs = []
        for v in f.verts:
            nv = vmap.get(v.index)
            if nv is None:
                nv = bm_calf.verts.new(v.co.copy())
                for gi, w in v[def_src].items():
                    nv[def_calf][gi] = w
                vmap[v.index] = nv
            nvs.append(nv)
        try:
            nf = bm_calf.faces.new(nvs)
            nf.smooth = f.smooth
            nf.material_index = 0
            for ls, ld in zip(f.loops, nf.loops):
                ld[uv_calf].uv = ls[uv_src].uv.copy()
        except ValueError:
            pass

    bm_calf.to_mesh(calf_obj.data)
    bm_calf.free()
    calf_obj.data.update()
    bind_to_armature(calf_obj, arm_obj)

    # Remove calf faces from Body.baked while preserving remaining vertices' shape key deltas
    calf_vert_indices = set(vmap.keys())
    # Only delete vertices that have no non-calf faces
    keep_vert_old_indices = []
    calf_only_faces = set(calf_faces)
    for v in bm.verts:
        if any(lf not in calf_only_faces for lf in v.link_faces):
            keep_vert_old_indices.append(v.index)

    bmesh.ops.delete(bm, geom=calf_faces, context="FACES")
    orphan_vs = [v for v in bm.verts if not v.link_faces]
    if orphan_vs:
        bmesh.ops.delete(bm, geom=orphan_vs, context="VERTS")

    # Clear shape keys, apply bmesh, then restore shape keys mapped to kept vertices
    if mesh.shape_keys:
        for kb in list(mesh.shape_keys.key_blocks)[::-1]:
            body_obj.shape_key_remove(kb)
    bm.to_mesh(mesh)
    bm.free()

    if sk_names:
        body_obj.shape_key_add(name="Basis", from_mix=False)
        for name in sk_names:
            kb = body_obj.shape_key_add(name=name, from_mix=False)
            src_arr = sk_coords[name]
            for new_i, old_i in enumerate(keep_vert_old_indices):
                if new_i < len(kb.data) and old_i < len(src_arr):
                    kb.data[new_i].co = src_arr[old_i]
    mesh.update()
    print(f"[Wardrobe3.0] Partitioned {len(calf_faces)} calf/ankle faces into 'Body_Skin_Calves' (Body.baked kept {len(mesh.vertices)} verts)")
    return calf_obj


# ---------------------------------------------------------------------------
# 2. Bare Skin Meshes for Sleeveless & Off-Shoulder Outfits
# ---------------------------------------------------------------------------

def _ellipse_ring(center: Vector, rx: float, ry: float, n_seg: int = 20, axis: str = "Z") -> list[Vector]:
    pts = []
    for s in range(n_seg):
        ang = 2.0 * math.pi * s / n_seg
        ca, sa = math.cos(ang), math.sin(ang)
        if axis == "Z":
            pts.append(center + Vector((ca * rx, sa * ry, 0.0)))
        else:  # X axis (along arms)
            pts.append(center + Vector((0.0, ca * ry, sa * rx)))
    return pts


def _append_bare_clavicle_cap(bm, uv_layer, deform_layer, obj, mat_idx: int, z_bottom: float = 1.225, front_inset: float = 0.0, weight_fn=None):
    """Adds smooth anime upper-chest/decollete skin bridging neck (z=1.32) down inside strapless/off-shoulder necklines."""
    rings = [
        _ellipse_ring(Vector((0.0, 0.004, 1.326)), 0.056, 0.050, 24, "Z"),
        _ellipse_ring(Vector((0.0, -0.001 + front_inset * 0.3, 1.298)), 0.076 - front_inset * 0.3, 0.056 - front_inset * 0.4, 24, "Z"),
        _ellipse_ring(Vector((0.0, -0.006 + front_inset * 0.7, 1.268)), 0.096 - front_inset * 0.5, 0.064 - front_inset * 0.8, 24, "Z"),
        _ellipse_ring(Vector((0.0, -0.010 + front_inset, z_bottom)), 0.100 - front_inset * 0.6, 0.066 - front_inset, 24, "Z"),
    ]
    vs = build_lofted_tube(bm, uv_layer, mat_idx, rings, u_range=(0.72, 0.82), v_range=(0.28, 0.44))
    add_vert_weights(obj, bm, deform_layer, vs, weight_fn or torso_bone_weights)
    return vs


def _append_bare_thighs(bm, uv_layer, deform_layer, obj, mat_idx: int, z_top: float, z_bot: float):
    """Builds smooth shapely anime thighs/knees strictly within [z_bot..z_top] for Knit or Idol outfits."""
    z_samples = [z_top, 0.58 * z_top + 0.42 * z_bot, 0.5 * (z_top + z_bot), 0.25 * z_top + 0.75 * z_bot, z_bot]
    for sgn in (-1.0, 1.0):
        rings = []
        for z in z_samples:
            # Interpolate along UpperLeg (0.904, x=0.077) -> LowerLeg (0.551, x=0.074) -> Foot (0.136, x=0.084)
            if z >= 0.551:
                t = max(0.0, min(1.0, (0.904 - z) / 0.353))
                cx = sgn * (0.077 * (1.0 - t) + 0.074 * t)
                cy = -0.002 - 0.001 * t
                rx = 0.060 - 0.016 * t
                ry = 0.062 - 0.017 * t
            else:
                t = max(0.0, min(1.0, (0.551 - z) / 0.415))
                cx = sgn * (0.074 * (1.0 - t) + 0.084 * t)
                cy = -0.003 + 0.012 * t
                rx = 0.044 - 0.007 * t
                ry = 0.045 - 0.006 * t
            rings.append(_ellipse_ring(Vector((cx, cy, z)), rx, ry, 20, "Z"))
        vs = build_lofted_tube(bm, uv_layer, mat_idx, rings, u_range=(0.70, 0.83), v_range=(0.26, 0.46))
        add_vert_weights(obj, bm, deform_layer, vs, leg_bone_weights)


def _append_bare_arms(bm, uv_layer, deform_layer, obj, mat_idx: int):
    """Builds smooth anime bare shoulders, upper arms, elbows, and forearms cleanly bridging torso to Body.baked wrists."""
    for sgn in (-1.0, 1.0):
        # X from 0.078 (clavicle/deltoid root) to 0.520 (inside Body.baked wrist cuff at 0.525)
        stations = [
            (0.078,  0.006, 1.298, 0.043, 0.043),
            (0.115,  0.005, 1.304, 0.042, 0.041),
            (0.165,  0.005, 1.302, 0.037, 0.036),
            (0.240,  0.004, 1.300, 0.034, 0.033),
            (0.325,  0.003, 1.297, 0.031, 0.030),
            (0.410, -0.004, 1.297, 0.029, 0.028),
            (0.475, -0.009, 1.296, 0.025, 0.023),
            (0.518, -0.012, 1.296, 0.021, 0.018),
        ]
        rings = []
        for ax, cy, cz, ry, rz in stations:
            pts = _ellipse_ring(Vector((sgn * ax, cy, cz)), rz, ry, 20, "X")
            if sgn < 0:
                pts = pts[::-1]
            rings.append(pts)
        vs = build_lofted_tube(bm, uv_layer, mat_idx, rings, u_range=(0.72, 0.83), v_range=(0.28, 0.46), cap_start=True)
        add_vert_weights(obj, bm, deform_layer, vs, lambda wco, s=sgn: arm_bone_weights(wco, s))


def build_scoped_body_skin_meshes(arm_obj, skin_mat):
    """Builds `Body_Skin_KnitThighs` (for Cozy Knit) and `Body_Skin_IdolLimbs` (for Crystal Idol)."""
    created = []

    # 1. Body_Skin_KnitThighs (clavicle/shoulder cap strictly inside/above off-shoulder collar + exposed knee/thigh above socks)
    knit_obj = bpy.data.objects.new("Body_Skin_KnitThighs", bpy.data.meshes.new("Body_Skin_KnitThighs"))
    bpy.context.collection.objects.link(knit_obj)
    knit_obj.data.materials.append(skin_mat)
    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    df = bm.verts.layers.deform.verify()
    _append_bare_clavicle_cap(bm, uv, df, knit_obj, 0, z_bottom=1.246, front_inset=0.008, weight_fn=offshoulder_knit_weights)
    # Off-shoulder bare shoulder caps (|x| in [0.088..0.155]) tucked cleanly inside CozyKnit collar & sleeve openings
    for sgn in (-1.0, 1.0):
        rings = [
            _ellipse_ring(Vector((sgn * 0.088, 0.006, 1.296)), 0.036, 0.036, 18, "X")[:: (1 if sgn > 0 else -1)],
            _ellipse_ring(Vector((sgn * 0.122, 0.007, 1.298)), 0.035, 0.035, 18, "X")[:: (1 if sgn > 0 else -1)],
            _ellipse_ring(Vector((sgn * 0.156, 0.007, 1.297)), 0.031, 0.031, 18, "X")[:: (1 if sgn > 0 else -1)],
        ]
        vs = build_lofted_tube(bm, uv, 0, rings, u_range=(0.72, 0.82), v_range=(0.28, 0.42), cap_start=True)
        add_vert_weights(knit_obj, bm, df, vs, offshoulder_knit_weights)
    _append_bare_thighs(bm, uv, df, knit_obj, 0, z_top=0.640, z_bot=0.405)
    bm.to_mesh(knit_obj.data)
    bm.free()
    knit_obj.data.update()
    bind_to_armature(knit_obj, arm_obj)
    created.append(knit_obj)

    # 2. Body_Skin_IdolLimbs (decollete cap + full bare arms + thighs/knees above idol boots)
    idol_obj = bpy.data.objects.new("Body_Skin_IdolLimbs", bpy.data.meshes.new("Body_Skin_IdolLimbs"))
    bpy.context.collection.objects.link(idol_obj)
    idol_obj.data.materials.append(skin_mat)
    bm2 = bmesh.new()
    uv2 = bm2.loops.layers.uv.verify()
    df2 = bm2.verts.layers.deform.verify()
    _append_bare_clavicle_cap(bm2, uv2, df2, idol_obj, 0, z_bottom=1.220)
    _append_bare_arms(bm2, uv2, df2, idol_obj, 0)
    _append_bare_thighs(bm2, uv2, df2, idol_obj, 0, z_top=0.645, z_bot=0.305)
    bm2.to_mesh(idol_obj.data)
    bm2.free()
    idol_obj.data.update()
    bind_to_armature(idol_obj, arm_obj)
    created.append(idol_obj)

    print("[Wardrobe3.0] Built outfit-scoped skin occlusion meshes: Body_Skin_KnitThighs, Body_Skin_IdolLimbs")
    return created


# ---------------------------------------------------------------------------
# 3. Outfit 2: Academy Study Mode - Jacket Off (`Miyuki_Outfit_DressShirt`)
# ---------------------------------------------------------------------------

def build_outfit_dress_shirt(arm_obj, uniform_obj):
    """
    Constructs `Miyuki_Outfit_DressShirt` from Miyuki_Uniform's white shirt torso, collar, tie,
    and 8 pleated skirt panels (removing the green bolero jacket & flared sleeves) plus sculpted
    tailored long white dress-shirt sleeves, dark emerald cuff trim, and high-waisted emerald belt trim.
    """
    src_mesh = uniform_obj.data
    src_mat = uniform_obj.material_slots[0].material
    shirt_mat = clone_mtoon_mat(src_mat, "miyuki.outfit_dress_shirt", alpha_mode="OPAQUE", double_sided=True)

    # Identify connected components of Miyuki_Uniform and drop bolero jacket/sleeves
    bm = bmesh.new()
    bm.from_mesh(src_mesh)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.verify()
    def_layer = bm.verts.layers.deform.verify()

    seen = set()
    keep_faces = set()
    for f in bm.faces:
        if f.index in seen:
            continue
        stack = [f]
        seen.add(f.index)
        comp_faces = []
        while stack:
            cur = stack.pop()
            comp_faces.append(cur)
            for e in cur.edges:
                for lf in e.link_faces:
                    if lf.index not in seen:
                        seen.add(lf.index)
                        stack.append(lf)

        pts = [uniform_obj.matrix_world @ v.co for cf in comp_faces for v in cf.verts]
        n_verts = len({v.index for cf in comp_faces for v in cf.verts})
        zs = [p.z for p in pts]
        xs = [abs(p.x) for p in pts]
        ys = [p.y for p in pts]
        z_min, z_max = min(zs), max(zs)
        x_max = max(xs)
        y_min = min(ys)

        # Keep:
        # 1. The 8 pleated skirt panels (z_min < 0.85 and n_verts > 100 — excludes tiny bolero/overskirt trim strips!)
        # 2. Black tie (n_verts ~ 480, x_max < 0.032, z_min > 0.98)
        # 3. Fitted white dress shirt torso (n_verts in [700..1100], x_max < 0.130, z_min > 1.00)
        # 4. White inner collar (n_verts in [250..320], x_max < 0.075, z_min > 1.305)
        is_skirt = (z_min < 0.85) and (n_verts > 100)
        is_tie = (x_max < 0.032) and (z_min > 0.98) and (y_min < -0.070)
        is_white_torso = (700 <= n_verts <= 1100) and (x_max < 0.130) and (z_min > 1.00)
        is_white_collar = (250 <= n_verts <= 320) and (x_max < 0.075) and (z_min > 1.305)
        if is_skirt or is_tie or is_white_torso or is_white_collar:
            for cf in comp_faces:
                keep_faces.add(cf)

    drop_faces = [f for f in bm.faces if f not in keep_faces]
    if drop_faces:
        bmesh.ops.delete(bm, geom=drop_faces, context="FACES")
    orphan_vs = [v for v in bm.verts if not v.link_faces]
    if orphan_vs:
        bmesh.ops.delete(bm, geom=orphan_vs, context="VERTS")

    # Create destination object with same vertex groups
    shirt_obj = bpy.data.objects.new("Miyuki_Outfit_DressShirt", bpy.data.meshes.new("Miyuki_Outfit_DressShirt"))
    bpy.context.collection.objects.link(shirt_obj)
    shirt_obj.matrix_world = uniform_obj.matrix_world.copy()
    shirt_obj.data.materials.append(shirt_mat)
    for vg in uniform_obj.vertex_groups:
        shirt_obj.vertex_groups.new(name=vg.name)

    # Remap kept white shirt / skirt / tie UVs into left half u in [0.02..0.48] so right half [0.52..0.98] holds custom cuffs/sleeves/waistband
    for f in bm.faces:
        for lp in f.loops:
            u, v = lp[uv_layer].uv.x, lp[uv_layer].uv.y
            lp[uv_layer].uv = (0.02 + 0.46 * max(0.0, min(1.0, u)), v)

    # Sculpt fitted tailored long white dress sleeves + seamless emerald-trimmed button cuffs (u in [0.54..0.74])
    for sgn in (-1.0, 1.0):
        # Sleeve body (u=[0.54..0.74], v=[0.45..0.95] -> crisp white cotton)
        sleeve_stations = [
            (0.092,  0.006, 1.298, 0.056, 0.054),
            (0.125,  0.005, 1.303, 0.048, 0.046),
            (0.190,  0.005, 1.301, 0.042, 0.041),
            (0.285,  0.004, 1.299, 0.039, 0.038),
            (0.375, -0.001, 1.297, 0.036, 0.035),
            (0.452, -0.007, 1.297, 0.033, 0.032),
            (0.462, -0.008, 1.297, 0.031, 0.030),
        ]
        rings = []
        for ax, cy, cz, ry, rz in sleeve_stations:
            pts = _ellipse_ring(Vector((sgn * ax, cy, cz)), rz, ry, 24, "X")
            if sgn < 0:
                pts = pts[::-1]
            rings.append(pts)
        vs = build_lofted_tube(bm, uv_layer, 0, rings, u_range=(0.54, 0.74), v_range=(0.45, 0.95), cap_start=True)
        add_vert_weights(shirt_obj, bm, def_layer, vs, lambda wco, s=sgn: arm_bone_weights(wco, s))

        # Seamless tailored button cuff with dark emerald trim (u=[0.54..0.74], v=[0.06..0.38])
        cuff_stations = [
            (0.458, -0.008, 1.297, 0.031, 0.030),
            (0.464, -0.008, 1.297, 0.035, 0.034),
            (0.486, -0.010, 1.296, 0.035, 0.034),
            (0.498, -0.011, 1.296, 0.033, 0.032),
            (0.494, -0.011, 1.296, 0.027, 0.026),
        ]
        c_rings = []
        for ax, cy, cz, ry, rz in cuff_stations:
            pts = _ellipse_ring(Vector((sgn * ax, cy, cz)), rz, ry, 24, "X")
            if sgn < 0:
                pts = pts[::-1]
            c_rings.append(pts)
        cvs = build_lofted_tube(bm, uv_layer, 0, c_rings, u_range=(0.54, 0.74), v_range=(0.06, 0.38))
        add_vert_weights(shirt_obj, bm, def_layer, cvs, lambda wco, s=sgn: arm_bone_weights(wco, s))

        # Cuff pearl/emerald button
        b_vs = build_box_plate(
            bm, uv_layer, 0,
            Vector((sgn * 0.482, -0.038, 1.312)),
            Vector((0.008, 0.006, 0.008)),
            u_range=(0.76, 0.84), v_range=(0.82, 0.92),
        )
        add_vert_weights(shirt_obj, bm, def_layer, b_vs, lambda wco, s=sgn: arm_bone_weights(wco, s))

    # High-waisted pleated skirt emerald-trimmed waistband (u=[0.76..0.96], v=[0.06..0.38])
    wb_rings = [
        _ellipse_ring(Vector((0.0, 0.003, 1.074)), 0.118, 0.088, 32, "Z"),
        _ellipse_ring(Vector((0.0, 0.003, 1.054)), 0.123, 0.092, 32, "Z"),
        _ellipse_ring(Vector((0.0, 0.003, 1.036)), 0.130, 0.098, 32, "Z"),
    ]
    w_vs = build_lofted_tube(bm, uv_layer, 0, wb_rings, u_range=(0.76, 0.96), v_range=(0.06, 0.38))
    add_vert_weights(shirt_obj, bm, def_layer, w_vs, torso_bone_weights)

    # Subtle front shirt placket strip & 3 small buttons under tie
    for bz in (1.255, 1.195, 1.135):
        p_vs = build_box_plate(
            bm, uv_layer, 0,
            Vector((0.0, -0.090, bz)),
            Vector((0.007, 0.005, 0.007)),
            u_range=(0.76, 0.84), v_range=(0.82, 0.92),
        )
        add_vert_weights(shirt_obj, bm, def_layer, p_vs, torso_bone_weights)

    bm.to_mesh(shirt_obj.data)
    bm.free()
    shirt_obj.data.update()
    bind_to_armature(shirt_obj, arm_obj)
    print(f"[Wardrobe3.0] Built 'Miyuki_Outfit_DressShirt' ({len(shirt_obj.data.vertices)} verts)")
    return shirt_obj


# ---------------------------------------------------------------------------
# 4. Outfit 3: Cozy Knit Loungewear (`Miyuki_Outfit_CozyKnit`)
# ---------------------------------------------------------------------------

def build_outfit_cozy_knit(arm_obj):
    """
    Sculpts `Miyuki_Outfit_CozyKnit`:
    - Oversized off-shoulder cream/sage cable-knit cardigan sweater (leaving shoulders/clavicles open & wrists clear for ASMR hands!)
    - Soft pleated sage-cream lounge skirt
    - Warm knit knee socks with folded ribbed cuffs
    - Cozy indoor fleece slippers
    """
    mat = make_mtoon_mat(
        "miyuki.outfit_cozy_knit",
        base_rgba=(1.0, 1.0, 1.0, 1.0),
        shade_rgb=(0.78, 0.76, 0.74),
        alpha_mode="OPAQUE",
        double_sided=True,
    )
    obj = bpy.data.objects.new("Miyuki_Outfit_CozyKnit", bpy.data.meshes.new("Miyuki_Outfit_CozyKnit"))
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    df = bm.verts.layers.deform.verify()

    # UV layout on 2K cozy knit atlas:
    # u=[0.04..0.48], v=[0.52..0.96] -> Cream cable-knit sweater body & sleeves
    # u=[0.52..0.96], v=[0.52..0.96] -> Soft sage-cream pleated lounge skirt
    # u=[0.04..0.48], v=[0.04..0.46] -> Ribbed sage cuffs/trim/buttons & knee socks
    # u=[0.52..0.96], v=[0.04..0.46] -> Cozy indoor slippers

    # 1. Off-shoulder Cardigan Torso (z in [0.892..1.276], generous clearance over Body_Skin_KnitThighs)
    torso_rings = []
    # (z, cy, rx, ry)
    t_specs = [
        (1.274, -0.014, 0.136, 0.095),
        (1.242, -0.018, 0.142, 0.108),
        (1.195, -0.022, 0.144, 0.118),  # relaxed bust drape
        (1.135, -0.012, 0.134, 0.100),
        (1.065, -0.006, 0.128, 0.094),  # cozy waist
        (0.995, -0.002, 0.142, 0.105),
        (0.925,  0.002, 0.160, 0.117),
        (0.892,  0.004, 0.168, 0.122),
    ]
    for z, cy, rx, ry in t_specs:
        pts = []
        for s in range(36):
            ang = 2.0 * math.pi * s / 36
            # Subtle cable-knit vertical ribbing modulation + gentle V-neck dip at front center
            ca, sa = math.cos(ang), math.sin(ang)
            v_dip = 0.0
            if z > 1.23 and sa < -0.5:
                v_dip = -0.020 * ((-sa - 0.5) / 0.5) * ((z - 1.23) / 0.044)
            pts.append(Vector((ca * rx, cy + sa * ry, z + v_dip)))
        torso_rings.append(pts)
    tvs = build_lofted_tube(bm, uv, 0, torso_rings, u_range=(0.04, 0.48), v_range=(0.54, 0.94))
    add_vert_weights(obj, bm, df, tvs, offshoulder_knit_weights)

    # Ribbed sage-green off-shoulder collar band (wraps smoothly OUTSIDE clavicle skin & matches offshoulder_knit_weights)
    collar_rings = [
        _ellipse_ring(Vector((0.0, -0.014, 1.288)), 0.132, 0.093, 36, "Z"),
        _ellipse_ring(Vector((0.0, -0.014, 1.272)), 0.138, 0.098, 36, "Z"),
        _ellipse_ring(Vector((0.0, -0.014, 1.262)), 0.134, 0.094, 36, "Z"),
    ]
    for ring in collar_rings:
        for p in ring:
            if p.y < -0.045:
                p.z -= 0.018 * max(0.0, 1.0 - abs(p.x) / 0.080)
    cvs = build_lofted_tube(bm, uv, 0, collar_rings, u_range=(0.04, 0.42), v_range=(0.32, 0.42))
    add_vert_weights(obj, bm, df, cvs, offshoulder_knit_weights)

    # Front cardigan buttons (4 wooden/pearl buttons, UV swatch strictly isolated at u=[0.465..0.490])
    for bz, by in ((1.205, -0.134), (1.135, -0.120), (1.065, -0.106), (0.995, -0.114)):
        b_vs = build_box_plate(bm, uv, 0, Vector((0.0, by, bz)), Vector((0.012, 0.008, 0.012)), u_range=(0.465, 0.490), v_range=(0.33, 0.42))
        add_vert_weights(obj, bm, df, b_vs, offshoulder_knit_weights)

    # 2. Cozy Knit Sleeves (smooth off-shoulder join without internal cap spikes, clean rolled cuffs clear of Option 1 ASMR wrists)
    for sgn in (-1.0, 1.0):
        sl_specs = [
            (0.118,  0.004, 1.294, 0.048, 0.047),
            (0.165,  0.004, 1.296, 0.052, 0.050),
            (0.245,  0.003, 1.294, 0.050, 0.048),
            (0.325,  0.001, 1.292, 0.047, 0.045),
            (0.405, -0.004, 1.293, 0.043, 0.041),
            (0.452, -0.008, 1.295, 0.038, 0.037),
        ]
        s_rings = []
        for ax, cy, cz, ry, rz in sl_specs:
            pts = _ellipse_ring(Vector((sgn * ax, cy, cz)), rz, ry, 24, "X")
            if sgn < 0:
                pts = pts[::-1]
            s_rings.append(pts)
        svs = build_lofted_tube(bm, uv, 0, s_rings, u_range=(0.04, 0.48), v_range=(0.54, 0.94), cap_start=False)
        add_vert_weights(obj, bm, df, svs, offshoulder_knit_weights)

        # Sage ribbed knit cuff with clean inward-rolled lip (no stray black outline triangles)
        cf_rings = []
        for ax, ry, rz in ((0.448, 0.039, 0.038), (0.462, 0.040, 0.039), (0.476, 0.034, 0.033), (0.472, 0.022, 0.021)):
            pts = _ellipse_ring(Vector((sgn * ax, -0.009, 1.296)), rz, ry, 24, "X")
            if sgn < 0:
                pts = pts[::-1]
            cf_rings.append(pts)
        cf_vs = build_lofted_tube(bm, uv, 0, cf_rings, u_range=(0.04, 0.42), v_range=(0.32, 0.42))
        add_vert_weights(obj, bm, df, cf_vs, lambda wco, s=sgn: arm_bone_weights(wco, s))

    # 3. Soft Pleated Lounge Skirt (z in [0.605..0.930])
    sk_rings = []
    n_sk = 48
    for z, cy, rx, ry, pleat_amp in (
        (0.930, 0.003, 0.148, 0.106, 0.002),
        (0.840, 0.002, 0.172, 0.128, 0.008),
        (0.735, 0.000, 0.206, 0.156, 0.013),
        (0.608, 0.000, 0.236, 0.180, 0.015),
    ):
        pts = []
        for s in range(n_sk):
            ang = 2.0 * math.pi * s / n_sk
            wave = 1.0 + (pleat_amp / max(0.05, rx)) * math.cos(ang * 16.0)
            pts.append(Vector((math.cos(ang) * rx * wave, cy + math.sin(ang) * ry * wave, z)))
        sk_rings.append(pts)
    sk_vs = build_lofted_tube(bm, uv, 0, sk_rings, u_range=(0.52, 0.96), v_range=(0.54, 0.96))
    add_vert_weights(obj, bm, df, sk_vs, skirt_bone_weights)

    # 4. Warm Knit Knee Socks (z in [0.065..0.442])
    for sgn in (-1.0, 1.0):
        sock_rings = []
        for z, cy, rx, ry in (
            (0.442, -0.002, 0.048, 0.049),
            (0.410, -0.001, 0.047, 0.048),
            (0.305,  0.004, 0.045, 0.046),
            (0.185,  0.008, 0.040, 0.041),
            (0.095,  0.008, 0.038, 0.040),
        ):
            t = max(0.0, min(1.0, (0.551 - z) / 0.415))
            cx = sgn * (0.074 * (1.0 - t) + 0.084 * t)
            sock_rings.append(_ellipse_ring(Vector((cx, cy, z)), rx, ry, 22, "Z"))
        sock_vs = build_lofted_tube(bm, uv, 0, sock_rings, u_range=(0.06, 0.44), v_range=(0.06, 0.28), cap_end=True)
        add_vert_weights(obj, bm, df, sock_vs, leg_bone_weights)

        # Cozy folded ribbed sock top cuff with inward-tucked lip
        sc_rings = [
            _ellipse_ring(Vector((sgn * 0.077, -0.001, 0.440)), 0.044, 0.045, 22, "Z"),
            _ellipse_ring(Vector((sgn * 0.077, -0.001, 0.447)), 0.052, 0.053, 22, "Z"),
            _ellipse_ring(Vector((sgn * 0.077, -0.001, 0.415)), 0.051, 0.052, 22, "Z"),
        ]
        sc_vs = build_lofted_tube(bm, uv, 0, sc_rings, u_range=(0.04, 0.42), v_range=(0.32, 0.42))
        add_vert_weights(obj, bm, df, sc_vs, leg_bone_weights)

        # 5. Cozy Indoor Fleece Slippers (z in [0.000..0.088], y in [-0.175..0.058])
        cx_f = sgn * 0.085
        slip_rings = [
            _ellipse_ring(Vector((cx_f, -0.055, 0.002)), 0.048, 0.114, 24, "Z"),
            _ellipse_ring(Vector((cx_f, -0.055, 0.022)), 0.051, 0.118, 24, "Z"),
            _ellipse_ring(Vector((cx_f, -0.058, 0.052)), 0.048, 0.112, 24, "Z"),
            _ellipse_ring(Vector((cx_f, -0.048, 0.082)), 0.042, 0.090, 24, "Z"),
        ]
        sl_vs = build_lofted_tube(bm, uv, 0, slip_rings, u_range=(0.54, 0.94), v_range=(0.06, 0.42), cap_start=True, cap_end=True)
        add_vert_weights(obj, bm, df, sl_vs, leg_bone_weights)

    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    bind_to_armature(obj, arm_obj)
    print(f"[Wardrobe3.0] Built 'Miyuki_Outfit_CozyKnit' ({len(obj.data.vertices)} verts)")
    return obj


# ---------------------------------------------------------------------------
# 5. Outfit 4: Crystal Idol Stage Dress (`Miyuki_Outfit_CrystalIdol`)
# ---------------------------------------------------------------------------

def add_idol_spring_bones(arm_obj):
    """Adds multi-chain VRMC_springBone bones for Crystal Idol flowing ribbon tails and skirt."""
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_obj.data.edit_bones
    hips_eb = eb.get("J_Bip_C_Hips")
    if hips_eb is None:
        bpy.ops.object.mode_set(mode="OBJECT")
        return

    def make_chain(specs):
        prev = hips_eb
        names = []
        for bn, hpos, tpos in specs:
            if bn in eb:
                eb.remove(eb[bn])
            b = eb.new(bn)
            b.head = Vector(hpos)
            b.tail = Vector(tpos)
            b.parent = prev
            b.use_connect = False
            prev = b
            names.append(bn)
        return names

    rib_l = make_chain([
        ("J_Sec_IdolRib1_L", (0.140, 0.020, 0.960), (0.245, 0.032, 0.785)),
        ("J_Sec_IdolRib2_L", (0.245, 0.032, 0.785), (0.320, 0.050, 0.585)),
        ("J_Sec_IdolRib3_L", (0.320, 0.050, 0.585), (0.355, 0.065, 0.385)),
    ])
    rib_r = make_chain([
        ("J_Sec_IdolRib1_R", (-0.140, 0.020, 0.960), (-0.245, 0.032, 0.785)),
        ("J_Sec_IdolRib2_R", (-0.245, 0.032, 0.785), (-0.320, 0.050, 0.585)),
        ("J_Sec_IdolRib3_R", (-0.320, 0.050, 0.585), (-0.355, 0.065, 0.385)),
    ])
    sk_f = make_chain([
        ("J_Sec_IdolSkirt1_F", (0.0, -0.095, 0.945), (0.0, -0.155, 0.765)),
        ("J_Sec_IdolSkirt2_F", (0.0, -0.155, 0.765), (0.0, -0.205, 0.595)),
    ])
    sk_b = make_chain([
        ("J_Sec_IdolSkirt1_B", (0.0, 0.095, 0.945), (0.0, 0.155, 0.765)),
        ("J_Sec_IdolSkirt2_B", (0.0, 0.155, 0.765), (0.0, 0.205, 0.595)),
    ])
    bpy.ops.object.mode_set(mode="OBJECT")

    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None and hasattr(ext, "spring_bone1"):
        sb = ext.spring_bone1
        def add_sp(name, bones, stiff=0.85, drag=0.32, rad=0.018, grav=0.14):
            sp = sb.springs.add()
            sp.vrm_name = name
            for bn in bones:
                j = sp.joints.add()
                j.node.bone_name = bn
                j.hit_radius = rad
                j.stiffness = stiff
                j.drag_force = drag
                j.gravity_power = grav
                j.gravity_dir = (0.0, 0.0, -1.0)
        add_sp("IdolRibbon_L", rib_l, stiff=0.72, drag=0.28, rad=0.016, grav=0.14)
        add_sp("IdolRibbon_R", rib_r, stiff=0.72, drag=0.28, rad=0.016, grav=0.14)
        add_sp("IdolSkirt_F", sk_f, stiff=1.05, drag=0.36, rad=0.024, grav=0.16)
        add_sp("IdolSkirt_B", sk_b, stiff=1.05, drag=0.36, rad=0.024, grav=0.16)
    print("[Wardrobe3.0] Added IdolRibbon_L/R and IdolSkirt_F/B SpringBone chains")


def build_outfit_crystal_idol(arm_obj):
    """
    Sculpts `Miyuki_Outfit_CrystalIdol`:
    - Sleeveless ice-crystal gradient stage bodice (slot 0: `miyuki.outfit_crystal_idol`)
    - Faceted glowing snowflake waist brooch (slot 1: `miyuki.outfit_crystal_brooch`)
    - Layered pleated stage skirt + inner petticoat ruffle
    - Flowing translucent ribbon tails rigged to IdolRibbon_L/R SpringBones (slot 2: `miyuki.outfit_crystal_ribbon`, BLEND)
    - Heeled crystal-trim idol boots (slot 0)
    """
    add_idol_spring_bones(arm_obj)

    dress_mat = make_mtoon_mat(
        "miyuki.outfit_crystal_idol",
        base_rgba=(1.0, 1.0, 1.0, 1.0),
        shade_rgb=(0.56, 0.72, 0.90),
        alpha_mode="OPAQUE",
        double_sided=True,
    )
    brooch_mat = make_mtoon_mat(
        "miyuki.outfit_crystal_brooch",
        base_rgba=(0.74, 0.95, 1.0, 1.0),
        shade_rgb=(0.35, 0.72, 0.96),
        alpha_mode="OPAQUE",
        double_sided=True,
        emissive_rgb=(0.18, 0.62, 0.88),
    )
    ribbon_mat = make_mtoon_mat(
        "miyuki.outfit_crystal_ribbon",
        base_rgba=(0.48, 0.86, 1.0, 0.84),
        shade_rgb=(0.24, 0.62, 0.92),
        alpha_mode="BLEND",
        double_sided=True,
        emissive_rgb=(0.08, 0.28, 0.48),
    )

    obj = bpy.data.objects.new("Miyuki_Outfit_CrystalIdol", bpy.data.meshes.new("Miyuki_Outfit_CrystalIdol"))
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(dress_mat)
    obj.data.materials.append(brooch_mat)
    obj.data.materials.append(ribbon_mat)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    df = bm.verts.layers.deform.verify()

    # 1. Fitted Sleeveless Stage Bodice (z in [0.955..1.250], sweetheart neckline dip at front)
    bod_rings = []
    for z, cy, rx, ry in (
        (1.242, -0.012, 0.116, 0.080),
        (1.215, -0.016, 0.126, 0.096),
        (1.175, -0.018, 0.128, 0.102),
        (1.115, -0.010, 0.114, 0.084),
        (1.045, -0.005, 0.106, 0.078),
        (0.960, -0.002, 0.122, 0.090),
    ):
        pts = []
        for s in range(36):
            ang = 2.0 * math.pi * s / 36
            ca, sa = math.cos(ang), math.sin(ang)
            dip = 0.0
            if z > 1.20 and sa < -0.25:
                # Sweetheart dip in center chest
                dip = -0.032 * math.exp(-0.5 * (ca / 0.35) ** 2) * ((z - 1.20) / 0.042)
            pts.append(Vector((ca * rx, cy + sa * ry, z + dip)))
        bod_rings.append(pts)
    bvs = build_lofted_tube(bm, uv, 0, bod_rings, u_range=(0.04, 0.48), v_range=(0.54, 0.96))
    add_vert_weights(obj, bm, df, bvs, torso_bone_weights)

    # Halter neck crystal straps (L/R pushed safely forward of bare clavicle cap so they stay unbroken)
    for sgn in (-1.0, 1.0):
        st_rings = [
            _ellipse_ring(Vector((sgn * 0.058, -0.079, 1.234)), 0.010, 0.0045, 10, "Z"),
            _ellipse_ring(Vector((sgn * 0.052, -0.066, 1.274)), 0.010, 0.0045, 10, "Z"),
            _ellipse_ring(Vector((sgn * 0.048, -0.054, 1.304)), 0.010, 0.0045, 10, "Z"),
            _ellipse_ring(Vector((sgn * 0.042, -0.022, 1.338)), 0.010, 0.0045, 10, "Z"),
            _ellipse_ring(Vector((sgn * 0.036,  0.026, 1.340)), 0.010, 0.0045, 10, "Z"),
        ]
        st_vs = build_lofted_tube(bm, uv, 0, st_rings, u_range=(0.06, 0.18), v_range=(0.90, 0.96))
        add_vert_weights(obj, bm, df, st_vs, torso_bone_weights)

    # 2. Layered Pleated Stage Skirt (z in [0.585..0.975])
    sk_rings = []
    n_sk = 48
    for z, cy, rx, ry, p_amp in (
        (0.975, -0.002, 0.122, 0.090, 0.002),
        (0.895, -0.001, 0.168, 0.126, 0.009),
        (0.765,  0.000, 0.236, 0.182, 0.016),
        (0.600,  0.000, 0.285, 0.220, 0.022),
    ):
        pts = []
        for s in range(n_sk):
            ang = 2.0 * math.pi * s / n_sk
            wave = 1.0 + (p_amp / max(0.05, rx)) * math.cos(ang * 18.0)
            pts.append(Vector((math.cos(ang) * rx * wave, cy + math.sin(ang) * ry * wave, z)))
        sk_rings.append(pts)
    sk_vs = build_lofted_tube(bm, uv, 0, sk_rings, u_range=(0.52, 0.96), v_range=(0.54, 0.96))
    def idol_skirt_weights(wco):
        base = skirt_bone_weights(wco)
        if wco.z < 0.85:
            if wco.y < -0.08:
                return {"J_Sec_IdolSkirt1_F": 0.45, "J_Sec_IdolSkirt2_F": 0.25, ** {k: v * 0.30 for k, v in base.items()}}
            if wco.y > 0.08:
                return {"J_Sec_IdolSkirt1_B": 0.45, "J_Sec_IdolSkirt2_B": 0.25, ** {k: v * 0.30 for k, v in base.items()}}
        return base
    add_vert_weights(obj, bm, df, sk_vs, idol_skirt_weights)

    # Inner crisp white petticoat ruffle layer (z in [0.582..0.88])
    pet_rings = []
    for z, rx, ry in ((0.880, 0.145, 0.112), (0.725, 0.205, 0.158), (0.584, 0.258, 0.198)):
        pts = []
        for s in range(n_sk):
            ang = 2.0 * math.pi * s / n_sk
            wave = 1.0 + 0.04 * math.sin(ang * 24.0)
            pts.append(Vector((math.cos(ang) * rx * wave, math.sin(ang) * ry * wave, z)))
        pet_rings.append(pts)
    pet_vs = build_lofted_tube(bm, uv, 0, pet_rings, u_range=(0.54, 0.94), v_range=(0.06, 0.22))
    add_vert_weights(obj, bm, df, pet_vs, skirt_bone_weights)

    # 3. Faceted 6-Point Snowflake Waist Brooch (material slot 1, forward of waist y=-0.110)
    for k in range(3):
        from mathutils import Euler
        br_vs = build_box_plate(
            bm, uv, 1,
            Vector((0.0, -0.112, 0.985)),
            Vector((0.056, 0.010, 0.009)),
            u_range=(0.2, 0.8), v_range=(0.2, 0.8),
            rot_euler=Euler((0.0, math.radians(k * 60.0), 0.0)),
        )
        add_vert_weights(obj, bm, df, br_vs, lambda wco: {"J_Bip_C_Hips": 0.7, "J_Bip_C_Spine": 0.3})
    gem_vs = build_box_plate(bm, uv, 1, Vector((0.0, -0.117, 0.985)), Vector((0.020, 0.012, 0.020)), u_range=(0.2, 0.8), v_range=(0.2, 0.8))
    add_vert_weights(obj, bm, df, gem_vs, lambda wco: {"J_Bip_C_Hips": 0.7, "J_Bip_C_Spine": 0.3})

    # 4. Layered Translucent Ribbon Tails (material slot 2, flared gracefully outside skirt rx=0.285 so visible from front & sides!)
    for sgn in (-1.0, 1.0):
        px = "L" if sgn > 0 else "R"
        def rib_w(wco, p_side=px):
            z = wco.z
            if z > 0.88: return {"J_Bip_C_Hips": 0.65, f"J_Sec_IdolRib1_{p_side}": 0.35}
            if z > 0.70: return {f"J_Sec_IdolRib1_{p_side}": 0.70, f"J_Sec_IdolRib2_{p_side}": 0.30}
            if z > 0.50: return {f"J_Sec_IdolRib2_{p_side}": 0.65, f"J_Sec_IdolRib3_{p_side}": 0.35}
            return {f"J_Sec_IdolRib3_{p_side}": 1.0}

        # Outer long flowing tail (flares past skirt hem rx=0.285 to x=0.365, angled toward camera so clearly visible)
        rib_pts = [
            Vector((sgn * 0.140,  0.020, 0.962)),
            Vector((sgn * 0.235,  0.028, 0.820)),
            Vector((sgn * 0.308,  0.042, 0.650)),
            Vector((sgn * 0.345,  0.056, 0.480)),
            Vector((sgn * 0.360,  0.068, 0.375)),
        ]
        rib_widths = [0.032, 0.048, 0.058, 0.044, 0.014]
        rib_rings = []
        for idx, p in enumerate(rib_pts):
            w = rib_widths[idx]
            rib_rings.append([
                p + Vector((-w * 0.72, -w * 0.28, 0.0)),
                p + Vector(( w * 0.72,  w * 0.28, 0.0)),
                p + Vector(( w * 0.72,  w * 0.28 + 0.005, 0.0)),
                p + Vector((-w * 0.72, -w * 0.28 + 0.005, 0.0)),
            ])
        r_vs = build_lofted_tube(bm, uv, 2, rib_rings, u_range=(0.1, 0.9), v_range=(0.1, 0.9), cap_end=True)
        add_vert_weights(obj, bm, df, r_vs, rib_w)

        # Inner layered shorter ribbon tail (flares alongside upper skirt)
        rib2_pts = [
            Vector((sgn * 0.128,  0.038, 0.958)),
            Vector((sgn * 0.205,  0.052, 0.830)),
            Vector((sgn * 0.268,  0.068, 0.675)),
            Vector((sgn * 0.295,  0.082, 0.545)),
        ]
        rib2_widths = [0.024, 0.036, 0.044, 0.012]
        rib2_rings = []
        for idx, p in enumerate(rib2_pts):
            w = rib2_widths[idx]
            rib2_rings.append([
                p + Vector((-w * 0.72, -w * 0.28, 0.0)),
                p + Vector(( w * 0.72,  w * 0.28, 0.0)),
                p + Vector(( w * 0.72,  w * 0.28 + 0.005, 0.0)),
                p + Vector((-w * 0.72, -w * 0.28 + 0.005, 0.0)),
            ])
        r2_vs = build_lofted_tube(bm, uv, 2, rib2_rings, u_range=(0.1, 0.9), v_range=(0.1, 0.9), cap_end=True)
        add_vert_weights(obj, bm, df, r2_vs, rib_w)

    # 5. Heeled Crystal-Trim Idol Boots (clean inward top rim, ring-aligned cyan cuff seam at z=0.292, zero cap z-fighting)
    for sgn in (-1.0, 1.0):
        boot_specs = [
            (0.320,  0.002, 0.044, 0.045, 0.45),  # inward tucked cuff lip
            (0.335,  0.002, 0.053, 0.054, 0.46),  # top cuff edge
            (0.292,  0.004, 0.051, 0.052, 0.40),  # exact cuff seam (matches v_bl=0.40)
            (0.291,  0.004, 0.049, 0.050, 0.39),  # shaft start right below cuff
            (0.205,  0.008, 0.045, 0.046, 0.29),
            (0.132,  0.008, 0.042, 0.044, 0.21),
            (0.080, -0.036, 0.046, 0.088, 0.17),
            (0.038, -0.055, 0.050, 0.114, 0.11),
            (0.010, -0.058, 0.048, 0.116, 0.04),
        ]
        boot_rings = []
        for z, cy, rx, ry, _ in boot_specs:
            t = max(0.0, min(1.0, (0.551 - z) / 0.415))
            cx = sgn * (0.074 * (1.0 - t) + 0.085 * t)
            boot_rings.append(_ellipse_ring(Vector((cx, cy, z)), rx, ry, 24, "Z"))
        # Build per-ring UVs using exact v_bl values from boot_specs so cuff boundary is razor-sharp
        n_seg = 24
        ring_verts = [[bm.verts.new(p) for p in r] for r in boot_rings]
        b_vs = [v for rv in ring_verts for v in rv]
        b_faces = []
        for r in range(len(boot_specs) - 1):
            v0 = boot_specs[r][4]
            v1 = boot_specs[r + 1][4]
            for s in range(n_seg):
                sn = (s + 1) % n_seg
                u0 = 0.04 + 0.44 * (s / n_seg)
                u1 = 0.04 + 0.44 * ((s + 1) / n_seg)
                f = bm.faces.new((ring_verts[r][s], ring_verts[r][sn], ring_verts[r + 1][sn], ring_verts[r + 1][s]))
                f.material_index = 0
                f.smooth = True
                for lp, uv_pt in zip(f.loops, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]):
                    lp[uv].uv = uv_pt
                b_faces.append(f)
        # Sole cap only at bottom ring (-1)
        sole_c = sum(boot_rings[-1], Vector((0, 0, 0))) / n_seg
        sole_cv = bm.verts.new(sole_c)
        b_vs.append(sole_cv)
        for s in range(n_seg):
            sn = (s + 1) % n_seg
            f = bm.faces.new((ring_verts[-1][s], ring_verts[-1][sn], sole_cv))
            f.material_index = 0
            f.smooth = True
            for lp in f.loops:
                lp[uv].uv = (0.26, 0.04)
            b_faces.append(f)
        bmesh.ops.recalc_face_normals(bm, faces=b_faces)
        add_vert_weights(obj, bm, df, b_vs, leg_bone_weights)

        # Sculpted block heel under heel (y in [0.01..0.05], z in [0.00..0.045])
        h_vs = build_box_plate(bm, uv, 0, Vector((sgn * 0.085, 0.030, 0.020)), Vector((0.034, 0.036, 0.040)), u_range=(0.08, 0.22), v_range=(0.04, 0.12))
        add_vert_weights(obj, bm, df, h_vs, leg_bone_weights)

        # Crystal boot cuff gem accent cleanly proud of cuff front (no Z-fighting)
        g_vs = build_box_plate(bm, uv, 1, Vector((sgn * 0.080, -0.056, 0.314)), Vector((0.016, 0.008, 0.016)), u_range=(0.2, 0.8), v_range=(0.2, 0.8))
        add_vert_weights(obj, bm, df, g_vs, leg_bone_weights)

    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    bind_to_armature(obj, arm_obj)
    print(f"[Wardrobe3.0] Built 'Miyuki_Outfit_CrystalIdol' ({len(obj.data.vertices)} verts)")
    return obj


# ---------------------------------------------------------------------------
# 6. Modular Accessories: Study Glasses & Snowflake Headphones
# ---------------------------------------------------------------------------

def build_modular_accessories(arm_obj):
    """Builds `Miyuki_Acc_Glasses` and `Miyuki_Acc_Headphones`, skinned 100% to `J_Bip_C_Head`."""
    from mathutils import Euler

    # --- A. Half-Rim Silver Study Glasses ---
    frame_mat = make_mtoon_mat("miyuki.acc_glasses_frame", base_rgba=(0.82, 0.86, 0.92, 1.0), shade_rgb=(0.52, 0.58, 0.68), alpha_mode="OPAQUE", double_sided=True)
    lens_mat = make_mtoon_mat("miyuki.acc_glasses_lens", base_rgba=(0.85, 0.95, 1.0, 0.16), shade_rgb=(0.75, 0.88, 0.98), alpha_mode="BLEND", double_sided=True)

    glasses_obj = bpy.data.objects.new("Miyuki_Acc_Glasses", bpy.data.meshes.new("Miyuki_Acc_Glasses"))
    bpy.context.collection.objects.link(glasses_obj)
    glasses_obj.data.materials.append(frame_mat)
    glasses_obj.data.materials.append(lens_mat)

    bm_g = bmesh.new()
    uv_g = bm_g.loops.layers.uv.verify()
    df_g = bm_g.verts.layers.deform.verify()

    y_front = -0.119
    z_eye = 1.462
    # Nose bridge arch
    bridge_pts = [
        Vector((-0.018, y_front, z_eye + 0.010)),
        Vector((-0.009, y_front - 0.003, z_eye + 0.013)),
        Vector(( 0.000, y_front - 0.004, z_eye + 0.014)),
        Vector(( 0.009, y_front - 0.003, z_eye + 0.013)),
        Vector(( 0.018, y_front, z_eye + 0.010)),
    ]
    br_rings = [_ellipse_ring(p, 0.0016, 0.0016, 8, "X") for p in bridge_pts]
    build_lofted_tube(bm_g, uv_g, 0, br_rings, cap_start=True, cap_end=True)

    for sgn in (-1.0, 1.0):
        cx = sgn * 0.0375
        # Half-rim browline bar curving cleanly above eyelashes
        rim_pts = []
        for i in range(9):
            t = i / 8.0
            rx = cx + sgn * (-0.020 + t * 0.040)
            rz = z_eye + 0.014 - 0.004 * (t ** 2) - 0.002 * ((1.0 - t) ** 2)
            if i == 8:
                rz -= 0.006
            ry = y_front + 0.004 * (t ** 2)
            rim_pts.append(Vector((rx, ry, rz)))
        rim_rings = [_ellipse_ring(p, 0.0017, 0.0019, 8, "X") for p in rim_pts]
        build_lofted_tube(bm_g, uv_g, 0, rim_rings, cap_start=True, cap_end=True)

        # Slender temple arm sweeping cleanly back above ear (y=-0.115 -> -0.024)
        arm_pts = [
            Vector((sgn * 0.0575, y_front + 0.004, z_eye + 0.008)),
            Vector((sgn * 0.065, -0.095, z_eye + 0.008)),
            Vector((sgn * 0.069, -0.060, z_eye + 0.007)),
            Vector((sgn * 0.069, -0.025, z_eye + 0.005)),
        ]
        arm_rings = [_ellipse_ring(p, 0.0014, 0.0016, 8, "Z") for p in arm_pts]
        build_lofted_tube(bm_g, uv_g, 0, arm_rings, cap_start=True, cap_end=True)

        # Delicate semi-oval lens plane centered over iris (material slot 1) with proper [0..1] UVs
        lens_ring = []
        lens_uvs = []
        for s in range(16):
            ang = 2.0 * math.pi * s / 16
            ca, sa = math.cos(ang), math.sin(ang)
            lx = cx + ca * 0.0195
            lz = z_eye + sa * 0.0130
            ly = y_front + 0.001 + 0.003 * (abs(lx - cx) / 0.0195) ** 2
            lens_ring.append(bm_g.verts.new(Vector((lx, ly, lz))))
            lens_uvs.append((0.5 + 0.5 * ca, 0.5 + 0.5 * sa))
        if sgn < 0:
            lens_ring = lens_ring[::-1]
            lens_uvs = lens_uvs[::-1]
        f_lens = bm_g.faces.new(lens_ring)
        f_lens.material_index = 1
        f_lens.smooth = True
        for lp, uv_pt in zip(f_lens.loops, lens_uvs):
            lp[uv_g].uv = uv_pt

    add_vert_weights(glasses_obj, bm_g, df_g, list(bm_g.verts), lambda _: {"J_Bip_C_Head": 1.0})
    bm_g.to_mesh(glasses_obj.data)
    bm_g.free()
    glasses_obj.data.update()
    bind_to_armature(glasses_obj, arm_obj)

    # --- B. Snowflake Studio Headphones ---
    hp_body_mat = make_mtoon_mat("miyuki.acc_headphones_body", base_rgba=(0.92, 0.95, 0.99, 1.0), shade_rgb=(0.45, 0.54, 0.68), alpha_mode="OPAQUE", double_sided=True)
    hp_emblem_mat = make_mtoon_mat("miyuki.acc_headphones_emblem", base_rgba=(0.42, 0.92, 1.0, 1.0), shade_rgb=(0.18, 0.65, 0.88), alpha_mode="OPAQUE", double_sided=True, emissive_rgb=(0.22, 0.82, 1.0))

    hp_obj = bpy.data.objects.new("Miyuki_Acc_Headphones", bpy.data.meshes.new("Miyuki_Acc_Headphones"))
    bpy.context.collection.objects.link(hp_obj)
    hp_obj.data.materials.append(hp_body_mat)
    hp_obj.data.materials.append(hp_emblem_mat)

    bm_h = bmesh.new()
    uv_h = bm_h.loops.layers.uv.verify()
    df_h = bm_h.verts.layers.deform.verify()

    # Over-crown headband arch positioned at y_bl=+0.012 (clears ahoge at y_bl=-0.022 and hair dome <= 0.105m!)
    y_band = 0.012
    band_rings = []
    for i in range(19):
        ang = math.radians(172.0 - i * (164.0 / 18.0))  # pi -> 0 across crown
        bx = math.cos(ang) * 0.114
        bz = 1.480 + math.sin(ang) * 0.172  # peak at 1.652m, safely clearing 1.635m hair crown
        w_t = 0.014 if 4 <= i <= 14 else 0.009
        h_t = 0.007 if 4 <= i <= 14 else 0.005
        # Local cross-section tangent to arch
        nx, nz = math.cos(ang), math.sin(ang)
        pts = []
        for k in range(12):
            ka = 2.0 * math.pi * k / 12
            rad_off = math.cos(ka) * h_t
            y_off = math.sin(ka) * w_t
            pts.append(Vector((bx + nx * rad_off, y_band + y_off, bz + nz * rad_off)))
        band_rings.append(pts)
    build_lofted_tube(bm_h, uv_h, 0, band_rings, cap_start=True, cap_end=True)

    # Earcups + glowing cyan snowflake emblems
    for sgn in (-1.0, 1.0):
        # Plush oval earcup cushion & outer shell (|x| in [0.102..0.128], y=0.008, z=1.474)
        cup_rings = []
        for ax, r_cup in ((0.102, 0.032), (0.108, 0.037), (0.116, 0.038), (0.125, 0.034), (0.129, 0.024)):
            pts = _ellipse_ring(Vector((sgn * ax, y_band, 1.474)), r_cup, r_cup * 0.88, 24, "X")
            if sgn < 0:
                pts = pts[::-1]
            cup_rings.append(pts)
        build_lofted_tube(bm_h, uv_h, 0, cup_rings, cap_start=True, cap_end=True)

        # Glowing 6-point cyan snowflake emblem on outer face of each earcup
        for k in range(3):
            build_box_plate(
                bm_h, uv_h, 1,
                Vector((sgn * 0.130, y_band, 1.474)),
                Vector((0.004, 0.032, 0.005)),
                rot_euler=Euler((math.radians(k * 60.0), 0.0, 0.0)),
            )

    add_vert_weights(hp_obj, bm_h, df_h, list(bm_h.verts), lambda _: {"J_Bip_C_Head": 1.0})
    bm_h.to_mesh(hp_obj.data)
    bm_h.free()
    hp_obj.data.update()
    bind_to_armature(hp_obj, arm_obj)

    print(f"[Wardrobe3.0] Built 'Miyuki_Acc_Glasses' ({len(glasses_obj.data.vertices)} verts) & 'Miyuki_Acc_Headphones' ({len(hp_obj.data.vertices)} verts)")
    return glasses_obj, hp_obj


# ---------------------------------------------------------------------------
# 7. Seated/Lean Drapes + Body Proportion Morphs Across All Wardrobe Meshes
# ---------------------------------------------------------------------------

def add_wardrobe_morphs(arm_obj, targets):
    """Adds Body_* proportion morphs + LBS-exact Sit_Chair_Drape & Lean_Desk_Drape onto all new wardrobe/skin meshes."""
    rest_mats = {}
    posed_mats = {}
    arm_mw = arm_obj.matrix_world
    bones = arm_obj.data.bones

    def get_rest(b):
        if b.name not in rest_mats:
            rest_mats[b.name] = arm_mw @ b.matrix_local
        return rest_mats[b.name]

    def get_posed(b):
        if b.name in posed_mats:
            return posed_mats[b.name]
        if b.parent is None:
            m = arm_mw @ b.matrix_local
        else:
            p_rest = get_rest(b.parent)
            p_posed = get_posed(b.parent)
            m = p_posed @ (p_rest.inverted() @ get_rest(b))
        bname = b.name
        if bname == "J_Bip_C_Hips":
            m = Matrix.Translation((0.0, 0.10, -0.370)) @ m
        elif bname in ("J_Bip_L_UpperLeg", "J_Bip_R_UpperLeg"):
            piv = m.translation.copy()
            m = Matrix.Translation(piv) @ Matrix.Rotation(math.radians(-87.0), 4, "X") @ Matrix.Translation(-piv) @ m
        elif bname in ("J_Bip_L_LowerLeg", "J_Bip_R_LowerLeg"):
            piv = m.translation.copy()
            m = Matrix.Translation(piv) @ Matrix.Rotation(math.radians(87.0), 4, "X") @ Matrix.Translation(-piv) @ m
        posed_mats[bname] = m
        return m

    delta_mats = {b.name: get_posed(b) @ get_rest(b).inverted() for b in bones}

    for obj in targets:
        if obj is None:
            continue
        mesh = obj.data
        if mesh.shape_keys is None:
            obj.shape_key_add(name="Basis", from_mix=False)
        basis = mesh.shape_keys.key_blocks[0]
        mw = obj.matrix_world
        inv_mw = mw.inverted()
        is_body = "body" in obj.name.lower()
        vg_names = {vg.index: vg.name for vg in obj.vertex_groups}

        def compute_lbs_matrix(vi: int) -> Matrix:
            v = mesh.vertices[vi]
            if not v.groups:
                return Matrix.Identity(4)
            m_acc = Matrix(((0, 0, 0, 0), (0, 0, 0, 0), (0, 0, 0, 0), (0, 0, 0, 0)))
            w_sum = 0.0
            for g in v.groups:
                dm = delta_mats.get(vg_names.get(g.group))
                if dm is not None and g.weight > 1e-5:
                    m_acc += dm * g.weight
                    w_sum += g.weight
            if w_sum <= 1e-5:
                return Matrix.Identity(4)
            return m_acc * (1.0 / w_sum) if abs(w_sum - 1.0) > 1e-4 else m_acc

        # Body proportion morphs so sliders affect all 4 outfits smoothly
        for b_sk in ("Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full"):
            if b_sk in mesh.shape_keys.key_blocks:
                obj.shape_key_remove(mesh.shape_keys.key_blocks[b_sk])
            kb = obj.shape_key_add(name=b_sk, from_mix=False)
            for idx, bco in enumerate(basis.data):
                w = mw @ bco.co
                dw = Vector((0, 0, 0))
                if b_sk == "Body_Bust_Size" and 1.12 <= w.z <= 1.28 and w.y < -0.02 and abs(w.x) < 0.14:
                    g = math.exp(-0.5 * (((w.z - 1.20) / 0.045) ** 2 + (w.x / 0.085) ** 2))
                    dw = Vector((math.copysign(0.008 * g, w.x), -0.022 * g, -0.003 * g))
                elif b_sk == "Body_Waist_Slim" and 0.97 <= w.z <= 1.14 and abs(w.x) < 0.14:
                    g = math.exp(-0.5 * ((w.z - 1.055) / 0.05) ** 2)
                    dw = Vector((-w.x * 0.12 * g, -w.y * 0.10 * g, 0.0))
                elif b_sk == "Body_Hip_Width" and 0.84 <= w.z <= 1.02 and abs(w.x) < 0.22:
                    g = math.exp(-0.5 * ((w.z - 0.93) / 0.06) ** 2)
                    dw = Vector((w.x * 0.14 * g, w.y * 0.08 * g, 0.0))
                elif b_sk == "Body_Thigh_Full" and 0.56 <= w.z <= 0.88 and abs(w.x) < 0.24:
                    g = math.exp(-0.5 * ((w.z - 0.74) / 0.10) ** 2)
                    cx = 0.077 if w.x >= 0 else -0.077
                    dw = Vector(((w.x - cx) * 0.14 * g, w.y * 0.12 * g, 0.0))
                if dw.length > 1e-6:
                    kb.data[idx].co = inv_mw @ (w + dw)

        # Sit_Chair_Drape & Lean_Desk_Drape (never deform socks/boots below w.z=0.56 on CozyKnit or CrystalIdol)
        z_min_sit = 0.56 if ("cozyknit" in obj.name.lower() or "crystalidol" in obj.name.lower()) else 0.25
        for sk_name in ("Sit_Chair_Drape", "Lean_Desk_Drape"):
            if sk_name in mesh.shape_keys.key_blocks:
                obj.shape_key_remove(mesh.shape_keys.key_blocks[sk_name])
            kb = obj.shape_key_add(name=sk_name, from_mix=False)
            for idx, bco in enumerate(basis.data):
                w = mw @ bco.co
                if sk_name == "Sit_Chair_Drape" and not is_body and z_min_sit <= w.z <= 0.96 and abs(w.x) < 0.45:
                    m_lbs = compute_lbs_matrix(idx)
                    s_bl = m_lbs @ w
                    x_u, y_u, z_u = -s_bl.x, s_bl.z, -s_bl.y
                    ramp = max(0.0, min(1.0, (0.94 - w.z) / 0.22))
                    tgt_x, tgt_y, tgt_z = x_u, y_u, z_u
                    if z_u >= -0.02:
                        if y_u > 0.616:
                            tgt_y = 0.616 + (y_u - 0.616) * 0.22
                        elif z_u < 0.285 and y_u < 0.588 and abs(x_u) < 0.145:
                            tgt_y = y_u + (0.588 - y_u) * 0.55 * ramp
                        if z_u > 0.295:
                            excess_z = z_u - 0.295
                            tgt_z = 0.295 + excess_z * 0.42
                            knee_cap_y = 0.606 - excess_z * 0.68
                            if tgt_y > knee_cap_y:
                                tgt_y = knee_cap_y + (tgt_y - knee_cap_y) * 0.18
                        if abs(x_u) > 0.142:
                            excess_x = abs(x_u) - 0.142
                            gathered_x = min(0.188, 0.142 + excess_x * 0.12)
                            tgt_x = math.copysign(abs(x_u) + (gathered_x - abs(x_u)) * ramp, x_u) if x_u != 0 else 0.0
                            side_cap_y = 0.592 - min(0.15, excess_x * 0.68) * ramp
                            if tgt_y > side_cap_y:
                                tgt_y = side_cap_y + (tgt_y - side_cap_y) * 0.20
                    else:
                        if y_u < 0.460:
                            tgt_y = 0.460
                        if z_u < -0.215:
                            tgt_z = -0.215
                        if y_u > 0.616 and w.z < 0.88:
                            tgt_y = 0.616 + (y_u - 0.616) * 0.20
                        if abs(x_u) > 0.145:
                            excess_x = abs(x_u) - 0.145
                            gathered_x = min(0.190, 0.145 + excess_x * 0.12)
                            tgt_x = math.copysign(abs(x_u) + (gathered_x - abs(x_u)) * ramp, x_u) if x_u != 0 else 0.0
                    s_target = Vector((-tgt_x, -tgt_z, tgt_y))
                    if (s_target - s_bl).length > 1e-5:
                        w_target = m_lbs.inverted() @ s_target
                        kb.data[idx].co = inv_mw @ w.lerp(w_target, ramp)
                elif sk_name == "Lean_Desk_Drape" and not is_body:
                    # Tuck front tie & pull knit/shirt cuffs snugly around wrists so ASMR hands rest cleanly
                    if 0.94 <= w.z <= 1.22 and abs(w.x) < 0.055 and w.y < -0.095:
                        ramp = max(0.0, min(1.0, (1.22 - w.z) / 0.26))
                        kb.data[idx].co = inv_mw @ (w + Vector((0.0, -0.032 * ramp, -0.010 * ramp)))
                    elif 0.44 <= abs(w.x) <= 0.53 and 1.22 <= w.z <= 1.36:
                        side_sgn = 1.0 if w.x >= 0.0 else -1.0
                        arm_ramp = max(0.0, min(1.0, (abs(w.x) - 0.44) / 0.045))
                        # Gently pull sleeve cuff 6mm proximally so Option 1 wrist/hand remains cleanly visible
                        dw_x = -side_sgn * 0.006 * arm_ramp
                        kb.data[idx].co = inv_mw @ (w + Vector((dw_x, 0.0, 0.0)))
        mesh.update()
    print(f"[Wardrobe3.0] Added Body_* + Sit_Chair_Drape + Lean_Desk_Drape onto {len(targets)} mesh(es)")


def main() -> int:
    args = parse_args()
    clear_scene_keep_addons()

    if not os.path.exists(args.input):
        print(f"ERROR: Input VRM not found: {args.input}", file=sys.stderr)
        return 1

    bpy.ops.import_scene.vrm(filepath=args.input)
    bpy.context.view_layer.update()

    arm_obj = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm_obj is None:
        print("ERROR: No Armature found", file=sys.stderr)
        return 1

    hair_obj = find_mesh_by_name("hairboots") or find_mesh_by_name("hair")
    body_obj = find_mesh_by_name("body")
    uniform_obj = find_mesh_by_name("uniform")

    skin_mat = None
    if body_obj is not None:
        skin_mat = next((s.material for s in body_obj.material_slots if s.material and "skin" in s.material.name.lower()), body_obj.material_slots[0].material)

    boots_honor = split_honor_boots_from_hair(arm_obj, hair_obj)
    calves_obj = partition_body_calves(arm_obj, body_obj)
    scoped_skins = build_scoped_body_skin_meshes(arm_obj, skin_mat) if skin_mat is not None else []
    dress_shirt_obj = build_outfit_dress_shirt(arm_obj, uniform_obj) if uniform_obj is not None else None
    cozy_knit_obj = build_outfit_cozy_knit(arm_obj)
    crystal_idol_obj = build_outfit_crystal_idol(arm_obj)
    build_modular_accessories(arm_obj)

    add_wardrobe_morphs(
        arm_obj,
        [boots_honor, calves_obj, *scoped_skins, dress_shirt_obj, cozy_knit_obj, crystal_idol_obj],
    )

    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None:
        ext.spec_version = "1.0"

    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    bpy.ops.export_scene.vrm(
        filepath=args.output,
        armature_object_name=arm_obj.name,
        ignore_warning=True,
    )
    print(f"[Wardrobe3.0] Exported Wardrobe 3.0 intermediate VRM to: {args.output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
