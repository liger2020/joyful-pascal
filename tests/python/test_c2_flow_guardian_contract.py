import json
import re
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "c2_flow_guardian_vectors.json"
CS_CONTRACT = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "DeepWorkFlowGuardianContracts.cs"
KT_CONTRACT = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "kotlin" / "com" / "joyfulpascal" / "companion" / "ai" / "DeepWorkFlowGuardianEngine.kt"


def test_c2_golden_vectors_and_constants_parity():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["schemaVersion"] == 1
    assert data["feature"] == "C2_Deep_Work_Flow_Guardian"
    assert len(data["allowlistVectors"]) >= 5
    assert len(data["evaluationVectors"]) >= 6

    cs_src = CS_CONTRACT.read_text(encoding="utf-8")
    kt_src = KT_CONTRACT.read_text(encoding="utf-8")

    # Verify exact shared constants on C# & Kotlin
    assert "ShieldEnterThreshold = 0.56f" in cs_src
    assert "SHIELD_ENTER_THRESHOLD = 0.56f" in kt_src
    assert "CalmRecoveryEnterThreshold = 0.78f" in cs_src
    assert "CALM_RECOVERY_ENTER_THRESHOLD = 0.78f" in kt_src
    assert "ReleaseExitThreshold = 0.36f" in cs_src
    assert "RELEASE_EXIT_THRESHOLD = 0.36f" in kt_src
    assert "MaxWarmthTintDeviation = 0.18f" in cs_src
    assert "MAX_WARMTH_TINT_DEVIATION = 0.18f" in kt_src
    assert "MinAmbientHearthIntervalSeconds = 0.10" in cs_src
    assert "MIN_AMBIENT_HEARTH_INTERVAL_SECONDS = 0.10" in kt_src


def test_c2_preferences_never_persist_armed_or_window_titles():
    cs_src = CS_CONTRACT.read_text(encoding="utf-8")
    m = re.search(r"public sealed class FlowGuardianPreferences\s*\{(.*?)\n    \}", cs_src, re.S)
    assert m, "FlowGuardianPreferences class not found"
    body = m.group(1)
    fields = re.findall(r"^\s*public\s+(?!const\b|static\b)[\w<>?]+\s+(\w+)\s*(?:=|;)", body, re.M)
    expected = {
        "schemaVersion",
        "allowedProcesses",
        "useGitBuildLogsConsent",
        "useCalendarConsent",
        "useGentleSenseFatigue",
        "autoSipTeaOnRecovery",
        "autoSoftenSoundscape",
        "ambientHearthEnabled",
        "ambientHearthHost",
        "ambientHearthPort",
        "ambientHearthPinnedCertSha256",
        "updatedAtUtcMs",
    }
    assert set(fields) == expected, f"Unexpected persisted fields in FlowGuardianPreferences: {set(fields) ^ expected}"
    assert "ambientHearthEnabled = false" in body
    assert "useGitBuildLogsConsent = false" in body
    assert "useCalendarConsent = false" in body


def test_c2_widget_snapshot_has_zero_pii_fields():
    cs_src = CS_CONTRACT.read_text(encoding="utf-8")
    m = re.search(r"public sealed class FlowShieldWidgetSnapshot\s*\{(.*?)\n    \}", cs_src, re.S)
    assert m, "FlowShieldWidgetSnapshot class not found"
    fields = re.findall(r"^\s*public\s+(?!const\b|static\b)[\w<>?]+\s+(\w+)\s*(?:=|;)", m.group(1), re.M)
    assert set(fields) == {
        "schemaVersion",
        "isShieldActive",
        "stateWire",
        "protectedStreakMinutes",
        "shieldReasonLabel",
        "updatedAtUtcMs",
    }
