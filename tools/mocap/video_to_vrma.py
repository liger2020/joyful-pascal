"""
Stage B5 — End-to-End Local GPU Video-to-VRMA CLI Orchestrator
(tools/mocap/video_to_vrma.py)

Orchestrates the 100% local GPU Video-to-Mocap -> Blender 5.3 `.vrma` pipeline:
  1. Resolves tool/model paths (`CLI > env JP_MOCAP_PYTHON/JP_BLENDER_EXE/JP_MOCAP_MODELS > tools/mocap/mocap_config.json > defaults`).
  2. Runs streaming RTMW3D-x CUDA pose extraction (`extract_video_pose3d.py`) with
     rotation metadata handling, ByteTrack-style primary dancer tracking, PTS-aligned
     & trimmed audio extraction, `<out>_skeleton.mp4` + 4x4 `<out>_skeleton_contact.png`,
     and `<out>_quality.json` low-confidence span report.
  3. Runs segment-direction motion cleaning & solving (`clean_and_solve_motion.py`) with
     `--smooth dance|subtle|raw`, `--butter-cutoff`, L/R swap & yaw-jump recovery,
     pelvis-reach & 5-frame foot-locking, pose-space resampling, `--mirror`, `--speed`,
     `--static-camera`, and face/finger extraction.
  4. Retargets onto `shiba_miyuki.vrm` in headless Blender 5.3 (`blender_retarget_to_vrma.py`)
     and exports `.vrma` (+ optional `1920x720` Blender QA filmstrip).
  5. Supports single clips (`--video` / `--smpl-npz`) and `--batch <folder>`.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path
from typing import Dict, List, Optional

MOCAP_DIR = Path(__file__).resolve().parent
REPO_ROOT = MOCAP_DIR.parent.parent
if str(MOCAP_DIR) not in sys.path:
    sys.path.insert(0, str(MOCAP_DIR))

from setup_mocap_env import resolve_mocap_paths  # noqa: E402


DEFAULT_VRM_PATH = REPO_ROOT / "shiba_miyuki.vrm"
VIDEO_EXTENSIONS = {".mp4", ".mov", ".webm", ".mkv", ".avi"}


def get_default_deploy_dir() -> Path:
    local_app_data = os.environ.get("LOCALAPPDATA")
    if local_app_data:
        return Path(local_app_data) / "JoyfulPascal" / "MiyukiDesktop" / "dances"
    return Path.home() / "AppData" / "Local" / "JoyfulPascal" / "MiyukiDesktop" / "dances"


def _safe_copy2(src: Path, dst: Path) -> None:
    if src.resolve() == dst.resolve():
        return
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(src, dst)


def run_step(label: str, cmd: List[str]) -> float:
    t0 = time.perf_counter()
    print(f"\n[video-to-vrma] >>> {label}")
    print("  " + " ".join(f'"{c}"' if " " in c else c for c in cmd))
    proc = subprocess.run(cmd, check=False)
    elapsed = time.perf_counter() - t0
    if proc.returncode != 0:
        raise RuntimeError(f"Step '{label}' failed with exit code {proc.returncode}.")
    print(f"[video-to-vrma] <<< {label} finished in {elapsed:.1f}s")
    return elapsed


def process_single_item(
    args: argparse.Namespace,
    resolved_paths: Dict[str, Path],
    video_path: Optional[Path],
    smpl_npz: Optional[Path],
    output_vrma: Path,
) -> Dict[str, object]:
    t_total_start = time.perf_counter()
    output_vrma = output_vrma.resolve()
    output_vrma.parent.mkdir(parents=True, exist_ok=True)

    work_dir = (
        args.work_dir if args.work_dir is not None else output_vrma.parent / f"{output_vrma.stem}_work"
    ).resolve()
    work_dir.mkdir(parents=True, exist_ok=True)

    filmstrip_path: Optional[Path] = None
    if args.preview_filmstrip is not None:
        if args.preview_filmstrip == "AUTO":
            filmstrip_path = output_vrma.parent / f"{output_vrma.stem}_blender_qa.png"
        else:
            filmstrip_path = Path(args.preview_filmstrip).resolve()

    skeleton_mp4: Optional[Path] = None
    if not args.no_skeleton and args.backend == "rtmw3d":
        if args.skeleton_mp4 is not None:
            skeleton_mp4 = args.skeleton_mp4.resolve()
        else:
            skeleton_mp4 = output_vrma.parent / f"{output_vrma.stem}_skeleton.mp4"

    quality_json: Optional[Path] = None
    if args.backend == "rtmw3d":
        quality_json = output_vrma.parent / f"{output_vrma.stem}_quality.json"

    mocap_py = resolved_paths["mocap_python"]
    blender_exe = resolved_paths["blender"]
    cache_dir = resolved_paths["cache_dir"]

    timings: Dict[str, float] = {}
    paired_audio_src: Optional[Path] = None
    skeleton_contact_path: Optional[str] = None

    # Step 1: Streaming 3D pose extraction (rtmw3d backend)
    if args.backend == "rtmw3d":
        if video_path is None or not video_path.exists():
            raise FileNotFoundError(f"Input video not found: {video_path}")
        raw_npz = work_dir / f"{output_vrma.stem}_raw_pose.npz"
        audio_work_wav = work_dir / f"{output_vrma.stem}.wav"
        if audio_work_wav.exists():
            try:
                audio_work_wav.unlink()
            except OSError:
                pass
        extract_cmd = [
            str(mocap_py),
            str(MOCAP_DIR / "extract_video_pose3d.py"),
            "--video", str(video_path.resolve()),
            "--output", str(raw_npz),
            "--fps", str(args.fps),
            "--cache-dir", str(cache_dir),
            "--device", args.device,
            "--person-index", str(args.person_index),
            "--shot-cut-thresh", str(args.shot_cut_thresh),
        ]
        if args.max_frames > 0:
            extract_cmd += ["--max-frames", str(args.max_frames)]
        if args.start > 0.0:
            extract_cmd += ["--start", str(args.start)]
        if args.end > 0.0:
            extract_cmd += ["--end", str(args.end)]
        if args.seed_bbox:
            extract_cmd += ["--seed-bbox", args.seed_bbox]
        if skeleton_mp4 is not None:
            extract_cmd += ["--skeleton-mp4", str(skeleton_mp4)]
        if quality_json is not None:
            extract_cmd += ["--quality-json", str(quality_json)]
        if args.no_audio:
            extract_cmd.append("--no-audio")
        else:
            extract_cmd += ["--audio-out", str(audio_work_wav)]
        if args.offline:
            extract_cmd.append("--offline")

        timings["extract_sec"] = round(run_step("Stage B2: Streaming RTMW3D-x 3D Pose Extraction", extract_cmd), 2)
        raw_meta_path = raw_npz.with_suffix(".json")
        if raw_meta_path.exists():
            try:
                raw_meta = json.loads(raw_meta_path.read_text(encoding="utf-8"))
                skeleton_contact_path = raw_meta.get("skeleton_contact")
                if not args.no_audio:
                    extracted_audio = raw_meta.get("audio_path")
                    if extracted_audio and Path(extracted_audio).exists():
                        paired_audio_src = Path(extracted_audio)
            except Exception:
                pass
        solver_input = raw_npz
    else:
        if smpl_npz is None or not smpl_npz.exists():
            raise FileNotFoundError(f"Input SMPL npz not found: {smpl_npz}")
        solver_input = smpl_npz.resolve()

    # Step 2: Clean, solve segment directions, foot-lock & resample
    solved_npz = work_dir / f"{output_vrma.stem}_solved_motion.npz"
    solve_cmd = [
        str(mocap_py),
        str(MOCAP_DIR / "clean_and_solve_motion.py"),
        "--input", str(solver_input),
        "--output", str(solved_npz),
        "--backend", args.backend,
        "--smooth", args.smooth,
        "--speed", str(args.speed),
        "--camera-mode", args.camera_mode,
        "--max-spin-deg-per-sec", str(args.max_spin_deg_per_sec),
    ]
    if args.fps > 0.0:
        solve_cmd += ["--fps", str(args.fps)]
    if args.butter_cutoff is not None:
        solve_cmd += ["--butter-cutoff", str(args.butter_cutoff)]
    if args.loop:
        solve_cmd.append("--loop")
    if args.mirror:
        solve_cmd.append("--mirror")
    if args.no_face:
        solve_cmd.append("--no-face")
    if args.static_camera:
        solve_cmd.append("--static-camera")
    else:
        solve_cmd.append("--no-static-camera")
    if args.skirt_clearance:
        solve_cmd.append("--skirt-clearance")
    else:
        solve_cmd.append("--no-skirt-clearance")
    if paired_audio_src is not None and paired_audio_src.exists() and paired_audio_src.suffix.lower() == ".wav":
        solve_cmd += ["--audio-wav", str(paired_audio_src)]

    timings["solve_sec"] = round(run_step("Stage B3: Segment-Direction Solver & Foot-Locking", solve_cmd), 2)
    solver_qa: Optional[Dict[str, object]] = None
    solved_meta_path = solved_npz.with_suffix(".json")
    if solved_meta_path.exists():
        try:
            solver_qa = json.loads(solved_meta_path.read_text(encoding="utf-8"))
        except Exception:
            solver_qa = None

    # Step 3: Blender 5.3 retarget & native bpy.ops.export_scene.vrma export
    blender_cmd = [
        str(blender_exe),
        "--background",
        "--python", str(MOCAP_DIR / "blender_retarget_to_vrma.py"),
        "--",
        "--input", str(solved_npz),
        "--output", str(output_vrma),
        "--vrm", str(args.vrm.resolve()),
    ]
    if filmstrip_path is not None:
        blender_cmd += ["--preview-filmstrip", str(filmstrip_path)]
    if args.no_face:
        blender_cmd.append("--no-face")
    timings["blender_export_sec"] = round(run_step("Stage B4: Blender 5.3 Native VRMA Export", blender_cmd), 2)
    blender_qa: Optional[Dict[str, object]] = None
    vrma_meta_path = output_vrma.with_suffix(".vrma_meta.json")
    if vrma_meta_path.exists():
        try:
            blender_qa = json.loads(vrma_meta_path.read_text(encoding="utf-8"))
        except Exception:
            blender_qa = None

    # Step 4: Copy paired audio next to output .vrma
    paired_audio_out: Optional[Path] = None
    if paired_audio_src is not None and paired_audio_src.exists():
        paired_audio_out = output_vrma.with_suffix(paired_audio_src.suffix)
        _safe_copy2(paired_audio_src, paired_audio_out)
        print(f"[video-to-vrma] Paired audio ready -> {paired_audio_out}")

    # Step 5: Optional deploy into MiyukiDesktop dances directory
    deployed_files: List[str] = []
    if args.deploy:
        deploy_dir = (args.deploy_dir if args.deploy_dir is not None else get_default_deploy_dir()).resolve()
        deploy_dir.mkdir(parents=True, exist_ok=True)
        dst_vrma = deploy_dir / output_vrma.name
        _safe_copy2(output_vrma, dst_vrma)
        deployed_files.append(str(dst_vrma))
        if paired_audio_out is not None and paired_audio_out.exists():
            dst_audio = deploy_dir / paired_audio_out.name
            _safe_copy2(paired_audio_out, dst_audio)
            deployed_files.append(str(dst_audio))
        print(f"[video-to-vrma] Deployed to Miyuki dances folder -> {deploy_dir}")

    timings["total_sec"] = round(time.perf_counter() - t_total_start, 2)
    report = {
        "backend": args.backend,
        "video": str(video_path.resolve()) if video_path else None,
        "smpl_npz": str(smpl_npz.resolve()) if smpl_npz else None,
        "output_vrma": str(output_vrma),
        "paired_audio": str(paired_audio_out) if paired_audio_out else None,
        "preview_filmstrip": str(filmstrip_path) if filmstrip_path else None,
        "skeleton_mp4": str(skeleton_mp4) if skeleton_mp4 and skeleton_mp4.exists() else None,
        "skeleton_contact": skeleton_contact_path,
        "quality_json": str(quality_json) if quality_json and quality_json.exists() else None,
        "deployed_files": deployed_files,
        "work_dir": str(work_dir),
        "loop": bool(args.loop),
        "smooth": args.smooth,
        "butter_cutoff": args.butter_cutoff,
        "fps": args.fps,
        "target_fps": float(solver_qa["fps"]) if solver_qa and "fps" in solver_qa else args.fps,
        "native_fps": float(solver_qa["native_fps"]) if solver_qa and "native_fps" in solver_qa else None,
        "speed": args.speed,
        "mirror": bool(args.mirror),
        "no_face": bool(args.no_face),
        "static_camera": bool(args.static_camera),
        "camera_mode": args.camera_mode,
        "shot_cut_thresh": float(args.shot_cut_thresh),
        "max_spin_deg_per_sec": float(args.max_spin_deg_per_sec),
        "skirt_clearance": bool(args.skirt_clearance),
        "kpop_preset": bool(args.kpop),
        "detected_bpm": solver_qa.get("detected_bpm") if solver_qa else None,
        "solver_qa": {
            "camera_mode_resolved": solver_qa.get("camera_mode_resolved"),
            "floor_penetration_frames": solver_qa.get("floor_penetration_frames"),
            "levitation_ratio": solver_qa.get("levitation_ratio"),
            "max_stance_slide_mm": solver_qa.get("max_stance_slide_mm"),
            "max_pelvis_step_deg": solver_qa.get("max_pelvis_step_deg"),
            "max_head_down_pitch_deg": solver_qa.get("max_head_down_pitch_deg"),
            "shot_cuts_bridged": solver_qa.get("shot_cuts_bridged"),
            "turn_safe_clamped_frames": solver_qa.get("turn_safe_clamped_frames"),
            "wrist_clearance_frames": solver_qa.get("wrist_clearance_frames"),
        } if solver_qa else None,
        "blender_qa": {
            "min_solved_ankle_y_m": blender_qa.get("min_solved_ankle_y_m"),
            "max_bone_step_deg": blender_qa.get("max_bone_step_deg"),
            "max_bone_step_bone": blender_qa.get("max_bone_step_bone"),
        } if blender_qa else None,
        "timings": timings,
    }
    report_path = output_vrma.with_suffix(".pipeline_report.json")
    report_path.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"\n[video-to-vrma] DONE in {timings['total_sec']:.1f}s -> {output_vrma}")
    return report


def build_duet_manifest(
    stem: str,
    dancer_a_vrma: Path,
    dancer_b_vrma: Path,
    paired_audio: Optional[Path] = None,
    min_separation_m: float = 0.55,
    detected_bpm: Optional[float] = None,
) -> Dict[str, object]:
    """Builds a GroupDanceConfig-compatible Duo manifest pairing Dancer A and Dancer B .vrma files."""
    return {
        "schemaVersion": 2,
        "type": "miyuki_duet_manifest",
        "title": stem,
        "formation": "Duo",
        "syncPattern": "Unison",
        "minSeparationMeters": round(float(min_separation_m), 4),
        "bpm": round(float(detected_bpm), 2) if detected_bpm is not None else 120.0,
        "pairedAudio": str(paired_audio.resolve()) if paired_audio is not None and paired_audio.exists() else None,
        "dancers": [
            {
                "slot": 0,
                "role": "dancerA",
                "vrmaPath": str(dancer_a_vrma.resolve()),
                "fileName": dancer_a_vrma.name,
                "stageOffsetX": 0.0,
                "bakedStageOffsetX": -0.42,
            },
            {
                "slot": 1,
                "role": "dancerB",
                "vrmaPath": str(dancer_b_vrma.resolve()),
                "fileName": dancer_b_vrma.name,
                "stageOffsetX": 0.0,
                "bakedStageOffsetX": 0.42,
            },
        ],
    }


def process_duet_item(
    args: argparse.Namespace,
    resolved_paths: Dict[str, Path],
    video_path: Path,
    output_base_vrma: Path,
) -> Dict[str, object]:
    """Orchestrates end-to-end offline 2-person duet extraction, anti-collision solve, and dual VRMA export."""
    t_total_start = time.perf_counter()
    output_base_vrma = output_base_vrma.resolve()
    out_dir = output_base_vrma.parent
    out_dir.mkdir(parents=True, exist_ok=True)
    stem = output_base_vrma.stem

    work_dir = (args.work_dir if args.work_dir is not None else out_dir / f"{stem}_duet_work").resolve()
    work_dir.mkdir(parents=True, exist_ok=True)

    mocap_py = resolved_paths["mocap_python"]
    blender_exe = resolved_paths["blender"]
    cache_dir = resolved_paths["cache_dir"]

    raw_a = work_dir / f"{stem}_dancerA_raw_pose.npz"
    raw_b = work_dir / f"{stem}_dancerB_raw_pose.npz"
    solved_a = work_dir / f"{stem}_dancerA_solved_motion.npz"
    solved_b = work_dir / f"{stem}_dancerB_solved_motion.npz"
    vrma_a = out_dir / f"{stem}_dancerA.vrma"
    vrma_b = out_dir / f"{stem}_dancerB.vrma"
    audio_work_wav = work_dir / f"{stem}.wav"

    extract_cmd = [
        str(mocap_py),
        str(MOCAP_DIR / "extract_video_pose3d.py"),
        "--duet",
        "--video", str(video_path.resolve()),
        "--output", str(raw_a),
        "--output-b", str(raw_b),
        "--fps", str(args.fps),
        "--cache-dir", str(cache_dir),
        "--device", args.device,
        "--shot-cut-thresh", str(args.shot_cut_thresh),
    ]
    if args.max_frames > 0:
        extract_cmd += ["--max-frames", str(args.max_frames)]
    if args.start > 0.0:
        extract_cmd += ["--start", str(args.start)]
    if args.end > 0.0:
        extract_cmd += ["--end", str(args.end)]
    if args.no_audio:
        extract_cmd.append("--no-audio")
    else:
        extract_cmd += ["--audio-out", str(audio_work_wav)]
    if args.offline:
        extract_cmd.append("--offline")

    timings: Dict[str, float] = {}
    timings["extract_duet_sec"] = round(run_step("Stage B2-Duet: Batched 2-Person Pose Extraction", extract_cmd), 2)

    solve_cmd = [
        str(mocap_py),
        str(MOCAP_DIR / "clean_and_solve_motion.py"),
        "--input", str(raw_a),
        "--duet-partner", str(raw_b),
        "--output", str(solved_a),
        "--duet-partner-output", str(solved_b),
        "--duet-min-separation", str(args.duet_min_separation),
        "--backend", "rtmw3d",
        "--smooth", args.smooth,
        "--speed", str(args.speed),
        "--camera-mode", args.camera_mode,
        "--max-spin-deg-per-sec", str(args.max_spin_deg_per_sec),
    ]
    if args.fps > 0.0:
        solve_cmd += ["--fps", str(args.fps)]
    if args.butter_cutoff is not None:
        solve_cmd += ["--butter-cutoff", str(args.butter_cutoff)]
    if args.loop:
        solve_cmd.append("--loop")
    if args.mirror:
        solve_cmd.append("--mirror")
    if args.no_face:
        solve_cmd.append("--no-face")
    if getattr(args, "static_camera", True) is False:
        solve_cmd.append("--no-static-camera")
    if getattr(args, "skirt_clearance", None) is False:
        solve_cmd.append("--no-skirt-clearance")
    elif getattr(args, "skirt_clearance", None) is True:
        solve_cmd.append("--skirt-clearance")
    if audio_work_wav.exists():
        solve_cmd += ["--audio-wav", str(audio_work_wav)]

    timings["solve_duet_sec"] = round(run_step("Stage B3-Duet: Shared-Floor Anti-Collision Solver", solve_cmd), 2)

    for label, s_npz, out_v in (("Dancer A", solved_a, vrma_a), ("Dancer B", solved_b, vrma_b)):
        b_cmd = [
            str(blender_exe),
            "--background",
            "--python", str(MOCAP_DIR / "blender_retarget_to_vrma.py"),
            "--",
            "--input", str(s_npz),
            "--output", str(out_v),
            "--vrm", str(args.vrm.resolve()),
        ]
        if args.no_face:
            b_cmd.append("--no-face")
        timings[f"blender_{label.lower().replace(' ', '_')}_sec"] = round(
            run_step(f"Stage B4-Duet: Blender VRMA Export ({label})", b_cmd), 2
        )

    paired_audio_out: Optional[Path] = None
    if not args.no_audio and audio_work_wav.exists():
        paired_audio_out = out_dir / f"{stem}.wav"
        _safe_copy2(audio_work_wav, paired_audio_out)

    detected_bpm = None
    meta_a = solved_a.with_suffix(".json")
    if meta_a.exists():
        try:
            detected_bpm = json.loads(meta_a.read_text(encoding="utf-8")).get("detected_bpm")
        except Exception:
            detected_bpm = None

    manifest = build_duet_manifest(
        stem=stem,
        dancer_a_vrma=vrma_a,
        dancer_b_vrma=vrma_b,
        paired_audio=paired_audio_out,
        min_separation_m=args.duet_min_separation,
        detected_bpm=detected_bpm,
    )
    manifest_path = out_dir / f"{stem}_duet_manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2), encoding="utf-8")

    timings["total_sec"] = round(time.perf_counter() - t_total_start, 2)
    return {
        "mode": "duet",
        "dancer_a_vrma": str(vrma_a),
        "dancer_b_vrma": str(vrma_b),
        "duet_manifest": str(manifest_path),
        "paired_audio": str(paired_audio_out) if paired_audio_out else None,
        "timings": timings,
    }


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Convert local dance/reference video(s) or SMPL .npz into Miyuki .vrma + paired audio packages."
    )
    parser.add_argument("--video", type=Path, default=None, help="Input local video (.mp4/.mov/.webm).")
    parser.add_argument("--batch", type=Path, default=None, help="Process every video file in a folder sequentially.")
    parser.add_argument("--smpl-npz", type=Path, default=None, help="Input SMPL/GVHMR .npz when using --backend smpl_npz.")
    parser.add_argument("--backend", type=str, default="rtmw3d", choices=["rtmw3d", "smpl_npz"], help="Pose extraction backend.")
    parser.add_argument("--output", type=Path, default=None, help="Output .vrma filepath (or output directory when using --batch).")
    parser.add_argument("--work-dir", type=Path, default=None, help="Intermediate workspace directory.")
    parser.add_argument("--fps", type=float, default=None, help="Target FPS (0 or omitted = keep native video FPS; --kpop defaults to 60).")
    parser.add_argument("--max-frames", type=int, default=0, help="Optional max frame cap (0 = full clip).")
    parser.add_argument("--start", type=float, default=0.0, help="Optional trim start time in seconds.")
    parser.add_argument("--end", type=float, default=0.0, help="Optional trim end time in seconds.")
    parser.add_argument("--person-index", type=int, default=0, help="Primary dancer rank index (area * centrality).")
    parser.add_argument("--seed-bbox", type=str, default=None, help="Optional initial tracking bbox `x,y,w,h`.")
    parser.add_argument("--loop", action="store_true", help="Apply whole-clip cyclic root offset & seam blending.")
    parser.add_argument("--smooth", type=str, default=None, choices=["dance", "subtle", "raw"], help="Filter preset (default: dance).")
    parser.add_argument("--butter-cutoff", type=float, default=None, help="Override Butterworth low-pass cutoff (Hz).")
    parser.add_argument("--speed", type=float, default=1.0, help="Playback speed multiplier.")
    parser.add_argument("--mirror", action="store_true", help="Mirror motion left <-> right.")
    parser.add_argument("--no-face", action="store_true", help="Disable facial expression extraction.")
    parser.add_argument("--static-camera", action=argparse.BooleanOptionalAction, default=True, help="Assume static camera.")
    parser.add_argument("--camera-mode", type=str, default=None, choices=["auto", "static", "moving", "inplace"], help="Root & zoom camera handling mode (default: auto).")
    parser.add_argument("--shot-cut-thresh", type=float, default=0.42, help="Shot-cut detector sensitivity for multi-angle K-pop MVs.")
    parser.add_argument("--max-spin-deg-per-sec", type=float, default=None, help="Turn-safe max pelvis spin rate (deg/s, 0 disables; default: 540).")
    parser.add_argument("--skirt-clearance", action=argparse.BooleanOptionalAction, default=None, help="Enable anime pleated-skirt/torso wrist clearance (default: enabled).")
    parser.add_argument("--kpop", action="store_true", help="K-pop choreography MV preset (defaults to auto moving-camera, 60fps Squad upsampling, dance smoothing, 540 deg/s spin limit, skirt clearance; explicit flags override).")
    parser.add_argument("--duet", action="store_true", help="Extract & retarget two simultaneous dancers into <stem>_dancerA.vrma, <stem>_dancerB.vrma, and <stem>_duet_manifest.json.")
    parser.add_argument("--duet-min-separation", type=float, default=0.55, help="Minimum horizontal pelvis clearance (meters) between duet dancers.")
    parser.add_argument("--no-audio", action="store_true", help="Skip paired audio extraction/copy.")
    parser.add_argument("--no-skeleton", action="store_true", help="Skip streaming skeleton-overlay MP4 + contact sheet.")
    parser.add_argument("--skeleton-mp4", type=Path, default=None, help="Explicit path for skeleton overlay MP4.")
    parser.add_argument("--preview-filmstrip", nargs="?", const="AUTO", default=None, help="Render 1920x720 Blender QA filmstrip.")
    parser.add_argument("--deploy", action="store_true", help="Copy exported .vrma + paired audio to MiyukiDesktop dances folder.")
    parser.add_argument("--deploy-dir", type=Path, default=None, help="Override deploy directory.")
    parser.add_argument("--device", type=str, default="cuda", choices=["cuda", "cpu"], help="Inference device for RTMW3D-x.")
    parser.add_argument("--offline", action="store_true", help="Require cached ONNX weights offline.")
    parser.add_argument("--mocap-python", type=Path, default=None, help="Path to ComfyUI_3D_env python.exe.")
    parser.add_argument("--blender", type=Path, default=None, help="Path to Blender 5.3 blender.exe.")
    parser.add_argument("--cache-dir", type=Path, default=None, help="Cached ONNX model directory.")
    parser.add_argument("--vrm", type=Path, default=DEFAULT_VRM_PATH, help="Base VRM 1.0 model path.")
    return parser


def resolve_cli_options(args: argparse.Namespace) -> argparse.Namespace:
    """Applies --kpop preset defaults ONLY for options not explicitly specified by the user."""
    if args.smooth is None:
        args.smooth = "dance"
    if args.camera_mode is None:
        args.camera_mode = "auto"
    if args.skirt_clearance is None:
        args.skirt_clearance = True
    if args.max_spin_deg_per_sec is None:
        args.max_spin_deg_per_sec = 540.0
    if args.fps is None:
        args.fps = 60.0 if args.kpop else 0.0
    return args


def main() -> int:
    parser = build_arg_parser()
    args = resolve_cli_options(parser.parse_args())

    resolved_paths = resolve_mocap_paths(
        mocap_python=args.mocap_python,
        blender_exe=args.blender,
        cache_dir=args.cache_dir,
    )
    if not resolved_paths["mocap_python"].exists():
        raise FileNotFoundError(f"Mocap Python not found: {resolved_paths['mocap_python']}")
    if not resolved_paths["blender"].exists():
        raise FileNotFoundError(f"Blender executable not found: {resolved_paths['blender']}")

    if args.batch is not None:
        if args.backend != "rtmw3d":
            raise ValueError("--batch requires --backend rtmw3d.")
        batch_dir = args.batch.resolve()
        if not batch_dir.is_dir():
            raise FileNotFoundError(f"Batch folder not found: {batch_dir}")
        videos = sorted(p for p in batch_dir.iterdir() if p.is_file() and p.suffix.lower() in VIDEO_EXTENSIONS)
        if not videos:
            raise FileNotFoundError(f"No video files ({', '.join(sorted(VIDEO_EXTENSIONS))}) found in {batch_dir}")

        out_dir = (
            args.output.parent if (args.output is not None and args.output.suffix.lower() == ".vrma")
            else (args.output if args.output is not None else REPO_ROOT / "renders" / "mocap")
        ).resolve()
        out_dir.mkdir(parents=True, exist_ok=True)
        for vp in videos:
            out_vrma = out_dir / f"{vp.stem}.vrma"
            process_single_item(args, resolved_paths, video_path=vp, smpl_npz=None, output_vrma=out_vrma)
        return 0

    if args.backend == "rtmw3d":
        if args.video is None:
            raise ValueError("--video (or --batch) is required when --backend rtmw3d.")
        if not args.video.exists():
            raise FileNotFoundError(f"Input video not found: {args.video}")
        stem = args.video.stem
    else:
        if args.smpl_npz is None:
            raise ValueError("--smpl-npz is required when --backend smpl_npz.")
        if not args.smpl_npz.exists():
            raise FileNotFoundError(f"Input SMPL npz not found: {args.smpl_npz}")
        stem = args.smpl_npz.stem

    output_vrma = args.output if args.output is not None else (REPO_ROOT / "renders" / "mocap" / f"{stem}.vrma")
    if output_vrma.suffix.lower() != ".vrma":
        output_vrma = output_vrma.with_suffix(".vrma")
    if args.duet:
        if args.backend != "rtmw3d" or args.video is None:
            raise ValueError("--duet requires --backend rtmw3d and --video.")
        process_duet_item(args, resolved_paths, video_path=args.video, output_base_vrma=output_vrma)
        return 0
    process_single_item(args, resolved_paths, video_path=args.video, smpl_npz=args.smpl_npz, output_vrma=output_vrma)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
