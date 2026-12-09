"""Tests for scripts/export_mobile_vrm.py and mobile_vrm pipeline integration."""

from __future__ import annotations

import hashlib
import io
import json
import subprocess
import sys
from pathlib import Path

import pytest
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

import build_all_assets as baa  # noqa: E402
import export_mobile_vrm as emv  # noqa: E402


MOBILE_VRM_PATH = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki_v2_mobile.vrm"
LOCKED_ANDROID_VRM_PATH = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki.vrm"
EXPECTED_LOCKED_SHA256 = "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"


def test_exported_mobile_vrm_structure_size_and_fidelity() -> None:
    assert MOBILE_VRM_PATH.is_file(), f"Missing exported mobile VRM: {MOBILE_VRM_PATH}"
    size_bytes = MOBILE_VRM_PATH.stat().st_size
    assert 1_000_000 < size_bytes < emv.DEFAULT_MAX_BYTES, (
        f"Mobile VRM size {size_bytes} must be < {emv.DEFAULT_MAX_BYTES}"
    )

    stats = emv.validate_mobile_vrm(MOBILE_VRM_PATH, max_bytes=emv.DEFAULT_MAX_BYTES)
    assert stats["meshes"] == 7
    assert stats["materials"] == 16
    assert stats["images"] == 19
    assert stats["springs"] == 18
    assert stats["collider_groups"] == 13
    assert stats["preset_expressions"] == 18
    assert stats["custom_expressions"] == 14

    gltf, bin_data = emv.load_glb(MOBILE_VRM_PATH)
    mesh_names = {m.get("name") for m in gltf["meshes"]}
    assert mesh_names == set(emv.CORE_MESHES)
    assert not (mesh_names & set(emv.STRIPPED_WARDROBE_MESHES))

    # Verify TANGENT / COLOR_0 stripped and morph targets converted to sparse / zero-omitted
    sparse_count = 0
    zero_count = 0
    for mesh in gltf["meshes"]:
        for prim in mesh["primitives"]:
            attrs = prim["attributes"]
            assert "TANGENT" not in attrs
            assert "COLOR_0" not in attrs
            for targ in prim.get("targets", []):
                acc = gltf["accessors"][targ["POSITION"]]
                assert acc["componentType"] == 5126
                assert acc["type"] == "VEC3"
                assert "count" in acc and "min" in acc and "max" in acc
                if "sparse" in acc:
                    assert "bufferView" not in acc
                    assert acc["sparse"]["indices"]["componentType"] in (5123, 5125)
                    sparse_count += 1
                elif "bufferView" not in acc:
                    zero_count += 1

    assert sparse_count > 0, "Expected morph targets converted to sparse accessors"
    assert zero_count > 0, "Expected zero-delta morph targets to omit bufferView and sparse"

    # Verify texture formats and dimension caps
    png_imgs = []
    jpeg_imgs = []
    for img in gltf["images"]:
        bv = gltf["bufferViews"][img["bufferView"]]
        raw = bytes(bin_data[bv["byteOffset"] : bv["byteOffset"] + bv["byteLength"]])
        pil = Image.open(io.BytesIO(raw))
        name = (img.get("name") or "").lower()
        if img["mimeType"] == "image/png":
            png_imgs.append(img.get("name"))
            assert max(pil.size) <= 1024
        else:
            assert img["mimeType"] == "image/jpeg"
            jpeg_imgs.append(img.get("name"))
            if "nml" in name or "normal" in name:
                assert max(pil.size) <= 512, f"Normal map {name} exceeded 512px: {pil.size}"
            else:
                assert max(pil.size) <= 1024, f"Opaque texture {name} exceeded 1024px: {pil.size}"

    assert len(png_imgs) == 3
    assert len(jpeg_imgs) == 16

    # Verify micro-expressions, body morphs, and seated drapes in custom expressions
    custom = gltf["extensions"]["VRMC_vrm"]["expressions"]["custom"]
    for expr in (
        "cheekBlush",
        "softCatSmile",
        "sleepyHalfLid",
        "curiousPout",
        "yawnOpen",
        "Body_Bust_Size",
        "Body_Waist_Slim",
        "Body_Hip_Width",
        "Body_Thigh_Full",
        "Sit_Chair_Drape",
        "Lean_Desk_Drape",
    ):
        assert expr in custom
        assert len(custom[expr]["morphTargetBinds"]) > 0


def test_export_mobile_vrm_refuses_locked_android_vrm(tmp_path: Path) -> None:
    dummy_in = tmp_path / "dummy.vrm"
    dummy_in.write_bytes(b"not-needed-before-guard")

    with pytest.raises(ValueError, match="Option A locked Android VRM"):
        emv.export_mobile_vrm(dummy_in, LOCKED_ANDROID_VRM_PATH)

    proc = subprocess.run(
        [
            sys.executable,
            str(SCRIPTS_DIR / "export_mobile_vrm.py"),
            "--input",
            str(dummy_in),
            "--output",
            str(LOCKED_ANDROID_VRM_PATH),
        ],
        cwd=str(REPO_ROOT),
        capture_output=True,
        text=True,
    )
    assert proc.returncode != 0
    assert "Option A locked Android VRM" in proc.stderr

    # Confirm locked VRM was untouched
    actual_sha = hashlib.sha256(LOCKED_ANDROID_VRM_PATH.read_bytes()).hexdigest().upper()
    assert actual_sha == EXPECTED_LOCKED_SHA256


def test_build_all_assets_mobile_vrm_dry_run_and_profile_mobile(capsys: pytest.CaptureFixture[str]) -> None:
    rc1 = baa.main(["--dry-run", "--only", "mobile_vrm", "--targets", "android"])
    assert rc1 == 0
    out1 = capsys.readouterr().out
    assert "[BuildAssets] Option A VRM Lock: keeping android shiba_miyuki.vrm untouched" in out1
    assert "export_mobile_vrm.py" in out1

    rc2 = baa.main(["--dry-run", "--profile", "mobile"])
    assert rc2 == 0
    out2 = capsys.readouterr().out
    assert "RUN mobile_vrm" in out2
    assert "RUN mellow_anims" in out2
    assert "sync miyuki_mellow_animations.glb" in out2

    rc3 = baa.main(["--dry-run", "--profile", "desktop"])
    assert rc3 == 0
    out3 = capsys.readouterr().out
    assert "RUN mobile_vrm" not in out3


def test_bake_character_2_0_refuses_locked_android_vrm_immediately(tmp_path: Path) -> None:
    dummy_in = tmp_path / "dummy.vrm"
    dummy_in.write_bytes(b"not-a-valid-vrm-should-fail-on-output-guard-first")
    proc = subprocess.run(
        [
            sys.executable,
            str(SCRIPTS_DIR / "bake_character_2_0.py"),
            "--input",
            str(dummy_in),
            "--output",
            str(LOCKED_ANDROID_VRM_PATH),
            "--profile",
            "mobile",
        ],
        cwd=str(REPO_ROOT),
        capture_output=True,
        text=True,
    )
    assert proc.returncode != 0
    assert "Option A locked Android VRM" in proc.stderr
