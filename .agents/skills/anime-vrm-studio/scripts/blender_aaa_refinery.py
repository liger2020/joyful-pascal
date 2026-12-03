"""
Headless Blender 5.2 AAA VRM Refinery (blender_aaa_refinery.py).

Usage:
    blender --background --python blender_aaa_refinery.py -- \
        [--input in.vrm] --output out.vrm [--config character_config.json] [--add-accessories none|miyuki]

Notes:
- If --input is omitted, automatically uses the reusable template
  <SKILL_DIR>/resources/templates/anime_female_base_vrm1.vrm.
- Never calls bpy.ops.wm.read_factory_settings(use_empty=True), preserving
  bl_ext.blender_org.vrm extension preferences.
- Automatically splits shared Hair+Boots materials into separate hair and
  boots_leather material slots so hair matcap/rim never bleeds onto boots.
- Applies shape-key-safe ellipsoid-blended split normals directly to Face
  and optional parametric hair volume / facial proportion adjustments.
"""

import argparse
import json
import math
import os
import sys

import addon_utils
import bmesh
import bpy
from mathutils import Matrix, Vector


DEFAULT_TEMPLATE_VRM = os.path.join(
    os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
    "resources",
    "templates",
    "anime_female_base_vrm1.vrm",
)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    parser = argparse.ArgumentParser(description="Blender 5.2 AAA Anime VRM Refinery")
    parser.add_argument("--input", default=None, help="Input .vrm path (defaults to skill template)")
    parser.add_argument("--output", required=True, help="Output .vrm file path")
    parser.add_argument("--config", default=None, help="Optional character_config.json path")
    parser.add_argument(
        "--add-accessories",
        choices=("none", "miyuki"),
        default="none",
        help="Optionally add Miyuki 3D hairpins/capelet if absent",
    )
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


def find_human_bone_name(arm_obj, vrm1_attr: str, fallback_names: tuple[str, ...]) -> str | None:
    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None:
        try:
            hb = ext.vrm1.humanoid.human_bones
            bone_holder = getattr(hb, vrm1_attr, None)
            if bone_holder is not None and bone_holder.node and bone_holder.node.bone_name:
                bname = bone_holder.node.bone_name
                if bname in arm_obj.data.bones:
                    return bname
        except AttributeError:
            pass

    for candidate in fallback_names:
        if candidate in arm_obj.data.bones:
            return candidate
        for bone in arm_obj.data.bones:
            if candidate.lower() in bone.name.lower():
                return bone.name
    return None


def split_hair_and_boot_materials() -> int:
    """Splits shared hair+boots material slots into hair vs miyuki.boots_leather by polygon height."""
    splits = 0
    for obj in bpy.data.objects:
        if obj.type != "MESH" or not obj.data.polygons:
            continue
        obj_label = f"{obj.name} {obj.data.name}".lower()
        mat_names = [(s.material.name.lower() if s.material else "") for s in obj.material_slots]
        has_combined = ("hair" in obj_label and "boot" in obj_label) or any(
            "hair" in mn and "boot" in mn for mn in mat_names
        )
        if not has_combined:
            continue
        if any(("boot" in mn or "shoe" in mn) and "hair" not in mn for mn in mat_names):
            continue

        hair_slot_idx = next((i for i, mn in enumerate(mat_names) if "hair" in mn), 0)
        orig_mat = obj.material_slots[hair_slot_idx].material
        if orig_mat is None:
            continue

        low_polys = [p for p in obj.data.polygons if (obj.matrix_world @ p.center).z <= 0.55]
        high_polys = [p for p in obj.data.polygons if (obj.matrix_world @ p.center).z > 0.55]
        if not low_polys or not high_polys:
            continue

        boot_mat = orig_mat.copy()
        boot_mat.name = "miyuki.boots_leather"
        obj.data.materials.append(boot_mat)
        boots_slot_idx = len(obj.data.materials) - 1
        for p in low_polys:
            p.material_index = boots_slot_idx
        obj.data.update()
        splits += 1
        print(f"[Refinery] Split {len(low_polys)} boot polygons on '{obj.name}' into dedicated material '{boot_mat.name}'")
    return splits


def enhance_hair_volume() -> int:
    """Adds subtle 3D fullness to upper hair/bangs (world Z > 1.34) without touching back/boot geometry."""
    modified = 0
    inv_cache = {}
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        if "hair" not in obj.name.lower() and "hair" not in obj.data.name.lower():
            continue
        mesh = obj.data
        mw = obj.matrix_world
        inv_mw = inv_cache.setdefault(obj.name, mw.inverted())
        deltas = {}
        for idx, v in enumerate(mesh.vertices):
            wco = mw @ v.co
            if wco.z <= 1.34:
                continue
            ramp = min(1.0, max(0.0, (wco.z - 1.34) / 0.14))
            dx = wco.x * 0.035 * ramp
            dy = (wco.y + 0.02) * 0.035 * ramp
            new_local = inv_mw @ Vector((wco.x + dx, wco.y + dy, wco.z))
            deltas[idx] = new_local - v.co
        if not deltas:
            continue
        for idx, dv in deltas.items():
            mesh.vertices[idx].co += dv
        if mesh.shape_keys:
            for kb in mesh.shape_keys.key_blocks:
                for idx, dv in deltas.items():
                    kb.data[idx].co += dv
        mesh.update()
        modified += len(deltas)
        print(f"[Refinery] Enhanced 3D upper hair volume on '{obj.name}': {len(deltas)} vertices")
    return modified


def apply_parametric_face_sculpt(face_obj, cfg: dict) -> int:
    """Applies optional shape-key-safe jaw/eye sculpt deltas across Basis and all shape keys."""
    sculpt_cfg = cfg.get("face_sculpt", {})
    jaw_slim = float(sculpt_cfg.get("jaw_slimness", 0.0))
    eye_scale = float(sculpt_cfg.get("eye_scale", 0.0))
    if abs(jaw_slim) <= 1e-4 and abs(eye_scale) <= 1e-4:
        return 0

    mesh = face_obj.data
    mw = face_obj.matrix_world
    inv_mw = mw.inverted()
    deltas = {}
    for idx, v in enumerate(mesh.vertices):
        wco = mw @ v.co
        dw = Vector((0.0, 0.0, 0.0))
        if abs(jaw_slim) > 1e-4 and 1.37 <= wco.z <= 1.445 and abs(wco.x) > 0.015:
            wz = math.exp(-0.5 * ((wco.z - 1.405) / 0.022) ** 2)
            dw.x += -wco.x * 0.12 * jaw_slim * wz
        if abs(eye_scale) > 1e-4 and 1.45 <= wco.z <= 1.495 and 0.018 < abs(wco.x) < 0.056:
            eye_cx = 0.037 if wco.x > 0 else -0.037
            eye_cz = 1.468
            dw.x += (wco.x - eye_cx) * 0.08 * eye_scale
            dw.z += (wco.z - eye_cz) * 0.10 * eye_scale
        if dw.length > 1e-6:
            deltas[idx] = (inv_mw @ (wco + dw)) - v.co

    if not deltas:
        return 0

    for idx, dv in deltas.items():
        mesh.vertices[idx].co += dv
    if mesh.shape_keys:
        for kb in mesh.shape_keys.key_blocks:
            for idx, dv in deltas.items():
                kb.data[idx].co += dv
    mesh.update()
    print(f"[Refinery] Applied shape-key-safe face_sculpt on '{face_obj.name}': {len(deltas)} vertices")
    return len(deltas)


def smooth_anime_face_normals(face_obj, blend_strength: float = 0.75) -> int:
    """
    Applies shape-key-safe ellipsoid-blended split normals to facial skin vertices.
    Excludes alpha-blended eyelashes, brows, iris highlights, teeth, and mouth cards.
    """
    mesh = face_obj.data
    excluded_tokens = ("lash", "eyelash", "brow", "eye_iris", "iris", "highlight", "teeth", "tongue", "mouth")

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

    skin_verts = set()
    for poly in mesh.polygons:
        if poly.material_index not in excluded_slots:
            for vi in poly.vertices:
                skin_verts.add(vi)

    target_verts = skin_verts if skin_verts else set(range(len(mesh.vertices)))
    if not target_verts:
        return 0

    coords = [mesh.vertices[i].co for i in target_verts]
    xs = [c.x for c in coords]
    ys = [c.y for c in coords]
    zs = [c.z for c in coords]

    bbox_center = Vector((
        0.5 * (min(xs) + max(xs)),
        0.5 * (min(ys) + max(ys)),
        0.5 * (min(zs) + max(zs)),
    ))
    span_x = max(0.06, max(xs) - min(xs))
    span_y = max(0.06, max(ys) - min(ys))
    span_z = max(0.08, max(zs) - min(zs))

    front_sign_y = -1.0 if abs(min(ys) - bbox_center.y) >= abs(max(ys) - bbox_center.y) - 1e-4 else 1.0
    ellip_center = Vector((
        bbox_center.x,
        bbox_center.y - front_sign_y * (0.18 * span_y),
        bbox_center.z + 0.04 * span_z,
    ))
    rx2 = max(0.04, 0.55 * span_x) ** 2
    ry2 = max(0.05, 0.65 * span_y) ** 2
    rz2 = max(0.06, 0.58 * span_z) ** 2

    custom_normals = []
    smoothed_count = 0
    for idx, v in enumerate(mesh.vertices):
        orig_n = v.normal.normalized() if v.normal.length > 1e-6 else Vector((0.0, front_sign_y, 0.0))
        if idx in target_verts:
            d = v.co - ellip_center
            ellip_n = Vector((d.x / rx2, d.y / ry2, d.z / rz2))
            if ellip_n.length > 1e-6:
                ellip_n.normalize()
                blended = orig_n.lerp(ellip_n, blend_strength).normalized()
                custom_normals.append(blended)
                smoothed_count += 1
            else:
                custom_normals.append(orig_n)
        else:
            custom_normals.append(orig_n)

    mesh.normals_split_custom_set_from_vertices(custom_normals)
    mesh.update()
    return smoothed_count


def create_mtoon_material(name: str, base_rgba: tuple, shade_rgb: tuple, outline_rgb: tuple, outline_width: float = 0.0014, emissive_rgb: tuple | None = None):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    ext = getattr(mat, "vrm_addon_extension", None)
    if ext is not None and hasattr(ext, "mtoon1"):
        m1 = ext.mtoon1
        m1.enabled = True
        m1.alpha_mode = "OPAQUE"
        m1.pbr_metallic_roughness.base_color_factor = base_rgba
        mtoon = m1.extensions.vrmc_materials_mtoon
        mtoon.shade_color_factor = shade_rgb
        mtoon.shading_toony_factor = 0.90
        mtoon.shading_shift_factor = -0.04
        mtoon.outline_width_mode = "WORLD_COORDINATES"
        mtoon.outline_width_factor = outline_width
        mtoon.outline_color_factor = outline_rgb
        if emissive_rgb is not None:
            m1.emissive_factor = emissive_rgb
    return mat


def bind_object_to_armature(obj, arm_obj, bone_weights: dict[str, list[tuple[int, float]]]):
    obj.parent = arm_obj
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj
    for bname, vw_list in bone_weights.items():
        if not bname:
            continue
        vg = obj.vertex_groups.get(bname) or obj.vertex_groups.new(name=bname)
        for v_idx, weight in vw_list:
            if weight > 0.0:
                vg.add([v_idx], weight, "REPLACE")


def add_snowflake_hairpins(arm_obj, head_bone_name: str, face_obj):
    bb = [face_obj.matrix_world @ Vector(c) for c in face_obj.bound_box] if face_obj else []
    if bb:
        min_x = min(p.x for p in bb)
        max_x = max(p.x for p in bb)
        min_y = min(p.y for p in bb)
        min_z = min(p.z for p in bb)
        max_z = max(p.z for p in bb)
        temple_x = max(abs(min_x), abs(max_x)) + 0.012
        temple_y = min_y + 0.055
        temple_z = min_z + 0.64 * (max_z - min_z)
    else:
        head_bone = arm_obj.data.bones[head_bone_name]
        hpos = arm_obj.matrix_world @ head_bone.head_local
        temple_x = 0.088
        temple_y = hpos.y - 0.035
        temple_z = hpos.z + 0.11

    bm = bmesh.new()
    for side in (-1.0, 1.0):
        center = Vector((side * temple_x, temple_y, temple_z))
        tilt = Matrix.Rotation(side * math.radians(18.0), 4, "Y") @ Matrix.Rotation(side * math.radians(-12.0), 4, "Z")
        for arm_i in range(6):
            ang = arm_i * (math.pi / 3.0)
            rot = Matrix.Translation(center) @ tilt @ Matrix.Rotation(ang, 4, "X")
            bmesh.ops.create_cube(
                bm,
                size=1.0,
                matrix=rot @ Matrix.Translation((0.0, 0.0, 0.011)) @ Matrix.Diagonal((0.0022, 0.0032, 0.022, 1.0)),
            )
            for branch_s in (-1.0, 1.0):
                b_rot = rot @ Matrix.Translation((0.0, 0.0, 0.014)) @ Matrix.Rotation(branch_s * 0.72, 4, "X")
                bmesh.ops.create_cube(
                    bm,
                    size=1.0,
                    matrix=b_rot @ Matrix.Translation((0.0, 0.0, 0.0045)) @ Matrix.Diagonal((0.0018, 0.0024, 0.009, 1.0)),
                )
        bmesh.ops.create_icosphere(
            bm,
            subdivisions=2,
            radius=0.0048,
            matrix=Matrix.Translation(center) @ Matrix.Scale(0.65, 4, (1, 0, 0)),
        )

    mesh = bpy.data.meshes.new("Miyuki_SnowflakePins")
    bm.to_mesh(mesh)
    bm.free()

    obj = bpy.data.objects.new("Miyuki_SnowflakePins", mesh)
    bpy.context.collection.objects.link(obj)
    pin_mat = create_mtoon_material(
        "miyuki.snowflake_crystal",
        base_rgba=(0.73, 0.90, 0.99, 1.0),
        shade_rgb=(0.45, 0.72, 0.92),
        outline_rgb=(0.15, 0.36, 0.55),
        outline_width=0.0008,
        emissive_rgb=(0.08, 0.16, 0.24),
    )
    obj.data.materials.append(pin_mat)

    weights = {head_bone_name: [(i, 1.0) for i in range(len(mesh.vertices))]}
    bind_object_to_armature(obj, arm_obj, weights)
    return obj


def add_shoulder_capelet(arm_obj, upper_chest_name: str, l_shoulder_name: str | None, r_shoulder_name: str | None, cfg: dict):
    colors = cfg.get("colors", {})

    def hex_norm(h, default):
        s = (h or "").strip().lstrip("#")
        if len(s) == 6:
            return (int(s[0:2], 16) / 255.0, int(s[2:4], 16) / 255.0, int(s[4:6], 16) / 255.0)
        return default

    primary_rgb = hex_norm(colors.get("outfit_primary"), (0.97, 0.98, 0.99))
    accent_rgb = hex_norm(colors.get("outfit_accent"), (0.43, 0.91, 0.72))

    uc_bone = arm_obj.data.bones[upper_chest_name]
    top_z = (arm_obj.matrix_world @ uc_bone.tail_local).z + 0.025
    bot_z = top_z - 0.165
    center_y = (arm_obj.matrix_world @ uc_bone.tail_local).y

    bm = bmesh.new()
    rings = 5
    segs = 32
    ring_verts = []
    for r_i in range(rings):
        t = r_i / (rings - 1)
        z = top_z * (1.0 - t) + bot_z * t
        rx = 0.072 + 0.135 * (t ** 0.78)
        ry = 0.068 + 0.095 * (t ** 0.80)
        row = []
        for s_i in range(segs):
            ang = 2.0 * math.pi * (s_i / segs)
            front_dip = -0.024 * t * max(0.0, -math.sin(ang))
            x = rx * math.cos(ang)
            y = center_y + ry * math.sin(ang)
            row.append(bm.verts.new((x, y, z + front_dip)))
        ring_verts.append(row)

    for r_i in range(rings - 1):
        for s_i in range(segs):
            s_next = (s_i + 1) % segs
            f = bm.faces.new((
                ring_verts[r_i][s_i],
                ring_verts[r_i][s_next],
                ring_verts[r_i + 1][s_next],
                ring_verts[r_i + 1][s_i],
            ))
            f.material_index = 1 if r_i == rings - 2 else 0

    bmesh.ops.solidify(bm, geom=list(bm.faces), thickness=0.004)
    mesh = bpy.data.meshes.new("Miyuki_Capelet")
    bm.to_mesh(mesh)
    bm.free()

    obj = bpy.data.objects.new("Miyuki_Capelet", mesh)
    bpy.context.collection.objects.link(obj)
    mat_white = create_mtoon_material(
        "miyuki.capelet_white",
        base_rgba=(*primary_rgb, 1.0),
        shade_rgb=(0.80, 0.87, 0.94),
        outline_rgb=(0.06, 0.17, 0.18),
        outline_width=0.0010,
    )
    mat_mint = create_mtoon_material(
        "miyuki.capelet_mint",
        base_rgba=(*accent_rgb, 1.0),
        shade_rgb=(0.24, 0.68, 0.56),
        outline_rgb=(0.05, 0.18, 0.16),
        outline_width=0.0010,
    )
    obj.data.materials.append(mat_white)
    obj.data.materials.append(mat_mint)

    uc_w, l_w, r_w = [], [], []
    for idx, v in enumerate(mesh.vertices):
        if v.co.x > 0.085 and l_shoulder_name:
            l_w.append((idx, 0.45))
            uc_w.append((idx, 0.55))
        elif v.co.x < -0.085 and r_shoulder_name:
            r_w.append((idx, 0.45))
            uc_w.append((idx, 0.55))
        else:
            uc_w.append((idx, 1.0))

    weights = {upper_chest_name: uc_w}
    if l_shoulder_name:
        weights[l_shoulder_name] = l_w
    if r_shoulder_name:
        weights[r_shoulder_name] = r_w
    bind_object_to_armature(obj, arm_obj, weights)
    return obj


def main() -> int:
    args = parse_args()
    input_path = args.input or DEFAULT_TEMPLATE_VRM
    cfg = {}
    if args.config and os.path.exists(args.config):
        with open(args.config, "r", encoding="utf-8-sig") as f:
            cfg = json.load(f)

    clear_scene_keep_addons()

    if not os.path.exists(input_path):
        print(f"ERROR: Input VRM not found: {input_path}", file=sys.stderr)
        return 1

    bpy.ops.import_scene.vrm(filepath=input_path)
    bpy.context.view_layer.update()

    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not armatures:
        print("ERROR: No armature found after importing VRM.", file=sys.stderr)
        return 1
    arm_obj = armatures[0]

    for o in list(bpy.data.objects):
        if o != arm_obj and o.parent != arm_obj:
            bpy.data.objects.remove(o, do_unlink=True)

    # 1. Split combined Hair+Boots material into separate Hair and Leather Boots materials
    split_hair_and_boot_materials()

    # 2. Subtle 3D volume boost on upper hair/bangs
    enhance_hair_volume()

    # 3. Shape-key-safe facial proportion sculpt + smoothed anime face normals
    face_objs = [
        o for o in bpy.data.objects
        if o.type == "MESH" and ("face" in o.name.lower() or "face" in o.data.name.lower())
    ]
    for fobj in face_objs:
        apply_parametric_face_sculpt(fobj, cfg)
        count = smooth_anime_face_normals(fobj, blend_strength=0.75)
        print(f"[Refinery] Smoothed split normals on {fobj.name}: {count}/{len(fobj.data.vertices)} vertices (shape keys preserved: {len(fobj.data.shape_keys.key_blocks) if fobj.data.shape_keys else 0})")

    # 4. Optional Miyuki 3D hero accessories (only when missing)
    if args.add_accessories == "miyuki":
        mesh_names = {o.name.lower() for o in bpy.data.objects if o.type == "MESH"} | {
            o.data.name.lower() for o in bpy.data.objects if o.type == "MESH"
        }
        has_pins = any("bloomcrest" in n or "snowflakepin" in n for n in mesh_names)
        has_uniform = any("miyuki_uniform" in n or "capelet" in n for n in mesh_names)

        head_bone = find_human_bone_name(arm_obj, "head", ("J_Bip_C_Head", "Head", "head"))
        upper_chest = find_human_bone_name(arm_obj, "upper_chest", ("J_Bip_C_UpperChest", "UpperChest", "J_Bip_C_Chest", "Chest"))
        l_shoulder = find_human_bone_name(arm_obj, "left_shoulder", ("J_Bip_L_Shoulder", "LeftShoulder"))
        r_shoulder = find_human_bone_name(arm_obj, "right_shoulder", ("J_Bip_R_Shoulder", "RightShoulder"))

        if not has_pins and head_bone:
            pins = add_snowflake_hairpins(arm_obj, head_bone, face_objs[0] if face_objs else None)
            print(f"[Refinery] Added 3D accessory mesh: {pins.name}")
        if not has_uniform and upper_chest:
            cape = add_shoulder_capelet(arm_obj, upper_chest, l_shoulder, r_shoulder, cfg)
            print(f"[Refinery] Added 3D accessory mesh: {cape.name}")

    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None:
        ext.spec_version = "1.0"

    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    bpy.ops.export_scene.vrm(
        filepath=args.output,
        armature_object_name=arm_obj.name,
        ignore_warning=True,
    )
    print(f"[Refinery] Exported VRM 1.0 to: {args.output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
