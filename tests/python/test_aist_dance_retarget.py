"""Unit tests for Upgrade 2 AIST++ real human dance mocap fetcher & retargeting solver."""

from __future__ import annotations

import copyreg
import io
import json
import math
import os
import pickle
import subprocess
import sys
import zipfile
from pathlib import Path

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPTS_DIR = REPO_ROOT / "scripts"
MOCAP_DIR = REPO_ROOT / "tools" / "mocap"
for d in (SCRIPTS_DIR, MOCAP_DIR):
    if str(d) not in sys.path:
        sys.path.insert(0, str(d))

import aist_dance_retarget as adr  # noqa: E402
import fetch_aist_clips as fac  # noqa: E402


def test_curated_aist_clips_manifest_and_sha256_integrity() -> None:
    errors = fac.verify_curated_dir(adr.DEFAULT_CURATED_DIR)
    assert errors == [], f"Curated AIST++ verification failed: {errors}"
    manifest = adr.load_curated_manifest(adr.DEFAULT_CURATED_DIR)
    assert manifest["clip_count"] == 11
    assert "CC BY 4.0" in manifest["license"]
    pinned_by_id = {str(c["seq_id"]): str(c["expected_pkl_sha256"]) for c in fac.CURATED_SEQUENCES}
    for clip in manifest["clips"]:
        assert clip["smpl_loss"] < 2.0
        assert clip["frame_count"] >= 400
        pinned = pinned_by_id[clip["seq_id"]]
        assert len(pinned) == 64 and pinned == pinned.upper()
        assert clip["upstream_pkl_sha256"] == pinned


def test_restricted_unpickler_allows_numpy_payloads_and_blocks_arbitrary_callables() -> None:
    valid_payload = {
        "smpl_poses": np.linspace(-1.0, 1.0, 60 * 72, dtype=np.float32).reshape(60, 72),
        "smpl_trans": np.zeros((60, 3), dtype=np.float32),
        "smpl_scaling": np.array([85.5], dtype=np.float32),
        "smpl_loss": np.float64(1.35),
    }
    for proto in (3, 4, 5):
        loaded = fac.safe_loads_numpy_pickle(pickle.dumps(valid_payload, protocol=proto))
        assert isinstance(loaded, dict)
        assert np.allclose(loaded["smpl_poses"], valid_payload["smpl_poses"])
        assert np.allclose(loaded["smpl_trans"], valid_payload["smpl_trans"])
        assert np.allclose(loaded["smpl_scaling"], valid_payload["smpl_scaling"])
        assert abs(float(loaded["smpl_loss"]) - 1.35) < 1e-6

    class _ArbitraryCallableExploit:
        def __init__(self, fn: object, args: tuple) -> None:
            self._fn = fn
            self._args = args

        def __reduce__(self):
            return (self._fn, self._args)

    # Arbitrary callables (os.system, builtins.eval, subprocess.Popen, numpy.load) must be rejected before execution
    for fn, args in (
        (os.system, ("exit 99",)),
        (eval, ("1 + 1",)),
        (subprocess.Popen, (["echo", "blocked"],)),
        (np.load, ("nonexistent.npy",)),
    ):
        malicious = pickle.dumps(_ArbitraryCallableExploit(fn, args), protocol=4)
        with pytest.raises(pickle.UnpicklingError, match="Disallowed pickle global"):
            fac.safe_loads_numpy_pickle(malicious)

    # Explicit protocol-0 GLOBAL opcode targeting posix-style "os\nsystem\n" regardless of host OS
    raw_os_system_pickle = b"cos\nsystem\n(S'exit 99'\ntR."
    with pytest.raises(pickle.UnpicklingError, match=r"Disallowed pickle global: os\.system"):
        fac.safe_loads_numpy_pickle(raw_os_system_pickle)

    assert issubclass(fac.RestrictedNumpyUnpickler, pickle.Unpickler)

    # EXT1/EXT2/EXT4 must NEVER bypass find_class via copyreg._extension_cache (both via helper and direct Unpickler)
    ext_code = 0xF1
    invoked: list[object] = []
    copyreg._extension_cache[ext_code] = lambda arg: invoked.append(arg) or "BYPASSED"
    try:
        for ext_name, ext_bytes in (
            ("EXT1", b"\x82\xf1"),
            ("EXT2", b"\x83\xf1\x00"),
            ("EXT4", b"\x84\xf1\x00\x00\x00"),
        ):
            ext_payload = b"\x80\x02" + ext_bytes + b"X\x03\x00\x00\x00abc\x85R."
            with pytest.raises(pickle.UnpicklingError, match=f"Disallowed pickle opcode: {ext_name}"):
                fac.safe_loads_numpy_pickle(ext_payload)
            with pytest.raises(pickle.UnpicklingError, match=f"Disallowed pickle opcode: {ext_name}"):
                fac.RestrictedNumpyUnpickler(io.BytesIO(ext_payload)).load()
        assert invoked == [], f"Extension cache callable executed unexpectedly: {invoked}"
    finally:
        copyreg._extension_cache.pop(ext_code, None)

    # PERSID, INST, and NEWOBJ opcodes must be rejected at bytecode pre-validation
    for bad_op, raw in (
        ("PERSID", b"P123\n."),
        ("INST", b"(ios\nsystem\n."),
        ("NEWOBJ", b"\x80\x02cnumpy\nndarray\n)\x81."),
    ):
        with pytest.raises(pickle.UnpicklingError, match=f"Disallowed pickle opcode: {bad_op}"):
            fac.safe_loads_numpy_pickle(raw)

    # Object-dtype arrays and object dtypes must be rejected
    with pytest.raises(pickle.UnpicklingError, match="object"):
        fac.safe_loads_numpy_pickle(pickle.dumps(np.array([{"x": 1}, "hi"], dtype=object), protocol=4))
    with pytest.raises(pickle.UnpicklingError, match="object"):
        fac.safe_loads_numpy_pickle(pickle.dumps(np.dtype("O"), protocol=4))

    # Empty, truncated, corrupt, and trailing-bytes streams must raise UnpicklingError
    for bad_stream in (
        b"",
        b"\x80\x04\x95\x10\x00\x00",
        b"not a pickle",
        pickle.dumps({"a": 1}, protocol=4) + b"cos\nsystem\n(S'pwn'\ntR.",
    ):
        with pytest.raises(pickle.UnpicklingError):
            fac.safe_loads_numpy_pickle(bad_stream)


def test_extract_curated_clips_verifies_pinned_sha256_before_unpickling(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    first_seq = str(fac.CURATED_SEQUENCES[0]["seq_id"])
    tampered_zip = tmp_path / "tampered_motions.zip"
    with zipfile.ZipFile(tampered_zip, "w") as zf:
        zf.writestr(f"motions/{first_seq}.pkl", b"cos\nsystem\n(S'exit 99'\ntR.")

    def _forbid_unpickle(_raw: bytes) -> object:
        raise AssertionError("Unpickler must NEVER be called before pinned SHA-256 verification!")

    monkeypatch.setattr(fac, "safe_loads_numpy_pickle", _forbid_unpickle)
    with pytest.raises(ValueError, match="SHA-256 mismatch"):
        fac.extract_curated_clips(zip_path=tampered_zip, out_dir=tmp_path / "out")

    # Oversized zip entry (zip-bomb guard) must fail before unpickling
    oversized_zip = tmp_path / "oversized_motions.zip"
    with zipfile.ZipFile(oversized_zip, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        zf.writestr(f"motions/{first_seq}.pkl", b"\x00" * 4096)
    monkeypatch.setattr(fac, "MAX_UPSTREAM_PKL_BYTES", 1024)
    with pytest.raises(ValueError, match="exceeds max size cap"):
        fac.extract_curated_clips(zip_path=oversized_zip, out_dir=tmp_path / "out_oversized")


def test_verify_curated_dir_rejects_manifest_tampering(tmp_path: Path) -> None:
    manifest = json.loads((adr.DEFAULT_CURATED_DIR / "manifest.json").read_text(encoding="utf-8"))
    for clip in manifest["clips"]:
        (tmp_path / clip["file"]).write_bytes((adr.DEFAULT_CURATED_DIR / clip["file"]).read_bytes())

    # 1. Duplicate seq_id must fail
    m_dup = json.loads(json.dumps(manifest))
    m_dup["clips"].append(dict(m_dup["clips"][0]))
    m_dup["clip_count"] = len(m_dup["clips"])
    (tmp_path / "manifest.json").write_text(json.dumps(m_dup), encoding="utf-8")
    dup_errs = fac.verify_curated_dir(tmp_path)
    assert any("Duplicate curated sequence" in e for e in dup_errs), f"Expected duplicate error, got {dup_errs}"

    # 2. Path traversal in entry['file'] must fail
    m_trav = json.loads(json.dumps(manifest))
    escaped = tmp_path.parent / f"escaped_{tmp_path.name}.npz"
    escaped.write_bytes((adr.DEFAULT_CURATED_DIR / manifest["clips"][0]["file"]).read_bytes())
    try:
        m_trav["clips"][0]["file"] = f"../{escaped.name}"
        (tmp_path / "manifest.json").write_text(json.dumps(m_trav), encoding="utf-8")
        trav_errs = fac.verify_curated_dir(tmp_path)
        assert any("Invalid or unsafe manifest filename" in e for e in trav_errs), f"Expected traversal error, got {trav_errs}"
    finally:
        escaped.unlink(missing_ok=True)

    # 3. Mismatched clip_count must fail
    m_cnt = json.loads(json.dumps(manifest))
    m_cnt["clip_count"] = 999
    (tmp_path / "manifest.json").write_text(json.dumps(m_cnt), encoding="utf-8")
    cnt_errs = fac.verify_curated_dir(tmp_path)
    assert any("clip_count" in e for e in cnt_errs), f"Expected clip_count error, got {cnt_errs}"


def test_smpl_to_blender_basis_is_proper_rotation_and_exact() -> None:
    # 90 deg left elbow bend in SMPL (rotates +X toward +Z -> -pi/2 around +Y_smpl)
    q_smpl = adr.quat_from_rotvec(np.array([0.0, -math.pi / 2.0, 0.0]))
    q_bl = adr.smpl_quat_to_blender_quat(q_smpl)
    m_bl = adr.quat_to_matrix(q_bl)
    assert abs(float(np.linalg.det(m_bl)) - 1.0) < 1e-6
    # In Blender T-pose, left arm is +X_b and forward is -Y_b -> should map +X_b -> -Y_b
    out = m_bl @ np.array([1.0, 0.0, 0.0])
    assert np.allclose(out, np.array([0.0, -1.0, 0.0]), atol=1e-6)

    # 90 deg knee flexion in SMPL (rotates -Y toward -Z -> +pi/2 around +X_smpl)
    q_knee_s = adr.quat_from_rotvec(np.array([math.pi / 2.0, 0.0, 0.0]))
    m_knee_b = adr.quat_to_matrix(adr.smpl_quat_to_blender_quat(q_knee_s))
    # In Blender T-pose, shin is -Z_b and backward is +Y_b -> should map -Z_b -> +Y_b
    shin_out = m_knee_b @ np.array([0.0, 0.0, -1.0])
    assert np.allclose(shin_out, np.array([0.0, 1.0, 0.0]), atol=1e-6)


def test_repair_smpl_rotations_fixes_pi_wrap_spin_glitch_without_unwinding() -> None:
    # Simulate a smooth 360-deg spin at 60fps (-6 deg/frame = -360 deg/s) with a 3-frame
    # AIST++ axis-angle smoothing glitch right at the 180-deg wrap boundary (frames 29..31).
    n = 61
    yaws_rad = np.radians(np.linspace(0.0, -360.0, n))
    rvs = np.zeros((n, 3), dtype=np.float64)
    for k in range(n):
        # Wrap to [-pi, pi] just like Rodrigues storage
        ang = ((yaws_rad[k] + math.pi) % (2.0 * math.pi)) - math.pi
        rvs[k] = np.array([0.0, ang, 0.0])

    # Inject raw axis-angle midpoint corruption (blending -2.9 and +2.9 -> ~0 rad = facing front!)
    rvs[29] = np.array([0.0, -1.8, 0.0])
    rvs[30] = np.array([0.0, 0.2, 0.0])
    rvs[31] = np.array([0.0, 1.9, 0.0])

    repaired = adr.repair_smpl_rotations(rvs, step_thresh_deg=18.0, pad_frames=2, allow_full_spin=True)
    steps = adr.quat_angle_deg(repaired[:-1], repaired[1:])
    assert float(steps.max()) < 12.0, f"Repaired spin still has snap: {steps.max():.2f} deg"

    # At midpoint frame 30, repaired pelvis must still face away (~180 deg from start), NOT front!
    mid_away = float(adr.quat_angle_deg(repaired[0], repaired[30]))
    assert mid_away > 155.0, f"Repaired spin unwound instead of crossing 180 deg (got {mid_away:.1f} deg)"


def test_repair_smpl_rotations_non_root_elbow_whip_never_inverts_long_arc() -> None:
    # Simulate a genuine rapid Waacking elbow whip: bends quickly to 110 deg, reverses sharply
    # at 32 deg/frame (above a naive step threshold), and returns to 40 deg. With allow_full_spin=False,
    # non-root anatomical joints must NEVER take a 360-deg long-arc inversion (~180 deg backwards bend).
    angles_deg = np.concatenate([
        np.linspace(30.0, 110.0, 20),
        np.array([110.0, 78.0, 46.0, 40.0]),
        np.linspace(40.0, 45.0, 15),
    ])
    rvs = np.zeros((len(angles_deg), 3), dtype=np.float64)
    rvs[:, 1] = -np.radians(angles_deg)

    # Even when forced into the repair branch (step_thresh_deg=26 < 32), allow_full_spin=False
    # must interpolate along the SHORT arc (never inverting to ~180 deg backwards bend!).
    repaired_forced = adr.repair_smpl_rotations(rvs, step_thresh_deg=26.0, pad_frames=1, allow_full_spin=False)
    id_q = np.array([1.0, 0.0, 0.0, 0.0], dtype=np.float64)
    ang_from_rest = adr.quat_angle_deg(repaired_forced, np.broadcast_to(id_q, repaired_forced.shape))
    assert float(ang_from_rest.max()) < 120.0, f"Non-root elbow inverted onto long arc: {ang_from_rest.max():.1f} deg"
    expected_q = adr.quat_from_rotvec(rvs)
    err_forced = adr.quat_angle_deg(repaired_forced, expected_q)
    assert float(err_forced.max()) < 30.0, f"Non-root elbow deviated excessively on forced short-arc repair: {err_forced.max():.1f} deg"

    # And at the arm threshold used in prepare_single_aist_phrase (38 deg/frame), authentic 32 deg/frame whips pass untouched!
    repaired_arm = adr.repair_smpl_rotations(rvs, step_thresh_deg=38.0, pad_frames=1, allow_full_spin=False)
    assert float(adr.quat_angle_deg(repaired_arm, expected_q).max()) < 1e-4


def test_clavicle_redistribution_preserves_exact_world_arm_orientation() -> None:
    rng = np.random.default_rng(42)
    q_col = adr.quat_from_rotvec(rng.uniform(-0.9, 0.9, size=(40, 3)))
    q_sh = adr.quat_from_rotvec(rng.uniform(-1.1, 1.1, size=(40, 3)))

    q_clav_new, q_up_new = adr._redistribute_clavicle_to_upper_arm(q_col, q_sh, collar_gain=0.36, max_collar_deg=22.0)

    # Clavicle must stay safely capped <= 22.05 deg
    clav_deg = np.degrees(np.linalg.norm(adr.quat_to_rotvec(q_clav_new), axis=-1))
    assert float(clav_deg.max()) <= 22.05

    # World product q_clav_new * q_up_new must equal original q_col * q_sh to < 1e-4 deg!
    orig_prod = adr.quat_mul(q_col, q_sh)
    new_prod = adr.quat_mul(q_clav_new, q_up_new)
    err = adr.quat_angle_deg(orig_prod, new_prod)
    assert float(err.max()) < 1e-4


def test_skirt_torso_clearance_pushes_penetrating_wrist_out_and_leaves_clear_wrist_untouched() -> None:
    hips = np.array([0.0, 0.94, 0.0])
    chest = np.array([0.0, 1.24, 0.0])

    # Clear wrist far outside skirt -> untouched
    clear_w = np.array([0.38, 0.80, 0.25])
    out_clear, blend_clear = adr.compute_skirt_torso_clearance_u(clear_w, hips, chest)
    assert blend_clear == 0.0
    assert np.allclose(out_clear, clear_w)

    # Penetrating wrist inside pleated skirt hem -> pushed outside radius >= 0.20m
    pen_w = np.array([0.06, 0.72, 0.04])
    out_pen, blend_pen = adr.compute_skirt_torso_clearance_u(pen_w, hips, chest)
    assert blend_pen > 0.5
    assert float(np.linalg.norm(out_pen[[0, 2]] - hips[[0, 2]])) >= 0.20


def test_all_three_stitched_aist_routines_meet_multi_phrase_smoothness_and_floor_contracts() -> None:
    expected = {
        "Dance_Cozy_Pop_Groove": (24.0, 3),
        "Dance_Crystal_Idol_Step": (32.0, 5),
        "Dance_Mellow_Sway": (24.0, 3),
    }
    manifest = {c["seq_id"]: c for c in adr.load_curated_manifest(adr.DEFAULT_CURATED_DIR)["clips"]}
    id_q = np.array([1.0, 0.0, 0.0, 0.0], dtype=np.float64)
    for rname, (exp_dur, exp_phrases) in expected.items():
        cfg = adr.BUILT_IN_AIST_ROUTINES[rname]
        # Exact 120 BPM beat-alignment contract on EVERY phrase (rejects off-beat hacks!)
        for phrase in cfg["phrases"]:
            meta = manifest[phrase["seq_id"]]
            native_bpm = float(meta["native_bpm"])
            native_dur = float(meta["duration_sec"])
            src_span = (float(phrase.get("src_end_frac", 1.0)) - float(phrase.get("src_start_frac", 0.0))) * native_dur
            eff_bpm = native_bpm * (src_span / float(phrase["target_dur"]))
            assert abs(eff_bpm - float(cfg["bpm"])) < 1.5, (
                f"{rname} phrase {phrase['seq_id']} off-beat: effective {eff_bpm:.2f} BPM != {cfg['bpm']} BPM"
            )

        res = adr.stitch_aist_phrases(rname)
        assert abs(res["duration"] - exp_dur) < 1e-6
        assert len(res["source_sequences"]) == exp_phrases
        q = res["quats_smpl"]
        assert np.all(np.isfinite(q))
        assert np.all(np.isfinite(res["hips_offset_u"]))

        # Smooth hips steps (< 12 deg/frame at 30fps) and exact closed loop seam (< 0.1 deg)
        hips_steps = adr.quat_angle_deg(q[:-1, 0], q[1:, 0])
        assert float(hips_steps.max()) < 11.8, f"{rname} hips step too large: {hips_steps.max():.2f} deg"
        for j in range(22):
            assert float(adr.quat_angle_deg(q[0, j], q[-1, j])) < 0.1, f"{rname} joint {j} loop seam open"

        # Non-root elbows must NEVER invert onto 180-deg long arcs!
        for elb_j in (18, 19):
            elb_ang = adr.quat_angle_deg(q[:, elb_j], np.broadcast_to(id_q, q[:, elb_j].shape))
            assert float(elb_ang.max()) < 150.0, f"{rname} elbow j={elb_j} inverted: {elb_ang.max():.1f} deg"

        # Upright posture & eye-visible world head pitch contract (no 90-deg face-down bends!)
        _, w_rot = adr.evaluate_miyuki_fk_smpl(q, np.zeros((len(q), 3), dtype=np.float64))
        chest_tilt = np.degrees(np.arccos(np.clip(w_rot[9][:, :, 1][:, 1], -1.0, 1.0)))
        head_down = np.degrees(np.arcsin(np.clip(-w_rot[15][:, :, 2][:, 1], -1.0, 1.0)))
        assert float(chest_tilt.max()) < 40.0, f"{rname} chest bent too far forward: {chest_tilt.max():.1f} deg"
        assert float(head_down.max()) < 27.0, f"{rname} head pitched too far down: {head_down.max():.1f} deg"

        # Grounded ankles >= REST_ANKLE_Y, anti-levitation (>=90% grounded within 2cm), and zero stance skating
        assert float(res["l_ankle_u"][:, 1].min()) >= adr.REST_ANKLE_Y - 1e-4
        assert float(res["r_ankle_u"][:, 1].min()) >= adr.REST_ANKLE_Y - 1e-4
        min_ank_y = np.minimum(res["l_ankle_u"][:, 1], res["r_ankle_u"][:, 1])
        any_stance = res["l_stance_mask"] | res["r_stance_mask"]
        assert float(any_stance.mean()) >= 0.88, f"{rname} stance coverage too low: {any_stance.mean()*100:.1f}%"
        assert float((min_ank_y > adr.REST_ANKLE_Y + 0.025).mean()) < 0.03, (
            f"{rname} levitating >2.5cm on {(min_ank_y > adr.REST_ANKLE_Y + 0.025).mean()*100:.1f}% of frames"
        )
        assert float(min_ank_y.max()) < adr.REST_ANKLE_Y + 0.045, (
            f"{rname} max min_ankle_y too high: {min_ank_y.max():.4f}m"
        )
        for ank, st in ((res["l_ankle_u"], res["l_stance_mask"]), (res["r_ankle_u"], res["r_stance_mask"])):
            both = st[:-1] & st[1:]
            if both.any():
                slide = np.hypot(np.diff(ank[:, 0]), np.diff(ank[:, 2]))[both]
                assert float(slide.max()) < 0.002, f"{rname} stance foot slid {slide.max()*1000:.2f}mm"

        # Genuine multi-phrase pose diversity (proves non-repetitive > 8s choreography)
        assert res["diversity"]["mean_8s_repeat_diff_deg"] > 20.0
        assert res["diversity"]["max_8s_repeat_diff_deg"] > 35.0

        # Showcase timestamp hand asymmetry > 0.18m
        k_show = int(round(res["showcase_t"] * res["fps"]))
        lh, rh = res["l_wrist_fk_u"][k_show], res["r_wrist_fk_u"][k_show]
        asym = abs(lh[1] - rh[1]) + abs(abs(lh[0]) - abs(rh[0]))
        assert asym > 0.18, f"{rname} showcase asymmetry too low: {asym:.3f}m"

        if rname == "Dance_Crystal_Idol_Step":
            k_16 = int(round(16.0 * res["fps"]))
            k_545 = int(round(5.45 * res["fps"]))
            assert float(adr.quat_angle_deg(q[0, 0], q[k_16, 0])) < 1.5
            assert float(adr.quat_angle_deg(q[0, 0], q[k_545, 0])) > 150.0
