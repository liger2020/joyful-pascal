# Animation 2.0 Implementation Plan — Shiba Miyuki (Joyful Pascal)

> **Superseded / Extended by Animation 2.1 & Mocap 1.1:** See [MOTION_2_1_PLAN.md](./MOTION_2_1_PLAN.md) for the Animation 2.1 curve engine (PCHIP/TCB/hold/hit), post-bake secondary springs, data-driven `scripts/clip_specs/*.json`, beat-grid choreography, Mocap 1.1 segment-direction retargeting & native VRMA expressions, shared `packages-shared/com.joyfulpascal.miyuki.core/` UPM package, and `tools/parity/check_parity.py`.

**Status:** Approved — Executing sequentially in two bounded rounds (Round A -> Round B).  
**Motion Personality:** Graceful HSR / ZZZ Hybrid (asymmetric contrapposto silhouettes, anticipation/overshoot/settle, gaze-leads-hand, velocity-driven wrist follow-through, cascading 30-finger choreography, grounded stance-foot locking).  
**Smoke Test Default (Stage B):** Self-rendered reference video round-trip (deterministic local `.mp4` generated from known dance motion to validate end-to-end video -> 3D pose -> `.vrma` -> Unity playback without external downloads).

---

## Architecture Overview

Animation 2.0 upgrades Shiba Miyuki's motion quality across two complementary stages while keeping full parity between `unity-miyuki-desktop` and `unity-miyuki-studio` and preserving every existing test and visual contract:

1. **Stage A (Round A — Built-In Anime Motion 2.0 Overhaul):** Replaces rigid sinusoidal / mirror-symmetric procedural authoring in Blender and Unity with a shared Hermite/keyframe spline & anime kinematics library (`scripts/anime_motion_core.py`), overhauls all 7 Mellow Days+ desk/seated clips, all 3 multi-bar looping dances (fixing the `Dance_Crystal_Idol_Step` 360-degree spin-unwind bug and sliding feet), all 7 standing gestures, quintic gesture cross-fade + smooth live `0.22s` dance entry/switch blending, and adds 6-frame `1920x720` Motion Filmstrip QA.
2. **Stage B (Round B — 100% Local GPU Video-to-Mocap `.vrma` Pipeline):** Adds an offline local GPU video-to-VRMA pipeline (`tools/mocap/`) using `rtmlib` + open-weight `RTMW3D-x` (133 whole-body 3D keypoints on CUDA `onnxruntime`) and Blender 5.3's native VRM Animation exporter (`bpy.ops.export_scene.vrma`) so any local dance/reference `.mp4` can be converted cleanly into a drop-in `.vrma` + paired audio package deployable to `%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\dances\`.

---

## Protected Contracts & Invariants (Both Rounds)

Every stage must preserve these non-negotiable workspace and test contracts:

1. **Desktop / Studio Parity:** Shared avatar, motion, gesture, dance, and bridge systems remain synchronized across `unity-miyuki-desktop` and `unity-miyuki-studio`.
2. **Android VRM Lock:** `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` is never modified (expected SHA256: `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`).
3. **Studio URP Baseline Contract:** Preserve all 11 `Baseline*` constants in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs`.
4. **UI P/Invoke Boundary:** Keep `unity-miyuki-desktop/Assets/Scripts/UI/*.cs` free of `DllImport`.
5. **Option 1 Visible-Hands ASMR (`Desk_HeadRest_ASMR_Loop`):**
   - `lHand.x > 0.03`, `lHand.y in [0.76, 0.81]`, `lIdx3.x > lHand.x + 0.06`, `lIdx3.z > lHand.z`, `lIdx3.y >= 0.715`, `leftWristDeg < 40`
   - `rHand.x < -0.02`, `rHand.y in [0.73, 0.77]`, `rIdx3.z > rHand.z + 0.02`, `rIdx3.y in [0.714, 0.748]`, `rTh3.y >= 0.714`, `rightWristDeg < 35`
   - `HoloKeyboard` hidden during `AsmrHeadRest`, resting limbs locked against additive speech sway, subtitles unobstructed.
6. **Seated Activity Invariants:**
   - `Seated_Sip_Tea`: `SipTeaGrabNormalized = 0.22`, `SipTeaReleaseNormalized = 0.84`, `< 2mm` grip drift at `t = 2.25s`, lifted `> 0.15m` from rest, `< 2mm` saucer return at `t = 4.45s`.
   - `Seated_Typing_CAD`: At timestamps `{0.05, 0.37, 0.91, 1.83}`, both wrists in `y in [0.73, 0.84]`, `dist(lHand, Prop_Plushie) > 0.10m`, `dist(rHand, Prop_Teacup) > 0.08m`, fingertip motion `maxDeltaL > 0.004m` and `maxDeltaR > 0.004m`.
   - `Seated_Overhead_Stretch_Yawn`: Yawn & sleepy squint peak at `t = 2.0..2.1s`.
   - `StandUp_Wave_And_Sit`: Standing peak at `t = 2.5s` (`Sit_Chair_Drape < 15%`, `ForearmShadow_L` hidden).
   - Live seated activity transitions (`SeatedIdle -> AsmrHeadRest -> SippingTea -> WorkingFocus`): `+5cm` Bezier clearance arc with `minWristY >= 0.722m`.
7. **Dance Floor & Overlay Clamping:**
   - All dance feet remain strictly grounded (`ankle Y >= REST_ANKLE_Y`, `>= 0.125m` min assertion; Unity `EnsureDanceFeetAboveFloor` floor guard preserved).
   - Overlay mode root displacement clamped to `±0.06m` XZ.
   - `PreviewDanceAtTime` remains 100% deterministic (bypasses live PlayMode cross-fade).
8. **Execution Hygiene:** Single `Unity.exe` process at a time, NO `-nographics` for PlayMode or GPU captures, logs/results in `$env:TEMP` only (0 root `unity_*.log` files), and full 5-suite verification + visual PNG inspection after the final edit.

---

## Stage A (Round A) — Built-In Anime Motion 2.0 Overhaul

### A1. Shared Anime Motion Core (`scripts/anime_motion_core.py`)
- **Easing Library:** `linear`, `quintic` (C2 smootherstep), `ease_out_cubic`, `ease_in_cubic`, `overshoot`, `anticipation`, `snappy_hit`.
- **Keyframe Spline Evaluators:**
  - `ScalarTrack`: Piece-wise cubic Hermite (`auto` Fritsch–Carlson PCHIP, `tcb` Kochanek–Bartels, `hold` quintic, `hit`, plus legacy easing overrides) with cyclic seam tangent wrapping (`loop=True`, `duration`) and exact analytic `derivative(t)`.
  - `Vec3Track`: Component-wise cubic Hermite (`auto`/`tcb`/`hold`/`hit`) 3D trajectory evaluator with optional `sin^2(pi*u)` arc bulge, cyclic seam wrap, and exact analytic `velocity(t)`.
  - `AngleTrack`: Continuous unwrapped degree/radian track supporting multi-turn rotations (`0 -> 360` deg) without wrap glitches, plus analytic `angular_velocity(t)`.
- **Anime Secondary-Motion Kinematics:**
  - `compute_wrist_drag_frame(base_palm_u, base_finger_u, wrist_vel_u, drag_strength, max_drag_deg)`: Computes orthonormalized `(palm_u, finger_u)` deflected smoothly opposite wrist linear velocity so hands trail gracefully behind forearm arcs.
  - `compute_dynamic_elbow_pole(shoulder_u, wrist_u, is_right, body_yaw_deg, flare, back_bias, drop_bias)`: Computes natural anatomical elbow pole trajectory based on shoulder-to-wrist vector, elevation, cross-body reach, and character facing so elbows never lock into planar 90-degree robot hinges.
  - `solve_grounded_footstep(schedule, t, duration, rest_ankle_y, is_loop)`: World-space stance-foot locking solver. Locks planted foot rigidly at world `(x, rest_ankle_y, z)` during stance phases (zero foot skating) and generates heel-off / arc-lift / toe-down placement trajectories during swing phases (`y >= rest_ankle_y`).
  - `set_cascading_finger_curls(arm, is_right, pose_preset, ripple_phase, ripple_amp, ...)`: 30-finger cascading ripple controller with named expressive anime hand presets (`relaxed`, `idol_open`, `peace`, `delicate_point`, `tea_pinch`, `heart_curl`, `stretch_cup`, `wave_soft`, `skirt_poise`).
- **Shared Blender VRM Rig & Shortest-Arc Utilities:** Unity<->Blender coordinate transforms, analytic 2-bone arm & leg IK, character-space Euler application, and per-bone F-curve/keyframe shortest-arc quaternion continuity enforcement.

### A2. Mellow Days+ Seated & Prop Animations (`scripts/author_mellow_animations.py`)
Refactor all 7 clips (`miyuki_mellow_animations.glb` synced to Desktop & Studio + `renders/mellow_anim_metrics.json`):
1. `Seated_Idle_Breathe` (6.0s loop): Asymmetric shoulder/head carriage, multi-stage organic breathing spline, subtle periodic glance (gaze-leads-head), grounded palm-down wrists (`y ~ 0.750-0.755m`) with gentle cascading finger relaxation.
2. `Seated_Typing_CAD` (4.0s loop): Bursty typing cadence (rapid key bursts -> brief pause with right hand trackpad/hologram glide -> Enter tap -> next burst), gaze leads head glances between main/sub holographic monitors, subtle forward lean shifts, non-aliased staggered finger strikes preserving `{0.05, 0.37, 0.91, 1.83}` invariants.
3. `Seated_Sip_Tea` (4.5s one-shot): Gaze leads right hand toward cup -> anticipation lift -> high clearing arc to handle (`p=0.22`) -> delicate `tea_pinch` with pinky grace -> weighted lift with wrist follow-through -> warm sip peak (`t=2.25s`) -> calm descent to saucer (`p=0.82..0.84`) -> release & graceful return (`t=4.45s` saucer offset `< 2mm`).
4. `Seated_Overhead_Stretch_Yawn` (4.2s one-shot): Anticipation curl-in -> asymmetric HSR/ZZZ overhead stretch (right arm leads higher with graceful wrist twist, left arm trails ~100–160ms wider, lateral S-curve thoracic arch) -> yawn peak (`t=2.0..2.1s`) -> relaxed overshoot drop & settle onto desk mat.
5. `StandUp_Wave_And_Sit` (5.0s one-shot): Biomechanical nose-over-toes stand-up -> contrapposto stance (weight on left leg, soft right knee, hip S-curve) -> graceful elevated figure-8 wave (`t=2.5s` peak) with velocity-driven wrist drag, dynamic elbow pole, and left off-hand waist/skirt poise -> smooth sit-back settle.
6. `Seated_Chat_Listen` (5.0s loop): Attentive asymmetric head tilts, double-nod conversational beats with spinal phase lag, warm grounded asymmetric hand rest with subtle reactive micro-lifts.
7. `Desk_HeadRest_ASMR_Loop` (6.0s loop): Full Option 1 Visible-Hands ASMR preservation with organic asymmetric inhale/exhale spline, gentle cheek-pillow sway, and micro-cascading fingertip breath.

### A3. Multi-Bar Looping Dances (`scripts/author_dance_animations.py`)
Overhaul all 3 looping multi-bar dances (`miyuki_dance_animations.glb` synced to Desktop & Studio + `renders/dance_anim_metrics.json`):
1. `Dance_Cozy_Pop_Groove` (8.0s, 4 bars @ 120 BPM): Locked stance-foot step-touches, energetic contrapposto hip pops, per-phrase choreographed arms with wrist drag & cascading idol fingers, distinct asymmetric hero showcase pose at `t = 1.8s` (`dance_bedroom_open_floor.png`).
2. `Dance_Crystal_Idol_Step` (16.0s, 8 bars @ 120 BPM):
   - **Spin-Unwind Bug Fix:** Replace broken `[0.44, 0.48]` backward `360 -> 0` unwind with continuous monotonic `AngleTrack` `0 -> 360` deg across `p in [0.25, 0.44]` and shortest-arc quaternion wrap at loop boundary `16.0s == 0.0s` (verified by zero backward-spin velocity spike assertion).
   - **4 Distinct Phrases:** Starlight opener (`t = 2.4s` dramatic asymmetric hero silhouette for `dance_crystal_holo_stage.png`), smooth 360-degree pivot pirouette with crown arm arc, crisp step-kick idol chorus with locked stance foot, sparkling peace/salute finale & seamless loop wrap.
3. `Dance_Mellow_Sway` (8.0s, 4 bars @ 120 BPM): Graceful HSR/ZZZ fluid lo-fi sway replacing stiff A-pose — locked stance weight transfers, flowing figure-8 ribbon arm arcs with trailing wrists & rippling fingers, strong asymmetric silhouette at `t = 1.5s` (`dance_overlay_460x640.png`) compatible with `±0.06m` overlay clamp.

### A4. Standing Gestures Upgrade (Desktop & Studio Parity)
- `unity-miyuki-desktop/Assets/Editor/DesktopScenePopulator.cs`
- `unity-miyuki-studio/Assets/Editor/MiyukiScenePopulator.cs`
- Upgrade `EvaluateProceduralGestureFrame` identically across all 7 standing clips (`Idle`, `Wave`, `Peace`, `Nod`, `Think`, `Bow`, `Headpat_React`) with anticipation/settle envelopes, clavicle lift, torso/hip contrapposto, off-hand waist/skirt/balance poise, and phase-lagged wrist follow-through.

### A5. Quintic Cross-Fade & Smooth Live Dance Blend (Desktop & Studio Parity)
- `MiyukiUnityBridge.cs` (Desktop & Studio): Apply quintic smootherstep easing (`u^3 * (u * (6u - 15) + 10)`) to `_gestureBlendWeight` during skeletal clip cross-fading; add `CaptureCurrentPoseSnapshot` and `BlendFromPoseSnapshot` helpers.
- `MiyukiDanceController.cs` (Desktop & Studio): Add smooth `0.22s` quintic cross-fade on live PlayMode dance entry and routine switching (`EnterDanceMode`, `SelectBuiltInRoutine`, external VMD/VRMA switch), while explicitly bypassing the cross-fade in deterministic `PreviewDanceAtTime` and clearing on `ExitDanceMode`.

### A6. 6-Frame Motion Filmstrip QA
- `unity-miyuki-desktop/Assets/Editor/Phase34RenderCapture.cs`: Add `CaptureMotionFilmstrips()` capturing 6 key-moment GPU frames per clip for `Stretch_Yawn`, `StandUp_Wave`, `Sip_Tea`, `Typing_CAD`, `Dance_Cozy_Pop_Groove`, `Dance_Crystal_Idol_Step`, and `Dance_Mellow_Sway` plus `renders/motion_qa/frames/manifest.json`.
- `scripts/render_motion_filmstrips.py`: Stitches each 6-frame sequence into an annotated 3x2 `1920x720` filmstrip (`renders/motion_qa/filmstrip_<clip>.png`).

### A7. Round A Verification & Stop Gate
1. Rebuild both animation GLBs via Blender 5.3 & verify metrics JSONs (`mellow_anim_metrics.json`, `dance_anim_metrics.json`).
2. Repopulate `DesktopCompanion.unity` and `SampleScene.unity` sequentially.
3. Capture regenerated Phase 3-4 GPU renders + Motion Filmstrips and stitch via `scripts/render_motion_filmstrips.py`.
4. Run full sequential 5-suite verification (Desktop EditMode, Desktop GPU PlayMode, Studio EditMode, Studio GPU PlayMode, uncached Android Gradle test + lint) — which also regenerates Dance PlayMode showcase PNGs.
5. Inspect all regenerated `1280x720+` renders and all 7 `1920x720` filmstrips via `read_file`.
6. Run post-edit XML freshness + guardrail audit cleanly after the final edit, then STOP cleanly so Round B starts fresh.

---

## Stage B (Round B — DO NOT EXECUTE IN ROUND A) — 100% Local GPU Video-to-Mocap `.vrma` Pipeline

> **Scope Note:** Stage B will be executed in a dedicated fresh Round B session after Round A verification completes cleanly.

### B1. Isolated Local GPU Environment & Weights (`tools/mocap/setup_mocap_env.py`)
- **Python Environment:** Reuse existing CUDA `onnxruntime` environment at `C:\Users\super\Documents\ComfyUI_3D_env` (explicitly leave `C:\Users\super\Documents\ComfyUI\.venv` completely untouched!).
- **Dependencies:** Install/verify `rtmlib`, `av` (PyAV), `scipy`, `numpy`, `Pillow` inside `ComfyUI_3D_env`, validating `CUDAExecutionProvider` on local GPU.
- **Model Weights Cache:** Download and cache open-weight `RTMW3D-x` (133 whole-body 3D keypoints: body + 42 hand landmarks + face) and person detector weights into `C:\Users\super\Documents\ComfyUI\models\mocap\` with SHA/presence verification and offline re-run support.

### B2. Video Decode & 3D Whole-Body Pose Extraction (`tools/mocap/extract_video_pose3d.py`)
- Decode local `.mp4` / `.mov` / `.webm` videos via PyAV (`av`) at native or target FPS (`--fps 30`), extracting paired audio track (`.ogg`/`.wav` via PyAV/ffmpeg if present).
- Run `rtmlib` `Wholebody3d` (`RTMW3D-x`) on CUDA `onnxruntime` per frame to extract 133 whole-body 3D keypoints + confidence scores + primary subject tracking across frames.
- Save raw normalized pose sequence + metadata (`fps`, `frame_count`, `video_size`, `audio_path`) to intermediate `.npz` / `.json`.

### B3. Motion Cleaning, Biomechanical Solving & Foot-Locking (`tools/mocap/clean_and_solve_motion.py`)
- **Pluggable Input Schema:** Support `--backend rtmw3d | smpl_npz` so future SMPL/GVHMR/4D-Humans `.npz` exports drop into the same solver cleanly.
- **Signal Filtering:**
  - Hampel outlier filter on low-confidence spikes and occlusion glitches.
  - One-Euro adaptive filter + zero-phase Butterworth low-pass smoothing (preserving snappy dance accents without high-frequency jitter).
- **Retargeting & Grounding:**
  - Bone-length normalization mapped to `shiba_miyuki.vrm` skeletal proportions.
  - Velocity-threshold world-space stance-foot locking (eliminates floor penetration & sliding feet, enforces `ankle Y >= REST_ANKLE_Y`).
  - Optional `--loop` seam blending (smooth cyclic overlap window for seamless looping dances).
  - 30-finger curl extraction from RTMW3D hand landmarks (with graceful fallback to cascading relaxed curls when hand confidence is low).

### B4. Native Blender 5.3 VRMA Retarget & Export (`tools/mocap/blender_retarget_to_vrma.py`)
- Headless Blender 5.3 script importing `shiba_miyuki.vrm` armature, baking cleaned full-body + 30-finger bone trajectories with shortest-arc quaternion continuity, and exporting spec-compliant VRM Animation 1.0 (`.vrma`) via Blender's native VRM add-on operator `bpy.ops.export_scene.vrma`.
- Optional 6-frame QA preview filmstrip rendered directly for rapid offline verification before Unity import.

### B5. One-Command CLI & PowerShell Wrapper (`tools/mocap/video_to_vrma.py` & `tools/mocap/run_video_to_vrma.ps1`)
- End-to-end orchestration: extract -> clean/solve -> Blender `.vrma` export -> paired audio copy.
- `-Deploy` flag copies `<stem>.vrma` and paired audio (`<stem>.ogg`/`.wav`) directly into `%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\dances\` where `MiyukiDanceController.RefreshExternalDances()` auto-discovers and pairs them.

### B6. Unity Verification, Smoke Test & Skill Documentation
- **Self-Rendered Reference Video Smoke Test:** Generate a deterministic local reference dance `.mp4` (from Miyuki's own rendered dance frames), run the full `video_to_vrma.py` pipeline end-to-end on local GPU, inspect the generated 6-frame filmstrip and exported `.vrma`, and verify Unity loads & evaluates it cleanly.
- **Desktop & Studio Tests:** Add EditMode/PlayMode tests exercising `VrmaMotionLoader` + `MiyukiDanceController.LoadExternalDanceFileAsync` with a real Blender-exported `.vrma` (verifying bone rotations, hips normalization, floor clamping, and no exceptions).
- **Skill Documentation:** Document the local GPU Video-to-VRMA workflow in `.agents/skills/anime-vrm-studio/SKILL.md`.
- **Round B Final Verification:** Run the full sequential 5-suite verification + guardrail audit cleanly after the final edit.
