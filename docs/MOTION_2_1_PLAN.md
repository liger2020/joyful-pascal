# Animation 2.1 & Mocap 1.1 Polish Plan

This plan implements the 2026-12-02 code and visual critique across 5 bounded rounds.

## Global rules (apply to every round)
- **AGENTS.md guardrails**:
  - Single Unity process. Check `@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0` before every launch.
  - Never pass `-nographics` to PlayMode runs or captures.
  - `-logFile` and `-testResults` always go to `$env:TEMP`.
  - Desktop/Studio parity.
  - Android VRM lock.
  - Keep the 11 Studio `Baseline*` constants unchanged.
  - No `DllImport` in Desktop UI.
  - Option 1 Visible-Hands ASMR (`Desk_HeadRest_ASMR_Loop`, `HoloKeyboard` hidden in `AsmrHeadRest`, resting-limb sway locked during speech, subtitles unobstructed).
  - Never touch `C:\Users\super\Documents\ComfyUI\.venv`.
  - Never overlap CUDA extraction with Blender or Unity GPU runs.
- **Protected motion contracts** (keep passing):
  - SipTea grip drift < 2 mm at t=2.25 s; saucer return at t=4.45 s.
  - Typing_CAD bounds {0.05, 0.37, 0.91, 1.83}.
  - Stretch_Yawn peak at t=2.0–2.1 s.
  - StandUp_Wave peak at t=2.5 s.
  - Bezier wrist transitions: minWristY ≥ 0.722 m.
  - Dance floor: ankle Y ≥ REST_ANKLE_Y.
  - Overlay XZ clamp ±0.06 m.
  - Crystal spin: maxHipStep ≤ 12°/frame (currently 8.23), pivot twist < 35°, back-facing at t≈5.45 s.
- **Python**: use `C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe` for pytest/numpy work.
  - Install `pytest` there with `pip install pytest`. Never change torch, onnxruntime or rtmlib versions.
  - Blender runs headless: `C:\Program Files\Blender Foundation\Blender 5.3\blender.exe`.
  - Multi-line scripts go through `@' ... '@ | <python> -`.
- **Asset sync**: whenever an animation GLB, the desk GLB or a shader changes, rebuild it, sync it byte-identical into both Unity projects (compare SHA-256), then repopulate `DesktopCompanion.unity` and `SampleScene.unity` sequentially.
- **Visual QA gate**: after visual or motion changes, regenerate and `read_file` the 1280x720 showcase PNGs, the 8 motion filmstrips (`renders/motion_qa/`), and (from Round 1B on) the MP4 previews.
- Never report "all passed" unless all 5 suites ran after the final edit.
- **Documentation**: keep docs truthful. If a doc claims a technique, the code must implement it.
- **Video QA via contact sheets.** `read_file` cannot display `.mp4` files, so every MP4 preview must also produce `renders/motion_qa/preview_<clip>_contact.png`:
  - a 1920x1080 grid of 4x4 = 16 frames;
  - the first 8 cells are consecutive frames (every frame, 30 fps) around the clip's highest-`dOmega` moment from the metrics JSON;
  - the last 8 cells are evenly spaced across the whole clip;
  - each cell is labelled with its time.
  Generate them with `scripts/render_motion_previews.py --contact-sheets`, using PyAV decode + Pillow. A video counts as inspected only when its contact sheet has been opened with `read_file`.
- **Never game the metrics.** Never slow down or flatten motion just to pass `motion_metrics.py` thresholds. Rapid intentional events (key presses, dance hits) must be marked `hit` in the clip specs or the event schedule, and the metrics script must classify them as `on_hold_or_hit`.

---

## Round 1 — Phase 1A: Motion QA tooling + authoring refactor (no behaviour change) · Phase 1B: Curve engine
**Round 1 — COMPLETE (2026-12-02):** 297/297 tests passing; 15 pytest tests; dead stops 330 -> 1 (`0` outside `hold`/`hit`); GLB SHAs: mellow `C96E2BC373502E7B...`, dance `0554792F609E486D...`.

### 1A. QA tooling & structure (output must be numerically identical to before)
1. **Baseline first.** Create `scripts/motion_metrics.py`, runnable both inside Blender and standalone on exported GLBs (parse glTF animations with numpy).
   - For every clip, every frame and every exported bone, compute:
     - angular speed ω (deg/s) between consecutive frames, from quaternion angle;
     - angular acceleration |Δω|·fps.
   - Per clip, report:
     - `max_dOmega`, `p99_dOmega`;
     - the number of "dead-stop events" (ω_t > 60°/s and ω_{t+1} < 6°/s on the same bone);
     - loop seam error for looping clips (angle between the first and last+1 frames);
     - max ankle slide during stance.
   - Write `renders/motion_qa/motion_metrics_baseline.json` from the CURRENT GLBs before any motion change. Commit it as the reference.
2. Create `tests/python/` with pytest tests for `scripts/anime_motion_core.py`, using its standalone (no-bpy) fallback:
   - track evaluation passes through every key;
   - AngleTrack multi-turn wrap;
   - quaternion hemisphere continuity;
   - `solve_leg_ik_world` reaches reachable targets within 1 mm;
   - stance-foot lock keeps the foot within 1 mm;
   - finger preset determinism.
   - Run with `ComfyUI_3D_env` python: `-m pytest tests/python -q`.
3. Refactor the authoring scripts:
   - Split `evaluate_clip_pose` in `author_mellow_animations.py` (the ~455-line if/elif) into one function per clip, registered in a `CLIP_REGISTRY` dict.
   - Move the code duplicated between `author_mellow_animations.py` and `author_dance_animations.py` into `anime_motion_core.py` as `bake_clips(registry, ...)`: `clear_scene`, `EXPORT_BONES`, VRM import + hips disconnect, and the bake/export loop.
   - Unify `seg_time`, adding an `is_loop` parameter.
   - Replace prop coordinates copied from comments with named constants read from one place.
   - Export once, then copy.
4. **Choreography as data.** Move the keyframe tuple tables (ScalarTrack/Vec3Track/AngleTrack keys, finger presets, per-bone lag/gain) of all 10 clips into `scripts/clip_specs/<clip>.json`. Add a loader in core.
   - IK and procedural layers stay in Python.
   - Times may be written in seconds or `{"beat": x}`, resolved through the clip's BPM.
5. **Regression proof for 1A.** Rebuild both GLBs. Every sampled bone rotation must match the pre-refactor GLB within 1e-5 rad at every frame. Record the result. Do not sync or render until 1A is proven identical.

### 1B. Curve engine (the main "blocky" fix)
1. In `anime_motion_core.py`, add tangent modes to ScalarTrack/Vec3Track/AngleTrack:
   - `auto` (NEW DEFAULT): monotone cubic Hermite (Fritsch–Carlson / PCHIP) per component. Passes through keys, no overshoot, nonzero velocity at pass-through keys.
   - `tcb`: Kochanek–Bartels with per-key tension/continuity/bias, for deliberate overshoot.
   - `hold`: zero-velocity ease, i.e. the old quintic.
   - `hit`: fast-in, decelerating out.
   - Keep the legacy named easings only as explicit per-key overrides.
   - Analytic derivatives replace finite differences.
   - Loop tracks wrap their tangents across the seam (C1 at the seam).
2. Re-tag keys in the specs: only real holds and contacts become `hold`. These include cup grip, saucer set-down, keyboard contact, ASMR rest, final poses and dance hit poses. Everything else uses `auto`.
   - Fix the `Seated_Sip_Tea` descent so the cup decelerates into the saucer (speed < 0.05 m/s in the last frame before contact) instead of arriving at ~1.1 m/s.
   - Fix the lift start the same way.
   - Fix the IDLE_BREATH seam kink.
3. Replace hard branch switches with weighted blends:
   - finger preset switches (dance L297-300, L580-585);
   - elbow-pole clamps toggled by `if sit_blend > 0.45` (mellow L771-773, L792-793).
   - Use smoothstep weights over a 0.15 s window and smooth-max instead of `max()`.
4. **Hand pose library.** Define hand frames as quaternions built from palm-normal + finger-direction, in `scripts/clip_specs/hand_poses.json`. Interpolate with slerp instead of normalized-vector lerp (fixes the wrist whip at mellow L649, dance L261-264, L534-537).
5. **Soft IK** in `solve_leg_ik_world` and the arm IK: when the target distance d exceeds L−s (s = 0.03·L), use d_soft = (L−s) + s·(1−exp(−(d−(L−s))/s)). This removes near-full-extension jitter.
   - Fix the upper-arm roll-hint flip: when the arm is nearly parallel to the hint, use the previous frame's pole.
6. Thumb curl uses the VRM thumb's own bend axis (determine it from the rest bone matrices), not the shared local X. Raise finger ripple amplitude where it is currently invisible (0.018–0.06 rad), to 0.06–0.12 rad on relaxed hands only.
7. Fix the stale doc claims in `docs/ANIMATION_2_0_PLAN.md` (Hermite/Catmull-Rom wording, the 120 ms claim) so they match the code.
8. **Acceptance:**
   - pytest is green. Add C1-continuity tests: |velocity jump| at interior `auto` keys < 1e-6.
   - Metrics vs baseline, per clip:
     - `max_dOmega` reduced ≥ 40% for every clip except intentional hits;
     - dead-stop events reduced ≥ 70% overall, with none outside `hold`/`hit` keys;
     - loop seam error < 0.5°.
   - All protected contracts pass.
   - Write `motion_metrics_round1.json`.
9. **Motion previews (new QA).**
   - Extend `Phase34RenderCapture.cs` (both projects; mirror the existing `CaptureMotionFilmstrips` pattern) with `CaptureMotionPreviewSequences`: 960x540 PNG frames at 30 fps over each clip's duration (cap 6 s) for the 8 filmstrip subjects, written to `$env:TEMP\motion_preview_frames\<clip>\`.
   - Add `scripts/render_motion_previews.py`, which encodes them to `renders/motion_qa/preview_<clip>.mp4` (H.264 via PyAV).
   - Add `scripts/plot_motion_curves.py` (Pillow only): per-clip 1920x720 PNGs `renders/motion_qa/curves_<clip>.png`, plotting ω over time for Hips, Chest, Head and both Hands, with baseline in grey and new in color.
   - `read_file` every MP4 and curve plot.
10. Rebuild and sync both animation GLBs, repopulate both scenes, regenerate renders, filmstrips and previews, then run the 5 suites.

## Round 2 — Phase 2A: Secondary motion & choreography · Phase 2B: Unity procedural gesture staging
**Round 2 — COMPLETE (2026-12-02):** 297/297 + 19 pytest; secondary springs, micro-noise, beat grid, keystroke typing (>=5.4/s); Standing gestures contrapposto/bow/palms; GLB SHAs mellow `0F7D24A5...`, dance `169536EF...`. Caveats:
- Crystal spot curve kept subtle (~27° head lag) to respect the +15% cap.
- `motion_metrics_baseline.json` was overwritten; `motion_metrics_round1.json` is the reference.

### 2A (Blender authoring)
1. **Post-bake secondary-motion pass** in core: `apply_secondary_motion(frames, params, contact_mask, loop)`.
   - A critically-damped 2nd-order spring per bone, in character space, tracks the baked rotation. The output adds `gain × (spring − driver)`, clamped to the bone's max.
   - Loops pre-roll one full cycle and take the second cycle, so the seam stays continuous.
   - Defaults (freq Hz / ζ / gain / max°):

     | Bone | freq Hz | ζ | gain | max° |
     |---|---|---|---|---|
     | Spine | 3.0 | 0.70 | 0.35 | 4 |
     | Chest | 2.6 | 0.65 | 0.45 | 5 |
     | Neck | 2.2 | 0.60 | 0.50 | 6 |
     | Head | 2.0 | 0.55 | 0.55 | 7 |
     | Shoulders | 2.8 | 0.70 | 0.40 | 4 |
     | Hands (rotation only) | 3.5 | 0.50 | 0.60 | 10 |

   - The contact mask zeroes hand springs (blending over 0.1 s) during keyboard, cup, saucer, desk and ASMR contact, and during dance hold poses.
   - Replace the velocity-only `compute_wrist_drag_frame` with this spring. Remove the old drag.
2. **Loop-periodic micro-noise.** A sum of 3 sines with integer cycles per clip duration and a deterministic phase seeded from the clip name. Amplitudes 0.25°/0.15°/0.08° on Spine/Neck/Head. Disabled during ASMR speech lock.
3. Overlap beyond phase shift: arm IK targets in standing/dance clips follow 30% of chest translation and rotation, so the torso no longer moves under frozen hands. Seated clips get subtle leg life: ±1.5° knee/ankle shifts on a 6–9 s period, with no foot lift.
4. **Dances on a beat grid.**
   - Convert dance key times to beats (BPM from spec, 120 default) and quantise hit keys to 1/4 beat.
   - Replace the symmetric cosine bounce with an asymmetric one: down-hit within 30% of a beat, lowest point on the beat, slow recovery.
   - Crystal spin: add a real spot curve. The head holds world yaw until ~50% of the turn, then whips ahead over 0.12 s and settles with overshoot. Remove the two dead stops at the wind-up key and the 365° key (use `tcb` with continuity).
   - Spin metrics must still pass.
5. **Typing_CAD:** replace the sine fingers with a deterministic keystroke event schedule (seeded). Per finger: press 0.04 s, release 0.07 s, envelopes, burst/rest structure. Keep the `{0.05, 0.37, 0.91, 1.83}` bounds.
6. **Acceptance:**
   - pytest covers springs (critically damped, no NaN, seam continuity) and noise periodicity.
   - Metrics stay within Round 1 limits.
   - Previews show visible follow-through: the head and hands settle after stops.
### 2B (Unity C#, both projects, parity)
1. In `EvaluateProceduralGestureFrame` (`DesktopScenePopulator.cs` / `MiyukiScenePopulator.cs`; keep the line-exact parity check):
   - **Idle**: contrapposto. Weight on one leg, opposite knee bent 6–10°, hip roll 3–4°, shoulder counter-roll.
   - **Bow**: more of the bend goes through Spine/Chest and less into head pitch, so the eyes stay visible in the camera at peak.
   - **Nod / Headpat**: relaxed arms (palms facing the thighs, not turned out).
   - **Wave / Peace**: readable hand frames (palm toward camera; V clearly visible).
2. Use the same contrapposto ready stance in the dance pre-roll and after the dance ends.
3. Update the EditMode assertions:
   - forward elbow flexion still holds;
   - bow eye visibility: head-forward vs camera angle under a threshold you derive and document;
   - idle knee bend.
4. Rebuild, sync, repopulate, regenerate renders/filmstrips/previews, run the 5 suites.

## Round 3 — Phase 3A: Mocap solver 1.1 · Phase 3B: Extraction robustness & engineering
**Round 3 — COMPLETE (2026-12-03):** 34 pytest + 297/297; segment-direction retargeting, ankle reach, L/R swap and yaw guards, zero-phase filters, MCP fingers, native VRMA face expressions (aa/blinkLeft/blinkRight/oh); streaming decode, rotation, ByteTrack tracker, PTS-aligned audio, skeleton MP4 + contact sheets, quality.json, batch/mirror/speed/trim, path precedence, pinned SHAs.

### 3A (`tools/mocap/clean_and_solve_motion.py` + `blender_retarget_to_vrma.py`)
1. Replace the Euler stage with segment-direction retargeting.
   - Build separate frames:
     - pelvis: hip-right + pelvis-up estimated from the hips/knees plane;
     - chest: shoulder-right + neck direction;
     - head: ears/eyes/nose, relative to the chest frame. This fixes the nose_pitch double count at L702-703.
   - Distribute the pelvis→chest relative rotation across Spine/Chest/UpperChest (0.35/0.35/0.30). This restores spine flexion.
   - Per limb, output measured unit directions: upper arm, forearm, thigh, shin, foot.
   - In Blender, after posing the spine, rotate each bone from its rest direction to the measured direction (swing quaternion), then apply twist from the hand/foot frame.
   - Clavicle elevation comes from measured shoulder height relative to the neck. Remove the wrist-height heuristic (L409-410).
2. **Ankles:**
   - Rebuild each ankle as hip + normalized thigh/shin directions × Miyuki's lengths.
   - Apply the same root clamp/offset as the hips.
   - Run a pelvis-reach pass: lower the hips until the stance foot is reachable with ≥ 3° knee bend.
   - Foot lock blends over 5 frames, not 2.
   - `--loop` blends the root via a cyclic offset spread across the whole clip, not a 15-frame drag, and keeps foot locks at the seam.
3. **Side and back views:**
   - Detect L/R label swaps (bone-length and velocity consistency) and swap them back.
   - Reject yaw jumps > 90°/frame.
   - Filter orientation as quaternions.
   - Guard `_normalize` returning zero by holding the previous frame.
4. **Filters:**
   - Remove the causal One-Euro stage from the default path. Default is zero-phase Butterworth/Savitzky–Golay on confidence-weighted data.
   - Hampel applies only to frames whose score is below a threshold.
   - Presets `--smooth dance|subtle|raw`, passed through from `video_to_vrma.py` and `run_video_to_vrma.ps1` (`-Smooth`), along with `--butter-cutoff`.
5. **Fingers:** MCP flexion (wrist→MCP→PIP), per-finger splay from neighbouring MCP angles, and thumb opposition driven by thumb-tip–index distance.
6. **Face → VRMA expressions:**
   - blinkLeft/blinkRight from eye aspect ratio (COCO-WholeBody face points 23–90; eyes = face idx 36–47, mouth = 48–67);
   - `aa` from mouth opening, plus optional `oh` from mouth roundness.
   - Prefer native export: keyframe the VRM add-on expression preview values (`armature.data.vrm_addon_extension.vrm1.expressions.preset.<name>.preview`), then confirm the exported `.vrma` JSON contains `VRMC_vrm_animation.expressions`.
   - If native export doesn't emit them, write `tools/mocap/vrma_inject_expressions.py`. It rewrites the GLB JSON/BIN chunks to add expression nodes whose translation.x channel carries the weight, per the VRMC_vrm_animation 1.0 spec.
   - Add `--no-face`.
### 3B (`tools/mocap/extract_video_pose3d.py`, `video_to_vrma.py`, `setup_mocap_env.py`, `run_video_to_vrma.ps1`)
1. **Streaming:** decode → infer → store keypoints per frame. Never hold all frames in memory.
2. **Rotation metadata:** read the PyAV frame/stream rotation (display matrix) and rotate frames before inference.
3. **Tracker:** ByteTrack-style.
   - IoU/centre-distance gating, minimum IoU 0.3.
   - Lost-track timeout of 15 frames, then re-acquire the candidate nearest the last position (bounded stale-bbox fallback).
   - `--person-index N`: rank people at the first confident frame by area × centrality.
   - Optional `--seed-bbox x,y,w,h`.
4. **Timing:**
   - Keep the real timestamps and resample in pose space (lerp positions, slerp orientations) to the target fps. Never duplicate frames.
   - Label the true fps; 29.97 is no longer called 30.
   - Align audio to the video's first PTS.
   - Trim audio to match `--max-frames` and the new `--start`/`--end` (seconds).
5. **New features:**
   - `--batch <folder>` processes every video;
   - `--mirror`;
   - `--speed`;
   - a skeleton-overlay preview MP4 (`<out>_skeleton.mp4`, keypoints drawn on video frames via PyAV + cv2);
   - `<out>_quality.json` listing low-confidence spans (mean score < 0.45 for ≥ 0.5 s), with a console warning.
   - Add a `--static-camera` flag (default on). Print a warning that panning or zooming cameras turn into root sliding.
6. **Engineering:**
   - Path resolution order: CLI flag > env vars (`JP_MOCAP_PYTHON`, `JP_BLENDER_EXE`, `JP_MOCAP_MODELS`) > optional `tools/mocap/mocap_config.json` > current defaults. Applies in all scripts and the .ps1 (`-MocapPython`, `-Blender` params).
   - Pin the model SHA-256 values from the current `mocap_models_manifest.json` as constants in `setup_mocap_env.py`.
   - Replace `assert` validation with explicit errors.
   - Break up `solve_motion` (~350 lines) into functions.
   - Fix the stale "re-center on frame 0" comment by actually re-centering, or by deleting the claim.
   - Reduce `view_layer.update()` calls in Blender to the minimum.
7. **pytest** (`tests/python/test_mocap_*.py`, synthetic numpy data):
   - roll sign, palm normal and SMPL forward (existing regressions);
   - spine bow: a 60° synthetic forward bend puts ≥ 60% of the bend in Spine/Chest;
   - ankle-reach: stance slide < 1 cm while the hips travel;
   - L/R swap recovery;
   - yaw jump rejection;
   - a 3-frame hit keeps ≥ 80% amplitude under the `dance` preset;
   - 29.97 fps timestamp fidelity;
   - a streaming decode generator that stays lazy;
   - rotation handler (inject rotation=90);
   - tracker keeps its ID through a synthetic crossing;
   - EAR → blink mapping.
8. **End-to-end smoke tests:**
   - Regenerate `renders/mocap_smoke/smoke_dance_mocap.vrma` from `ref_dance_cozy_pop.mp4`.
   - Build two synthetic stress videos via PyAV from the reference frames:
     - (a) a two-dancer crossing composite;
     - (b) 29.97 fps with a non-zero start PTS.
   - (c) Portrait with rotation metadata, if PyAV can write the display matrix. Otherwise rely on the unit test and document it.
   - Run them all. `read_file` the Blender QA filmstrip, `_skeleton.mp4` and the Unity mocap filmstrip/showcase (`Phase34RenderCapture.CaptureMocapVrmaFilmstrip`).
   - Unity EditMode/PlayMode VRMA tests must still pass with the regenerated `.vrma`.
9. Update the Mode D section of `.agents/skills/anime-vrm-studio/SKILL.md`.

## Round 4 — Phase 4A: Unity runtime correctness/perf/tests · Phase 4B: Visual polish (both projects, parity)
**Round 4 — COMPLETE (2026-12-03):** 309/309 + 34 pytest; ControlsFacialExpressions simplified, per-category VRMA expressions + LookAt, single expression path, cancellable/size-capped async VRMA loads, zero-GC dance step, loop-seam blend, overlay foot planting, Fixtures~ test fixtures; overlay colour parity (3.8% sat / 0.8% luma), room contrast +26%, contact shadows, Crystal ribbon + HUD clearance 54.5 px, plushie moved, lamp clipping 1.9%, night hair rim, sheer alpha. Desk GLB `64E1AE83...`.

### 4A
1. `MiyukiDanceController.ControlsFacialExpressions`: simplify to `return isDanceActive;`, with a comment that the dance controller owns faces for all dance kinds. This preserves current behaviour and removes the dead branches.
2. **VRMA expressions:**
   - Replace the single `HasExpressions` with per-category flags: emotion, blink, viseme, custom.
   - The procedural overlay fills only the categories the clip lacks (e.g. mocap blink/aa + procedural joy smile).
   - Apply VRMA lookUp/Down/Left/Right and custom expressions when present.
   - Apply `Vrm10AnimationInstance.LookAt` to eye look-at during external VRMA playback when present.
   - When TTS speech is active during a dance, speech visemes override the music lip band.
3. **One expression path:**
   - Use `Vrm10Runtime.Expression.SetWeight` wherever a VRM expression exists.
   - Write raw `Fcl_*` blendshapes only for keys with no VRM expression, using indices cached once per mesh.
   - Prove there is no visual regression via renders.
4. **VrmaMotionLoader:**
   - Add a load-generation counter and a CancellationToken.
   - After `await`, check `this == null` and destroy stale results (the `DontSave` root).
   - `EnterDanceMode` awaits or sequences external loads (no `_ =` fire-and-forget racing).
   - Async-load via `RuntimeOnlyAwaitCaller`, parsing off the main thread where UniVRM allows it.
   - Validate the extension (`.vrma`) and cap file size at 64 MB.
5. **Zero GC per frame:**
   - Cache bone/parent pairs and expression preset names once per clip.
   - `ResolveReferences` must not run per frame in `StepDancePose`; resolve once and on rebind.
   - No `FindAnyObjectByType` in per-frame paths.
6. **Loop seam and root motion:**
   - Blend the loop seam over 0.2 s.
   - Convert the hips offset into the hips parent's space before writing `localPosition`.
7. **Overlay foot planting:** after the XZ clamp, run two-bone leg IK with contact detection (foot speed < 0.15 m/s and height < rest + 2 cm), pinning stance feet. Use toe height too in `EnsureDanceFeetAboveFloor`.
8. **Rest pose capture/restore:** limit to the Hips subtree plus any transform targeted by a gesture clip track. Don't touch Animator usage; document why it stays as-is.
9. **Tests:**
   - GC-allocation assertion (`Is.Not.AllocatingGCMemory()`) around VRMA evaluate and the per-frame dance step after warm-up;
   - cross-fade continuity: max per-frame bone angle delta at the switch < 6°;
   - VRMA expressions actually reach `Vrm10Runtime`;
   - concurrent loads apply in request order;
   - destroy-during-load leaks nothing;
   - foot pinning in overlay.
   - Move the `.vrma` test fixture to `Assets/Tests/Fixtures~/smoke_dance_mocap.vrma` in BOTH projects. The tilde folder is ignored by the Unity importer. Load it via `Path.Combine(Application.dataPath, "Tests/Fixtures~/...")`; update the 6 references.
   - Replace `Thread.Sleep` in `DesktopCompanionPlayModeTests.cs` (around L1128/L1138) with yield-based waits.
   - Make world-space thresholds relative to the avatar root.
### 4B (visual, verified by renders and the stated numeric checks)
1. **Overlay washed-out colours** (Desktop transparent overlay; investigate `OverlaySsaa` / alpha-premultiply / linear↔sRGB).
   - Target: character-pixel mean saturation and luminance within 10% of the same pose captured on an opaque background.
   - Add a capture/test that measures this.
2. **Desktop room haze/bloom** in the standing-gestures shot: raise character-region luma standard deviation by ≥ 15% without clipping > 1% of pixels. Desktop and environment presets only; never the Studio `Baseline*` values.
3. **Contact shadows:** a shared `MiyukiContactShadow` component plus an identical shader in both projects. Two soft radial blob quads at floor height under each foot, opacity fading with ankle height, disabled in transparent overlay mode.
4. **Crystal Idol:** fix the grey blade-like translucent panel under the skirt (identify the mesh/material; fix alpha/tint or visibility while keeping `_Cutoff` 0.04f where it applies). In the Holo stage dance camera, the boots must clear the top of the bottom HUD by ≥ 24 px at 1280x720.
5. **Cozy desk:** in `scripts/author_cozy_study_desk.py`, move `Prop_Plushie` so it no longer hides the hands in the Typing_CAD camera.
   - Keep the node names; rebuild and sync the GLB byte-identical; grep tests for plushie-position assumptions.
   - Tame the desk lamp blowout: < 2% of lamp-region pixels clipped.
   - Night scenes: add hair silhouette separation via the environment director's night lighting (rim/back light). Never touch Studio `Baseline*`.
6. `Miyuki_Sheer`: lower base alpha by 15–25% so the overskirt stops reading as a lampshade in warm interiors. Keep `_Cutoff` = 0.04f.
7. Regenerate and `read_file` all showcase PNGs: dance stage/bedroom/overlay, the cozy desk shots, filmstrips, MP4 previews and the mocap showcase. Run the 5 suites.

## Round 5 — Phase 5A: Shared core package · Phase 5B: Parity guard, docs, final
**Round 5 — COMPLETE (2026-12-03):** Shared local UPM package `packages-shared/com.joyfulpascal.miyuki.core/` (`JoyfulPascal.Miyuki.Core`) wired into both projects; 12 shared files moved (`VrmaMotionLoader`, `VmdMotionParser`, `MiyukiContactShadow.cs`/`.shader`, all 5 URP render features/utilities, `MiyukiBackdropController`, `MiyukiCameraDirector`, `MiyukiDanceController`); `tools/parity/check_parity.py` + `parity_allowlist.json` + `tests/python/test_parity.py` added; skills & docs updated.
- **Per-file package move decisions:**
  - `MiyukiBackdropController`: **Moved** (0 project-specific compile dependencies; pure `UnityEngine` + `System`).
  - `MiyukiCameraDirector`: **Moved** (`urpSetup` typed as `MonoBehaviour` fallback for `GetComponent<Volume>()`, 0 lines changed in `MiyukiUrpSetup` or callers).
  - `MiyukiDanceController`: **Moved** (decoupled behind `IMiyukiAvatarPoseHost`, `IMiyukiDanceWardrobeHost`, `IMiyukiDanceActivityHost` in `MiyukiCoreInterfaces.cs`; <15 lines changed per project).
  - `MiyukiUnityBridge`, `MiyukiWardrobeController`, `MiyukiActivityController`, `MiyukiEnvironmentDirector`, `MiyukiIkController`, `MiyukiMotionDynamics`, `MiyukiUrpSetup`, `MiyukiBinauralAsmrFilter`, `MiyukiBackdropControllerEditor`, `MiyukiSpecMaskImportPostprocessor`, `Phase34RenderCapture`, and `EvaluateProceduralGestureFrame` (`DesktopScenePopulator`/`MiyukiScenePopulator`): **Kept per-project & guarded** by `tools/parity/check_parity.py` + `parity_allowlist.json`.

### 5A
1. Create the local UPM package `packages-shared/com.joyfulpascal.miyuki.core/` at the repo root:
   - `package.json`;
   - `Runtime/JoyfulPascal.Miyuki.Core.asmdef` (references VRM10, UniGLTF, UniGLTF.Utils, URP Runtime/Core);
   - `Editor/` asmdef if needed.
   - Add `"com.joyfulpascal.miyuki.core": "file:../../packages-shared/com.joyfulpascal.miyuki.core"` to both `Packages/manifest.json` files.
   - Add the core asmdef to the `references` of `JoyfulPascal.Desktop`, `JoyfulPascal.Studio`, the Editor asmdefs and all 4 test asmdefs.
2. Move into it (namespace `JoyfulPascal.Miyuki.Core`) the shared files with no project-specific compile dependencies. Candidates: `VrmaMotionLoader`, `VmdMotionParser`, the render features (HairShadow, OutlineNormal, Outline, Kawase blur, OverlaySsaa, after reconciling their ≤ 6-line diffs), and `MiyukiContactShadow` from Round 4.
   - For `MiyukiDanceController`, `MiyukiBackdropController` and `MiyukiCameraDirector`: move only if their dependencies on the bridge/other project types can go behind small interfaces declared in the package (e.g. `IMiyukiAvatarPoseHost`) that each project's `MiyukiUnityBridge` implements. If that needs more than ~150 lines of changes per project, leave the file duplicated (the parity guard below covers it). Record the decision per file in the plan doc.
3. **GUIDs:** move each file with Desktop's `.meta` (keeps Desktop's GUID). In Studio, delete the duplicate and rewrite every Studio scene/prefab/asset YAML reference from the old Studio GUID to the package GUID (`m_Script: {fileID: 11500000, guid: <old>}` → new). Leave no missing-script references: verify by scanning the YAML for the old GUIDs and by repopulating plus loading both scenes in batch mode with zero "missing script" warnings in the `$env:TEMP` log.
4. Update `using` directives in both projects and in the tests. `MiyukiUnityBridge` stays per project.
### 5B
1. Add `tools/parity/check_parity.py`: for the files still duplicated, strip namespaces and normalise whitespace, then diff Desktop vs Studio. Use an allow-list of known intentional differences in `tools/parity/parity_allowlist.json`, and also check animation GLBs, desk GLB, VRM, SpecMasks and shared shaders by SHA. Exit non-zero on drift. Add it to `.agents/skills/joyful-pascal-verification/SKILL.md` as a mandatory pre-suite step.
2. **Docs:**
   - Update `.agents/skills/anime-vrm-studio/SKILL.md`: curve modes, secondary pass, clip specs, beat grid, motion metrics/previews, Mocap 1.1 flags, core package.
   - Update `docs/ANIMATION_2_0_PLAN.md` with a pointer to the 2.1 doc.
   - Mark each round complete in `docs/MOTION_2_1_PLAN.md`.
3. Final: parity check passes, pytest is green, the full 5-suite run happens after the final edit, the full guardrail audit runs, and every QA artifact gets a final `read_file` pass.

---

## Re-plan if
- The Round 1A refactor cannot reproduce the old GLBs within 1e-5 rad. Hand back with the diff; do not proceed to 1B.
- PCHIP/TCB curves break a protected motion contract and fixing it needs choreography changes beyond retagging keys.
- `bpy.ops.export_scene.vrma` neither exports expressions nor accepts a post-processed GLB (Unity `VrmaMotionLoader` rejects the injected file).
- The overlay colour issue turns out to be in the Windows transparent-window native layer and needs `DllImport` changes in `UI/*.cs`. Forbidden; hand back.
- Moving files into the shared package causes missing-script references that the GUID rewrite can't fix, or requires changing Studio `Baseline*` constants.
- Any suite's test count drops (tests removed) or a previously passing test needs semantic weakening to pass.
- A round can't fit without compressing items. Hand back rather than skipping.
