"""Unit tests for scripts/build_all_assets.py."""

from __future__ import annotations

import hashlib
import json
import sys
from pathlib import Path
from typing import List

import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

import build_all_assets as baa  # noqa: E402


def _make_synthetic_asset_repo(root: Path) -> Path:
    (root / "scripts").mkdir(parents=True, exist_ok=True)
    for script_name in (
        "generate_face_sdf_map.py",
        "blender_character_2_0.py",
        "blender_wardrobe_3_0.py",
        "bake_character_2_0.py",
        "author_cozy_study_desk.py",
        "stage_art_utils.py",
        "author_modern_loft.py",
        "author_cafe_window.py",
        "author_night_balcony.py",
        "generate_hdri_skyboxes.py",
        "author_mellow_animations.py",
        "author_dance_animations.py",
        "anime_motion_core.py",
        "desk_constants.py",
    ):
        (root / "scripts" / script_name).write_text(f"# {script_name}\n", encoding="utf-8")

    (root / "backups").mkdir(parents=True, exist_ok=True)
    (root / "backups" / "shiba_miyuki_v1_backup.vrm").write_bytes(b"V1-VRM")

    spec_dir = root / "renders" / "aaa_stage2_bakes" / "specmasks"
    spec_dir.mkdir(parents=True, exist_ok=True)
    for name in baa.EXPECTED_SPECMASK_NAMES:
        (spec_dir / name).write_bytes(b"PNG-" + name.encode("utf-8"))

    desk_props = root / "renders" / "aaa_stage2_bakes" / "desk_props"
    desk_props.mkdir(parents=True, exist_ok=True)
    (desk_props / "desk_props_manifest.json").write_text("{}", encoding="utf-8")

    for proj in ("unity-miyuki-desktop", "unity-miyuki-studio"):
        (root / proj / "Assets" / "Models").mkdir(parents=True, exist_ok=True)
        (root / proj / "Assets" / "Resources" / "Textures" / "SpecMasks").mkdir(parents=True, exist_ok=True)

    android_vrm = root / baa.ANDROID_VRM_REL_PATH
    android_vrm.parent.mkdir(parents=True, exist_ok=True)
    # Match expected SHA-256 constant when tested, or use monkeypatched constant
    android_vrm.write_bytes(b"ANDROID-LOCKED-VRM")
    return android_vrm


def test_dry_run_plans_all_steps_without_writing(tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]) -> None:
    android_vrm = _make_synthetic_asset_repo(tmp_path)
    expected_sha = hashlib.sha256(android_vrm.read_bytes()).hexdigest().upper()
    monkeypatch.setattr(baa, "ANDROID_VRM_EXPECTED_SHA256", expected_sha)

    invoked: List[List[str]] = []
    statuses = baa.run_build(
        repo_root=tmp_path,
        targets=("desktop", "studio", "android"),
        dry_run=True,
        command_runner=lambda cmd, cwd: invoked.append(cmd),
    )

    assert list(statuses.keys()) == list(baa.STEPS_ORDER)
    assert all(v == "dry-run" for v in statuses.values())
    assert invoked == []
    assert not (tmp_path / baa.MANIFEST_REL_PATH).exists()
    out = capsys.readouterr().out
    assert "[BuildAssets] Option A VRM Lock: keeping android shiba_miyuki.vrm untouched" in out


def test_only_step_filtering_and_invalid_step(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    android_vrm = _make_synthetic_asset_repo(tmp_path)
    monkeypatch.setattr(baa, "ANDROID_VRM_EXPECTED_SHA256", hashlib.sha256(android_vrm.read_bytes()).hexdigest().upper())

    statuses = baa.run_build(
        repo_root=tmp_path,
        only_steps=("face_sdf", "cozy_desk"),
        targets=("desktop", "studio"),
        dry_run=True,
    )
    assert list(statuses.keys()) == ["face_sdf", "cozy_desk"]

    with pytest.raises(ValueError, match="Unknown value"):
        baa.parse_csv_selection("face_sdf,bogus", baa.STEPS_ORDER, baa.STEPS_ORDER, "--only")


def test_manifest_caching_skips_unchanged_and_force_reruns(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    android_vrm = _make_synthetic_asset_repo(tmp_path)
    monkeypatch.setattr(baa, "ANDROID_VRM_EXPECTED_SHA256", hashlib.sha256(android_vrm.read_bytes()).hexdigest().upper())

    fake_blender = tmp_path / "blender.exe"
    fake_blender.write_bytes(b"EXE")

    calls: List[str] = []

    def fake_runner(cmd: List[str], cwd: Path) -> None:
        cmd_str = " ".join(cmd)
        calls.append(cmd_str)
        if "generate_face_sdf_map.py" in cmd_str:
            for proj in ("unity-miyuki-desktop", "unity-miyuki-studio"):
                out = cwd / proj / "Assets" / "Resources" / "Textures" / "MiyukiFaceSdfMap.png"
                out.parent.mkdir(parents=True, exist_ok=True)
                out.write_bytes(b"SDF-PNG")
        elif "bake_character_2_0.py" in cmd_str:
            (cwd / "shiba_miyuki.vrm").write_bytes(b"BUILT-V2-VRM")

    first = baa.run_build(
        repo_root=tmp_path,
        only_steps=("face_sdf", "character"),
        targets=("desktop", "studio", "android"),
        blender_exe=str(fake_blender),
        command_runner=fake_runner,
    )
    assert first == {"face_sdf": "ran", "character": "ran"}
    assert len(calls) == 4  # 1 face_sdf + 3 character commands
    assert (tmp_path / baa.MANIFEST_REL_PATH).is_file()
    assert android_vrm.read_bytes() == b"ANDROID-LOCKED-VRM"

    # Second run without changes should skip both steps
    calls.clear()
    second = baa.run_build(
        repo_root=tmp_path,
        only_steps=("face_sdf", "character"),
        targets=("desktop", "studio", "android"),
        blender_exe=str(fake_blender),
        command_runner=fake_runner,
    )
    assert second == {"face_sdf": "skipped", "character": "skipped"}
    assert calls == []

    # --force reruns even when cached
    third = baa.run_build(
        repo_root=tmp_path,
        only_steps=("face_sdf",),
        targets=("desktop", "studio"),
        force=True,
        blender_exe=str(fake_blender),
        command_runner=fake_runner,
    )
    assert third == {"face_sdf": "ran"}
    assert len(calls) == 1


def test_target_switch_preserves_manifest_outputs(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    android_vrm = _make_synthetic_asset_repo(tmp_path)
    monkeypatch.setattr(baa, "ANDROID_VRM_EXPECTED_SHA256", hashlib.sha256(android_vrm.read_bytes()).hexdigest().upper())

    def fake_runner(cmd: List[str], cwd: Path) -> None:
        for proj in ("unity-miyuki-desktop", "unity-miyuki-studio"):
            out = cwd / proj / "Assets" / "Resources" / "Textures" / "MiyukiFaceSdfMap.png"
            out.parent.mkdir(parents=True, exist_ok=True)
            out.write_bytes(b"SDF-PNG")

    assert baa.run_build(repo_root=tmp_path, only_steps=("face_sdf",), targets=("desktop",), command_runner=fake_runner) == {"face_sdf": "ran"}
    assert baa.run_build(repo_root=tmp_path, only_steps=("face_sdf",), targets=("studio",), command_runner=fake_runner) == {"face_sdf": "ran"}
    assert baa.run_build(repo_root=tmp_path, only_steps=("face_sdf",), targets=("desktop",), command_runner=fake_runner) == {"face_sdf": "skipped"}
    assert baa.run_build(repo_root=tmp_path, only_steps=("face_sdf",), targets=("desktop", "studio"), command_runner=fake_runner) == {"face_sdf": "skipped"}


def test_specmask_copy_and_android_lock_protection(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    android_vrm = _make_synthetic_asset_repo(tmp_path)
    expected_sha = hashlib.sha256(android_vrm.read_bytes()).hexdigest().upper()
    monkeypatch.setattr(baa, "ANDROID_VRM_EXPECTED_SHA256", expected_sha)

    copied = baa.sync_specmasks(tmp_path, ("desktop", "studio", "android"))
    assert len(copied) == 18
    for p in copied:
        assert p.is_file()
        assert "android-companion-app" not in p.as_posix()

    # Tampering with Android VRM must fail Option A lock check
    android_vrm.write_bytes(b"TAMPERED")
    with pytest.raises(RuntimeError, match="Option A VRM Lock violated"):
        baa.verify_android_vrm_lock(tmp_path)


def test_real_repo_dry_run_succeeds() -> None:
    rc = baa.main(["--dry-run", "--targets", "desktop,studio,android"])
    assert rc == 0
