"""Desktop / Studio cross-project parity guard (tools/parity/check_parity.py).

Verifies:
1. Shared core package files are not duplicated back into Desktop/Studio Assets,
   and both Packages/manifest.json reference com.joyfulpascal.miyuki.core.
2. Binary & shader SHA-256 parity across Desktop and Studio:
   - Animation GLBs, Desk & Room GLBs, Desktop/Studio VRM, HDRI EXRs
   - SpecMasks (Assets/Resources/Textures/SpecMasks/*.png)
   - Authored stage textures (Assets/Art/Stages/**/*.png)
   - Shared Shaders (packages-shared/com.joyfulpascal.miyuki.core/Shaders/ + any local Assets/Shaders/)
3. Consolidated Core Architecture Parity (Stage C3 P1.1 & P1.2):
   - Core Runtime hosts MiyukiUnityBridgeBase.cs & MiyukiUrpSetupBase.cs.
   - Core Editor hosts MiyukiScenePopulatorShared.cs (with EvaluateProceduralGestureFrame)
     & MiyukiRenderCaptureCore.cs.
   - Desktop & Studio MiyukiUnityBridge.cs inherit from MiyukiUnityBridgeBase.
   - Desktop & Studio MiyukiUrpSetup.cs inherit from MiyukiUrpSetupBase, and Studio
     preserves all 11 canonical Baseline* constants verbatim.
   - Desktop & Studio Phase34RenderCapture.cs delegate to MiyukiRenderCaptureCore.
   - DesktopScenePopulator.cs & MiyukiScenePopulator.cs delegate to MiyukiScenePopulatorShared
     and do not re-duplicate EvaluateProceduralGestureFrame locally.
   - Zero untracked same-name C# files exist in both Desktop and Studio Assets/.
"""

from __future__ import annotations

import argparse
import difflib
import hashlib
import json
import re
import sys
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple


REPO_ROOT = Path(__file__).resolve().parent.parent.parent
DEFAULT_ALLOWLIST = Path(__file__).resolve().parent / "parity_allowlist.json"

CORE_PACKAGE_REF = "file:../../packages-shared/com.joyfulpascal.miyuki.core"

BINARY_PARITY_PATHS = [
    "Assets/Models/miyuki_mellow_animations.glb",
    "Assets/Models/miyuki_dance_animations.glb",
    "Assets/Models/miyuki_cozy_study_desk.glb",
    "Assets/Models/miyuki_modern_loft.glb",
    "Assets/Models/miyuki_cafe_window.glb",
    "Assets/Models/miyuki_night_balcony.glb",
    "Assets/Models/miyuki_studio_room.glb",
    "Assets/Models/shiba_miyuki.vrm",
    "Assets/Resources/HDRI/HDRI_Morning_Clear.exr",
    "Assets/Resources/HDRI/HDRI_Noon_Daylight.exr",
    "Assets/Resources/HDRI/HDRI_Sunset_Golden.exr",
    "Assets/Resources/HDRI/HDRI_Night_CitySky.exr",
    "Assets/Resources/HDRI/HDRI_Midnight_Neon.exr",
]

# Legacy duplicated C# pairs: all 5 original pairs have been consolidated into
# packages-shared/com.joyfulpascal.miyuki.core (Stage C2 P0.1 + Stage C3 P1.1/P1.2).
DUPLICATED_CS_PAIRS: List[Tuple[str, str]] = []

# Thin concrete project wrappers that intentionally keep identical filenames across
# Desktop & Studio to preserve Unity scene script GUIDs and project menu items.
CONSOLIDATED_WRAPPER_PAIRS: List[Tuple[str, str, str]] = [
    (
        "Assets/Scripts/Avatar/MiyukiUnityBridge.cs",
        "Assets/Scripts/MiyukiUnityBridge.cs",
        r"class\s+MiyukiUnityBridge\s*:\s*MiyukiUnityBridgeBase\b",
    ),
    (
        "Assets/Scripts/Avatar/MiyukiUrpSetup.cs",
        "Assets/Scripts/MiyukiUrpSetup.cs",
        r"class\s+MiyukiUrpSetup\s*:\s*MiyukiUrpSetupBase\b",
    ),
    (
        "Assets/Editor/Phase34RenderCapture.cs",
        "Assets/Editor/Phase34RenderCapture.cs",
        r"\bMiyukiRenderCaptureCore\.",
    ),
]

SCENE_POPULATOR_PAIR = (
    "Assets/Editor/DesktopScenePopulator.cs",
    "Assets/Editor/MiyukiScenePopulator.cs",
)

REQUIRED_CORE_CONSOLIDATED_FILES = [
    "Runtime/MiyukiUnityBridgeBase.cs",
    "Runtime/MiyukiUrpSetupBase.cs",
    "Editor/MiyukiScenePopulatorShared.cs",
    "Editor/MiyukiRenderCaptureCore.cs",
]

STUDIO_URP_BASELINE_CONSTANT_COUNT = 11


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def normalize_cs_lines(text: str) -> List[str]:
    out: List[str] = []
    for raw in text.splitlines():
        s = re.sub(r"\s+", " ", raw).strip()
        if not s:
            continue
        if re.match(r"^namespace\s+JoyfulPascal\.", s):
            s = "namespace <NS>"
        elif re.match(r"^using\s+JoyfulPascal\.(Desktop|Companion)\b.*;$", s):
            continue
        out.append(s)
    return out


def hunk_signature(desktop_lines: Sequence[str], studio_lines: Sequence[str]) -> str:
    payload = "\n".join(desktop_lines) + "\n===VS===\n" + "\n".join(studio_lines)
    return hashlib.sha256(payload.encode("utf-8")).hexdigest()[:16]


def compute_diff_hunks(a: Sequence[str], b: Sequence[str]) -> List[dict]:
    sm = difflib.SequenceMatcher(None, a, b, autojunk=False)
    hunks: List[dict] = []
    for tag, i1, i2, j1, j2 in sm.get_opcodes():
        if tag == "equal":
            continue
        d_lines = list(a[i1:i2])
        s_lines = list(b[j1:j2])
        hunks.append(
            {
                "tag": tag,
                "sig": hunk_signature(d_lines, s_lines),
                "desktop_range": [i1 + 1, i2],
                "studio_range": [j1 + 1, j2],
                "desktop": d_lines,
                "studio": s_lines,
            }
        )
    return hunks


def extract_method_block(text: str, method_signature_token: str) -> Optional[str]:
    idx = text.find(method_signature_token)
    if idx < 0:
        return None
    brace_start = text.find("{", idx)
    if brace_start < 0:
        return None
    depth = 0
    for pos in range(brace_start, len(text)):
        ch = text[pos]
        if ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return text[idx : pos + 1]
    return None


def _collect_asset_cs_names(assets_dir: Path) -> Dict[str, List[Path]]:
    found: Dict[str, List[Path]] = {}
    for p in sorted(assets_dir.rglob("*.cs")):
        found.setdefault(p.name, []).append(p)
    return found


def check_parity(repo_root: Path = REPO_ROOT, allowlist_path: Optional[Path] = None) -> List[str]:
    errors: List[str] = []
    desktop_root = repo_root / "unity-miyuki-desktop"
    studio_root = repo_root / "unity-miyuki-studio"
    core_pkg = repo_root / "packages-shared" / "com.joyfulpascal.miyuki.core"

    if allowlist_path is None:
        allowlist_path = repo_root / "tools" / "parity" / "parity_allowlist.json"

    if not allowlist_path.exists():
        return [f"Missing allowlist file: {allowlist_path}"]

    allowlist = json.loads(allowlist_path.read_text(encoding="utf-8"))
    allowed_hunks: Dict[str, List[dict]] = allowlist.get("allowed_hunks", {})
    allowed_shader_diffs = set(allowlist.get("allowed_shader_diffs", []))

    # 1. Core package lock: manifest references + no duplicate copies inside Assets/
    for proj_name, proj_dir in [("desktop", desktop_root), ("studio", studio_root)]:
        manifest = proj_dir / "Packages" / "manifest.json"
        if not manifest.exists():
            errors.append(f"Missing {manifest}")
        else:
            deps = json.loads(manifest.read_text(encoding="utf-8")).get("dependencies", {})
            if deps.get("com.joyfulpascal.miyuki.core") != CORE_PACKAGE_REF:
                errors.append(
                    f"{proj_name} Packages/manifest.json missing com.joyfulpascal.miyuki.core={CORE_PACKAGE_REF}"
                )

    if core_pkg.exists():
        core_files = {p.name for p in core_pkg.rglob("*") if p.is_file() and p.suffix in (".cs", ".shader", ".hlsl")}
        for proj_name, proj_dir in [("desktop", desktop_root), ("studio", studio_root)]:
            assets_dir = proj_dir / "Assets"
            for p in assets_dir.rglob("*"):
                if p.is_file() and p.name in core_files:
                    errors.append(
                        f"Duplicate of core-package file {p.name} found in {proj_name}: {p.relative_to(repo_root)}"
                    )
        for req_rel in REQUIRED_CORE_CONSOLIDATED_FILES:
            if not (core_pkg / req_rel).is_file():
                errors.append(f"Missing consolidated core file: packages-shared/com.joyfulpascal.miyuki.core/{req_rel}")
    else:
        errors.append(f"Missing core package directory: {core_pkg}")

    # 2. Binary parity (GLBs + VRM + HDRIs)
    for rel in BINARY_PARITY_PATHS:
        dp = desktop_root / rel
        sp = studio_root / rel
        if not dp.exists() or not sp.exists():
            errors.append(f"Missing parity binary {rel}: desktop={dp.exists()} studio={sp.exists()}")
        elif sha256_file(dp) != sha256_file(sp):
            errors.append(f"SHA-256 mismatch for {rel}: desktop={sha256_file(dp)[:16]} studio={sha256_file(sp)[:16]}")

    # 3. SpecMasks parity
    d_spec_dir = desktop_root / "Assets" / "Resources" / "Textures" / "SpecMasks"
    s_spec_dir = studio_root / "Assets" / "Resources" / "Textures" / "SpecMasks"
    d_specs = {p.name: p for p in sorted(d_spec_dir.glob("*.png"))} if d_spec_dir.exists() else {}
    s_specs = {p.name: p for p in sorted(s_spec_dir.glob("*.png"))} if s_spec_dir.exists() else {}
    if not d_specs:
        errors.append(f"No SpecMasks found in {d_spec_dir}")
    for name in sorted(set(d_specs) | set(s_specs)):
        if name not in d_specs or name not in s_specs:
            errors.append(f"SpecMask missing on one side: {name} (desktop={name in d_specs}, studio={name in s_specs})")
        elif sha256_file(d_specs[name]) != sha256_file(s_specs[name]):
            errors.append(f"SpecMask SHA-256 mismatch: {name}")

    # 3B. Authored stage textures parity (Assets/Art/Stages/**/*.png)
    d_stage_art = desktop_root / "Assets" / "Art" / "Stages"
    s_stage_art = studio_root / "Assets" / "Art" / "Stages"
    if d_stage_art.exists() or s_stage_art.exists():
        d_art = {p.relative_to(d_stage_art).as_posix(): p for p in sorted(d_stage_art.rglob("*.png"))} if d_stage_art.exists() else {}
        s_art = {p.relative_to(s_stage_art).as_posix(): p for p in sorted(s_stage_art.rglob("*.png"))} if s_stage_art.exists() else {}
        for rel in sorted(set(d_art) | set(s_art)):
            if rel not in d_art or rel not in s_art:
                errors.append(f"Stage art missing on one side: Assets/Art/Stages/{rel} (desktop={rel in d_art}, studio={rel in s_art})")
            elif sha256_file(d_art[rel]) != sha256_file(s_art[rel]):
                errors.append(f"Stage art SHA-256 mismatch: Assets/Art/Stages/{rel}")

    # 4. Shared Shaders parity (recursive scan in core package + any optional project-local Assets/Shaders/)
    core_sh_dir = core_pkg / "Shaders"
    core_sh = (
        {p.relative_to(core_sh_dir).as_posix(): p for p in sorted(core_sh_dir.rglob("*")) if p.is_file() and p.suffix in (".shader", ".hlsl")}
        if core_sh_dir.exists()
        else {}
    )
    d_sh_dir = desktop_root / "Assets" / "Shaders"
    s_sh_dir = studio_root / "Assets" / "Shaders"
    d_sh = (
        {p.relative_to(d_sh_dir).as_posix(): p for p in sorted(d_sh_dir.rglob("*")) if p.is_file() and p.suffix in (".shader", ".hlsl")}
        if d_sh_dir.exists()
        else {}
    )
    s_sh = (
        {p.relative_to(s_sh_dir).as_posix(): p for p in sorted(s_sh_dir.rglob("*")) if p.is_file() and p.suffix in (".shader", ".hlsl")}
        if s_sh_dir.exists()
        else {}
    )
    all_shaders = sorted(set(d_sh) | set(s_sh))
    if not core_sh and not all_shaders:
        errors.append("No shared shaders found in core package or between Desktop and Studio")
    for name in all_shaders:
        if name in allowed_shader_diffs:
            continue
        if name not in d_sh or name not in s_sh:
            errors.append(f"Shader missing on one side: Assets/Shaders/{name} (desktop={name in d_sh}, studio={name in s_sh})")
        elif sha256_file(d_sh[name]) != sha256_file(s_sh[name]):
            errors.append(f"Shader SHA-256 mismatch: Assets/Shaders/{name}")

    # 5. Detect any untracked same-name C# files added to both Assets/
    d_cs_names = _collect_asset_cs_names(desktop_root / "Assets")
    s_cs_names = _collect_asset_cs_names(studio_root / "Assets")
    tracked_names = {Path(dp_rel).name for dp_rel, _ in DUPLICATED_CS_PAIRS} | {
        Path(dp_rel).name for dp_rel, _, _ in CONSOLIDATED_WRAPPER_PAIRS
    }
    for common_name in sorted(set(d_cs_names) & set(s_cs_names)):
        if common_name not in tracked_names:
            errors.append(f"Untracked duplicated C# filename in both projects: {common_name}")

    # 6. Structural parity for consolidated Core base/wrapper classes
    for dp_rel, st_rel, required_pattern in CONSOLIDATED_WRAPPER_PAIRS:
        for proj_name, proj_root, rel in [("desktop", desktop_root, dp_rel), ("studio", studio_root, st_rel)]:
            fpath = proj_root / rel
            if not fpath.exists():
                errors.append(f"Missing consolidated wrapper file ({proj_name}): {rel}")
                continue
            txt = fpath.read_text(encoding="utf-8")
            if not re.search(required_pattern, txt):
                errors.append(
                    f"Consolidated wrapper contract broken in {proj_name} {rel}: missing pattern /{required_pattern}/"
                )

    studio_urp_path = studio_root / "Assets/Scripts/MiyukiUrpSetup.cs"
    if studio_urp_path.exists():
        studio_urp_txt = studio_urp_path.read_text(encoding="utf-8")
        baselines = re.findall(r"public\s+const\s+[A-Za-z0-9_.<>]+\s+(Baseline[A-Za-z0-9_]+)\s*=", studio_urp_txt)
        if len(baselines) != STUDIO_URP_BASELINE_CONSTANT_COUNT:
            errors.append(
                f"Studio MiyukiUrpSetup.cs must preserve all {STUDIO_URP_BASELINE_CONSTANT_COUNT} Baseline* constants "
                f"(found {len(baselines)})"
            )

    # 6B. Any remaining legacy duplicated C# pairs vs allowlist (currently 0 pairs / 0 hunks)
    for dp_rel, st_rel in DUPLICATED_CS_PAIRS:
        dp_file = desktop_root / dp_rel
        st_file = studio_root / st_rel
        key = dp_file.name
        if not dp_file.exists() or not st_file.exists():
            errors.append(f"Missing duplicated C# file pair: {dp_rel} / {st_rel}")
            continue
        a = normalize_cs_lines(dp_file.read_text(encoding="utf-8"))
        b = normalize_cs_lines(st_file.read_text(encoding="utf-8"))
        hunks = compute_diff_hunks(a, b)
        allowed_sigs = {entry["sig"] for entry in allowed_hunks.get(key, [])}
        for h in hunks:
            if h["sig"] not in allowed_sigs:
                d_prev = " | ".join(h["desktop"][:2])
                s_prev = " | ".join(h["studio"][:2])
                errors.append(
                    f"C# drift in {key} (sig={h['sig']}, D:{h['desktop_range']} S:{h['studio_range']}): "
                    f"Desktop=[{d_prev}] vs Studio=[{s_prev}]"
                )

    # 7. ScenePopulator delegation parity (EvaluateProceduralGestureFrame consolidated in Core Editor)
    shared_pop = core_pkg / "Editor" / "MiyukiScenePopulatorShared.cs"
    if shared_pop.exists():
        shared_pop_txt = shared_pop.read_text(encoding="utf-8")
        if "EvaluateProceduralGestureFrame(" not in shared_pop_txt:
            errors.append("MiyukiScenePopulatorShared.cs is missing EvaluateProceduralGestureFrame")
    d_pop = desktop_root / SCENE_POPULATOR_PAIR[0]
    s_pop = studio_root / SCENE_POPULATOR_PAIR[1]
    if not d_pop.exists() or not s_pop.exists():
        errors.append("Missing ScenePopulator file(s)")
    else:
        for proj_name, pop_file in [("desktop", d_pop), ("studio", s_pop)]:
            pop_txt = pop_file.read_text(encoding="utf-8")
            if "MiyukiScenePopulatorShared." not in pop_txt:
                errors.append(f"{proj_name} {pop_file.name} must delegate to MiyukiScenePopulatorShared")
            if extract_method_block(pop_txt, "void EvaluateProceduralGestureFrame(") is not None:
                errors.append(
                    f"{proj_name} {pop_file.name} must not duplicate EvaluateProceduralGestureFrame locally"
                )

    return errors


def bootstrap_allowlist(repo_root: Path = REPO_ROOT, allowlist_path: Path = DEFAULT_ALLOWLIST) -> None:
    desktop_root = repo_root / "unity-miyuki-desktop"
    studio_root = repo_root / "unity-miyuki-studio"
    allowed_hunks: Dict[str, List[dict]] = {}
    for dp_rel, st_rel in DUPLICATED_CS_PAIRS:
        dp_file = desktop_root / dp_rel
        st_file = studio_root / st_rel
        a = normalize_cs_lines(dp_file.read_text(encoding="utf-8"))
        b = normalize_cs_lines(st_file.read_text(encoding="utf-8"))
        hunks = compute_diff_hunks(a, b)
        if hunks:
            allowed_hunks[dp_file.name] = [
                {
                    "sig": h["sig"],
                    "reason": "Known intentional Desktop vs Studio architectural difference",
                    "desktop": h["desktop"],
                    "studio": h["studio"],
                }
                for h in hunks
            ]
    payload = {
        "schema_version": 1,
        "allowed_shader_diffs": [],
        "allowed_hunks": allowed_hunks,
    }
    allowlist_path.parent.mkdir(parents=True, exist_ok=True)
    allowlist_path.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
    total = sum(len(v) for v in allowed_hunks.values())
    print(f"[Parity] Wrote {allowlist_path} with {total} allowlisted hunks across {len(allowed_hunks)} files.")


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Check Desktop/Studio parity.")
    parser.add_argument("--repo-root", type=Path, default=REPO_ROOT)
    parser.add_argument("--allowlist", type=Path, default=None)
    parser.add_argument(
        "--bootstrap-allowlist",
        action="store_true",
        help="Regenerate parity_allowlist.json from current intentional diffs (use only when intentionally updating parity).",
    )
    args = parser.parse_args(argv)

    if args.bootstrap_allowlist:
        target = args.allowlist or (args.repo_root / "tools" / "parity" / "parity_allowlist.json")
        bootstrap_allowlist(args.repo_root, target)
        return 0

    errors = check_parity(args.repo_root, args.allowlist)
    if errors:
        print(f"[Parity] FAILED with {len(errors)} drift error(s):", file=sys.stderr)
        for err in errors:
            print(f"  - {err}", file=sys.stderr)
        return 1

    print("[Parity] PASSED: core package lock, GLBs/VRM/SpecMasks/shaders SHA-256, and consolidated Core base/Editor parity verified.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
