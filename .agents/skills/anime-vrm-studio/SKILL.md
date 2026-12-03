---
name: anime-vrm-studio
description: >-
  Creates and upgrades AAA-quality 3D anime VRM 1.0 characters 100%
  automatically from a config/template base or via an optional VRoid Studio
  co-pilot workflow. Use when the user asks to create a detailed 3D anime
  character, upgrade a .vrm avatar's geometry/textures/MToon10 shading/outlines/pose,
  bake GPU body morphs and SpringBone colliders, or run multi-angle visual QA
  in Blender 5.3 and Unity/Three.js.
---

# Anime VRM Studio (Zero-Input AAA Character Pipeline)

Produces high-detail VRM 1.0 anime characters **100% automatically** starting from the bundled reusable VRM 1.0 base template (`resources/templates/anime_female_base_vrm1.vrm`) or an existing `.vrm`, with headless Blender 5.3 geometry/normal refinement, 3D-to-UV anatomical texture auto-painting, 2K upscaling, MToon10 cel-shading presets, GPU body morphs, SpringBone collider tuning, and multi-angle visual QA.

## Modes

* **Mode A — 100% Automated Zero-Input Pipeline *(Default)***:
  Create a brand-new character from `character_config.json` (no `--input` needed; defaults to `resources/templates/anime_female_base_vrm1.vrm` + `--recolor-from-config`) or upgrade an existing `.vrm` directly.
* **Mode B — Optional 5-Minute VRoid Co-Pilot + Optional Meshy 3D Props**:
  Use [prep_vroid_kit.py](./scripts/prep_vroid_kit.py) and [the VRoid export guide](./references/vroid-export-guide.md) only when the user wants custom VRoid Studio hairstyles; optionally attach Meshy-generated 3D props onto `Head`/`UpperChest` in Blender.
* **Mode C — Local ComfyUI 3D Two-Stage AAA Pipeline (`TRELLIS.2` + `Hunyuan3D-2.1` + `Illustrious-XL`)**:
  Upgrade character accessories, outfits, footwear, and desk/scene props 100% locally via an isolated ComfyUI 3D environment (`127.0.0.1:8189`), driven by `aaa_asset_manifest.json` with a mandatory Stage 1 multi-angle visual QA gate before Stage 2 Blender 5.3 retopo/baking/rigging and Unity URP deployment.
* **Mode D — Local GPU Video-to-Mocap `.vrma` Pipeline (`RTMW3D-x` + Blender 5.3 `bpy.ops.export_scene.vrma`)**:
  Convert any local dance/reference `.mp4`/`.mov`/`.webm` (or SMPL/GVHMR `.npz`) 100% locally on GPU into a cleaned, foot-locked, 30-finger VRM Animation 1.0 (`.vrma`) + paired `.wav` audio package deployable straight into `%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\dances\`.

## Automated Workflow (Mode A)

### Step 1: Blender 5.3 Mesh, Boot/Hair Split & Normal Refinery
Splits shared hair/boot materials (preventing hair matcap bleed onto boots), adds subtle 3D volume to upper hair/bangs, applies optional `face_sculpt` parameters safely across all shape keys, and computes shape-key-safe ellipsoid-blended facial split normals:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" --background `
  --python "<SKILL_DIR>/scripts/blender_aaa_refinery.py" -- `
  --output "<refined_tmp.vrm>" `
  --config "<character_config.json>" `
  --add-accessories miyuki
```

Pass `--input "<existing.vrm>"` to upgrade an existing model instead of starting from the template.

### Step 2: 3D-to-UV Auto-Paint, 2K Upscale, MToon10, Morphs & Verification
Upscales 1K diffuse textures to 2K, auto-paints 3D-to-UV cheek blush, cheek highlights, lip gloss, and vibrant irises (add `--recolor-from-config` when generating a new character from a config palette), rasterizes a 3D-aware face outline mask (`0` on nose/lips, `1` on outer jawline), applies MToon10 presets, bakes the 4 GPU body morphs, verifies the `hips` SpringBone collider, and validates container integrity:

```powershell
py -3.12 "<SKILL_DIR>/scripts/bake_and_verify_vrm.py" `
  --input "<refined_tmp.vrm>" `
  --output "<final.vrm>" `
  --config "<character_config.json>" `
  --recolor-from-config
```

Confirm `ALL VRM INTEGRITY CHECKS PASSED` before deploying.

### Step 3: Multi-Angle Visual QA Sheet
Render front, 3/4, side, and face close-up views (with relaxed curved-finger A-pose and 3-point studio lighting) and optionally stitch a labeled Before vs. After comparison sheet:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" --background `
  --python "<SKILL_DIR>/scripts/render_qa_sheet.py" -- `
  --vrm "<final.vrm>" `
  --out-dir "<qa_dir>" `
  --prefix "qa" `
  --compare-before "<before.vrm>"
```

Inspect `<qa_dir>/qa_comparison.png` and `<qa_dir>/qa_face.png` with `read_file` to verify zero nose-tip outline speck, jet-black boots, smooth face normals, and inward finger curls.

### Step 4: Unity & WebView Runtime Lookdev & Shared Core Package
Consult [the MToon10 & URP lookdev guide](./references/mtoon10-urp-lookdev.md) when syncing the final `.vrm` to Unity URP (`MToon10`, HSR/ZZZ `MiyukiAAAAnimeToon`/`MiyukiAAAAnimeHair`/`MiyukiAAAAnimeSheer` shaders, 3-point rig, URP Volume Bloom/Neutral Tonemapping) and Three.js `@pixiv/three-vrm` viewers, including full 30-finger cascading idle curl.

#### Animation 2.1 Authoring, QA & Shared Core (`packages-shared/com.joyfulpascal.miyuki.core/`)
- **Curve Engine & Data-Driven Choreography (`scripts/anime_motion_core.py`, `scripts/clip_specs/*.json`, `scripts/clip_specs/hand_poses.json`):** `ScalarTrack`/`Vec3Track`/`AngleTrack` support `auto` (Fritsch-Carlson monotone PCHIP default), `tcb` (Kochanek-Bartels overshoot), `hold` (zero-velocity quintic for true contacts/holds), and `hit` tangent modes with analytic derivatives and cyclic seam wrapping. Hand frames are quaternion-slerped from `hand_poses.json`, IK uses soft extension falloff, and `apply_secondary_motion` runs a post-bake critically-damped 2nd-order spring pass (with contact-mask zeroing and loop pre-roll) plus loop-periodic micro-noise. Dance clips (`author_dance_animations.py`) author on beat grids (`{"beat": x}`) with asymmetric down-beat bounce and `Dance_Crystal_Idol_Step` head spotting.
- **Motion Metrics & Preview QA (`scripts/motion_metrics.py`, `scripts/plot_motion_curves.py`, `scripts/render_motion_filmstrips.py`, `scripts/render_motion_previews.py`):** Evaluates angular speed/acceleration (`max_dOmega`, `p99_dOmega`), dead-stop events, loop seam errors, and ankle slide; generates ω curve comparison plots (`renders/motion_qa/curves_<clip>.png`), 6-frame `1920x720` filmstrips (`filmstrip_<clip>.png`), and 30 fps H.264 MP4 previews + 4x4 `1920x1080` contact sheets (`preview_<clip>_contact.png` via `--contact-sheets`).
- **Shared Unity Core Package (`packages-shared/com.joyfulpascal.miyuki.core/`):** Local `file:` UPM package (`JoyfulPascal.Miyuki.Core`) shared by `unity-miyuki-desktop` and `unity-miyuki-studio` containing `VrmaMotionLoader`, `VmdMotionParser`, `MiyukiContactShadow` (`.cs` + `.shader`), all 5 URP render features (`HairShadow`, `OutlineNormalUtility`, `Outline`, `KawaseBlur`, `OverlaySsaa`), `MiyukiBackdropController`, `MiyukiCameraDirector`, and `MiyukiDanceController` (decoupled via `IMiyukiAvatarPoseHost`, `IMiyukiDanceWardrobeHost`, `IMiyukiDanceActivityHost` in `MiyukiCoreInterfaces.cs`). Remaining duplicated project files, GLBs, VRM, SpecMasks, and shaders are guarded by `tools/parity/check_parity.py` + `tools/parity/parity_allowlist.json`.

## Local ComfyUI 3D Two-Stage AAA Pipeline (Mode C)

Use Mode C to generate high-detail 3D anime accessories, outfits, boots, and desk hero props **100% locally** on a 12 GB VRAM GPU (e.g., RTX 4070 Ti) without touching any existing ComfyUI Desktop `.venv`.

### Isolated Environment & 12 GB VRAM Sequential Execution Discipline
1. **Isolated Server (`127.0.0.1:8189`)**: Launch the dedicated `cu128` Python 3.12 ComfyUI 3D environment via `tools/comfy3d/launch_comfy3d_ui.ps1` (passing `--lowvram --disable-auto-launch` and sharing read-only model checkpoints via `extra_model_paths.yaml` while keeping ComfyUI Desktop `.venv` untouched).
2. **Sequential Model Unloading (`POST /free`)**: Always flush GPU VRAM via `POST /free` (`{"unload_models": true, "free_memory": true}`) between:
   - `Illustrious-XL` 2D concept generation + `BiRefNet` cutout extraction
   - `TRELLIS.2-4B-FP8` (hard-surface accessories & desk hero props: headphones, glasses, crests, hairpins, teacup, saucer, plushie, CAD terminal)
   - `Hunyuan3D-2.1` Shape -> `POST /free` -> `Hunyuan3D-2.1` Paint (organic outfits & footwear: dresses, cardigans, boots, slippers)
3. **Zero Concurrent GPU Engines**: Stop the ComfyUI 3D server (`launch_comfy3d_ui.ps1 -Stop` or `--stop-after`) *before* launching Blender GPU bakes or Unity GPU PlayMode / render captures. Never run two `Unity.exe` processes concurrently (`@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0`).

### Config-Driven Manifest (`aaa_asset_manifest.json`)
Every generated asset is declared in `aaa_asset_manifest.json` so the pipeline stays character-agnostic and reproducible:

```json
{
  "character_config": "character_config.json",
  "comfy3d": {
    "host": "127.0.0.1",
    "port": 8189,
    "illustrious_checkpoint": "<sdxl_checkpoint.safetensors>"
  },
  "assets": [
    {
      "id": "desk_prop_teacup",
      "round": 3,
      "kind": "scene_prop",
      "generator": "trellis2",
      "target_glb": "miyuki_cozy_study_desk.glb",
      "target_node": "Prop_Teacup",
      "preserve_shader": "JoyfulPascal/AnimeCelToon",
      "target_tris": 3400,
      "bake_size": 1024,
      "delight_strength": 0.62,
      "bake_maps": ["albedo", "normal", "ao"],
      "candidates": 2,
      "seeds": [93111, 93149],
      "concept_prompt": "...",
      "concept_negative": "...",
      "trellis2_overrides": { "pipeline_type": "1024_cascade", "target_face_num": 90000, "texture_size": 1024 }
    }
  ]
}
```
Supported `kind` values: `vrm_accessory`, `vrm_hair_ornament`, `vrm_outfit`, `vrm_outfit_footwear`, `scene_prop`. Optional `yaw_offset_deg` adjusts prop facing prior to desk/VRM baking. Avoid putting negative nouns (e.g., `"no saucer"`) in positive CLIP prompts—place excluded objects solely in `concept_negative`.

### Stage 1 — Concept Generation, 3D Candidates & Mandatory Visual QA Gate
```powershell
# 1) Fast 2D concept & BiRefNet cutout gating (inspect *_cutout.png via read_file before spending 3D VRAM)
py -3.12 tools/comfy3d/run_stage1_generate.py --round 3 --concepts-only

# 2) Generate 3D meshes + Blender 5.3 4-angle contact sheets (Front, 3/4, Side, Back + Concept)
py -3.12 tools/comfy3d/run_stage1_generate.py --round 3 --mode auto `
  --only-seeds honor_boots:91047 --only-seeds desk_prop_teacup:93111 `
  --select honor_boots:91047 --select desk_prop_teacup:93111

# 3) Re-roll any defective candidate & lock final selections, stopping ComfyUI cleanly
py -3.12 tools/comfy3d/run_stage1_generate.py --round 3 --mode manual `
  --reroll desk_prop_plushie:93599 --select desk_prop_plushie:93599 --stop-after
```
Inspect every `renders/aaa_stage1/<asset_id>/seed_<seed>_sheet.png` via `read_file` before advancing to Stage 2. Selections lock into `renders/aaa_stage1/stage1_selection.json` (`status: "ready_for_stage2"`).

### Stage 2 — Blender 5.3 Retopo, Cycles Baking, Rigging & Scene Integration
```powershell
# Ensure ComfyUI 3D is stopped and 0 Unity instances are running
powershell -NoProfile -ExecutionPolicy Bypass -File tools/comfy3d/launch_comfy3d_ui.ps1 -Stop
py -3.12 tools/comfy3d/run_stage2_integrate.py --round 3
```
Stage 2 runs sequentially:
1. Rebuilds the base character + wardrobe meshes and invokes `tools/comfy3d/blender_integrate_aaa_assets.py` (retopology to `target_tris`, UV pack, Cycles Selected-to-Active Normal/AO/Emit-Albedo baking, bone weighting with zero unweighted/`neutral_bone` vertices, LBS-exact morph preservation across all 6 body/sit/desk-drape blendshapes, and Option 1 Visible-Hands ASMR cuff safety).
2. Runs `scripts/bake_character_2_0.py` to de-light baked textures for MToon10, author 2K hair strand normals, uniform/dress-shirt 2K normals + `_SpecMaskMap`, sheer crystalline lace alpha polish, verify all VRM integrity invariants, and sync `shiba_miyuki.vrm` + linear `_SpecMaskMap` PNGs to both Desktop & Studio Unity projects.
3. For Round 3+, runs `tools/comfy3d/blender_bake_desk_props.py` (retopo + Cycles 1024px Normal/Local-AO/Emit-Albedo bake + MToon de-lighting + ray-miss normal sanitization) followed by `scripts/author_cozy_study_desk.py` (integrates TRELLIS.2 props into `Prop_Teacup`, `Prop_Saucer`, `Prop_Plushie`, `HoloMonitor_Main`/`HoloMonitor_Sub` with preserved node names and re-baked Cycles GI lightmaps) and syncs `miyuki_cozy_study_desk.glb` to both Unity projects.

### Extracting a New Base Template (Optional Maintenance)
Use [extract_base_template.py](./scripts/extract_base_template.py) to extract a fresh reusable template into `resources/templates/`.

## Local GPU Video-to-Mocap `.vrma` Pipeline (Mode D)

Converts local dance/reference videos (or pre-exported SMPL/GVHMR `.npz` files) 100% locally into VRM Animation 1.0 (`.vrma`) + paired audio + skeleton QA + confidence quality reports ready for Unity `VrmaMotionLoader` / `MiyukiDanceController`.

### Environment, Path Precedence & Cached Model Weights
- **Path Precedence:** `CLI flag (-MocapPython / -Blender / -CacheDir)` > `env vars (JP_MOCAP_PYTHON, JP_BLENDER_EXE, JP_MOCAP_MODELS)` > optional `tools/mocap/mocap_config.json` > repo defaults.
- **Python Environment:** Reuses `C:\Users\super\Documents\ComfyUI_3D_env` (`onnxruntime-gpu==1.23.2` matching `torch 2.8.0+cu128` CUDA 12 + cuDNN 9 DLLs, plus `rtmlib` installed via `--no-deps`, `av` PyAV, `scipy`, `numpy`, `Pillow`, `opencv-python`). Never modifies `C:\Users\super\Documents\ComfyUI\.venv`.
- **Cached Open Weights (`C:\Users\super\Documents\ComfyUI\models\mocap\`):** Pinned SHA-256 verification in `tools/mocap/setup_mocap_env.py`:
  - Person detector: `yolox_m_humanart.onnx` (`3DEA6513...`)
  - 3D whole-body pose: `rtmw3d-x_8xb64_cocktail14-384x288-b0a0eab7_20240626.onnx` (`4A289C0E...`, 133 whole-body 3D keypoints: body + 42 hand landmarks + 68 face landmarks)

```powershell
# 1) First-time setup or offline verification (validates CUDAExecutionProvider + pinned SHA-256)
& "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" tools\mocap\setup_mocap_env.py --verify-only

# 2) One-command Video -> Segment-Direction 3D Motion -> Blender 5.3 .vrma + audio + skeleton QA + deploy
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mocap\run_video_to_vrma.ps1 `
  -Video "path\to\dance.mp4" `
  -Output "renders\mocap\my_dance.vrma" `
  -Smooth dance -Loop -PreviewFilmstrip -Offline -Deploy

# 3) Batch folder, trimming, multi-person tracking & transforms
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mocap\run_video_to_vrma.ps1 `
  -Batch "path\to\videos_dir" -Output "renders\mocap" `
  -Start 1.5 -End 12.0 -PersonIndex 0 -Speed 1.0 -Mirror -PreviewFilmstrip -Offline

# 4) Pluggable SMPL / GVHMR .npz backend (bypasses video extraction, shares solver + Blender VRMA export)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\mocap\run_video_to_vrma.ps1 `
  -Backend smpl_npz -SmplNpz "path\to\gvhmr_motion.npz" `
  -Output "renders\mocap\gvhmr_dance.vrma" -Loop -PreviewFilmstrip
```

### Pipeline Stages & Visual QA Gate (Mocap 1.1)
1. **`tools/mocap/extract_video_pose3d.py`:** Lazy streaming PyAV decode (`iter_decoded_video_frames`, never buffering full videos in RAM), container/frame display-matrix rotation handling (`frame.rotation`), ByteTrack-style primary dancer tracker (`min_iou=0.30`, velocity prediction, 15-frame lost-track timeout + nearest re-acquire, `--person-index N` ranked by `area * centrality`, `--seed-bbox x,y,w,h`), true-FPS timestamp preservation (`--fps 0` native, never mislabeling `29.97` as `30`), PTS-aligned & trimmed PCM `.wav` audio (`--start`/`--end`/`--max-frames`), streaming `<out>_skeleton.mp4` + 4x4 `1920x1080` `<out>_skeleton_contact.png`, and `<out>_quality.json` low-confidence span warnings (`<0.45` for `>=0.5 s`).
2. **`tools/mocap/clean_and_solve_motion.py`:** L/R label swap recovery (bone-length & velocity consistency), confidence-gated Hampel outlier rejection, confidence-weighted zero-phase Butterworth / SavGol smoothing (`--smooth dance|subtle|raw`, `--butter-cutoff`, no causal One-Euro by default), independent 3D pelvis/chest/head quaternion frames with `>90°/frame` yaw-jump rejection, measured limb unit directions & clavicle height relative to neck, rebuilt ankles + matching root clamp/offset + 5-frame foot locking + pelvis-reach pass (`>=3°` knee bend), whole-clip cyclic `--loop` root drift distribution preserving seam foot locks, pose-space resampling (`lerp` positions, `slerp` orientations) for `--fps`/`--speed`, `--mirror`, `--static-camera` warning, MCP+PIP+DIP finger curls with MCP splay & thumb-tip–index opposition, and face EAR/MAR -> `blinkLeft`/`blinkRight`/`aa`/`oh` (`--no-face`).
3. **`tools/mocap/blender_retarget_to_vrma.py`:** Imports `shiba_miyuki.vrm` in Blender 5.3, disconnects `J_Bip_C_Hips` (`use_connect = False`), distributes pelvis->chest (`0.35/0.35/0.30`) and chest->head (`0.38/0.62`), applies swing-twist segment-direction retargeting with Python-cached FK (`view_layer.update()` reduced to once per frame), keyframes VRM1 expression preview tracks natively (with `tools/mocap/vrma_inject_expressions.py` spec fallback), exports `.vrma` via `bpy.ops.export_scene.vrma`, and renders a 6-frame `1920x720` Blender QA filmstrip.
4. **Visual QA Gate & Unity Runtime Parity:** Inspect `<out>_skeleton_contact.png`, `<out>_blender_qa.png`, and Unity GPU playback (`Phase34RenderCapture.CaptureMocapVrmaFilmstrip` -> `unity_vrma_showcase.png` / `filmstrip_Unity_Mocap_VRMA.png`) via `read_file`. In Unity, `MiyukiUnityBridge.ApplyVrmaHipsOffset` / `ApplyVrmaBoneNormalizedRotation` retargets VRM 1.0 T-pose normalized rotations against `characterAnimator.avatar.humanDescription.skeleton` and enforces `EnsureDanceFeetAboveFloor`.
