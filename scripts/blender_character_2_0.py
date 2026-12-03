"""
Headless Blender 5.2 Character 2.0 Refinery for Shiba Miyuki (scripts/blender_character_2_0.py).

Upgrades backups/shiba_miyuki_v1_backup.vrm into Character 2.0 geometry, rig & blendshapes:
1. Splits front bangs (`miyuki.hair_bangs`) and eyebrows+upper lashes (`miyuki.face_brow_lash`)
   for stencil/translucent bangs visibility.
2. Sculpts layered 3D hime-hair wisps, cheek-framing strands, and signature crown ahoge,
   adding dedicated VRMC_springBone chains (`J_Sec_Wisp1/2_L/R`, `J_Sec_Ahoge1/2`).
3. Sculpts concave 3D gem iris parallax dishes across Basis and all Face shape keys.
4. Adds 5 micro-expression shape keys (`cheekBlush`, `softCatSmile`, `sleepyHalfLid`,
   `curiousPout`, `yawnOpen`) plus curved anime cheek-blush decal mesh (`Miyuki_CheekBlush`).
5. Adds seated cloth corrective blendshapes (`Sit_Chair_Drape`, `Lean_Desk_Drape`) onto
   `Miyuki_Uniform`, `Miyuki_Sheer`, and `Body`.
6. Applies shape-key-safe ellipsoid-blended facial split normals (excluding lashes/brows/irises/mouth).
"""

import argparse
import math
import os
import sys

import addon_utils
import bmesh
import bpy
from mathutils import Euler, Matrix, Vector


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    parser = argparse.ArgumentParser(description="Blender 5.2 Shiba Miyuki Character 2.0 Refinery")
    parser.add_argument("--input", required=True, help="Input baseline .vrm path")
    parser.add_argument("--output", required=True, help="Intermediate upgraded .vrm path")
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


def find_mesh_by_token(token: str):
    tok = token.lower()
    for obj in bpy.data.objects:
        if obj.type == "MESH" and tok in obj.name.lower():
            return obj
    return None


def clone_mtoon_mat(src_mat, new_name: str, alpha_mode: str | None = None):
    mat = src_mat.copy()
    mat.name = new_name
    ext = getattr(mat, "vrm_addon_extension", None)
    if ext is not None and getattr(ext, "mtoon1", None) is not None and alpha_mode:
        ext.mtoon1.alpha_mode = alpha_mode
    return mat


def separate_hair_main_and_tassels(hair_obj) -> int:
    """Renames `miyuki.hair_boots` -> `miyuki.hair_main` (fixing 'boot' substring bug) and moves gold tassels/hairpins onto `miyuki.tassel_metallic`."""
    mesh = hair_obj.data
    hair_slot = None
    for idx, slot in enumerate(hair_obj.material_slots):
        if slot.material and ("hair_boots" in slot.material.name.lower() or "hair_main" in slot.material.name.lower()):
            hair_slot = idx
            slot.material.name = "miyuki.hair_main"
            ext = getattr(slot.material, "vrm_addon_extension", None)
            if ext is not None and getattr(ext, "mtoon1", None) is not None:
                ext.mtoon1.double_sided = True
            break
    if hair_slot is None:
        return 0

    src_mat = hair_obj.material_slots[hair_slot].material
    tassel_mat = clone_mtoon_mat(src_mat, "miyuki.tassel_metallic", alpha_mode="OPAQUE")
    mesh.materials.append(tassel_mat)
    tassel_slot = len(mesh.materials) - 1

    uv_layer = mesh.uv_layers.active.data if mesh.uv_layers.active else None
    moved = 0
    if uv_layer is not None:
        for poly in mesh.polygons:
            if poly.material_index != hair_slot:
                continue
            us = [uv_layer[li].uv.x for li in poly.loop_indices]
            if (sum(us) / max(1, len(us))) > 0.52:
                poly.material_index = tassel_slot
                moved += 1
    mesh.update()
    print(f"[Char2.0] Renamed hair material to 'miyuki.hair_main' and split {moved} tassel/hairpin polys into 'miyuki.tassel_metallic'")
    return moved


def split_bangs_material(hair_obj) -> int:
    """Splits front bangs polygons on Miyuki_HairBoots into `miyuki.hair_bangs`."""
    mesh = hair_obj.data
    hair_slot = None
    for idx, slot in enumerate(hair_obj.material_slots):
        if slot.material and ("hair_main" in slot.material.name.lower() or "hair_boots" in slot.material.name.lower()):
            hair_slot = idx
            break
    if hair_slot is None:
        return 0

    src_mat = hair_obj.material_slots[hair_slot].material
    bangs_mat = clone_mtoon_mat(src_mat, "miyuki.hair_bangs", alpha_mode="OPAQUE")
    ext = getattr(bangs_mat, "vrm_addon_extension", None)
    if ext is not None and getattr(ext, "mtoon1", None) is not None:
        ext.mtoon1.double_sided = True
    mesh.materials.append(bangs_mat)
    bangs_slot = len(mesh.materials) - 1

    mw = hair_obj.matrix_world
    moved = 0
    for poly in mesh.polygons:
        if poly.material_index != hair_slot:
            continue
        c = mw @ poly.center
        # Front bangs cover forehead & brow zone (Blender +Z up, -Y forward)
        if c.z > 1.445 and c.y < -0.028 and abs(c.x) < 0.095:
            poly.material_index = bangs_slot
            moved += 1
    mesh.update()
    print(f"[Char2.0] Split {moved} front bangs polys into 'miyuki.hair_bangs'")
    return moved


def split_brow_and_upper_lash_material(face_obj) -> int:
    """Splits eyebrows and upper eyelashes onto `miyuki.face_brow_lash` for bangs stencil visibility."""
    mesh = face_obj.data
    lash_slot = None
    for idx, slot in enumerate(face_obj.material_slots):
        if slot.material and "eyelash" in slot.material.name.lower():
            lash_slot = idx
            break
    if lash_slot is None:
        return 0

    src_mat = face_obj.material_slots[lash_slot].material
    brow_mat = clone_mtoon_mat(src_mat, "miyuki.face_brow_lash", alpha_mode="BLEND")
    mesh.materials.append(brow_mat)
    brow_slot = len(mesh.materials) - 1

    mw = face_obj.matrix_world
    uv_layer = mesh.uv_layers.active.data if mesh.uv_layers.active else None
    moved = 0
    for poly in mesh.polygons:
        if poly.material_index != lash_slot:
            continue
        c = mw @ poly.center
        # Compute mean Blender UV (v_blender = 1 - v_gltf)
        mean_u_bl = 0.0
        mean_v_bl = 0.0
        if uv_layer is not None:
            us = [uv_layer[li].uv.x for li in poly.loop_indices]
            vs = [uv_layer[li].uv.y for li in poly.loop_indices]
            mean_u_bl = sum(us) / max(1, len(us))
            mean_v_bl = sum(vs) / max(1, len(vs))
        # Skip floating EyeHighlight dishes (u in [0.54..0.96], v_bl in [0.52..0.72])
        if 0.54 <= mean_u_bl <= 0.96 and 0.52 <= mean_v_bl <= 0.72:
            continue
        # Eyebrows (z > 1.482) + upper eyelashes (z > 1.466, uv_v_gltf > 0.72 -> v_bl < 0.28)
        is_brow = c.z > 1.482 and c.y < -0.068
        is_upper_lash = (1.466 <= c.z <= 1.488) and (c.y < -0.072) and (mean_v_bl < 0.28)
        if is_brow or is_upper_lash:
            poly.material_index = brow_slot
            moved += 1
    mesh.update()
    print(f"[Char2.0] Split {moved} brow/upper-lash polys into 'miyuki.face_brow_lash'")
    return moved


def extract_face_submeshes_and_seal_lips(face_obj):
    """
    1. Extracts floating 3D eye highlights (`miyuki.eye_highlight`) with symmetric tapered brush-stroke UVs.
    2. Extracts inner mouth/teeth/tongue (`miyuki.mouth_interior`) out of `face_skin_iris`.
    3. Extracts sclera+iris (`miyuki.face_eye`) out of `face_skin_iris`.
    4. Seals rest lip vertices cleanly so `neutral` closes without an open slit at 0.55m.
    """
    mesh = face_obj.data
    mw = face_obj.matrix_world
    inv_mw = mw.inverted()
    uv_layer = mesh.uv_layers.active.data if mesh.uv_layers.active else None

    skin_slot = next(
        (i for i, s in enumerate(face_obj.material_slots) if s.material and "face_skin_iris" in s.material.name.lower()),
        0,
    )
    lash_slot = next(
        (i for i, s in enumerate(face_obj.material_slots) if s.material and "eyelash" in s.material.name.lower()),
        None,
    )
    brow_slot = next(
        (i for i, s in enumerate(face_obj.material_slots) if s.material and "brow_lash" in s.material.name.lower()),
        None,
    )

    # 1. Extract EyeHighlight out of eyelash / brow_lash
    hl_src_mat = face_obj.material_slots[lash_slot].material if lash_slot is not None else face_obj.material_slots[skin_slot].material
    hl_mat = clone_mtoon_mat(hl_src_mat, "miyuki.eye_highlight", alpha_mode="BLEND")
    mesh.materials.append(hl_mat)
    hl_slot = len(mesh.materials) - 1

    hl_polys = []
    if uv_layer is not None:
        for poly in mesh.polygons:
            if poly.material_index not in (lash_slot, brow_slot):
                continue
            us = [uv_layer[li].uv.x for li in poly.loop_indices]
            vs = [uv_layer[li].uv.y for li in poly.loop_indices]
            mu = sum(us) / max(1, len(us))
            mv = sum(vs) / max(1, len(vs))
            if 0.54 <= mu <= 0.96 and 0.52 <= mv <= 0.72:
                poly.material_index = hl_slot
                hl_polys.append(poly)

    # Symmetrically remap L (+X) and R (-X) EyeHighlight dishes into [0.55..0.70, 0.55..0.70] (Blender UV)
    # so both eyes share identical clean tapered anime catchlight artwork
    for side_sgn in (-1.0, 1.0):
        side_polys = [p for p in hl_polys if (mw @ p.center).x * side_sgn > 0]
        if not side_polys:
            continue
        pts = [mw @ mesh.vertices[vi].co for p in side_polys for vi in p.vertices]
        xs = [pt.x for pt in pts]
        zs = [pt.z for pt in pts]
        cx = 0.5 * (min(xs) + max(xs))
        cz = 0.5 * (min(zs) + max(zs))
        half_x = max(0.008, 0.5 * (max(xs) - min(xs)))
        half_z = max(0.008, 0.5 * (max(zs) - min(zs)))
        for p in side_polys:
            for li in p.loop_indices:
                vi = mesh.loops[li].vertex_index
                wco = mw @ mesh.vertices[vi].co
                # Local symmetric coordinates: u_sym in [-1, 1] pointing inward-to-outward identically on both eyes
                u_loc = ((wco.x - cx) * side_sgn) / half_x
                v_loc = (wco.z - cz) / half_z
                u_bl = 0.625 + 0.068 * max(-1.0, min(1.0, u_loc))
                v_bl = 0.625 + 0.068 * max(-1.0, min(1.0, v_loc))
                uv_layer[li].uv = (u_bl, v_bl)

    # 2. Extract Mouth_Interior & Face_Eye from face_skin_iris
    skin_mat = face_obj.material_slots[skin_slot].material
    mouth_mat = clone_mtoon_mat(skin_mat, "miyuki.mouth_interior", alpha_mode="OPAQUE")
    eye_mat = clone_mtoon_mat(skin_mat, "miyuki.face_eye", alpha_mode="OPAQUE")
    mesh.materials.append(mouth_mat)
    mouth_slot = len(mesh.materials) - 1
    mesh.materials.append(eye_mat)
    eye_slot = len(mesh.materials) - 1

    mouth_moved = 0
    eye_moved = 0
    if uv_layer is not None:
        for poly in mesh.polygons:
            if poly.material_index != skin_slot:
                continue
            us = [uv_layer[li].uv.x for li in poly.loop_indices]
            vs = [uv_layer[li].uv.y for li in poly.loop_indices]
            mu = sum(us) / max(1, len(us))
            mv = sum(vs) / max(1, len(vs))
            # Mouth interior / tongue / teeth: u in [0.50..0.75], v_bl in [0.25..0.50]
            if 0.50 <= mu <= 0.75 and 0.25 <= mv <= 0.50:
                poly.material_index = mouth_slot
                mouth_moved += 1
            # Sclera (u < 0.50, v_bl in [0.25..0.50]) or Iris (u >= 0.54, v_bl >= 0.75)
            elif (mu < 0.50 and 0.25 <= mv <= 0.50) or (mu >= 0.54 and mv >= 0.75):
                poly.material_index = eye_slot
                eye_moved += 1

    # 3. Seal rest lips on Basis & non-mouth shape keys so neutral shows zero white teeth slit
    skin_vert_set = set()
    for poly in mesh.polygons:
        if poly.material_index == skin_slot:
            for vi in poly.vertices:
                skin_vert_set.add(vi)

    basis_old = [v.co.copy() for v in mesh.vertices]
    lip_deltas = {}
    for vi in skin_vert_set:
        w = mw @ basis_old[vi]
        if abs(w.x) < 0.0155 and 1.4045 <= w.z <= 1.4110 and w.y < -0.108:
            x_falloff = math.exp(-0.5 * (w.x / 0.0085) ** 2)
            # Upper lip inner rim (1.40752..1.4105): nudge down -0.55mm; lower lip rim (1.4045..1.40751): nudge up +0.55mm
            if w.z >= 1.40752:
                dz = -0.00055 * x_falloff * max(0.0, min(1.0, (1.4110 - w.z) / 0.0032))
            else:
                dz = +0.00055 * x_falloff * max(0.0, min(1.0, (w.z - 1.4045) / 0.0028))
            if abs(dz) > 1e-6:
                new_co = inv_mw @ Vector((w.x, w.y, w.z + dz))
                lip_deltas[vi] = new_co - basis_old[vi]

    for vi, dco in lip_deltas.items():
        mesh.vertices[vi].co = basis_old[vi] + dco

    if mesh.shape_keys:
        basis_kb = mesh.shape_keys.key_blocks[0]
        for vi, dco in lip_deltas.items():
            basis_kb.data[vi].co = basis_old[vi] + dco
        # Apply lip seal ONLY to shape keys that leave these lip vertices unmoved (so MTH_*/yawn/smile open identically)
        for kb in mesh.shape_keys.key_blocks[1:]:
            for vi, dco in lip_deltas.items():
                if (kb.data[vi].co - basis_old[vi]).length < 1e-4:
                    kb.data[vi].co += dco

    mesh.update()
    print(f"[Char2.0] Extracted {len(hl_polys)} EyeHighlight polys, {mouth_moved} Mouth_Interior polys, {eye_moved} Face_Eye polys; sealed {len(lip_deltas)} rest lip verts")


def add_spring_bones_to_armature(arm_obj):
    """Adds dedicated secondary bones for cheek wisps (L/R) and crown ahoge, plus VRMC_springBone chains."""
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_obj.data.edit_bones

    head_eb = eb.get("J_Bip_C_Head")
    if head_eb is None:
        bpy.ops.object.mode_set(mode="OBJECT")
        return

    def make_chain(specs):
        prev = head_eb
        created = []
        for bname, hpos, tpos in specs:
            if bname in eb:
                eb.remove(eb[bname])
            b = eb.new(bname)
            b.head = Vector(hpos)
            b.tail = Vector(tpos)
            b.parent = prev
            b.use_connect = False
            prev = b
            created.append(bname)
        return created

    wisp_l = make_chain([
        ("J_Sec_Wisp1_L", (0.074, -0.070, 1.485), (0.078, -0.082, 1.385)),
        ("J_Sec_Wisp2_L", (0.078, -0.082, 1.385), (0.072, -0.092, 1.285)),
        ("J_Sec_Wisp2_L_end", (0.072, -0.092, 1.285), (0.068, -0.096, 1.230)),
    ])
    wisp_r = make_chain([
        ("J_Sec_Wisp1_R", (-0.074, -0.070, 1.485), (-0.078, -0.082, 1.385)),
        ("J_Sec_Wisp2_R", (-0.078, -0.082, 1.385), (-0.072, -0.092, 1.285)),
        ("J_Sec_Wisp2_R_end", (-0.072, -0.092, 1.285), (-0.068, -0.096, 1.230)),
    ])
    ahoge = make_chain([
        ("J_Sec_Ahoge1", (0.002, -0.015, 1.628), (-0.010, -0.020, 1.675)),
        ("J_Sec_Ahoge2", (-0.010, -0.020, 1.675), (-0.028, -0.026, 1.702)),
        ("J_Sec_Ahoge_end", (-0.028, -0.026, 1.702), (-0.044, -0.030, 1.690)),
    ])

    bpy.ops.object.mode_set(mode="OBJECT")

    # Register in VRM SpringBone1 extension
    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None and hasattr(ext, "spring_bone1"):
        sb = ext.spring_bone1
        head_cg = sb.collider_groups[3] if len(sb.collider_groups) > 3 else None

        def add_spring(name, bone_names, stiffness=1.15, drag=0.45, radius=0.016, gravity=0.18):
            sp = sb.springs.add()
            sp.vrm_name = name
            for bn in bone_names:
                j = sp.joints.add()
                j.node.bone_name = bn
                j.hit_radius = radius
                j.stiffness = stiffness
                j.drag_force = drag
                j.gravity_power = gravity
                j.gravity_dir = (0.0, 0.0, -1.0)
            if head_cg is not None:
                cg_ref = sp.collider_groups.add()
                cg_ref.collider_group_uuid = head_cg.uuid

        add_spring("HairWisp_L", wisp_l, stiffness=1.25, drag=0.48, radius=0.014, gravity=0.20)
        add_spring("HairWisp_R", wisp_r, stiffness=1.25, drag=0.48, radius=0.014, gravity=0.20)
        add_spring("HairAhoge", ahoge, stiffness=1.65, drag=0.42, radius=0.012, gravity=0.08)

    print("[Char2.0] Added J_Sec_Wisp_L/R and J_Sec_Ahoge SpringBone chains")


def _append_tapered_ribbon_strand(
    bm,
    uv_layer,
    mat_idx: int,
    pts: list[Vector],
    widths: list[float],
    thicknesses: list[float],
    u_center: float = 0.28,
):
    """Builds a smooth 6-point rounded-oval tapered 3D anime hair strand along control points."""
    rings = []
    n = len(pts)
    profile = [
        ( 1.00,  0.00),
        ( 0.55,  0.85),
        (-0.55,  0.85),
        (-1.00,  0.00),
        (-0.55, -0.85),
        ( 0.55, -0.85),
    ]
    k_cnt = len(profile)
    for i, p in enumerate(pts):
        if i == 0:
            tangent = (pts[1] - pts[0]).normalized()
        elif i == n - 1:
            tangent = (pts[-1] - pts[-2]).normalized()
        else:
            tangent = (pts[i + 1] - pts[i - 1]).normalized()

        up_hint = Vector((0.0, -1.0, 0.0)) if abs(tangent.y) < 0.9 else Vector((1.0, 0.0, 0.0))
        side = tangent.cross(up_hint)
        if side.length < 1e-5:
            side = Vector((1.0, 0.0, 0.0))
        side.normalize()
        fwd = side.cross(tangent).normalized()

        w = widths[i]
        t = thicknesses[i]
        ring = [bm.verts.new(p + side * (sx * w) + fwd * (fy * t)) for sx, fy in profile]
        rings.append(ring)

    # Connect rings with quads and tip cap (outward-facing CCW winding + normal recalc)
    created_faces = []
    for i in range(n - 1):
        r0 = rings[i]
        r1 = rings[i + 1]
        v0 = 0.36 + 0.34 * (i / max(1, n - 1))
        v1 = 0.36 + 0.34 * ((i + 1) / max(1, n - 1))
        for k in range(k_cnt):
            kn = (k + 1) % k_cnt
            try:
                f = bm.faces.new((r0[k], r1[k], r1[kn], r0[kn]))
                f.material_index = mat_idx
                f.smooth = True
                created_faces.append(f)
                for li, loop in enumerate(f.loops):
                    u_off = 0.014 if (li in (2, 3)) else -0.014
                    v_val = v0 if (li in (0, 3)) else v1
                    loop[uv_layer].uv = (u_center + u_off, v_val)
            except ValueError:
                pass

    # Smooth tapered tip vertex
    tip_pt = pts[-1] + (pts[-1] - pts[-2]).normalized() * 0.007
    tip_v = bm.verts.new(tip_pt)
    last_r = rings[-1]
    for k in range(k_cnt):
        kn = (k + 1) % k_cnt
        try:
            f = bm.faces.new((last_r[k], tip_v, last_r[kn]))
            f.material_index = mat_idx
            f.smooth = True
            created_faces.append(f)
            for loop in f.loops:
                loop[uv_layer].uv = (u_center, 0.71)
        except ValueError:
            pass

    if created_faces:
        bmesh.ops.recalc_face_normals(bm, faces=created_faces)

    return [v for r in rings for v in r] + [tip_v]


def sculpt_layered_hair_wisps_and_ahoge(hair_obj):
    """Adds layered 3D hime cheek-framing wisps, center-part bang infill, behind-ear nape strands, and crown ahoge."""
    mesh = hair_obj.data
    hair_slot = next(
        (i for i, s in enumerate(hair_obj.material_slots) if s.material and ("hair_main" in s.material.name.lower() or "hair_boots" in s.material.name.lower())),
        0,
    )
    bangs_slot = next(
        (i for i, s in enumerate(hair_obj.material_slots) if s.material and "hair_bangs" in s.material.name.lower()),
        hair_slot,
    )

    bm = bmesh.new()
    bm.from_mesh(mesh)
    uv_layer = bm.loops.layers.uv.verify()
    deform_layer = bm.verts.layers.deform.verify()

    inv_mw = hair_obj.matrix_world.inverted()

    def to_local_pts(world_pts):
        return [inv_mw @ Vector(p) for p in world_pts]

    def assign_weights(verts, bone_weights_fn):
        for v in verts:
            wco = hair_obj.matrix_world @ v.co
            for bname, w in bone_weights_fn(wco).items():
                if w <= 0.0:
                    continue
                vg = hair_obj.vertex_groups.get(bname) or hair_obj.vertex_groups.new(name=bname)
                v[deform_layer][vg.index] = w

    # 1. Layered center-part infill strands bridging the z = 1.56m inverted-V hairline gap
    center_infill_specs = [
        (-0.015, -0.107, -0.016, -0.126, 1.508, 0.0105, "J_Sec_Hair_BangR"),
        (-0.006, -0.106, -0.006, -0.127, 1.514, 0.0115, "J_Sec_Hair_BangR"),
        ( 0.002, -0.105,  0.002, -0.127, 1.512, 0.0130, "J_Sec_Hair_BangL"),
        ( 0.010, -0.106,  0.010, -0.126, 1.510, 0.0120, "J_Sec_Hair_BangL"),
        ( 0.017, -0.108,  0.018, -0.125, 1.505, 0.0100, "J_Sec_Hair_BangL"),
    ]
    for x0, y0, x1, y1, z_end, w_top, bname in center_infill_specs:
        pts = to_local_pts([
            (x0, y0 + 0.012, 1.612),
            (0.6 * x0 + 0.4 * x1, y0 - 0.014, 1.580),
            (x1, y1 + 0.001, 1.544),
            (x1 * 1.03, y1, z_end),
        ])
        vs = _append_tapered_ribbon_strand(
            bm, uv_layer, bangs_slot, pts,
            widths=[w_top, w_top * 0.85, w_top * 0.48, 0.0011],
            thicknesses=[0.0032, 0.0028, 0.0018, 0.0007],
            u_center=0.25,
        )
        assign_weights(vs, lambda wco, bn=bname: {
            "J_Bip_C_Head": max(0.0, min(1.0, (wco.z - 1.525) / 0.065)),
            bn: 1.0 - max(0.0, min(1.0, (wco.z - 1.525) / 0.065)),
        })

    # 2. Six feathered forehead bang wisps (thin delicate strands filling bang intervals above brows)
    bang_specs = [
        (-0.044, -0.112, -0.048, -0.123, 1.496, "J_Sec_Hair_BangR"),
        (-0.019, -0.121, -0.021, -0.130, 1.504, "J_Sec_Hair_BangR"),
        (-0.002, -0.125,  0.001, -0.132, 1.508, "J_Sec_Hair_BangL"),
        ( 0.019, -0.121,  0.021, -0.130, 1.502, "J_Sec_Hair_BangL"),
        ( 0.044, -0.112,  0.049, -0.123, 1.494, "J_Sec_Hair_BangL"),
        ( 0.062, -0.098,  0.066, -0.111, 1.482, "J_Sec_Hair_BangL"),
    ]
    for x0, y0, x1, y1, z_end, bname in bang_specs:
        pts = to_local_pts([
            (x0, y0 + 0.010, 1.585),
            (0.5 * (x0 + x1), y0, 1.552),
            (x1, y1 + 0.003, 1.522),
            (x1 * 1.02, y1, z_end),
        ])
        vs = _append_tapered_ribbon_strand(
            bm, uv_layer, bangs_slot, pts,
            widths=[0.0042, 0.0036, 0.0023, 0.0009],
            thicknesses=[0.0022, 0.0019, 0.0014, 0.0006],
            u_center=0.25,
        )
        assign_weights(vs, lambda wco, bn=bname: {
            "J_Bip_C_Head": max(0.0, min(1.0, (wco.z - 1.51) / 0.07)),
            bn: 1.0 - max(0.0, min(1.0, (wco.z - 1.51) / 0.07)),
        })

    # 3. Eight cheek-framing hime-hair wisps + 4 behind-ear nape infill strands
    for side in (-1.0, 1.0):
        b1 = "J_Sec_Wisp1_L" if side > 0 else "J_Sec_Wisp1_R"
        b2 = "J_Sec_Wisp2_L" if side > 0 else "J_Sec_Wisp2_R"
        side_strands = [
            # (x_top, y_top, x_mid, y_mid, x_bot, y_bot, z_bot, w_scale)
            (0.078, -0.056, 0.082, -0.082, 0.066, -0.096, 1.245, 1.0),
            (0.086, -0.044, 0.090, -0.072, 0.076, -0.088, 1.285, 0.85),
            (0.070, -0.068, 0.074, -0.090, 0.058, -0.100, 1.335, 0.72),
            (0.094, -0.032, 0.096, -0.058, 0.085, -0.076, 1.215, 0.90),
            # Behind-ear nape curtain strands sealing side profile ear gap
            (0.072,  0.006, 0.082,  0.014, 0.074,  0.018, 1.335, 1.65),
            (0.062,  0.022, 0.072,  0.032, 0.064,  0.036, 1.320, 1.70),
        ]
        for xt, yt, xm, ym, xb, yb, zb, ws in side_strands:
            pts = to_local_pts([
                (side * xt, yt, 1.525),
                (side * xm, ym, 1.425),
                (side * (0.55 * xm + 0.45 * xb), 0.5 * (ym + yb), 0.5 * (1.425 + zb)),
                (side * xb, yb, zb),
            ])
            vs = _append_tapered_ribbon_strand(
                bm, uv_layer, hair_slot, pts,
                widths=[0.0065 * ws, 0.0055 * ws, 0.0034 * ws, 0.0011 * ws],
                thicknesses=[0.0030 * ws, 0.0026 * ws, 0.0018 * ws, 0.0008 * ws],
                u_center=0.32,
            )
            assign_weights(vs, lambda wco, b1n=b1, b2n=b2: (
                {"J_Bip_C_Head": 1.0} if wco.z > 1.48
                else ({b1n: 0.7, "J_Bip_C_Head": 0.3} if wco.z > 1.38 else {b2n: 0.85, b1n: 0.15})
            ))

    # 3. Signature crown ahoge
    ahoge_pts = to_local_pts([
        ( 0.002, -0.014, 1.622),
        (-0.004, -0.018, 1.652),
        (-0.014, -0.022, 1.674),
        (-0.028, -0.025, 1.682),
        (-0.042, -0.027, 1.668),
    ])
    ahoge_vs = _append_tapered_ribbon_strand(
        bm, uv_layer, hair_slot, ahoge_pts,
        widths=[0.0052, 0.0044, 0.0034, 0.0022, 0.0010],
        thicknesses=[0.0030, 0.0026, 0.0020, 0.0014, 0.0006],
        u_center=0.22,
    )
    assign_weights(ahoge_vs, lambda wco: (
        {"J_Bip_C_Head": 0.65, "J_Sec_Ahoge1": 0.35} if wco.z < 1.65
        else ({"J_Sec_Ahoge1": 0.55, "J_Sec_Ahoge2": 0.45} if wco.z < 1.68 else {"J_Sec_Ahoge2": 1.0})
    ))

    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    print("[Char2.0] Sculpted 6 bang wisps, 8 hime framing strands, and crown ahoge")


def sculpt_concave_gem_irises(face_obj):
    """Pushes left and right iris interiors into smooth concave 3D gem dishes across Basis & all shape keys."""
    mesh = face_obj.data
    mw = face_obj.matrix_world
    inv_mw = mw.inverted()

    # Find iris vertices belonging to material slot 0 (`miyuki.face_skin_iris`) in eye sockets
    iris_slot = next(
        (i for i, s in enumerate(face_obj.material_slots) if s.material and "face_skin_iris" in s.material.name.lower()),
        0,
    )
    iris_vert_set = set()
    for p in mesh.polygons:
        if p.material_index != iris_slot:
            continue
        c = mw @ p.center
        # Iris discs sit at x in [±0.021, ±0.050], z in [1.450, 1.486], y in [-0.100, -0.080]
        if (0.021 <= abs(c.x) <= 0.050) and (1.450 <= c.z <= 1.486) and (-0.100 <= c.y <= -0.079):
            for vi in p.vertices:
                iris_vert_set.add(vi)

    if not iris_vert_set:
        print("[Char2.0] Warning: no iris vertices found for concave gem sculpting")
        return 0

    # Separate left (+X) and right (-X) iris centers
    deltas = {}
    for sign in (-1.0, 1.0):
        side_vs = [vi for vi in iris_vert_set if (mw @ mesh.vertices[vi].co).x * sign > 0]
        if not side_vs:
            continue
        wpts = [mw @ mesh.vertices[vi].co for vi in side_vs]
        cx = sum(p.x for p in wpts) / len(wpts)
        cz = sum(p.z for p in wpts) / len(wpts)
        max_r = max(math.hypot(p.x - cx, p.z - cz) for p in wpts)
        max_r = max(max_r, 0.010)
        for vi in side_vs:
            wco = mw @ mesh.vertices[vi].co
            r_norm = min(1.0, math.hypot(wco.x - cx, wco.z - cz) / max_r)
            if r_norm < 0.94:
                # Smooth parabolic gem recess (+Y is inward into head in Blender)
                depth = 0.0044 * ((1.0 - r_norm * r_norm) ** 1.35)
                new_local = inv_mw @ Vector((wco.x, wco.y + depth, wco.z))
                deltas[vi] = new_local - mesh.vertices[vi].co

    for vi, dv in deltas.items():
        mesh.vertices[vi].co += dv
    if mesh.shape_keys:
        for kb in mesh.shape_keys.key_blocks:
            for vi, dv in deltas.items():
                kb.data[vi].co += dv
    mesh.update()
    print(f"[Char2.0] Sculpted concave 3D gem iris parallax on {len(deltas)} vertices")
    return len(deltas)


def add_face_micro_expressions_and_blush_decal(arm_obj, face_obj):
    """Adds 5 micro-expression shape keys onto Face + dedicated Miyuki_CheekBlush decal mesh."""
    mesh = face_obj.data
    mw = face_obj.matrix_world
    inv_mw = mw.inverted()

    if mesh.shape_keys is None:
        face_obj.shape_key_add(name="Basis", from_mix=False)

    basis = mesh.shape_keys.key_blocks[0]

    def add_sculpt_key(name: str, delta_fn):
        if name in mesh.shape_keys.key_blocks:
            face_obj.shape_key_remove(mesh.shape_keys.key_blocks[name])
        kb = face_obj.shape_key_add(name=name, from_mix=False)
        for idx, bco in enumerate(basis.data):
            wco = mw @ bco.co
            dw = delta_fn(idx, wco)
            if dw is not None and dw.length > 1e-6:
                kb.data[idx].co = inv_mw @ (wco + dw)

    # 1. cheekBlush (warm subtle cheek puff on Face; visible rosy decal is on Miyuki_CheekBlush)
    def d_cheek_blush(_, w):
        if 1.422 <= w.z <= 1.456 and 0.025 <= abs(w.x) <= 0.056 and w.y < -0.088:
            cx = 0.040 if w.x > 0 else -0.040
            g = math.exp(-0.5 * (((w.x - cx) / 0.012) ** 2 + ((w.z - 1.438) / 0.009) ** 2))
            return Vector((0.0, -0.0012 * g, 0.0))
        return None

    # 2. softCatSmile (:3 gentle upturned mouth corners + softened eye lower rim)
    def d_cat_smile(_, w):
        dw = Vector((0.0, 0.0, 0.0))
        if 1.398 <= w.z <= 1.424 and abs(w.x) <= 0.022 and w.y < -0.075:
            ax = abs(w.x)
            # Lift corners, dip center slightly for cute cat-smile curve
            corner_lift = 0.0028 * math.exp(-0.5 * ((ax - 0.011) / 0.005) ** 2)
            center_dip = -0.0010 * math.exp(-0.5 * (ax / 0.004) ** 2)
            dw.z += corner_lift + center_dip
            dw.y += -0.0008 * math.exp(-0.5 * (ax / 0.014) ** 2)
        if 1.450 <= w.z <= 1.464 and 0.018 <= abs(w.x) <= 0.055 and w.y < -0.080:
            dw.z += 0.0016
        return dw

    # 3. sleepyHalfLid (lower upper lashes/lids + relaxed brow droop)
    def d_sleepy_half_lid(_, w):
        dw = Vector((0.0, 0.0, 0.0))
        if 1.468 <= w.z <= 1.492 and 0.016 <= abs(w.x) <= 0.064 and w.y < -0.074:
            ramp = max(0.0, min(1.0, (w.z - 1.468) / 0.016))
            dw.z += -0.0085 * ramp
            dw.y += -0.0015 * ramp
        elif 1.492 < w.z <= 1.522 and 0.016 <= abs(w.x) <= 0.068 and w.y < -0.074:
            dw.z += -0.0022
        return dw

    # 4. curiousPout (puffed cheeks + pinched lip pout + slight curious brow lift on L)
    def d_curious_pout(_, w):
        dw = Vector((0.0, 0.0, 0.0))
        if 1.404 <= w.z <= 1.445 and 0.022 <= abs(w.x) <= 0.056 and w.y < -0.080:
            cx = 0.038 if w.x > 0 else -0.038
            g = math.exp(-0.5 * (((w.x - cx) / 0.012) ** 2 + ((w.z - 1.424) / 0.011) ** 2))
            dw.x += math.copysign(0.0026 * g, w.x)
            dw.y += -0.0032 * g
        if 1.398 <= w.z <= 1.422 and abs(w.x) <= 0.018 and w.y < -0.076:
            dw.x += -w.x * 0.18
            dw.y += -0.0032
            dw.z += 0.0012
        if w.x > 0.015 and 1.486 <= w.z <= 1.522 and w.y < -0.076:
            dw.z += 0.0024
        return dw

    # 5. yawnOpen (clean anime open-O yawn derived from VRoid MTH_O + MTH_A + sleepy lid droop)
    mth_o_kb = mesh.shape_keys.key_blocks.get("Face.M_F00_000_00_Fcl_MTH_O")
    mth_a_kb = mesh.shape_keys.key_blocks.get("Face.M_F00_000_00_Fcl_MTH_A")

    def d_yawn_open(idx, w):
        dw = Vector((0.0, 0.0, 0.0))
        if mth_o_kb is not None:
            dw += (mw @ mth_o_kb.data[idx].co - w) * 1.12
        if mth_a_kb is not None:
            dw += (mw @ mth_a_kb.data[idx].co - w) * 0.25
        if 1.468 <= w.z <= 1.492 and 0.016 <= abs(w.x) <= 0.064 and w.y < -0.074:
            ramp = max(0.0, min(1.0, (w.z - 1.468) / 0.016))
            dw.z += -0.0068 * ramp
        return dw

    add_sculpt_key("cheekBlush", d_cheek_blush)
    add_sculpt_key("softCatSmile", d_cat_smile)
    add_sculpt_key("sleepyHalfLid", d_sleepy_half_lid)
    add_sculpt_key("curiousPout", d_curious_pout)
    add_sculpt_key("yawnOpen", d_yawn_open)

    # Build curved cheek blush overlay decal (`Miyuki_CheekBlush`) skinned to J_Bip_C_Head
    old_blush = bpy.data.objects.get("Miyuki_CheekBlush")
    if old_blush is not None:
        bpy.data.objects.remove(old_blush, do_unlink=True)

    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.verify()
    for side in (-1.0, 1.0):
        # 4x3 curved patch hovering on the cheek surface
        nx, nz = 5, 4
        grid = []
        for iz in range(nz):
            row = []
            tz = iz / (nz - 1)
            z = 1.430 + tz * 0.018
            for ix in range(nx):
                tx = ix / (nx - 1)
                x = side * (0.027 + tx * 0.026)
                # Follow curved cheek contour
                y = -0.1015 + 0.0065 * ((tx - 0.35) ** 2) + 0.003 * ((tz - 0.5) ** 2)
                row.append(bm.verts.new((x, y, z)))
            grid.append(row)
        for iz in range(nz - 1):
            for ix in range(nx - 1):
                v00 = grid[iz][ix]
                v10 = grid[iz][ix + 1]
                v11 = grid[iz + 1][ix + 1]
                v01 = grid[iz + 1][ix]
                verts = (v00, v10, v11, v01) if side > 0 else (v10, v00, v01, v11)
                f = bm.faces.new(verts)
                f.smooth = True
                uvs = [(ix / (nx - 1), iz / (nz - 1)), ((ix + 1) / (nx - 1), iz / (nz - 1)),
                       ((ix + 1) / (nx - 1), (iz + 1) / (nz - 1)), (ix / (nx - 1), (iz + 1) / (nz - 1))]
                if side < 0:
                    uvs = [uvs[1], uvs[0], uvs[3], uvs[2]]
                for li, loop in enumerate(f.loops):
                    loop[uv_layer].uv = uvs[li]

    blush_mesh = bpy.data.meshes.new("Miyuki_CheekBlush")
    bm.to_mesh(blush_mesh)
    bm.free()

    blush_obj = bpy.data.objects.new("Miyuki_CheekBlush", blush_mesh)
    bpy.context.collection.objects.link(blush_obj)

    mat = bpy.data.materials.new(name="miyuki.cheek_blush")
    mat.use_nodes = True
    ext = getattr(mat, "vrm_addon_extension", None)
    if ext is not None and hasattr(ext, "mtoon1"):
        m1 = ext.mtoon1
        m1.enabled = True
        m1.alpha_mode = "BLEND"
        m1.pbr_metallic_roughness.base_color_factor = (1.0, 0.58, 0.64, 0.85)
        mtoon = m1.extensions.vrmc_materials_mtoon
        mtoon.shade_color_factor = (0.96, 0.50, 0.56)
        mtoon.outline_width_mode = "none"
        mtoon.outline_width_factor = 0.0
    blush_obj.data.materials.append(mat)

    # In Basis: collapse blush patches to tiny specks tucked just 1.0mm behind skin so linear
    # blending emerges cleanly onto the cheek surface even at 0.25..0.65 weight.
    blush_obj.shape_key_add(name="Basis", from_mix=False)
    kb_vis = blush_obj.shape_key_add(name="cheekBlush", from_mix=False)
    left_pts = [v.co.copy() for v in blush_mesh.vertices if v.co.x > 0]
    right_pts = [v.co.copy() for v in blush_mesh.vertices if v.co.x <= 0]
    lc = sum(left_pts, Vector((0, 0, 0))) / max(1, len(left_pts))
    rc = sum(right_pts, Vector((0, 0, 0))) / max(1, len(right_pts))
    for i, v in enumerate(blush_mesh.vertices):
        orig = v.co.copy()
        ctr = lc if orig.x > 0 else rc
        kb_vis.data[i].co = Vector((orig.x, orig.y - 0.0014, orig.z))
        collapsed = ctr + (orig - ctr) * 0.04 + Vector((0.0, 0.0012, 0.0))
        blush_mesh.shape_keys.key_blocks[0].data[i].co = collapsed
        v.co = collapsed
    blush_mesh.update()

    # Skin 100% to J_Bip_C_Head
    blush_obj.parent = arm_obj
    mod = blush_obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj
    vg = blush_obj.vertex_groups.new(name="J_Bip_C_Head")
    vg.add(list(range(len(blush_mesh.vertices))), 1.0, "REPLACE")
    print("[Char2.0] Added 5 Face micro-expressions and Miyuki_CheekBlush decal mesh")


def add_seated_cloth_corrective_morphs(arm_obj):
    """Adds exact LBS-inverted `Sit_Chair_Drape` and `Lean_Desk_Drape` onto Miyuki_Uniform, Miyuki_Sheer, and Body."""
    # Compute seated bone delta matrices in armature/world space:
    # Hips drop -0.370m Z (up) and +0.10m Y (back), UpperLeg -87 deg X (forward), LowerLeg +87 deg X (down).
    rest_mats = {}
    posed_mats = {}
    arm_mw = arm_obj.matrix_world
    arm_inv = arm_mw.inverted()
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
            rel = p_rest.inverted() @ get_rest(b)
            m = p_posed @ rel

        bname = b.name
        if bname == "J_Bip_C_Hips":
            m = Matrix.Translation((0.0, 0.10, -0.370)) @ m
        elif bname in ("J_Bip_L_UpperLeg", "J_Bip_R_UpperLeg"):
            piv = m.translation.copy()
            rot = Matrix.Rotation(math.radians(-87.0), 4, "X")
            m = Matrix.Translation(piv) @ rot @ Matrix.Translation(-piv) @ m
        elif bname in ("J_Bip_L_LowerLeg", "J_Bip_R_LowerLeg"):
            piv = m.translation.copy()
            rot = Matrix.Rotation(math.radians(87.0), 4, "X")
            m = Matrix.Translation(piv) @ rot @ Matrix.Translation(-piv) @ m

        posed_mats[bname] = m
        return m

    delta_mats = {}
    for b in bones:
        delta_mats[b.name] = get_posed(b) @ get_rest(b).inverted()

    targets = [o for o in bpy.data.objects if o.type == "MESH" and any(
        tok in o.name.lower() for tok in ("uniform", "sheer", "body")
    )]
    for obj in targets:
        mesh = obj.data
        if mesh.shape_keys is None:
            obj.shape_key_add(name="Basis", from_mix=False)
        basis = mesh.shape_keys.key_blocks[0]
        mw = obj.matrix_world
        inv_mw = mw.inverted()
        is_body = "body" in obj.name.lower()
        vg_names = {vg.index: vg.name for vg in obj.vertex_groups}

        def compute_lbs_matrix(vert_idx: int) -> Matrix:
            v = mesh.vertices[vert_idx]
            if not v.groups:
                return Matrix.Identity(4)
            m_acc = Matrix(((0, 0, 0, 0), (0, 0, 0, 0), (0, 0, 0, 0), (0, 0, 0, 0)))
            w_sum = 0.0
            for g in v.groups:
                bn = vg_names.get(g.group)
                dm = delta_mats.get(bn)
                if dm is not None and g.weight > 1e-5:
                    m_acc += dm * g.weight
                    w_sum += g.weight
            if w_sum <= 1e-5:
                return Matrix.Identity(4)
            if abs(w_sum - 1.0) > 1e-4:
                m_acc = m_acc * (1.0 / w_sum)
            return m_acc

        arm_axes = {}
        for side_sgn in (-1.0, 1.0):
            pts_side = []
            for bco in basis.data:
                w0 = mw @ bco.co
                if 0.34 <= side_sgn * w0.x <= 0.44 and 1.18 <= w0.z <= 1.40:
                    pts_side.append((w0.y, w0.z))
            if pts_side:
                arm_axes[side_sgn] = (
                    sum(p[0] for p in pts_side) / len(pts_side),
                    sum(p[1] for p in pts_side) / len(pts_side),
                )

        bone_arm_segs = {}
        for side_sgn, b_lo_name, b_ha_name in (
            (-1.0, "J_Bip_L_LowerArm", "J_Bip_L_Hand"),
            (1.0, "J_Bip_R_LowerArm", "J_Bip_R_Hand"),
        ):
            b_lo = bones.get(b_lo_name)
            b_ha = bones.get(b_ha_name)
            if b_lo is not None and b_ha is not None:
                p0 = arm_mw @ b_lo.head_local
                p1 = arm_mw @ b_ha.head_local
                bone_arm_segs[side_sgn] = (p0, p1)

        def get_arm_axis_yz(side_sgn: float, wx: float, wy: float, wz: float) -> tuple[float, float]:
            seg = bone_arm_segs.get(side_sgn)
            if seg is not None:
                p0, p1 = seg
                dx = p1.x - p0.x
                if abs(dx) > 1e-5:
                    t_seg = max(0.0, min(1.2, (wx - p0.x) / dx))
                    return (p0.y + (p1.y - p0.y) * t_seg, p0.z + (p1.z - p0.z) * t_seg)
            return arm_axes.get(side_sgn, (wy, wz))

        for sk_name in ("Sit_Chair_Drape", "Lean_Desk_Drape"):
            if sk_name in mesh.shape_keys.key_blocks:
                obj.shape_key_remove(mesh.shape_keys.key_blocks[sk_name])
            kb = obj.shape_key_add(name=sk_name, from_mix=False)

            for idx, bco in enumerate(basis.data):
                w = mw @ bco.co
                if sk_name == "Sit_Chair_Drape" and not is_body and 0.08 <= w.z <= 0.94 and abs(w.x) < 0.65:
                    m_lbs = compute_lbs_matrix(idx)
                    s_bl = m_lbs @ w
                    # Convert seated Blender pos to Unity coords: x_u=-s_bl.x, y_u=s_bl.z, z_u=-s_bl.y
                    x_u, y_u, z_u = -s_bl.x, s_bl.z, -s_bl.y
                    ramp = max(0.0, min(1.0, (0.92 - w.z) / 0.28))

                    tgt_x, tgt_y, tgt_z = x_u, y_u, z_u
                    if z_u >= -0.02:
                        # Front / side lap drape: keep smoothly over thighs [0.595..0.635] & well below desk (0.675),
                        # using monotonic compression (positive slope) so outer white skirt stays strictly above inner pleats.
                        if y_u > 0.616:
                            tgt_y = 0.616 + (y_u - 0.616) * 0.22
                        elif z_u < 0.285 and y_u < 0.588 and abs(x_u) < 0.145:
                            tgt_y = y_u + (0.588 - y_u) * 0.55 * ramp
                        # Drape knee hem cleanly clear in front of posed knees (z_u ~ 0.295, y_u ~ 0.605)
                        if z_u > 0.295:
                            excess_z = z_u - 0.295
                            tgt_z = 0.295 + excess_z * 0.42
                            knee_cap_y = 0.606 - excess_z * 0.68
                            if tgt_y > knee_cap_y:
                                tgt_y = knee_cap_y + (tgt_y - knee_cap_y) * 0.18
                        # Gather lateral sheer/skirt wings tightly inward toward thighs/chair
                        if abs(x_u) > 0.138:
                            excess_x = abs(x_u) - 0.138
                            gathered_x = min(0.185, 0.138 + excess_x * 0.12)
                            tgt_x = math.copysign(abs(x_u) + (gathered_x - abs(x_u)) * ramp, x_u) if x_u != 0 else 0.0
                            side_cap_y = 0.592 - min(0.16, excess_x * 0.72) * ramp
                            if tgt_y > side_cap_y:
                                tgt_y = side_cap_y + (tgt_y - side_cap_y) * 0.20
                    else:
                        # Back / seat drape: rest cleanly above chair cushion (0.45m) & clear backrest (-0.23m)
                        if y_u < 0.460:
                            tgt_y = 0.460
                        if z_u < -0.215:
                            tgt_z = -0.215
                        if y_u > 0.616 and w.z < 0.88:
                            tgt_y = 0.616 + (y_u - 0.616) * 0.20
                        # Gather rear lateral sheer wings neatly inside chair seat edges
                        if abs(x_u) > 0.145:
                            excess_x = abs(x_u) - 0.145
                            gathered_x = min(0.190, 0.145 + excess_x * 0.12)
                            tgt_x = math.copysign(abs(x_u) + (gathered_x - abs(x_u)) * ramp, x_u) if x_u != 0 else 0.0
                            rear_cap_y = 0.576 - min(0.14, excess_x * 0.52) * ramp
                            if tgt_y > rear_cap_y:
                                tgt_y = rear_cap_y + (tgt_y - rear_cap_y) * 0.20

                    s_target = Vector((-tgt_x, -tgt_z, tgt_y))
                    if (s_target - s_bl).length > 1e-5:
                        w_target = m_lbs.inverted() @ s_target
                        # Smooth blend near waist boundary (0.86..0.94)
                        w_blend = w.lerp(w_target, ramp)
                        kb.data[idx].co = inv_mw @ w_blend
                elif sk_name == "Lean_Desk_Drape" and not is_body:
                    # Front tie gently falls forward without intersecting torso/desk,
                    # and flared forearm cuffs/lace relax inward & pull back slightly along the wrist so fingers emerge cleanly.
                    is_sheer = "sheer" in obj.name.lower()
                    if 0.94 <= w.z <= 1.22 and abs(w.x) < 0.055 and w.y < -0.095:
                        ramp = max(0.0, min(1.0, (1.22 - w.z) / 0.26))
                        dw = Vector((0.0, -0.035 * ramp, -0.012 * ramp))
                        kb.data[idx].co = inv_mw @ (w + dw)
                    elif is_sheer and 0.48 <= abs(w.x) <= 0.64 and 1.14 <= w.z <= 1.44:
                        side_sgn = 1.0 if w.x >= 0.0 else -1.0
                        arm_ramp = max(0.0, min(1.0, (abs(w.x) - 0.485) / 0.045))
                        y_c, z_c = get_arm_axis_yz(side_sgn, w.x, w.y, w.z)
                        rv_y = w.y - y_c
                        rv_z = w.z - z_c
                        r_len = math.hypot(rv_y, rv_z)
                        cuff_start_x = 0.506
                        dw_x = 0.0
                        if abs(w.x) > cuff_start_x:
                            excess_x = abs(w.x) - cuff_start_x
                            # Pull cuff back to ~0.548 (0.554 at 0.85 weight), staying distal to J_Bip_Hand (0.541)
                            # so hand downward pitch bends the lace smoothly instead of flipping behind the wrist pivot.
                            new_abs_x = cuff_start_x + excess_x * 0.50
                            dw_x = side_sgn * new_abs_x - w.x
                        if r_len > 0.032:
                            target_r = 0.032 + (r_len - 0.032) * (1.0 - 0.86 * arm_ramp)
                            if rv_z < -0.012:
                                target_r = min(target_r, 0.030)
                            scale = target_r / r_len
                            dw_y = (y_c + rv_y * scale) - w.y
                            z_bias = (0.005 if rv_z < -0.012 else -0.002) * arm_ramp
                            dw_z = (z_c + rv_z * scale) - w.z + z_bias
                        else:
                            dw_y = 0.0
                            dw_z = 0.0
                        kb.data[idx].co = inv_mw @ (w + Vector((dw_x, dw_y, dw_z)))
                    elif not is_sheer and 0.40 <= abs(w.x) <= 0.64 and 1.14 <= w.z <= 1.44:
                        arm_ramp = max(0.0, min(1.0, (abs(w.x) - 0.40) / 0.08))
                        side_sgn = 1.0 if w.x >= 0.0 else -1.0
                        y_c, z_c = get_arm_axis_yz(side_sgn, w.x, w.y, w.z)
                        rv_y = w.y - y_c
                        rv_z = w.z - z_c
                        r_len = math.hypot(rv_y, rv_z)
                        if r_len > 0.028:
                            relax = 0.22 * arm_ramp
                            target_r = max(0.030, r_len * (1.0 - relax))
                            if rv_z < -0.012:
                                target_r = min(target_r, 0.028)
                            scale = target_r / r_len
                            dw_y = (y_c + rv_y * scale) - w.y
                            z_bias = 0.004 * arm_ramp if rv_z < -0.012 else 0.0
                            dw_z = (z_c + rv_z * scale) - w.z + z_bias
                            kb.data[idx].co = inv_mw @ (w + Vector((0.0, dw_y, dw_z)))

        mesh.update()
        print(f"[Char2.0] Added LBS-exact Sit_Chair_Drape & Lean_Desk_Drape onto '{obj.name}'")


def upgrade_body_hands_atlas_and_nails(arm_obj, body_obj):
    """
    1. Lofts thin curved 3D fingernail plates on all 10 distal phalanges onto `miyuki.body_nails`.
    2. Unpacks all Body.baked UV islands onto a non-overlapping 2K atlas layout (25x+ texel boost on hands/fingers).
    3. Adds corrective finger/wrist bend shape keys (`Finger_Bend_Correct_L`, `Finger_Bend_Correct_R`).
    """
    mesh = body_obj.data
    mw = body_obj.matrix_world
    inv_mw = mw.inverted()

    skin_slot = 0
    src_mat = body_obj.material_slots[skin_slot].material
    src_mat.name = "miyuki.body_skin"
    nail_mat = clone_mtoon_mat(src_mat, "miyuki.body_nails", alpha_mode="OPAQUE")
    mesh.materials.append(nail_mat)
    nail_slot = len(mesh.materials) - 1

    # Remember existing shape key deltas relative to Basis before topology edit
    old_sk_names = []
    if mesh.shape_keys:
        old_sk_names = [kb.name for kb in mesh.shape_keys.key_blocks[1:]]

    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.verify()
    deform_layer = bm.verts.layers.deform.verify()

    # Connected components via vertex adjacency
    seen = set()
    comps = []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack = [v]
        seen.add(v.index)
        comp = []
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for e in cur.link_edges:
                nb = e.other_vert(cur)
                if nb.index not in seen:
                    seen.add(nb.index)
                    stack.append(nb)
        comps.append(comp)

    # Classify components and loft 3D fingernail plates on the 10 nail islands
    classified = []
    for comp in comps:
        wpts = [mw @ v.co for v in comp]
        cen = sum(wpts, Vector((0, 0, 0))) / max(1, len(wpts))
        n = len(comp)
        comp_set = {v.index for v in comp}
        cfaces = [f for f in bm.faces if all(v.index in comp_set for v in f.verts)]

        is_nail = (40 <= n <= 60) and (abs(cen.x) > 0.55) and (1.20 < cen.z < 1.36)
        if is_nail:
            # Compute outward dorsal normal and distal tangent
            mean_n = Vector((0.0, 0.0, 0.0))
            for f in cfaces:
                mean_n += f.normal
            if mean_n.length < 1e-6:
                mean_n = Vector((0.0, 0.0, 1.0))
            mean_n.normalize()
            # Ensure normal points dorsally/upward (+Z or -Y for thumb)
            if cen.y < -0.055:
                if mean_n.y > 0.0:
                    mean_n = -mean_n
            else:
                if mean_n.z < 0.0:
                    mean_n = -mean_n

            # Dome top surface outward (+0.45mm rim, +0.62mm center) and build tucked rim skirt
            xs = [p.x for p in wpts]
            ys = [p.y for p in wpts]
            zs = [p.z for p in wpts]
            rad = max(0.004, 0.5 * max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))

            # Identify boundary edges before mutating
            boundary_edges = []
            for f in cfaces:
                for e in f.edges:
                    if sum(1 for lf in e.link_faces if lf in cfaces) == 1:
                        boundary_edges.append(e)

            b_verts = sorted({v for e in boundary_edges for v in e.verts}, key=lambda v: v.index)
            skirt_map = {}
            for bv in b_verts:
                wco = mw @ bv.co
                sv = bm.verts.new(inv_mw @ (wco - mean_n * 0.00018))
                for k, wval in bv[deform_layer].items():
                    sv[deform_layer][k] = wval
                skirt_map[bv.index] = sv

            # Dome the nail top vertices
            for v in comp:
                wco = mw @ v.co
                d_norm = min(1.0, (wco - cen).length / rad)
                lift = 0.00042 + 0.00022 * max(0.0, 1.0 - d_norm * d_norm)
                v.co = inv_mw @ (wco + mean_n * lift)

            # Build skirt side quads & assign nail material
            skirt_faces = []
            for e in boundary_edges:
                v0, v1 = e.verts[0], e.verts[1]
                s0, s1 = skirt_map[v0.index], skirt_map[v1.index]
                try:
                    sf = bm.faces.new((v0, v1, s1, s0))
                    sf.smooth = True
                    sf.material_index = nail_slot
                    skirt_faces.append(sf)
                except ValueError:
                    pass
            for f in cfaces:
                f.smooth = True
                f.material_index = nail_slot

            # Compute clean local nail UVs (u across width, v cuticle->free edge)
            sgn_x = 1.0 if cen.x >= 0.0 else -1.0
            approx_distal = Vector((sgn_x, -0.55 if cen.y < -0.055 else 0.0, 0.0)).normalized()
            distal_dir = (approx_distal - mean_n * approx_distal.dot(mean_n))
            if distal_dir.length < 1e-5:
                distal_dir = Vector((sgn_x, 0.0, 0.0))
            distal_dir.normalize()
            across_dir = mean_n.cross(distal_dir).normalized()

            all_nail_faces = cfaces + skirt_faces
            all_nail_verts = list(comp) + list(skirt_map.values())
            u_vals = [(mw @ v.co - cen).dot(across_dir) for v in all_nail_verts]
            v_vals = [(mw @ v.co - cen).dot(distal_dir) for v in all_nail_verts]
            u_min, u_max = min(u_vals), max(u_vals)
            v_min, v_max = min(v_vals), max(v_vals)
            u_span = max(1e-5, u_max - u_min)
            v_span = max(1e-5, v_max - v_min)
            for f in all_nail_faces:
                for loop in f.loops:
                    dco = mw @ loop.vert.co - cen
                    lu = (dco.dot(across_dir) - u_min) / u_span
                    lv = (dco.dot(distal_dir) - v_min) / v_span
                    loop[uv_layer].uv = (lu, lv)

            classified.append(("nail", cen, all_nail_faces))
        else:
            if abs(cen.x) > 0.50 and n > 600:
                kind = "palm"
            elif abs(cen.x) > 0.56 and 150 <= n <= 400:
                kind = "finger"
            elif cen.z > 1.44:
                kind = "scalp"
            elif cen.z > 1.25 and abs(cen.x) < 0.15:
                kind = "neck"
            elif abs(cen.x) > 0.45 and 150 <= n <= 250:
                kind = "cuff"
            elif cen.z > 0.17:
                kind = "leg"
            else:
                kind = "foot"
            classified.append((kind, cen, cfaces))

    # Deterministic non-overlapping 2K atlas layout in [0.015..0.985, 0.015..0.985]
    def place_island(faces, u0, v0, u1, v1, pad=0.006):
        loops = [lp for f in faces for lp in f.loops]
        if not loops:
            return
        us = [lp[uv_layer].uv.x for lp in loops]
        vs = [lp[uv_layer].uv.y for lp in loops]
        umin, umax = min(us), max(us)
        vmin, vmax = min(vs), max(vs)
        du = max(1e-5, umax - umin)
        dv = max(1e-5, vmax - vmin)
        tu0, tv0 = u0 + pad, v0 + pad
        tu1, tv1 = u1 - pad, v1 - pad
        tw = max(1e-4, tu1 - tu0)
        th = max(1e-4, tv1 - tv0)
        for lp in loops:
            nu = (lp[uv_layer].uv.x - umin) / du
            nv = (lp[uv_layer].uv.y - vmin) / dv
            lp[uv_layer].uv = (tu0 + nu * tw, tv0 + nv * th)

    palms = sorted([c for c in classified if c[0] == "palm"], key=lambda c: c[1].x)
    fingers = sorted([c for c in classified if c[0] == "finger"], key=lambda c: (c[1].x > 0, c[1].y))
    nails = sorted([c for c in classified if c[0] == "nail"], key=lambda c: (c[1].x > 0, c[1].y))
    others = sorted([c for c in classified if c[0] not in ("palm", "finger", "nail")], key=lambda c: (c[0], c[1].x, c[1].z))

    # Palms: 2 huge tiles on left [0.01..0.33, 0.36..0.99] (~640x640 px each!)
    for idx, (_, _, fs) in enumerate(palms[:2]):
        y_lo = 0.68 if idx == 0 else 0.35
        y_hi = 0.99 if idx == 0 else 0.66
        place_island(fs, 0.01, y_lo, 0.33, y_hi)

    # 10 Fingers: 2 columns x 5 rows in [0.34..0.68, 0.19..0.99] (~340x320 px each!)
    for idx, (_, _, fs) in enumerate(fingers[:10]):
        col = idx // 5
        row = idx % 5
        x0 = 0.34 + col * 0.17
        y0 = 0.19 + row * 0.16
        place_island(fs, x0, y0, x0 + 0.17, y0 + 0.16)

    # 10 Nails: 2 columns x 5 rows in [0.69..0.99, 0.49..0.99] (~290x200 px each!)
    for idx, (_, _, fs) in enumerate(nails[:10]):
        col = idx // 5
        row = idx % 5
        x0 = 0.69 + col * 0.15
        y0 = 0.49 + row * 0.10
        place_island(fs, x0, y0, x0 + 0.15, y0 + 0.10)

    # Remaining islands (scalp, neck, cuffs, legs, feet) in bottom grid [0.01..0.99, 0.01..0.48] (avoiding palms/fingers!)
    # Available bottom strip [0.01..0.33, 0.01..0.34] + [0.34..0.68, 0.01..0.18] + [0.69..0.99, 0.01..0.48]
    other_boxes = [
        (0.01, 0.01, 0.17, 0.34),
        (0.17, 0.01, 0.33, 0.34),
        (0.34, 0.01, 0.51, 0.18),
        (0.51, 0.01, 0.68, 0.18),
        (0.69, 0.25, 0.84, 0.48),
        (0.84, 0.25, 0.99, 0.48),
        (0.69, 0.01, 0.79, 0.24),
        (0.79, 0.01, 0.89, 0.24),
        (0.89, 0.01, 0.99, 0.24),
    ]
    # Pack any remaining >9 tiny toe/foot components cleanly into sub-cells inside (0.89..0.99, 0.01..0.24)
    for idx, (_, _, fs) in enumerate(others):
        if idx < len(other_boxes) - 1:
            u0, v0, u1, v1 = other_boxes[idx]
            place_island(fs, u0, v0, u1, v1)
        else:
            sub_idx = idx - (len(other_boxes) - 1)
            sub_tot = max(1, len(others) - (len(other_boxes) - 1))
            sv0 = 0.01 + 0.23 * (sub_idx / sub_tot)
            sv1 = 0.01 + 0.23 * ((sub_idx + 1) / sub_tot)
            place_island(fs, 0.89, sv0, 0.99, sv1, pad=0.002)

    bm.to_mesh(mesh)
    bm.free()

    # Re-create preserved shape keys + corrective finger-bend shape keys cleanly on updated vertex count
    if mesh.shape_keys is None:
        body_obj.shape_key_add(name="Basis", from_mix=False)
    for skn in old_sk_names:
        if skn not in mesh.shape_keys.key_blocks:
            body_obj.shape_key_add(name=skn, from_mix=False)

    basis = mesh.shape_keys.key_blocks[0]
    for side_label, sgn in (("L", 1.0), ("R", -1.0)):
        sk_name = f"Finger_Bend_Correct_{side_label}"
        if sk_name in mesh.shape_keys.key_blocks:
            body_obj.shape_key_remove(mesh.shape_keys.key_blocks[sk_name])
        kb = body_obj.shape_key_add(name=sk_name, from_mix=False)
        for idx, bco in enumerate(basis.data):
            w = mw @ bco.co
            if w.x * sgn > 0.595 and 1.26 <= w.z <= 1.32:
                # Subtle dorsal knuckle rounding & palmar pinch relief on finger joints
                d_knuckle = Vector((0.0, 0.0, 0.0008))
                kb.data[idx].co = inv_mw @ (w + d_knuckle)

    mesh.update()
    print(f"[Char2.0] Upgraded Body 2K atlas ({len(palms)} palms, {len(fingers)} fingers, {len(nails)} 3D lofted nails, {len(others)} other islands) + finger bend correctives")


def fix_sheer_and_crests(arm_obj, sheer_obj, crest_obj):
    """
    1. Purges stray J_Bip_C_Head weights from Miyuki_Sheer and symmetrizes L/R forearm weights.
    2. Moves Miyuki_BloomCrests onto a dedicated metallic/crystal material instead of face_skin_iris.
    """
    if crest_obj is not None and len(crest_obj.material_slots) > 0:
        src_mat = crest_obj.material_slots[0].material
        crest_mat = clone_mtoon_mat(src_mat, "miyuki.crest_metallic", alpha_mode="OPAQUE")
        crest_obj.data.materials[0] = crest_mat
        crest_obj.data.update()
        print("[Char2.0] Moved Miyuki_BloomCrests onto 'miyuki.crest_metallic'")

    if sheer_obj is None:
        return
    mesh = sheer_obj.data
    mw = sheer_obj.matrix_world
    head_vg = sheer_obj.vertex_groups.get("J_Bip_C_Head")
    chest_vg = sheer_obj.vertex_groups.get("J_Bip_C_UpperChest") or sheer_obj.vertex_groups.get("J_Bip_C_Chest")
    neck_vg = sheer_obj.vertex_groups.get("J_Bip_C_Neck") or chest_vg

    purged = 0
    if head_vg is not None:
        head_idx = head_vg.index
        for v in mesh.vertices:
            had_head = any(g.group == head_idx and g.weight > 1e-5 for g in v.groups)
            if not had_head:
                continue
            purged += 1
            head_vg.remove([v.index])
            # Re-normalize remaining groups or assign to neck/upperChest
            rem = [(g.group, g.weight) for g in v.groups if g.group != head_idx and g.weight > 1e-6]
            s = sum(w for _, w in rem)
            if s > 1e-5:
                for g_idx, w in rem:
                    sheer_obj.vertex_groups[g_idx].add([v.index], w / s, "REPLACE")
            elif neck_vg is not None and chest_vg is not None:
                wco = mw @ v.co
                if wco.z > 1.38:
                    neck_vg.add([v.index], 0.65, "REPLACE")
                    chest_vg.add([v.index], 0.35, "REPLACE")
                else:
                    chest_vg.add([v.index], 1.0, "REPLACE")

    # Symmetrize L/R forearm & hand weights using spatial X-mirroring from the denser R (-X) sleeve
    vg_by_name = {vg.name: vg for vg in sheer_obj.vertex_groups}
    r_verts = []
    for v in mesh.vertices:
        wco = mw @ v.co
        if wco.x < -0.28:
            wdict = {sheer_obj.vertex_groups[g.group].name: g.weight for g in v.groups if g.weight > 1e-5}
            r_verts.append((wco, wdict))

    def mirror_bone_name(bn: str) -> str:
        if "_R_" in bn:
            return bn.replace("_R_", "_L_")
        if "_L_" in bn:
            return bn.replace("_L_", "_R_")
        return bn

    sym_count = 0
    if r_verts:
        for v in mesh.vertices:
            wco = mw @ v.co
            if wco.x > 0.28:
                target = Vector((-wco.x, wco.y, wco.z))
                best_d2 = 1e9
                best_w = None
                for rco, rdict in r_verts:
                    d2 = (rco - target).length_squared
                    if d2 < best_d2:
                        best_d2 = d2
                        best_w = rdict
                if best_w is not None and best_d2 < 0.0025:
                    # Replace vertex weights with exact mirrored weights
                    for g in list(v.groups):
                        sheer_obj.vertex_groups[g.group].remove([v.index])
                    for bn, wval in best_w.items():
                        mbn = mirror_bone_name(bn)
                        vg = vg_by_name.get(mbn) or sheer_obj.vertex_groups.new(name=mbn)
                        vg_by_name[mbn] = vg
                        vg.add([v.index], wval, "REPLACE")
                    sym_count += 1

    mesh.update()
    print(f"[Char2.0] Purged {purged} stray J_Bip_C_Head weights and symmetrized {sym_count} L/R forearm verts on Miyuki_Sheer")


def smooth_anime_face_normals(face_obj, blend_strength: float = 0.82) -> int:
    """Applies shape-key-safe ellipsoid-blended split normals to facial skin vertices."""
    mesh = face_obj.data
    excluded_tokens = ("lash", "brow", "iris_ex", "highlight", "teeth", "tongue", "mouth", "blush", "face_eye")

    excluded_slots = set()
    for idx, slot in enumerate(face_obj.material_slots):
        mat = slot.material
        if not mat:
            continue
        mname = mat.name.lower()
        is_blend = False
        ext = getattr(mat, "vrm_addon_extension", None)
        if ext is not None and getattr(ext, "mtoon1", None) is not None:
            is_blend = ext.mtoon1.alpha_mode == "BLEND"
        if is_blend or any(tok in mname for tok in excluded_tokens):
            excluded_slots.add(idx)

    # Also exclude iris discs (concave 3D gem normals should stay sharp/concave!)
    skin_verts = set()
    mw = face_obj.matrix_world
    for poly in mesh.polygons:
        if poly.material_index in excluded_slots:
            continue
        c = mw @ poly.center
        if (0.021 <= abs(c.x) <= 0.050) and (1.450 <= c.z <= 1.486) and (-0.100 <= c.y <= -0.079):
            continue
        for vi in poly.vertices:
            skin_verts.add(vi)

    if not skin_verts:
        return 0

    coords = [mesh.vertices[i].co for i in skin_verts]
    xs = [c.x for c in coords]
    ys = [c.y for c in coords]
    zs = [c.z for c in coords]
    bbox_center = Vector((0.5 * (min(xs) + max(xs)), 0.5 * (min(ys) + max(ys)), 0.5 * (min(zs) + max(zs))))
    span_x = max(0.06, max(xs) - min(xs))
    span_y = max(0.06, max(ys) - min(ys))
    span_z = max(0.08, max(zs) - min(zs))
    front_sign_y = -1.0 if abs(min(ys) - bbox_center.y) >= abs(max(ys) - bbox_center.y) - 1e-4 else 1.0
    ellip_center = Vector((bbox_center.x, bbox_center.y - front_sign_y * (0.18 * span_y), bbox_center.z + 0.04 * span_z))
    rx2 = max(0.04, 0.55 * span_x) ** 2
    ry2 = max(0.05, 0.65 * span_y) ** 2
    rz2 = max(0.06, 0.58 * span_z) ** 2

    custom_normals = []
    for idx, v in enumerate(mesh.vertices):
        orig_n = v.normal.normalized() if v.normal.length > 1e-6 else Vector((0.0, front_sign_y, 0.0))
        if idx in skin_verts:
            d = v.co - ellip_center
            ellip_n = Vector((d.x / rx2, d.y / ry2, d.z / rz2))
            if ellip_n.length > 1e-6:
                ellip_n.normalize()
                custom_normals.append(orig_n.lerp(ellip_n, blend_strength).normalized())
                continue
        custom_normals.append(orig_n)

    mesh.normals_split_custom_set_from_vertices(custom_normals)
    mesh.update()
    print(f"[Char2.0] Smoothed ellipsoid split normals on {len(skin_verts)} skin vertices")
    return len(skin_verts)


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

    hair_obj = find_mesh_by_token("hairboots") or find_mesh_by_token("hair")
    face_obj = find_mesh_by_token("face")
    body_obj = find_mesh_by_token("body")
    sheer_obj = find_mesh_by_token("sheer")
    crest_obj = find_mesh_by_token("bloomcrest")

    if hair_obj is not None:
        separate_hair_main_and_tassels(hair_obj)
        split_bangs_material(hair_obj)
        add_spring_bones_to_armature(arm_obj)
        sculpt_layered_hair_wisps_and_ahoge(hair_obj)

    if face_obj is not None:
        split_brow_and_upper_lash_material(face_obj)
        sculpt_concave_gem_irises(face_obj)
        extract_face_submeshes_and_seal_lips(face_obj)
        add_face_micro_expressions_and_blush_decal(arm_obj, face_obj)
        smooth_anime_face_normals(face_obj, blend_strength=0.82)

    if body_obj is not None:
        upgrade_body_hands_atlas_and_nails(arm_obj, body_obj)

    fix_sheer_and_crests(arm_obj, sheer_obj, crest_obj)
    add_seated_cloth_corrective_morphs(arm_obj)

    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None:
        ext.spec_version = "1.0"

    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    bpy.ops.export_scene.vrm(
        filepath=args.output,
        armature_object_name=arm_obj.name,
        ignore_warning=True,
    )
    print(f"[Char2.0] Exported intermediate Character 2.0 VRM to: {args.output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
