"""
Round S4 verification tests:
- ARC-02: Shared BridgeCleanCaptureHelper / BridgePoseFreezeHelper extraction + Android MainScreenViewModel delegate split
- ARC-04: Repository hygiene (.gitattributes + check_repo_hygiene.py)
- ARC-05: ChatAndMemoryStore SQLite / decode error logging (no silent swallowed runCatching)
- ARC-06: Android versionCode=30000 / versionName="3.0.0", root README.md links, THIRD_PARTY_NOTICES.md license matrix, VOICEVOX UI credit notice
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
PARITY_DIR = REPO_ROOT / "tools" / "parity"
if str(PARITY_DIR) not in sys.path:
    sys.path.insert(0, str(PARITY_DIR))

import check_repo_hygiene  # noqa: E402


def test_arc06_android_version_parity_readme_links_and_third_party_notices() -> None:
    # 1. Android versionCode & versionName aligned with v3.0.0
    gradle_text = (REPO_ROOT / "android-companion-app/app/build.gradle.kts").read_text(encoding="utf-8")
    assert "?: 30000)" in gradle_text, "Android default versionCode must be 30000 for v3.0.0"
    assert '?: "3.0.0")' in gradle_text, 'Android default versionName must be "3.0.0"'

    # 2. Root README.md exists and all relative markdown links resolve to existing files
    readme_path = REPO_ROOT / "README.md"
    assert readme_path.is_file(), "Root README.md must exist"
    readme_text = readme_path.read_text(encoding="utf-8")
    for required_doc in ("PROJECT.md", "TEST_INFRA.md", "THIRD_PARTY_NOTICES.md", "Setup Wizard"):
        assert required_doc in readme_text, f"README.md missing reference to {required_doc}"

    for label, target in re.findall(r"\[([^\]]+)\]\(([^)]+)\)", readme_text):
        if target.startswith(("http://", "https://", "#")):
            continue
        resolved = (REPO_ROOT / target).resolve()
        assert resolved.exists(), f"Broken relative link in README.md: [{label}]({target})"

    # 3. THIRD_PARTY_NOTICES.md covers all required third-party licenses & notices
    notices_path = REPO_ROOT / "THIRD_PARTY_NOTICES.md"
    assert notices_path.is_file(), "THIRD_PARTY_NOTICES.md must exist"
    notices_text = notices_path.read_text(encoding="utf-8")
    for token in (
        "Three.js",
        "r170",
        "@pixiv/three-vrm",
        "UniVRM",
        "Plus Jakarta Sans",
        "Noto Sans JP",
        "VOICEVOX",
        "LGPL v3",
        "Hunyuan3D-2.1",
        "Community License",
        "RTMW3D-x",
        "shiba_miyuki.vrm",
    ):
        assert token in notices_text, f"THIRD_PARTY_NOTICES.md missing required license/notice entry: {token}"

    # 4. Optional VOICEVOX credit notice surfaced in OBS Virtual Camera UI
    ui_vcam_text = (
        REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/UI/Builders/StudioRelease30DBuilder.cs"
    ).read_text(encoding="utf-8")
    assert "VOICEVOX Credit Notice" in ui_vcam_text


def test_arc02_arc04_arc05_decomposition_logging_and_repo_hygiene() -> None:
    # ARC-02: Shared Bridge helpers exist and are used by consolidated Core MiyukiUnityBridgeBase
    core_rt = REPO_ROOT / "packages-shared/com.joyfulpascal.miyuki.core/Runtime"
    assert (core_rt / "BridgeCleanCaptureHelper.cs").is_file()
    assert (core_rt / "BridgePoseFreezeHelper.cs").is_file()
    base_bridge = (core_rt / "MiyukiUnityBridgeBase.cs").read_text(encoding="utf-8")
    assert "BridgeCleanCaptureHelper." in base_bridge, "MiyukiUnityBridgeBase must delegate to BridgeCleanCaptureHelper"
    assert "BridgePoseFreezeHelper." in base_bridge, "MiyukiUnityBridgeBase must delegate to BridgePoseFreezeHelper"

    desktop_bridge = (REPO_ROOT / "unity-miyuki-desktop/Assets/Scripts/Avatar/MiyukiUnityBridge.cs").read_text(encoding="utf-8")
    studio_bridge = (REPO_ROOT / "unity-miyuki-studio/Assets/Scripts/MiyukiUnityBridge.cs").read_text(encoding="utf-8")
    for name, src in (("Desktop", desktop_bridge), ("Studio", studio_bridge)):
        assert "class MiyukiUnityBridge : MiyukiUnityBridgeBase" in src, f"{name} MiyukiUnityBridge must inherit MiyukiUnityBridgeBase"

    # ARC-02: MainScreenViewModel split into focused state delegates
    vm_dir = REPO_ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main"
    for delegate_file in ("StudyCoachDelegate.kt", "CreativeAndPackDelegate.kt", "RosterAndDanceDelegate.kt"):
        assert (vm_dir / delegate_file).is_file(), f"Missing extracted ViewModel delegate: {delegate_file}"
    vm_lines = (vm_dir / "MainScreenViewModel.kt").read_text(encoding="utf-8").splitlines()
    assert len(vm_lines) < 1550, f"Expected MainScreenViewModel.kt to shrink below 1550 lines, got {len(vm_lines)}"

    # ARC-05: ChatAndMemoryStore logs writableDatabase / decode exceptions instead of silent runCatching
    chat_store = (
        REPO_ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/data/ChatAndMemoryStore.kt"
    ).read_text(encoding="utf-8")
    assert "openWritableDbOrNull(" in chat_store
    assert "runCatching { dbHelper.writableDatabase }" not in chat_store

    # ARC-04: Repo hygiene guard passes cleanly
    hygiene_errors = check_repo_hygiene.check_hygiene(REPO_ROOT)
    assert hygiene_errors == [], f"Repo hygiene check failed: {hygiene_errors}"
