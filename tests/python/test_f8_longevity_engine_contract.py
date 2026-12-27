"""Contract tests for Round 1 (#37 / F8 — Miyuki Longevity Engine)."""

import json
import pathlib
import re

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "f8_longevity_engine_vectors.json"


def _load_golden():
    return json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))


def test_f8_golden_vectors_structure_and_desktop_contracts():
    golden = _load_golden()
    assert golden["featureCode"] == "F8"

    contracts_cs = (
        REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/Core/Contracts/LongevityEngineContracts.cs"
    ).read_text(encoding="utf-8")
    service_cs = (
        REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/Services/AI/MiyukiLongevityService.cs"
    ).read_text(encoding="utf-8")

    for profile in golden["kvQuantProfiles"]:
        assert profile["mode"] in contracts_cs
        assert f'"{profile["kvQuant"]}"' in contracts_cs

    for tier in golden["desktopPowerTiers"]:
        assert tier["tier"] in contracts_cs

    assert "EvaluateColdHibernationTrigger" in contracts_cs
    assert "EnterColdHibernationAsync" in service_cs
    assert "WakeFromColdHibernation" in service_cs
    assert "ICoalescedStorageControl" in contracts_cs
    assert "IWin32LongevityProbe" in contracts_cs


def test_f8_win32_file_count_and_system32_guardrail():
    win32_dir = REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/Platform/Win32"
    dll_files = []
    for p in sorted(win32_dir.glob("*.cs")):
        lines = p.read_text(encoding="utf-8").splitlines()
        has_dll = False
        for i, line in enumerate(lines):
            if "[DllImport(" in line:
                has_dll = True
                assert i > 0, f"Missing System32 attribute before DllImport in {p.name}"
                assert (
                    lines[i - 1].strip() == "[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]"
                ), f"Line immediately before [DllImport( in {p.name}:{i+1} must be System32 search path"
        if has_dll:
            dll_files.append(p.name)
    assert len(dll_files) == 8, f"Expected exactly 8 Win32 DllImport files, found {len(dll_files)}: {dll_files}"


def test_f8_android_and_js_eco_alignment_and_caps():
    golden = _load_golden()
    vm_lines = len(
        (
            REPO_ROOT
            / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt"
        )
        .read_text(encoding="utf-8")
        .splitlines()
    )
    assert vm_lines < 1350, f"MainScreenViewModel.kt should have >110 lines headroom after extraction (got {vm_lines})"

    chat_store = (
        REPO_ROOT
        / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/data/ChatAndMemoryStore.kt"
    ).read_text(encoding="utf-8")
    assert "enableWriteAheadLogging()" in chat_store
    assert 'SQLITE_SYNCHRONOUS_MODE = "NORMAL"' in chat_store
    assert f"SQLITE_WAL_AUTOCHECKPOINT_PAGES = {golden['storageLongevityContract']['androidWalAutoCheckpointPages']}" in chat_store
    assert "checkpointDatabaseWal" in chat_store

    bridge_js = (
        REPO_ROOT / "android-companion-app/app/src/main/assets/viewer/src/bridge.js"
    ).read_text(encoding="utf-8")
    anim_js = (
        REPO_ROOT / "android-companion-app/app/src/main/assets/viewer/src/animationLoop.js"
    ).read_text(encoding="utf-8")
    assert "springBoneStride" in bridge_js
    assert "splatSortStride" in bridge_js
    assert "shouldRunStridedTask" in anim_js

    # Verify UI file line caps & zero DllImport / async void
    ui_dir = REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/UI"
    for p in ui_dir.rglob("*.cs"):
        txt = p.read_text(encoding="utf-8")
        n = len(txt.splitlines())
        assert "DllImport" not in txt, f"DllImport forbidden in {p.name}"
        if p.name != "DesktopUiTheme.cs":
            assert n < 700, f"{p.name} has {n} lines (must be < 700)"
        if p.parent.name == "Controllers" or p.name == "DesktopCompanionUi.cs":
            assert n < 650, f"{p.name} has {n} lines (must be < 650)"
        assert not re.search(r"\basync\s+void\b", txt), f"async void forbidden in {p.name}"
