"""
Headless Blender 5.3 Stage 2 AAA Asset Integrator & Cycles High-to-Low Baker
(tools/comfy3d/blender_integrate_aaa_assets.py).

Takes the Wardrobe 3.0 intermediate VRM + Stage 1 selection JSON and:
  1. Sculpts shape-key-safe 3D curled upper eyelashes on Face across Basis and all 20 shape keys.
  2. For each selected Round 1 TRELLIS.2 asset (Headphones, Glasses, BloomCrests, Hair Snowflake Pin):
     - Imports high-poly TRELLIS.2 GLB, cleans loose floaters, decimates to game-ready poly budget,
       smart-UV-unwraps, and bakes 1024x1024 tangent-space Normal + AO + Diffuse + Metallic + Roughness
       via Cycles Selected-to-Active baking into --bakes-dir.
     - Fits each asset with millimeter accuracy to Miyuki's VRM anatomy, preserves required mesh names,
       material slot names (including JoyfulPascal/MiyukiGlassLens on glasses lenses & glowing cyan
       snowflake emblems on headphones), and exact bone skinning (zero unweighted/neutral_bone verts).
"""

import argparse
import json
import math
import os
import sys

import addon_utils
import bmesh
import bpy
from mathutils import Euler, Matrix, Vector
from mathutils.bvhtree import BVHTree


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    p = argparse.ArgumentParser(description="Blender 5.3 Stage 2 AAA Asset Integrator")
    p.add_argument("--input", required=True, help="Input Wardrobe 3.0 intermediate VRM")
    p.add_argument("--output", required=True, help="Output AAA integrated intermediate VRM")
    p.add_argument("--manifest", required=True, help="Path to aaa_asset_manifest.json")
    p.add_argument("--selection", required=True, help="Path to stage1_selection.json")
    p.add_argument("--bakes-dir", required=True, help="Output directory for baked Normal/AO/Albedo/PBR PNGs")
    p.add_argument("--round", type=int, default=1)
    return p.parse_args(argv)


def clear_scene_keep_addons():
    addon_utils.enable("bl_ext.blender_org.vrm", default_set=True)
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for col in (bpy.data.meshes, bpy.data.materials, bpy.data.armatures, bpy.data.images):
        for item in list(col):
            if item.users == 0:
                col.remove(item)


def find_obj_exact_or_token(name: str):
    for o in bpy.data.objects:
        if o.type == "MESH" and o.name.lower() == name.lower():
            return o
    tok = name.lower()
    for o in bpy.data.objects:
        if o.type == "MESH" and tok in o.name.lower():
            return o
    return None


def make_mtoon_mat(name: str, base_rgba=(1, 1, 1, 1), shade_rgb=(0.68, 0.74, 0.84), alpha_mode="OPAQUE", double_sided=True, emissive_rgb=(0, 0, 0)):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name=name)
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
        mtoon.outline_width_factor = 0.0 if alpha_mode == "BLEND" else 0.00050
    return mat


def remove_object_and_mesh(obj):
    if obj is None:
        return
    mesh_data = obj.data if obj.type == "MESH" else None
    bpy.data.objects.remove(obj, do_unlink=True)
    if mesh_data is not None and mesh_data.users == 0:
        bpy.data.meshes.remove(mesh_data)


def bind_to_armature(obj, arm_obj):
    obj.parent = arm_obj
    for mod in list(obj.modifiers):
        if mod.type == "ARMATURE":
            obj.modifiers.remove(mod)
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj


def skin_all_verts_to_bone(obj, bone_name: str):
    obj.vertex_groups.clear()
    vg = obj.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(obj.data.vertices))), 1.0, "REPLACE")


# ---------------------------------------------------------------------------
# 1. Shape-Key-Safe Sculpted 3D Curled Upper Eyelashes on Face
# ---------------------------------------------------------------------------

def sculpt_3d_curled_eyelashes_shape_key_safe(face_obj) -> int:
    """
    Sculpts dimensional 3D anime curled upper eyelashes and subtle outer wing flare onto
    `miyuki.face_brow_lash` upper-lash vertices across Basis AND all 20 facial shape keys,
    proportionally lowering/un-curling lashes whenever an eyelid closes (blink/happy/sleepy).
    Preserves exact vertex count and 100% of shape-key tables.
    """
    if face_obj is None:
        return 0
    mesh = face_obj.data
    mw = face_obj.matrix_world
    inv_mw = mw.inverted()

    brow_lash_slots = {
        i for i, s in enumerate(face_obj.material_slots)
        if s.material and ("brow_lash" in s.material.name.lower() or "eyelash" in s.material.name.lower())
    }
    if not brow_lash_slots:
        return 0

    lash_verts = set()
    for poly in mesh.polygons:
        if poly.material_index not in brow_lash_slots:
            continue
        c = mw @ poly.center
        # Upper lash line band sits cleanly in z in [1.466..1.484], |x| in [0.017..0.060], y < -0.072
        if 1.466 <= c.z <= 1.484 and 0.017 <= abs(c.x) <= 0.060 and c.y < -0.072:
            for vi in poly.vertices:
                lash_verts.add(vi)

    if not lash_verts:
        return 0

    basis_old = [v.co.copy() for v in mesh.vertices]
    # Compute smooth per-vertex 3D lash curl delta in world space (Blender -Y forward, +Z up)
    base_deltas_ws = {}
    for vi in lash_verts:
        w = mw @ basis_old[vi]
        ax = abs(w.x)
        sgn_x = 1.0 if w.x >= 0.0 else -1.0
        # Normalize horizontal span across eye [0.020 inner .. 0.056 outer corner]
        t_eye = max(0.0, min(1.0, (ax - 0.020) / 0.036))
        # Arch peak at middle-outer lash (t ~ 0.65) + graceful delicate outer wing flare (t > 0.72)
        arch = math.sin(t_eye * math.pi)
        wing = max(0.0, (t_eye - 0.65) / 0.35) ** 1.4
        # Upper edge of lash band curls slightly further forward (-Y) & up (+Z) for dimensional 3D anime silhouette
        z_t = max(0.0, min(1.0, (w.z - 1.467) / 0.014))
        dy_fwd = -(0.00095 * arch + 0.00085 * wing) * (0.45 + 0.55 * z_t)
        dz_up = (0.00035 * arch + 0.00065 * wing) * z_t
        dx_out = sgn_x * (0.00055 * wing) * z_t
        base_deltas_ws[vi] = Vector((dx_out, dy_fwd, dz_up))

    # Apply to mesh & Basis
    for vi, dws in base_deltas_ws.items():
        new_co = inv_mw @ ((mw @ basis_old[vi]) + dws)
        mesh.vertices[vi].co = new_co

    if mesh.shape_keys:
        basis_kb = mesh.shape_keys.key_blocks[0]
        for vi, dws in base_deltas_ws.items():
            basis_kb.data[vi].co = inv_mw @ ((mw @ basis_old[vi]) + dws)

        # For every expression shape key, smoothly track lid closure so closed-eye lashes curl forward/down naturally
        for kb in mesh.shape_keys.key_blocks[1:]:
            kname = kb.name.lower()
            is_close_key = any(t in kname for t in ("blink", "close", "joy", "sleepy", "yawn", "fun"))
            for vi, dws in base_deltas_ws.items():
                w_base = mw @ basis_old[vi]
                w_kb = mw @ kb.data[vi].co
                dz_motion = w_kb.z - w_base.z  # negative when upper lid drops down
                # Attenuation factor: 1.0 when open, smoothly rotates lash tip downward when lid drops > 3mm
                close_t = max(0.0, min(1.0, -dz_motion / 0.009))
                if is_close_key and close_t > 0.15:
                    adj = Vector((dws.x * (1.0 - 0.5 * close_t), dws.y * (1.0 - 0.35 * close_t), dws.z * (1.0 - 1.5 * close_t)))
                else:
                    adj = dws * (1.0 - 0.45 * close_t)
                kb.data[vi].co = inv_mw @ (w_kb + adj)

    mesh.update()
    print(f"[AAA Stage2] Sculpted shape-key-safe 3D curled eyelashes on {len(base_deltas_ws)} upper-lash vertices across Basis + {len(mesh.shape_keys.key_blocks)-1 if mesh.shape_keys else 0} shape keys")
    return len(base_deltas_ws)


# ---------------------------------------------------------------------------
# 2. Import High-Poly TRELLIS.2 GLB, Clean, Retopo, UV & Cycles High-to-Low Bake
# ---------------------------------------------------------------------------

def import_and_merge_glb(glb_path: str, name_prefix: str):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=glb_path)
    new_objs = [o for o in bpy.data.objects if o not in before]
    mesh_objs = [o for o in new_objs if o.type == "MESH"]
    empties = [o for o in new_objs if o.type != "MESH"]
    if not mesh_objs:
        raise RuntimeError(f"No mesh objects found inside {glb_path}")

    # Bake world transforms and join into a single clean high-poly mesh
    bpy.ops.object.select_all(action="DESELECT")
    for o in mesh_objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = mesh_objs[0]
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(mesh_objs) > 1:
        bpy.ops.object.join()
    high_obj = bpy.context.view_layer.objects.active
    high_obj.name = f"{name_prefix}_HIGH"

    for e in empties:
        if e.name in bpy.data.objects:
            bpy.data.objects.remove(e, do_unlink=True)

    # Remove tiny disconnected floater islands (< 1.5% of vertices)
    bm = bmesh.new()
    bm.from_mesh(high_obj.data)
    bm.verts.ensure_lookup_table()
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.00015)
    bm.verts.index_update()
    bm.verts.ensure_lookup_table()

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

    if len(comps) > 1:
        total_v = len(bm.verts)
        max_len = max(len(c) for c in comps)
        min_keep = max(40, int(total_v * 0.015))
        drop_vs = list({v for c in comps if len(c) < min_keep and len(c) < max_len for v in c})
        if drop_vs:
            bmesh.ops.delete(bm, geom=drop_vs, context="VERTS")
            print(f"  [Clean] Removed {len(drop_vs)} tiny floater verts from {name_prefix}")

    bm.to_mesh(high_obj.data)
    bm.free()
    for p in high_obj.data.polygons:
        p.use_smooth = True
    high_obj.data.update()
    return high_obj


def strip_glasses_opaque_lenses_and_level(high_obj):
    """
    Removes TRELLIS.2's solid white opaque lens slabs directly on the high-poly textured mesh
    (using the 100-level luminance gap between silver frame ~130 and opaque white lens ~245),
    then levels out any small roll/yaw tilt so both rims are symmetric and 100% unbroken.
    Returns measured (left_rim_info, right_rim_info) in canonical frame coordinates.
    """
    # Find baseColor image on high_obj material
    base_img = None
    for slot in high_obj.material_slots:
        m = slot.material
        if not m or not m.use_nodes:
            continue
        bsdf = next((n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf and bsdf.inputs["Base Color"].is_linked:
            src_node = bsdf.inputs["Base Color"].links[0].from_node
            if src_node.type == "TEX_IMAGE" and src_node.image is not None:
                base_img = src_node.image
                break

    if base_img is not None:
        w, h = base_img.size[0], base_img.size[1]
        px_flat = list(base_img.pixels[:])
        bm = bmesh.new()
        bm.from_mesh(high_obj.data)
        uv_layer = bm.loops.layers.uv.active
        drop_faces = []
        lens_pts_pos_x = []
        lens_pts_neg_x = []
        if uv_layer is not None and w > 0 and h > 0:
            for f in bm.faces:
                u = sum(lp[uv_layer].uv.x for lp in f.loops) / len(f.loops)
                v = sum(lp[uv_layer].uv.y for lp in f.loops) / len(f.loops)
                ix = max(0, min(w - 1, int(u * (w - 1))))
                iy = max(0, min(h - 1, int(v * (h - 1))))
                off = (iy * w + ix) * 4
                lum = (px_flat[off] + px_flat[off + 1] + px_flat[off + 2]) / 3.0
                if lum > 0.72:  # > 184/255: pure white opaque TRELLIS.2 lens slab
                    drop_faces.append(f)
                    c = f.calc_center_median()
                    if c.x >= 0.0:
                        lens_pts_pos_x.append(c.copy())
                    else:
                        lens_pts_neg_x.append(c.copy())
        if drop_faces:
            bmesh.ops.delete(bm, geom=drop_faces, context="FACES")
            orphan = [v for v in bm.verts if not v.link_faces]
            if orphan:
                bmesh.ops.delete(bm, geom=orphan, context="VERTS")
            # Remove any tiny stray island (< 1.5% verts)
            bm.verts.index_update()
            bm.verts.ensure_lookup_table()
            seen = set()
            comps = []
            for v in bm.verts:
                if v.index in seen:
                    continue
                st = [v]
                seen.add(v.index)
                comp = []
                while st:
                    cur = st.pop()
                    comp.append(cur)
                    for e in cur.link_edges:
                        nb = e.other_vert(cur)
                        if nb.index not in seen:
                            seen.add(nb.index)
                            st.append(nb)
                comps.append(comp)
            if len(comps) > 1:
                max_len = max(len(c) for c in comps)
                drop_v = [v for c in comps if len(c) < max(30, int(len(bm.verts) * 0.02)) and len(c) < max_len for v in c]
                if drop_v:
                    bmesh.ops.delete(bm, geom=drop_v, context="VERTS")
            bm.to_mesh(high_obj.data)
            high_obj.data.update()
            print(f"  [Glasses PreClean] Stripped {len(drop_faces):,} white opaque lens faces on high-poly frame (100% unbroken rim preserved)")
        bm.free()

        # Level any slight roll/yaw tilt using left & right stripped lens centroids
        if lens_pts_pos_x and lens_pts_neg_x:
            c_pos = sum(lens_pts_pos_x, Vector((0, 0, 0))) / len(lens_pts_pos_x)
            c_neg = sum(lens_pts_neg_x, Vector((0, 0, 0))) / len(lens_pts_neg_x)
            dv = c_pos - c_neg
            # In Blender (glTF imported Y-up -> Blender Z-up, front=-Y):
            # Roll around Y aligns Z heights; Yaw around Z aligns Y depths
            if abs(dv.x) > 1e-3:
                roll = math.atan2(dv.z, dv.x)
                yaw = math.atan2(dv.y, dv.x)
                rot_fix = Matrix.Rotation(-yaw, 4, "Z") @ Matrix.Rotation(roll, 4, "Y")
                apply_transform_to_mesh_verts(high_obj.data, rot_fix)
                lens_pts_pos_x = [rot_fix @ p for p in lens_pts_pos_x]
                lens_pts_neg_x = [rot_fix @ p for p in lens_pts_neg_x]
                print(f"  [Glasses PreClean] Leveled frame tilt (roll={math.degrees(roll):.2f} deg, yaw={math.degrees(yaw):.2f} deg)")
            return (lens_pts_neg_x, lens_pts_pos_x)
    return None


def retopo_and_unwrap(high_obj, target_tris: int, name_prefix: str, preserve_existing_uvs: bool = False):
    # Ensure high_obj has consistent outward normals BEFORE cloning to low_obj & Cycles baking!
    bpy.ops.object.select_all(action="DESELECT")
    high_obj.select_set(True)
    bpy.context.view_layer.objects.active = high_obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    for p in high_obj.data.polygons:
        p.use_smooth = True
    high_obj.data.update()

    low_mesh = high_obj.data.copy()
    low_obj = bpy.data.objects.new(f"{name_prefix}_LOW", low_mesh)
    bpy.context.collection.objects.link(low_obj)
    low_obj.matrix_world = high_obj.matrix_world.copy()

    cur_tris = sum(max(1, len(p.vertices) - 2) for p in low_mesh.polygons)
    if cur_tris > target_tris:
        ratio = max(0.01, min(0.99, float(target_tris) / float(cur_tris)))
        bpy.ops.object.select_all(action="DESELECT")
        low_obj.select_set(True)
        bpy.context.view_layer.objects.active = low_obj
        dec = low_obj.modifiers.new(name="RetopoDecimate", type="DECIMATE")
        dec.decimate_type = "COLLAPSE"
        dec.ratio = ratio
        dec.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=dec.name)

    # Ensure clean high-density UVs on low-poly mesh (preserve xatlas UVs on Hunyuan3D organic outfits to avoid shattering!)
    bpy.ops.object.select_all(action="DESELECT")
    low_obj.select_set(True)
    bpy.context.view_layer.objects.active = low_obj
    has_uvs = bool(low_obj.data.uv_layers) and len(low_obj.data.uv_layers[0].data) > 0
    if not has_uvs:
        low_obj.data.uv_layers.new(name="UVMap")
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    if not (preserve_existing_uvs and has_uvs):
        bpy.ops.uv.smart_project(angle_limit=math.radians(76.0), island_margin=0.003, area_weight=0.25, correct_aspect=True)
    bpy.ops.object.mode_set(mode="OBJECT")

    for p in low_obj.data.polygons:
        p.use_smooth = True
    low_obj.data.validate(verbose=False)
    low_obj.data.update()
    final_tris = sum(max(1, len(p.vertices) - 2) for p in low_obj.data.polygons)
    uv_mode = "preserved xatlas UVs" if (preserve_existing_uvs and has_uvs) else "clean smart-UV unwrapped"
    print(f"  [Retopo] {name_prefix}: {cur_tris:,} -> {final_tris:,} tris (target={target_tris:,}), {uv_mode}")
    return low_obj


def bake_high_to_low_maps(high_obj, low_obj, bake_dir: str, size: int = 1024, tight_cage: bool = False) -> dict:
    """
    Bakes Tangent-Space Normal, short-range local Crease AO (never pitch-black inside hollow garments!),
    Metallic-Safe Base Color (via Emit redirect so metals never bake black!), Roughness, and Metallic
    via Cycles Selected-to-Active with 16px extended margins.
    """
    os.makedirs(bake_dir, exist_ok=True)
    scene = bpy.context.scene
    prev_engine = scene.render.engine
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 12
    scene.cycles.use_denoising = False

    # Estimate sensible cage extrusion from bounding size:
    # Thin-walled organic garments (tight_cage=True) MUST use a tight ~0.6% cage so rays never punch through
    # ruffles/collars/boots to hit opposite interior walls!
    pts = [high_obj.matrix_world @ Vector(c) for c in high_obj.bound_box]
    dims = Vector((
        max(p.x for p in pts) - min(p.x for p in pts),
        max(p.y for p in pts) - min(p.y for p in pts),
        max(p.z for p in pts) - min(p.z for p in pts),
    ))
    max_dim = max(dims.x, dims.y, dims.z, 0.05)
    if tight_cage:
        cage_ext = max(0.002, min(0.014, max_dim * 0.006))
        max_ray = cage_ext * 3.5
    else:
        cage_ext = max(0.005, min(0.06, max_dim * 0.030))
        max_ray = cage_ext * 2.5

    # Give low_obj a dedicated temporary bake material with an active Image Texture node
    bake_mat = bpy.data.materials.new(name="TempBakeMat")
    bake_mat.use_nodes = True
    nt = bake_mat.node_tree
    tex_node = nt.nodes.new("ShaderNodeTexImage")
    tex_node.select = True
    nt.nodes.active = tex_node
    low_obj.data.materials.clear()
    low_obj.data.materials.append(bake_mat)

    def run_bake(map_name: str, bake_type: str, colorspace: str, pass_filter=None, samples: int = 2) -> str:
        scene.cycles.samples = samples
        img = bpy.data.images.new(name=f"bake_{map_name}", width=size, height=size, alpha=False)
        img.colorspace_settings.name = colorspace
        tex_node.image = img
        nt.nodes.active = tex_node

        bpy.ops.object.select_all(action="DESELECT")
        high_obj.select_set(True)
        low_obj.select_set(True)
        bpy.context.view_layer.objects.active = low_obj

        scene.render.bake.use_selected_to_active = True
        scene.render.bake.cage_extrusion = cage_ext
        scene.render.bake.max_ray_distance = max_ray
        scene.render.bake.margin = 16
        if hasattr(scene.render.bake, "margin_type"):
            scene.render.bake.margin_type = "EXTEND"
        scene.render.bake.normal_space = "TANGENT"
        if pass_filter is not None:
            scene.render.bake.use_pass_direct = "DIRECT" in pass_filter
            scene.render.bake.use_pass_indirect = "INDIRECT" in pass_filter
            scene.render.bake.use_pass_color = "COLOR" in pass_filter

        bpy.ops.object.bake(type=bake_type)
        out_path = os.path.join(bake_dir, f"{map_name}.png")
        img.filepath_raw = out_path
        img.file_format = "PNG"
        img.save()
        bpy.data.images.remove(img)
        return out_path

    def bake_bsdf_socket_via_emit(map_name: str, socket_name: str, colorspace: str, fallback_val=0.5) -> str | None:
        saved_links = []
        for slot in high_obj.material_slots:
            m = slot.material
            if not m or not m.use_nodes:
                continue
            mnt = m.node_tree
            out_node = next((n for n in mnt.nodes if n.type == "OUTPUT_MATERIAL"), None)
            bsdf = next((n for n in mnt.nodes if n.type == "BSDF_PRINCIPLED"), None)
            if not out_node or not bsdf:
                continue
            orig_src = out_node.inputs["Surface"].links[0].from_socket if out_node.inputs["Surface"].links else None
            emit = mnt.nodes.new("ShaderNodeEmission")
            sock = bsdf.inputs.get(socket_name)
            if sock and sock.is_linked:
                mnt.links.new(sock.links[0].from_socket, emit.inputs["Color"])
            elif sock:
                dv = sock.default_value
                if isinstance(dv, (float, int)):
                    emit.inputs["Color"].default_value = (float(dv), float(dv), float(dv), 1.0)
                else:
                    emit.inputs["Color"].default_value = tuple(dv)
            else:
                emit.inputs["Color"].default_value = (fallback_val, fallback_val, fallback_val, 1.0)
            mnt.links.new(emit.outputs["Emission"], out_node.inputs["Surface"])
            saved_links.append((mnt, out_node, emit, orig_src))

        result = None
        if saved_links:
            try:
                result = run_bake(map_name, "EMIT", colorspace, samples=2)
            finally:
                for mnt, out_node, emit, orig_src in saved_links:
                    if orig_src is not None:
                        mnt.links.new(orig_src, out_node.inputs["Surface"])
                    mnt.nodes.remove(emit)
        return result

    def bake_local_crease_ao_via_emit(map_name: str, ao_dist: float) -> str | None:
        """Bakes short-range local-only crease AO so hollow boots/cardigans/dresses never occlude to pitch black."""
        saved_nodes = []
        for slot in high_obj.material_slots:
            m = slot.material
            if not m or not m.use_nodes:
                continue
            mnt = m.node_tree
            out_node = next((n for n in mnt.nodes if n.type == "OUTPUT_MATERIAL"), None)
            if not out_node:
                continue
            orig_src = out_node.inputs["Surface"].links[0].from_socket if out_node.inputs["Surface"].links else None
            ao_node = mnt.nodes.new("ShaderNodeAmbientOcclusion")
            ao_node.samples = 16
            ao_node.inside = False
            ao_node.only_local = True
            ao_node.inputs["Distance"].default_value = ao_dist
            emit = mnt.nodes.new("ShaderNodeEmission")
            mnt.links.new(ao_node.outputs["AO"], emit.inputs["Color"])
            mnt.links.new(emit.outputs["Emission"], out_node.inputs["Surface"])
            saved_nodes.append((mnt, out_node, ao_node, emit, orig_src))

        result = None
        if saved_nodes:
            try:
                result = run_bake(map_name, "EMIT", "Non-Color", samples=8)
            finally:
                for mnt, out_node, ao_node, emit, orig_src in saved_nodes:
                    if orig_src is not None:
                        mnt.links.new(orig_src, out_node.inputs["Surface"])
                    mnt.nodes.remove(emit)
                    mnt.nodes.remove(ao_node)
        return result

    out_paths = {}
    out_paths["normal"] = run_bake("normal", "NORMAL", "Non-Color", samples=2)
    if tight_cage:
        ao_local = bake_local_crease_ao_via_emit("ao", ao_dist=max(0.02, max_dim * 0.08))
        out_paths["ao"] = ao_local if ao_local else run_bake("ao", "AO", "Non-Color", samples=16)
    else:
        out_paths["ao"] = run_bake("ao", "AO", "Non-Color", samples=24)
    # CRITICAL: Bake Base Color via Emission redirect (DIFFUSE bakes pure black on metallic gold/silver!)
    alb = bake_bsdf_socket_via_emit("albedo_raw", "Base Color", "sRGB", fallback_val=0.8)
    out_paths["albedo_raw"] = alb if alb else run_bake("albedo_raw", "DIFFUSE", "sRGB", pass_filter={"COLOR"}, samples=2)
    rgh = bake_bsdf_socket_via_emit("roughness", "Roughness", "Non-Color", fallback_val=0.5)
    out_paths["roughness"] = rgh if rgh else run_bake("roughness", "ROUGHNESS", "Non-Color", samples=2)
    met = bake_bsdf_socket_via_emit("metallic", "Metallic", "Non-Color", fallback_val=0.0)
    if met:
        out_paths["metallic"] = met

    bpy.data.materials.remove(bake_mat)
    scene.render.engine = prev_engine
    print(f"  [Cycles Bake] Baked {'tight-cage local-AO ' if tight_cage else ''}{size}px Normal/AO/Albedo/Roughness/Metallic -> {bake_dir} (cage={cage_ext:.4f})")
    return out_paths


# ---------------------------------------------------------------------------
# 3. Orientation & Millimeter-Accurate Anatomical Fitting Helpers
# ---------------------------------------------------------------------------

def get_world_bbox(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return mn, mx, 0.5 * (mn + mx), (mx - mn)


def apply_transform_to_mesh_verts(mesh, mat4: Matrix):
    for v in mesh.vertices:
        v.co = mat4 @ v.co
    mesh.update()


def canonicalize_symmetric_prop_axes(mesh, expect_tall_z: bool = True):
    """
    Centers mesh at origin and rotates 90-deg axis permutations so:
      - Widest horizontal extent is along X (left-right symmetry)
      - Tallest arch / vertical extent is along Z (when expect_tall_z=True)
      - Front-back thickness/depth is along Y
    """
    pts = [v.co.copy() for v in mesh.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    ctr = 0.5 * (mn + mx)
    dims = mx - mn
    apply_transform_to_mesh_verts(mesh, Matrix.Translation(-ctr))

    # Ensure widest extent is along X (if Y is noticeably wider than X, rotate 90 deg around Z)
    if dims.y > dims.x * 1.15:
        apply_transform_to_mesh_verts(mesh, Matrix.Rotation(math.radians(90.0), 4, "Z"))
        pts = [v.co.copy() for v in mesh.vertices]
        dims = Vector((
            max(p.x for p in pts) - min(p.x for p in pts),
            max(p.y for p in pts) - min(p.y for p in pts),
            max(p.z for p in pts) - min(p.z for p in pts),
        ))

    if expect_tall_z and dims.y > dims.z * 1.15:
        apply_transform_to_mesh_verts(mesh, Matrix.Rotation(math.radians(90.0), 4, "X"))

    # Recenter after rotation
    pts = [v.co.copy() for v in mesh.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    apply_transform_to_mesh_verts(mesh, Matrix.Translation(-0.5 * (mn + mx)))
    return mx - mn


def build_box_plate(bm, uv_layer, mat_idx: int, center: Vector, size: Vector, rot_euler=None):
    hx, hy, hz = size.x * 0.5, size.y * 0.5, size.z * 0.5
    corners = [
        Vector((-hx, -hy, -hz)), Vector((hx, -hy, -hz)), Vector((hx, hy, -hz)), Vector((-hx, hy, -hz)),
        Vector((-hx, -hy,  hz)), Vector((hx, -hy,  hz)), Vector((hx, hy,  hz)), Vector((-hx, hy,  hz)),
    ]
    rot_m = Matrix.Identity(4) if rot_euler is None else rot_euler.to_matrix().to_4x4()
    vs = [bm.verts.new(center + (rot_m @ c)) for c in corners]
    faces = []
    for q in ((0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
        try:
            f = bm.faces.new([vs[i] for i in q])
            f.material_index = mat_idx
            f.smooth = True
            for lp, uv_pt in zip(f.loops, ((0.2, 0.2), (0.8, 0.2), (0.8, 0.8), (0.2, 0.8))):
                lp[uv_layer].uv = uv_pt
            faces.append(f)
        except ValueError:
            pass
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    return vs


# ---------------------------------------------------------------------------
# 4. Asset-Specific Integrators (Round 1)
# ---------------------------------------------------------------------------

def integrate_headphones(arm_obj, low_obj, fit_cfg: dict):
    """Replaces Miyuki_Acc_Headphones with TRELLIS.2 studio headphones + glowing cyan snowflake emblems."""
    old_hp = find_obj_exact_or_token("Miyuki_Acc_Headphones")
    body_mat = (
        old_hp.material_slots[0].material
        if (old_hp and len(old_hp.material_slots) >= 1 and old_hp.material_slots[0].material)
        else make_mtoon_mat("miyuki.acc_headphones_body", base_rgba=(0.94, 0.96, 1.0, 1.0), shade_rgb=(0.48, 0.56, 0.70))
    )
    emblem_mat = (
        old_hp.material_slots[1].material
        if (old_hp and len(old_hp.material_slots) >= 2 and old_hp.material_slots[1].material)
        else make_mtoon_mat("miyuki.acc_headphones_emblem", base_rgba=(0.42, 0.92, 1.0, 1.0), shade_rgb=(0.18, 0.65, 0.88), emissive_rgb=(0.24, 0.84, 1.0))
    )

    dims = canonicalize_symmetric_prop_axes(low_obj.data, expect_tall_z=True)

    # Check if headband arch is pointing UP (+Z): arch top has more vertices near |x|<0.3*dx than bottom
    pts = [v.co for v in low_obj.data.vertices]
    z_mid = 0.0
    top_center_cnt = sum(1 for p in pts if p.z > z_mid and abs(p.x) < dims.x * 0.22)
    bot_center_cnt = sum(1 for p in pts if p.z < z_mid and abs(p.x) < dims.x * 0.22)
    if bot_center_cnt > top_center_cnt * 1.2:
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(180.0), 4, "Y"))

    # Re-measure and scale precisely to Miyuki's head
    _, _, _, dims = get_world_bbox(low_obj)
    target_x = float(fit_cfg.get("outer_span_x", 0.268))
    target_z = 0.224  # earcup bottom ~1.434 -> crown peak ~1.658 (clears 1.635m hair dome!)
    sx = target_x / max(1e-4, dims.x)
    sz = target_z / max(1e-4, dims.z)
    sy = min(sx, sz) * 1.02
    # Keep front-back depth reasonable (<= 0.095m so earcups never swallow cheeks)
    if dims.y * sy > 0.092:
        sy = 0.092 / max(1e-4, dims.y)

    scale_m = Matrix.Diagonal((sx, sy, sz, 1.0))
    apply_transform_to_mesh_verts(low_obj.data, scale_m)

    # Place crown peak at fit_cfg["crown_peak_z"] (~1.656m), center_y at +0.014m (clears ahoge at y=-0.022)
    mn, mx, ctr, _ = get_world_bbox(low_obj)
    target_peak_z = float(fit_cfg.get("crown_peak_z", 1.656))
    target_y = float(fit_cfg.get("center_y", 0.014))
    trans_m = Matrix.Translation((-ctr.x, target_y - ctr.y, target_peak_z - mx.z))
    apply_transform_to_mesh_verts(low_obj.data, trans_m)

    # Replace old mesh data cleanly while preserving exact object & mesh datablock names
    remove_object_and_mesh(old_hp)
    low_obj.name = "Miyuki_Acc_Headphones"
    low_obj.data.name = "Miyuki_Acc_Headphones"
    low_obj.data.materials.clear()
    low_obj.data.materials.append(body_mat)
    low_obj.data.materials.append(emblem_mat)

    # Mount sleek low-profile glowing 6-point crystalline cyan snowflake emblems cleanly flush on outer earcup domes
    bm = bmesh.new()
    bm.from_mesh(low_obj.data)
    uv_layer = bm.loops.layers.uv.verify()
    mn2, mx2, _, _ = get_world_bbox(low_obj)
    ear_z = float(fit_cfg.get("earcup_z", 1.476))
    # Find actual earcup outer-face center around ear_z for flush emblem placement
    outer_verts_l = [v.co for v in low_obj.data.vertices if v.co.x > 0.07 and abs(v.co.z - ear_z) < 0.045]
    outer_verts_r = [v.co for v in low_obj.data.vertices if v.co.x < -0.07 and abs(v.co.z - ear_z) < 0.045]
    cup_y = (
        sum(p.y for p in (outer_verts_l + outer_verts_r)) / max(1, len(outer_verts_l) + len(outer_verts_r))
        if (outer_verts_l or outer_verts_r)
        else target_y
    )
    outer_x_pos = max((p.x for p in outer_verts_l), default=mx2.x) + 0.0004
    outer_x_neg = min((p.x for p in outer_verts_r), default=mn2.x) - 0.0004
    for sgn, ox in ((-1.0, outer_x_neg), (1.0, outer_x_pos)):
        for k in range(3):
            build_box_plate(
                bm,
                uv_layer,
                1,
                Vector((ox, cup_y, ear_z)),
                Vector((0.0018, 0.024, 0.0028)),
                rot_euler=Euler((math.radians(k * 60.0), 0.0, 0.0)),
            )
        # Central faceted crystal jewel dot
        build_box_plate(
            bm,
            uv_layer,
            1,
            Vector((ox + sgn * 0.0008, cup_y, ear_z)),
            Vector((0.0022, 0.0068, 0.0068)),
            rot_euler=Euler((math.radians(45.0), 0.0, 0.0)),
        )
    bm.to_mesh(low_obj.data)
    bm.free()
    low_obj.data.update()

    skin_all_verts_to_bone(low_obj, "J_Bip_C_Head")
    bind_to_armature(low_obj, arm_obj)
    print(f"[AAA Stage2] Integrated TRELLIS.2 'Miyuki_Acc_Headphones' ({len(low_obj.data.vertices)} verts, z=[{mn2.z:.3f}..{mx2.z:.3f}])")
    return low_obj


def integrate_glasses(arm_obj, low_obj, fit_cfg: dict):
    """
    Replaces Miyuki_Acc_Glasses frame with pre-cleaned, leveled, 100% unbroken TRELLIS.2
    silver metallic frame and grafts crystal-clear `miyuki.acc_glasses_lens` optical lens
    planes fitted precisely to each measured rim aperture (preserving `JoyfulPascal/MiyukiGlassLens`).
    """
    old_gl = find_obj_exact_or_token("Miyuki_Acc_Glasses")
    frame_mat = (
        old_gl.material_slots[0].material
        if (old_gl and len(old_gl.material_slots) >= 1 and old_gl.material_slots[0].material)
        else make_mtoon_mat("miyuki.acc_glasses_frame", base_rgba=(0.86, 0.90, 0.96, 1.0), shade_rgb=(0.54, 0.60, 0.72))
    )
    lens_mat = (
        old_gl.material_slots[1].material
        if (old_gl and len(old_gl.material_slots) >= 2 and old_gl.material_slots[1].material)
        else make_mtoon_mat("miyuki.acc_glasses_lens", base_rgba=(0.85, 0.95, 1.0, 0.16), shade_rgb=(0.75, 0.88, 0.98), alpha_mode="BLEND")
    )

    dims = canonicalize_symmetric_prop_axes(low_obj.data, expect_tall_z=False)
    # For glasses: widest = X (temples), 2nd widest = Y (depth front-to-ears), smallest = Z (frame height)
    if dims.z > dims.y * 1.15:
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(90.0), 4, "X"))

    # Determine which Y side is the front bridge (front has vertices near x=0; rear temple tips have empty gap near x=0!)
    pts = [v.co for v in low_obj.data.vertices]
    mn, mx, _, dims = get_world_bbox(low_obj)
    neg_y_center = sum(1 for p in pts if p.y < 0.0 and abs(p.x) < dims.x * 0.25)
    pos_y_center = sum(1 for p in pts if p.y > 0.0 and abs(p.x) < dims.x * 0.25)
    # In Blender Miyuki faces -Y, so front rim MUST be on -Y side!
    if pos_y_center > neg_y_center * 1.2:
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(180.0), 4, "Z"))

    # Scale cleanly to Miyuki's exact facial dimensions
    mn, mx, ctr, dims = get_world_bbox(low_obj)
    target_x = float(fit_cfg.get("span_x", 0.138))
    target_y = float(fit_cfg.get("depth_y", 0.098))
    target_z = 0.032  # sleek anime glasses height
    sx = target_x / max(1e-4, dims.x)
    sy = target_y / max(1e-4, dims.y)
    sz = min(target_z / max(1e-4, dims.z), sx * 1.15)
    apply_transform_to_mesh_verts(low_obj.data, Matrix.Diagonal((sx, sy, sz, 1.0)))

    # Position front rim at y_front = -0.123m (safely 6mm clear of 3D curled eyelashes at -0.113m) & centered at z_eye = 1.463m
    mn, mx, ctr, _ = get_world_bbox(low_obj)
    y_front = float(fit_cfg.get("y_front", -0.123))
    z_eye = float(fit_cfg.get("z_eye", 1.463))
    apply_transform_to_mesh_verts(low_obj.data, Matrix.Translation((-ctr.x, y_front - mn.y, z_eye - ctr.z)))

    bm = bmesh.new()
    bm.from_mesh(low_obj.data)
    uv_layer = bm.loops.layers.uv.verify()

    # Ensure all frame faces use slot 0
    for f in bm.faces:
        f.material_index = 0

    # Measure each side's ACTUAL inner front-rim opening so transparent lenses fit 100% flush with zero gap
    front_verts = [v.co.copy() for v in bm.verts if v.co.y < y_front + 0.016]
    for sgn in (-1.0, 1.0):
        side_pts = [p for p in front_verts if (p.x * sgn) > 0.011 and (p.x * sgn) < 0.066]
        if len(side_pts) >= 16:
            xs = [p.x for p in side_pts]
            ys = sorted(p.y for p in side_pts)
            zs = [p.z for p in side_pts]
            cx = 0.5 * (min(xs) + max(xs))
            cz = 0.5 * (min(zs) + max(zs))
            rx = max(0.018, 0.5 * (max(xs) - min(xs)) * 0.90)
            rz = max(0.010, 0.5 * (max(zs) - min(zs)) * 0.88)
            y_rim = ys[len(ys) // 2]
        else:
            cx = sgn * 0.0381
            cz = z_eye
            rx = 0.0245
            rz = 0.0118
            y_rim = y_front + 0.0035

        lens_ring = []
        lens_uvs = []
        for s in range(24):
            ang = 2.0 * math.pi * s / 24
            ca, sa = math.cos(ang), math.sin(ang)
            lx = cx + ca * rx
            lz = cz + sa * rz
            ly = y_rim + 0.0012 + 0.0022 * (ca * ca)
            lens_ring.append(bm.verts.new(Vector((lx, ly, lz))))
            lens_uvs.append((0.5 + 0.5 * ca, 0.5 + 0.5 * sa))
        if sgn < 0:
            lens_ring = lens_ring[::-1]
            lens_uvs = lens_uvs[::-1]
        f_lens = bm.faces.new(lens_ring)
        f_lens.material_index = 1
        f_lens.smooth = True
        for lp, uv_pt in zip(f_lens.loops, lens_uvs):
            lp[uv_layer].uv = uv_pt

    remove_object_and_mesh(old_gl)
    low_obj.name = "Miyuki_Acc_Glasses"
    low_obj.data.name = "Miyuki_Acc_Glasses"
    # CRITICAL: Configure material slots BEFORE bm.to_mesh() so Blender preserves material_index=1 on lenses!
    low_obj.data.materials.clear()
    low_obj.data.materials.append(frame_mat)
    low_obj.data.materials.append(lens_mat)
    bm.to_mesh(low_obj.data)
    bm.free()
    low_obj.data.update()

    skin_all_verts_to_bone(low_obj, "J_Bip_C_Head")
    bind_to_armature(low_obj, arm_obj)
    print(f"[AAA Stage2] Integrated unbroken TRELLIS.2 'Miyuki_Acc_Glasses' ({len(low_obj.data.vertices)} verts, y_front={y_front:.3f}) preserving JoyfulPascal/MiyukiGlassLens slot")
    return low_obj


def integrate_bloom_crests(arm_obj, low_obj, fit_cfg: dict):
    """
    Replaces all 3 instances on `Miyuki_BloomCrests` (chest + L/R shoulders) with oriented,
    thickness-clamped TRELLIS.2 eight-petal snowflake-blossom metallic crests, preserving
    each instance's exact world position, surface normal, diameter, and bone weights.
    """
    old_cr = find_obj_exact_or_token("Miyuki_BloomCrests")
    if old_cr is None:
        print("[AAA Stage2] Warning: Miyuki_BloomCrests not found; skipping")
        return None

    crest_mat = (
        old_cr.material_slots[0].material
        if (len(old_cr.material_slots) >= 1 and old_cr.material_slots[0].material)
        else make_mtoon_mat("miyuki.crest_metallic")
    )

    # Extract connected components of original Miyuki_BloomCrests (center, diameter, outward normal, bone weights)
    bm_old = bmesh.new()
    bm_old.from_mesh(old_cr.data)
    bm_old.verts.ensure_lookup_table()
    mw_old = old_cr.matrix_world
    vg_names = {vg.index: vg.name for vg in old_cr.vertex_groups}

    seen = set()
    instances = []
    for v in bm_old.verts:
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
        if len(comp) < 10:
            continue
        wpts = [mw_old @ cv.co for cv in comp]
        ctr = sum(wpts, Vector((0, 0, 0))) / len(wpts)
        rad = max((p - ctr).length for p in wpts)
        # Mean normal from linked faces
        n_acc = Vector((0, 0, 0))
        comp_set = {cv.index for cv in comp}
        for f in bm_old.faces:
            if all(fv.index in comp_set for fv in f.verts):
                n_acc += f.normal
        if n_acc.length < 1e-5:
            n_acc = Vector((0, -1, 0)) if ctr.z < 1.30 else Vector((0, 0, 1))
        n_out = (mw_old.to_3x3() @ n_acc).normalized()
        # Ensure chest crest points forward (-Y) and shoulder crests point upward (+Z)
        if ctr.z > 1.30 and n_out.z < 0.0:
            n_out = -n_out
        elif ctr.z <= 1.30 and n_out.y > 0.0:
            n_out = -n_out

        # Average vertex group weights for this crest instance
        w_accum = {}
        for cv in comp:
            ov = old_cr.data.vertices[cv.index]
            for g in ov.groups:
                bn = vg_names.get(g.group)
                if bn and g.weight > 1e-4:
                    w_accum[bn] = w_accum.get(bn, 0.0) + g.weight
        w_tot = sum(w_accum.values())
        if w_tot > 1e-5:
            weights = {k: v / w_tot for k, v in w_accum.items()}
        else:
            if ctr.x > 0.08:
                weights = {"J_Bip_L_UpperArm": 0.65, "J_Bip_L_Shoulder": 0.35}
            elif ctr.x < -0.08:
                weights = {"J_Bip_R_UpperArm": 0.65, "J_Bip_R_Shoulder": 0.35}
            else:
                weights = {"J_Bip_C_UpperChest": 1.0}
        instances.append((ctr, rad * 2.0, n_out, weights))
    bm_old.free()

    # Canonicalize single TRELLIS.2 crest so its thin normal axis is +Z (emblem lies flat in XY plane!)
    pts = [v.co.copy() for v in low_obj.data.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    ctr0 = 0.5 * (mn + mx)
    dims0 = mx - mn
    apply_transform_to_mesh_verts(low_obj.data, Matrix.Translation(-ctr0))

    # Rotate thinnest axis onto +Z while keeping front (-Y) -> +Z and upright (+Z) -> +Y
    axis_lens = [(dims0.x, "X"), (dims0.y, "Y"), (dims0.z, "Z")]
    thin_axis = min(axis_lens, key=lambda t: t[0])[1]
    if thin_axis == "Y":
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(-90.0), 4, "X"))
    elif thin_axis == "X":
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(90.0), 4, "Y"))

    _, _, _, dims1 = get_world_bbox(low_obj)
    diam0 = max(dims1.x, dims1.y, 1e-4)
    thick0 = max(dims1.z, 1e-4)

    # Build combined mesh with all 3 oriented crest instances
    new_mesh = bpy.data.meshes.new("Miyuki_BloomCrests")
    new_obj = bpy.data.objects.new("Miyuki_BloomCrests", new_mesh)
    bpy.context.collection.objects.link(new_obj)
    new_obj.data.materials.append(crest_mat)

    bm_out = bmesh.new()
    uv_out = bm_out.loops.layers.uv.verify()
    df_out = bm_out.verts.layers.deform.verify()

    src_bm = bmesh.new()
    src_bm.from_mesh(low_obj.data)
    src_uv = src_bm.loops.layers.uv.verify()
    max_thick = float(fit_cfg.get("max_thickness", 0.0065))

    # Build explicit upright orthonormal frame (local X=right, local Y=up, local Z=outward normal)
    def basis_from_normal(n_vec: Vector, up_hint: Vector) -> Matrix:
        z_ax = n_vec.normalized()
        x_ax = up_hint.cross(z_ax)
        if x_ax.length < 1e-4:
            x_ax = Vector((1.0, 0.0, 0.0)).cross(z_ax)
        x_ax.normalize()
        y_ax = z_ax.cross(x_ax).normalized()
        m = Matrix.Identity(4)
        m[0][0], m[1][0], m[2][0] = x_ax.x, x_ax.y, x_ax.z
        m[0][1], m[1][1], m[2][1] = y_ax.x, y_ax.y, y_ax.z
        m[0][2], m[1][2], m[2][2] = z_ax.x, z_ax.y, z_ax.z
        return m

    for ctr, target_diam, n_out, weights in instances:
        s_xy = (target_diam * 1.12) / diam0
        s_z = min(s_xy, max_thick / thick0)
        # Chest crest: upright along world +Z; shoulder crests: aligned cleanly outward along shoulder (-Y front)
        up_hint = Vector((0.0, 0.0, 1.0)) if abs(n_out.z) < 0.85 else Vector((0.0, -1.0, 0.0))
        rot_m = basis_from_normal(n_out, up_hint)
        xform = Matrix.Translation(ctr + n_out * 0.0014) @ rot_m @ Matrix.Diagonal((s_xy, s_xy, s_z, 1.0))

        vmap = {}
        inst_verts = []
        for sv in src_bm.verts:
            nv = bm_out.verts.new(xform @ sv.co)
            vmap[sv.index] = nv
            inst_verts.append(nv)
        for sf in src_bm.faces:
            try:
                nf = bm_out.faces.new([vmap[v.index] for v in sf.verts])
                nf.material_index = 0
                nf.smooth = True
                for lp_s, lp_d in zip(sf.loops, nf.loops):
                    lp_d[uv_out].uv = lp_s[src_uv].uv.copy()
            except ValueError:
                pass
        for bname, wval in weights.items():
            vg = new_obj.vertex_groups.get(bname) or new_obj.vertex_groups.new(name=bname)
            for nv in inst_verts:
                nv[df_out][vg.index] = wval

    src_bm.free()
    bm_out.to_mesh(new_mesh)
    bm_out.free()
    new_mesh.update()

    remove_object_and_mesh(old_cr)
    remove_object_and_mesh(low_obj)
    new_obj.name = "Miyuki_BloomCrests"
    new_obj.data.name = "Miyuki_BloomCrests"
    bind_to_armature(new_obj, arm_obj)
    print(f"[AAA Stage2] Integrated TRELLIS.2 'Miyuki_BloomCrests' ({len(instances)} instances, {len(new_mesh.vertices)} verts)")
    return new_obj


def integrate_hair_snowflake_pins(arm_obj, low_obj):
    """
    Mounts mirrored L/R sculpted 3D TRELLIS.2 crystal-and-gold-bow hairpins onto Miyuki_HairBoots
    cleanly on the upper gold tassel ribbon clasp BELOW the translucent Miyuki_Sheer snowflake
    (z ~ 1.458m) and well FORWARD of Miyuki_Acc_Headphones earcups (y ~ -0.048m vs headphones y >= -0.032m),
    on dedicated metallic material `miyuki.hairpin_metallic`, skinned 100% to `J_Bip_C_Head`.
    """
    hair_obj = find_obj_exact_or_token("Miyuki_HairBoots")
    if hair_obj is None:
        bpy.data.objects.remove(low_obj, do_unlink=True)
        return

    pin_mat = make_mtoon_mat(
        "miyuki.hairpin_metallic",
        base_rgba=(0.88, 0.94, 1.0, 1.0),
        shade_rgb=(0.45, 0.62, 0.84),
        alpha_mode="OPAQUE",
        double_sided=True,
    )
    hair_obj.data.materials.append(pin_mat)
    pin_slot = len(hair_obj.data.materials) - 1

    # Canonicalize pin so its thin normal axis is +Z and its longest axis is +Y (vertical upright clasp!)
    pts = [v.co.copy() for v in low_obj.data.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    apply_transform_to_mesh_verts(low_obj.data, Matrix.Translation(-0.5 * (mn + mx)))
    dims0 = mx - mn
    thin_axis = min([(dims0.x, "X"), (dims0.y, "Y"), (dims0.z, "Z")], key=lambda t: t[0])[1]
    if thin_axis == "Y":
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(-90.0), 4, "X"))
    elif thin_axis == "X":
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(90.0), 4, "Y"))

    # Ensure tallest dimension in the XY plane is aligned along +Y (vertical upright on hair lock)
    _, _, _, dims1 = get_world_bbox(low_obj)
    if dims1.x > dims1.y * 1.15:
        apply_transform_to_mesh_verts(low_obj.data, Matrix.Rotation(math.radians(90.0), 4, "Z"))
        _, _, _, dims1 = get_world_bbox(low_obj)

    diam0 = max(dims1.x, dims1.y, 1e-4)
    thick0 = max(dims1.z, 1e-4)

    bm_hair = bmesh.new()
    bm_hair.from_mesh(hair_obj.data)
    uv_hair = bm_hair.loops.layers.uv.verify()
    df_hair = bm_hair.verts.layers.deform.verify()
    inv_mw = hair_obj.matrix_world.inverted()

    head_vg = hair_obj.vertex_groups.get("J_Bip_C_Head") or hair_obj.vertex_groups.new(name="J_Bip_C_Head")

    src_bm = bmesh.new()
    src_bm.from_mesh(low_obj.data)
    src_uv = src_bm.loops.layers.uv.verify()

    # Sleek, delicate 30mm vertical crystal-gold clasp that clears both Miyuki_Sheer snowflakes & Headphones
    target_height = 0.030
    max_thick = 0.0055
    s_xy = target_height / diam0
    s_z = min(s_xy, max_thick / thick0)

    # Measure Miyuki's exact L/R gold tassel upper-ribbon position, nudged below Miyuki_Sheer snowflake (z<=1.476)
    # and forward of Miyuki_Acc_Headphones front rim (y<=-0.032)
    tassel_slots = {
        i for i, s in enumerate(hair_obj.material_slots)
        if s.material and "tassel" in s.material.name.lower()
    }
    mw_hair = hair_obj.matrix_world
    side_anchors = {}
    for sgn in (-1.0, 1.0):
        t_pts = []
        for f in bm_hair.faces:
            if f.material_index not in tassel_slots:
                continue
            wc = mw_hair @ f.calc_center_median()
            if (wc.x * sgn) > 0.04 and 1.440 <= wc.z <= 1.476:
                t_pts.append(wc)
        n_out = Vector((sgn * 0.84, -0.50, 0.18)).normalized()
        if t_pts:
            avg = sum(t_pts, Vector((0, 0, 0))) / len(t_pts)
            # Keep safely below Miyuki_Sheer translucent snowflake (z=1.476..1.524) and forward of headphones (y>=-0.032)
            clamped = Vector((
                avg.x,
                min(avg.y, -0.046),
                min(avg.z, 1.458),
            ))
            side_anchors[sgn] = (clamped + n_out * 0.0032, n_out)
        else:
            side_anchors[sgn] = (Vector((sgn * 0.120, -0.048, 1.458)), n_out)

    # Mount symmetrically on left (+X) & right (-X) temple tassel clasps (explicit upright frame!)
    for sgn in (-1.0, 1.0):
        pos, n_out = side_anchors[sgn]
        z_ax = n_out.normalized()
        x_ax = Vector((0.0, 0.0, 1.0)).cross(z_ax).normalized()
        y_ax = z_ax.cross(x_ax).normalized()
        rot_m = Matrix.Identity(4)
        rot_m[0][0], rot_m[1][0], rot_m[2][0] = x_ax.x, x_ax.y, x_ax.z
        rot_m[0][1], rot_m[1][1], rot_m[2][1] = y_ax.x, y_ax.y, y_ax.z
        rot_m[0][2], rot_m[1][2], rot_m[2][2] = z_ax.x, z_ax.y, z_ax.z
        xform = inv_mw @ Matrix.Translation(pos) @ rot_m @ Matrix.Diagonal((s_xy, s_xy, s_z, 1.0))

        vmap = {}
        for sv in src_bm.verts:
            nv = bm_hair.verts.new(xform @ sv.co)
            nv[df_hair][head_vg.index] = 1.0
            vmap[sv.index] = nv
        for sf in src_bm.faces:
            try:
                nf = bm_hair.faces.new([vmap[v.index] for v in sf.verts])
                nf.material_index = pin_slot
                nf.smooth = True
                for lp_s, lp_d in zip(sf.loops, nf.loops):
                    lp_d[uv_hair].uv = lp_s[src_uv].uv.copy()
            except ValueError:
                pass

    src_bm.free()
    bm_hair.to_mesh(hair_obj.data)
    bm_hair.free()
    hair_obj.data.update()
    bpy.data.objects.remove(low_obj, do_unlink=True)
    print(f"[AAA Stage2] Mounted L/R TRELLIS.2 crystal-gold hairpins onto 'Miyuki_HairBoots' ('miyuki.hairpin_metallic', clear of Miyuki_Sheer & Headphones)")


# ---------------------------------------------------------------------------
# 5. Round 2 Helpers: Unified 2K Multi-Part Baking, Bone Skinning & 6-Morphs
# ---------------------------------------------------------------------------

def _ellipse_ring(center: Vector, rx: float, ry: float, n_seg: int = 24, axis: str = "Z") -> list[Vector]:
    pts = []
    for s in range(n_seg):
        ang = 2.0 * math.pi * s / n_seg
        ca, sa = math.cos(ang), math.sin(ang)
        if axis == "Z":
            pts.append(center + Vector((ca * rx, sa * ry, 0.0)))
        else:
            pts.append(center + Vector((0.0, ca * ry, sa * rx)))
    return pts


def _build_lofted_tube_bm(
    bm,
    uv_layer,
    mat_idx: int,
    rings_pts: list[list[Vector]],
    u_range=(0.05, 0.95),
    v_range=(0.05, 0.95),
    cap_start: bool = False,
    cap_end: bool = False,
):
    n_rings = len(rings_pts)
    n_seg = len(rings_pts[0])
    ring_verts = [[bm.verts.new(p) for p in r] for r in rings_pts]
    created_faces = []
    cap_verts = []
    for r in range(n_rings - 1):
        v0 = v_range[0] + (v_range[1] - v_range[0]) * (r / max(1, n_rings - 1))
        v1 = v_range[0] + (v_range[1] - v_range[0]) * ((r + 1) / max(1, n_rings - 1))
        for s in range(n_seg):
            sn = (s + 1) % n_seg
            u0 = u_range[0] + (u_range[1] - u_range[0]) * (s / max(1, n_seg))
            u1 = u_range[0] + (u_range[1] - u_range[0]) * ((s + 1) / max(1, n_seg))
            try:
                f = bm.faces.new((ring_verts[r][s], ring_verts[r][sn], ring_verts[r + 1][sn], ring_verts[r + 1][s]))
                f.material_index = mat_idx
                f.smooth = True
                for lp, uv_pt in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                    lp[uv_layer].uv = uv_pt
                created_faces.append(f)
            except ValueError:
                pass
    if cap_start and n_seg >= 3:
        cv = bm.verts.new(sum(rings_pts[0], Vector((0, 0, 0))) / n_seg)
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
        cv = bm.verts.new(sum(rings_pts[-1], Vector((0, 0, 0))) / n_seg)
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


def _smoothstep(edge0: float, edge1: float, x: float) -> float:
    if abs(edge1 - edge0) < 1e-6:
        return 1.0 if x >= edge1 else 0.0
    t = max(0.0, min(1.0, (x - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def arm_bone_weights(wco: Vector, side_sgn: float) -> dict:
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
    if ax < 0.524:
        return {f"J_Bip_{px}_LowerArm": 1.0}
    t = max(0.0, min(1.0, (ax - 0.524) / 0.028))
    return {f"J_Bip_{px}_LowerArm": 1.0 - t * 0.85, f"J_Bip_{px}_Hand": t * 0.85}


def leg_bone_weights(wco: Vector) -> dict:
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


def torso_bone_weights(wco: Vector) -> dict:
    z = wco.z
    ax = abs(wco.x)
    if ax > 0.118 and z > 1.22:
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


def offshoulder_knit_weights(wco: Vector) -> dict:
    """Continuous UpperChest -> Shoulder -> UpperArm -> LowerArm blend centered on Miyuki's real UpperArm pivot (|x|=0.108m) for soft draped shoulders in Standing & ASMR poses."""
    z = wco.z
    ax = abs(wco.x)
    if z > 1.195 and ax > 0.080:
        px = "L" if wco.x >= 0.0 else "R"
        if ax < 0.112:
            t = (ax - 0.080) / 0.032
            return {
                "J_Bip_C_UpperChest": 1.0 - t * 0.65,
                f"J_Bip_{px}_Shoulder": t * 0.50,
                f"J_Bip_{px}_UpperArm": t * 0.15,
            }
        if ax < 0.168:
            t = (ax - 0.112) / 0.056
            return {
                "J_Bip_C_UpperChest": 0.35 * (1.0 - t),
                f"J_Bip_{px}_Shoulder": 0.50 * (1.0 - t),
                f"J_Bip_{px}_UpperArm": 0.15 + 0.85 * t,
            }
        return arm_bone_weights(wco, 1.0 if wco.x >= 0.0 else -1.0)
    return torso_bone_weights(wco)


def skirt_bone_weights(wco: Vector) -> dict:
    z = wco.z
    if z >= 0.895:
        return {"J_Bip_C_Hips": 1.0}
    leg_influence = max(0.0, min(0.72, (0.895 - z) / 0.34 * 0.72))
    if abs(wco.x) < 0.045:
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


def idol_dress_weights(wco: Vector) -> dict:
    """Blends fitted bodice torso weights cleanly into SpringBone-driven IdolSkirt_F/B & UpperLeg skirt weights."""
    z = wco.z
    if z >= 0.965:
        return torso_bone_weights(wco)
    if z >= 0.915:
        t = (0.965 - z) / 0.050
        w_top = torso_bone_weights(wco)
        w_bot = skirt_bone_weights(wco)
        out = {}
        for k, v in w_top.items():
            out[k] = out.get(k, 0.0) + v * (1.0 - t)
        for k, v in w_bot.items():
            out[k] = out.get(k, 0.0) + v * t
        return out
    base = skirt_bone_weights(wco)
    if z < 0.86:
        sb_ramp = _smoothstep(0.86, 0.72, z)
        if wco.y < -0.08:
            fy = _smoothstep(-0.08, -0.16, wco.y) * sb_ramp
            out = {k: v * (1.0 - 0.42 * fy) for k, v in base.items()}
            out["J_Sec_IdolSkirt1_F"] = out.get("J_Sec_IdolSkirt1_F", 0.0) + 0.26 * fy
            out["J_Sec_IdolSkirt2_F"] = out.get("J_Sec_IdolSkirt2_F", 0.0) + 0.16 * fy
            return out
        if wco.y > 0.08:
            by = _smoothstep(0.08, 0.16, wco.y) * sb_ramp
            out = {k: v * (1.0 - 0.42 * by) for k, v in base.items()}
            out["J_Sec_IdolSkirt1_B"] = out.get("J_Sec_IdolSkirt1_B", 0.0) + 0.26 * by
            out["J_Sec_IdolSkirt2_B"] = out.get("J_Sec_IdolSkirt2_B", 0.0) + 0.16 * by
            return out
    return base


def cozy_cardigan_skirt_weights(wco: Vector) -> dict:
    """Blends off-shoulder cardigan & sleeves seamlessly into pleated lounge skirt weights."""
    z = wco.z
    if z >= 0.94:
        return offshoulder_knit_weights(wco)
    if z >= 0.88:
        t = (0.94 - z) / 0.06
        w_top = offshoulder_knit_weights(wco)
        w_bot = skirt_bone_weights(wco)
        out = {}
        for k, v in w_top.items():
            out[k] = out.get(k, 0.0) + v * (1.0 - t)
        for k, v in w_bot.items():
            out[k] = out.get(k, 0.0) + v * t
        return out
    return skirt_bone_weights(wco)


def assign_bm_vert_weights(obj, bm, deform_layer, verts, weight_fn):
    mw = obj.matrix_world
    for v in verts:
        wco = mw @ v.co
        wdict = weight_fn(wco)
        total = sum(max(0.0, val) for val in wdict.values())
        if total <= 1e-6:
            wdict = {"J_Bip_C_Hips": 1.0}
            total = 1.0
        for bname, val in wdict.items():
            if val <= 1e-6:
                continue
            vg = obj.vertex_groups.get(bname) or obj.vertex_groups.new(name=bname)
            v[deform_layer][vg.index] = val / total


def verify_zero_unweighted_verts(obj):
    unweighted = 0
    for v in obj.data.vertices:
        tot = sum(g.weight for g in v.groups)
        if tot < 0.01:
            unweighted += 1
    if unweighted > 0:
        raise RuntimeError(f"Found {unweighted} unweighted vertices on {obj.name}!")


def add_outfit_morphs_lbs(arm_obj, targets):
    """Adds all 6 Wardrobe 3.0 morphs (Body_Bust_Size, Body_Waist_Slim, Body_Hip_Width, Body_Thigh_Full, LBS-exact Sit_Chair_Drape, and Option-1-ASMR-safe Lean_Desk_Drape)."""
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

        for b_sk in ("Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full"):
            if b_sk in mesh.shape_keys.key_blocks:
                obj.shape_key_remove(mesh.shape_keys.key_blocks[b_sk])
            kb = obj.shape_key_add(name=b_sk, from_mix=False)
            for idx, bco in enumerate(basis.data):
                w = mw @ bco.co
                dw = Vector((0, 0, 0))
                if b_sk == "Body_Bust_Size" and 1.09 <= w.z <= 1.30 and w.y < 0.015 and abs(w.x) < 0.17:
                    # Smooth C1 windowed bust morph (zero discontinuity across center button placket x=0 or window edges!)
                    wz = _smoothstep(1.09, 1.135, w.z) * _smoothstep(1.30, 1.255, w.z)
                    wy = _smoothstep(0.015, -0.040, w.y)
                    wx = _smoothstep(0.17, 0.115, abs(w.x))
                    g = math.exp(-0.5 * (((w.z - 1.20) / 0.048) ** 2 + (w.x / 0.092) ** 2)) * wz * wy * wx
                    dw = Vector((math.tanh(w.x / 0.036) * 0.008 * g, -0.021 * g, -0.0025 * g))
                elif b_sk == "Body_Waist_Slim" and 0.91 <= w.z <= 1.20 and abs(w.x) < 0.20:
                    wz = _smoothstep(0.91, 0.965, w.z) * _smoothstep(1.20, 1.145, w.z)
                    wx = _smoothstep(0.20, 0.135, abs(w.x))
                    g = math.exp(-0.5 * ((w.z - 1.055) / 0.054) ** 2) * wz * wx
                    dw = Vector((-w.x * 0.115 * g, -w.y * 0.095 * g, 0.0))
                elif b_sk == "Body_Hip_Width" and 0.77 <= w.z <= 1.09 and abs(w.x) < 0.34:
                    # Smooth C1 transition into Waist_Slim so simultaneous 100% morphs never form lumpy cardigan side bulges!
                    wz = _smoothstep(0.77, 0.835, w.z) * _smoothstep(1.09, 1.020, w.z)
                    wx = _smoothstep(0.34, 0.24, abs(w.x))
                    g = math.exp(-0.5 * ((w.z - 0.915) / 0.072) ** 2) * wz * wx
                    dw = Vector((w.x * 0.115 * g, w.y * 0.075 * g, 0.0))
                elif b_sk == "Body_Thigh_Full" and 0.52 <= w.z <= 0.92 and abs(w.x) < 0.38:
                    wz = _smoothstep(0.52, 0.585, w.z) * _smoothstep(0.92, 0.855, w.z)
                    wx = _smoothstep(0.38, 0.28, abs(w.x))
                    g = math.exp(-0.5 * ((w.z - 0.735) / 0.105) ** 2) * wz * wx
                    if is_body:
                        cx = 0.077 if w.x >= 0 else -0.077
                        dw = Vector(((w.x - cx) * 0.14 * g, w.y * 0.12 * g, 0.0))
                    else:
                        # Unified skirt/cardigan hem expands symmetrically from x=0 so center buttons NEVER pinch or fold!
                        dw = Vector((w.x * 0.115 * g, w.y * 0.115 * g, 0.0))
                if dw.length > 1e-6:
                    kb.data[idx].co = inv_mw @ (w + dw)

        # Sit_Chair_Drape & Lean_Desk_Drape (strictly keep socks/boots below w.z=0.56 undeformed!)
        z_min_sit = 0.56
        dm_leg_l = delta_mats.get("J_Bip_L_UpperLeg", Matrix.Identity(4))
        dm_leg_r = delta_mats.get("J_Bip_R_UpperLeg", Matrix.Identity(4))
        for sk_name in ("Sit_Chair_Drape", "Lean_Desk_Drape"):
            if sk_name in mesh.shape_keys.key_blocks:
                obj.shape_key_remove(mesh.shape_keys.key_blocks[sk_name])
            kb = obj.shape_key_add(name=sk_name, from_mix=False)
            for idx, bco in enumerate(basis.data):
                w = mw @ bco.co
                if sk_name == "Sit_Chair_Drape" and not is_body and z_min_sit <= w.z <= 0.96 and abs(w.x) < 0.45:
                    m_lbs = compute_lbs_matrix(idx)
                    s_bl = m_lbs @ w
                    # Smoothly blend front & side skirt panels onto the actual UpperLeg-rotated lap trajectory
                    # so mini/midi pleated skirts (CozyKnit & CrystalIdol) drape cleanly OVER 100%-morph seated thighs!
                    ramp = _smoothstep(0.945, 0.780, w.z)
                    front_w = _smoothstep(0.055, -0.055, w.y)
                    if front_w > 1e-4:
                        # Compute smooth L/R UpperLeg seated trajectory for this rest point
                        if abs(w.x) < 0.055:
                            hl = 0.5 + 0.5 * (w.x / 0.055)
                            s_leg = (dm_leg_l @ w) * hl + (dm_leg_r @ w) * (1.0 - hl)
                        else:
                            s_leg = (dm_leg_l if w.x >= 0.0 else dm_leg_r) @ w
                        # Pull under-rotated LBS front skirt smoothly onto the forward lap drape
                        s_work = s_bl.lerp(s_leg, front_w * ramp * 0.92)
                    else:
                        s_work = s_bl.copy()

                    x_u, y_u, z_u = -s_work.x, s_work.z, -s_work.y
                    tgt_x, tgt_y, tgt_z = x_u, y_u, z_u

                    if front_w > 0.15 or z_u >= -0.02:
                        # Exact 100%-Body_Thigh_Full seated thigh-top clearance envelope (hip y~0.604 -> knee y~0.576)
                        if z_u >= -0.04 and z_u <= 0.30 and abs(x_u) < 0.195:
                            lat_w = _smoothstep(0.195, 0.135, abs(x_u))
                            thigh_top = 0.614 - max(0.0, z_u) * 0.095
                            min_lap_y = thigh_top + 0.012
                            if tgt_y < min_lap_y:
                                tgt_y = tgt_y + (min_lap_y - tgt_y) * lat_w
                        # Gently relax excessive upward bell-skirt flare so front skirt settles softly onto lap (<= 0.642m)
                        if tgt_y > 0.638:
                            tgt_y = 0.638 + (tgt_y - 0.638) * 0.28
                        # Smoothly cascade over front knees past z_u > 0.28
                        if z_u > 0.285:
                            excess_z = z_u - 0.285
                            tgt_z = 0.285 + excess_z * 0.45
                            knee_cap_y = 0.610 - excess_z * 0.62
                            if tgt_y > knee_cap_y:
                                tgt_y = knee_cap_y + (tgt_y - knee_cap_y) * 0.22
                        # Gather wide side flare slightly so skirt clears chair armrests cleanly
                        if abs(x_u) > 0.185:
                            excess_x = abs(x_u) - 0.185
                            gathered_x = min(0.245, 0.185 + excess_x * 0.28)
                            tgt_x = math.copysign(abs(x_u) + (gathered_x - abs(x_u)) * ramp, x_u) if x_u != 0 else 0.0
                    else:
                        # Rear skirt rests cleanly on top of chair seat cushion (y>=0.466) & in front of backrest (z>=-0.210)
                        if tgt_y < 0.468:
                            tgt_y = 0.468
                        if tgt_z < -0.210:
                            tgt_z = -0.210
                        if tgt_y > 0.616 and w.z < 0.88:
                            tgt_y = 0.616 + (tgt_y - 0.616) * 0.22
                        if abs(x_u) > 0.185:
                            excess_x = abs(x_u) - 0.185
                            gathered_x = min(0.245, 0.185 + excess_x * 0.28)
                            tgt_x = math.copysign(abs(x_u) + (gathered_x - abs(x_u)) * ramp, x_u) if x_u != 0 else 0.0

                    s_target = Vector((-tgt_x, -tgt_z, tgt_y))
                    if (s_target - s_bl).length > 1e-5:
                        w_target = m_lbs.inverted() @ s_target
                        kb.data[idx].co = inv_mw @ w.lerp(w_target, ramp)
                elif sk_name == "Lean_Desk_Drape" and not is_body:
                    if 0.43 <= abs(w.x) <= 0.53 and 1.20 <= w.z <= 1.38:
                        side_sgn = 1.0 if w.x >= 0.0 else -1.0
                        arm_ramp = max(0.0, min(1.0, (abs(w.x) - 0.43) / 0.055))
                        # Pull sleeve cuff cleanly 8mm proximally during AsmrHeadRest so bare wrists & manicured nails on desk stay 100% unobstructed (overlapping Body_Skin_KnitThighs wrist bridge by 20mm+!)
                        dw_x = -side_sgn * 0.008 * arm_ramp
                        kb.data[idx].co = inv_mw @ (w + Vector((dw_x, 0.0, 0.0)))
        mesh.update()
    print(f"[AAA Stage2] Rebuilt all 6 LBS-exact morphs onto {[o.name for o in targets if o]}")


def remap_uvs_to_box(mesh, u0: float, v0: float, u1: float, v1: float):
    """Maps all [0..1]x[0..1] UVs of `mesh` linearly into a sub-rectangle [u0..u1] x [v0..v1] (1:1 when square)."""
    uv_layer = mesh.uv_layers.active
    if uv_layer is None:
        return
    du = u1 - u0
    dv = v1 - v0
    for lp in uv_layer.data:
        lp.uv.x = u0 + max(0.0, min(1.0, lp.uv.x)) * du
        lp.uv.y = v0 + max(0.0, min(1.0, lp.uv.y)) * dv


def append_mesh_into_bmesh(dst_bm, dst_uv, dst_df, dst_obj, src_mesh, mat_idx: int, xform: Matrix, weight_fn, flip_winding: bool = False):
    """Transforms and appends `src_mesh` into `dst_bm`, preserving UVs, smoothing, winding, and bone weights."""
    src_bm = bmesh.new()
    src_bm.from_mesh(src_mesh)
    src_uv = src_bm.loops.layers.uv.verify()
    vmap = {}
    new_verts = []
    new_faces = []
    for sv in src_bm.verts:
        nv = dst_bm.verts.new(xform @ sv.co)
        vmap[sv.index] = nv
        new_verts.append(nv)
    for sf in src_bm.faces:
        f_verts = [vmap[v.index] for v in sf.verts]
        f_uvs = [lp[src_uv].uv.copy() for lp in sf.loops]
        if flip_winding:
            f_verts = f_verts[::-1]
            f_uvs = f_uvs[::-1]
        try:
            nf = dst_bm.faces.new(f_verts)
            nf.material_index = mat_idx
            nf.smooth = True
            for lp, uv_pt in zip(nf.loops, f_uvs):
                lp[dst_uv].uv = uv_pt
            new_faces.append(nf)
        except ValueError:
            pass
    src_bm.free()
    assign_bm_vert_weights(dst_obj, dst_bm, dst_df, new_verts, weight_fn)
    return new_verts, new_faces


def fill_small_mesh_holes(mesh, max_sides: int = 36, label: str = ""):
    """Seals small/medium unintended open holes on decimated Hunyuan3D garments, inheriting adjacent UVs & outward normals."""
    bm = bmesh.new()
    bm.from_mesh(mesh)
    uv_layer = bm.loops.layers.uv.verify()
    b_edges = [e for e in bm.edges if e.is_boundary]
    if not b_edges:
        bm.free()
        return 0
    res = bmesh.ops.holes_fill(bm, edges=b_edges, sides=max_sides)
    new_faces = [g for g in res.get("faces", []) if isinstance(g, bmesh.types.BMFace)]
    if new_faces:
        new_fset = set(new_faces)
        # Inherit smooth UVs from each vertex's adjacent pre-existing loop so filled patches blend seamlessly!
        for f in new_faces:
            f.smooth = True
            for lp in f.loops:
                adj_uvs = [
                    olp[uv_layer].uv.copy()
                    for olp in lp.vert.link_loops
                    if olp.face not in new_fset
                ]
                if adj_uvs:
                    avg_uv = sum(adj_uvs, Vector((0.0, 0.0))) / len(adj_uvs)
                    lp[uv_layer].uv = avg_uv
        bmesh.ops.triangulate(bm, faces=new_faces)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.to_mesh(mesh)
        mesh.validate(verbose=False)
        mesh.update()
        if label:
            print(f"  [HoleFill] Sealed {len(new_faces)} open hole face(s) on {label} (max_sides={max_sides})")
    bm.free()
    return len(new_faces)


# ---------------------------------------------------------------------------
# 6. Round 2 Outfit Integrators (Phase 2A CrystalIdol & Phase 2B CozyKnit)
# ---------------------------------------------------------------------------

def integrate_crystal_idol_outfit(arm_obj, dress_low, boot_low):
    """
    Rebuilds `Miyuki_Outfit_CrystalIdol` from Hunyuan3D v2.1 sculpted dress (81011) + heeled boot (81611):
      - Unified 2048x2048 non-overlapping UV atlas (dress in [0.008..0.656, 0.344..0.992] = 1327x1327 square;
        boot in [0.672..0.992, 0.672..0.992] = 656x656 square; bottom strip reserved for crisp details)
      - Preserves exact 3 material slots (`miyuki.outfit_crystal_idol`, `miyuki.outfit_crystal_brooch`,
        `miyuki.outfit_crystal_ribbon`), translucent SpringBone ribbon tails (`IdolRibbon_L/R`),
        `IdolSkirt_F/B` SpringBone skirt weighting, `Body_Skin_IdolLimbs` occlusion boundaries,
        and all 6 morphs (`Body_*`, `Sit_Chair_Drape`, `Lean_Desk_Drape`).
    """
    old_idol = find_obj_exact_or_token("Miyuki_Outfit_CrystalIdol")
    dress_mat = (
        old_idol.material_slots[0].material
        if (old_idol and len(old_idol.material_slots) >= 1 and old_idol.material_slots[0].material)
        else make_mtoon_mat("miyuki.outfit_crystal_idol", base_rgba=(1, 1, 1, 1), shade_rgb=(0.56, 0.72, 0.90))
    )
    brooch_mat = (
        old_idol.material_slots[1].material
        if (old_idol and len(old_idol.material_slots) >= 2 and old_idol.material_slots[1].material)
        else make_mtoon_mat("miyuki.outfit_crystal_brooch", base_rgba=(0.74, 0.95, 1.0, 1.0), shade_rgb=(0.35, 0.72, 0.96), emissive_rgb=(0.18, 0.62, 0.88))
    )
    ribbon_mat = (
        old_idol.material_slots[2].material
        if (old_idol and len(old_idol.material_slots) >= 3 and old_idol.material_slots[2].material)
        else make_mtoon_mat("miyuki.outfit_crystal_ribbon", base_rgba=(0.48, 0.86, 1.0, 0.84), shade_rgb=(0.24, 0.62, 0.92), alpha_mode="BLEND", emissive_rgb=(0.08, 0.28, 0.48))
    )

    # Seal unintended open holes in decimated Hunyuan3D waist & bottom ruffles BEFORE UV remap & fitting!
    fill_small_mesh_holes(dress_low.data, max_sides=36, label="crystal_idol_dress")

    # 1. Fit Hunyuan3D crystal_idol_dress anatomically onto Miyuki (collar top ~1.352m, waist ~0.995m, hem ~0.605m)
    mn_d, mx_d, ctr_d, dims_d = get_world_bbox(dress_low)
    sz_d = (1.352 - 0.605) / max(1e-4, dims_d.z)
    sx_bod = 0.405
    sy_bod = 0.365
    # Measure bodice Y centroid around z_frac in [0.60..0.90] so collar/bust align dead-center over Miyuki's spine!
    bod_pts = [v.co for v in dress_low.data.vertices if v.co.z > mn_d.z + 0.58 * dims_d.z]
    y_bod_raw = sum(p.y for p in bod_pts) / max(1, len(bod_pts))
    x_bod_raw = sum(p.x for p in bod_pts) / max(1, len(bod_pts))
    # Measure skirt Y centroid around bottom half
    sk_pts = [v.co for v in dress_low.data.vertices if v.co.z < mn_d.z + 0.42 * dims_d.z]
    y_sk_raw = sum(p.y for p in sk_pts) / max(1, len(sk_pts))

    for v in dress_low.data.vertices:
        zf = (v.co.z - mn_d.z) / max(1e-4, dims_d.z)
        z_new = 0.605 + zf * (1.352 - 0.605)
        # Sleek bell-skirt refinement: gently streamline waist peplum ruffle (z~0.90..0.98) so hanging standing arms/wrists
        # clear cleanly without stabbing inside the white waist ruffle, while preserving lush pleated idol skirt flare below!
        sk_t = _smoothstep(0.56, 0.15, zf)
        peplum_w = _smoothstep(0.815, 0.910, z_new) * _smoothstep(1.015, 0.945, z_new)
        sx = sx_bod * (1.0 - 0.15 * sk_t) * (1.0 - 0.24 * peplum_w)
        sy = sy_bod * (1.0 - 0.08 * sk_t) * (1.0 - 0.12 * peplum_w)
        y_ref = y_bod_raw * (1.0 - sk_t) + y_sk_raw * sk_t
        y_tgt_ctr = -0.006 * (1.0 - sk_t) + 0.000 * sk_t
        x_new = (v.co.x - x_bod_raw) * sx
        y_new = (v.co.y - y_ref) * sy + y_tgt_ctr

        # Enforce smooth radial clearance over Body_Skin_IdolLimbs clavicle cap (z in 1.21..1.355) so ZERO skin pokes through collar!
        if 1.210 <= z_new <= 1.355:
            t_cl = max(0.0, min(1.0, (z_new - 1.220) / 0.115))
            # Pull ruffled front collar slightly forward (-10mm Y) & wider so white lace collar + sapphire gem stay 100% unbroken
            col_t = _smoothstep(1.245, 1.310, z_new)
            if y_new < 0.015:
                y_new -= 0.010 * col_t
            rx_min = 0.108 * (1.0 - t_cl) + 0.072 * t_cl
            ry_min = 0.078 * (1.0 - t_cl) + 0.064 * t_cl
            cy_cl = -0.010 * (1.0 - t_cl) + 0.002 * t_cl
            dy_cl = y_new - cy_cl
            ell = math.sqrt((x_new / max(1e-4, rx_min)) ** 2 + (dy_cl / max(1e-4, ry_min)) ** 2)
            if 0.15 < ell < 1.0:
                push = 1.0 / ell
                x_new *= push
                y_new = cy_cl + dy_cl * push

        # Gently hug open sleeveless side armhole rim inward toward Miyuki's torso/shoulder so Side view shows ZERO hollow grey void!
        if 1.190 <= z_new <= 1.325 and abs(x_new) > 0.082 and -0.050 <= y_new <= 0.055:
            arm_z = _smoothstep(1.190, 1.235, z_new) * _smoothstep(1.325, 1.285, z_new)
            arm_y = _smoothstep(-0.050, -0.015, y_new) * _smoothstep(0.055, 0.020, y_new)
            x_new *= (1.0 - 0.075 * arm_z * arm_y)

        # Keep upper-back bodice/collar ruffle cleanly IN FRONT of BackHair (y_bl <= 0.054m vs BackHair y_min=0.066m)
        # so ZERO sharp white spikes protrude behind shoulders in Side view or poke through BackHair!
        if z_new > 1.155 and y_new > 0.052:
            ub_w = _smoothstep(1.155, 1.225, z_new)
            y_clamped = 0.052 + (y_new - 0.052) * 0.14
            y_new = y_new * (1.0 - ub_w) + y_clamped * ub_w
        v.co = Vector((x_new, y_new, z_new))
    dress_low.data.update()

    # Remap dress UVs cleanly into top-left 1344x1344 square tile of unified 2048x2048 atlas:
    # u in [0.008..0.656], v in [0.344..0.992] (exact 1:1 square aspect!)
    remap_uvs_to_box(dress_low.data, 0.008, 0.344, 0.656, 0.992)

    # 2. Fit Hunyuan3D crystal_idol_boots onto Miyuki's L & R legs (z=[0.000..0.342], toe forward -Y, snowflake outer!)
    mn_b, mx_b, ctr_b, dims_b = get_world_bbox(boot_low)
    # Check raw boot orientation: shaft top (z > mn_b.z + 0.55*dims_b.z) vs toe (z < mn_b.z + 0.25*dims_b.z)
    top_b = [v.co for v in boot_low.data.vertices if v.co.z > mn_b.z + 0.55 * dims_b.z]
    bot_b = [v.co for v in boot_low.data.vertices if v.co.z < mn_b.z + 0.25 * dims_b.z]
    shaft_y_raw = sum(p.y for p in top_b) / max(1, len(top_b))
    shaft_x_raw = sum(p.x for p in top_b) / max(1, len(top_b))
    foot_y_min = min(p.y for p in bot_b)
    # Ensure toe points toward -Y (Miyuki forward!)
    if abs(min(p.y for p in bot_b) - shaft_y_raw) < abs(max(p.y for p in bot_b) - shaft_y_raw):
        apply_transform_to_mesh_verts(boot_low.data, Matrix.Rotation(math.radians(180.0), 4, "Z"))
        mn_b, mx_b, ctr_b, dims_b = get_world_bbox(boot_low)
        top_b = [v.co for v in boot_low.data.vertices if v.co.z > mn_b.z + 0.55 * dims_b.z]
        shaft_y_raw = sum(p.y for p in top_b) / max(1, len(top_b))
        shaft_x_raw = sum(p.x for p in top_b) / max(1, len(top_b))

    # Measure which X side has the embossed snowflake emblem (wider protrusion near z top)
    top_x_pos = max(p.x - shaft_x_raw for p in top_b)
    top_x_neg = max(shaft_x_raw - p.x for p in top_b)
    # For Left leg (+X), outer side is +X. Ensure canonical boot has outer snowflake on +X!
    snowflake_on_pos_x = top_x_pos >= top_x_neg

    sz_b = 0.342 / max(1e-4, dims_b.z)
    sx_b = 0.104 / max(1e-4, dims_b.x)
    sy_b = 0.228 / max(1e-4, dims_b.y)

    # Transform canonical boot to origin centered on shaft (x=0, y=0) with sole sitting cleanly at z=0.000
    for v in boot_low.data.vertices:
        z_new = (v.co.z - mn_b.z) * sz_b
        # Slight horizontal taper to track LowerLeg centerline from ankle (z=0.136, x=0.084) to mid-calf (z=0.342, x=0.079)
        x_new = (v.co.x - shaft_x_raw) * sx_b
        y_new = (v.co.y - shaft_y_raw) * sy_b + 0.008
        if not snowflake_on_pos_x:
            x_new = -x_new
        # Guarantee calf shaft (z >= 0.24) comfortably clears Body_Skin_IdolLimbs calf (r=0.044m)
        if z_new >= 0.22:
            r_calf = math.hypot(x_new, y_new - 0.006)
            if 0.015 < r_calf < 0.050:
                sc = 0.050 / r_calf
                x_new *= sc
                y_new = 0.006 + (y_new - 0.006) * sc
        v.co = Vector((x_new, y_new, z_new))
    boot_low.data.update()
    if not snowflake_on_pos_x:
        bm_tmp = bmesh.new()
        bm_tmp.from_mesh(boot_low.data)
        bmesh.ops.reverse_faces(bm_tmp, faces=bm_tmp.faces)
        bm_tmp.to_mesh(boot_low.data)
        bm_tmp.free()

    # Remap boot UVs cleanly into right 640x640 square tile of unified 2048x2048 atlas:
    # u in [0.672..0.992], v in [0.672..0.992] (exact 1:1 square aspect, zero overlap with dress!)
    remap_uvs_to_box(boot_low.data, 0.672, 0.672, 0.992, 0.992)

    # 3. Assemble final `Miyuki_Outfit_CrystalIdol` with all 3 material slots!
    new_mesh = bpy.data.meshes.new("Miyuki_Outfit_CrystalIdol")
    new_obj = bpy.data.objects.new("Miyuki_Outfit_CrystalIdol", new_mesh)
    bpy.context.collection.objects.link(new_obj)
    new_obj.data.materials.append(dress_mat)
    new_obj.data.materials.append(brooch_mat)
    new_obj.data.materials.append(ribbon_mat)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    df = bm.verts.layers.deform.verify()

    # Append sculpted Hunyuan3D Dress (slot 0)
    append_mesh_into_bmesh(bm, uv, df, new_obj, dress_low.data, 0, Matrix.Identity(4), idol_dress_weights, flip_winding=False)

    # Append fluted pearl-white rear under-petticoat ruffle bridging seed_81011's center-back bottom ruffle notch cleanly!
    # Tucked at matching hem height (z_bot=0.634m) with softly tapering lateral edges so it merges seamlessly behind surrounding ruffles.
    pet_n_u = 32
    pet_n_z = 6
    pet_ang0, pet_ang1 = math.radians(-52.0), math.radians(52.0)
    pet_grid = []
    for iz in range(pet_n_z):
        tz = iz / max(1, pet_n_z - 1)  # 0=top tucked under blue skirt -> 1=scalloped white petticoat hem
        z_base = 0.760 * (1.0 - tz) + 0.634 * tz
        r_base = 0.148 * (1.0 - tz) + 0.194 * tz
        row_vs = []
        for iu in range(pet_n_u):
            tu = iu / max(1, pet_n_u - 1)
            ang = pet_ang0 + (pet_ang1 - pet_ang0) * tu
            # Soft inward tuck at outer edges so the patch disappears smoothly behind neighboring Hunyuan3D ruffles
            edge_env = math.sin(tu * math.pi) ** 0.55
            pleat = math.cos(tu * math.pi * 12.0)
            r_pt = r_base + (0.011 * pleat * tz - 0.022 * (1.0 - edge_env))
            z_pt = z_base + 0.007 * math.sin(tu * math.pi * 12.0 + 0.6) * tz + 0.016 * (1.0 - edge_env) * tz
            # Back of dress is +Y in Blender
            pt = Vector((math.sin(ang) * r_pt, math.cos(ang) * r_pt + 0.004, z_pt))
            row_vs.append(bm.verts.new(pt))
        pet_grid.append(row_vs)
    pet_faces = []
    for iz in range(pet_n_z - 1):
        v0 = 0.280 - (0.280 - 0.025) * (iz / max(1, pet_n_z - 1))
        v1 = 0.280 - (0.280 - 0.025) * ((iz + 1) / max(1, pet_n_z - 1))
        for iu in range(pet_n_u - 1):
            u0 = 0.025 + (0.455 - 0.025) * (iu / max(1, pet_n_u - 1))
            u1 = 0.025 + (0.455 - 0.025) * ((iu + 1) / max(1, pet_n_u - 1))
            try:
                f = bm.faces.new((pet_grid[iz][iu], pet_grid[iz][iu + 1], pet_grid[iz + 1][iu + 1], pet_grid[iz + 1][iu]))
                f.material_index = 0
                f.smooth = True
                for lp, uv_pt in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                    lp[uv].uv = uv_pt
                pet_faces.append(f)
            except ValueError:
                pass
    if pet_faces:
        bmesh.ops.recalc_face_normals(bm, faces=pet_faces)
        # Ensure outward (+Y back) normal orientation
        for f in pet_faces:
            fc = f.calc_center_median()
            if f.normal.dot(Vector((fc.x, fc.y, 0.0))) < 0.0:
                f.normal_flip()
    pet_all_vs = [v for row in pet_grid for v in row]
    assign_bm_vert_weights(new_obj, bm, df, pet_all_vs, idol_dress_weights)

    # Append mirrored L (+X) & R (-X) sculpted Hunyuan3D Idol Boots (slot 0)
    append_mesh_into_bmesh(bm, uv, df, new_obj, boot_low.data, 0, Matrix.Translation((0.083, 0.0, 0.0)), leg_bone_weights, flip_winding=False)
    append_mesh_into_bmesh(
        bm, uv, df, new_obj, boot_low.data, 0,
        Matrix.Translation((-0.084, 0.0, 0.0)) @ Matrix.Diagonal((-1.0, 1.0, 1.0, 1.0)),
        leg_bone_weights,
        flip_winding=True,
    )

    # Exact BVHTree surface raycast on dress_low so BOTH waist snowflake brooch & collar gem sit 100% millimeter-flush (ZERO floating!)
    bm_ray = bmesh.new()
    bm_ray.from_mesh(dress_low.data)
    bvh_dress = BVHTree.FromBMesh(bm_ray)
    bm_ray.free()

    def _raycast_front_y(z_q: float, fallback_y: float) -> float:
        ys_hit = []
        for x_off in (-0.014, 0.0, 0.014):
            loc, _, _, _ = bvh_dress.ray_cast(Vector((x_off, -0.50, z_q)), Vector((0.0, 1.0, 0.0)), 0.70)
            if loc is not None and loc.y < 0.0:
                ys_hit.append(loc.y)
        return (min(ys_hit)) if ys_hit else fallback_y

    # Append glowing faceted 6-point Snowflake Waist Brooch (slot 1: `miyuki.outfit_crystal_brooch`) flush on front waist
    z_brooch = 0.992
    y_surface_waist = _raycast_front_y(z_brooch, -0.084)
    y_brooch = y_surface_waist - 0.0020
    for k in range(3):
        br_vs = build_box_plate(
            bm, uv, 1,
            Vector((0.0, y_brooch, z_brooch)),
            Vector((0.054, 0.007, 0.0080)),
            rot_euler=Euler((0.0, math.radians(k * 60.0), 0.0)),
        )
        assign_bm_vert_weights(new_obj, bm, df, br_vs, lambda _: {"J_Bip_C_Hips": 0.7, "J_Bip_C_Spine": 0.3})
    gem_vs = build_box_plate(bm, uv, 1, Vector((0.0, y_brooch - 0.0030, z_brooch)), Vector((0.020, 0.008, 0.020)), rot_euler=Euler((0.0, math.radians(45.0), 0.0)))
    assign_bm_vert_weights(new_obj, bm, df, gem_vs, lambda _: {"J_Bip_C_Hips": 0.7, "J_Bip_C_Spine": 0.3})
    print(f"  [CrystalIdol Brooch] Raycast front waist surface y={y_surface_waist:.4f} -> placed brooch flush at y={y_brooch:.4f}, z={z_brooch:.4f}")

    # Append glowing cyan crystal gem accent flush on collar brooch (slot 1)
    zc = 1.292
    yc = _raycast_front_y(zc, -0.076) - 0.0020
    cg_vs = build_box_plate(bm, uv, 1, Vector((0.0, yc, zc)), Vector((0.014, 0.007, 0.018)), rot_euler=Euler((0.0, 0.0, 0.0)))
    assign_bm_vert_weights(new_obj, bm, df, cg_vs, torso_bone_weights)

    # Append graceful flowing 14-station translucent SpringBone Ribbon Streamers (slot 2: `miyuki.outfit_crystal_ribbon`, rigged to IdolRibbon_L/R!)
    def _build_ribbon_streamer(side_sgn: float, start_pt: Vector, end_pt: Vector, mid_ctrl: Vector, max_w: float, wave_phase: float, n_steps: int = 14):
        px = "L" if side_sgn > 0 else "R"

        def rib_w(wco, p_side=px):
            z = wco.z
            # Smooth continuous SpringBone chain weights across Hips -> Rib1 -> Rib2 -> Rib3 (zero rigid stairstep!)
            if z >= 0.90:
                t = _smoothstep(0.955, 0.90, z)
                return {"J_Bip_C_Hips": 1.0 - 0.55 * t, f"J_Sec_IdolRib1_{p_side}": 0.55 * t}
            if z >= 0.72:
                t = _smoothstep(0.90, 0.72, z)
                return {f"J_Sec_IdolRib1_{p_side}": 1.0 - 0.70 * t, f"J_Sec_IdolRib2_{p_side}": 0.70 * t}
            if z >= 0.52:
                t = _smoothstep(0.72, 0.52, z)
                return {f"J_Sec_IdolRib2_{p_side}": 1.0 - 0.75 * t, f"J_Sec_IdolRib3_{p_side}": 0.75 * t}
            return {f"J_Sec_IdolRib3_{p_side}": 1.0}

        # Build thin double-sided silk ribbon strip (width cross-section of 4 verts around perimeter so normals & shading stay smooth!)
        rings = []
        for i in range(n_steps):
            t = i / max(1, n_steps - 1)
            # Quadratic Bezier spine + gentle silky S-wave flutter
            omt = 1.0 - t
            p = (omt * omt) * start_pt + (2.0 * omt * t) * mid_ctrl + (t * t) * end_pt
            p.x += side_sgn * 0.012 * math.sin(t * math.pi * 1.8 + wave_phase) * t
            p.y += 0.014 * math.sin(t * math.pi * 2.2 + wave_phase) * t
            # Elegant ribbon width profile: slender waist knot -> lush flowing mid-ribbon -> graceful tapered point
            if t < 0.12:
                w = max_w * (0.45 + 0.55 * (t / 0.12))
            elif t < 0.78:
                w = max_w * (1.0 + 0.18 * math.sin(((t - 0.12) / 0.66) * math.pi))
            else:
                w = max_w * max(0.08, 1.0 - ((t - 0.78) / 0.22) ** 1.35)
            # Orient ribbon face naturally tangent to back/side of skirt (angled ~25 deg outward so it reads gracefully from Front, 3/4, Side, AND Back!)
            ang_rot = side_sgn * math.radians(24.0 + 10.0 * t)
            tx = Vector((math.cos(ang_rot), math.sin(ang_rot), 0.0))
            tn = Vector((-math.sin(ang_rot), math.cos(ang_rot), 0.0)) * 0.0022
            # Subtle silk curl across ribbon width
            rings.append([
                p - tx * w - tn,
                p + tx * w - tn,
                p + tx * w + tn,
                p - tx * w + tn,
            ])
        vs = _build_lofted_tube_bm(bm, uv, 2, rings, u_range=(0.02, 0.98), v_range=(0.98, 0.02), cap_start=True, cap_end=True)
        assign_bm_vert_weights(new_obj, bm, df, vs, rib_w)
        return vs

    for sgn in (-1.0, 1.0):
        # Primary long cascading back-hip crystal organza ribbon (tucked cleanly beneath the back-waist bustle ruffle!)
        _build_ribbon_streamer(
            sgn,
            start_pt=Vector((sgn * 0.068, 0.132, 0.922)),
            mid_ctrl=Vector((sgn * 0.245, 0.178, 0.720)),
            end_pt=Vector((sgn * 0.285, 0.148, 0.405)),
            max_w=0.036,
            wave_phase=0.0 if sgn > 0 else 0.7,
            n_steps=14,
        )
        # Secondary shorter companion ribbon framing the primary streamer cleanly (never clipping upper waist ruffle!)
        _build_ribbon_streamer(
            sgn,
            start_pt=Vector((sgn * 0.052, 0.138, 0.918)),
            mid_ctrl=Vector((sgn * 0.180, 0.194, 0.745)),
            end_pt=Vector((sgn * 0.210, 0.172, 0.510)),
            max_w=0.026,
            wave_phase=1.1 if sgn > 0 else 1.8,
            n_steps=12,
        )

    bm.to_mesh(new_mesh)
    bm.free()
    new_mesh.validate(verbose=False)
    new_mesh.update()

    # Rebuild `Body_Skin_IdolLimbs` cleanly:
    #   1) Seamless clavicle + sleeveless underarm ribcage skin (z in 1.156..1.326m, outward normals -> ZERO side-armhole void!)
    #   2) High-res dense-elbow + precision-matched slender-wrist bare arms (7 elbow rings around x=0.327m; wrist ry=0.0176, rz=0.0119
    #      tucked invisibly inside Body.baked wrist with 100% LowerArm weight -> ZERO dance elbow kink or wrist cuff clipping!)
    #   3) Smooth continuous thighs up to z=0.765m (tapered inward inside skirt -> ZERO thigh-top gap!)
    skin_idol = find_obj_exact_or_token("Body_Skin_IdolLimbs")
    if skin_idol is not None:
        sk_mesh = skin_idol.data
        if sk_mesh.shape_keys:
            for kb in list(sk_mesh.shape_keys.key_blocks)[::-1]:
                skin_idol.shape_key_remove(kb)
        skin_idol.vertex_groups.clear()
        bm_si = bmesh.new()
        uv_si = bm_si.loops.layers.uv.verify()
        df_si = bm_si.verts.layers.deform.verify()

        # 1) Unified clavicle + sleeveless underarm torso skin
        torso_skin_rings = [
            _ellipse_ring(Vector((0.0,  0.004, 1.326)), 0.056, 0.048, 28, "Z"),
            _ellipse_ring(Vector((0.0,  0.000, 1.298)), 0.082, 0.052, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.002, 1.274)), 0.104, 0.056, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.003, 1.246)), 0.100, 0.055, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.004, 1.216)), 0.092, 0.051, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.005, 1.186)), 0.082, 0.045, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.005, 1.156)), 0.070, 0.038, 28, "Z"),
        ]
        ap_vs = _build_lofted_tube_bm(bm_si, uv_si, 0, torso_skin_rings, u_range=(0.72, 0.82), v_range=(0.28, 0.44), cap_start=False, cap_end=True)
        ap_vset = set(ap_vs)
        for f in bm_si.faces:
            if all(v in ap_vset for v in f.verts):
                fc = f.calc_center_median()
                radial = Vector((fc.x, fc.y - (-0.002), 0.0))
                if radial.length > 1e-4 and f.normal.dot(radial) < 0.0:
                    f.normal_flip()
        assign_bm_vert_weights(skin_idol, bm_si, df_si, ap_vs, torso_bone_weights)

        # 2) High-res dense-elbow & precision slender-wrist bare arms matching Body.baked wrist exactly
        arm_stations = [
            (0.080,  0.0050, 1.2980, 0.0410, 0.0410),
            (0.112,  0.0050, 1.3030, 0.0400, 0.0390),
            (0.155,  0.0050, 1.3020, 0.0360, 0.0350),
            (0.205,  0.0040, 1.3000, 0.0330, 0.0320),
            (0.255,  0.0032, 1.2990, 0.0310, 0.0300),
            (0.285,  0.0030, 1.2982, 0.0300, 0.0290),
            (0.308,  0.0028, 1.2978, 0.0295, 0.0285),
            (0.327,  0.0024, 1.2974, 0.0290, 0.0280),  # exact J_Bip_L/R_LowerArm elbow pivot
            (0.346,  0.0014, 1.2972, 0.0285, 0.0272),
            (0.368, -0.0005, 1.2972, 0.0275, 0.0260),
            (0.405, -0.0038, 1.2972, 0.0258, 0.0235),
            (0.445, -0.0068, 1.2974, 0.0228, 0.0195),
            (0.480, -0.0085, 1.2976, 0.0198, 0.0150),
            (0.502, -0.0091, 1.2978, 0.0184, 0.0127),
            (0.516, -0.0092, 1.2978, 0.0175, 0.0119),  # snugly inside Body.baked wrist (ry=0.0190, rz=0.0129), 100% LowerArm!
        ]
        for sgn in (-1.0, 1.0):
            arm_rings = []
            for ax_a, cy_a, cz_a, ry_a, rz_a in arm_stations:
                pts_a = _ellipse_ring(Vector((sgn * ax_a, cy_a, cz_a)), rz_a, ry_a, 24, "X")
                if sgn < 0:
                    pts_a = pts_a[::-1]
                arm_rings.append(pts_a)
            a_vs = _build_lofted_tube_bm(bm_si, uv_si, 0, arm_rings, u_range=(0.72, 0.83), v_range=(0.28, 0.46), cap_start=True, cap_end=True)
            a_vset = set(a_vs)
            for f in bm_si.faces:
                if all(v in a_vset for v in f.verts):
                    fc = f.calc_center_median()
                    radial = Vector((0.0, fc.y - (-0.002), fc.z - 1.298))
                    if radial.length > 1e-4 and f.normal.dot(radial) < 0.0:
                        f.normal_flip()
            assign_bm_vert_weights(skin_idol, bm_si, df_si, a_vs, lambda wco, s=sgn: arm_bone_weights(wco, s))

        # 3) Smooth continuous thighs up to z=0.765m
        z_samples_idol = [0.765, 0.705, 0.640, 0.560, 0.480, 0.395, 0.305]
        for sgn in (-1.0, 1.0):
            t_rings = []
            for z in z_samples_idol:
                if z >= 0.551:
                    t = max(0.0, min(1.0, (0.904 - z) / 0.353))
                    cx = sgn * (0.077 * (1.0 - t) + 0.074 * t)
                    cy = -0.002 - 0.001 * t
                    rx = 0.060 - 0.016 * t
                    ry = 0.062 - 0.017 * t
                    if z > 0.645:
                        hide_t = max(0.0, min(1.0, (z - 0.645) / 0.120))
                        rx *= (1.0 - 0.34 * hide_t)
                        ry *= (1.0 - 0.34 * hide_t)
                        cx *= (1.0 - 0.10 * hide_t)
                else:
                    t = max(0.0, min(1.0, (0.551 - z) / 0.415))
                    cx = sgn * (0.074 * (1.0 - t) + 0.084 * t)
                    cy = -0.003 + 0.012 * t
                    rx = 0.044 - 0.007 * t
                    ry = 0.045 - 0.006 * t
                t_rings.append(_ellipse_ring(Vector((cx, cy, z)), rx, ry, 20, "Z"))
            t_vs = _build_lofted_tube_bm(bm_si, uv_si, 0, t_rings, u_range=(0.70, 0.83), v_range=(0.26, 0.46), cap_start=True, cap_end=False)
            t_vset = set(t_vs)
            for f in bm_si.faces:
                if all(v in t_vset for v in f.verts):
                    fc = f.calc_center_median()
                    radial = Vector((fc.x - sgn * 0.076, fc.y - (-0.002), 0.0))
                    if radial.length > 1e-4 and f.normal.dot(radial) < 0.0:
                        f.normal_flip()
            assign_bm_vert_weights(skin_idol, bm_si, df_si, t_vs, leg_bone_weights)

        bm_si.to_mesh(sk_mesh)
        bm_si.free()
        sk_mesh.validate(verbose=False)
        sk_mesh.update()
        verify_zero_unweighted_verts(skin_idol)
        add_outfit_morphs_lbs(arm_obj, [skin_idol])
        print(f"[AAA Stage2] Rebuilt 'Body_Skin_IdolLimbs' (clavicle/underarm + 15-ring dense-elbow/slender-wrist arms + thighs, {len(sk_mesh.vertices)} verts, 6 morphs)")

    remove_object_and_mesh(old_idol)
    remove_object_and_mesh(dress_low)
    remove_object_and_mesh(boot_low)
    new_obj.name = "Miyuki_Outfit_CrystalIdol"
    new_obj.data.name = "Miyuki_Outfit_CrystalIdol"
    bind_to_armature(new_obj, arm_obj)
    verify_zero_unweighted_verts(new_obj)
    add_outfit_morphs_lbs(arm_obj, [new_obj])
    tris = sum(max(1, len(p.vertices) - 2) for p in new_mesh.polygons)
    print(f"[AAA Stage2] Integrated Hunyuan3D v2.1 'Miyuki_Outfit_CrystalIdol' ({len(new_mesh.vertices):,} verts, {tris:,} tris, 3 mats, 6 morphs, IdolRibbon/Skirt SpringBones)")
    return new_obj


def integrate_cozy_knit_outfit(arm_obj, card_low, slip_low):
    """
    Rebuilds `Miyuki_Outfit_CozyKnit` from Hunyuan3D v2.1 sculpted off-shoulder cable-knit cardigan torso +
    pleated sage skirt (82067) + plush cream indoor fleece slippers (82679) + high-res sculpted
    3D cable-knit T-pose sleeves & knee socks:
      - Uses exact geometric `bmesh.ops.bisect_plane` armhole slicing so zero jagged armpit flaps,
        zero waist holes, and zero overhanging collar wings remain, while preserving 100% of the
        sculpted braided cable-knit front, 6 wooden buttons, off-shoulder collar, and emerald pleated skirt.
      - Levels the tilted rear pleated skirt hem cleanly to z ~ 0.62m all 360 deg and extends
        `Body_Skin_KnitThighs` thighs to z = 0.785m so legs are 100% seamless from every angle!
      - Natural off-shoulder collar height (z_top = 1.284m) prevents high rear collar hump during AsmrHeadRest.
      - Strict Option 1 Visible-Hands ASMR guarantee: ribbed sage hollow inward-rolled sleeve cuffs cover
        `|x| in [0.448..0.490m]` with `-8mm` `Lean_Desk_Drape` pullback + flush wrist skin bridges.
    """
    old_knit = find_obj_exact_or_token("Miyuki_Outfit_CozyKnit")
    knit_mat = (
        old_knit.material_slots[0].material
        if (old_knit and len(old_knit.material_slots) >= 1 and old_knit.material_slots[0].material)
        else make_mtoon_mat("miyuki.outfit_cozy_knit", base_rgba=(1, 1, 1, 1), shade_rgb=(0.80, 0.78, 0.76))
    )

    # 1. Cleanly detach raw A-pose hanging sleeves from Hunyuan3D cardigan with ZERO armpit shards,
    #    ZERO back-swept sleeve stubs, and ZERO upper-back shoulder shelf!
    mn_c, mx_c, ctr_c, dims_c = get_world_bbox(card_low)
    torso_pts = [v.co for v in card_low.data.vertices if abs(v.co.x) < 0.30 and -0.10 < v.co.z < 0.45]
    x_ctr_raw = sum(p.x for p in torso_pts) / max(1, len(torso_pts))
    y_ctr_raw = sum(p.y for p in torso_pts) / max(1, len(torso_pts))

    bm_card = bmesh.new()
    bm_card.from_mesh(card_low.data)
    bm_card.verts.ensure_lookup_table()
    bm_card.edges.ensure_lookup_table()
    bm_card.faces.ensure_lookup_table()

    # Step 1A: Delete completely detached lower hanging sleeves & armpit-valley sleeve faces
    # Histogram-verified on seed_82067:
    #   z in [-0.20..+0.04]: cardigan hip extends up to ax=0.44, empty gap at [0.45..0.50], sleeve >= 0.50 -> cutoff ax > 0.460! (ZERO side-hip hole!)
    #   z in [+0.04..+0.195]: empty armpit air gap at |x-xc| in [0.31..0.35], sleeve >= 0.36 -> cutoff ax > 0.345!
    lower_sleeve_fs = []
    for f in bm_card.faces:
        fc = f.calc_center_median()
        ax = abs(fc.x - x_ctr_raw)
        if (-0.20 <= fc.z < 0.04 and ax > 0.460) or (0.04 <= fc.z <= 0.195 and ax > 0.345):
            lower_sleeve_fs.append(f)
    if lower_sleeve_fs:
        bmesh.ops.delete(bm_card, geom=lower_sleeve_fs, context="FACES")
        orph0 = [v for v in bm_card.verts if not v.link_faces]
        if orph0:
            bmesh.ops.delete(bm_card, geom=orph0, context="VERTS")

    # Step 1B: Continuous anatomical `bisect_plane` on upper sleeve attachment (z > 0.185) angled slightly
    # inward toward the rear (+Y) so 100% of front bust stays intact while 100% of back-swept sleeve stubs
    # and the asymmetric upper-back shoulder shelf are sliced cleanly and symmetrically on BOTH +X and -X!
    for sgn in (1.0, -1.0):
        bm_card.verts.ensure_lookup_table()
        bm_card.edges.ensure_lookup_table()
        bm_card.faces.ensure_lookup_table()
        upper_fs = [f for f in bm_card.faces if f.calc_center_median().z > 0.185 and (f.calc_center_median().x - x_ctr_raw) * sgn > 0.24]
        upper_es = list({e for f in upper_fs for e in f.edges})
        upper_vs = list({v for f in upper_fs for v in f.verts})
        if upper_fs:
            plane_co = Vector((x_ctr_raw + sgn * 0.356, y_ctr_raw, 0.35))
            plane_no = Vector((sgn * 0.99, 0.13, -0.04)).normalized()
            bmesh.ops.bisect_plane(
                bm_card,
                geom=upper_vs + upper_es + upper_fs,
                dist=1e-4,
                plane_co=plane_co,
                plane_no=plane_no,
                clear_outer=True,
                clear_inner=False,
            )

    # Step 1C: Keep only the main connected torso+skirt component (zero floating shards or hanging triangles!)
    orph1 = [v for v in bm_card.verts if not v.link_faces]
    if orph1:
        bmesh.ops.delete(bm_card, geom=orph1, context="VERTS")
    bm_card.verts.index_update()
    bm_card.verts.ensure_lookup_table()
    seen_c = set()
    comps_c = []
    for v in bm_card.verts:
        if v.index in seen_c:
            continue
        stk = [v]
        seen_c.add(v.index)
        comp = []
        while stk:
            cur = stk.pop()
            comp.append(cur)
            for e in cur.link_edges:
                nb = e.other_vert(cur)
                if nb.index not in seen_c:
                    seen_c.add(nb.index)
                    stk.append(nb)
        comps_c.append(comp)
    if len(comps_c) > 1:
        max_cc = max(len(c) for c in comps_c)
        drop_cc = [v for c in comps_c if len(c) < max_cc * 0.15 for v in c]
        if drop_cc:
            bmesh.ops.delete(bm_card, geom=drop_cc, context="VERTS")

    # Step 1D: Smoothly relax & tuck open armhole boundary vertices slightly inward AND seal BOTH bisected
    # armhole loops with recessed cream-knit armpit gusset caps so ZERO background sky, cavern, or blue hair
    # can EVER peek through behind the armpit from Side, 3/4, or Back views!
    bm_card.verts.ensure_lookup_table()
    bm_card.edges.ensure_lookup_table()
    uv_card = bm_card.loops.layers.uv.verify()
    armhole_bverts = []
    for v in bm_card.verts:
        if any(e.is_boundary for e in v.link_edges):
            if 0.10 <= v.co.z <= 0.64 and abs(v.co.x - x_ctr_raw) > 0.24:
                armhole_bverts.append(v)
    armhole_set = set(armhole_bverts)
    for _ in range(2):
        new_pos = {}
        for v in armhole_bverts:
            nbs = [e.other_vert(v) for e in v.link_edges if e.is_boundary and e.other_vert(v) in armhole_set]
            if len(nbs) >= 2:
                avg = sum((nb.co for nb in nbs), Vector((0, 0, 0))) / len(nbs)
                new_pos[v] = v.co.lerp(avg, 0.38)
        for v, co in new_pos.items():
            v.co = co
    for v in armhole_bverts:
        tuck_w = 1.0 - _smoothstep(0.50, 0.62, v.co.z)
        v.co.x = x_ctr_raw + (v.co.x - x_ctr_raw) * (1.0 - 0.08 * tuck_w)

    # Cap each one-sided armhole boundary loop (min_x > +0.18 or max_x < -0.18) with a smooth convex cream-knit gusset fan
    b_edges_all = [e for e in bm_card.edges if e.is_boundary]
    b_adj = {}
    for e in b_edges_all:
        b_adj.setdefault(e.verts[0], []).append(e)
        b_adj.setdefault(e.verts[1], []).append(e)
    visited_be = set()
    capped_armholes = 0
    armhole_cap_face_uv_tag = bm_card.faces.layers.int.new("armhole_cap")
    for e0 in b_edges_all:
        if e0 in visited_be:
            continue
        stk_e = [e0]
        visited_be.add(e0)
        loop_es = []
        loop_vs = set()
        while stk_e:
            ce = stk_e.pop()
            loop_es.append(ce)
            for v in ce.verts:
                loop_vs.add(v)
                for ne in b_adj.get(v, ()):
                    if ne not in visited_be:
                        visited_be.add(ne)
                        stk_e.append(ne)
        lxs = [v.co.x - x_ctr_raw for v in loop_vs]
        lzs = [v.co.z for v in loop_vs]
        # Strictly select ONLY the L (+X) and R (-X) bisected armhole openings (never top collar spanning -X..+X or bottom skirt hem!)
        is_left_arm = (min(lxs) > 0.16) and (max(lzs) > 0.15) and (len(loop_vs) >= 8)
        is_right_arm = (max(lxs) < -0.16) and (max(lzs) > 0.15) and (len(loop_vs) >= 8)
        if is_left_arm or is_right_arm:
            sgn_a = 1.0 if is_left_arm else -1.0
            ctr_l = sum((v.co for v in loop_vs), Vector((0, 0, 0))) / len(loop_vs)
            # Keep cap center nearly flush (0.97) so underarm contour is smooth & convex — ZERO concave shadow pocket!
            ctr_l.x = x_ctr_raw + sgn_a * (abs(ctr_l.x - x_ctr_raw) * 0.97)
            cv_cap = bm_card.verts.new(ctr_l)
            cap_fs = []
            for be in loop_es:
                v0, v1 = be.verts[0], be.verts[1]
                lf0 = be.link_faces[0] if be.link_faces else None
                if lf0 is not None:
                    fvs = list(lf0.verts)
                    i0, i1 = fvs.index(v0), fvs.index(v1)
                    if (i0 + 1) % len(fvs) == i1:
                        tri_vs = (v1, v0, cv_cap)
                    else:
                        tri_vs = (v0, v1, cv_cap)
                else:
                    tri_vs = (v0, v1, cv_cap)
                try:
                    nf = bm_card.faces.new(tri_vs)
                    nf.smooth = True
                    nf[armhole_cap_face_uv_tag] = 1
                    for lp in nf.loops:
                        lp[uv_card].uv = (0.50, 0.50)
                    cap_fs.append(nf)
                except ValueError:
                    pass
            if cap_fs:
                for cf in cap_fs:
                    if cf.normal.x * sgn_a < 0.0:
                        cf.normal_flip()
                capped_armholes += 1

    # Record face indices of armhole caps so after UV remap we can map them cleanly into the pure cream-knit sleeve tile!
    bm_card.faces.index_update()
    cap_face_indices = {f.index for f in bm_card.faces if f[armhole_cap_face_uv_tag] == 1}
    bm_card.faces.layers.int.remove(armhole_cap_face_uv_tag)

    bm_card.to_mesh(card_low.data)
    bm_card.free()
    card_low.data.validate(verbose=False)
    card_low.data.update()
    # Also seal any tiny stray decimation pinholes (e.g. chest pinholes <= 24 edges) cleanly!
    fill_small_mesh_holes(card_low.data, max_sides=24, label="cozy_knit_cardigan")
    print(f"  [CozyKnit Clean] Capped {capped_armholes} armhole loop(s) + preserved 100% of hip vertices (zero side hole or armpit cavern!)")

    # Fit sculpted Hunyuan3D cardigan torso + softly draped off-shoulder collar + 360-deg level pleated skirt onto Miyuki!
    mn_c2, mx_c2, _, dims_c2 = get_world_bbox(card_low)
    # Measure true front-back bbox midpoints for torso vs collar vs skirt so the sweater back stays slender & NEVER bulges into BackHair!
    tor_y_pts = [v.co.y for v in card_low.data.vertices if -0.05 <= v.co.z <= 0.42 and abs(v.co.x - x_ctr_raw) < 0.34]
    y_tor_mid = (0.5 * (min(tor_y_pts) + max(tor_y_pts))) if tor_y_pts else -0.095
    col_y_pts = [v.co.y for v in card_low.data.vertices if v.co.z > 0.48 and abs(v.co.x - x_ctr_raw) < 0.34]
    y_col_mid = (0.5 * (min(col_y_pts) + max(col_y_pts))) if col_y_pts else -0.010
    sk_y_pts = [v.co.y for v in card_low.data.vertices if v.co.z < -0.24]
    y_sk_ctr = (0.5 * (min(sk_y_pts) + max(sk_y_pts))) if sk_y_pts else 0.0
    sx_torso = 0.308
    sy_torso = 0.258
    for v in card_low.data.vertices:
        rx = v.co.x - x_ctr_raw
        rz = v.co.z
        zf = (rz - mn_c2.z) / max(1e-4, dims_c2.z)
        # Natural off-shoulder collar top at z=1.284m (clears bare shoulders cleanly & NEVER tips up behind ears during ASMR!)
        z_tor = 0.614 + zf * (1.284 - 0.614)
        sk_t = _smoothstep(0.94, 0.72, z_tor)
        col_t = _smoothstep(1.14, 1.275, z_tor)
        # Smooth continuous Y-midpoint from skirt (+0.03) -> torso (-0.095) -> upper collar (-0.01) so back depth NEVER steps or bulges!
        y_ref_cur = y_tor_mid * (1.0 - sk_t) * (1.0 - col_t) + y_sk_ctr * sk_t + y_col_mid * col_t * (1.0 - sk_t)
        ry_raw = v.co.y - y_ctr_raw
        ry_cur = v.co.y - y_ref_cur
        x_tor = rx * sx_torso * (1.0 + 0.09 * sk_t)
        y_shift = -0.012 * (1.0 - sk_t) * (1.0 - col_t) - 0.002 * col_t - 0.008 * sk_t
        y_tor = ry_cur * sy_torso * (1.0 + 0.16 * sk_t) + y_shift

        # Level seed_82067's rear-rising waist (+5.2cm) & pleated skirt hem (+13.0cm) in two smooth stages
        # so BOTH the cardigan bottom hem (~0.77m) AND emerald skirt hem (~0.612m) sit 100% level all 360 deg!
        if rz < 0.05:
            back_t = _smoothstep(-0.22, 0.36, ry_raw)
            waist_t = _smoothstep(0.05, -0.26, rz)
            hem_ext_t = _smoothstep(-0.23, -0.42, rz)
            z_tor -= (0.052 * waist_t + 0.078 * hem_ext_t) * back_t
            # Ensure skirt clears thighs generously 360 deg (both front -Y and back +Y) even at 100% Body_Thigh_Full!
            skirt_flare = _smoothstep(-0.18, -0.40, rz)
            x_tor *= (1.0 + 0.07 * skirt_flare)
            y_tor *= (1.0 + 0.14 * skirt_flare)
            # Enforce minimum radial clearance around both thighs (x=+-0.077, y=-0.002, r_thigh=0.062 -> skirt clears >=0.088!)
            if z_tor < 0.80:
                clr_w = _smoothstep(0.80, 0.72, z_tor)
                th_cx = 0.075 if x_tor >= 0.0 else -0.075
                dx_th = x_tor - th_cx
                dy_th = y_tor - (-0.002)
                d_th = math.hypot(dx_th, dy_th)
                min_r_th = 0.084
                if 0.015 < d_th < min_r_th:
                    push_th = (min_r_th - d_th) * clr_w
                    x_tor += (dx_th / d_th) * push_th
                    y_tor += (dy_th / d_th) * push_th

        # Gentle feminine curved scoop along front center off-shoulder neckline (eliminates hard flat chest ledge!)
        if z_tor > 1.225 and y_tor < -0.010 and abs(x_tor) < 0.095:
            scoop_x = _smoothstep(0.095, 0.025, abs(x_tor))
            scoop_z = _smoothstep(1.225, 1.284, z_tor)
            z_tor -= 0.010 * scoop_x * scoop_z

        # Gentle downward slope on rear top collar rim so it hugs off-shoulder nape cleanly during ASMR forward lean
        if z_tor > 1.242 and y_tor > 0.020:
            rear_col = _smoothstep(1.242, 1.284, z_tor) * _smoothstep(0.020, 0.070, y_tor)
            z_tor -= 0.012 * rear_col

        # Softly drape outer off-shoulder collar corners downward & rounded onto upper arms (ZERO boxy 90-deg shoulder corners!)
        if z_tor > 1.215 and abs(x_tor) > 0.084:
            corner_x = _smoothstep(0.084, 0.124, abs(x_tor))
            corner_z = _smoothstep(1.215, 1.284, z_tor)
            z_tor -= 0.018 * corner_x * corner_z
            y_tor *= (1.0 - 0.08 * corner_x * corner_z)

        # Enforce snug natural radial clearance (+6mm cloth thickness, NOT 32mm gap!) around Body_Skin_KnitThighs clavicle
        if 1.215 <= z_tor <= 1.288:
            rx_min, ry_min = 0.112, 0.062
            cy_cl = -0.006
            ell = math.sqrt((x_tor / rx_min) ** 2 + ((y_tor - cy_cl) / ry_min) ** 2)
            if 0.25 < ell < 1.0:
                x_tor *= (1.0 / ell)
                y_tor = cy_cl + (y_tor - cy_cl) * (1.0 / ell)

        # Keep ENTIRE mid-back & upper-back cardigan (z_tor >= 0.92) smoothly IN FRONT of Miyuki_HairBoots back hair
        # (Hair_back inner surface starts at y_bl=0.070m at z=0.98..1.28 -> clamping sweater back cleanly to y_bl <= 0.056m
        # eliminates BOTH the two black mid-back hair-tip lines AND any side-view blue hair poke-through with ZERO step cliff!)
        if z_tor > 0.90 and y_tor > 0.054:
            bh_w = _smoothstep(0.90, 1.02, z_tor)
            y_clamped = 0.054 + (y_tor - 0.054) * 0.16
            y_tor = y_tor * (1.0 - bh_w) + y_clamped * bh_w
        v.co = Vector((x_tor, y_tor, z_tor))
    card_low.data.update()

    # Remap cardigan+skirt xatlas UVs cleanly into top-left 1327x1327 square tile of unified 2048x2048 atlas:
    remap_uvs_to_box(card_low.data, 0.008, 0.344, 0.656, 0.992)
    # Map the sealed armhole gusset cap faces cleanly onto the pure cream-knit sleeve tile [0.74..0.90, 0.42..0.58]
    # so underarms match the cream cable-knit sleeve 100% seamlessly with ZERO dark seam or discolored blotch!
    if cap_face_indices and card_low.data.uv_layers.active is not None:
        uv_dat = card_low.data.uv_layers.active.data
        for poly in card_low.data.polygons:
            if poly.index in cap_face_indices:
                for li in poly.loop_indices:
                    vco = card_low.data.vertices[card_low.data.loops[li].vertex_index].co
                    u_cap = 0.76 + max(0.0, min(1.0, (vco.y + 0.06) / 0.12)) * 0.14
                    v_cap = 0.42 + max(0.0, min(1.0, (vco.z - 1.10) / 0.18)) * 0.14
                    uv_dat[li].uv = (u_cap, v_cap)
    card_low.data.update()

    # 2. Fit Hunyuan3D cozy_knit_slippers (seed 82679): raw toe points -X, heel +X -> rotate +90 deg Z so toe points -Y!
    mn_s, mx_s, ctr_s, dims_s = get_world_bbox(slip_low)
    if dims_s.x > dims_s.y * 1.15:
        apply_transform_to_mesh_verts(slip_low.data, Matrix.Rotation(math.radians(90.0), 4, "Z"))
        mn_s, mx_s, ctr_s, dims_s = get_world_bbox(slip_low)
    high_s = [v.co for v in slip_low.data.vertices if v.co.z > mn_s.z + 0.65 * dims_s.z]
    if high_s and (sum(p.y for p in high_s) / len(high_s)) < ctr_s.y:
        apply_transform_to_mesh_verts(slip_low.data, Matrix.Rotation(math.radians(180.0), 4, "Z"))
        mn_s, mx_s, ctr_s, dims_s = get_world_bbox(slip_low)

    sx_s = 0.104 / max(1e-4, dims_s.x)
    sy_s = 0.236 / max(1e-4, dims_s.y)
    sz_s = 0.088 / max(1e-4, dims_s.z)
    for v in slip_low.data.vertices:
        x_new = (v.co.x - ctr_s.x) * sx_s
        y_new = (v.co.y - ctr_s.y) * sy_s - 0.056
        z_new = (v.co.z - mn_s.z) * sz_s
        v.co = Vector((x_new, y_new, z_new))
    slip_low.data.update()

    # Remap slipper xatlas UVs into top-right 656x656 square tile of unified 2048x2048 atlas:
    remap_uvs_to_box(slip_low.data, 0.672, 0.672, 0.992, 0.992)

    # 3. Assemble final `Miyuki_Outfit_CozyKnit` (single material slot `miyuki.outfit_cozy_knit`)!
    new_mesh = bpy.data.meshes.new("Miyuki_Outfit_CozyKnit")
    new_obj = bpy.data.objects.new("Miyuki_Outfit_CozyKnit", new_mesh)
    bpy.context.collection.objects.link(new_obj)
    new_obj.data.materials.append(knit_mat)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    df = bm.verts.layers.deform.verify()

    # Target Miyuki T-pose arm centerline (along +X/-X)
    def miyuki_arm_center(ax_m: float):
        u = max(0.0, min(1.0, (ax_m - 0.115) / (0.486 - 0.115)))
        return (0.005 * (1.0 - u) + (-0.010) * u, 1.298 * (1.0 - u) + 1.296 * u)

    # Append sculpted Hunyuan3D Cardigan Torso + Off-Shoulder Collar + Leveled Pleated Skirt
    append_mesh_into_bmesh(bm, uv, df, new_obj, card_low.data, 0, Matrix.Identity(4), cozy_cardigan_skirt_weights, flip_winding=False)

    # Append Seamless High-Res 3D Sculpted Braided Cable-Knit T-Pose Sleeves (UV in mid-right cream knit tile [0.672..0.992, 0.344..0.656])
    # Natural sloped drop-shoulder entry tucked cleanly inside the bisected armhole beneath the off-shoulder collar!
    for sgn in (-1.0, 1.0):
        sl_stations = [
            (0.074, -0.004, 1.236, 0.056, 0.052),  # shoulder gusset staying cleanly in front of BackHair (max y=0.052m < 0.066m!)
            (0.110, -0.002, 1.260, 0.050, 0.044),  # softly rounded drop-shoulder contour pivoting cleanly over UpperArm joint!
            (0.154,  0.001, 1.285, 0.049, 0.045),  # graceful transition onto upper arm
            (0.215,  0.004, 1.293, 0.050, 0.047),
            (0.260, 0.003, 1.295, 0.048, 0.046),
            (0.308, 0.002, 1.294, 0.047, 0.044),
            (0.358, -0.001, 1.294, 0.045, 0.043),
            (0.405, -0.004, 1.295, 0.043, 0.041),
            (0.440, -0.007, 1.296, 0.041, 0.040),
            (0.456, -0.009, 1.296, 0.040, 0.039),  # meets ribbed sage cuff cleanly!
        ]
        n_seg_sl = 36
        s_rings = []
        for idx_r, (ax_s, cy_s, cz_s, ry_s, rz_s) in enumerate(sl_stations):
            u_r = idx_r / max(1, len(sl_stations) - 1)
            ring = []
            for k in range(n_seg_sl):
                ang = 2.0 * math.pi * k / n_seg_sl
                # Soft organic chunky 3D braided cable-knit relief + gentle cozy elbow slouch!
                braid_env = _smoothstep(0.10, 0.28, u_r) * (1.0 - _smoothstep(0.84, 1.0, u_r))
                cable_3d = 1.0 + braid_env * (0.018 * math.cos(ang * 8.0 + 0.55 * math.sin(u_r * math.pi * 6.0)) + 0.012 * math.sin(u_r * math.pi * 5.0))
                ring.append(Vector((sgn * ax_s, cy_s + math.cos(ang) * ry_s * cable_3d, cz_s + math.sin(ang) * rz_s * cable_3d)))
            if sgn < 0:
                ring = ring[::-1]
            s_rings.append(ring)
        sl_vs = _build_lofted_tube_bm(bm, uv, 0, s_rings, u_range=(0.685, 0.980), v_range=(0.356, 0.644), cap_start=True, cap_end=False)
        # Guarantee 100% outward radial normals on sleeve tubes
        sl_vset = set(sl_vs)
        for f in bm.faces:
            if all(v in sl_vset for v in f.verts):
                fc = f.calc_center_median()
                cy_c, cz_c = miyuki_arm_center(abs(fc.x))
                radial = Vector((0.0, fc.y - cy_c, fc.z - cz_c))
                if radial.length > 1e-4 and f.normal.dot(radial) < 0.0:
                    f.normal_flip()
        assign_bm_vert_weights(new_obj, bm, df, sl_vs, offshoulder_knit_weights)

        # Option 1 ASMR-Safe Ribbed Sage Hollow Inward-Rolled Sleeve Cuffs (|x| in [0.448..0.490m], inner lip 0.480m clears bare wrist bridge r=0.023m while staying 51mm+ proximal to Hand 0.541m!)
        cuff_specs = [
            (0.448, 0.041, 0.040),
            (0.462, 0.043, 0.042),
            (0.480, 0.041, 0.040),
            (0.490, 0.035, 0.034),
            (0.488, 0.029, 0.028),
            (0.480, 0.025, 0.024),  # smooth inward-rolled hollow cuff lip clearing bare wrist bridge r=0.023m!
        ]
        cf_rings = []
        for ax_c, ry_c, rz_c in cuff_specs:
            cy_c, cz_c = miyuki_arm_center(ax_c)
            pts = _ellipse_ring(Vector((sgn * ax_c, cy_c, cz_c)), rz_c, ry_c, 28, "X")
            if sgn < 0:
                pts = pts[::-1]
            if ax_c >= 0.452 and ry_c >= 0.032:
                pts = [
                    Vector((p.x, cy_c + (p.y - cy_c) * (1.0 + 0.028 * math.cos(k * 2.0 * math.pi * 14 / 28)),
                            cz_c + (p.z - cz_c) * (1.0 + 0.028 * math.cos(k * 2.0 * math.pi * 14 / 28))))
                    for k, p in enumerate(pts)
                ]
            cf_rings.append(pts)
        cf_vs = _build_lofted_tube_bm(bm, uv, 0, cf_rings, u_range=(0.685, 0.980), v_range=(0.020, 0.315))
        assign_bm_vert_weights(new_obj, bm, df, cf_vs, lambda wco, s=sgn: arm_bone_weights(wco, s))

    # Append High-Res Sculpted 3D Cable-Knit Knee Socks (z in [0.040..0.448], tucked neatly inside slipper without poking out front toe!)
    for sgn in (-1.0, 1.0):
        sock_z_specs = [
            (0.446, -0.002, 0.049, 0.050),
            (0.422, -0.002, 0.048, 0.049),
            (0.365,  0.001, 0.047, 0.048),
            (0.305,  0.004, 0.045, 0.046),
            (0.245,  0.006, 0.042, 0.043),
            (0.185,  0.008, 0.040, 0.041),
            (0.125,  0.008, 0.038, 0.040),
            (0.068, -0.012, 0.036, 0.056),
            (0.038, -0.036, 0.034, 0.072),
        ]
        n_seg_s = 32
        s_rings = []
        for z_s, cy_s, rx_s, ry_s in sock_z_specs:
            t_leg = max(0.0, min(1.0, (0.551 - z_s) / 0.415))
            cx_s = sgn * (0.074 * (1.0 - t_leg) + 0.084 * t_leg)
            ring = []
            for k in range(n_seg_s):
                ang = 2.0 * math.pi * k / n_seg_s
                rib_bump = 1.0 + (0.018 * math.cos(ang * 16.0) if z_s > 0.11 else 0.0)
                ring.append(Vector((cx_s + math.cos(ang) * rx_s * rib_bump, cy_s + math.sin(ang) * ry_s * rib_bump, z_s)))
            s_rings.append(ring)
        sock_vs = _build_lofted_tube_bm(bm, uv, 0, s_rings, u_range=(0.020, 0.640), v_range=(0.020, 0.315), cap_end=True)
        assign_bm_vert_weights(new_obj, bm, df, sock_vs, leg_bone_weights)

        # Cozy folded sage-ribbed sock top cuff with inward-tucked lip (z=0.415..0.450, cleanly clearing Body_Skin_KnitThighs!)
        sc_rings = [
            _ellipse_ring(Vector((sgn * 0.077, -0.001, 0.440)), 0.044, 0.045, 28, "Z"),
            _ellipse_ring(Vector((sgn * 0.077, -0.001, 0.450)), 0.052, 0.053, 28, "Z"),
            _ellipse_ring(Vector((sgn * 0.077, -0.001, 0.432)), 0.053, 0.054, 28, "Z"),
            _ellipse_ring(Vector((sgn * 0.077, -0.001, 0.412)), 0.050, 0.051, 28, "Z"),
        ]
        sc_vs = _build_lofted_tube_bm(bm, uv, 0, sc_rings, u_range=(0.685, 0.980), v_range=(0.020, 0.315))
        assign_bm_vert_weights(new_obj, bm, df, sc_vs, leg_bone_weights)

    # Append mirrored L (+X) & R (-X) sculpted Hunyuan3D Plush Cream Fleece Slippers
    append_mesh_into_bmesh(bm, uv, df, new_obj, slip_low.data, 0, Matrix.Translation((0.085, 0.0, 0.0)), leg_bone_weights, flip_winding=False)
    append_mesh_into_bmesh(
        bm, uv, df, new_obj, slip_low.data, 0,
        Matrix.Translation((-0.085, 0.0, 0.0)) @ Matrix.Diagonal((-1.0, 1.0, 1.0, 1.0)),
        leg_bone_weights,
        flip_winding=True,
    )

    bm.to_mesh(new_mesh)
    bm.free()
    new_mesh.validate(verbose=False)
    new_mesh.update()

    # Extend CozyKnit-scoped `Body_Skin_KnitThighs`:
    #   1) Full continuous thighs reaching z=0.785m (16cm inside leveled skirt -> ZERO floating-leg air gap from any angle!)
    #   2) Seamless bare distal-forearm/wrist bridges (|x| in [0.446..0.514m]) for Option 1 ASMR hollow sage cuffs!
    #   3) Rebuild all 6 morphs cleanly onto every vertex of `Body_Skin_KnitThighs`!
    skin_knit = find_obj_exact_or_token("Body_Skin_KnitThighs")
    if skin_knit is not None:
        sk_mesh = skin_knit.data
        n_old_sk = len(sk_mesh.vertices)
        if sk_mesh.shape_keys:
            for kb in list(sk_mesh.shape_keys.key_blocks)[::-1]:
                skin_knit.shape_key_remove(kb)
        bm_sk = bmesh.new()
        bm_sk.from_mesh(sk_mesh)
        uv_sk = bm_sk.loops.layers.uv.verify()
        df_sk = bm_sk.verts.layers.deform.verify()

        # Replace narrow clavicle/shoulder caps (z > 1.15) with wide unbroken bare clavicle/shoulder skin
        # so lowering arms in Standing or 100%-morph poses NEVER reveals dark hair triangles through a clavicle gap!
        old_upper_fs = [f for f in bm_sk.faces if f.calc_center_median().z > 1.15 and abs(f.calc_center_median().x) < 0.22]
        if old_upper_fs:
            bmesh.ops.delete(bm_sk, geom=old_upper_fs, context="FACES")
            orph_u = [v for v in bm_sk.verts if not v.link_faces]
            if orph_u:
                bmesh.ops.delete(bm_sk, geom=orph_u, context="VERTS")
        clav_rings = [
            _ellipse_ring(Vector((0.0,  0.002, 1.334)), 0.058, 0.046, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.001, 1.312)), 0.095, 0.050, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.005, 1.288)), 0.108, 0.054, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.006, 1.262)), 0.105, 0.056, 28, "Z"),
            _ellipse_ring(Vector((0.0, -0.006, 1.236)), 0.096, 0.052, 28, "Z"),
        ]
        clav_vs = _build_lofted_tube_bm(bm_sk, uv_sk, 0, clav_rings, u_range=(0.72, 0.82), v_range=(0.28, 0.44), cap_start=False, cap_end=True)
        clav_vset = set(clav_vs)
        for f in bm_sk.faces:
            if all(v in clav_vset for v in f.verts):
                fc = f.calc_center_median()
                radial = Vector((fc.x, fc.y - (-0.003), 0.0))
                if radial.length > 1e-4 and f.normal.dot(radial) < 0.0:
                    f.normal_flip()
        assign_bm_vert_weights(skin_knit, bm_sk, df_sk, clav_vs, offshoulder_knit_weights)
        for sgn in (-1.0, 1.0):
            sh_rings = [
                _ellipse_ring(Vector((sgn * 0.072, 0.002, 1.292)), 0.035, 0.035, 20, "X")[:: (1 if sgn > 0 else -1)],
                _ellipse_ring(Vector((sgn * 0.108, 0.002, 1.291)), 0.034, 0.034, 20, "X")[:: (1 if sgn > 0 else -1)],
                _ellipse_ring(Vector((sgn * 0.148, 0.002, 1.289)), 0.030, 0.030, 20, "X")[:: (1 if sgn > 0 else -1)],
            ]
            sh_vs = _build_lofted_tube_bm(bm_sk, uv_sk, 0, sh_rings, u_range=(0.72, 0.82), v_range=(0.28, 0.42), cap_start=True, cap_end=False)
            sh_vset = set(sh_vs)
            for f in bm_sk.faces:
                if all(v in sh_vset for v in f.verts):
                    fc = f.calc_center_median()
                    radial = Vector((0.0, fc.y - 0.002, fc.z - 1.291))
                    if radial.length > 1e-4 and f.normal.dot(radial) < 0.0:
                        f.normal_flip()
            assign_bm_vert_weights(skin_knit, bm_sk, df_sk, sh_vs, offshoulder_knit_weights)

        # Replace short thighs (z < 0.72) with full smooth thighs up to z=0.785m
        old_leg_fs = [f for f in bm_sk.faces if f.calc_center_median().z < 0.72]
        if old_leg_fs:
            bmesh.ops.delete(bm_sk, geom=old_leg_fs, context="FACES")
            orph_sk = [v for v in bm_sk.verts if not v.link_faces]
            if orph_sk:
                bmesh.ops.delete(bm_sk, geom=orph_sk, context="VERTS")
        z_samples_knit = [0.765, 0.705, 0.640, 0.560, 0.485, 0.405]
        for sgn in (-1.0, 1.0):
            t_rings = []
            for z in z_samples_knit:
                if z >= 0.551:
                    t = max(0.0, min(1.0, (0.904 - z) / 0.353))
                    cx = sgn * (0.077 * (1.0 - t) + 0.074 * t)
                    cy = -0.002 - 0.001 * t
                    rx = 0.060 - 0.016 * t
                    ry = 0.062 - 0.017 * t
                    # Taper hidden upper thigh above z=0.64m smoothly inward so ZERO skin ever pokes through pleated skirt waist (even at 100% Body_Thigh_Full + Body_Waist_Slim!)
                    if z > 0.635:
                        hide_t = max(0.0, min(1.0, (z - 0.635) / 0.130))
                        rx *= (1.0 - 0.36 * hide_t)
                        ry *= (1.0 - 0.38 * hide_t)
                        cx *= (1.0 - 0.12 * hide_t)
                else:
                    t = max(0.0, min(1.0, (0.551 - z) / 0.415))
                    cx = sgn * (0.074 * (1.0 - t) + 0.084 * t)
                    cy = -0.003 + 0.012 * t
                    rx = 0.044 - 0.007 * t
                    ry = 0.045 - 0.006 * t
                t_rings.append(_ellipse_ring(Vector((cx, cy, z)), rx, ry, 20, "Z"))
            t_vs = _build_lofted_tube_bm(bm_sk, uv_sk, 0, t_rings, u_range=(0.70, 0.83), v_range=(0.26, 0.46), cap_start=True, cap_end=False)
            assign_bm_vert_weights(skin_knit, bm_sk, df_sk, t_vs, leg_bone_weights)

        # Bare distal-forearm/wrist bridges matching Body.baked slender bare wrist
        for sgn in (-1.0, 1.0):
            w_stations = [
                (0.446, -0.008, 1.297, 0.022, 0.018),
                (0.474, -0.009, 1.298, 0.019, 0.015),
                (0.498, -0.010, 1.298, 0.016, 0.0125),
                (0.514, -0.010, 1.298, 0.014, 0.0115),
            ]
            w_rings = []
            for ax_w, cy_w, cz_w, ry_w, rz_w in w_stations:
                pts_w = _ellipse_ring(Vector((sgn * ax_w, cy_w, cz_w)), rz_w, ry_w, 20, "X")
                if sgn < 0:
                    pts_w = pts_w[::-1]
                w_rings.append(pts_w)
            w_vs = _build_lofted_tube_bm(bm_sk, uv_sk, 0, w_rings, u_range=(0.72, 0.83), v_range=(0.28, 0.46), cap_start=True, cap_end=False)
            w_vset = set(w_vs)
            for f in bm_sk.faces:
                if all(v in w_vset for v in f.verts):
                    fc = f.calc_center_median()
                    radial = Vector((0.0, fc.y - (-0.010), fc.z - 1.296))
                    if radial.length > 1e-4 and f.normal.dot(radial) < 0.0:
                        f.normal_flip()
            assign_bm_vert_weights(skin_knit, bm_sk, df_sk, w_vs, lambda wco, s=sgn: arm_bone_weights(wco, s))

        bm_sk.to_mesh(sk_mesh)
        bm_sk.free()
        sk_mesh.validate(verbose=False)
        sk_mesh.update()
        verify_zero_unweighted_verts(skin_knit)
        add_outfit_morphs_lbs(arm_obj, [skin_knit])
        print(f"[AAA Stage2] Extended 'Body_Skin_KnitThighs' thighs (z<=0.785m) + bare wrist bridges ({n_old_sk} -> {len(sk_mesh.vertices)} verts, 6 morphs rebuilt)")

    remove_object_and_mesh(old_knit)
    remove_object_and_mesh(card_low)
    remove_object_and_mesh(slip_low)
    new_obj.name = "Miyuki_Outfit_CozyKnit"
    new_obj.data.name = "Miyuki_Outfit_CozyKnit"
    bind_to_armature(new_obj, arm_obj)
    verify_zero_unweighted_verts(new_obj)
    add_outfit_morphs_lbs(arm_obj, [new_obj])
    tris = sum(max(1, len(p.vertices) - 2) for p in new_mesh.polygons)
    print(f"[AAA Stage2] Integrated Hunyuan3D v2.1 'Miyuki_Outfit_CozyKnit' ({len(new_mesh.vertices):,} verts, {tris:,} tris, Option-1 ASMR-safe cuffs |x|<=0.490m, 6 morphs)")
    return new_obj


# ---------------------------------------------------------------------------
# 7. Round 3 Integrator (Phase 3A Sculpted Honor Academy Boots)
# ---------------------------------------------------------------------------

def honor_boot_bone_weights(wco: Vector) -> dict:
    """Matches Body_Skin_Calves' smooth LowerLeg/Foot transition across z=[0.11..0.21] so calf and boot cuff flex in lockstep."""
    px = "L" if wco.x >= 0.0 else "R"
    z = wco.z
    if z >= 0.200:
        return {f"J_Bip_{px}_LowerLeg": 0.95, f"J_Bip_{px}_Foot": 0.05}
    if z >= 0.140:
        t = (0.200 - z) / 0.060  # 0 at z=0.200 -> 1 at z=0.140
        foot_w = 0.05 + 0.19 * t  # 0.05 -> 0.24 (matches Body_Skin_Calves 0.06..0.22!)
        return {f"J_Bip_{px}_LowerLeg": 1.0 - foot_w, f"J_Bip_{px}_Foot": foot_w}
    if z >= 0.105:
        t = (0.140 - z) / 0.035  # 0 at z=0.140 -> 1 at z=0.105
        foot_w = 0.24 + 0.76 * t  # 0.24 -> 1.00
        return {f"J_Bip_{px}_LowerLeg": 1.0 - foot_w, f"J_Bip_{px}_Foot": foot_w}
    if wco.y < -0.095:
        return {f"J_Bip_{px}_ToeBase": 0.75, f"J_Bip_{px}_Foot": 0.25}
    return {f"J_Bip_{px}_Foot": 1.0}


def integrate_honor_boots(arm_obj, boot_low):
    """
    Rebuilds `Miyuki_Boots_Honor` from Hunyuan3D v2.1 high-detail dark leather academy ankle boots
    (sculpted welt sole, low block heel, silver side ankle buckle & zipper hardware, leather creases):
      - Preserves exact mesh name `Miyuki_Boots_Honor` and material `miyuki.boots_leather`
      - Exact floor contact at z=0.0004m (standing & seated), shaft dead-centered on `Body_Skin_Calves`
        (x=±0.083m, y=+0.0185m, z_min=0.1416m, r_max=0.034m) with outer cuff radial clearance r>=0.045m
        and sunken interior cavity so calves never clip the inner cuff wall or top plug.
      - Mirrored L (+X) & R (-X) pair with outer buckle facing outward, 100% `honor_boot_bone_weights`
        (matched to Body_Skin_Calves ankle blend, zero unweighted verts), and all 6 LBS-exact Wardrobe 3.0 morphs.
    """
    old_boots = find_obj_exact_or_token("Miyuki_Boots_Honor")
    boot_mat = (
        old_boots.material_slots[0].material
        if (old_boots and len(old_boots.material_slots) >= 1 and old_boots.material_slots[0].material)
        else make_mtoon_mat("miyuki.boots_leather", base_rgba=(0.16, 0.18, 0.23, 1.0), shade_rgb=(0.11, 0.12, 0.18))
    )

    fill_small_mesh_holes(boot_low.data, max_sides=24, label="honor_boots")

    # Canonicalize single boot orientation: longest horizontal axis = Y (toe pointing -Y Miyuki forward!)
    mn_b, mx_b, ctr_b, dims_b = get_world_bbox(boot_low)
    if dims_b.x > dims_b.y * 1.12:
        apply_transform_to_mesh_verts(boot_low.data, Matrix.Rotation(math.radians(90.0), 4, "Z"))
        mn_b, mx_b, ctr_b, dims_b = get_world_bbox(boot_low)

    top_b = [v.co for v in boot_low.data.vertices if v.co.z > mn_b.z + 0.72 * dims_b.z]
    bot_b = [v.co for v in boot_low.data.vertices if v.co.z < mn_b.z + 0.28 * dims_b.z]
    shaft_y_raw = sum(p.y for p in top_b) / max(1, len(top_b))
    shaft_x_raw = sum(p.x for p in top_b) / max(1, len(top_b))
    # Toe extends farther from shaft axis than heel; ensure toe points toward -Y (Miyuki forward!)
    if abs(min(p.y for p in bot_b) - shaft_y_raw) < abs(max(p.y for p in bot_b) - shaft_y_raw):
        apply_transform_to_mesh_verts(boot_low.data, Matrix.Rotation(math.radians(180.0), 4, "Z"))
        mn_b, mx_b, ctr_b, dims_b = get_world_bbox(boot_low)
        top_b = [v.co for v in boot_low.data.vertices if v.co.z > mn_b.z + 0.72 * dims_b.z]
        shaft_y_raw = sum(p.y for p in top_b) / max(1, len(top_b))
        shaft_x_raw = sum(p.x for p in top_b) / max(1, len(top_b))

    # Measure robust upper-cuff bbox midpoint (less skewed by outer buckle than mean)
    cuff_pts = [v.co for v in boot_low.data.vertices if v.co.z > mn_b.z + 0.76 * dims_b.z]
    if cuff_pts:
        cxs = sorted(p.x for p in cuff_pts)
        cys = sorted(p.y for p in cuff_pts)
        # 15th/85th percentile midpoint ignores thin buckle protrusion
        shaft_x_raw = 0.5 * (cxs[int(len(cxs) * 0.15)] + cxs[int(len(cxs) * 0.85)])
        shaft_y_raw = 0.5 * (cys[int(len(cys) * 0.15)] + cys[int(len(cys) * 0.85)])

    # Detect outer buckle protrusion on shaft (+X vs -X) so buckle faces outward (+X on Left leg, mirrored to -X on Right!)
    buckle_pts = [v.co for v in boot_low.data.vertices if mn_b.z + 0.45 * dims_b.z <= v.co.z <= mn_b.z + 0.88 * dims_b.z]
    out_pos_x = max((p.x - shaft_x_raw for p in buckle_pts), default=0.0)
    out_neg_x = max((shaft_x_raw - p.x for p in buckle_pts), default=0.0)
    buckle_on_pos_x = out_pos_x >= out_neg_x

    # Fit cleanly to Miyuki's ankle/lower-calf academy proportions:
    # Body_Skin_Calves: x=±0.083, y=+0.0185, z_min=0.1416m, r_max=0.034m -> boot cuff z_top=0.204m centered on (0, +0.0185)!
    target_h = 0.204
    target_w = 0.098
    target_l = 0.232
    sz_b = target_h / max(1e-4, dims_b.z)
    sx_b = target_w / max(1e-4, dims_b.x)
    sy_b = target_l / max(1e-4, dims_b.y)
    calf_cy = 0.0185

    for v in boot_low.data.vertices:
        z_new = 0.0004 + (v.co.z - mn_b.z) * sz_b
        x_new = (v.co.x - shaft_x_raw) * sx_b
        y_new = (v.co.y - shaft_y_raw) * sy_b + calf_cy
        if not buckle_on_pos_x:
            x_new = -x_new
        # Guarantee smooth calf clearance above z=0.132m around exact Body_Skin_Calves axis (0, +0.0185):
        # Outer shaft wall is expanded to r >= 0.045..0.048m; interior closed cap vertices (r < 0.028m)
        # are recessed below z=0.136m (underneath Body_Skin_Calves z_min=0.1416m) for a clean hollow cuff cavity!
        if z_new >= 0.132:
            r_c = math.hypot(x_new, y_new - calf_cy)
            min_r = 0.0450 + 0.0035 * _smoothstep(0.132, 0.204, z_new)
            if r_c < 0.026:
                z_new = min(z_new, 0.135)
            elif r_c < min_r:
                sc = min_r / max(1e-5, r_c)
                x_new *= sc
                y_new = calf_cy + (y_new - calf_cy) * sc
        v.co = Vector((x_new, y_new, z_new))
    boot_low.data.update()

    if not buckle_on_pos_x:
        bm_tmp = bmesh.new()
        bm_tmp.from_mesh(boot_low.data)
        bmesh.ops.reverse_faces(bm_tmp, faces=bm_tmp.faces)
        bm_tmp.to_mesh(boot_low.data)
        bm_tmp.free()

    # Assemble L (+X) & R (-X) pair onto Miyuki_Boots_Honor
    new_mesh = bpy.data.meshes.new("Miyuki_Boots_Honor")
    new_obj = bpy.data.objects.new("Miyuki_Boots_Honor", new_mesh)
    bpy.context.collection.objects.link(new_obj)
    new_obj.data.materials.append(boot_mat)

    bm = bmesh.new()
    uv = bm.loops.layers.uv.verify()
    df = bm.verts.layers.deform.verify()

    # Align ankle center to Miyuki's exact LowerLeg/Foot axis (L: x=+0.083, R: x=-0.083)
    append_mesh_into_bmesh(bm, uv, df, new_obj, boot_low.data, 0, Matrix.Translation((0.083, 0.0, 0.0)), honor_boot_bone_weights, flip_winding=False)
    append_mesh_into_bmesh(
        bm, uv, df, new_obj, boot_low.data, 0,
        Matrix.Translation((-0.083, 0.0, 0.0)) @ Matrix.Diagonal((-1.0, 1.0, 1.0, 1.0)),
        honor_boot_bone_weights,
        flip_winding=True,
    )

    bm.to_mesh(new_mesh)
    bm.free()
    new_mesh.validate(verbose=False)
    new_mesh.update()

    remove_object_and_mesh(old_boots)
    remove_object_and_mesh(boot_low)
    new_obj.name = "Miyuki_Boots_Honor"
    new_obj.data.name = "Miyuki_Boots_Honor"
    bind_to_armature(new_obj, arm_obj)
    verify_zero_unweighted_verts(new_obj)
    add_outfit_morphs_lbs(arm_obj, [new_obj])
    mn_f, mx_f, _, _ = get_world_bbox(new_obj)
    tris = sum(max(1, len(p.vertices) - 2) for p in new_mesh.polygons)
    print(f"[AAA Stage2] Integrated Hunyuan3D v2.1 'Miyuki_Boots_Honor' ({len(new_mesh.vertices):,} verts, {tris:,} tris, z=[{mn_f.z:.4f}..{mx_f.z:.4f}], 6 morphs)")
    return new_obj


def main() -> int:
    args = parse_args()
    clear_scene_keep_addons()

    repo_root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    with open(args.manifest, "r", encoding="utf-8") as f:
        manifest = json.load(f)
    with open(args.selection, "r", encoding="utf-8") as f:
        selection = json.load(f)

    manifest_by_id = {a["id"]: a for a in manifest["assets"]}

    bpy.ops.import_scene.vrm(filepath=args.input)
    bpy.context.view_layer.update()

    arm_obj = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm_obj is None:
        print("ERROR: No Armature found in input VRM", file=sys.stderr)
        return 1

    # 1. Sculpt shape-key-safe 3D curled upper eyelashes on Face
    face_obj = find_obj_exact_or_token("Face")
    sculpt_3d_curled_eyelashes_shape_key_safe(face_obj)

    # 2. Process ALL selected Stage 1 assets up to args.round (cumulative so Round 1 accessories stay intact in Round 2+!)
    os.makedirs(args.bakes_dir, exist_ok=True)
    bake_manifest = {}
    round2_staged = {}  # holds low-poly pre-baked meshes & map dirs for multi-part outfits

    for aid, sel_info in selection.get("assets", {}).items():
        if int(sel_info.get("round", 1)) > args.round:
            continue
        raw_glb_rel = sel_info.get("selected_glb")
        if not raw_glb_rel:
            continue
        raw_glb = os.path.join(repo_root, raw_glb_rel)
        if not os.path.exists(raw_glb):
            print(f"[AAA Stage2] Warning: missing GLB {raw_glb}, skipping {aid}")
            continue

        cfg = manifest_by_id.get(aid, {})
        if cfg.get("kind") in ("scene_prop", "scene_props"):
            continue
        target_tris = int(cfg.get("target_tris", 5000))
        bake_size = int(cfg.get("bake_size", 1024))
        fit_cfg = cfg.get("fit_bounds_blender", {})
        asset_bake_dir = os.path.join(args.bakes_dir, aid)

        print(f"\n[AAA Stage2] Integrating '{aid}' from {raw_glb_rel} (target_tris={target_tris}, bake={bake_size}px) ...")
        high_obj = import_and_merge_glb(raw_glb, aid)
        if aid == "acc_glasses":
            strip_glasses_opaque_lenses_and_level(high_obj)
        preserve_uvs = (cfg.get("generator") == "hunyuan3d_2_1")
        low_obj = retopo_and_unwrap(high_obj, target_tris, aid, preserve_existing_uvs=preserve_uvs)
        baked_maps = bake_high_to_low_maps(high_obj, low_obj, asset_bake_dir, size=bake_size, tight_cage=preserve_uvs)

        # Clean up high-poly source after baking
        bpy.data.objects.remove(high_obj, do_unlink=True)

        if aid == "acc_headphones":
            integrate_headphones(arm_obj, low_obj, fit_cfg)
            mat_name = "miyuki.acc_headphones_body"
        elif aid == "acc_glasses":
            integrate_glasses(arm_obj, low_obj, fit_cfg)
            mat_name = "miyuki.acc_glasses_frame"
        elif aid == "bloom_crests":
            integrate_bloom_crests(arm_obj, low_obj, fit_cfg)
            mat_name = "miyuki.crest_metallic"
        elif aid == "hair_snowflake_pin":
            integrate_hair_snowflake_pins(arm_obj, low_obj)
            mat_name = "miyuki.hairpin_metallic"
        elif aid in ("crystal_idol_dress", "crystal_idol_boots", "cozy_knit_cardigan", "cozy_knit_slippers"):
            round2_staged[aid] = (low_obj, baked_maps, cfg)
            continue
        elif aid == "honor_boots":
            integrate_honor_boots(arm_obj, low_obj)
            bake_manifest["honor_boots"] = {
                "material": "miyuki.boots_leather",
                "mode": "honor_boots_1k",
                "delight_strength": float(cfg.get("delight_strength", 0.58)),
                "normal_scale": 0.58,
                "maps": baked_maps,
            }
            continue
        else:
            bpy.data.objects.remove(low_obj, do_unlink=True)
            continue

        bake_manifest[aid] = {
            "material": mat_name,
            "delight_strength": float(cfg.get("delight_strength", 0.60)),
            "maps": baked_maps,
        }

    # 3. Assemble Round 2 Multi-Part Outfits with Unified 2048x2048 Composite Atlas Metadata
    if args.round >= 2 and "crystal_idol_dress" in round2_staged and "crystal_idol_boots" in round2_staged:
        dress_low, dress_maps, dress_cfg = round2_staged["crystal_idol_dress"]
        boot_low, boot_maps, _ = round2_staged["crystal_idol_boots"]
        integrate_crystal_idol_outfit(arm_obj, dress_low, boot_low)
        bake_manifest["crystal_idol_outfit"] = {
            "material": "miyuki.outfit_crystal_idol",
            "mode": "unified_2k_outfit",
            "outfit_style": "crystal_idol",
            "texture_prefix": "miyuki_crystal_idol",
            "delight_strength": float(dress_cfg.get("delight_strength", 0.58)),
            "normal_scale": 0.48,
            "parts": [
                {"name": "dress", "uv_box": [0.008, 0.344, 0.656, 0.992], "maps": dress_maps},
                {"name": "boots", "uv_box": [0.672, 0.672, 0.992, 0.992], "maps": boot_maps},
            ],
            "procedural_tiles": [
                {"kind": "idol_petticoat_white", "uv_box": [0.008, 0.008, 0.480, 0.312]},
            ],
        }

    if args.round >= 2 and "cozy_knit_cardigan" in round2_staged and "cozy_knit_slippers" in round2_staged:
        card_low, card_maps, card_cfg = round2_staged["cozy_knit_cardigan"]
        slip_low, slip_maps, _ = round2_staged["cozy_knit_slippers"]
        integrate_cozy_knit_outfit(arm_obj, card_low, slip_low)
        bake_manifest["cozy_knit_outfit"] = {
            "material": "miyuki.outfit_cozy_knit",
            "mode": "unified_2k_outfit",
            "outfit_style": "cozy_knit",
            "texture_prefix": "miyuki_cozy_knit",
            "delight_strength": float(card_cfg.get("delight_strength", 0.64)),
            "normal_scale": 0.62,
            "parts": [
                {"name": "cardigan", "uv_box": [0.008, 0.344, 0.656, 0.992], "maps": card_maps},
                {"name": "slippers", "uv_box": [0.672, 0.672, 0.992, 0.992], "maps": slip_maps},
            ],
            "procedural_tiles": [
                {"kind": "cream_knit_sleeves", "uv_box": [0.672, 0.344, 0.992, 0.656]},
                {"kind": "oatmeal_knit_socks", "uv_box": [0.008, 0.008, 0.656, 0.328]},
                {"kind": "sage_ribbed_cuffs", "uv_box": [0.672, 0.008, 0.992, 0.328]},
            ],
        }

    # Save Stage 2 bake index for bake_character_2_0.py
    with open(os.path.join(args.bakes_dir, "bake_manifest.json"), "w", encoding="utf-8") as f:
        json.dump(bake_manifest, f, indent=2)

    # Validate every mesh before glTF/VRM export so zero invalid-topology warnings occur
    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj.data is not None:
            if obj.data.validate(verbose=False):
                print(f"[AAA Stage2] Cleaned invalid geometry indices on '{obj.name}'")
            obj.data.update()

    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None:
        ext.spec_version = "1.0"

    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    bpy.ops.export_scene.vrm(
        filepath=args.output,
        armature_object_name=arm_obj.name,
        ignore_warning=True,
    )
    print(f"\n[AAA Stage2] Exported integrated AAA VRM -> {args.output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
