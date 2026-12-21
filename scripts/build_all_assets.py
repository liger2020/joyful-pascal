"""Deterministic asset build orchestrator for Shiba Miyuki (tools/pipeline).

Steps in dependency order:
  1. face_sdf     -> scripts/generate_face_sdf_map.py
  2. character    -> blender_character_2_0.py -> blender_wardrobe_3_0.py -> bake_character_2_0.py + SpecMasks sync
  3. mobile_vrm   -> scripts/export_mobile_vrm.py (<12 MB Mobile Character 2.0 VRM)
  4. cozy_desk    -> scripts/author_cozy_study_desk.py
  5. mellow_anims -> scripts/author_mellow_animations.py
  6. dance_anims  -> scripts/author_dance_animations.py

Enforces Option A Android VRM Lock:
  android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm is NEVER overwritten.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path
from typing import Callable, Dict, Iterable, List, Optional, Sequence, Tuple


REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_BLENDER_PATH = r"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"
STEPS_ORDER: Tuple[str, ...] = (
    "face_sdf",
    "character",
    "mobile_vrm",
    "cozy_desk",
    "authored_stages",
    "mellow_anims",
    "dance_anims",
)
VALID_TARGETS: Tuple[str, ...] = ("desktop", "studio", "android")
VALID_PROFILES: Tuple[str, ...] = ("all", "desktop", "studio", "mobile")
MANIFEST_REL_PATH = Path("backups") / "asset_manifest.json"
ANDROID_VRM_REL_PATH = Path("android-companion-app") / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki.vrm"
ANDROID_MOBILE_VRM_REL_PATH = Path("android-companion-app") / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki_v2_mobile.vrm"
ANDROID_MELLOW_ANIMS_REL_PATH = Path("android-companion-app") / "app" / "src" / "main" / "assets" / "models" / "miyuki_mellow_animations.glb"
ANDROID_VRM_EXPECTED_SHA256 = "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"

EXPECTED_SPECMASK_NAMES: Tuple[str, ...] = (
    "miyuki_acc_glasses_frame_specmask.png",
    "miyuki_acc_headphones_body_specmask.png",
    "miyuki_boots_leather_specmask.png",
    "miyuki_crest_metallic_specmask.png",
    "miyuki_hairpin_metallic_specmask.png",
    "miyuki_outfit_cozy_knit_specmask.png",
    "miyuki_outfit_crystal_idol_specmask.png",
    "miyuki_outfit_dress_shirt_specmask.png",
    "miyuki_uniform_specmask.png",
)


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def parse_csv_selection(raw: Optional[str], allowed: Sequence[str], default: Sequence[str], flag_name: str) -> List[str]:
    if raw is None or not raw.strip():
        return list(default)
    chosen: List[str] = []
    seen = set()
    for token in raw.split(","):
        item = token.strip().lower()
        if not item:
            continue
        if item not in allowed:
            raise ValueError(f"Unknown value '{item}' for {flag_name}. Allowed: {', '.join(allowed)}")
        if item not in seen:
            seen.add(item)
            chosen.append(item)
    if not chosen:
        raise ValueError(f"Empty selection for {flag_name}. Allowed: {', '.join(allowed)}")
    return chosen


def verify_android_vrm_lock(repo_root: Path) -> Optional[str]:
    android_vrm = repo_root / ANDROID_VRM_REL_PATH
    if not android_vrm.exists():
        return None
    actual_sha = sha256_file(android_vrm)
    if actual_sha != ANDROID_VRM_EXPECTED_SHA256:
        raise RuntimeError(
            f"Option A VRM Lock violated: {android_vrm} SHA-256 {actual_sha} != {ANDROID_VRM_EXPECTED_SHA256}"
        )
    return actual_sha


def sync_specmasks(repo_root: Path, targets: Sequence[str], dry_run: bool = False) -> List[Path]:
    src_dir = repo_root / "renders" / "aaa_stage2_bakes" / "specmasks"
    if not src_dir.is_dir():
        raise FileNotFoundError(f"Missing SpecMasks source directory: {src_dir}")

    src_files = sorted(src_dir.glob("*_specmask.png"))
    if not src_files:
        raise FileNotFoundError(f"No *_specmask.png files found in {src_dir}")

    missing_expected = [name for name in EXPECTED_SPECMASK_NAMES if not (src_dir / name).is_file()]
    if missing_expected:
        raise FileNotFoundError(f"Missing expected SpecMask(s) in {src_dir}: {', '.join(missing_expected)}")

    copied: List[Path] = []
    for target in targets:
        if target == "desktop":
            dst_dir = repo_root / "unity-miyuki-desktop" / "Assets" / "Resources" / "Textures" / "SpecMasks"
        elif target == "studio":
            dst_dir = repo_root / "unity-miyuki-studio" / "Assets" / "Resources" / "Textures" / "SpecMasks"
        else:
            continue

        if not dry_run:
            dst_dir.mkdir(parents=True, exist_ok=True)
        for src in src_files:
            dst = dst_dir / src.name
            if not dry_run:
                shutil.copy2(src, dst)
            copied.append(dst)
    return copied


def _step_input_paths(repo_root: Path, step: str) -> List[Path]:
    if step == "face_sdf":
        return [repo_root / "scripts" / "generate_face_sdf_map.py"]
    if step == "character":
        paths = [
            repo_root / "backups" / "shiba_miyuki_v1_backup.vrm",
            repo_root / "scripts" / "blender_character_2_0.py",
            repo_root / "scripts" / "blender_wardrobe_3_0.py",
            repo_root / "scripts" / "bake_character_2_0.py",
        ]
        spec_dir = repo_root / "renders" / "aaa_stage2_bakes" / "specmasks"
        if spec_dir.is_dir():
            paths.extend(sorted(spec_dir.glob("*_specmask.png")))
        return paths
    if step == "mobile_vrm":
        desktop_vrm = repo_root / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"
        src_vrm = desktop_vrm if desktop_vrm.is_file() else (repo_root / "shiba_miyuki.vrm")
        return [
            repo_root / "scripts" / "export_mobile_vrm.py",
            src_vrm,
        ]
    if step == "cozy_desk":
        paths = [
            repo_root / "scripts" / "author_cozy_study_desk.py",
            repo_root / "scripts" / "desk_constants.py",
            repo_root / "renders" / "aaa_stage2_bakes" / "desk_props" / "desk_props_manifest.json",
        ]
        for art_dir in (
            repo_root / "unity-miyuki-desktop" / "Assets" / "Art" / "MellowArt",
            repo_root / "unity-miyuki-studio" / "Assets" / "Art" / "MellowArt",
        ):
            if art_dir.is_dir():
                paths.extend(sorted(p for p in art_dir.rglob("*") if p.is_file()))
        return paths
    if step == "authored_stages":
        return [
            repo_root / "scripts" / "stage_art_utils.py",
            repo_root / "scripts" / "author_modern_loft.py",
            repo_root / "scripts" / "author_cafe_window.py",
            repo_root / "scripts" / "author_night_balcony.py",
            repo_root / "scripts" / "generate_hdri_skyboxes.py",
        ]
    if step == "mellow_anims":
        return [
            repo_root / "scripts" / "author_mellow_animations.py",
            repo_root / "scripts" / "anime_motion_core.py",
            repo_root / "scripts" / "desk_constants.py",
            repo_root / "shiba_miyuki.vrm",
        ]
    if step == "dance_anims":
        paths = [
            repo_root / "scripts" / "author_dance_animations.py",
            repo_root / "scripts" / "anime_motion_core.py",
            repo_root / "scripts" / "desk_constants.py",
            repo_root / "shiba_miyuki.vrm",
        ]
        retarget_script = repo_root / "scripts" / "aist_dance_retarget.py"
        if retarget_script.is_file():
            paths.append(retarget_script)
        aist_dir = repo_root / "tools" / "mocap" / "aist_curated"
        if aist_dir.is_dir():
            paths.extend(sorted(aist_dir.glob("*.npz")))
            manifest_json = aist_dir / "manifest.json"
            if manifest_json.is_file():
                paths.append(manifest_json)
        return paths
    raise ValueError(f"Unknown step: {step}")


def _step_output_paths(repo_root: Path, step: str, targets: Sequence[str]) -> List[Path]:
    unity_roots: List[Path] = []
    if "desktop" in targets:
        unity_roots.append(repo_root / "unity-miyuki-desktop")
    if "studio" in targets:
        unity_roots.append(repo_root / "unity-miyuki-studio")

    if step == "face_sdf":
        return [r / "Assets" / "Resources" / "Textures" / "MiyukiFaceSdfMap.png" for r in unity_roots]
    if step == "character":
        out = [repo_root / "shiba_miyuki.vrm"]
        for r in unity_roots:
            out.append(r / "Assets" / "Models" / "shiba_miyuki.vrm")
            for name in EXPECTED_SPECMASK_NAMES:
                out.append(r / "Assets" / "Resources" / "Textures" / "SpecMasks" / name)
        return out
    if step == "mobile_vrm":
        return [repo_root / ANDROID_MOBILE_VRM_REL_PATH]
    if step == "cozy_desk":
        return [r / "Assets" / "Models" / "miyuki_cozy_study_desk.glb" for r in unity_roots]
    if step == "authored_stages":
        out = []
        for r in unity_roots:
            out.append(r / "Assets" / "Models" / "miyuki_modern_loft.glb")
            out.append(r / "Assets" / "Models" / "miyuki_cafe_window.glb")
            out.append(r / "Assets" / "Models" / "miyuki_night_balcony.glb")
            for hdri in (
                "HDRI_Morning_Clear.exr",
                "HDRI_Noon_Daylight.exr",
                "HDRI_Sunset_Golden.exr",
                "HDRI_Night_CitySky.exr",
                "HDRI_Midnight_Neon.exr",
            ):
                out.append(r / "Assets" / "Resources" / "HDRI" / hdri)
        return out
    if step == "mellow_anims":
        out = [r / "Assets" / "Models" / "miyuki_mellow_animations.glb" for r in unity_roots]
        if "android" in targets:
            out.append(repo_root / ANDROID_MELLOW_ANIMS_REL_PATH)
        return out
    if step == "dance_anims":
        return [r / "Assets" / "Models" / "miyuki_dance_animations.glb" for r in unity_roots]
    raise ValueError(f"Unknown step: {step}")


def validate_step_preconditions(repo_root: Path, step: str, blender_exe: str, dry_run: bool) -> None:
    if step == "character":
        v1 = repo_root / "backups" / "shiba_miyuki_v1_backup.vrm"
        if not v1.is_file():
            raise FileNotFoundError(f"Missing required character input: {v1}")
        spec_dir = repo_root / "renders" / "aaa_stage2_bakes" / "specmasks"
        if not spec_dir.is_dir():
            raise FileNotFoundError(f"Missing required SpecMasks directory: {spec_dir}")
        for name in EXPECTED_SPECMASK_NAMES:
            if not (spec_dir / name).is_file():
                raise FileNotFoundError(f"Missing required SpecMask: {spec_dir / name}")
    elif step == "mobile_vrm":
        desktop_vrm = repo_root / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"
        root_vrm = repo_root / "shiba_miyuki.vrm"
        if not dry_run and not desktop_vrm.is_file() and not root_vrm.is_file():
            raise FileNotFoundError(
                f"Missing Desktop/root shiba_miyuki.vrm required by mobile_vrm: {desktop_vrm}"
            )
    elif step == "cozy_desk":
        manifest = repo_root / "renders" / "aaa_stage2_bakes" / "desk_props" / "desk_props_manifest.json"
        if not manifest.is_file():
            raise FileNotFoundError(f"Missing pre-existing desk_props_manifest.json: {manifest}")
    elif step in ("mellow_anims", "dance_anims"):
        root_vrm = repo_root / "shiba_miyuki.vrm"
        if not dry_run and not root_vrm.is_file():
            raise FileNotFoundError(f"Missing root shiba_miyuki.vrm required by {step}: {root_vrm}")

    if not dry_run and step in ("character", "cozy_desk", "authored_stages", "mellow_anims", "dance_anims"):
        if not Path(blender_exe).exists():
            raise FileNotFoundError(f"Blender executable not found: {blender_exe}")


def _hash_paths(repo_root: Path, paths: Iterable[Path]) -> Dict[str, str]:
    result: Dict[str, str] = {}
    for p in paths:
        if p.is_file():
            rel = p.relative_to(repo_root).as_posix()
            result[rel] = sha256_file(p)
    return result


def _can_skip_step(repo_root: Path, manifest: dict, step: str, targets: Sequence[str]) -> bool:
    entry = manifest.get("steps", {}).get(step)
    if not isinstance(entry, dict):
        return False

    input_paths = _step_input_paths(repo_root, step)
    output_paths = _step_output_paths(repo_root, step, targets)
    if any(not p.is_file() for p in input_paths):
        return False
    if any(not p.is_file() for p in output_paths):
        return False

    current_inputs = _hash_paths(repo_root, input_paths)
    if entry.get("input_hashes") != current_inputs:
        return False

    cached_outputs = entry.get("output_hashes", {})
    for p in output_paths:
        rel = p.relative_to(repo_root).as_posix()
        if cached_outputs.get(rel) != sha256_file(p):
            return False
    return True


def _load_manifest(manifest_path: Path) -> dict:
    if manifest_path.is_file():
        try:
            data = json.loads(manifest_path.read_text(encoding="utf-8"))
            if isinstance(data, dict):
                data.setdefault("schema_version", 1)
                data.setdefault("steps", {})
                return data
        except json.JSONDecodeError:
            pass
    return {"schema_version": 1, "steps": {}}


def _save_manifest(manifest_path: Path, manifest: dict) -> None:
    manifest_path.parent.mkdir(parents=True, exist_ok=True)
    manifest_path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def build_step_commands(
    repo_root: Path,
    step: str,
    python_exe: str,
    blender_exe: str,
    tmp_dir: Path,
) -> List[List[str]]:
    if step == "face_sdf":
        return [[python_exe, str(repo_root / "scripts" / "generate_face_sdf_map.py")]]
    if step == "character":
        v1 = repo_root / "backups" / "shiba_miyuki_v1_backup.vrm"
        tmp_v2 = tmp_dir / "shiba_miyuki_v2_tmp.vrm"
        tmp_v3 = tmp_dir / "shiba_miyuki_v3_tmp.vrm"
        out_vrm = repo_root / "shiba_miyuki.vrm"
        bakes_dir = repo_root / "renders" / "aaa_stage2_bakes"
        return [
            [
                blender_exe, "--background", "--python",
                str(repo_root / "scripts" / "blender_character_2_0.py"),
                "--", "--input", str(v1), "--output", str(tmp_v2),
            ],
            [
                blender_exe, "--background", "--python",
                str(repo_root / "scripts" / "blender_wardrobe_3_0.py"),
                "--", "--input", str(tmp_v2), "--output", str(tmp_v3),
            ],
            [
                python_exe, str(repo_root / "scripts" / "bake_character_2_0.py"),
                "--input", str(tmp_v3),
                "--output", str(out_vrm),
                "--aaa-bakes-dir", str(bakes_dir),
            ],
        ]
    if step == "mobile_vrm":
        desktop_vrm = repo_root / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"
        src_vrm = desktop_vrm if desktop_vrm.is_file() else (repo_root / "shiba_miyuki.vrm")
        out_mobile = repo_root / ANDROID_MOBILE_VRM_REL_PATH
        return [[
            python_exe,
            str(repo_root / "scripts" / "export_mobile_vrm.py"),
            "--input", str(src_vrm),
            "--output", str(out_mobile),
        ]]
    if step == "cozy_desk":
        return [[blender_exe, "--background", "--python", str(repo_root / "scripts" / "author_cozy_study_desk.py")]]
    if step == "authored_stages":
        return [
            [blender_exe, "--background", "--python", str(repo_root / "scripts" / "generate_hdri_skyboxes.py")],
            [blender_exe, "--background", "--python", str(repo_root / "scripts" / "author_modern_loft.py")],
            [blender_exe, "--background", "--python", str(repo_root / "scripts" / "author_cafe_window.py")],
            [blender_exe, "--background", "--python", str(repo_root / "scripts" / "author_night_balcony.py")],
        ]
    if step == "mellow_anims":
        return [[blender_exe, "--background", "--python", str(repo_root / "scripts" / "author_mellow_animations.py")]]
    if step == "dance_anims":
        return [[blender_exe, "--background", "--python", str(repo_root / "scripts" / "author_dance_animations.py")]]
    raise ValueError(f"Unknown step: {step}")


def sync_mellow_animations_to_android(repo_root: Path) -> Optional[Path]:
    for candidate in (
        repo_root / "unity-miyuki-desktop" / "Assets" / "Models" / "miyuki_mellow_animations.glb",
        repo_root / "unity-miyuki-studio" / "Assets" / "Models" / "miyuki_mellow_animations.glb",
    ):
        if candidate.is_file():
            dst = repo_root / ANDROID_MELLOW_ANIMS_REL_PATH
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(candidate, dst)
            return dst
    return None


def run_build(
    repo_root: Path = REPO_ROOT,
    only_steps: Optional[Sequence[str]] = None,
    targets: Sequence[str] = ("desktop", "studio"),
    force: bool = False,
    dry_run: bool = False,
    blender_exe: str = DEFAULT_BLENDER_PATH,
    python_exe: Optional[str] = None,
    command_runner: Optional[Callable[[List[str], Path], None]] = None,
    profile: str = "all",
) -> Dict[str, str]:
    py_exe = python_exe or sys.executable
    if profile not in VALID_PROFILES:
        raise ValueError(f"Unknown profile '{profile}'. Allowed: {', '.join(VALID_PROFILES)}")

    if only_steps is not None:
        selected_steps = [s for s in STEPS_ORDER if s in only_steps]
    elif profile == "mobile":
        selected_steps = ["mobile_vrm", "mellow_anims"]
    elif profile in ("desktop", "studio") and "android" not in targets:
        selected_steps = [s for s in STEPS_ORDER if s != "mobile_vrm"]
    else:
        selected_steps = list(STEPS_ORDER)

    manifest_path = repo_root / MANIFEST_REL_PATH
    manifest = _load_manifest(manifest_path)

    enforce_android_lock = ("android" in targets) or ("mobile_vrm" in selected_steps) or (profile == "mobile")
    if enforce_android_lock:
        verify_android_vrm_lock(repo_root)
        print("[BuildAssets] Option A VRM Lock: keeping android shiba_miyuki.vrm untouched")

    def default_runner(cmd: List[str], cwd: Path) -> None:
        subprocess.run(cmd, cwd=str(cwd), check=True)

    runner = command_runner or default_runner
    statuses: Dict[str, str] = {}

    with tempfile.TemporaryDirectory(prefix="miyuki_asset_build_") as tmp:
        tmp_dir = Path(tmp)
        for step in selected_steps:
            validate_step_preconditions(repo_root, step, blender_exe, dry_run=dry_run)
            can_skip = (not force) and _can_skip_step(repo_root, manifest, step, targets)
            cmds = build_step_commands(repo_root, step, py_exe, blender_exe, tmp_dir)

            if can_skip:
                statuses[step] = "skipped"
                print(f"[BuildAssets] SKIP {step} (cached inputs & outputs match manifest)")
                continue

            if dry_run:
                statuses[step] = "dry-run"
                print(f"[BuildAssets] [dry-run] RUN {step}:")
                for cmd in cmds:
                    print("  " + " ".join(cmd))
                if step == "character":
                    print("  [dry-run] sync 9 *_specmask.png + shiba_miyuki.vrm to Unity targets (never Android)")
                elif step == "mobile_vrm":
                    print("  [dry-run] export shiba_miyuki_v2_mobile.vrm (<12 MB) and keep shiba_miyuki.vrm locked")
                elif step == "mellow_anims" and "android" in targets:
                    print("  [dry-run] sync miyuki_mellow_animations.glb -> android-companion-app/app/src/main/assets/models/")
                continue

            print(f"[BuildAssets] RUN {step}...")
            for cmd in cmds:
                runner(cmd, repo_root)

            if step == "character":
                root_vrm = repo_root / "shiba_miyuki.vrm"
                if root_vrm.is_file():
                    for target in targets:
                        if target == "desktop":
                            dst = repo_root / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"
                        elif target == "studio":
                            dst = repo_root / "unity-miyuki-studio" / "Assets" / "Models" / "shiba_miyuki.vrm"
                        else:
                            continue
                        dst.parent.mkdir(parents=True, exist_ok=True)
                        shutil.copy2(root_vrm, dst)
                sync_specmasks(repo_root, targets, dry_run=False)
            elif step in ("mobile_vrm", "mellow_anims") and "android" in targets:
                synced_mellow = sync_mellow_animations_to_android(repo_root)
                if synced_mellow is not None:
                    print(f"[BuildAssets] Synced {synced_mellow}")

            current_inputs = _hash_paths(repo_root, _step_input_paths(repo_root, step))
            current_outputs = _hash_paths(repo_root, _step_output_paths(repo_root, step, targets))
            steps_map = manifest.setdefault("steps", {})
            prev_entry = steps_map.get(step)
            if isinstance(prev_entry, dict) and prev_entry.get("input_hashes") == current_inputs:
                merged_outputs = dict(prev_entry.get("output_hashes", {}))
                merged_outputs.update(current_outputs)
                current_outputs = merged_outputs
            steps_map[step] = {
                "input_hashes": current_inputs,
                "output_hashes": current_outputs,
            }
            _save_manifest(manifest_path, manifest)
            statuses[step] = "ran"

    if enforce_android_lock:
        verify_android_vrm_lock(repo_root)

    return statuses


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Build all Shiba Miyuki 3D assets deterministically.")
    parser.add_argument("--dry-run", action="store_true", help="Print planned build steps without modifying files.")
    parser.add_argument(
        "--only",
        default="",
        help=f"Comma-separated subset of steps: {', '.join(STEPS_ORDER)}",
    )
    parser.add_argument(
        "--targets",
        default="",
        help=f"Comma-separated targets: {', '.join(VALID_TARGETS)} (default: desktop,studio or android for --profile mobile)",
    )
    parser.add_argument(
        "--profile",
        choices=VALID_PROFILES,
        default="all",
        help="Build profile ('all', 'desktop', 'studio', or 'mobile')",
    )
    parser.add_argument("--force", action="store_true", help="Rebuild selected steps even if manifest cache matches.")
    parser.add_argument("--blender", default=DEFAULT_BLENDER_PATH, help="Path to Blender executable.")
    parser.add_argument("--repo-root", type=Path, default=REPO_ROOT, help="Repository root override.")
    args = parser.parse_args(argv)

    try:
        only_steps = parse_csv_selection(args.only, STEPS_ORDER, STEPS_ORDER, "--only") if args.only.strip() else None
        if args.targets.strip():
            targets = parse_csv_selection(args.targets, VALID_TARGETS, ("desktop", "studio"), "--targets")
        elif args.profile == "mobile":
            targets = ["android"]
        elif args.profile in ("desktop", "studio"):
            targets = [args.profile]
        else:
            targets = ["desktop", "studio"]
        run_build(
            repo_root=args.repo_root.resolve(),
            only_steps=only_steps,
            targets=targets,
            force=args.force,
            dry_run=args.dry_run,
            blender_exe=args.blender,
            profile=args.profile,
        )
        return 0
    except Exception as ex:
        print(f"[BuildAssets] ERROR: {ex}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
