"""
Round 2 (#2 / U5) — Live 30-Finger & ARKit-52 Webcam Mocap Mirror 2.0 + Offline 2-Person Duet tests.
Verifies golden vectors, 47-bone + 52-ARKit live streaming, sagittal mirror symmetry,
UDP packet size <= 16 KB, causal stance-foot lock, DualPersonTracker cross-track exclusion,
shared-floor >=0.55m anti-collision duet solving, and VRMC_vrm_animation 1.0 custom ARKit-52 injection.
"""

from __future__ import annotations

import json
import math
import socket
import struct
import sys
from pathlib import Path

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "u5_mocap_mirror_vectors.json"
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

import clean_and_solve_motion as solver  # noqa: E402
import extract_video_pose3d as extractor  # noqa: E402
import video_to_vrma as orchestrator  # noqa: E402
import vrma_inject_expressions as injector  # noqa: E402
import webcam_pose_streamer as streamer  # noqa: E402


def _load_golden() -> dict:
    assert GOLDEN_PATH.is_file(), f"Missing U5 golden vector file: {GOLDEN_PATH}"
    return json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))


def _make_minimal_vrma_glb(path: Path) -> None:
    gltf = {
        "asset": {"version": "2.0"},
        "scene": 0,
        "scenes": [{"nodes": [0]}],
        "nodes": [{"name": "Hips"}],
        "buffers": [{"byteLength": 0}],
        "bufferViews": [],
        "accessors": [],
        "animations": [{"channels": [], "samplers": []}],
        "extensions": {
            "VRMC_vrm_animation": {
                "specVersion": "1.0",
                "humanoid": {"humanBones": {"hips": {"node": 0}}},
            }
        },
    }
    json_bytes = bytearray(json.dumps(gltf, separators=(",", ":")).encode("utf-8"))
    while len(json_bytes) % 4:
        json_bytes.extend(b" ")
    total_len = 12 + 8 + len(json_bytes) + 8
    header = struct.pack("<III", 0x46546C67, 2, total_len)
    json_hdr = struct.pack("<II", len(json_bytes), 0x4E4F534A)
    bin_hdr = struct.pack("<II", 0, 0x004E4942)
    path.write_bytes(header + json_hdr + bytes(json_bytes) + bin_hdr)


def test_u5_golden_vectors_match_python_constants():
    golden = _load_golden()
    expected_bones = tuple(golden["bodyBones17"]) + tuple(golden["fingerBones30"])
    assert len(expected_bones) == 47
    assert streamer.STREAMER_BONES == expected_bones
    assert len(streamer.BODY_BONES_17) == 17
    assert len(streamer.FINGER_BONES_30) == 30
    assert list(solver.CANONICAL_ARKIT52_NAMES) == golden["canonicalArkit52"]
    assert len(solver.CANONICAL_ARKIT52_NAMES) == 52
    assert [list(p) for p in solver.ARKIT52_MIRROR_PAIRS] == golden["arkit52MirrorPairs"]


def test_u5_live_47_bone_and_52_arkit_udp_packet_compact_and_valid():
    golden = _load_golden()
    max_udp = int(golden["udpMaxPacketBytes"])
    target_compact = int(golden["udpTargetCompactBytes"])

    recv_sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    recv_sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 256 * 1024)
    recv_sock.bind(("127.0.0.1", 0))
    recv_sock.settimeout(2.0)
    port = recv_sock.getsockname()[1]

    try:
        summary = streamer.run_streamer(
            source="synthetic",
            udp_host="127.0.0.1",
            udp_port=port,
            mirror=False,
            fps=30.0,
            max_frames=16,
            sleep_realtime=False,
            session_token="u5testtoken0123456789abcdef",
        )
        assert summary["frames_sent"] == 16
        raw_sizes = []
        packets = []
        for _ in range(16):
            data, _ = recv_sock.recvfrom(32768)
            raw_sizes.append(len(data))
            packets.append(json.loads(data.decode("utf-8")))
    finally:
        recv_sock.close()

    assert max(raw_sizes) <= max_udp, f"UDP packet exceeded 16 KB ceiling: {max(raw_sizes)}"
    assert max(raw_sizes) <= target_compact, f"UDP packet exceeded 8 KB compact target: {max(raw_sizes)}"

    for pkt in packets:
        assert pkt["schemaVersion"] == 2
        assert pkt["sessionToken"] == "u5testtoken0123456789abcdef"
        assert len(pkt["bones"]) == 47
        assert set(pkt["bones"].keys()) == set(streamer.STREAMER_BONES)
        assert set(pkt["expressions"].keys()) == {"blinkLeft", "blinkRight", "aa", "oh"}
        assert len(pkt["arkit52"]) == 52
        assert set(pkt["arkit52"].keys()) == set(solver.CANONICAL_ARKIT52_NAMES)
        assert "stanceFeet" in pkt and isinstance(pkt["stanceFeet"]["left"], bool)
        for v in pkt["arkit52"].values():
            assert math.isfinite(float(v)) and 0.0 <= float(v) <= 1.0


def test_u5_30_finger_and_arkit52_sagittal_mirror_symmetry():
    golden = _load_golden()
    ret_unmir = streamer.LivePoseRetargeter(mirror=False)
    ret_mir = streamer.LivePoseRetargeter(mirror=True)

    for i in range(10):
        k3, k2, sc, _ = streamer.generate_synthetic_rtmw3d_frame(
            i, fps=30.0, left_hand_pose="open", right_hand_pose="finger_heart"
        )
        # Inject strong asymmetric right-eye blink and left-corner smile on frame 6
        if i == 6:
            for k in (1, 2, 4, 5):
                idx = streamer.COCO_FACE_START + 36 + k
                k2[idx, 1] = k2[streamer.COCO_FACE_START + 36, 1]
            # Lift subject's LEFT mouth corner (54 -> face idx 54)
            k2[streamer.COCO_FACE_START + 54, 1] -= 5.0

        q_orig, _hips_o, _e_o, ark_orig, _st_o = ret_unmir.process_frame_u5(k3, k2, sc, i / 30.0)
        q_mir, _hips_m, _e_m, ark_mir, _st_m = ret_mir.process_frame_u5(k3, k2, sc, i / 30.0)

        # Verify all 15 L<->R finger bone pairs obey exact sagittal quaternion reflection (x, -y, -z, w)
        for l_bone, r_bone in golden["fingerSagittalMirrorPairs15"]:
            ql_expected = np.array([q_orig[r_bone][0], -q_orig[r_bone][1], -q_orig[r_bone][2], q_orig[r_bone][3]])
            qr_expected = np.array([q_orig[l_bone][0], -q_orig[l_bone][1], -q_orig[l_bone][2], q_orig[l_bone][3]])
            assert abs(float(np.dot(q_mir[l_bone], ql_expected))) > 0.998, f"Finger mirror mismatch on {l_bone}"
            assert abs(float(np.dot(q_mir[r_bone], qr_expected))) > 0.998, f"Finger mirror mismatch on {r_bone}"

        # Verify all 20 L<->R ARKit-52 mirror pairs swap cleanly
        for l_key, r_key in golden["arkit52MirrorPairs"]:
            assert ark_mir[l_key] == pytest.approx(ark_orig[r_key], abs=1e-4), f"ARKit mirror mismatch {l_key}<->{r_key}"
            assert ark_mir[r_key] == pytest.approx(ark_orig[l_key], abs=1e-4), f"ARKit mirror mismatch {r_key}<->{l_key}"

    # Verify right hand finger_heart curls ring/little far more than left open hand
    ring_ang_r = 2.0 * math.acos(min(1.0, abs(float(q_orig["RightRingIntermediate"][3]))))
    ring_ang_l = 2.0 * math.acos(min(1.0, abs(float(q_orig["LeftRingIntermediate"][3]))))
    assert ring_ang_r > ring_ang_l + 0.35


def test_u5_causal_stance_foot_lock_and_low_confidence_hand_decay():
    ret = streamer.LivePoseRetargeter(mirror=False)
    k3, k2, sc, _ = streamer.generate_synthetic_rtmw3d_frame(0, fps=30.0, left_hand_pose="fist", right_hand_pose="peace")
    # High confidence fist vs zero confidence occluded hand
    q_vis, _, _, _, stance = ret.process_frame_u5(k3, k2, sc, 0.0)
    assert stance["left"] is True and stance["right"] is True

    ret_occ = streamer.LivePoseRetargeter(mirror=False)
    sc_occ = sc.copy()
    sc_occ[streamer.COCO_L_HAND_START : streamer.COCO_L_HAND_START + 21] = 0.0
    q_occ, _, _, _, _ = ret_occ.process_frame_u5(k3, k2, sc_occ, 0.0)
    # Zero-confidence occluded fist decays to relaxed curl (smaller bend angle than tight fist)
    ang_fist = 2.0 * math.acos(min(1.0, abs(float(q_vis["LeftIndexIntermediate"][3]))))
    ang_relaxed = 2.0 * math.acos(min(1.0, abs(float(q_occ["LeftIndexIntermediate"][3]))))
    assert ang_fist > ang_relaxed + 0.35


def test_u5_dual_person_tracker_prevents_id_collapse_on_crossing():
    tracker = extractor.DualPersonTracker(frame_w=1280, frame_h=720, exclusion_iou=0.35)

    # Frame 0: Dancer A on left, Dancer B on right
    bb_a0, st_a0, bb_b0, st_b0 = tracker.update([
        [900.0, 120.0, 1080.0, 660.0],
        [180.0, 120.0, 360.0, 660.0],
    ])
    assert st_a0 == "initialized" and st_b0 == "initialized"
    # Stage-left dancer is always A, stage-right is B
    assert bb_a0[0] < bb_b0[0]

    # Frames 1..5: Dancers move inward and partially overlap, never collapsing to same box
    for step in range(1, 6):
        ax1 = 180.0 + step * 35.0
        bx1 = 900.0 - step * 35.0
        bb_a, st_a, bb_b, st_b = tracker.update([
            [ax1, 120.0, ax1 + 180.0, 660.0],
            [bx1, 120.0, bx1 + 180.0, 660.0],
        ])
        assert st_a == "matched" and st_b == "matched"
        assert extractor._bbox_iou(bb_a, bb_b) < 0.35

    # Single-person frame (Dancer B briefly occluded): Track B must NOT snap onto Dancer A's box
    bb_a_only, st_a_only, bb_b_stale, st_b_stale = tracker.update([
        [360.0, 120.0, 540.0, 660.0],
    ])
    assert st_a_only == "matched"
    assert st_b_stale == "lost_stale"
    assert extractor._bbox_iou(bb_a_only, bb_b_stale) < 0.35


def test_u5_duet_solver_enforces_shared_floor_and_055m_anti_collision(tmp_path: Path):
    raw_a = tmp_path / "duet_dancerA_raw_pose.npz"
    raw_b = tmp_path / "duet_dancerB_raw_pose.npz"
    solved_a = tmp_path / "duet_dancerA_solved.npz"
    solved_b = tmp_path / "duet_dancerB_solved.npz"

    n_frames = 24
    k3_a, k2_a, sc_a, bb_a = [], [], [], []
    k3_b, k2_b, sc_b, bb_b = [], [], [], []
    ts = np.arange(n_frames, dtype=np.float64) / 30.0

    for i in range(n_frames):
        # Deliberately converge Dancer A & B horizontally near frame 12 to test anti-collision push-apart
        ka3, ka2, sca, bba = streamer.generate_synthetic_rtmw3d_frame(i, fps=30.0)
        kb3, kb2, scb, bbb = streamer.generate_synthetic_rtmw3d_frame(i, fps=30.0)
        shift_px = 120.0 * math.sin(math.pi * i / float(n_frames - 1))
        ka2_s = ka2.copy()
        kb2_s = kb2.copy()
        ka2_s[:, 0] -= shift_px
        kb2_s[:, 0] += shift_px
        k3_a.append(ka3)
        k2_a.append(ka2_s)
        sc_a.append(sca)
        bb_a.append(bba)
        k3_b.append(kb3)
        k2_b.append(kb2_s)
        sc_b.append(scb)
        bb_b.append(bbb)

    for out_p, k3l, k2l, scl, bbl in ((raw_a, k3_a, k2_a, sc_a, bb_a), (raw_b, k3_b, k2_b, sc_b, bb_b)):
        np.savez_compressed(
            out_p,
            keypoints_3d=np.stack(k3l, axis=0),
            keypoints_2d=np.stack(k2l, axis=0),
            scores=np.stack(scl, axis=0),
            bboxes=np.stack(bbl, axis=0),
            detected_mask=np.ones((n_frames,), dtype=bool),
            timestamps=ts,
            fps=np.float64(30.0),
            native_fps=np.float64(30.0),
        )

    duet_res = solver.solve_duet_motion(
        input_a_npz=raw_a,
        input_b_npz=raw_b,
        output_a_npz=solved_a,
        output_b_npz=solved_b,
        min_separation_m=0.55,
        backend="rtmw3d",
        smooth="dance",
    )
    sep = duet_res["duet_separation"]
    assert sep["min_final_separation_m"] >= 0.549

    with np.load(solved_a, allow_pickle=False) as da, np.load(solved_b, allow_pickle=False) as db:
        assert da["expr_arkit52"].shape == (n_frames, 52)
        assert db["expr_arkit52"].shape == (n_frames, 52)
        assert list(da["expr_arkit52_names"]) == list(solver.CANONICAL_ARKIT52_NAMES)
        assert float(np.min(da["l_ankle_u"][:, 1])) >= solver.REST_ANKLE_Y - 1e-4
        assert float(np.min(db["l_ankle_u"][:, 1])) >= solver.REST_ANKLE_Y - 1e-4
        dists = np.hypot(
            db["hips_offset_u"][:, 0] - da["hips_offset_u"][:, 0],
            db["hips_offset_u"][:, 2] - da["hips_offset_u"][:, 2],
        )
        assert float(np.min(dists)) >= 0.549


def test_u5_vrma_inject_custom_arkit52_and_duet_manifest(tmp_path: Path):
    glb_path = tmp_path / "test_clip.vrma"
    _make_minimal_vrma_glb(glb_path)

    res = injector.inject_vrma_expressions(
        glb_path,
        expressions={"blinkLeft": [0.0, 0.9, 0.0], "aa": [0.1, 0.7, 0.2]},
        fps=30.0,
        custom_expressions={"jawOpen": [0.1, 0.8, 0.1], "mouthSmileLeft": [0.2, 0.6, 0.4]},
    )
    assert set(res["preset_keys"]) == {"aa", "blinkLeft"}
    assert set(res["custom_keys"]) == {"jawOpen", "mouthSmileLeft"}

    raw = glb_path.read_bytes()
    json_len = struct.unpack_from("<I", raw, 12)[0]
    gltf = json.loads(raw[20 : 20 + json_len].decode("utf-8").rstrip("\x00 "))
    ext_expr = gltf["extensions"]["VRMC_vrm_animation"]["expressions"]
    assert "jawOpen" in ext_expr["custom"] and "node" in ext_expr["custom"]["jawOpen"]
    assert "mouthSmileLeft" in ext_expr["custom"]

    vrma_a = tmp_path / "song_dancerA.vrma"
    vrma_b = tmp_path / "song_dancerB.vrma"
    vrma_a.write_bytes(raw)
    vrma_b.write_bytes(raw)
    manifest = orchestrator.build_duet_manifest("song", vrma_a, vrma_b, min_separation_m=0.55, detected_bpm=128.0)
    assert manifest["formation"] == "Duo"
    assert manifest["bpm"] == 128.0
    assert len(manifest["dancers"]) == 2
    assert manifest["dancers"][0]["role"] == "dancerA"
    assert manifest["dancers"][1]["role"] == "dancerB"
    assert manifest["dancers"][0]["stageOffsetX"] == 0.0
    assert manifest["dancers"][0]["bakedStageOffsetX"] == -0.42
    assert manifest["dancers"][1]["bakedStageOffsetX"] == 0.42


def test_dual_person_tracker_lost_track_a_does_not_hijack_active_track_b():
    tracker = extractor.DualPersonTracker(frame_w=1280, frame_h=720, min_iou=0.30, exclusion_iou=0.35, max_lost_frames=3)
    bb_left = (200.0, 100.0, 380.0, 620.0)
    bb_right = (840.0, 100.0, 1020.0, 620.0)
    a0, st_a0, b0, st_b0 = tracker.update([bb_left, bb_right])
    assert st_a0 == "initialized" and st_b0 == "initialized"

    # Dancer A disappears for 4 frames (> max_lost_frames=3) while Dancer B stays visible
    for _ in range(4):
        a_out, st_a, b_out, st_b = tracker.update([bb_right])
        assert b_out is not None and abs(b_out[0] - bb_right[0]) < 1.0
        assert st_b in ("matched", "seed_matched", "reacquired")
        # Track A must NOT steal Track B's bbox on timeout re-acquire
        if a_out is not None:
            assert extractor._bbox_iou(a_out, b_out) < 0.35


def test_vrma_inject_expressions_sanitizes_nan_and_omits_empty_custom(tmp_path):
    vrma_path = tmp_path / "nan_test.vrma"
    _make_minimal_vrma_glb(vrma_path)

    res_no_custom = injector.inject_vrma_expressions(
        vrma_path,
        expressions={"aa": [float("nan"), float("inf"), float("-inf"), 0.42]},
        fps=30.0,
        custom_expressions=None,
    )
    assert res_no_custom["custom_keys"] == []
    raw = vrma_path.read_bytes()
    json_len, _ = struct.unpack_from("<II", raw, 12)
    gltf = json.loads(raw[20 : 20 + json_len].decode("utf-8").rstrip("\x00 "))
    assert "custom" not in gltf["extensions"]["VRMC_vrm_animation"]["expressions"]
    # Accessor max for 'aa' must be 0.42 (not 1.0 from NaN/Inf!)
    aa_acc = gltf["accessors"][-1]
    assert abs(aa_acc["max"][0] - 0.42) < 1e-4 and abs(aa_acc["min"][0]) < 1e-4


def test_enforce_duet_anti_collision_smoothly_ramps_uneven_tail(tmp_path):
    a_npz = tmp_path / "uneven_a.npz"
    b_npz = tmp_path / "uneven_b.npz"
    t_a, t_b = 30, 12
    np.savez_compressed(
        a_npz,
        hips_offset_u=np.zeros((t_a, 3), dtype=np.float32),
        l_ankle_u=np.full((t_a, 3), 0.12, dtype=np.float32),
        r_ankle_u=np.full((t_a, 3), 0.12, dtype=np.float32),
    )
    np.savez_compressed(
        b_npz,
        hips_offset_u=np.tile(np.array([[-0.84, 0.0, 0.0]], dtype=np.float32), (t_b, 1)),
        l_ankle_u=np.full((t_b, 3), 0.12, dtype=np.float32),
        r_ankle_u=np.full((t_b, 3), 0.12, dtype=np.float32),
    )
    metrics = solver.enforce_duet_anti_collision(a_npz, b_npz, min_separation_m=0.55, base_lateral_offset_m=0.42)
    assert metrics["min_final_separation_m"] >= 0.549
    da = np.load(a_npz)["hips_offset_u"]
    # Step between last overlapping frame (11) and first tail frame (12) must be smoothly ramped (< 0.10m, not a sudden snap)
    tail_step = abs(float(da[12, 0] - da[11, 0]))
    assert tail_step < 0.10, f"Expected smooth tail ramp, got sudden jump {tail_step:.4f}m"
