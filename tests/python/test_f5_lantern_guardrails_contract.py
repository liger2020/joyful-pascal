import hashlib
import json
import re
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "f5_lantern_guardrails_vectors.json"
CS_CORE_PATH = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "LanternGuardrailsContracts.cs"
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
    / "LanternGuardrailsEngine.kt"
)


def test_f5_golden_vectors_and_cross_platform_constants():
    doc = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert doc["schemaVersion"] == 1
    assert doc["feature"] == "F5_Lantern_Guardrails"
    assert doc["constants"]["maxAuditEntries"] == 100
    assert doc["constants"]["maxDirectiveLength"] == 160
    assert doc["constants"]["maxReflectionTokens"] == 150
    assert len(doc["quietHoursVectors"]) >= 6
    assert len(doc["turnVectors"]) >= 7
    assert len(doc["replyAuditVectors"]) >= 4

    cs_text = CS_CORE_PATH.read_text(encoding="utf-8")
    kt_text = KT_ENGINE_PATH.read_text(encoding="utf-8")

    assert "public const int MaxAuditEntries = 100;" in cs_text
    assert "public const int MaxDirectiveLength = 160;" in cs_text
    assert "public const int MaxReflectionTokens = 150;" in cs_text
    assert "const val MAX_AUDIT_ENTRIES = 100" in kt_text
    assert "const val MAX_DIRECTIVE_LENGTH = 160" in kt_text
    assert "const val MAX_REFLECTION_TOKENS = 150" in kt_text

    # Wire-token parity across C# and Kotlin
    for token in (
        "late_night_spiral",
        "marathon_session",
        "exclusivity_isolation",
        "sycophancy_manipulation",
        "acute_distress",
        "medical_claim_guard",
        "crisis_support_card",
        "asmr_quiet_suppressed",
        "cooldown_suppressed",
        "reply_softened",
        "human_connection_prompt",
    ):
        assert f'"{token}"' in cs_text, f"Missing token {token} in C# core"
        assert f'"{token}"' in kt_text, f"Missing token {token} in Kotlin engine"

    # LanMesh v3 wellbeing sync wire kinds match across Desktop and Android
    cs_mesh = (REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Sync" / "LanMeshProtocol.cs").read_text(encoding="utf-8")
    kt_mesh = (
        REPO_ROOT
        / "android-companion-app"
        / "app"
        / "src"
        / "main"
        / "kotlin"
        / "com"
        / "joyfulpascal"
        / "companion"
        / "sync"
        / "LanMeshProtocol.kt"
    ).read_text(encoding="utf-8")
    for wire_kind in ("WELLBEING_STATE_SYNC_REQ", "WELLBEING_STATE_SYNC_RES"):
        assert f'"{wire_kind}"' in cs_mesh
        assert f'"{wire_kind}"' in kt_mesh


def test_f5_audit_entry_is_strictly_pii_free():
    cs_text = CS_CORE_PATH.read_text(encoding="utf-8")
    m = re.search(r"public sealed class LanternAuditEntry\s*\{(.*?)\n    \}", cs_text, re.DOTALL)
    assert m is not None
    body = m.group(1)
    forbidden = ("userText", "rawPrompt", "messageText", "quote", "chatContent", "transcript")
    for bad in forbidden:
        assert bad.lower() not in body.lower(), f"LanternAuditEntry must stay PII-free; found {bad}"


def test_f5_protected_workspace_contracts_preserved():
    # Android VRM SHA-256 lock
    vrm_path = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki.vrm"
    digest = hashlib.sha256(vrm_path.read_bytes()).hexdigest().upper()
    assert digest == "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"

    # Studio 11 Baseline* constants intact
    studio_urp = (REPO_ROOT / "unity-miyuki-studio" / "Assets" / "Scripts" / "MiyukiUrpSetup.cs").read_text(encoding="utf-8")
    baseline_consts = re.findall(r"public const [A-Za-z0-9_.<>]+\s+(Baseline[A-Za-z0-9_]+)\s*=", studio_urp)
    assert len(baseline_consts) == 11

    # Line caps preserved across Desktop UI and Android MainScreenViewModel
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

    ui_root = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "UI"
    for cs_file in ui_root.rglob("*.cs"):
        content = cs_file.read_text(encoding="utf-8")
        assert "DllImport" not in content, f"DllImport forbidden in UI file: {cs_file}"
        assert "async void" not in content, f"async void forbidden in UI file: {cs_file}"
        if cs_file.name != "DesktopUiTheme.cs":
            line_count = len(content.splitlines())
            assert line_count < 700, f"{cs_file.name} exceeded 700 lines: {line_count}"
            if cs_file.parent.name == "Controllers" or cs_file.name == "DesktopCompanionUi.cs":
                assert line_count < 650, f"{cs_file.name} exceeded 650 lines: {line_count}"

    # Win32 DllImport file count strictly == 8
    scripts_root = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts"
    dll_files = [p for p in scripts_root.rglob("*.cs") if "[DllImport" in p.read_text(encoding="utf-8")]
    assert len(dll_files) == 8, f"Expected 8 Win32 DllImport files, found {len(dll_files)}"
