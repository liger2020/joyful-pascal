"""
Headless Blender 5.3 Mixamo `.fbx` -> `.vrma` Retargeting Pipeline
(tools/mocap/fbx_to_vrma.py)

Pure-Python helpers (`MIXAMO_TO_MIYUKI_BONE_MAP`, `normalize_mixamo_bone_name`,
`validate_fbx_file`, `resolve_bone_mapping`) can be imported cleanly outside Blender
without requiring `bpy`.

When executed inside Blender 5.3:
    blender --background --factory-startup --python-exit-code 1 \
        --python tools/mocap/fbx_to_vrma.py -- \
        --input dance.fbx --output dance_mixamo.vrma --vrm shiba_miyuki.vrm
"""

from __future__ import annotations

import argparse
import json
import math
import re
import sys
from pathlib import Path
from typing import Dict, Iterable, List, Optional, Tuple


MAX_FBX_BYTES = 100 * 1024 * 1024
MIN_FBX_BYTES = 32
BINARY_FBX_MAGIC = b"Kaydara FBX Binary  \x00"

# Complete 52-bone Mixamo -> Miyuki VRM 1.0 rig map (22 core humanoid + 30 fingers).
MIXAMO_TO_MIYUKI_BONE_MAP: Dict[str, str] = {
    "hips": "J_Bip_C_Hips",
    "spine": "J_Bip_C_Spine",
    "spine1": "J_Bip_C_Chest",
    "spine2": "J_Bip_C_UpperChest",
    "neck": "J_Bip_C_Neck",
    "head": "J_Bip_C_Head",
    "leftshoulder": "J_Bip_L_Shoulder",
    "leftarm": "J_Bip_L_UpperArm",
    "leftforearm": "J_Bip_L_LowerArm",
    "lefthand": "J_Bip_L_Hand",
    "rightshoulder": "J_Bip_R_Shoulder",
    "rightarm": "J_Bip_R_UpperArm",
    "rightforearm": "J_Bip_R_LowerArm",
    "righthand": "J_Bip_R_Hand",
    "leftupleg": "J_Bip_L_UpperLeg",
    "leftleg": "J_Bip_L_LowerLeg",
    "leftfoot": "J_Bip_L_Foot",
    "lefttoebase": "J_Bip_L_ToeBase",
    "rightupleg": "J_Bip_R_UpperLeg",
    "rightleg": "J_Bip_R_LowerLeg",
    "rightfoot": "J_Bip_R_Foot",
    "righttoebase": "J_Bip_R_ToeBase",
    # Left 15 finger phalanges
    "lefthandthumb1": "J_Bip_L_Thumb1",
    "lefthandthumb2": "J_Bip_L_Thumb2",
    "lefthandthumb3": "J_Bip_L_Thumb3",
    "lefthandindex1": "J_Bip_L_Index1",
    "lefthandindex2": "J_Bip_L_Index2",
    "lefthandindex3": "J_Bip_L_Index3",
    "lefthandmiddle1": "J_Bip_L_Middle1",
    "lefthandmiddle2": "J_Bip_L_Middle2",
    "lefthandmiddle3": "J_Bip_L_Middle3",
    "lefthandring1": "J_Bip_L_Ring1",
    "lefthandring2": "J_Bip_L_Ring2",
    "lefthandring3": "J_Bip_L_Ring3",
    "lefthandpinky1": "J_Bip_L_Little1",
    "lefthandpinky2": "J_Bip_L_Little2",
    "lefthandpinky3": "J_Bip_L_Little3",
    # Right 15 finger phalanges
    "righthandthumb1": "J_Bip_R_Thumb1",
    "righthandthumb2": "J_Bip_R_Thumb2",
    "righthandthumb3": "J_Bip_R_Thumb3",
    "righthandindex1": "J_Bip_R_Index1",
    "righthandindex2": "J_Bip_R_Index2",
    "righthandindex3": "J_Bip_R_Index3",
    "righthandmiddle1": "J_Bip_R_Middle1",
    "righthandmiddle2": "J_Bip_R_Middle2",
    "righthandmiddle3": "J_Bip_R_Middle3",
    "righthandring1": "J_Bip_R_Ring1",
    "righthandring2": "J_Bip_R_Ring2",
    "righthandring3": "J_Bip_R_Ring3",
    "righthandpinky1": "J_Bip_R_Little1",
    "righthandpinky2": "J_Bip_R_Little2",
    "righthandpinky3": "J_Bip_R_Little3",
}

_MIXAMO_ALIASES: Dict[str, str] = {
    "leftfoottoebase": "lefttoebase",
    "rightfoottoebase": "righttoebase",
    "pelvis": "hips",
    "chest": "spine1",
    "upperchest": "spine2",
}

_PREFIX_RE = re.compile(r"^(?:mixamorig\d*[:._-]?|armature[|:._-])", re.IGNORECASE)


def normalize_mixamo_bone_name(raw_name: str) -> str:
    """Normalizes Mixamo/FBX bone names by stripping namespaces, prefixes, and punctuation."""
    if not raw_name:
        return ""
    s = str(raw_name).strip()
    for sep in ("|", ":", "/"):
        if sep in s:
            s = s.split(sep)[-1]
    if "." in s:
        head, tail = s.rsplit(".", 1)
        if head.lower().startswith("mixamorig") or head.lower() == "armature":
            s = tail
    s = _PREFIX_RE.sub("", s)
    s = re.sub(r"[^a-zA-Z0-9]", "", s).lower()
    if s.startswith("mixamorig"):
        s = re.sub(r"^mixamorig\d*", "", s)
    return _MIXAMO_ALIASES.get(s, s)


def resolve_bone_mapping(source_bone_names: Iterable[str]) -> Dict[str, str]:
    """Maps raw source armature bone names -> Miyuki VRM bone names."""
    mapping: Dict[str, str] = {}
    used_targets = set()
    for raw in source_bone_names:
        norm = normalize_mixamo_bone_name(raw)
        tgt = MIXAMO_TO_MIYUKI_BONE_MAP.get(norm)
        if tgt and tgt not in used_targets:
            mapping[str(raw)] = tgt
            used_targets.add(tgt)
    return mapping


def validate_fbx_file(path: Path | str, max_bytes: int = MAX_FBX_BYTES) -> Tuple[bool, str]:
    """Validates `.fbx` existence, extension, size cap, and binary/ASCII FBX header."""
    if not path:
        return False, "FBX path is empty."
    p = Path(path)
    if p.suffix.lower() != ".fbx":
        return False, f"Expected .fbx extension, got '{p.suffix}'."
    if not p.exists() or not p.is_file():
        return False, f"FBX file does not exist: {p}"

    size = p.stat().st_size
    if size < MIN_FBX_BYTES:
        return False, f"FBX file is too small ({size} bytes < {MIN_FBX_BYTES})."
    if size > max_bytes:
        return False, f"FBX file exceeds maximum size ({size} > {max_bytes} bytes)."

    with p.open("rb") as f:
        head = f.read(1024)

    if head.startswith(BINARY_FBX_MAGIC):
        return True, "binary"

    text_head = head.decode("utf-8", errors="ignore")
    if text_head.startswith("; FBX") or "FBXHeaderExtension" in text_head:
        return True, "ascii"

    return False, "Unrecognized FBX header (neither binary Kaydara nor ASCII FBX)."


def _ensure_repo_paths() -> Tuple[Path, Path]:
    mocap_dir = Path(__file__).resolve().parent
    repo_root = mocap_dir.parent.parent
    scripts_dir = repo_root / "scripts"
    for p in (str(scripts_dir), str(mocap_dir)):
        if p not in sys.path:
            sys.path.insert(0, p)
    return mocap_dir, repo_root


def _detect_frame_range(src_arm, fallback_fps: float) -> Tuple[int, int, float]:
    import bpy  # type: ignore

    scene = bpy.context.scene
    scene_fps = float(scene.render.fps) / max(1e-3, float(scene.render.fps_base))
    src_fps = scene_fps if scene_fps > 1.0 else fallback_fps

    if src_arm.animation_data and src_arm.animation_data.action:
        fr_start, fr_end = src_arm.animation_data.action.frame_range
        s = int(math.floor(fr_start))
        e = int(math.ceil(fr_end))
        if e > s:
            return s, e, src_fps

    return int(scene.frame_start), max(int(scene.frame_start) + 1, int(scene.frame_end)), src_fps


def retarget_mixamo_fbx_to_vrma(
    fbx_path: Path,
    output_vrma: Path,
    vrm_path: Optional[Path] = None,
    target_fps: float = 30.0,
    loop_blend_frames: int = 4,
) -> Dict[str, object]:
    """Runs headless Blender 5.3 Mixamo `.fbx` -> `.vrma` retargeting and verifies output GLB."""
    import bpy  # type: ignore
    from mathutils import Matrix, Quaternion, Vector  # type: ignore

    _, repo_root = _ensure_repo_paths()
    import anime_motion_core as core  # type: ignore
    import blender_retarget_to_vrma as br  # type: ignore
    from vrma_inject_expressions import inject_vrma_expressions  # type: ignore

    ok, fbx_kind_or_err = validate_fbx_file(fbx_path)
    if not ok:
        raise ValueError(f"Invalid Mixamo FBX '{fbx_path}': {fbx_kind_or_err}")

    resolved_vrm = vrm_path if vrm_path is not None else (repo_root / "shiba_miyuki.vrm")
    if not resolved_vrm.exists():
        resolved_vrm = repo_root / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"

    br.clear_scene()
    tgt_arm = br.import_vrm_armature(resolved_vrm)

    # Snapshot Miyuki bind/rest world transforms and foot floor reference before FBX import.
    tgt_rest_world3: Dict[str, Matrix] = {}
    tgt_rest_rel3: Dict[str, Matrix] = {}
    for bone in tgt_arm.data.bones:
        tgt_rest_world3[bone.name] = (tgt_arm.matrix_world.to_3x3() @ bone.matrix_local.to_3x3()).normalized()
        if bone.parent is not None:
            tgt_rest_rel3[bone.name] = bone.parent.matrix_local.inverted().to_3x3() @ bone.matrix_local.to_3x3()
        else:
            tgt_rest_rel3[bone.name] = bone.matrix_local.to_3x3().copy()

    rest_hips_pos = (tgt_arm.matrix_world @ tgt_arm.data.bones["J_Bip_C_Hips"].head_local).copy()
    l_foot_rest_z = float((tgt_arm.matrix_world @ tgt_arm.data.bones["J_Bip_L_Foot"].head_local).z)
    r_foot_rest_z = float((tgt_arm.matrix_world @ tgt_arm.data.bones["J_Bip_R_Foot"].head_local).z)
    rest_foot_min_z = min(l_foot_rest_z, r_foot_rest_z)

    pre_objects = set(bpy.data.objects.keys())
    pre_actions = set(bpy.data.actions.keys())

    res = bpy.ops.import_scene.fbx(filepath=str(fbx_path), automatic_bone_orientation=False)
    if "FINISHED" not in res:
        raise RuntimeError(f"bpy.ops.import_scene.fbx failed for '{fbx_path}': {res}")

    imported_objects = [bpy.data.objects[name] for name in bpy.data.objects.keys() if name not in pre_objects]
    src_arm = next((obj for obj in imported_objects if obj.type == "ARMATURE" and obj != tgt_arm), None)
    if src_arm is None:
        raise RuntimeError(f"Imported FBX '{fbx_path}' did not contain an Armature object.")

    bone_map = resolve_bone_mapping(b.name for b in src_arm.data.bones)
    if "J_Bip_C_Hips" not in bone_map.values() or len(bone_map) < 8:
        raise RuntimeError(f"Insufficient Mixamo bone mapping ({len(bone_map)} matched bones) in '{fbx_path}'.")

    # Cache source armature rest world rotations & hips rest height (with matrix_world accounting for FBX scale/rot).
    src_arm_rot3 = src_arm.matrix_world.to_3x3().normalized()
    src_rest_world3: Dict[str, Matrix] = {}
    for src_name in bone_map:
        src_bone = src_arm.data.bones[src_name]
        src_rest_world3[src_name] = (src_arm_rot3 @ src_bone.matrix_local.to_3x3()).normalized()

    src_hips_name = next(k for k, v in bone_map.items() if v == "J_Bip_C_Hips")
    src_hips_rest_world = (src_arm.matrix_world @ src_arm.data.bones[src_hips_name].head_local).copy()
    src_hips_z = max(0.10, float(src_hips_rest_world.z))
    tgt_hips_z = max(0.10, float(rest_hips_pos.z))
    height_scale = tgt_hips_z / src_hips_z

    src_start, src_end, src_fps = _detect_frame_range(src_arm, fallback_fps=target_fps)
    duration_sec = max(1.0 / max(1.0, target_fps), float(src_end - src_start) / max(1.0, src_fps))
    out_fps = max(12.0, min(60.0, float(target_fps)))
    out_frames = max(2, int(round(duration_sec * out_fps)) + 1)

    # Sample source world rotations and hips offsets at target FPS.
    scene = bpy.context.scene
    sampled_world_deltas: List[Dict[str, Quaternion]] = []
    sampled_hips_offsets: List[Vector] = []
    reverse_map = {tgt: src for src, tgt in bone_map.items()}

    for f in range(out_frames):
        t_norm = float(f) / max(1, out_frames - 1)
        src_frame = src_start + t_norm * float(src_end - src_start)
        src_frame_i = int(round(src_frame))
        subframe = float(src_frame - src_frame_i)
        scene.frame_set(src_frame_i, subframe=subframe)
        bpy.context.view_layer.update()

        src_pose_rot3 = src_arm.matrix_world.to_3x3().normalized()
        deltas: Dict[str, Quaternion] = {}
        for tgt_name, src_name in reverse_map.items():
            src_pb = src_arm.pose.bones.get(src_name)
            if src_pb is None:
                continue
            r_pose = (src_pose_rot3 @ src_pb.matrix.to_3x3()).normalized()
            r_delta = (r_pose @ src_rest_world3[src_name].inverted()).to_quaternion().normalized()
            deltas[tgt_name] = r_delta
        sampled_world_deltas.append(deltas)

        hips_pb = src_arm.pose.bones[src_hips_name]
        hips_world_now = src_arm.matrix_world @ hips_pb.head
        sampled_hips_offsets.append((hips_world_now - src_hips_rest_world) * height_scale)

    # Remove temporary Mixamo objects & actions before keying/exporting Miyuki's armature.
    for obj in imported_objects:
        if obj.name in bpy.data.objects:
            bpy.data.objects.remove(obj, do_unlink=True)
    for act_name in list(bpy.data.actions.keys()):
        if act_name not in pre_actions:
            bpy.data.actions.remove(bpy.data.actions[act_name])

    # Optional subtle loop cross-fade on tail frames so exported dances loop cleanly.
    blend_n = max(0, min(loop_blend_frames, out_frames // 4))
    if blend_n > 0:
        for k in range(blend_n):
            alpha = float(k + 1) / float(blend_n + 1)
            idx = out_frames - blend_n + k
            sampled_hips_offsets[idx] = sampled_hips_offsets[idx].lerp(sampled_hips_offsets[0], alpha)
            for tgt_name, q0 in sampled_world_deltas[0].items():
                qi = sampled_world_deltas[idx].get(tgt_name)
                if qi is None:
                    continue
                if qi.dot(q0) < 0.0:
                    q0_aligned = -q0
                else:
                    q0_aligned = q0
                sampled_world_deltas[idx][tgt_name] = qi.slerp(q0_aligned, alpha).normalized()

    # Configure target scene & action on Miyuki.
    scene.render.fps = int(round(out_fps))
    scene.render.fps_base = 1.0
    scene.frame_start = 0
    scene.frame_end = out_frames - 1

    action = bpy.data.actions.new(name=output_vrma.stem)
    tgt_arm.animation_data_create()
    tgt_arm.animation_data.action = action

    # Key subtle cheerful & natural blink expression tracks alongside body motion.
    expr_tracks: Dict[str, List[float]] = {
        "happy": [0.28 for _ in range(out_frames)],
        "blinkLeft": [0.0 for _ in range(out_frames)],
        "blinkRight": [0.0 for _ in range(out_frames)],
    }
    blink_period = max(24, int(round(out_fps * 3.2)))
    for f in range(out_frames):
        phase = f % blink_period
        if phase in (3, 4, 5):
            w = 1.0 if phase == 4 else 0.55
            expr_tracks["blinkLeft"][f] = w
            expr_tracks["blinkRight"][f] = w

    expr_targets = {}
    if hasattr(tgt_arm.data, "vrm_addon_extension"):
        vrm1 = tgt_arm.data.vrm_addon_extension.vrm1
        preset_dict = vrm1.expressions.preset.name_to_expression_dict()
        tgt_arm.data.animation_data_create()
        expr_action = bpy.data.actions.new(name=f"{output_vrma.stem}_Expr")
        tgt_arm.data.animation_data.action = expr_action
        for expr_name, vals in expr_tracks.items():
            expr_obj = preset_dict.get(expr_name)
            if expr_obj is not None:
                expr_targets[expr_name] = (expr_obj, expr_obj.path_from_id("preview"), vals)

    prev_quats: Dict[str, Quaternion] = {}
    for f in range(out_frames):
        scene.frame_set(f)
        for pb in tgt_arm.pose.bones:
            pb.rotation_mode = "QUATERNION"
            pb.location = Vector((0.0, 0.0, 0.0))
            pb.rotation_quaternion = Quaternion((1.0, 0.0, 0.0, 0.0))
            pb.scale = Vector((1.0, 1.0, 1.0))

        deltas = sampled_world_deltas[f]
        pose_world_rot3: Dict[str, Matrix] = {}

        for bn in br.EXPORT_BONES:
            pb = tgt_arm.pose.bones.get(bn)
            if pb is None:
                continue

            q_delta = deltas.get(bn, Quaternion((1.0, 0.0, 0.0, 0.0)))
            desired_world3 = (q_delta.to_matrix() @ tgt_rest_world3[bn]).normalized()

            if pb.parent is not None:
                pn = pb.parent.name
                parent_world3 = pose_world_rot3.get(pn, tgt_rest_world3.get(pn, Matrix.Identity(3)))
                base_world3 = (parent_world3 @ tgt_rest_rel3[bn]).normalized()
            else:
                base_world3 = (tgt_arm.matrix_world.to_3x3().normalized() @ tgt_rest_rel3[bn]).normalized()

            q_basis = (base_world3.inverted() @ desired_world3).to_quaternion().normalized()
            pb.rotation_quaternion = q_basis
            pose_world_rot3[bn] = desired_world3

            if bn == "J_Bip_C_Hips":
                pb.location = tgt_rest_world3[bn].inverted() @ sampled_hips_offsets[f]

        bpy.context.view_layer.update()
        l_ft_z = float((tgt_arm.matrix_world @ tgt_arm.pose.bones["J_Bip_L_Foot"].head).z)
        r_ft_z = float((tgt_arm.matrix_world @ tgt_arm.pose.bones["J_Bip_R_Foot"].head).z)
        min_ft_z = min(l_ft_z, r_ft_z)
        if min_ft_z < rest_foot_min_z - 0.01:
            lift = (rest_foot_min_z - min_ft_z)
            hips_pb = tgt_arm.pose.bones["J_Bip_C_Hips"]
            hips_pb.location += tgt_rest_world3["J_Bip_C_Hips"].inverted() @ Vector((0.0, 0.0, lift))

        for expr_obj, data_path, vals in expr_targets.values():
            expr_obj.preview = float(vals[f])
            tgt_arm.data.keyframe_insert(data_path=data_path, frame=f)

        core.keyframe_pose_with_continuity(tgt_arm, br.EXPORT_BONES, f, prev_quats)

    output_vrma.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.view_layer.objects.active = tgt_arm
    tgt_arm.select_set(True)
    bpy.context.view_layer.update()

    export_res = bpy.ops.export_scene.vrma(
        filepath=str(output_vrma),
        check_existing=False,
        armature_object_name=tgt_arm.name,
    )
    if "FINISHED" not in export_res or not output_vrma.exists():
        raise RuntimeError(f"bpy.ops.export_scene.vrma failed: {export_res}")

    glb_info = br.inspect_vrma_glb(output_vrma)
    if not glb_info["preset_expressions"]:
        inject_vrma_expressions(output_vrma, expr_tracks, fps=out_fps)
        glb_info = br.inspect_vrma_glb(output_vrma)

    metrics = {
        "input_fbx": str(fbx_path.resolve()),
        "fbx_format": fbx_kind_or_err,
        "output_vrma": str(output_vrma.resolve()),
        "mapped_bones": len(bone_map),
        "frame_count": out_frames,
        "fps": round(out_fps, 2),
        "vrma_inspect": glb_info,
    }
    print(f"[fbx-to-vrma] SUCCESS: {json.dumps(metrics)}")
    return metrics


def _parse_cli_args() -> argparse.Namespace:
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1 :]
    else:
        argv = []

    parser = argparse.ArgumentParser(description="Convert Mixamo .fbx animation to Miyuki .vrma.")
    parser.add_argument("--input", type=Path, required=True, help="Input Mixamo .fbx path.")
    parser.add_argument("--output", type=Path, required=True, help="Output .vrma path.")
    parser.add_argument("--vrm", type=Path, default=None, help="Base shiba_miyuki.vrm path.")
    parser.add_argument("--fps", type=float, default=30.0, help="Target VRMA FPS.")
    parser.add_argument("--loop-blend-frames", type=int, default=4, help="Tail frames to blend for looping.")
    return parser.parse_args(argv)


def main() -> int:
    args = _parse_cli_args()
    retarget_mixamo_fbx_to_vrma(
        fbx_path=args.input,
        output_vrma=args.output,
        vrm_path=args.vrm,
        target_fps=args.fps,
        loop_blend_frames=args.loop_blend_frames,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
