"""
Stage B4 — Headless Blender 5.3 Segment-Direction Retarget & Native `.vrma` Exporter
(tools/mocap/blender_retarget_to_vrma.py)

Imports `shiba_miyuki.vrm`, retargets cleaned segment-direction poses, 30-finger curls
(with per-finger splay and thumb opposition), and facial expression preview curves from
`clean_and_solve_motion.py` (`solved_motion.npz`) onto Miyuki's armature using
shortest-arc swing-twist retargeting and minimal `view_layer.update()` calls, exports
a spec-compliant VRM Animation 1.0 (`.vrma`) via Blender's native `bpy.ops.export_scene.vrma`
(with VRMC_vrm_animation 1.0 injection fallback if expressions are omitted), and
optionally renders a 6-frame `1920x720` 3x2 QA preview filmstrip directly from Blender.
"""

from __future__ import annotations

import argparse
import json
import math
import struct
import sys
import tempfile
from pathlib import Path
from typing import Dict, List, Optional, Tuple

import addon_utils
import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector, Euler

MOCAP_DIR = Path(__file__).resolve().parent
REPO_ROOT = MOCAP_DIR.parent.parent
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

import anime_motion_core as core  # noqa: E402
from vrma_inject_expressions import inject_vrma_expressions  # noqa: E402


DEFAULT_VRM_PATH = REPO_ROOT / "shiba_miyuki.vrm"

EXPORT_BONES = [
    "J_Bip_C_Hips", "J_Bip_C_Spine", "J_Bip_C_Chest", "J_Bip_C_UpperChest",
    "J_Bip_C_Neck", "J_Bip_C_Head",
    "J_Bip_L_Shoulder", "J_Bip_L_UpperArm", "J_Bip_L_LowerArm", "J_Bip_L_Hand",
    "J_Bip_R_Shoulder", "J_Bip_R_UpperArm", "J_Bip_R_LowerArm", "J_Bip_R_Hand",
    "J_Bip_L_UpperLeg", "J_Bip_L_LowerLeg", "J_Bip_L_Foot", "J_Bip_L_ToeBase",
    "J_Bip_R_UpperLeg", "J_Bip_R_LowerLeg", "J_Bip_R_Foot", "J_Bip_R_ToeBase",
    "J_Bip_L_Thumb1", "J_Bip_L_Thumb2", "J_Bip_L_Thumb3",
    "J_Bip_L_Index1", "J_Bip_L_Index2", "J_Bip_L_Index3",
    "J_Bip_L_Middle1", "J_Bip_L_Middle2", "J_Bip_L_Middle3",
    "J_Bip_L_Ring1", "J_Bip_L_Ring2", "J_Bip_L_Ring3",
    "J_Bip_L_Little1", "J_Bip_L_Little2", "J_Bip_L_Little3",
    "J_Bip_R_Thumb1", "J_Bip_R_Thumb2", "J_Bip_R_Thumb3",
    "J_Bip_R_Index1", "J_Bip_R_Index2", "J_Bip_R_Index3",
    "J_Bip_R_Middle1", "J_Bip_R_Middle2", "J_Bip_R_Middle3",
    "J_Bip_R_Ring1", "J_Bip_R_Ring2", "J_Bip_R_Ring3",
    "J_Bip_R_Little1", "J_Bip_R_Little2", "J_Bip_R_Little3",
]


def enable_vrm_addon() -> None:
    if hasattr(bpy.ops.export_scene, "vrma") and hasattr(bpy.ops.import_scene, "vrm"):
        return
    for name in ("bl_ext.user_default.vrm", "bl_ext.blender_org.vrm", "vrm"):
        try:
            addon_utils.enable(name, default_set=True)
            if hasattr(bpy.ops.export_scene, "vrma"):
                return
        except Exception:
            continue
    if not hasattr(bpy.ops.export_scene, "vrma"):
        raise RuntimeError("Blender VRM add-on with bpy.ops.export_scene.vrma is not available.")


def clear_scene() -> None:
    enable_vrm_addon()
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
    for act in list(bpy.data.actions):
        bpy.data.actions.remove(act)


def import_vrm_armature(vrm_path: Path):
    if not vrm_path.exists():
        raise FileNotFoundError(f"Base VRM not found: {vrm_path}")
    res = bpy.ops.import_scene.vrm(filepath=str(vrm_path))
    if "FINISHED" not in res:
        raise RuntimeError(f"Failed importing VRM '{vrm_path}': {res}")
    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm is None:
        raise RuntimeError(f"No armature found after importing {vrm_path}")
    arm.data.pose_position = "POSE"
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    hips_eb = arm.data.edit_bones.get("J_Bip_C_Hips")
    if hips_eb is not None and hips_eb.use_connect:
        hips_eb.use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.context.view_layer.update()
    return arm


def inspect_vrma_glb(vrma_path: Path) -> Dict[str, object]:
    """Reads GLB header + JSON chunk to verify VRMC_vrm_animation 1.0 integrity."""
    raw = vrma_path.read_bytes()
    if len(raw) < 20:
        raise ValueError(f"VRMA file too small ({len(raw)} bytes): {vrma_path}")
    magic, version, _total_len = struct.unpack_from("<III", raw, 0)
    if magic != 0x46546C67 or version != 2:
        raise ValueError(f"Invalid GLB header in {vrma_path} (magic={hex(magic)}, version={version})")
    json_len, json_type = struct.unpack_from("<II", raw, 12)
    if json_type != 0x4E4F534A:
        raise ValueError(f"Missing JSON chunk in {vrma_path}")
    gltf = json.loads(raw[20 : 20 + json_len].decode("utf-8").rstrip("\x00 "))

    exts = gltf.get("extensions", {})
    vrma_ext = exts.get("VRMC_vrm_animation")
    if not isinstance(vrma_ext, dict):
        raise ValueError(f"Exported file lacks VRMC_vrm_animation extension: {vrma_path}")

    human_bones = vrma_ext.get("humanoid", {}).get("humanBones", {})
    expr_ext = vrma_ext.get("expressions", {})
    preset_exprs = sorted(expr_ext.get("preset", {}).keys()) if isinstance(expr_ext, dict) else []
    custom_exprs = sorted(expr_ext.get("custom", {}).keys()) if isinstance(expr_ext, dict) else []
    anims = gltf.get("animations", [])
    channels = anims[0].get("channels", []) if anims else []
    samplers = anims[0].get("samplers", []) if anims else []
    accessors = gltf.get("accessors", [])

    max_time = 0.0
    for smp in samplers:
        inp_idx = smp.get("input")
        if isinstance(inp_idx, int) and 0 <= inp_idx < len(accessors):
            mx = accessors[inp_idx].get("max")
            if isinstance(mx, list) and mx:
                max_time = max(max_time, float(mx[0]))

    return {
        "file_bytes": len(raw),
        "spec_version": vrma_ext.get("specVersion"),
        "human_bones_count": len(human_bones),
        "preset_expressions": preset_exprs,
        "custom_expressions": custom_exprs,
        "animation_channels": len(channels),
        "duration_seconds": round(max_time, 4),
    }


# ---------------------------------------------------------------------------
# Fast Python-Cached FK + Swing-Twist Segment Retargeting
# ---------------------------------------------------------------------------

class _ArmatureRigCache:
    """Caches rest bone matrices once to pose chains via Python FK with minimal view_layer.update()."""

    def __init__(self, arm):
        self.arm = arm
        self.rest_world3: Dict[str, Matrix] = {}
        self.rest_rel3: Dict[str, Matrix] = {}
        self.rest_rel_head: Dict[str, Vector] = {}
        self.parent_name: Dict[str, Optional[str]] = {}

        for bone in arm.data.bones:
            bn = bone.name
            self.rest_world3[bn] = bone.matrix_local.to_3x3().copy()
            if bone.parent is not None:
                pn = bone.parent.name
                self.parent_name[bn] = pn
                p_inv = bone.parent.matrix_local.inverted().to_3x3()
                self.rest_rel3[bn] = (p_inv @ bone.matrix_local.to_3x3())
                self.rest_rel_head[bn] = p_inv @ (bone.head_local - bone.parent.head_local)
            else:
                self.parent_name[bn] = None
                self.rest_rel3[bn] = bone.matrix_local.to_3x3().copy()
                self.rest_rel_head[bn] = bone.head_local.copy()

        self.world_rot3: Dict[str, Matrix] = {}
        self.world_head: Dict[str, Vector] = {}
        self.prev_hints: Dict[str, Vector] = {}

    def begin_frame(self) -> None:
        self.world_rot3.clear()
        self.world_head.clear()
        for pb in self.arm.pose.bones:
            pb.rotation_mode = "QUATERNION"
            pb.location = Vector((0.0, 0.0, 0.0))
            pb.rotation_quaternion = Quaternion((1.0, 0.0, 0.0, 0.0))
            pb.scale = Vector((1.0, 1.0, 1.0))

    def _base_world(self, bn: str) -> Tuple[Matrix, Vector]:
        pn = self.parent_name.get(bn)
        if pn is not None and pn in self.world_rot3:
            p_rot3 = self.world_rot3[pn]
            p_head = self.world_head[pn]
            return p_rot3 @ self.rest_rel3[bn], p_head + p_rot3 @ self.rest_rel_head[bn]
        bone = self.arm.data.bones[bn]
        return self.rest_world3[bn], bone.head_local.copy()

    def set_hips(self, offset_u: Vector, q_delta_b: Quaternion) -> None:
        bn = "J_Bip_C_Hips"
        pb = self.arm.pose.bones[bn]
        bone = self.arm.data.bones[bn]
        off_b = core.u2b_pos(offset_u)
        pb.location = self.rest_world3[bn].inverted() @ off_b
        desired3 = q_delta_b.to_matrix() @ self.rest_world3[bn]
        pb.rotation_quaternion = (self.rest_world3[bn].inverted() @ desired3).to_quaternion().normalized()
        self.world_rot3[bn] = desired3
        self.world_head[bn] = bone.head_local + off_b

    def set_bone_world_delta(self, bn: str, q_delta_b: Quaternion) -> None:
        pb = self.arm.pose.bones.get(bn)
        if pb is None:
            return
        base3, head_pos = self._base_world(bn)
        desired3 = q_delta_b.to_matrix() @ self.rest_world3[bn]
        pb.rotation_quaternion = (base3.inverted() @ desired3).to_quaternion().normalized()
        self.world_rot3[bn] = desired3
        self.world_head[bn] = head_pos

    def pose_swing_twist(
        self,
        bn: str,
        target_y_b: Vector,
        twist_z_hint_b: Optional[Vector] = None,
        twist_blend: float = 1.0,
    ) -> Matrix:
        pb = self.arm.pose.bones[bn]
        base3, head_pos = self._base_world(bn)
        rest_y = base3.col[1].normalized()
        tgt_y = target_y_b.normalized()

        dot_y = max(-1.0, min(1.0, rest_y.dot(tgt_y)))
        if dot_y < -0.9995:
            q_swing = Quaternion(base3.col[2].normalized(), math.pi)
        else:
            q_swing = rest_y.rotation_difference(tgt_y)
        swung3 = q_swing.to_matrix() @ base3

        final3 = swung3
        if twist_z_hint_b is not None and twist_blend > 1e-4:
            cur_z = swung3.col[2].normalized()
            proj_z = twist_z_hint_b - tgt_y * twist_z_hint_b.dot(tgt_y)
            if proj_z.length > 1e-4:
                tgt_z = proj_z.normalized()
                sin_a = cur_z.cross(tgt_z).dot(tgt_y)
                cos_a = max(-1.0, min(1.0, cur_z.dot(tgt_z)))
                ang = math.atan2(sin_a, cos_a) * twist_blend
                final3 = Quaternion(tgt_y, ang).to_matrix() @ swung3

        pb.rotation_quaternion = (base3.inverted() @ final3).to_quaternion().normalized()
        self.world_rot3[bn] = final3
        self.world_head[bn] = head_pos
        return final3


def _smooth_hint_avoid_parallel(
    raw_hint: Vector,
    bone_dir: Vector,
    prev_map: Dict[str, Vector],
    key: str,
    threshold: float = 0.42,
    max_step_deg: float = 0.0,
) -> Vector:
    """
    Projects `raw_hint` perpendicular to `bone_dir` and smoothly blends toward `prev_map[key]`
    via signed-angle rotation around `bone_dir` (zero 180-deg sign-flip discontinuity at threshold)
    when `raw_hint` approaches parallel to `bone_dir`, with optional per-frame twist-step capping.
    """
    b = bone_dir.normalized() if bone_dir.length > 1e-6 else Vector((0.0, 0.0, 1.0))
    perp = raw_hint - b * raw_hint.dot(b)
    prev_z = prev_map.get(key)
    prev_perp = (prev_z - b * prev_z.dot(b)) if prev_z is not None else Vector((0.0, 0.0, 0.0))
    has_prev = prev_perp.length >= 1e-4
    prv_n = prev_perp.normalized() if has_prev else None

    if perp.length < 1e-4:
        return prv_n if has_prev else raw_hint

    cur_n = perp.normalized()
    res_n = cur_n
    if has_prev and prv_n is not None:
        if perp.length < threshold:
            w = core.smooth_step_range(threshold - perp.length, 0.0, threshold * 0.85)
            sin_a = cur_n.cross(prv_n).dot(b)
            cos_a = max(-1.0, min(1.0, cur_n.dot(prv_n)))
            ang = math.atan2(sin_a, cos_a) * w
            res_n = (Quaternion(b, ang) @ cur_n).normalized()
        if max_step_deg > 1e-3:
            sin_s = prv_n.cross(res_n).dot(b)
            cos_s = max(-1.0, min(1.0, prv_n.dot(res_n)))
            step = math.atan2(sin_s, cos_s)
            max_rad = math.radians(max_step_deg)
            if abs(step) > max_rad:
                clamped = max_rad if step > 0.0 else -max_rad
                res_n = (Quaternion(b, clamped) @ prv_n).normalized()
    return res_n


def _pose_arm_segment_direction(
    rig: _ArmatureRigCache,
    is_right: bool,
    shoulder_lift_deg: float,
    upper_arm_dir_u: Vector,
    forearm_dir_u: Vector,
    palm_u: Vector,
    finger_u: Vector,
    elbow_pole_u: Vector,
    q_chest_b: Quaternion,
    fps: float = 30.0,
) -> None:
    side = "R" if is_right else "L"
    sign = 1.0 if is_right else -1.0

    # 1. Clavicle elevation directly from measured shoulder height relative to neck
    q_clav_local = Quaternion(Vector((0.0, -1.0, 0.0)), -math.radians(sign * shoulder_lift_deg))
    q_clav_delta = (q_chest_b @ q_clav_local).normalized()
    rig.set_bone_world_delta(f"J_Bip_{side}_Shoulder", q_clav_delta)

    # 2. UpperArm: swing from posed clavicle rest direction to measured upper_arm_dir + elbow twist
    d1 = core.u2b_dir(upper_arm_dir_u)
    d2 = core.u2b_dir(forearm_dir_u)
    _, sh_head = rig._base_world(f"J_Bip_{side}_UpperArm")
    b_up = rig.arm.data.bones[f"J_Bip_{side}_UpperArm"]
    b_lo = rig.arm.data.bones[f"J_Bip_{side}_LowerArm"]
    b_ha = rig.arm.data.bones[f"J_Bip_{side}_Hand"]
    l1 = (b_lo.head_local - b_up.head_local).length
    l2 = (b_ha.head_local - b_lo.head_local).length

    wr_approx = sh_head + d1 * l1 + d2 * l2
    mid_sw = 0.5 * (sh_head + wr_approx)
    p_pos = core.u2b_pos(elbow_pole_u)
    u_pole = (p_pos - mid_sw) - d1 * (p_pos - mid_sw).dot(d1)
    if u_pole.length < 1e-3:
        chest_fb = q_chest_b @ Vector((-sign * 0.4, 0.5, -0.2))
        chest_fb = chest_fb - d1 * chest_fb.dot(d1)
        if chest_fb.length >= 1e-3:
            u_pole = chest_fb
        else:
            u_pole = rig.prev_hints.get(f"{side}_up_pole", Vector((0.0, 0.0, -1.0)))
    u_pole = u_pole.normalized()
    rig.prev_hints[f"{side}_up_pole"] = u_pole.copy()

    max_twist_step = 960.0 / max(1.0, float(fps))
    up_z_blend = Vector((0.0, 0.0, 1.0)) * 0.72 - u_pole * 0.28
    up_z_raw = up_z_blend.normalized() if up_z_blend.length >= 0.20 else (-u_pole).normalized()
    up_z_hint = _smooth_hint_avoid_parallel(up_z_raw, d1, rig.prev_hints, f"{side}_up_z", threshold=0.36, max_step_deg=max_twist_step)
    up_rot3 = rig.pose_swing_twist(f"J_Bip_{side}_UpperArm", d1, up_z_hint, twist_blend=1.0)
    rig.prev_hints[f"{side}_up_z"] = up_rot3.col[2].copy()

    # 3. LowerArm: swing to measured forearm_dir + continuous full-circle twist from hand palm frame (twist_blend=1.0 avoids +/-180 deg atan2 branch cut)
    back_hand_b = -core.u2b_dir(palm_u)
    lo_z_hint = _smooth_hint_avoid_parallel(back_hand_b, d2, rig.prev_hints, f"{side}_lo_z", threshold=0.45, max_step_deg=max_twist_step)
    lo_rot3 = rig.pose_swing_twist(f"J_Bip_{side}_LowerArm", d2, lo_z_hint, twist_blend=1.0)
    rig.prev_hints[f"{side}_lo_z"] = lo_rot3.col[2].copy()

    # 4. Hand: align finger_dir + twist-clamped back_hand
    finger_b = core.u2b_dir(finger_u)
    hand_z_hint = _smooth_hint_avoid_parallel(back_hand_b, finger_b, rig.prev_hints, f"{side}_hand_z", threshold=0.35, max_step_deg=max_twist_step)
    hand_rot3 = rig.pose_swing_twist(f"J_Bip_{side}_Hand", finger_b, hand_z_hint, twist_blend=1.0)
    rig.prev_hints[f"{side}_hand_z"] = hand_rot3.col[2].copy()


def _pose_leg_segment_direction(
    rig: _ArmatureRigCache,
    is_right: bool,
    ankle_u: Vector,
    foot_fwd_u: Vector,
    knee_pole_u: Vector,
    rest_ankle_y: float,
    toe_pitch_deg: float,
) -> None:
    side = "R" if is_right else "L"
    sign = 1.0 if is_right else -1.0

    b_up = rig.arm.data.bones[f"J_Bip_{side}_UpperLeg"]
    b_lo = rig.arm.data.bones[f"J_Bip_{side}_LowerLeg"]
    b_ft = rig.arm.data.bones[f"J_Bip_{side}_Foot"]
    l1 = (b_lo.head_local - b_up.head_local).length
    l2 = (b_ft.head_local - b_lo.head_local).length

    _, s_pos = rig._base_world(f"J_Bip_{side}_UpperLeg")
    clamped_u = Vector((ankle_u.x, max(rest_ankle_y, ankle_u.y), ankle_u.z))
    t_pos = core.u2b_pos(clamped_u)
    p_pos = core.u2b_pos(knee_pole_u)

    st = t_pos - s_pos
    dist = core._soft_ik_distance(st.length, l1, l2, abs(l1 - l2) + 0.02)
    u_st = st.normalized() if st.length > 1e-6 else Vector((0.0, 0.0, -1.0))

    pole_proj = (p_pos - s_pos) - u_st * (p_pos - s_pos).dot(u_st)
    if pole_proj.length < 1e-4:
        # Spin-safe fallback: use the posed foot forward direction perpendicular to the hip->ankle axis
        foot_fwd_b = core.u2b_dir(foot_fwd_u)
        pole_proj = foot_fwd_b - u_st * foot_fwd_b.dot(u_st)
    if pole_proj.length < 1e-4:
        prev_kp = rig.prev_hints.get(f"{side}_knee_pole")
        if prev_kp is not None:
            pole_proj = prev_kp - u_st * prev_kp.dot(u_st)
    if pole_proj.length < 1e-4:
        ref_ax = Vector((1.0, 0.0, 0.0)) if abs(u_st.x) < 0.8 else Vector((0.0, 1.0, 0.0))
        pole_proj = ref_ax - u_st * ref_ax.dot(u_st)
    u_pole = pole_proj.normalized()
    rig.prev_hints[f"{side}_knee_pole"] = u_pole.copy()

    cos_a = max(-1.0, min(1.0, (l1 * l1 + dist * dist - l2 * l2) / (2.0 * l1 * dist)))
    sin_a = math.sqrt(max(0.0, 1.0 - cos_a * cos_a))
    k_pos = s_pos + u_st * (l1 * cos_a) + u_pole * (l1 * sin_a)

    d1 = (k_pos - s_pos).normalized()
    d2 = (t_pos - k_pos).normalized()

    rig.pose_swing_twist(f"J_Bip_{side}_UpperLeg", d1, -u_pole, twist_blend=1.0)
    rig.pose_swing_twist(f"J_Bip_{side}_LowerLeg", d2, -u_pole, twist_blend=1.0)

    side_u = foot_fwd_u.cross(Vector((0.0, 1.0, 0.0)))
    if side_u.length < 1e-4:
        side_u = Vector((1.0, 0.0, 0.0))
    else:
        side_u.normalize()
    foot_up_u = side_u.cross(foot_fwd_u).normalized()
    pitch_rad = math.radians(max(-12.0, min(28.0, toe_pitch_deg * 0.55)))
    base_dir_u = (foot_fwd_u * 0.86 - foot_up_u * 0.50).normalized()
    foot_dir_u = (base_dir_u * math.cos(pitch_rad) - foot_up_u * math.sin(pitch_rad)).normalized()
    foot_b = core.u2b_dir(foot_dir_u)
    foot_z_hint = -core.u2b_dir(foot_up_u)
    rig.pose_swing_twist(f"J_Bip_{side}_Foot", foot_b, foot_z_hint, twist_blend=1.0)

    toe_rad = math.radians(max(-16.0, min(28.0, toe_pitch_deg * 0.45)))
    toe_dir_u = (foot_fwd_u * math.cos(toe_rad) + foot_up_u * math.sin(toe_rad)).normalized()
    rig.pose_swing_twist(f"J_Bip_{side}_ToeBase", core.u2b_dir(toe_dir_u), foot_z_hint, twist_blend=1.0)


# ---------------------------------------------------------------------------
# Blender Preview Scene & QA Filmstrip
# ---------------------------------------------------------------------------

def _configure_preview_scene(arm) -> None:
    hide_prefixes = (
        "Miyuki_Outfit_CozyKnit",
        "Miyuki_Outfit_CrystalIdol",
        "Miyuki_Outfit_DressShirt",
        "Miyuki_Acc_Glasses",
        "Miyuki_Acc_Headphones",
        "Miyuki_Slippers",
        "Body_Skin_KnitThighs",
    )
    for obj in bpy.data.objects:
        if obj.type == "MESH" and any(obj.name.startswith(p) for p in hide_prefixes):
            obj.hide_render = True
            obj.hide_viewport = True

    scene = bpy.context.scene
    available_engines = {item.identifier for item in scene.render.bl_rna.properties["engine"].enum_items}
    if "BLENDER_EEVEE_NEXT" in available_engines:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    elif "BLENDER_EEVEE" in available_engines:
        scene.render.engine = "BLENDER_EEVEE"
    else:
        scene.render.engine = "BLENDER_WORKBENCH"

    if hasattr(scene, "eevee") and hasattr(scene.eevee, "taa_render_samples"):
        scene.eevee.taa_render_samples = 16

    scene.render.resolution_x = 640
    scene.render.resolution_y = 360
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"

    world = scene.world or bpy.data.worlds.new("MocapQAWorld")
    scene.world = world
    if world.node_tree is None:
        world.use_nodes = True
    bg = world.node_tree.nodes.get("Background") if world.node_tree else None
    if bg:
        bg.inputs[0].default_value = (0.09, 0.11, 0.17, 1.0)
        bg.inputs[1].default_value = 1.0

    bpy.ops.mesh.primitive_cylinder_add(vertices=48, radius=1.6, depth=0.01, location=(0.0, 0.0, -0.005))
    floor_obj = bpy.context.active_object
    floor_obj.name = "MocapQA_Floor"
    floor_mat = bpy.data.materials.new("MocapQA_FloorMat")
    if floor_mat.node_tree is None:
        floor_mat.use_nodes = True
    bsdf = floor_mat.node_tree.nodes.get("Principled BSDF") if floor_mat.node_tree else None
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (0.14, 0.17, 0.25, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.72
    floor_obj.data.materials.append(floor_mat)

    lights = [
        ("QA_Key", "AREA", (1.6, -2.2, 2.3), (58.0, 0.0, 35.0), 160.0, (1.0, 0.96, 0.92), 1.8),
        ("QA_Fill", "AREA", (-1.8, -1.8, 1.6), (68.0, 0.0, -45.0), 75.0, (0.82, 0.90, 1.0), 2.2),
        ("QA_Rim", "AREA", (-0.4, 2.0, 2.2), (125.0, 0.0, 10.0), 110.0, (0.78, 0.88, 1.0), 1.4),
    ]
    for name, ltype, loc, rot_deg, energy, col, size in lights:
        ldata = bpy.data.lights.new(name=name, type=ltype)
        ldata.energy = energy
        ldata.color = col
        ldata.size = size
        lobj = bpy.data.objects.new(name=name, object_data=ldata)
        lobj.location = loc
        lobj.rotation_euler = Euler(tuple(math.radians(a) for a in rot_deg), "XYZ")
        scene.collection.objects.link(lobj)

    cam_data = bpy.data.cameras.new("MocapQA_Camera")
    cam_data.lens = 35.0
    cam_obj = bpy.data.objects.new("MocapQA_Camera", cam_data)
    cam_obj.location = Vector((0.35, -3.80, 1.02))
    direction = Vector((0.0, 0.0, 0.90)) - cam_obj.location
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj


def render_blender_preview_filmstrip(
    arm,
    frame_count: int,
    fps: float,
    out_png: Path,
) -> Path:
    """Renders 6 key-moment frames in Blender and stitches a crisp 1920x720 3x2 QA filmstrip."""
    _configure_preview_scene(arm)
    scene = bpy.context.scene

    fracs = [0.0, 0.20, 0.40, 0.60, 0.80, 0.96]
    sample_frames = [min(frame_count - 1, max(0, int(round(f * (frame_count - 1))))) for f in fracs]

    tile_w, tile_h = 640, 360
    cols, rows = 3, 2
    out_w, out_h = tile_w * cols, tile_h * rows
    grid = np.zeros((out_h, out_w, 4), dtype=np.float32)

    with tempfile.TemporaryDirectory(prefix="mocap_blender_qa_") as tmp_dir:
        tmp_path = Path(tmp_dir)
        for idx, frame_num in enumerate(sample_frames):
            scene.frame_set(frame_num)
            bpy.context.view_layer.update()
            tile_file = tmp_path / f"tile_{idx}.png"
            scene.render.filepath = str(tile_file)
            bpy.ops.render.render(write_still=True)

            img = bpy.data.images.load(str(tile_file), check_existing=False)
            px = np.array(img.pixels[:], dtype=np.float32).reshape((tile_h, tile_w, 4))
            bpy.data.images.remove(img)

            row = idx // cols
            col = idx % cols
            y_bot = (rows - 1 - row) * tile_h
            x_left = col * tile_w
            grid[y_bot : y_bot + tile_h, x_left : x_left + tile_w, :] = px

    divider_color = np.array([0.14, 0.20, 0.32, 1.0], dtype=np.float32)
    grid[tile_h - 1 : tile_h + 1, :, :] = divider_color
    grid[:, tile_w - 1 : tile_w + 1, :] = divider_color
    grid[:, 2 * tile_w - 1 : 2 * tile_w + 1, :] = divider_color

    out_png = Path(out_png).resolve()
    out_png.parent.mkdir(parents=True, exist_ok=True)
    if out_png.exists():
        out_png.unlink()
    out_img = bpy.data.images.new("MocapQA_Filmstrip", width=out_w, height=out_h, alpha=False)
    out_img.pixels.foreach_set(grid.ravel())
    out_img.filepath_raw = str(out_png)
    out_img.file_format = "PNG"
    out_img.save()
    bpy.data.images.remove(out_img)

    manifest_info = {
        "filmstrip": str(out_png.resolve()),
        "width": out_w,
        "height": out_h,
        "fps": round(fps, 4),
        "sample_frames": [
            {"index": i, "frame": fn, "time_sec": round(fn / max(1e-3, fps), 3)}
            for i, fn in enumerate(sample_frames)
        ],
    }
    out_png.with_suffix(".json").write_text(json.dumps(manifest_info, indent=2), encoding="utf-8")
    print(f"[mocap-vrma] Rendered 1920x720 Blender QA filmstrip -> {out_png}")
    return out_png


# ---------------------------------------------------------------------------
# Main Retarget & Export
# ---------------------------------------------------------------------------

def retarget_and_export_vrma(
    solved_npz: Path,
    output_vrma: Path,
    vrm_path: Path = DEFAULT_VRM_PATH,
    preview_filmstrip: Optional[Path] = None,
    no_face: bool = False,
) -> dict:
    solved_npz = Path(solved_npz).resolve()
    output_vrma = Path(output_vrma).resolve()
    vrm_path = Path(vrm_path).resolve()
    if preview_filmstrip is not None:
        preview_filmstrip = Path(preview_filmstrip).resolve()
    if not solved_npz.exists():
        raise FileNotFoundError(f"Solved motion file not found: {solved_npz}")

    with np.load(solved_npz, allow_pickle=False) as data:
        fps = float(data["fps"])
        frame_count = int(data["frame_count"])
        rest_ankle_y = float(data["rest_ankle_y"]) if "rest_ankle_y" in data else 0.1363
        has_face = bool(data["has_face"]) if "has_face" in data else False

        hips_offset_u = data["hips_offset_u"].copy()
        q_pelvis_b = data["q_pelvis_b"].copy()
        q_chest_b = data["q_chest_b"].copy()
        q_head_b = data["q_head_b"].copy()
        l_shoulder_lift_deg = data["l_shoulder_lift_deg"].copy()
        r_shoulder_lift_deg = data["r_shoulder_lift_deg"].copy()
        l_upper_arm_dir_u = data["l_upper_arm_dir_u"].copy()
        r_upper_arm_dir_u = data["r_upper_arm_dir_u"].copy()
        l_forearm_dir_u = data["l_forearm_dir_u"].copy()
        r_forearm_dir_u = data["r_forearm_dir_u"].copy()

        l_ankle_u = data["l_ankle_u"].copy()
        r_ankle_u = data["r_ankle_u"].copy()
        l_knee_pole_u = data["l_knee_pole_u"].copy()
        r_knee_pole_u = data["r_knee_pole_u"].copy()
        l_foot_fwd_u = data["l_foot_fwd_u"].copy()
        r_foot_fwd_u = data["r_foot_fwd_u"].copy()
        l_toe_pitch_deg = data["l_toe_pitch_deg"].copy()
        r_toe_pitch_deg = data["r_toe_pitch_deg"].copy()
        l_elbow_pole_u = data["l_elbow_pole_u"].copy()
        r_elbow_pole_u = data["r_elbow_pole_u"].copy()
        l_palm_u = data["l_palm_u"].copy()
        r_palm_u = data["r_palm_u"].copy()
        l_finger_u = data["l_finger_u"].copy()
        r_finger_u = data["r_finger_u"].copy()
        l_curls = data["l_curls"].copy()
        r_curls = data["r_curls"].copy()
        l_splays = data["l_splays"].copy()
        r_splays = data["r_splays"].copy()
        l_thumb_opp = data["l_thumb_opp"].copy()
        r_thumb_opp = data["r_thumb_opp"].copy()

        expr_tracks: Dict[str, np.ndarray] = {}
        custom_arkit_tracks: Dict[str, np.ndarray] = {}
        if has_face and not no_face:
            for npz_k, vrm_k in (
                ("expr_blink_left", "blinkLeft"),
                ("expr_blink_right", "blinkRight"),
                ("expr_aa", "aa"),
                ("expr_oh", "oh"),
            ):
                if npz_k in data:
                    expr_tracks[vrm_k] = data[npz_k].copy()
            if "expr_arkit52" in data and "expr_arkit52_names" in data:
                ark_mat = data["expr_arkit52"]
                ark_names = [str(n) for n in data["expr_arkit52_names"]]
                if ark_mat.ndim == 2 and ark_mat.shape[1] == len(ark_names):
                    for col_idx, cname in enumerate(ark_names):
                        col = ark_mat[:, col_idx].astype(np.float64)
                        if float(np.max(col)) > 0.015:
                            custom_arkit_tracks[cname] = col.copy()

    clear_scene()
    arm = import_vrm_armature(vrm_path)
    rig = _ArmatureRigCache(arm)

    scene = bpy.context.scene
    scene.render.fps = max(1, int(round(fps)))
    scene.render.fps_base = float(scene.render.fps) / max(1e-3, fps)
    scene.frame_start = 0
    scene.frame_end = frame_count - 1

    action = bpy.data.actions.new(name=output_vrma.stem)
    arm.animation_data_create()
    arm.animation_data.action = action

    # Setup native VRM1 expression preview action on arm.data
    expr_targets: Dict[str, Tuple[object, str, np.ndarray]] = {}
    if expr_tracks and hasattr(arm.data, "vrm_addon_extension"):
        vrm1 = arm.data.vrm_addon_extension.vrm1
        preset_dict = vrm1.expressions.preset.name_to_expression_dict()
        arm.data.animation_data_create()
        expr_action = bpy.data.actions.new(name=f"{output_vrma.stem}_Expr")
        arm.data.animation_data.action = expr_action
        for expr_name, vals in expr_tracks.items():
            expr_obj = preset_dict.get(expr_name)
            if expr_obj is not None:
                expr_targets[expr_name] = (expr_obj, expr_obj.path_from_id("preview"), vals)

    prev_quats: Dict[str, Quaternion] = {}
    min_solved_ankle_y = 999.0
    max_bone_step_deg = 0.0
    max_bone_step_name = ""

    for f in range(frame_count):
        scene.frame_set(f)
        rig.begin_frame()

        h_off = Vector(tuple(float(v) for v in hips_offset_u[f]))
        qp = Quaternion(tuple(float(v) for v in q_pelvis_b[f])).normalized()
        qc = Quaternion(tuple(float(v) for v in q_chest_b[f])).normalized()
        qh = Quaternion(tuple(float(v) for v in q_head_b[f])).normalized()
        if qp.dot(qc) < 0.0:
            qc = -qc
        if qc.dot(qh) < 0.0:
            qh = -qh

        rig.set_hips(h_off, qp)
        rig.set_bone_world_delta("J_Bip_C_Spine", qp.slerp(qc, 0.35))
        rig.set_bone_world_delta("J_Bip_C_Chest", qp.slerp(qc, 0.70))
        rig.set_bone_world_delta("J_Bip_C_UpperChest", qc)
        rig.set_bone_world_delta("J_Bip_C_Neck", qc.slerp(qh, 0.38))
        rig.set_bone_world_delta("J_Bip_C_Head", qh)

        # Legs: segment-direction swing-twist pinned to foot-locked ankles
        _pose_leg_segment_direction(
            rig, False,
            Vector(tuple(float(v) for v in l_ankle_u[f])),
            Vector(tuple(float(v) for v in l_foot_fwd_u[f])),
            Vector(tuple(float(v) for v in l_knee_pole_u[f])),
            rest_ankle_y, float(l_toe_pitch_deg[f]),
        )
        _pose_leg_segment_direction(
            rig, True,
            Vector(tuple(float(v) for v in r_ankle_u[f])),
            Vector(tuple(float(v) for v in r_foot_fwd_u[f])),
            Vector(tuple(float(v) for v in r_knee_pole_u[f])),
            rest_ankle_y, float(r_toe_pitch_deg[f]),
        )

        # Arms: clavicle elevation from shoulder height relative to neck + segment-direction swing-twist
        _pose_arm_segment_direction(
            rig, False,
            float(l_shoulder_lift_deg[f]),
            Vector(tuple(float(v) for v in l_upper_arm_dir_u[f])),
            Vector(tuple(float(v) for v in l_forearm_dir_u[f])),
            Vector(tuple(float(v) for v in l_palm_u[f])),
            Vector(tuple(float(v) for v in l_finger_u[f])),
            Vector(tuple(float(v) for v in l_elbow_pole_u[f])),
            qc,
            fps=fps,
        )
        _pose_arm_segment_direction(
            rig, True,
            float(r_shoulder_lift_deg[f]),
            Vector(tuple(float(v) for v in r_upper_arm_dir_u[f])),
            Vector(tuple(float(v) for v in r_forearm_dir_u[f])),
            Vector(tuple(float(v) for v in r_palm_u[f])),
            Vector(tuple(float(v) for v in r_finger_u[f])),
            Vector(tuple(float(v) for v in r_elbow_pole_u[f])),
            qc,
            fps=fps,
        )

        # 30-finger curls + per-finger MCP splay + thumb opposition
        lc, rc = l_curls[f], r_curls[f]
        ls, rs = l_splays[f], r_splays[f]
        core.set_finger_curls_raw(
            arm, is_right=False,
            thumb_curl=float(lc[0]), index_curl=float(lc[1]), middle_curl=float(lc[2]),
            ring_curl=float(lc[3]), little_curl=float(lc[4]),
            thumb_opp=float(l_thumb_opp[f]),
            finger_splays=(float(ls[0]), float(ls[1]), float(ls[2]), float(ls[3])),
        )
        core.set_finger_curls_raw(
            arm, is_right=True,
            thumb_curl=float(rc[0]), index_curl=float(rc[1]), middle_curl=float(rc[2]),
            ring_curl=float(rc[3]), little_curl=float(rc[4]),
            thumb_opp=float(r_thumb_opp[f]),
            finger_splays=(float(rs[0]), float(rs[1]), float(rs[2]), float(rs[3])),
        )

        # Native expression preview keyframes
        for expr_obj, data_path, vals in expr_targets.values():
            expr_obj.preview = float(max(0.0, min(1.0, vals[f])))
            arm.data.keyframe_insert(data_path=data_path, frame=f)

        # Single view_layer.update() per frame to cross-check foot height & bone angular step
        bpy.context.view_layer.update()
        l_ft_y = float(arm.pose.bones["J_Bip_L_Foot"].head.z)
        r_ft_y = float(arm.pose.bones["J_Bip_R_Foot"].head.z)
        min_solved_ankle_y = min(min_solved_ankle_y, l_ft_y, r_ft_y)

        if f > 0:
            for bn in EXPORT_BONES:
                pb = arm.pose.bones.get(bn)
                pq = prev_quats.get(bn)
                if pb is None or pq is None:
                    continue
                cq = pb.rotation_quaternion.normalized()
                dot = min(1.0, abs(float(pq.dot(cq))))
                step_deg = math.degrees(2.0 * math.acos(dot))
                if step_deg > max_bone_step_deg:
                    max_bone_step_deg = step_deg
                    max_bone_step_name = bn

        core.keyframe_pose_with_continuity(arm, EXPORT_BONES, f, prev_quats)

    output_vrma.parent.mkdir(parents=True, exist_ok=True)
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.context.view_layer.update()

    print(f"[mocap-vrma] Exporting native VRMA via bpy.ops.export_scene.vrma -> {output_vrma}")
    res = bpy.ops.export_scene.vrma(
        filepath=str(output_vrma),
        check_existing=False,
        armature_object_name=arm.name,
    )
    if "FINISHED" not in res or not output_vrma.exists():
        raise RuntimeError(f"bpy.ops.export_scene.vrma failed: {res}")

    glb_info = inspect_vrma_glb(output_vrma)
    # Fallback preset expression injection + custom ARKit-52 expression track injection (VRMC_vrm_animation 1.0)
    need_preset_inject = bool(expr_tracks and not glb_info["preset_expressions"])
    need_custom_inject = bool(custom_arkit_tracks)
    if need_preset_inject or need_custom_inject:
        print(
            f"[mocap-vrma] Injecting VRMC_vrm_animation 1.0 expressions "
            f"(presets={need_preset_inject}, custom_arkit52={len(custom_arkit_tracks)})..."
        )
        inject_vrma_expressions(
            output_vrma,
            expr_tracks if need_preset_inject else {},
            fps=fps,
            custom_expressions=custom_arkit_tracks if need_custom_inject else None,
        )
        glb_info = inspect_vrma_glb(output_vrma)

    if glb_info["animation_channels"] < 15:
        raise RuntimeError(
            f"Exported VRMA has unexpectedly few animation channels ({glb_info['animation_channels']})."
        )

    filmstrip_out: Optional[str] = None
    if preview_filmstrip is not None:
        render_blender_preview_filmstrip(arm, frame_count, fps, preview_filmstrip)
        filmstrip_out = str(preview_filmstrip.resolve())

    metrics = {
        "input_npz": str(solved_npz.resolve()),
        "vrm_path": str(vrm_path.resolve()),
        "output_vrma": str(output_vrma.resolve()),
        "frame_count": frame_count,
        "fps": round(fps, 4),
        "min_solved_ankle_y_m": round(min_solved_ankle_y, 4),
        "max_bone_step_deg": round(max_bone_step_deg, 2),
        "max_bone_step_bone": max_bone_step_name,
        "preview_filmstrip": filmstrip_out,
        "vrma_inspect": glb_info,
    }
    output_vrma.with_suffix(".vrma_meta.json").write_text(json.dumps(metrics, indent=2), encoding="utf-8")
    print(
        f"[mocap-vrma] SUCCESS: {output_vrma.name} ({glb_info['file_bytes']} bytes, "
        f"{glb_info['human_bones_count']} humanBones, expr={glb_info['preset_expressions']}, "
        f"{glb_info['animation_channels']} channels, {glb_info['duration_seconds']}s, "
        f"min_ankle_y={min_solved_ankle_y:.4f}m)"
    )
    return metrics


def _parse_blender_args() -> argparse.Namespace:
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1 :]
    else:
        argv = []

    parser = argparse.ArgumentParser(description="Retarget solved motion onto shiba_miyuki.vrm and export .vrma.")
    parser.add_argument("--input", type=Path, required=True, help="Solved motion .npz from clean_and_solve_motion.py.")
    parser.add_argument("--output", type=Path, required=True, help="Output .vrma filepath.")
    parser.add_argument("--vrm", type=Path, default=DEFAULT_VRM_PATH, help="Base VRM 1.0 model path.")
    parser.add_argument("--preview-filmstrip", type=Path, default=None, help="Optional 1920x720 6-frame Blender QA PNG.")
    parser.add_argument("--no-face", action="store_true", help="Disable facial expression export.")
    return parser.parse_args(argv)


def main() -> int:
    args = _parse_blender_args()
    retarget_and_export_vrma(
        solved_npz=args.input,
        output_vrma=args.output,
        vrm_path=args.vrm,
        preview_filmstrip=args.preview_filmstrip,
        no_face=args.no_face,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
