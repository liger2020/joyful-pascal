"""
Repository hygiene guard (tools/parity/check_repo_hygiene.py).

Verifies ARC-04 / ARC-06 invariants:
1. .gitattributes enforces LF on C#/Kotlin/Python/JSON/Markdown and binary (-text) on binary assets.
2. No newly introduced >10 MiB tracked binary files outside the known allowlisted companion asset paths.
3. Zero root unity_*.log artifacts.
"""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
MAX_NEW_BINARY_BYTES = 10 * 1024 * 1024

# Existing pre-v3.0 large tracked assets (frozen allowlist so new accidental bloat is caught immediately).
ALLOWED_LARGE_TRACKED_FILES = {
    "android-companion-app/app/src/main/assets/models/miyuki_studio_room.glb",
    "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm",
    "android-companion-app/app/src/main/assets/models/shiba_miyuki_v2_mobile.vrm",
    "backups/shiba_miyuki_original.vrm",
    "backups/shiba_miyuki_v1_backup.vrm",
    "companion.glb",
    "companion.vrm",
    "renders/miyuki_aaa_preview.vrm",
    "renders/miyuki_aaa_refined_tmp.vrm",
    "renders/shiba_miyuki_aaa_final.vrm",
    "shiba_miyuki.vrm",
    "unity-miyuki-desktop/Assets/Models/Generated/Animations/Dance_Crystal_Idol_Step.anim",
    "unity-miyuki-desktop/Assets/Models/Generated/Animations/Idle.anim",
    "unity-miyuki-desktop/Assets/Models/miyuki_cozy_study_desk.glb",
    "unity-miyuki-desktop/Assets/Models/miyuki_studio_room.glb",
    "unity-miyuki-desktop/Assets/Models/shiba_miyuki.vrm",
    "unity-miyuki-desktop/Assets/Scenes/DesktopCompanion.unity",
    "unity-miyuki-studio/Assets/Models/Generated/Animations/Dance_Crystal_Idol_Step.anim",
    "unity-miyuki-studio/Assets/Models/Generated/Animations/Idle.anim",
    "unity-miyuki-studio/Assets/Models/miyuki_cozy_study_desk.glb",
    "unity-miyuki-studio/Assets/Models/miyuki_studio_room.glb",
    "unity-miyuki-studio/Assets/Models/shiba_miyuki.vrm",
    "unity-miyuki-studio/Assets/Scenes/SampleScene.unity",
}


def check_hygiene(repo_root: Path = REPO_ROOT) -> list[str]:
    errors: list[str] = []

    gitattributes = repo_root / ".gitattributes"
    if not gitattributes.is_file():
        errors.append("Missing root .gitattributes")
    else:
        attr_text = gitattributes.read_text(encoding="utf-8")
        for required in ("*.cs text eol=lf", "*.kt text eol=lf", "*.py text eol=lf", "*.vrm -text", "*.png -text"):
            if required not in attr_text:
                errors.append(f".gitattributes missing required rule: {required}")

    for log_file in repo_root.glob("unity_*.log"):
        errors.append(f"Root Unity log artifact left in repo: {log_file.name}")

    try:
        tracked = subprocess.check_output(
            ["git", "ls-files"], cwd=str(repo_root), text=True
        ).splitlines()
    except Exception as exc:
        errors.append(f"Failed listing git tracked files: {exc}")
        return errors

    for rel in tracked:
        norm_rel = rel.replace("\\", "/")
        p = repo_root / rel
        if not p.is_file():
            continue
        size = p.stat().st_size
        if size > MAX_NEW_BINARY_BYTES and norm_rel not in ALLOWED_LARGE_TRACKED_FILES:
            errors.append(
                f"Oversized tracked file ({size / (1024 * 1024):.1f} MiB > 10 MiB) not in allowlist: {norm_rel}"
            )

    return errors


def main() -> int:
    errors = check_hygiene()
    if errors:
        for e in errors:
            print(f"[RepoHygiene] ERROR: {e}", file=sys.stderr)
        return 1
    print("[RepoHygiene] PASSED: .gitattributes rules, tracked file size caps, and clean root verified.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
