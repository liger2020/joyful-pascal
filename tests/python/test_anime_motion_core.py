"""
Unit tests for scripts/anime_motion_core.py using its standalone (no-bpy) fallback.
"""

from __future__ import annotations

import math
import sys
from pathlib import Path
from typing import Dict, List, Optional

import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

import anime_motion_core as core  # noqa: E402
from anime_motion_core import (  # noqa: E402
    AngleTrack,
    FootPhase,
    Matrix,
    Quaternion,
    ScalarTrack,
    Vec3Track,
    Vector,
)


# ---------------------------------------------------------------------------
# Minimal Blender-compatible Armature Mock for Standalone FK/IK Tests
# ---------------------------------------------------------------------------

class MockEditBone:
    def __init__(
        self,
        name: str,
        head_local: Vector,
        parent: Optional["MockEditBone"] = None,
        matrix_local: Optional[Matrix] = None,
    ):
        self.name = name
        self.head_local = head_local.copy()
        self.parent = parent
        self.matrix_local = matrix_local.copy() if matrix_local is not None else Matrix([[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]])


class MockPoseBone:
    def __init__(self, name: str, data_bone: MockEditBone, parent: Optional["MockPoseBone"] = None):
        self.name = name
        self.bone = data_bone
        self.parent = parent
        self.rotation_mode = "QUATERNION"
        self.location = Vector((0.0, 0.0, 0.0))
        self.rotation_quaternion = Quaternion((1.0, 0.0, 0.0, 0.0))
        self.scale = Vector((1.0, 1.0, 1.0))
        self.head = data_bone.head_local.copy()
        self.matrix = Matrix([[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]])
        self.keyframes: Dict[str, List[tuple]] = {"location": [], "rotation_quaternion": []}

    def keyframe_insert(self, data_path: str, frame: int):
        if data_path == "location":
            self.keyframes["location"].append((frame, tuple(self.location)))
        elif data_path == "rotation_quaternion":
            self.keyframes["rotation_quaternion"].append((frame, tuple(self.rotation_quaternion)))


class BoneCollection(dict):
    """Mimics Blender bpy_prop_collection: iterates over values while supporting name lookup."""

    def __iter__(self):
        return iter(self.values())


class MockArmatureData:
    def __init__(self, bones: Dict[str, MockEditBone]):
        self.bones = BoneCollection(bones)


class MockArmature:
    def __init__(self):
        # Build leg + hips + finger hierarchy in Blender space (u2b: (-x_u, -z_u, y_u))
        # Rest leg bones point downward (-Z_blender) along their bone +Y axis.
        down_y_mat = core.build_bone_frame_from_yz(Vector((0.0, 0.0, -1.0)), Vector((0.0, -1.0, 0.0)))
        fwd_foot_mat = core.build_bone_frame_from_yz(Vector((0.0, -0.86, -0.50)), Vector((0.0, 0.50, -0.86)))

        b_hips = MockEditBone("J_Bip_C_Hips", Vector((0.0, 0.0, 0.944)))
        b_l_up = MockEditBone("J_Bip_L_UpperLeg", Vector((0.085, 0.0, 0.900)), parent=b_hips, matrix_local=down_y_mat)
        b_l_lo = MockEditBone("J_Bip_L_LowerLeg", Vector((0.085, 0.0, 0.520)), parent=b_l_up, matrix_local=down_y_mat)
        b_l_ft = MockEditBone("J_Bip_L_Foot", Vector((0.085, 0.0, 0.1363)), parent=b_l_lo, matrix_local=fwd_foot_mat)
        b_l_toe = MockEditBone("J_Bip_L_ToeBase", Vector((0.085, -0.09, 0.02)), parent=b_l_ft, matrix_local=fwd_foot_mat)

        b_r_up = MockEditBone("J_Bip_R_UpperLeg", Vector((-0.085, 0.0, 0.900)), parent=b_hips, matrix_local=down_y_mat)
        b_r_lo = MockEditBone("J_Bip_R_LowerLeg", Vector((-0.085, 0.0, 0.520)), parent=b_r_up, matrix_local=down_y_mat)
        b_r_ft = MockEditBone("J_Bip_R_Foot", Vector((-0.085, 0.0, 0.1363)), parent=b_r_lo, matrix_local=fwd_foot_mat)
        b_r_toe = MockEditBone("J_Bip_R_ToeBase", Vector((-0.085, -0.09, 0.02)), parent=b_r_ft, matrix_local=fwd_foot_mat)

        bones: Dict[str, MockEditBone] = {
            b.name: b
            for b in [b_hips, b_l_up, b_l_lo, b_l_ft, b_l_toe, b_r_up, b_r_lo, b_r_ft, b_r_toe]
        }

        # Add real VRM hand & thumb rest bone matrices (from shiba_miyuki.vrm) for thumb bend axis tests
        l_hand_mat = Matrix([[0.006, 1.0, -0.011], [-1.0, 0.006, -0.011], [-0.011, 0.011, 1.0]])
        r_hand_mat = Matrix([[0.006, -1.0, 0.011], [1.0, 0.006, -0.011], [0.011, 0.011, 1.0]])
        l_th_mat = Matrix([[-0.39, 0.907, 0.162], [-0.92, -0.392, -0.021], [0.045, -0.157, 0.987]])
        r_th_mat = Matrix([[-0.39, -0.906, -0.161], [0.92, -0.392, -0.022], [-0.044, -0.157, 0.987]])
        bones["J_Bip_L_Hand"] = MockEditBone("J_Bip_L_Hand", Vector((0.40, 0.0, 1.30)), matrix_local=l_hand_mat)
        bones["J_Bip_R_Hand"] = MockEditBone("J_Bip_R_Hand", Vector((-0.40, 0.0, 1.30)), matrix_local=r_hand_mat)

        for side in ("L", "R"):
            hand_eb = bones[f"J_Bip_{side}_Hand"]
            th_mat = l_th_mat if side == "L" else r_th_mat
            for fname in ("Thumb", "Index", "Middle", "Ring", "Little"):
                prev = hand_eb
                for seg in ("1", "2", "3"):
                    bn = f"J_Bip_{side}_{fname}{seg}"
                    ml = th_mat if fname == "Thumb" else (l_hand_mat if side == "L" else r_hand_mat)
                    eb = MockEditBone(bn, Vector((0.0, 0.0, 1.0)), parent=prev, matrix_local=ml)
                    bones[bn] = eb
                    prev = eb

        self._order = list(bones.keys())
        self.data = MockArmatureData(bones)
        pose_bones = BoneCollection()
        for bn in self._order:
            eb = bones[bn]
            p_pb = pose_bones[eb.parent.name] if eb.parent else None
            pose_bones[bn] = MockPoseBone(bn, eb, parent=p_pb)
        self.pose = type("PoseContainer", (), {"bones": pose_bones})()
        self.update_fk()

    def update_fk(self):
        for bn in self._order:
            pb = self.pose.bones[bn]
            eb = pb.bone
            if pb.parent is None:
                pb.head = eb.head_local + pb.location
                pb.matrix = eb.matrix_local @ pb.rotation_quaternion.to_matrix()
            else:
                p_pb = pb.parent
                p_eb = p_pb.bone
                rel_head_parent_local = p_eb.matrix_local.inverted() @ (eb.head_local - p_eb.head_local)
                pb.head = p_pb.head + (p_pb.matrix @ rel_head_parent_local) + (p_pb.matrix @ pb.location)
                rest_rel = p_eb.matrix_local.inverted() @ eb.matrix_local
                pb.matrix = p_pb.matrix @ rest_rel @ pb.rotation_quaternion.to_matrix()


# ---------------------------------------------------------------------------
# Tests (1A.2)
# ---------------------------------------------------------------------------

def test_tracks_pass_through_every_key():
    s_keys = [
        (0.0, -0.35, "ease_out_cubic"),
        (1.25, 1.00, "quintic"),
        (2.80, -0.75, "overshoot"),
        (4.00, 0.25, "snappy_hit"),
    ]
    st = ScalarTrack(s_keys, loop=False, duration=4.0)
    for kt, kv, _ in s_keys:
        assert abs(st.evaluate(kt) - kv) < 1e-9

    v_keys = [
        (0.0, (-0.12, 0.75, 0.24), "quintic", (0.0, 0.04, 0.0)),
        (1.1, (0.28, 1.24, 0.18), "overshoot"),
        (2.5, (0.14, 0.92, 0.26), "ease_out_cubic", (0.02, 0.03, 0.0)),
        (3.8, (-0.12, 0.75, 0.24), "quintic"),
    ]
    vt = Vec3Track(v_keys, loop=False, duration=3.8)
    for item in v_keys:
        got = vt.evaluate(item[0])
        exp = Vector(item[1])
        assert (got - exp).length < 1e-9

    at = AngleTrack([(0.0, 0.0, "quintic"), (1.5, 180.0, "quintic"), (3.0, 360.0, "quintic")], loop=True, duration=3.0, wrap_turn_deg=360.0)
    assert abs(at.evaluate(0.0) - 0.0) < 1e-9
    assert abs(at.evaluate(1.5) - 180.0) < 1e-9
    assert abs(at.evaluate(3.0) - 360.0) < 1e-9


def test_angle_track_multi_turn_wrap():
    at = AngleTrack(
        [
            (0.00, 0.0, "quintic"),
            (3.72, 0.0, "quintic"),
            (4.08, -12.0, "quintic"),
            (6.95, 365.0, "quintic"),
            (7.40, 360.0, "quintic"),
            (16.00, 360.0, "quintic"),
        ],
        loop=True,
        duration=16.0,
        wrap_turn_deg=360.0,
    )
    # No backward unwind after spin finishes, and continuous across 16.0s boundary
    for t in [6.95, 7.2, 7.4, 10.0, 15.9, 15.999]:
        assert 359.0 <= at.evaluate(t) <= 366.0
    v_before = at.evaluate(15.99)
    v_after = at.evaluate(16.01)
    assert abs((v_after - v_before)) < 1.0
    assert abs(at.evaluate(16.0 + 5.45) - (at.evaluate(5.45) + 360.0)) < 1e-7
    assert abs(at.evaluate(-0.01) - (at.evaluate(15.99) - 360.0)) < 1e-7


def test_quaternion_hemisphere_continuity():
    arm = MockArmature()
    prev_quats: Dict[str, Quaternion] = {}
    bones = ["J_Bip_C_Hips", "J_Bip_L_UpperLeg"]

    # Sweep yaw continuously across 360 deg using negated double-cover representation
    for frame in range(1, 30):
        ang = (frame / 29.0) * 2.0 * math.pi
        q = Quaternion((0.0, 0.0, 1.0), ang)
        if frame % 2 == 0:
            q = -q  # force opposite hemisphere sign flips
        arm.pose.bones["J_Bip_C_Hips"].rotation_quaternion = q
        core.keyframe_pose_with_continuity(arm, bones, frame, prev_quats)

    kfs = arm.pose.bones["J_Bip_C_Hips"].keyframes["rotation_quaternion"]
    assert len(kfs) == 29
    for i in range(1, len(kfs)):
        q_prev = Quaternion(kfs[i - 1][1])
        q_curr = Quaternion(kfs[i][1])
        assert q_prev.dot(q_curr) >= 0.0


def test_solve_leg_ik_world_within_1mm():
    arm = MockArmature()
    rest_y = 0.1363
    targets = [
        Vector((-0.110, rest_y, 0.000)),
        Vector((-0.145, rest_y + 0.045, 0.060)),
        Vector((-0.075, rest_y + 0.080, 0.110)),
    ]
    for tgt in targets:
        core.reset_pose(arm)
        # Lower hips slightly (-0.02m Y_u) so straight-down rest_ankle_y targets are strictly reachable
        core.set_hips_offset_unity(arm, Vector((0.0, -0.020, 0.0)))
        arm.update_fk()
        core.solve_leg_ik_world(
            arm,
            is_right=False,
            ankle_target_u=tgt,
            foot_forward_u=Vector((0.0, 0.0, 1.0)),
            knee_pole_u=Vector((tgt.x, 0.52, tgt.z + 0.44)),
            rest_ankle_y=rest_y,
            toe_pitch_deg=10.0,
        )
        # Foot bone head is updated by FK in arm.pose.bones["J_Bip_L_Foot"].head
        ankle_b = arm.pose.bones["J_Bip_L_Foot"].head
        ankle_u = core.b2u_pos(ankle_b)
        err_m = (ankle_u - tgt).length
        assert err_m < 0.001, f"Leg IK error {err_m*1000:.3f}mm >= 1.0mm for target {tgt}"


def test_stance_foot_lock_within_1mm():
    phases = [
        FootPhase(0.0, 1.5, "stance", (-0.135, 0.012), (-0.135, 0.012), -10.0, -10.0),
        FootPhase(1.5, 2.5, "swing", (-0.135, 0.012), (-0.085, 0.055), -10.0, -6.0, lift_height=0.055),
        FootPhase(2.5, 4.0, "stance", (-0.085, 0.055), (-0.085, 0.055), -6.0, -6.0),
    ]
    rest_y = 0.1363
    stance_positions = []
    for k in range(46):
        t = k / 30.0  # [0.0 .. 1.5s] stance
        pos, _yaw, _toe, is_stance = core.solve_grounded_footstep(phases, t, 4.0, rest_y, is_loop=True)
        assert is_stance
        assert pos.y >= rest_y - 1e-9
        stance_positions.append(pos)
    for p in stance_positions:
        assert math.hypot(p.x - (-0.135), p.z - 0.012) < 0.001


def test_finger_preset_determinism():
    arm_a = MockArmature()
    arm_b = MockArmature()
    for preset in core.FINGER_PRESETS:
        core.set_cascading_finger_curls(arm_a, is_right=True, preset=preset, ripple_phase=1.25, ripple_amp=0.04)
        core.set_cascading_finger_curls(arm_b, is_right=True, preset=preset, ripple_phase=1.25, ripple_amp=0.04)
        for bn, pb_a in arm_a.pose.bones.items():
            if "Thumb" in bn or "Index" in bn or "Middle" in bn or "Ring" in bn or "Little" in bn:
                qa = pb_a.rotation_quaternion
                qb = arm_b.pose.bones[bn].rotation_quaternion
                assert qa.rotation_difference(qb).angle < 1e-12


def test_clip_specs_load_and_beat_resolution():
    for clip_name in [
        "Seated_Idle_Breathe",
        "Seated_Typing_CAD",
        "Seated_Sip_Tea",
        "Seated_Overhead_Stretch_Yawn",
        "StandUp_Wave_And_Sit",
        "Seated_Chat_Listen",
        "Desk_HeadRest_ASMR_Loop",
        "Dance_Cozy_Pop_Groove",
        "Dance_Crystal_Idol_Step",
        "Dance_Mellow_Sway",
    ]:
        spec = core.load_clip_spec(clip_name)
        assert spec["name"] == clip_name
        assert spec["duration"] > 0.0
        assert len(spec["tracks"]) >= 2

    assert abs(core.resolve_time({"beat": 4}, bpm=120.0) - 2.0) < 1e-9
    sway = core.load_clip_spec("Dance_Mellow_Sway")
    assert abs(sway["duration"] - 8.0) < 1e-9
    assert abs(sway["showcase_t"] - 1.5) < 1e-9


def test_auto_pchip_c1_continuity_and_monotonicity():
    keys = [
        (0.0, -0.35),
        (1.25, 1.00),
        (1.65, 0.88),
        (3.05, -0.85),
        (4.35, 0.72),
        (6.00, -0.35),
    ]
    st = ScalarTrack(keys, loop=True, duration=6.0)
    # Interior keys: |velocity jump| < 1e-6
    for kt, kv in keys[1:-1]:
        assert abs(st.evaluate(kt) - kv) < 1e-9
        v_left = st.derivative(kt - 1e-9)
        v_right = st.derivative(kt + 1e-9)
        assert abs(v_right - v_left) < 1e-6, f"C1 jump at t={kt}: {v_left} vs {v_right}"

    # Loop seam C1 continuity
    assert abs(st.evaluate(0.0) - st.evaluate(6.0)) < 1e-9
    v_end = st.derivative(6.0 - 1e-9)
    v_start = st.derivative(0.0 + 1e-9)
    assert abs(v_start - v_end) < 1e-6, f"Loop seam C1 jump: {v_end} vs {v_start}"

    # Monotonicity on strictly increasing Vec3Track segment without overshoot
    vt = Vec3Track([
        (0.0, (0.0, 0.0, 0.0)),
        (1.0, (0.2, 0.5, -0.1)),
        (2.0, (0.8, 1.0, -0.4)),
        (3.0, (1.0, 1.2, -0.5)),
    ], loop=False, duration=3.0)
    for k in range(301):
        t = k / 100.0
        p = vt.evaluate(t)
        assert -1e-9 <= p.x <= 1.0 + 1e-9
        assert -1e-9 <= p.y <= 1.2 + 1e-9
        assert -0.5 - 1e-9 <= p.z <= 1e-9
    for kt in (1.0, 2.0):
        vl = vt.velocity(kt - 1e-9)
        vr = vt.velocity(kt + 1e-9)
        assert (vr - vl).length < 1e-6


def test_tcb_hold_hit_and_angle_wrap_c1():
    # TCB with C=0, B=0 is C1 continuous
    tcb_track = ScalarTrack([
        (0.0, 0.0, "hold"),
        (1.0, 1.0, "tcb", (-0.3, 0.0, 0.0)),
        (2.0, 0.2, "auto"),
        (3.0, 0.0, "hold"),
    ], loop=False, duration=3.0)
    assert abs(tcb_track.derivative(1.0 - 1e-9) - tcb_track.derivative(1.0 + 1e-9)) < 1e-6
    assert abs(tcb_track.derivative(2.0 - 1e-9) - tcb_track.derivative(2.0 + 1e-9)) < 1e-6
    assert abs(tcb_track.derivative(1e-9)) < 1e-6
    assert abs(tcb_track.derivative(3.0 - 1e-9)) < 1e-6

    # Hit curve: fast-in, decelerating out
    hit_track = ScalarTrack([(0.0, 0.0, "hit"), (1.0, 1.0, "hold")], loop=False, duration=1.0)
    assert hit_track.derivative(0.01) > 2.5
    assert abs(hit_track.derivative(1.0 - 1e-7)) < 1e-5

    # AngleTrack loop seam C1 with wrap_turn_deg=360
    ang = AngleTrack([
        (0.0, 0.0, "auto"),
        (1.0, 120.0, "auto"),
        (2.0, 240.0, "auto"),
        (3.0, 360.0, "auto"),
    ], loop=True, duration=3.0, wrap_turn_deg=360.0)
    assert abs(ang.angular_velocity(3.0 - 1e-8) - ang.angular_velocity(0.0 + 1e-8)) < 1e-6
    assert abs(ang.angular_velocity(1.0) - 120.0) < 1e-6


def test_hand_pose_slerp_no_flip():
    # Nearly opposite normals that previously collapsed under normalized-lerp
    for i in range(21):
        w = i / 20.0
        p, f = core.eval_hand_pose("stretch_l_rest", "stretch_l_up", w)
        assert abs(p.length - 1.0) < 1e-5
        assert abs(f.length - 1.0) < 1e-5
        assert abs(p.dot(f)) < 1e-5


def test_soft_ik_smooth_near_extension():
    l1, l2 = 0.25, 0.25
    L = l1 + l2
    s = 0.03 * L
    d_start = L - s
    d0 = core._soft_ik_distance(d_start - 1e-6, l1, l2, 0.02)
    d1 = core._soft_ik_distance(d_start + 1e-6, l1, l2, 0.02)
    assert abs(d1 - d0) < 1e-5
    # Strictly below L even for overstretched targets
    d_far = core._soft_ik_distance(L + 0.5, l1, l2, 0.02)
    assert d_far < L


def test_thumb_bend_axis_uses_vrm_rest_matrix():
    arm = MockArmature()
    core.set_finger_curls_raw(arm, is_right=False, thumb_curl=0.6, index_curl=0.2, middle_curl=0.2, ring_curl=0.2, little_curl=0.2)
    q_th2 = arm.pose.bones["J_Bip_L_Thumb2"].rotation_quaternion
    # Because Thumb2 has its own rotated rest orientation, its bend axis is NOT pure local (-1, 0, 0)
    assert abs(q_th2.z) > 0.05


def test_sip_tea_gentle_lift_and_saucer_touchdown():
    spec = core.load_clip_spec("Seated_Sip_Tea")
    rw = spec["tracks"]["r_wrist"]
    # Last frame before saucer contact (t = 3.74 - 1/30) must have speed < 0.05 m/s
    v_touch = rw.velocity(3.74 - 1.0 / 30.0).length
    assert v_touch < 0.05, f"SipTea saucer touchdown speed too high: {v_touch:.4f} m/s"
    # First frame after lift start (t = 1.04 + 1/30) must have speed < 0.05 m/s
    v_lift = rw.velocity(1.04 + 1.0 / 30.0).length
    assert v_lift < 0.05, f"SipTea lift start speed too high: {v_lift:.4f} m/s"
    # Protected contract timestamps: grab t=0.99s, sip t=2.25s, release t=3.78s, return t=4.45s
    grip = rw.evaluate(0.99)
    rel = rw.evaluate(3.78)
    ret = rw.evaluate(4.45)
    assert (grip - rel).length < 1e-5
    assert (ret - Vector((0.136, 0.751, 0.258))).length < 0.001
    assert rw.evaluate(2.25).y - 0.751 > 0.15


def test_hit_to_auto_and_seam_hold_c1():
    # hit -> auto -> hold preserves C1 at the interior auto key
    ht = ScalarTrack([(0.0, 0.0, "hit"), (1.0, 0.8, "auto"), (2.0, 1.0, "hold")], loop=False, duration=2.0)
    assert abs(ht.derivative(1.0 - 1e-8) - ht.derivative(1.0 + 1e-8)) < 1e-6
    assert abs(ht.derivative(2.0 - 1e-8)) < 1e-5

    # If one seam key is hold and the other auto, seam velocity is 0 on both sides (C1)
    sh = ScalarTrack([(0.0, 0.0, "hold"), (1.0, 1.0, "auto"), (2.0, 0.0, "auto")], loop=True, duration=2.0)
    assert abs(sh.derivative(0.0 + 1e-8)) < 1e-6
    assert abs(sh.derivative(2.0 - 1e-8)) < 1e-6


def test_footstep_swing_bell_c1_takeoff_and_landing():
    phases = [
        FootPhase(0.0, 1.0, "stance", (0.10, 0.0), (0.10, 0.0)),
        FootPhase(1.0, 2.0, "swing", (0.10, 0.0), (0.16, 0.05), lift_height=0.12, toe_pitch_peak=20.0),
    ]
    rest_y = 0.1363
    p0, _, _, _ = core.solve_grounded_footstep(phases, 1.0, 2.0, rest_y, is_loop=True)
    p1, _, _, _ = core.solve_grounded_footstep(phases, 1.0 + 1.0 / 30.0, 2.0, rest_y, is_loop=True)
    # First frame of swing lifts smoothly (< 2mm on frame 1 instead of 12mm impulse)
    assert (p1.y - p0.y) < 0.0025


def test_secondary_motion_spring_stability_clamp_contact_and_seam():
    fps = 30.0
    duration = 4.0
    n = round(duration * fps) + 1
    frames = []
    for k in range(n):
        t = 0.0 if k == n - 1 else k * duration / (n - 1)
        ang = math.radians(28.0) * math.sin(2.0 * math.pi * 1.5 * t)
        frames.append({
            "J_Bip_C_Head": Quaternion(Vector((0.0, 1.0, 0.0)), ang),
            "J_Bip_R_Hand": Quaternion(Vector((1.0, 0.0, 0.0)), ang * 1.2),
        })

    # Contact mask locks R_Hand cleanly in middle while allowing deflection outside contact
    mask = core.build_contact_mask(n, duration, {"J_Bip_R_Hand": [(1.0, 2.5)]}, blend_sec=0.1, is_loop=True)
    out_loop = core.apply_secondary_motion(
        frames,
        params={
            "J_Bip_C_Head": (2.0, 0.55, 0.55, 7.0),
            "J_Bip_R_Hand": (3.5, 0.50, 0.60, 10.0),
        },
        contact_mask=mask,
        loop=True,
        fps=fps,
    )
    assert len(out_loop) == n
    for bn, max_deg in (("J_Bip_C_Head", 7.0), ("J_Bip_R_Hand", 10.0)):
        seam_deg = math.degrees(out_loop[0][bn].rotation_difference(out_loop[-1][bn]).angle)
        assert seam_deg < 0.01, f"Loop seam discontinuity for {bn}: {seam_deg:.5f} deg"
        for k, fr in enumerate(out_loop):
            q = fr[bn]
            assert all(math.isfinite(v) for v in (q.w, q.x, q.y, q.z))
            deflect_deg = math.degrees(frames[k][bn].rotation_difference(q).angle)
            assert deflect_deg <= max_deg + 1e-3

    # During full contact [1.2s..2.3s] R_Hand deflection must be zero
    for k in range(int(1.2 * fps), int(2.3 * fps) + 1):
        d_hand = math.degrees(frames[k]["J_Bip_R_Hand"].rotation_difference(out_loop[k]["J_Bip_R_Hand"]).angle)
        assert d_hand < 1e-4

    # Extreme high-frequency underdamped test remains finite (no NaN/explosion)
    out_stiff = core.apply_secondary_motion(
        frames,
        params={"J_Bip_C_Head": (25.0, 0.15, 0.9, 6.0)},
        loop=False,
        fps=fps,
    )
    for fr in out_stiff:
        q = fr["J_Bip_C_Head"]
        assert all(math.isfinite(v) for v in (q.w, q.x, q.y, q.z))


def test_loop_periodic_micro_noise_and_asmr_disable():
    dur = 6.0
    for bn, amp in (("J_Bip_C_Spine", 0.25), ("J_Bip_C_Neck", 0.15), ("J_Bip_C_Head", 0.08)):
        e0 = core.eval_micro_noise_euler_deg("Seated_Idle_Breathe", 0.0, dur, bn)
        e1 = core.eval_micro_noise_euler_deg("Seated_Idle_Breathe", dur, dur, bn)
        for a0, a1 in zip(e0, e1):
            assert abs(a0 - a1) < 1e-9
            assert abs(a0) <= amp + 1e-6

    # Deterministic across repeated calls, disabled for Desk_HeadRest_ASMR_Loop
    assert core.eval_micro_noise_euler_deg("Seated_Chat_Listen", 1.25, 5.0, "J_Bip_C_Head") == \
           core.eval_micro_noise_euler_deg("Seated_Chat_Listen", 1.25, 5.0, "J_Bip_C_Head")
    assert core.eval_micro_noise_euler_deg("Desk_HeadRest_ASMR_Loop", 1.25, 6.0, "J_Bip_C_Head") == (0.0, 0.0, 0.0)


def test_asymmetric_beat_bounce_and_dance_beat_specs():
    # Lowest point on beat (0.0), peak recovery at 0.70, snappy down-hit in final 30%
    assert abs(core.eval_beat_bounce(0.0, 0.5, 0.30)) < 1e-6
    assert abs(core.eval_beat_bounce(0.5, 0.5, 0.30)) < 1e-6
    assert abs(core.eval_beat_bounce(0.35, 0.5, 0.30) - 1.0) < 1e-6
    assert core.eval_beat_bounce(0.425, 0.5, 0.30) < core.eval_beat_bounce(0.35, 0.5, 0.30)

    import json
    from pathlib import Path
    for dname in ("Dance_Cozy_Pop_Groove", "Dance_Crystal_Idol_Step", "Dance_Mellow_Sway"):
        raw = json.loads(Path(f"scripts/clip_specs/{dname}.json").read_text(encoding="utf-8"))
        assert isinstance(raw["duration"], dict) and "beat" in raw["duration"]
        assert isinstance(raw["showcase_t"], dict) and "beat" in raw["showcase_t"]
        for tname, tdef in raw["tracks"].items():
            for k in tdef["keys"]:
                assert isinstance(k["t"], dict) and "beat" in k["t"], f"{dname}.{tname} key not beat dict: {k['t']}"
                if k.get("mode") in ("hold", "hit"):
                    b = float(k["t"]["beat"])
                    assert abs(b * 4.0 - round(b * 4.0)) < 1e-6, f"{dname}.{tname} hold/hit not 1/4 beat: {b}"
        for side, plist in raw["foot_phases"].items():
            for ph in plist:
                assert isinstance(ph["t0"], dict) and "beat" in ph["t0"]
                assert isinstance(ph["t1"], dict) and "beat" in ph["t1"]


def test_typing_keystroke_schedule_burst_rate_and_loop():
    dur = 4.0
    sched = core.build_typing_keystroke_schedule(duration=dur, seed="Seated_Typing_CAD")
    # Check deterministic burst speed (>= 5 keystrokes/s per hand across BOTH active bursts)
    for b_start, b_end in ((0.08, 1.00), (1.80, 3.38)):
        for hand in ("L", "R"):
            burst = [ev for ev in sched if ev["hand"] == hand and b_start <= ev["t"] <= b_end]
            rate = len(burst) / (b_end - b_start)
            assert rate >= 5.0, f"Typing hand {hand} burst [{b_start},{b_end}] rate too slow: {rate:.2f}/s"

    # Loop seam exactness + hit windows generated per striking finger bone
    c0 = core.eval_typing_keystrokes(sched, 0.0, dur, "L")
    c1 = core.eval_typing_keystrokes(sched, dur, dur, "L")
    for fg in c0:
        assert abs(c0[fg] - c1[fg]) < 1e-9
    wins = core.get_typing_hit_windows(duration=dur, seed="Seated_Typing_CAD")
    assert "J_Bip_L_Index3" in wins and "J_Bip_R_Index3" in wins



