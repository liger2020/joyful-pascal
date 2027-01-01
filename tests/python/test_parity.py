"""
Unit and integration tests for tools/parity/check_parity.py.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
PARITY_DIR = REPO_ROOT / "tools" / "parity"
if str(PARITY_DIR) not in sys.path:
    sys.path.insert(0, str(PARITY_DIR))

import check_parity as parity  # noqa: E402


STUDIO_BASELINE_CONSTANTS_SNIPPET = "\n".join(
    [
        "        public const TonemappingMode BaselineTonemappingMode = TonemappingMode.Neutral;",
        "        public const float BaselineBloomThreshold = 0.88f;",
        "        public const float BaselineBloomIntensity = 0.65f;",
        "        public const float BaselineBloomScatter = 0.65f;",
        "        public const float BaselineVignetteIntensity = 0.24f;",
        "        public const DepthOfFieldMode BaselineDofMode = DepthOfFieldMode.Gaussian;",
        "        public const float BaselineDofGaussianStart = 1.8f;",
        "        public const float BaselineDofGaussianEnd = 4.5f;",
        "        public const float BaselineKeyIntensity = 1.45f;",
        "        public const float BaselineFillIntensity = 0.75f;",
        "        public const float BaselineRimIntensity = 0.85f;",
    ]
)


def _make_synthetic_repo(root: Path) -> Path:
    core_rt = root / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime"
    core_ed = root / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Editor"
    core_rt.mkdir(parents=True, exist_ok=True)
    core_ed.mkdir(parents=True, exist_ok=True)
    (core_rt / "VrmaMotionLoader.cs").write_text("namespace JoyfulPascal.Miyuki.Core { public class VrmaMotionLoader {} }\n", encoding="utf-8")
    (core_rt / "MiyukiUnityBridgeBase.cs").write_text("namespace JoyfulPascal.Miyuki.Core { public abstract class MiyukiUnityBridgeBase {} }\n", encoding="utf-8")
    (core_rt / "MiyukiUrpSetupBase.cs").write_text("namespace JoyfulPascal.Miyuki.Core { public abstract class MiyukiUrpSetupBase {} }\n", encoding="utf-8")
    (core_ed / "MiyukiScenePopulatorShared.cs").write_text(
        "namespace JoyfulPascal.Miyuki.Core.Editor { public static class MiyukiScenePopulatorShared { public static void EvaluateProceduralGestureFrame(string n) {} } }\n",
        encoding="utf-8",
    )
    (core_ed / "MiyukiRenderCaptureCore.cs").write_text(
        "namespace JoyfulPascal.Miyuki.Core.Editor { public static class MiyukiRenderCaptureCore { public static void CaptureMotionFilmstrips() {} } }\n",
        encoding="utf-8",
    )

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

        bridge_rel = "Assets/Scripts/Avatar/MiyukiUnityBridge.cs" if proj == "unity-miyuki-desktop" else "Assets/Scripts/MiyukiUnityBridge.cs"
        urp_rel = "Assets/Scripts/Avatar/MiyukiUrpSetup.cs" if proj == "unity-miyuki-desktop" else "Assets/Scripts/MiyukiUrpSetup.cs"
        rc_rel = "Assets/Editor/Phase34RenderCapture.cs"

        for rel, body in [
            (bridge_rel, f"namespace {ns} {{\n    public class MiyukiUnityBridge : MiyukiUnityBridgeBase {{}}\n}}\n"),
            (
                urp_rel,
                f"namespace {ns} {{\n    public class MiyukiUrpSetup : MiyukiUrpSetupBase {{\n"
                + (STUDIO_BASELINE_CONSTANTS_SNIPPET + "\n" if proj == "unity-miyuki-studio" else "")
                + "    }\n}\n",
            ),
            (
                rc_rel,
                f"namespace {ns} {{\n    public static class Phase34RenderCapture {{\n"
                "        public static void Capture() => MiyukiRenderCaptureCore.CaptureMotionFilmstrips();\n"
                "    }\n}\n",
            ),
        ]:
            target = p / rel
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text(body, encoding="utf-8")

        pop_rel = parity.SCENE_POPULATOR_PAIR[0] if proj == "unity-miyuki-desktop" else parity.SCENE_POPULATOR_PAIR[1]
        pop_path = p / pop_rel
        pop_path.parent.mkdir(parents=True, exist_ok=True)
        pop_path.write_text(
            f"namespace {ns}\n{{\n    public static class Pop {{\n"
            "        public static void Run() => MiyukiScenePopulatorShared.EvaluateProceduralGestureFrame(\"Idle\");\n"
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


def test_real_repo_passes_parity_with_zero_allowlist_hunks() -> None:
    errors = parity.check_parity(REPO_ROOT)
    assert errors == [], f"Unexpected parity drift in repo: {errors}"
    assert parity.main(["--repo-root", str(REPO_ROOT)]) == 0
    allowlist = json.loads((REPO_ROOT / "tools" / "parity" / "parity_allowlist.json").read_text(encoding="utf-8"))
    assert allowlist.get("allowed_hunks") == {}, f"Expected 0 allowlist hunks after Stage C3, got {allowlist}"


def test_missing_core_base_inheritance_fails(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    studio_urp = tmp_path / "unity-miyuki-studio" / "Assets" / "Scripts" / "MiyukiUrpSetup.cs"
    studio_urp.write_text(
        "namespace JoyfulPascal.Companion\n{\n    public class MiyukiUrpSetup : MonoBehaviour {\n"
        + STUDIO_BASELINE_CONSTANTS_SNIPPET
        + "\n    }\n}\n",
        encoding="utf-8",
    )
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("MiyukiUrpSetup.cs" in e for e in errors)
    assert parity.main(["--repo-root", str(tmp_path), "--allowlist", str(allowlist)]) == 1


def test_studio_baseline_constant_removal_fails(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    studio_urp = tmp_path / "unity-miyuki-studio" / "Assets" / "Scripts" / "MiyukiUrpSetup.cs"
    studio_urp.write_text(
        "namespace JoyfulPascal.Companion { public class MiyukiUrpSetup : MiyukiUrpSetupBase {} }\n",
        encoding="utf-8",
    )
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("Baseline* constants" in e for e in errors)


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


def test_local_procedural_gesture_frame_duplication_fails(tmp_path: Path) -> None:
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


def test_untracked_duplicated_cs_filename_fails(tmp_path: Path) -> None:
    allowlist = _make_synthetic_repo(tmp_path)
    (tmp_path / "unity-miyuki-desktop" / "Assets" / "Scripts" / "AccidentalClone.cs").write_text("class AccidentalClone {}\n", encoding="utf-8")
    (tmp_path / "unity-miyuki-studio" / "Assets" / "Scripts" / "AccidentalClone.cs").write_text("class AccidentalClone {}\n", encoding="utf-8")
    errors = parity.check_parity(tmp_path, allowlist)
    assert any("AccidentalClone.cs" in e for e in errors)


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
