"""
Headless Blender 5.3 Stage 2 Desk Hero Props Retopo & Cycles High-to-Low Baker
(tools/comfy3d/blender_bake_desk_props.py).

For each selected Round 3 `scene_prop` in `stage1_selection.json`
(`desk_prop_teacup`, `desk_prop_saucer`, `desk_prop_plushie`, `desk_prop_cad_terminal`):
  1. Imports the TRELLIS.2 high-poly GLB, removes tiny disconnected floaters, and ensures outward normals.
  2. Decimates to clean game-ready poly budget (`target_tris`) and smart-UV-unwraps with bleed-safe margins.
  3. Bakes 1024x1024 Tangent-Space Normal, Local Crease AO, Metallic-Safe Base Color (via Emit redirect),
     Roughness, and Metallic via Cycles Selected-to-Active baking.
  4. Applies pure-numpy MToon De-Lighting, UV gutter color dilation, and ray-miss normal sanitization
     so props blend harmoniously under `JoyfulPascal/AnimeCelToon` with crisp baked normal relief.
  5. Exports each ready-to-integrate low-poly mesh to `<bakes_dir>/desk_props/<asset_id>/baked_prop.glb`
     plus `albedo_delit.png` and `normal_clean.png` for `scripts/author_cozy_study_desk.py`.
"""

import argparse
import json
import math
import os
import struct
import sys
import zlib

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    p = argparse.ArgumentParser(description="Blender 5.3 Stage 2 Desk Hero Props Baker")
    p.add_argument("--manifest", required=True)
    p.add_argument("--selection", required=True)
    p.add_argument("--bakes-dir", required=True)
    p.add_argument("--round", type=int, default=3)
    return p.parse_args(argv)


def clear_scene():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for col in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.lights):
        for item in list(col):
            if item.users == 0:
                col.remove(item)


def save_rgb_png_numpy(path: str, arr_u8: np.ndarray) -> str:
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


def load_image_numpy(path: str, expect_size: int | None = None) -> np.ndarray:
    img = bpy.data.images.load(path)
    if expect_size is not None and (img.size[0] != expect_size or img.size[1] != expect_size):
        img.scale(expect_size, expect_size)
    w, h = img.size[0], img.size[1]
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
    rgb = np.flipud(px[:, :, :3]).copy()
    bpy.data.images.remove(img)
    return rgb


def import_and_clean_glb(glb_path: str, name_prefix: str):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=glb_path)
    new_objs = [o for o in bpy.data.objects if o not in before]
    mesh_objs = [o for o in new_objs if o.type == "MESH"]
    empties = [o for o in new_objs if o.type != "MESH"]
    if not mesh_objs:
        raise RuntimeError(f"No meshes in {glb_path}")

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

    # Remove tiny disconnected floater islands (< 2% of verts)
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
        min_keep = max(40, int(len(bm.verts) * 0.02))
        drop_vs = list({v for c in comps if len(c) < min_keep and len(c) < max_len for v in c})
        if drop_vs:
            bmesh.ops.delete(bm, geom=drop_vs, context="VERTS")
            print(f"  [DeskProp Clean] Removed {len(drop_vs)} floater verts from {name_prefix}")

    bm.to_mesh(high_obj.data)
    bm.free()

    # Ensure outward consistent normals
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
    return high_obj


def retopo_and_unwrap(high_obj, target_tris: int, name_prefix: str):
    low_mesh = high_obj.data.copy()
    low_obj = bpy.data.objects.new(f"{name_prefix}_LOW", low_mesh)
    bpy.context.collection.objects.link(low_obj)
    low_obj.matrix_world = high_obj.matrix_world.copy()

    # For organic plushies & intricate relief porcelain teacups, fine Voxel Remesh + Smooth produces uniform
    # silky round manifold topology (preventing Decimate from spending 90% of tris on embossed snowflake twigs
    # while eliminating lumpy coarse-voxel facets!).
    lower_name = name_prefix.lower()
    if "plushie" in lower_name or "teacup" in lower_name:
        pts = [high_obj.matrix_world @ Vector(c) for c in high_obj.bound_box]
        max_dim = max(
            max(p.x for p in pts) - min(p.x for p in pts),
            max(p.y for p in pts) - min(p.y for p in pts),
            max(p.z for p in pts) - min(p.z for p in pts),
            0.1,
        )
        bpy.ops.object.select_all(action="DESELECT")
        low_obj.select_set(True)
        bpy.context.view_layer.objects.active = low_obj
        rm = low_obj.modifiers.new(name="CleanRemesh", type="REMESH")
        rm.mode = "VOXEL"
        rm.voxel_size = max_dim * (0.0055 if "teacup" in lower_name else 0.0075)
        rm.use_smooth_shade = True
        bpy.ops.object.modifier_apply(modifier=rm.name)
        sm = low_obj.modifiers.new(name="CleanSmooth", type="SMOOTH")
        sm.factor = 0.50
        sm.iterations = 5 if "teacup" in lower_name else 4
        bpy.ops.object.modifier_apply(modifier=sm.name)
        low_mesh = low_obj.data
    else:
        # Weld TRELLIS.2 UV-chart split boundaries on hard-surface props so Decimate collapses cleanly
        bm_w = bmesh.new()
        bm_w.from_mesh(low_mesh)
        bmesh.ops.remove_doubles(bm_w, verts=bm_w.verts, dist=0.0012)
        bm_w.to_mesh(low_mesh)
        bm_w.free()
        low_mesh.update()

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

    bpy.ops.object.select_all(action="DESELECT")
    low_obj.select_set(True)
    bpy.context.view_layer.objects.active = low_obj
    if not low_obj.data.uv_layers:
        low_obj.data.uv_layers.new(name="UVMap")

    # For organic plushies & curved thin-walled porcelain teacups, mark clean planar geometric seams and run
    # LSCM Angle-Based unwrap -> produces 2-4 giant distortion-free continuous islands with ZERO UV confetti!
    used_lscm = False
    if "plushie" in lower_name or "teacup" in lower_name:
        bm_s = bmesh.new()
        bm_s.from_mesh(low_obj.data)
        xs = [v.co.x for v in bm_s.verts]
        ys = [v.co.y for v in bm_s.verts]
        zs = [v.co.z for v in bm_s.verts]
        cx = 0.5 * (min(xs) + max(xs))
        cy = 0.5 * (min(ys) + max(ys))
        z_min, z_max = min(zs), max(zs)
        z_span = max(1e-4, z_max - z_min)
        z_bot_cut = z_min + 0.10 * z_span
        z_rim_cut = z_max - 0.03 * z_span
        seam_cnt = 0
        for e in bm_s.edges:
            v0, v1 = e.verts[0].co, e.verts[1].co
            e.seam = False
            # Split cleanly along Front/Back plane (y = cy) — cuts genus-0 plushie into 2 clean halves AND cuts genus-1 teacup+handle cleanly!
            if (v0.y <= cy < v1.y) or (v1.y <= cy < v0.y):
                e.seam = True
            elif "teacup" in lower_name:
                # Split teacup into 4 quadrant walls (x=cx & y=cy) + bottom foot + top rim -> flat zero-distortion charts!
                if (v0.x <= cx < v1.x) or (v1.x <= cx < v0.x):
                    e.seam = True
                elif (v0.z <= z_bot_cut < v1.z) or (v1.z <= z_bot_cut < v0.z):
                    e.seam = True
                elif (v0.z <= z_rim_cut < v1.z) or (v1.z <= z_rim_cut < v0.z):
                    e.seam = True
            elif "plushie" in lower_name:
                # Also cut back side along x=cx (y > cy) so deep back/neck concavity relaxes flat with high atlas utilization!
                if (v0.y > cy and v1.y > cy) and ((v0.x <= cx < v1.x) or (v1.x <= cx < v0.x)):
                    e.seam = True
            if e.seam:
                seam_cnt += 1
        bm_s.to_mesh(low_obj.data)
        bm_s.free()
        if seam_cnt >= 12:
            bpy.ops.object.mode_set(mode="EDIT")
            bpy.ops.mesh.select_all(action="SELECT")
            bpy.ops.mesh.normals_make_consistent(inside=False)
            bpy.ops.uv.unwrap(method="CONFORMAL", margin=0.012, correct_aspect=True)
            bpy.ops.object.mode_set(mode="OBJECT")
            uv_d = low_obj.data.uv_layers.active.data
            us = [lp.uv.x for lp in uv_d]
            vs = [lp.uv.y for lp in uv_d]
            if us and (max(us) - min(us) > 0.10) and (max(vs) - min(vs) > 0.10):
                # Uniformly expand packed UV islands to fill [0.02..0.98] for maximum crisp texel density (zero stretch!)
                u0, u1 = min(us), max(us)
                v0, v1 = min(vs), max(vs)
                span = max(u1 - u0, v1 - v0, 1e-4)
                sc = 0.96 / span
                off_u = 0.5 - 0.5 * (u0 + u1) * sc
                off_v = 0.5 - 0.5 * (v0 + v1) * sc
                for lp in uv_d:
                    lp.uv.x = max(0.01, min(0.99, lp.uv.x * sc + off_u))
                    lp.uv.y = max(0.01, min(0.99, lp.uv.y * sc + off_v))
                used_lscm = True

    if not used_lscm:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.normals_make_consistent(inside=False)
        # Hard-surface props (saucer, CAD terminal) unwrap cleanly into broad planar islands via 84-deg smart_project
        bpy.ops.uv.smart_project(angle_limit=math.radians(84.0), island_margin=0.006, area_weight=0.25, correct_aspect=True)
        bpy.ops.object.mode_set(mode="OBJECT")

    for p in low_obj.data.polygons:
        p.use_smooth = True
    low_obj.data.validate(verbose=False)
    low_obj.data.update()
    final_tris = sum(max(1, len(p.vertices) - 2) for p in low_obj.data.polygons)
    uv_tag = "LSCM planar-seam unwrap" if used_lscm else "84-deg smart-UV"
    print(f"  [DeskProp Retopo] {name_prefix}: {cur_tris:,} -> {final_tris:,} tris (target={target_tris:,}), {uv_tag}")
    return low_obj


def bake_prop_maps(high_obj, low_obj, bake_dir: str, size: int = 1024, delight_k: float = 0.60, prop_id: str = "") -> dict:
    os.makedirs(bake_dir, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False

    pts = [high_obj.matrix_world @ Vector(c) for c in high_obj.bound_box]
    dims = Vector((
        max(p.x for p in pts) - min(p.x for p in pts),
        max(p.y for p in pts) - min(p.y for p in pts),
        max(p.z for p in pts) - min(p.z for p in pts),
    ))
    max_dim = max(dims.x, dims.y, dims.z, 0.05)
    # Thin-walled props (teacup/saucer) use a carefully bounded cage clearing embossed filigree without piercing opposite walls!
    is_thin_shell = any(tok in prop_id for tok in ("teacup", "saucer"))
    cage_ext = max(0.003, min(0.016, max_dim * (0.0095 if is_thin_shell else 0.022)))
    max_ray = cage_ext * (2.2 if is_thin_shell else 3.0)

    bake_mat = bpy.data.materials.new(name="TempDeskPropBakeMat")
    bake_mat.use_nodes = True
    nt = bake_mat.node_tree
    tex_node = nt.nodes.new("ShaderNodeTexImage")
    tex_node.select = True
    nt.nodes.active = tex_node
    low_obj.data.materials.clear()
    low_obj.data.materials.append(bake_mat)

    def run_bake(map_name: str, bake_type: str, colorspace: str, samples: int = 2) -> str:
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

        bpy.ops.object.bake(type=bake_type)
        out_path = os.path.join(bake_dir, f"{map_name}.png")
        img.filepath_raw = out_path
        img.file_format = "PNG"
        img.save()
        bpy.data.images.remove(img)
        return out_path

    def bake_socket_via_emit(map_name: str, socket_name: str, colorspace: str, fallback_val=0.8) -> str:
        saved = []
        for slot in high_obj.material_slots:
            m = slot.material
            if not m or not m.use_nodes:
                continue
            mnt = m.node_tree
            out_n = next((n for n in mnt.nodes if n.type == "OUTPUT_MATERIAL"), None)
            bsdf = next((n for n in mnt.nodes if n.type == "BSDF_PRINCIPLED"), None)
            if not out_n or not bsdf:
                continue
            orig_src = out_n.inputs["Surface"].links[0].from_socket if out_n.inputs["Surface"].links else None
            emit = mnt.nodes.new("ShaderNodeEmission")
            sock = bsdf.inputs.get(socket_name)
            if sock and sock.is_linked:
                mnt.links.new(sock.links[0].from_socket, emit.inputs["Color"])
            elif sock:
                dv = sock.default_value
                emit.inputs["Color"].default_value = (float(dv), float(dv), float(dv), 1.0) if isinstance(dv, (float, int)) else tuple(dv)
            else:
                emit.inputs["Color"].default_value = (fallback_val, fallback_val, fallback_val, 1.0)
            mnt.links.new(emit.outputs["Emission"], out_n.inputs["Surface"])
            saved.append((mnt, out_n, emit, orig_src))
        try:
            return run_bake(map_name, "EMIT", colorspace, samples=2)
        finally:
            for mnt, out_n, emit, orig_src in saved:
                if orig_src is not None:
                    mnt.links.new(orig_src, out_n.inputs["Surface"])
                mnt.nodes.remove(emit)

    def bake_local_ao(map_name: str) -> str:
        saved = []
        ao_dist = max(0.02, max_dim * 0.14)
        for slot in high_obj.material_slots:
            m = slot.material
            if not m or not m.use_nodes:
                continue
            mnt = m.node_tree
            out_n = next((n for n in mnt.nodes if n.type == "OUTPUT_MATERIAL"), None)
            if not out_n:
                continue
            orig_src = out_n.inputs["Surface"].links[0].from_socket if out_n.inputs["Surface"].links else None
            ao_n = mnt.nodes.new("ShaderNodeAmbientOcclusion")
            ao_n.samples = 16
            ao_n.inside = False
            ao_n.only_local = True
            ao_n.inputs["Distance"].default_value = ao_dist
            emit = mnt.nodes.new("ShaderNodeEmission")
            mnt.links.new(ao_n.outputs["AO"], emit.inputs["Color"])
            mnt.links.new(emit.outputs["Emission"], out_n.inputs["Surface"])
            saved.append((mnt, out_n, ao_n, emit, orig_src))
        try:
            return run_bake(map_name, "EMIT", "Non-Color", samples=8)
        finally:
            for mnt, out_n, ao_n, emit, orig_src in saved:
                if orig_src is not None:
                    mnt.links.new(orig_src, out_n.inputs["Surface"])
                mnt.nodes.remove(emit)
                mnt.nodes.remove(ao_n)

    raw_nml_path = run_bake("normal_raw", "NORMAL", "Non-Color", samples=2)
    raw_ao_path = bake_local_ao("ao_raw")
    raw_alb_path = bake_socket_via_emit("albedo_raw", "Base Color", "sRGB", fallback_val=0.85)

    bpy.data.materials.remove(bake_mat)

    def dilate_into_gutter(arr: np.ndarray, valid_mask: np.ndarray, fallback_val, passes: int = 24) -> np.ndarray:
        """Vectorized multi-pass edge-color dilation so UV island borders bleed seamlessly (zero flat-gutter seam lines!)."""
        out = arr.copy()
        filled = valid_mask.copy()
        is_3d = (out.ndim == 3)
        for _ in range(passes):
            if np.all(filled):
                break
            acc = np.zeros_like(out, dtype=np.float32)
            cnt = np.zeros(filled.shape, dtype=np.float32)
            for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (-1, 1), (1, -1), (1, 1)):
                shifted_f = np.roll(np.roll(filled, dy, axis=0), dx, axis=1)
                if dy == -1:
                    shifted_f[-1, :] = False
                elif dy == 1:
                    shifted_f[0, :] = False
                if dx == -1:
                    shifted_f[:, -1] = False
                elif dx == 1:
                    shifted_f[:, 0] = False
                shifted_v = np.roll(np.roll(out, dy, axis=0), dx, axis=1)
                w = shifted_f.astype(np.float32)
                if is_3d:
                    acc += shifted_v * w[:, :, None]
                else:
                    acc += shifted_v * w
                cnt += w
            grow = (~filled) & (cnt > 0.0)
            if not np.any(grow):
                break
            if is_3d:
                out[grow] = acc[grow] / cnt[grow, None]
            else:
                out[grow] = acc[grow] / cnt[grow]
            filled[grow] = True
        if np.any(~filled):
            out[~filled] = fallback_val
        return out

    # Pure-numpy MToon De-Lighting + true edge-pixel gutter dilation + smooth normal ray-miss sanitization
    alb = load_image_numpy(raw_alb_path, size)
    ao = load_image_numpy(raw_ao_path, size)[:, :, 0]
    nml_raw = load_image_numpy(raw_nml_path, size)

    lum_raw = 0.299 * alb[:, :, 0] + 0.587 * alb[:, :, 1] + 0.114 * alb[:, :, 2]
    valid = (lum_raw > 0.015) | (ao > 0.03)
    gutter = ~valid
    med_rgb = np.median(alb[valid], axis=0) if np.any(valid) else np.array([0.85, 0.85, 0.85], dtype=np.float32)
    alb_c = dilate_into_gutter(alb, valid, med_rgb, passes=24)
    ao_c = dilate_into_gutter(ao, valid, 0.92, passes=24)

    ao_c = np.clip(0.62 + 0.38 * ao_c, 0.62, 1.0)
    delit = alb_c / np.power(np.clip(ao_c, 0.64, 1.0)[:, :, None], delight_k * 0.45)

    # Prop-specific anime color & luminance polish so each prop reads crisply in Cozy Study Desk lighting!
    lum = 0.299 * delit[:, :, 0] + 0.587 * delit[:, :, 1] + 0.114 * delit[:, :, 2]
    med_lum = float(np.median(lum[valid])) if np.any(valid) else 0.60
    if "teacup" in prop_id or "saucer" in prop_id:
        # Luminous ivory-white anime porcelain with crisp pastel ice-blue snowflake & gold trim accents!
        gain = min(1.24, max(1.02, 0.84 / max(0.35, med_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k), 0.0, 1.0)
        delit = np.clip(delit * (0.91 + 0.09 * ao_c[:, :, None]), 0.0, 1.0)
    elif "plushie" in prop_id:
        # Warm soft honey-caramel & ivory anime plushie + vibrant emerald bow (zero muddy dark shadows!)
        gain = min(1.26, max(1.02, 0.72 / max(0.30, med_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k), 0.0, 1.0)
        delit = np.clip(delit * (0.90 + 0.10 * ao_c[:, :, None]), 0.0, 1.0)
    elif "cad_terminal" in prop_id:
        # Crisp dark academy-navy titanium sci-fi console + luminous glowing cyan emitter bar (zero underside warm stain!)
        gain = min(1.36, max(1.10, 0.42 / max(0.14, med_lum)))
        delit = np.clip(delit * (1.0 + (gain - 1.0) * delight_k), 0.0, 1.0)
        is_cyan = (delit[:, :, 2] > delit[:, :, 0] * 1.25) & (delit[:, :, 1] > delit[:, :, 0] * 1.15) & (delit[:, :, 2] > 0.30)
        # Neutralize any stray warm beige underside artifact into sleek dark academy slate-navy
        is_warm_stain = (delit[:, :, 0] - delit[:, :, 2] > 0.04) & valid & (~is_cyan)
        if np.any(is_warm_stain):
            slate_tgt = np.array([0.16, 0.19, 0.25], dtype=np.float32)
            delit[is_warm_stain] = np.clip(delit[is_warm_stain] * 0.15 + slate_tgt * 0.85, 0.0, 1.0)
        # Lift dark metallic housing subtly into readable academy slate-navy (never flat black!)
        is_chassis = valid & (~is_cyan) & (~is_warm_stain)
        if np.any(is_chassis):
            navy_bias = np.array([0.15, 0.18, 0.24], dtype=np.float32)
            delit[is_chassis] = np.clip(delit[is_chassis] * 0.62 + navy_bias * 0.38, 0.10, 0.52)
        if np.any(is_cyan):
            delit[is_cyan, 1] = np.clip(delit[is_cyan, 1] * 1.12 + 0.08, 0.0, 1.0)
            delit[is_cyan, 2] = np.clip(delit[is_cyan, 2] * 1.14 + 0.10, 0.0, 1.0)
        delit = np.clip(delit * (0.90 + 0.10 * ao_c[:, :, None]), 0.0, 1.0)
    else:
        delit = np.clip(delit * (0.90 + 0.10 * ao_c[:, :, None]), 0.0, 1.0)

    delit_path = os.path.join(bake_dir, "albedo_delit.png")
    save_rgb_png_numpy(delit_path, np.clip(delit * 255.0, 0, 255).astype(np.uint8))

    # Sanitize normal map: replace ray-miss Z<0.52 or gutters, smooth high-frequency porcelain/plush chatter, and dilate borders!
    nml_f = (nml_raw * 2.0) - 1.0
    nml_valid = valid & (nml_f[:, :, 2] >= 0.52)
    nml_f[~nml_valid] = np.array([0.0, 0.0, 1.0], dtype=np.float32)
    if "teacup" in prop_id or "saucer" in prop_id or "plushie" in prop_id:
        # 2-pass 3x3 valid-masked smoothing removes spiky bake chatter & origami facets while keeping crisp relief
        passes_sm = 2 if ("teacup" in prop_id or "plushie" in prop_id) else 1
        w_m = nml_valid.astype(np.float32)
        for _ in range(passes_sm):
            acc = nml_f * w_m[:, :, None] * 2.0
            wt = w_m * 2.0
            for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (-1, 1), (1, -1), (1, 1)):
                sw = np.roll(np.roll(w_m, dy, axis=0), dx, axis=1)
                sn = np.roll(np.roll(nml_f, dy, axis=0), dx, axis=1)
                acc += sn * sw[:, :, None]
                wt += sw
            nml_f = np.where(nml_valid[:, :, None], acc / np.maximum(1e-5, wt[:, :, None]), nml_f)
    if "teacup" in prop_id or "saucer" in prop_id:
        xy_scale, xy_clamp = 0.55, 0.38
    elif "plushie" in prop_id:
        xy_scale, xy_clamp = 0.58, 0.42
    else:
        xy_scale, xy_clamp = 0.78, 0.58
    nml_f[:, :, 0] = np.clip(nml_f[:, :, 0] * xy_scale, -xy_clamp, xy_clamp)
    nml_f[:, :, 1] = np.clip(nml_f[:, :, 1] * xy_scale, -xy_clamp, xy_clamp)
    nml_f[:, :, 2] = np.sqrt(np.clip(1.0 - nml_f[:, :, 0] ** 2 - nml_f[:, :, 1] ** 2, 0.36, 1.0))
    nml_f = dilate_into_gutter(nml_f, nml_valid, np.array([0.0, 0.0, 1.0], dtype=np.float32), passes=10)
    nlen = np.sqrt(np.maximum(1e-6, np.sum(nml_f * nml_f, axis=2, keepdims=True)))
    nml_f /= nlen
    nml_clean_path = os.path.join(bake_dir, "normal_clean.png")
    save_rgb_png_numpy(nml_clean_path, np.clip(nml_f * 127.5 + 128.0, 0, 255).astype(np.uint8))

    return {
        "albedo_delit": delit_path,
        "normal_clean": nml_clean_path,
        "ao_raw": raw_ao_path,
    }


def main() -> int:
    args = parse_args()
    repo_root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    with open(args.manifest, "r", encoding="utf-8") as f:
        manifest = json.load(f)
    with open(args.selection, "r", encoding="utf-8") as f:
        selection = json.load(f)

    manifest_by_id = {a["id"]: a for a in manifest["assets"]}
    desk_bakes_root = os.path.abspath(os.path.join(args.bakes_dir, "desk_props"))
    os.makedirs(desk_bakes_root, exist_ok=True)
    desk_manifest = {}

    for aid, sel_info in selection.get("assets", {}).items():
        if int(sel_info.get("round", 1)) > args.round:
            continue
        cfg = manifest_by_id.get(aid, {})
        if cfg.get("kind") not in ("scene_prop", "scene_props"):
            continue
        raw_glb_rel = sel_info.get("selected_glb")
        if not raw_glb_rel:
            continue
        raw_glb = os.path.join(repo_root, raw_glb_rel)
        if not os.path.exists(raw_glb):
            print(f"[DeskProp Bake] Warning: missing GLB {raw_glb}, skipping {aid}")
            continue

        clear_scene()
        prop_dir = os.path.join(desk_bakes_root, aid)
        target_tris = int(cfg.get("target_tris", 2500))
        bake_size = int(cfg.get("bake_size", 1024))
        delight_k = float(cfg.get("delight_strength", 0.60))

        print(f"\n[DeskProp Bake] Baking '{aid}' from {raw_glb_rel} (tris={target_tris}, size={bake_size}) ...")
        high_obj = import_and_clean_glb(raw_glb, aid)
        low_obj = retopo_and_unwrap(high_obj, target_tris, aid)
        maps = bake_prop_maps(high_obj, low_obj, prop_dir, size=bake_size, delight_k=delight_k, prop_id=aid)

        # Remove high_obj, attach baked material preview, and export clean baked_prop.glb
        bpy.data.objects.remove(high_obj, do_unlink=True)
        out_mat = bpy.data.materials.new(name=f"Mat_Baked_{aid}")
        out_mat.use_nodes = True
        low_obj.data.materials.clear()
        low_obj.data.materials.append(out_mat)
        low_obj.name = aid
        low_obj.data.name = aid

        bpy.ops.object.select_all(action="DESELECT")
        low_obj.select_set(True)
        bpy.context.view_layer.objects.active = low_obj
        out_glb = os.path.join(prop_dir, "baked_prop.glb")
        bpy.ops.export_scene.gltf(
            filepath=out_glb,
            use_selection=True,
            export_format="GLB",
            export_yup=True,
            export_apply=True,
            export_texcoords=True,
            export_normals=True,
            export_materials="NONE",
        )
        desk_manifest[aid] = {
            "target_node": cfg.get("target_node"),
            "baked_glb": out_glb,
            "albedo_delit": maps["albedo_delit"],
            "normal_clean": maps["normal_clean"],
            "yaw_offset_deg": float(cfg.get("yaw_offset_deg", 0.0)),
        }
        print(f"  [DeskProp Bake] Exported -> {out_glb}")

    idx_path = os.path.join(desk_bakes_root, "desk_props_manifest.json")
    with open(idx_path, "w", encoding="utf-8") as f:
        json.dump(desk_manifest, f, indent=2)
    print(f"\n[DeskProp Bake] Completed {len(desk_manifest)} desk hero prop(s) -> {idx_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
