"""
Extract a clean, reusable VRM 1.0 anime base template from an existing VRM.

Usage:
    blender --background --python extract_base_template.py -- \
        --input in.vrm --output anime_female_base_vrm1.vrm [--strip-ornaments]
"""

import argparse
import os
import sys

import addon_utils
import bpy


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    parser = argparse.ArgumentParser(description="Extract clean VRM 1.0 base template.")
    parser.add_argument("--input", required=True, help="Source .vrm path")
    parser.add_argument("--output", required=True, help="Target template .vrm path")
    parser.add_argument("--strip-ornaments", action="store_true", help="Remove character-specific crest/sheer meshes")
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


def main() -> int:
    args = parse_args()
    clear_scene_keep_addons()

    if not os.path.exists(args.input):
        print(f"ERROR: Source VRM not found: {args.input}", file=sys.stderr)
        return 1

    bpy.ops.import_scene.vrm(filepath=args.input)
    bpy.context.view_layer.update()

    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not armatures:
        print("ERROR: No armature found in VRM.", file=sys.stderr)
        return 1
    arm_obj = armatures[0]

    for o in list(bpy.data.objects):
        if o != arm_obj and o.parent != arm_obj:
            bpy.data.objects.remove(o, do_unlink=True)

    if args.strip_ornaments:
        strip_tokens = ("bloomcrest", "sheer")
        for o in list(bpy.data.objects):
            if o.type == "MESH" and any(tok in o.name.lower() or tok in o.data.name.lower() for tok in strip_tokens):
                print(f"[Template] Stripping ornament mesh: {o.name}")
                bpy.data.objects.remove(o, do_unlink=True)
        for mesh in list(bpy.data.meshes):
            if mesh.users == 0:
                bpy.data.meshes.remove(mesh)

    ext = getattr(arm_obj.data, "vrm_addon_extension", None)
    if ext is not None:
        ext.spec_version = "1.0"
        meta = getattr(ext.vrm1, "meta", None)
        if meta is not None:
            for attr in ("vrm_name", "title", "name"):
                if hasattr(meta, attr):
                    try:
                        setattr(meta, attr, "Anime Female Base VRM1")
                    except AttributeError:
                        pass

    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    bpy.ops.export_scene.vrm(
        filepath=args.output,
        armature_object_name=arm_obj.name,
        ignore_warning=True,
    )
    print(f"[Template] Exported clean base template: {args.output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
