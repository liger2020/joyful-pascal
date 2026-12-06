"""
Unit tests for scripts/motion_metrics.py (baseline protection, default output path, and non_hit_max_dOmega).
"""

from __future__ import annotations

import json
import math
import sys
from pathlib import Path
from typing import Any, Dict

import numpy as np
import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

import anime_motion_core as core  # noqa: E402
import motion_metrics  # noqa: E402


def _fake_report() -> Dict[str, Any]:
    return {
        "fps": 30.0,
        "total_clips": 1,
        "total_dead_stop_events": 0,
        "clips": {
            "Synthetic_Clip": {
                "clip": "Synthetic_Clip",
                "frames": 10,
                "fps": 30.0,
                "duration_s": 0.3,
                "is_loop": False,
                "max_omega": 10.0,
                "max_dOmega": 20.0,
                "non_hit_max_dOmega": 20.0,
                "p99_dOmega": 18.0,
                "dead_stop_count": 0,
                "dead_stop_outside_hold_hit_count": 0,
                "dead_stop_events": [],
                "loop_seam_error_deg": 0.0,
                "seam_dOmega": 0.0,
                "max_ankle_slide_m": 0.0,
                "top_dOmega_bones": [],
            }
        },
    }


def _yaw_deg_to_xyzw(deg_arr: np.ndarray) -> np.ndarray:
    rad = np.radians(deg_arr) * 0.5
    q = np.zeros((len(deg_arr), 4), dtype=np.float64)
    q[:, 1] = np.sin(rad)
    q[:, 3] = np.cos(rad)
    return q


def test_protect_baseline_and_golden_refuse_overwrite(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(motion_metrics, "analyze_glbs", lambda _glbs: _fake_report())

    for suffix in ("_baseline.json", "_golden.json"):
        protected = tmp_path / f"motion_metrics_v2{suffix}"
        sentinel = '{"protected": true}'
        protected.write_text(sentinel, encoding="utf-8")

        monkeypatch.setattr(sys, "argv", ["motion_metrics.py", "--out", str(protected)])
        with pytest.raises(SystemExit) as exc_info:
            motion_metrics.main()
        assert "Refusing to overwrite" in str(exc_info.value)
        assert protected.read_text(encoding="utf-8") == sentinel

        # --no-protect-baseline allows overwriting
        monkeypatch.setattr(sys, "argv", ["motion_metrics.py", "--out", str(protected), "--no-protect-baseline"])
        motion_metrics.main()
        parsed = json.loads(protected.read_text(encoding="utf-8"))
        assert parsed["total_clips"] == 1

    # Case-insensitive protection (critical on Windows NTFS)
    upper_alias = tmp_path / "motion_metrics_v2_BASELINE.JSON"
    lower_real = tmp_path / "motion_metrics_v2_baseline.json"
    if upper_alias.exists():
        # Case-insensitive FS: upper_alias resolves to lower_real
        monkeypatch.setattr(sys, "argv", ["motion_metrics.py", "--out", str(upper_alias)])
        with pytest.raises(SystemExit) as exc_info:
            motion_metrics.main()
        assert "Refusing to overwrite" in str(exc_info.value)
    else:
        upper_alias.write_text('{"protected": true}', encoding="utf-8")
        monkeypatch.setattr(sys, "argv", ["motion_metrics.py", "--out", str(upper_alias)])
        with pytest.raises(SystemExit) as exc_info:
            motion_metrics.main()
        assert "Refusing to overwrite" in str(exc_info.value)


def test_force_overwrite_baseline_override(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(motion_metrics, "analyze_glbs", lambda _glbs: _fake_report())

    for suffix in ("_baseline.json", "_golden.json"):
        protected = tmp_path / f"motion_metrics_custom{suffix}"
        protected.write_text('{"old": 1}', encoding="utf-8")

        monkeypatch.setattr(
            sys,
            "argv",
            ["motion_metrics.py", "--out", str(protected), "--force-overwrite-baseline"],
        )
        motion_metrics.main()
        parsed = json.loads(protected.read_text(encoding="utf-8"))
        assert parsed["clips"]["Synthetic_Clip"]["max_dOmega"] == 20.0


def test_default_out_writes_latest_without_clobbering_baseline(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(motion_metrics, "REPO_ROOT", tmp_path)
    monkeypatch.setattr(motion_metrics, "analyze_glbs", lambda _glbs: _fake_report())

    qa_dir = tmp_path / "renders" / "motion_qa"
    qa_dir.mkdir(parents=True, exist_ok=True)
    baseline = qa_dir / "motion_metrics_baseline.json"
    sentinel = '{"baseline_intact": true}'
    baseline.write_text(sentinel, encoding="utf-8")

    monkeypatch.setattr(sys, "argv", ["motion_metrics.py"])
    motion_metrics.main()

    latest = qa_dir / "motion_metrics_latest.json"
    assert latest.exists()
    assert json.loads(latest.read_text(encoding="utf-8"))["total_clips"] == 1
    assert baseline.read_text(encoding="utf-8") == sentinel


def test_non_hit_max_domega_isolates_hit_from_hold_and_smooth() -> None:
    fps = 30.0
    n_frames = 121  # 4.0s @ 30fps

    # Synthetic ScalarTrack: gentle hold at beat 2.0 (t=1.0s), crisp hit whip at beat 4.0 (t=2.0s) -> beat 4.25 (t=2.125s)
    track = core.ScalarTrack(
        [
            (0.0, 0.0, "hold"),
            (1.0, 20.0, "hold"),
            (1.5, -15.0, "auto"),
            (2.0, -100.0, "hit"),
            (2.125, 80.0, "auto"),
            (2.6, 15.0, "auto"),
            (3.2, 0.0, "hold"),
            (4.0, 0.0, "hold"),
        ],
        loop=False,
        duration=4.0,
    )
    angles = np.array([track.evaluate(k / fps) for k in range(n_frames)], dtype=np.float64)
    bone_quats = {"J_Bip_C_Head": _yaw_deg_to_xyzw(angles)}

    spec_meta = {
        "bpm": 120.0,
        "tracks": {
            "spot_yaw": {
                "keys": [
                    {"t": {"beat": 0.0}, "v": 0.0, "mode": "hold"},
                    {"t": {"beat": 2.0}, "v": 20.0, "mode": "hold"},
                    {"t": {"beat": 3.0}, "v": -15.0, "mode": "auto"},
                    {"t": {"beat": 4.0}, "v": -100.0, "mode": "hit"},
                    {"t": {"beat": 4.25}, "v": 80.0, "mode": "auto"},
                    {"t": {"beat": 5.2}, "v": 15.0, "mode": "auto"},
                    {"t": {"beat": 6.4}, "v": 0.0, "mode": "hold"},
                    {"t": {"beat": 8.0}, "v": 0.0, "mode": "hold"},
                ]
            }
        },
    }

    metrics = motion_metrics.compute_clip_metrics(
        clip_name="Synthetic_Spot_Clip",
        bone_quats=bone_quats,
        left_ankle_pos=None,
        right_ankle_pos=None,
        fps=fps,
        is_loop=False,
        spec_meta=spec_meta,
    )

    assert metrics["max_dOmega"] > 20000.0
    assert metrics["non_hit_max_dOmega"] < 4000.0
    assert metrics["non_hit_max_dOmega"] > 100.0  # hold + smooth segments are still measured, not zeroed

    # Verify hold key alone does NOT get excluded as a hit window
    spec_hold_only = {
        "bpm": 120.0,
        "tracks": {
            "spot_yaw": {
                "keys": [
                    {"t": {"beat": 2.0}, "v": 20.0, "mode": "hold"},
                ]
            }
        },
    }
    metrics_hold_only = motion_metrics.compute_clip_metrics(
        clip_name="Synthetic_Spot_Clip",
        bone_quats=bone_quats,
        left_ankle_pos=None,
        right_ankle_pos=None,
        fps=fps,
        is_loop=False,
        spec_meta=spec_hold_only,
    )
    assert math.isclose(metrics_hold_only["non_hit_max_dOmega"], metrics_hold_only["max_dOmega"], rel_tol=1e-6)
