"""
Stage 2 Integrator for Joyful Pascal AAA 3D Asset Pipeline (tools/comfy3d/run_stage2_integrate.py).

Executes the full end-to-end integration from selected Stage 1 3D assets to verified Unity VRMs:
  1. Stops & unloads ComfyUI 3D server cleanly (`POST /free` + stop) so GPU VRAM is 100% free.
  2. Runs Blender 5.3 Character 2.0 refinery (`scripts/blender_character_2_0.py`) on backups/shiba_miyuki_v1_backup.vrm.
  3. Runs Blender 5.3 Wardrobe 3.0 builder (`scripts/blender_wardrobe_3_0.py`).
  4. Runs Blender 5.3 Stage 2 AAA Asset Integrator (`tools/comfy3d/blender_integrate_aaa_assets.py`):
     - Retopology / decimation + UV unwrap + Cycles high-to-low Normal/AO/SpecMask baking + MToon de-lighting
     - Exact anatomical fitting & bone rigging for selected TRELLIS.2 / Hunyuan3D-2.1 assets
     - Shape-key-safe sculpted 3D upper eyelashes on Face
  5. Runs VRM 1.0 Binary Finalizer & 2K Hero Texture Bakery (`scripts/bake_character_2_0.py --aaa-bakes-dir ...`):
     - 2K HSR/Blue Archive jewel eyes + warm face texture
     - 2K UV-aligned anti-moire hair strand normal map + 2K HSR midnight-indigo hair albedo
     - Embeds baked Stage 2 Normal/Albedo/Shade textures into VRM & syncs ZZZ _SpecMaskMap PNGs to Desktop & Studio
     - Runs full VRM integrity checks & syncs shiba_miyuki.vrm to Unity Desktop & Studio (never touching Android VRM!)
  6. Optionally renders Blender multi-angle QA sheet & Unity Desktop/Studio GPU showcase renders.
"""

import argparse
import json
import os
import shutil
import subprocess
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(os.path.dirname(SCRIPT_DIR))
BLENDER_EXE = r"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"
UNITY_EXE = r"C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe"
LAUNCHER_PS1 = os.path.join(SCRIPT_DIR, "launch_comfy3d_ui.ps1")


def run_step(label: str, cmd: list[str]) -> None:
    print(f"\n=== [Stage2] {label} ===", flush=True)
    res = subprocess.run(cmd, check=False)
    if res.returncode != 0:
        raise RuntimeError(f"Stage 2 step failed ({label}) with exit code {res.returncode}")


def stop_comfy3d() -> None:
    subprocess.run(
        ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", LAUNCHER_PS1, "-Stop"],
        check=False,
    )


def ensure_no_unity_running() -> None:
    out = subprocess.check_output(
        ["powershell", "-NoProfile", "-Command", "@(Get-Process Unity -ErrorAction SilentlyContinue).Count"],
        text=True,
    ).strip()
    if int(out or "0") != 0:
        raise RuntimeError(f"Found {out} running Unity.exe process(es). Close Unity before running Stage 2.")


def sync_specmasks_to_unity(bakes_dir: str) -> None:
    spec_src_dir = os.path.join(bakes_dir, "specmasks")
    if not os.path.isdir(spec_src_dir):
        return
    targets = [
        os.path.join(REPO_ROOT, "unity-miyuki-desktop", "Assets", "Resources", "Textures", "SpecMasks"),
        os.path.join(REPO_ROOT, "unity-miyuki-studio", "Assets", "Resources", "Textures", "SpecMasks"),
    ]
    for dst_dir in targets:
        os.makedirs(dst_dir, exist_ok=True)
        for fn in os.listdir(spec_src_dir):
            if fn.lower().endswith(".png"):
                dst_png = os.path.join(dst_dir, fn)
                shutil.copy2(os.path.join(spec_src_dir, fn), dst_png)
                meta_path = dst_png + ".meta"
                if os.path.exists(meta_path):
                    txt = open(meta_path, "r", encoding="utf-8").read()
                    if "sRGBTexture: 1" in txt:
                        open(meta_path, "w", encoding="utf-8", newline="\n").write(txt.replace("sRGBTexture: 1", "sRGBTexture: 0"))
                print(f"  [SpecMask Sync] {fn} -> {dst_dir}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Stage 2: Integrate selected AAA 3D assets into Miyuki VRM + Unity")
    parser.add_argument("--manifest", default=os.path.join(REPO_ROOT, "aaa_asset_manifest.json"))
    parser.add_argument("--selection", default=os.path.join(REPO_ROOT, "renders", "aaa_stage1", "stage1_selection.json"))
    parser.add_argument("--round", type=int, default=1)
    parser.add_argument("--base-vrm", default=os.path.join(REPO_ROOT, "backups", "shiba_miyuki_v1_backup.vrm"))
    parser.add_argument("--output-vrm", default=os.path.join(REPO_ROOT, "shiba_miyuki.vrm"))
    parser.add_argument("--bakes-dir", default=os.path.join(REPO_ROOT, "renders", "aaa_stage2_bakes"))
    parser.add_argument("--skip-blender-base", action="store_true", help="Reuse cached _char2_wardrobe3_tmp.vrm")
    parser.add_argument("--capture-unity", action="store_true", help="Run Unity Desktop Phase 1-2 GPU showcase captures after sync")
    args = parser.parse_args()

    with open(args.selection, "r", encoding="utf-8") as f:
        sel = json.load(f)
    if sel.get("status") == "awaiting_manual_selection":
        print("ERROR: Stage 1 selection is still awaiting manual selection. Pick seeds first.", file=sys.stderr)
        return 2

    # 1. Always stop ComfyUI 3D before heavy Blender / Unity GPU work
    stop_comfy3d()

    tmp_dir = os.path.join(os.environ.get("TEMP", "."), "joyful_pascal_stage2")
    os.makedirs(tmp_dir, exist_ok=True)
    char2_vrm = os.path.join(tmp_dir, "miyuki_char2_tmp.vrm")
    ward3_vrm = os.path.join(tmp_dir, "miyuki_ward3_tmp.vrm")
    aaa_vrm = os.path.join(tmp_dir, "miyuki_aaa_integrated_tmp.vrm")

    # 2 & 3. Build Character 2.0 + Wardrobe 3.0 base VRM
    if not (args.skip_blender_base and os.path.exists(ward3_vrm)):
        run_step(
            "Blender 5.3 Character 2.0 Refinery",
            [
                BLENDER_EXE,
                "--background",
                "--python",
                os.path.join(REPO_ROOT, "scripts", "blender_character_2_0.py"),
                "--",
                "--input",
                args.base_vrm,
                "--output",
                char2_vrm,
            ],
        )
        run_step(
            "Blender 5.3 Wardrobe 3.0 Builder",
            [
                BLENDER_EXE,
                "--background",
                "--python",
                os.path.join(REPO_ROOT, "scripts", "blender_wardrobe_3_0.py"),
                "--",
                "--input",
                char2_vrm,
                "--output",
                ward3_vrm,
            ],
        )

    # 4. Blender 5.3 Stage 2 AAA Asset Integration (Retopo + UV + High-to-Low Normal/AO/SpecMask Baking + Rigging + 3D Lashes)
    run_step(
        "Blender 5.3 Stage 2 AAA Integration & Cycles High-to-Low Baking",
        [
            BLENDER_EXE,
            "--background",
            "--python-exit-code",
            "1",
            "--python",
            os.path.join(SCRIPT_DIR, "blender_integrate_aaa_assets.py"),
            "--",
            "--input",
            ward3_vrm,
            "--output",
            aaa_vrm,
            "--manifest",
            args.manifest,
            "--selection",
            args.selection,
            "--bakes-dir",
            args.bakes_dir,
            "--round",
            str(args.round),
        ],
    )

    # 5. VRM 1.0 Binary Finalizer + 2K Hero Face/Eyes/Hair + Hair Strand Normal + Stage 2 Baked Texture Embedding + Sync
    run_step(
        "VRM 1.0 Finalizer, 2K Hero Texture Bakery & Desktop/Studio Sync",
        [
            sys.executable,
            os.path.join(REPO_ROOT, "scripts", "bake_character_2_0.py"),
            "--input",
            aaa_vrm,
            "--output",
            args.output_vrm,
            "--aaa-bakes-dir",
            args.bakes_dir,
        ],
    )

    # Sync baked ZZZ SpecMask textures to Desktop + Studio Resources/Textures/SpecMasks/
    sync_specmasks_to_unity(args.bakes_dir)

    # 5B. Round 3 Phase 3B: Bake TRELLIS.2 Desk Hero Props & Rebuild Cozy Study Desk GLB (Desktop + Studio Parity)
    if args.round >= 3:
        run_step(
            "Blender 5.3 Stage 2 Desk Hero Props Retopo & Cycles High-to-Low Baking",
            [
                BLENDER_EXE,
                "--background",
                "--python-exit-code",
                "1",
                "--python",
                os.path.join(SCRIPT_DIR, "blender_bake_desk_props.py"),
                "--",
                "--manifest",
                args.manifest,
                "--selection",
                args.selection,
                "--bakes-dir",
                args.bakes_dir,
                "--round",
                str(args.round),
            ],
        )
        run_step(
            "Blender 5.3 Cozy Study Desk GLB Authoring & Cycles GI Lightmap Baking",
            [
                BLENDER_EXE,
                "--background",
                "--python-exit-code",
                "1",
                "--python",
                os.path.join(REPO_ROOT, "scripts", "author_cozy_study_desk.py"),
            ],
        )

    # 6. Optional Unity Desktop GPU Showcase Render Capture (never with -nographics!)
    if args.capture_unity:
        ensure_no_unity_running()
        log_path = os.path.join(os.environ.get("TEMP", "."), "desktop_aaa_capture.log")
        run_step(
            "Unity Desktop GPU Showcase Render Capture (Phase12RenderCapture)",
            [
                UNITY_EXE,
                "-batchmode",
                "-projectPath",
                os.path.join(REPO_ROOT, "unity-miyuki-desktop"),
                "-executeMethod",
                "JoyfulPascal.Desktop.Editor.Phase12RenderCapture.CaptureAll",
                "-logFile",
                log_path,
            ],
        )

    print(f"\n[Stage2] COMPLETED CLEANLY -> {args.output_vrm}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
