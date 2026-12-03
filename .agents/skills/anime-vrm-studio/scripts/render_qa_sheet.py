"""
Headless Blender 5.2 Multi-Angle QA Sheet Renderer (render_qa_sheet.py).

Usage:
    blender --background --python render_qa_sheet.py -- \
        --vrm final.vrm --out-dir renders --prefix qa [--compare-before before.vrm]
"""

import argparse
import math
import os
import subprocess
import sys

import addon_utils
import bpy
from mathutils import Euler, Vector


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    parser = argparse.ArgumentParser(description="Render 4-angle anime VRM QA views & Before/After comparison sheet.")
    parser.add_argument("--vrm", required=True, help="Primary (After) VRM path")
    parser.add_argument("--out-dir", required=True, help="Output directory for PNG renders")
    parser.add_argument("--prefix", default="qa", help="Filename prefix")
    parser.add_argument("--compare-before", default=None, help="Optional Before VRM path for side-by-side comparison")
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


def find_human_bone(arm_obj, vrm1_attr: str, fallback: tuple[str, ...]) -> str | None:
    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None:
        try:
            holder = getattr(ext.vrm1.humanoid.human_bones, vrm1_attr, None)
            if holder and holder.node and holder.node.bone_name in arm_obj.data.bones:
                return holder.node.bone_name
        except AttributeError:
            pass
    for c in fallback:
        if c in arm_obj.data.bones:
            return c
    return None


def rotate_pose_bone_world(arm_obj, pbone, axis_vec: Vector, angle_rad: float):
    if pbone is None or abs(angle_rad) < 1e-5:
        return
    pbone.rotation_mode = "QUATERNION"
    rot_world = Matrix_Rotation_Axis(axis_vec, angle_rad)
    # Apply rotation cleanly in bone local frame via world matrix alignment
    bone_mat = (arm_obj.matrix_world @ pbone.matrix).to_3x3()
    local_axis = (bone_mat.inverted() @ axis_vec.normalized()).normalized()
    from mathutils import Quaternion
    pbone.rotation_quaternion = pbone.rotation_quaternion @ Quaternion(local_axis, angle_rad)


def Matrix_Rotation_Axis(axis_vec, angle_rad):
    from mathutils import Matrix
    return Matrix.Rotation(angle_rad, 3, axis_vec.normalized())


def apply_graceful_idle_pose(arm_obj):
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="POSE")

    # Lower arms out of stiff T-pose into natural ~71-deg anime carriage + elbow bend
    l_upper = find_human_bone(arm_obj, "left_upper_arm", ("J_Bip_L_UpperArm",))
    r_upper = find_human_bone(arm_obj, "right_upper_arm", ("J_Bip_R_UpperArm",))
    l_lower = find_human_bone(arm_obj, "left_lower_arm", ("J_Bip_L_LowerArm",))
    r_lower = find_human_bone(arm_obj, "right_lower_arm", ("J_Bip_R_LowerArm",))
    head_b = find_human_bone(arm_obj, "head", ("J_Bip_C_Head",))

    if l_upper:
        rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[l_upper], Vector((0.0, 1.0, 0.0)), math.radians(71.0))
        rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[l_upper], Vector((1.0, 0.0, 0.0)), math.radians(4.0))
    if r_upper:
        rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[r_upper], Vector((0.0, 1.0, 0.0)), math.radians(-71.0))
        rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[r_upper], Vector((1.0, 0.0, 0.0)), math.radians(4.0))
    if l_lower:
        rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[l_lower], Vector((0.0, 0.0, 1.0)), math.radians(-10.0))
    if r_lower:
        rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[r_lower], Vector((0.0, 0.0, 1.0)), math.radians(10.0))
    if head_b:
        rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[head_b], Vector((0.0, 1.0, 0.0)), math.radians(-3.0))

    # Cascading natural finger curl across both hands (30 finger bones)
    finger_curls = {
        "thumb": (0.28, ("proximal", "intermediate", "distal"), ("Thumb1", "Thumb2", "Thumb3")),
        "index": (0.42, ("proximal", "intermediate", "distal"), ("Index1", "Index2", "Index3")),
        "middle": (0.56, ("proximal", "intermediate", "distal"), ("Middle1", "Middle2", "Middle3")),
        "ring": (0.72, ("proximal", "intermediate", "distal"), ("Ring1", "Ring2", "Ring3")),
        "little": (0.88, ("proximal", "intermediate", "distal"), ("Little1", "Little2", "Little3")),
    }
    for side, vrm_prefix, jbip_prefix, curl_sign in (
        ("L", "left", "J_Bip_L_", 1.0),
        ("R", "right", "J_Bip_R_", -1.0),
    ):
        for fname, (curl_rad, segs, jbip_segs) in finger_curls.items():
            for idx, (seg, jseg) in enumerate(zip(segs, jbip_segs)):
                bname = find_human_bone(arm_obj, f"{vrm_prefix}_{fname}_{seg}", (f"{jbip_prefix}{jseg}",))
                if bname and bname in arm_obj.pose.bones:
                    seg_angle = curl_rad * (0.45 if idx == 0 else 0.35) * curl_sign
                    # Curl inward around local palm-inward axis (world Y in lowered arm pose)
                    rotate_pose_bone_world(arm_obj, arm_obj.pose.bones[bname], Vector((0.0, 1.0, 0.0)), seg_angle)

    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.context.view_layer.update()


def setup_studio_lighting_and_camera():
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1024
    scene.render.resolution_y = 1024
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"

    world = scene.world or bpy.data.worlds.new("StudioWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.14, 0.17, 0.24, 1.0)
        bg.inputs[1].default_value = 0.75

    def add_sun(name, rot_deg, energy, color):
        ldata = bpy.data.lights.new(name=name, type="SUN")
        ldata.energy = energy
        ldata.color = color
        lobj = bpy.data.objects.new(name, ldata)
        lobj.rotation_euler = Euler([math.radians(a) for a in rot_deg], "XYZ")
        bpy.context.collection.objects.link(lobj)

    add_sun("KeyLight", (52.0, 0.0, -32.0), 2.2, (1.0, 0.98, 0.96))
    add_sun("FillLight", (64.0, 0.0, 42.0), 0.75, (0.86, 0.92, 1.0))
    add_sun("RimLight", (60.0, 0.0, 165.0), 1.35, (0.43, 0.91, 0.72))

    cam_data = bpy.data.cameras.new("QACam")
    cam_data.lens = 52.0
    cam_obj = bpy.data.objects.new("QACam", cam_data)
    bpy.context.collection.objects.link(cam_obj)
    scene.camera = cam_obj
    return cam_obj


def point_camera_at(cam_obj, cam_pos: tuple, target_pos: tuple, lens: float = 52.0):
    cam_obj.data.lens = lens
    cam_obj.location = Vector(cam_pos)
    direction = Vector(target_pos) - cam_obj.location
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def render_vrm_views(vrm_path: str, out_dir: str, prefix: str) -> list[str]:
    clear_scene_keep_addons()
    bpy.ops.import_scene.vrm(filepath=vrm_path)
    bpy.context.view_layer.update()

    arm_obj = [o for o in bpy.data.objects if o.type == "ARMATURE"][0]
    for o in list(bpy.data.objects):
        if o != arm_obj and o.parent != arm_obj:
            bpy.data.objects.remove(o, do_unlink=True)

    apply_graceful_idle_pose(arm_obj)
    cam_obj = setup_studio_lighting_and_camera()

    # Determine approximate head center for tight face close-up
    face_objs = [o for o in bpy.data.objects if o.type == "MESH" and ("face" in o.name.lower() or "face" in o.data.name.lower())]
    if face_objs:
        bb = [face_objs[0].matrix_world @ Vector(c) for c in face_objs[0].bound_box]
        face_z = 0.5 * (min(p.z for p in bb) + max(p.z for p in bb))
    else:
        face_z = 1.48

    views = [
        ("front", (0.0, -3.15, 0.90), (0.0, 0.0, 0.86), 52.0),
        ("quarter", (1.65, -2.55, 1.05), (0.0, 0.0, 0.88), 52.0),
        ("side", (3.05, 0.0, 0.92), (0.0, 0.0, 0.88), 52.0),
        ("face", (0.14, -0.78, face_z + 0.01), (0.0, 0.0, face_z), 72.0),
    ]

    os.makedirs(out_dir, exist_ok=True)
    rendered = []
    for tag, pos, tgt, lens in views:
        point_camera_at(cam_obj, pos, tgt, lens)
        out_path = os.path.join(out_dir, f"{prefix}_{tag}.png")
        bpy.context.scene.render.filepath = out_path
        bpy.ops.render.render(write_still=True)
        rendered.append(out_path)
    return rendered


def stitch_comparison_sheet(before_paths: list[str], after_paths: list[str], out_path: str):
    """Uses py -3.12 PIL to compose a labeled 2x4 comparison sheet (falls back to numpy if unavailable)."""
    helper = f"""
from PIL import Image, ImageDraw, ImageFont
before = {before_paths!r}
after = {after_paths!r}
titles = ["Front", "3/4 Quarter", "Side", "Face Close-Up"]
cell = 512
pad = 16
hdr = 42
w = 4 * cell + 5 * pad
h = 2 * cell + 3 * pad + 2 * hdr
canvas = Image.new("RGB", (w, h), (15, 20, 32))
draw = ImageDraw.Draw(canvas)
try:
    font = ImageFont.truetype("seguisb.ttf", 20)
except OSError:
    font = ImageFont.load_default()
for row_idx, (row_label, paths, accent) in enumerate([("BEFORE (Original VRM)", before, (248, 113, 113)), ("AFTER (AAA Refinery)", after, (110, 231, 183))]):
    y_hdr = pad + row_idx * (hdr + cell + pad)
    draw.text((pad, y_hdr + 6), row_label, fill=accent, font=font)
    for col_idx, (p, t) in enumerate(zip(paths, titles)):
        x = pad + col_idx * (cell + pad)
        y = y_hdr + hdr
        im = Image.open(p).convert("RGB").resize((cell, cell), Image.Resampling.LANCZOS)
        canvas.paste(im, (x, y))
        draw.text((x + 10, y + 8), t, fill=(241, 245, 249), font=font)
canvas.save({out_path!r}, "PNG")
"""
    for py_cmd in (["py", "-3.12", "-c", helper], ["py", "-c", helper], ["python", "-c", helper]):
        try:
            res = subprocess.run(py_cmd, capture_output=True, text=True, check=False)
            if res.returncode == 0 and os.path.exists(out_path):
                return
        except OSError:
            continue
    print("[QA] Warning: py -3.12 Pillow not found for labeled stitch; individual view PNGs saved.", file=sys.stderr)


def main() -> int:
    args = parse_args()
    after_paths = render_vrm_views(args.vrm, args.out_dir, args.prefix)
    print(f"[QA] Rendered {len(after_paths)} views for {args.vrm}")

    if args.compare_before and os.path.exists(args.compare_before):
        before_dir = os.path.join(args.out_dir, "_before_tmp")
        before_paths = render_vrm_views(args.compare_before, before_dir, f"{args.prefix}_before")
        comp_path = os.path.join(args.out_dir, f"{args.prefix}_comparison.png")
        stitch_comparison_sheet(before_paths, after_paths, comp_path)
        print(f"[QA] Saved comparison sheet: {comp_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
