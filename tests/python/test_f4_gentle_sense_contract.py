import hashlib
import json
import re
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "f4_gentle_sense_vectors.json"
CS_CORE_PATH = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "GentleSenseContracts.cs"
KT_ENGINE_PATH = (
    REPO_ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "ai"
    / "GentleSenseEngine.kt"
)


def test_f4_golden_vectors_and_cross_platform_parity():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert doc["schemaVersion"] == 1
    assert doc["feature"] == "F4_Gentle_Sense_Fatigue_Guardian"
    assert doc["constants"]["minVoicedHz"] == 85.0
    assert doc["constants"]["maxVoicedHz"] == 420.0
    assert doc["constants"]["minVoicedFramesForSignal"] == 4
    assert doc["constants"]["minCadenceIntervalsForSignal"] == 6
    assert doc["constants"]["maxWarmthTintDeviation"] == 0.18
    assert len(doc["pitchEstimationVectors"]) >= 3
    assert len(doc["evaluationVectors"]) >= 6

    cs_text = CS_CORE_PATH.read_text(encoding="utf-8")
    kt_text = KT_ENGINE_PATH.read_text(encoding="utf-8")

    # Default masterOptIn == false on both platforms
    assert "public bool masterOptIn = false;" in cs_text
    assert "val masterOptIn: Boolean = false" in kt_text

    # Profile & tier wire tokens match across C# and Kotlin
    for token in ("standard", "wide_cadence", "quiet_minimal", "inactive", "warming_up", "fresh", "mild_drift", "rest_recommended"):
        assert f'"{token}"' in cs_text, f"Missing {token} in GentleSenseContracts.cs"
        assert f'"{token}"' in kt_text, f"Missing {token} in GentleSenseEngine.kt"


def test_f4_preferences_store_contains_zero_telemetry_fields():
    cs_text = CS_CORE_PATH.read_text(encoding="utf-8")
    m = re.search(r"public sealed class GentleSensePreferences\s*\{(.*?)\n    \}", cs_text, re.DOTALL)
    assert m is not None
    body = m.group(1)
    fields = re.findall(r"public\s+([A-Za-z0-9_<>\[\]]+)\s+([A-Za-z0-9_]+)\s*=", body)
    field_names = {name for _, name in fields}
    field_types = {ftype for ftype, _ in fields}
    assert field_types <= {"int", "bool", "string", "float", "long"}, f"Only scalar preference fields allowed: {field_types}"
    assert field_names == {
        "schemaVersion",
        "masterOptIn",
        "vocalProsodyEnabled",
        "cadenceTimestampsEnabled",
        "feedMoodWeatherEnabled",
        "gentleBreakNudgesEnabled",
        "sensitivityProfile",
        "nudgeCooldownMinutes",
        "calibratedF0CvBaseline",
        "calibratedCadenceCvBaseline",
        "updatedAtUtcMs",
    }


def test_f4_protected_workspace_contracts_preserved():
    vrm_path = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki.vrm"
    assert hashlib.sha256(vrm_path.read_bytes()).hexdigest().upper() == "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"

    studio_urp = (REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Scripts" / "MiyukiUrpSetup.cs").read_text(encoding="utf-8")
    assert len(re.findall(r"public const [A-Za-z0-9_.<>]+\s+(Baseline[A-Za-z0-9_]+)\s*=", studio_urp)) == 11

    vm_lines = (
        REPO_ROOT
        / "android-companion-app"
        / "app"
        / "src"
        / "main"
        / "kotlin"
        / "com"
        / "joyfulpascal"
        / "companion"
        / "ui"
        / "main"
        / "MainScreenViewModel.kt"
    ).read_text(encoding="utf-8").splitlines()
    assert len(vm_lines) < 1350, f"MainScreenViewModel.kt exceeded 1350 lines: {len(vm_lines)}"

    scripts_root = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts"
    dll_files = [p for p in scripts_root.rglob("*.cs") if "[DllImport" in p.read_text(encoding="utf-8")]
    assert len(dll_files) == 8, f"Expected strictly 8 Win32 DllImport files (zero new P/Invoke for F4), found {len(dll_files)}"

    ui_root = scripts_root / "UI"
    for cs_file in ui_root.rglob("*.cs"):
        content = cs_file.read_text(encoding="utf-8")
        assert "DllImport" not in content
        assert "async void" not in content
        if cs_file.name != "DesktopUiTheme.cs":
            line_count = len(content.splitlines())
            assert line_count < 700, f"{cs_file.name}: {line_count} >= 700"
            if cs_file.parent.name == "Controllers" or cs_file.name == "DesktopCompanionUi.cs":
                assert line_count < 650, f"{cs_file.name}: {line_count} >= 650"
