"""
Contract & Architecture Verification Tests for Round 3 (#4 / U15):
Zero-Copy Alpha Virtual Camera 2.0 (Spout2/DX11 & Split Audio Stems).
"""

from __future__ import annotations

import json
import re
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "u15_vcam_audio_stems_vectors.json"
DESKTOP_SCRIPTS = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts"
WIN32_DIR = DESKTOP_SCRIPTS / "Platform" / "Win32"
UI_DIR = DESKTOP_SCRIPTS / "UI"
SHARED_CORE = REPO_ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime"


def _load_golden() -> dict:
    return json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))


def test_u15_golden_vectors_structure():
    g = _load_golden()
    assert g["schemaVersion"] == 1
    assert set(g["resolutionPresets"].keys()) == {"720p24", "1080p60", "1440p60", "4K60"}
    assert g["resolutionPresets"]["4K60"] == {"width": 3840, "height": 2160, "fps": 60}
    assert g["spout2Protocol"]["sharedTextureInfoBytes"] == 280
    assert g["spout2Protocol"]["senderNameSlotBytes"] == 256
    assert g["spout2Protocol"]["maxSenders"] == 256
    assert g["audioStems"]["canonicalStems"] == ["Voice", "Singing", "Music", "Ambience"]
    assert g["securityAndArchitectureLocks"]["allowUnsafeCode"] is False
    assert g["securityAndArchitectureLocks"]["win32DllImportFileCount"] == 8
    assert g["securityAndArchitectureLocks"]["uiDllImportCount"] == 0


def test_u15_win32_pinvoke_isolation_and_zero_unsafe():
    g = _load_golden()
    expected_win32 = g["securityAndArchitectureLocks"]["win32DllImportFileCount"]

    # Every desktop asmdef must keep allowUnsafeCode == false
    for asmdef in DESKTOP_SCRIPTS.rglob("*.asmdef"):
        data = json.loads(asmdef.read_text(encoding="utf-8"))
        assert data.get("allowUnsafeCode") is False, f"{asmdef.name} enabled unsafe code!"

    # Every DllImport under Desktop Scripts must reside strictly in Platform/Win32/ with System32 search path
    win32_dir_resolved = WIN32_DIR.resolve()
    dllimport_files = []
    for cs in DESKTOP_SCRIPTS.rglob("*.cs"):
        src = cs.read_text(encoding="utf-8", errors="ignore")
        if "[DllImport" in src or "DllImport(" in src:
            resolved = cs.resolve()
            assert win32_dir_resolved in resolved.parents, f"DllImport outside Platform/Win32/: {cs}"
            assert "DllImportSearchPath.System32" in src, f"Missing System32 DllImportSearchPath in {cs.name}"
            dllimport_files.append(cs.name)

    assert len(dllimport_files) == expected_win32, f"Expected {expected_win32} Win32 P/Invoke files, got {sorted(dllimport_files)}"
    assert "Win32SpoutDx11TextureSink.cs" in dllimport_files
    assert "Win32AudioStemSink.cs" in dllimport_files

    # Zero DllImport and zero C# unsafe declarations/blocks in UI/**
    for cs in UI_DIR.rglob("*.cs"):
        src = cs.read_text(encoding="utf-8", errors="ignore")
        assert "DllImport" not in src, f"DllImport forbidden in UI file: {cs}"
        assert not re.search(r"\bunsafe\s+(?:struct|class|void|static|int|bool|byte|float|double|public|private|internal|protected|\{)", src), f"unsafe keyword forbidden in UI file: {cs}"


def test_u15_spout_and_audio_files_exist_and_avoid_unsafe():
    spout_cs = WIN32_DIR / "Win32SpoutDx11TextureSink.cs"
    audio_sink_cs = WIN32_DIR / "Win32AudioStemSink.cs"
    tap_cs = DESKTOP_SCRIPTS / "Services" / "Voice" / "MiyukiAudioStemTap.cs"
    router_cs = DESKTOP_SCRIPTS / "Services" / "Voice" / "AudioStemRoutingService.cs"

    for p in (spout_cs, audio_sink_cs, tap_cs, router_cs):
        assert p.is_file(), f"Missing U15 implementation file: {p}"
        src = p.read_text(encoding="utf-8")
        assert not re.search(r"\bunsafe\s+(struct|class|void|static|int|bool)\b", src), f"unsafe block found in {p.name}"

    spout_src = spout_cs.read_text(encoding="utf-8")
    assert "SpoutSenderNames" in spout_src
    assert "ActiveSenderName" in spout_src
    assert "_SpoutAccessMutex" in spout_src
    assert "9B7E4E00-342C-4106-A19F-4F2704F689F0" in spout_src.upper()

    tap_src = tap_cs.read_text(encoding="utf-8")
    assert "OnAudioFilterRead" in tap_src
    # Ensure OnAudioFilterRead does not allocate arrays/lists or take locks
    m = re.search(r"void\s+OnAudioFilterRead\s*\([^)]*\)\s*\{(.*?)\n        \}", tap_src, re.DOTALL)
    assert m is not None, "Could not locate OnAudioFilterRead body in MiyukiAudioStemTap.cs"
    body = m.group(1)
    assert "new " not in body, "OnAudioFilterRead must be strictly zero-allocation!"
    assert "lock (" not in body and "lock(" not in body, "OnAudioFilterRead must be strictly lock-free!"
