"""
Unit and integration tests for tools/parity/check_parity.py.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import pytest

REPO_ROOT = Path(__file__).resolve().parents[2]
PARITY_DIR = REPO_ROOT / "tools" / "parity"
if str(PARITY_DIR) not in sys.path:
    sys.path.insert(0, str(PARITY_DIR))

import check_parity as parity  # noqa: E402


def _make_synthetic_repo(root: Path) -> Path:
    core_rt = root / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime"
    core_rt.mkdir(parents=True, exist_ok=True)
    (core_rt / "VrmaMotionLoader.cs").write_text("namespace JoyfulPascal.Miyuki.Core { public class VrmaMotionLoader {} }\n", encoding="utf-8")

    for proj, ns in [("unity-miyuki-desktop", "JoyfulPascal.Desktop.Avatar"), ("unity-miyuki-studio", "JoyfulPascal.Companion")]:
        p = root / proj
        (p / "Packages").mkdir(parents=True, exist_ok=True)
        (p / "Packages" / "manifest.json").write_text(
            json.dumps({"dependencies": {"com.joyfulpascal.miyuki.core": parity.CORE_PACKAGE_REF}}),
            encoding="utf-8",
        )
        models = p / "Assets" / "Models"
        models.mkdir(parents=True, exist_ok=True)
        for rel in parity.BINARY_PARITY_PATHS:
            target_bin = p / rel
            target_bin.parent.mkdir(parents=True, exist_ok=True)
            target_bin.write_bytes(b"identical-binary-" + rel.encode("utf-8"))

        specs = p / "Assets" / "Resources" / "Textures" / "SpecMasks"
        specs.mkdir(parents=True, exist_ok=True)
        (specs / "miyuki_uniform_specmask.png").write_bytes(b"PNG-SPEC")

        shaders = p / "Assets" / "Shaders"
        shaders.mkdir(parents=True, exist_ok=True)
        (shaders / "MiyukiAAAAnimeToon.shader").write_text('Shader "JoyfulPascal/AAA" {}\n', encoding="utf-8")

        for dp_rel, st_rel in parity.DUPLICATED_CS_PAIRS:
            rel = dp_rel if proj == "unity-miyuki-desktop" else st_rel
            target = p / rel
            target.parent.mkdir(parents=True, exist_ok=True)
            cls = Path(rel).stem
            target.write_text(
                f"using UnityEngine;\nnamespace {ns}\n{{\n    public class {cls} {{ public int X = 1; }}\n}}\n",
                encoding="utf-8",
            )

        pop_rel = parity.SCENE_POPULATOR_PAIR[0] if proj == "unity-miyuki-desktop" else parity.SCENE_POPULATOR_PAIR[1]
        pop_path = p / pop_rel
        pop_path.parent.mkdir(parents=True, exist_ok=True)
        pop_path.write_text(
            f"namespace {ns}\n{{\n    public static class Pop {{\n"
            "        private static void EvaluateProceduralGestureFrame(string n) { int a = 1; }\n"
            "    }\n}\n",
            encoding="utf-8",
        )

    allowlist = root / "tools" / "parity" / "parity_allowlist.json"
    allowlist.parent.mkdir(parents=True, exist_ok=True)
    allowlist.write_text(
        json.dumps({"schema_version": 1, "allowed_shader_diffs": [], "allowed_hunks": {}}),
        encoding="utf-8",
    )
    return allowlist


def test_real_repo_passes_parity() -> None:
    errors = parity.check_parity(REPO_ROOT)
    assert errors == [], f"Unexpected parity drift in repo: {errors}"
    assert parity.main(["--repo-root", str(REPO_ROOT)]) == 0


def test_namespace_and_whitespace_only_diffs_pass(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    studio_urp = tmp_path / "unity-miyuki-studio" / "Assets" / "Scripts" / "MiyukiUrpSetup.cs"
    studio_urp.write_text(
        "using   UnityEngine;\n\nnamespace   JoyfulPascal.Companion\n{\n"
        "    public   class   MiyukiUrpSetup   {   public   int   X   =   1;   }\n}\n",
        encoding="utf-8",
    )
    assert parity.check_parity(tmp_path, allowlist) == []


def test_unallowlisted_cs_drift_fails_nonzero(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    studio_urp = tmp_path / "unity-miyuki-studio" / "Assets" / "Scripts" / "MiyukiUrpSetup.cs"
    studio_urp.write_text(
        "using UnityEngine;\nnamespace JoyfulPascal.Companion\n{\n    public class MiyukiUrpSetup { public int X = 999; }\n}\n",
        encoding="utf-8",
    )
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("MiyukiUrpSetup.cs" in e for e in errors)
    assert parity.main(["--repo-root", str(tmp_path), "--allowlist", str(allowlist)]) == 1


def test_shader_and_glb_and_specmask_sha_drift_fail(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    (tmp_path / "unity-miyuki-studio" / "Assets" / "Shaders" / "MiyukiAAAAnimeToon.shader").write_text(
        'Shader "JoyfulPascal/AAA" { /* drifted */ }\n',
        encoding="utf-8",
    )
    (tmp_path / "unity-miyuki-studio" / "Assets" / "Models" / "miyuki_dance_animations.glb").write_bytes(b"drifted")
    (tmp_path / "unity-miyuki-studio" / "Assets" / "Resources" / "Textures" / "SpecMasks" / "miyuki_uniform_specmask.png").write_bytes(
        b"DRIFTED"
    )
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("MiyukiAAAAnimeToon.shader" in e for e in errors)
    assert any("miyuki_dance_animations.glb" in e for e in errors)
    assert any("miyuki_uniform_specmask.png" in e for e in errors)


def test_duplicate_core_file_in_assets_fails(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    dup = tmp_path / "unity-miyuki-studio" / "Assets" / "Scripts" / "VrmaMotionLoader.cs"
    dup.write_text("namespace JoyfulPascal.Companion { public class VrmaMotionLoader {} }\n", encoding="utf-8")
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("Duplicate of core-package file VrmaMotionLoader.cs" in e for e in errors)


def test_procedural_gesture_frame_drift_fails(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    s_pop = tmp_path / "unity-miyuki-studio" / "Assets" / "Editor" / "MiyukiScenePopulator.cs"
    s_pop.write_text(
        "namespace JoyfulPascal.Companion\n{\n    public static class Pop {\n"
        "        private static void EvaluateProceduralGestureFrame(string n) { int a = 99; }\n"
        "    }\n}\n",
        encoding="utf-8",
    )
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("EvaluateProceduralGestureFrame" in e for e in errors)


def test_one_sided_shader_fails_parity(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    (tmp_path / "unity-miyuki-desktop" / "Assets" / "Shaders" / "OnlyDesktopShader.shader").write_text(
        'Shader "JoyfulPascal/OnlyDesktop" {}\n',
        encoding="utf-8",
    )
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("OnlyDesktopShader.shader" in e for e in errors)


def test_real_repo_consolidates_all_shaders_in_core_package() -> None:
    core_shaders_dir = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Shaders"
    core_shaders = [p for p in core_shaders_dir.iterdir() if p.is_file() and p.suffix in (".shader", ".hlsl")]
    assert len(core_shaders) >= 29, f"Expected >= 29 consolidated shaders in core package, got {len(core_shaders)}"
    assert not (REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Shaders").exists()
    assert not (REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Shaders").exists()


def test_duplicate_core_shader_in_assets_fails(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    core_sh = tmp_path / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Shaders"
    core_sh.mkdir(parents=True, exist_ok=True)
    (core_sh / "MiyukiPbrSkinSSS.shader").write_text('Shader "JoyfulPascal/PbrSkinSSS" {}\n', encoding="utf-8")
    dup = tmp_path / "unity-miyuki-desktop" / "Assets" / "Shaders" / "MiyukiPbrSkinSSS.shader"
    dup.write_text('Shader "JoyfulPascal/PbrSkinSSS" {}\n', encoding="utf-8")
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("Duplicate of core-package file MiyukiPbrSkinSSS.shader" in e for e in errors)
