# Project: Shiba Miyuki Companion — 4-Pillar Desktop, Studio, Android & Blender/Mocap Architecture

> **Product Roadmap & Inventory:** [Shiba Miyuki Companion — Feature Inventory & Product Roadmap](https://docs.google.com/document/d/1_upYwiQQFFDCq7YxIPuGFR0pOpnLzaBO4ANnFAdJMbI/edit)

## 4-Pillar Architecture

1. **Unity 6 Windows Desktop Companion (`unity-miyuki-desktop`) — Unity `6000.6.11f1` (URP + D3D11):**
   - Standalone transparent Windows x64 desktop companion (`Builds/MiyukiDesktopCompanion/MiyukiCompanion.exe`) and multi-backdrop studio viewports (`Cozy Study Desk`, `Anime Room`, `Studio Stage`, `Transparent Overlay`).
   - Features 2x SSAA HDR overlay compositing, custom AAA MToon/URP cel shaders (`MiyukiAAAAnimeFace`, `MiyukiAAAAnimeHair`, `MiyukiAAAAnimeToon`), Pomodoro/time-of-day/weather environment director, wardrobe presets (`Uniform`, `Cozy Knit`, `Crystal Idol`, `Dress Shirt`), synchronized dance & karaoke stage (`Dance_Cozy_Pop_Groove`, `Dance_Crystal_Idol_Step`, `Dance_Mellow_Sway`), binaural ASMR audio filter + foley, and local LM Studio / TTS integration.
   - Shares core runtime contracts via `packages-shared/com.joyfulpascal.miyuki.core/` (`VrmaMotionLoader`, `CompanionEventBus`, etc.) and enforces `UI/*.cs` free of `DllImport`.

2. **Unity 6 Studio (`unity-miyuki-studio`) — Unity `6000.6.11f1` (URP):**
   - Authoring, GPU BlendShape baking, URP look-dev (`MiyukiUrpSetup.cs` preserving all 11 `Baseline*` constants), and cross-project parity target synchronized with `unity-miyuki-desktop` via `tools/parity/check_parity.py` and `tools/parity/parity_allowlist.json`.

3. **Android Companion App (`android-companion-app`) — Kotlin + Jetpack Compose + Three.js r170 (`@pixiv/three-vrm` 1.0):**
   - Pixel 10 Pro XL WebView 3D viewport + AR Desk camera passthrough, encrypted `CompanionSettings`, and Kotlin ↔ JS `window.CompanionBridge` 9-method contract.
   - Built with **JDK 21** (`C:\Program Files\JetBrains\PyCharm 2025.2.3\jbr`), `ANDROID_HOME = C:\Users\super\AppData\Local\Android\Sdk`, and Windows-ROOT SSL truststore options.
   - **Option A Android VRM Lock Policy:** `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` is intentionally frozen and MUST NOT be modified (expected `SHA256`: `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`).

4. **Blender 5.3 Authoring & Mocap Pipeline (`scripts/`, `tools/mocap/`, `tools/comfy3d/`):**
   - Data-driven Anime Motion 2.0 authoring (`scripts/anime_motion_core.py`, `scripts/clip_specs/*.json`, `scripts/author_mellow_animations.py`, `scripts/author_dance_animations.py`) exporting synchronized GLBs (`miyuki_mellow_animations.glb`, `miyuki_dance_animations.glb`) to both Desktop and Studio.
   - Motion QA metrics (`scripts/motion_metrics.py`) tracking `max_dOmega`, `non_hit_max_dOmega`, dead-stops, loop seam error, and ankle stance slide against frozen golden baselines (`renders/motion_qa/motion_metrics_v2_1_golden.json`).
   - Video-to-VRMA mocap pipeline (`tools/mocap/`: `extract_video_pose3d.py`, `clean_and_solve_motion.py`, `blender_retarget_to_vrma.py`, `vrma_inject_expressions.py`, `video_to_vrma.py`) and ComfyUI 3D prop integration (`tools/comfy3d/`). Note: `C:\Users\super\Documents\ComfyUI\.venv` must remain untouched; Python scripts use `C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe` or `py -3.12`.

## Interface Contracts

### Unified 9-Method Companion Bridge (`VrmViewportController.kt` ↔ `window.CompanionBridge` ↔ `MiyukiUnityBridge.cs`)
1. `setExpression(emotion: String)`: Whitelist `[neutral, happy, angry, sad, relaxed, surprised]`, default `neutral`.
2. `setGesture(gesture: String, durationSec: Float = 0f)`: Whitelist `[Idle, Wave, Peace, Nod, Think, Bow, Headpat_React]` (plus seated/ASMR activity states on Desktop/Studio), duration clamped `[0f, 60f]`.
3. `setViseme(vowel: String?, weight: Float = 0.85f)`: Whitelist `[aa, ih, ou, ee, oh, null]`, weight clamped `[0f, 1f]`.
4. `setSpeaking(speaking: Boolean)`: Toggles lip-sync viseme generator and rests ASMR limb sway during live speech.
5. `setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float)`: All 4 clamped `[0f, 1.5f]`.
6. `setCameraPreset(preset: String)`: Whitelist `[face, upper, full]`, default `upper`.
7. `setEnvironmentPreset(preset: String)`: Whitelist `[Studio Dark, Daylight Sun, Sunset Warmth, Midnight Neon, AR Desk Mode]`.
8. `setLookAtTarget(normX: Float, normY: Float, active: Boolean)`: Coordinates clamped `[-1f, 1f]`, boolean active flag.
9. `setArPassthrough(enabled: Boolean)`: Toggles transparent background and shadowcatcher (`ShadowCatcher` disabled in Desktop Transparent Overlay mode).

## Verification & Concurrency Guardrails
- **Single Unity Process Only:** Strictly serialize all `Unity.exe` runs (`@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0`). Never pass `-nographics` to PlayMode tests, builds, or GPU captures. Direct all `-logFile` and `-testResults` to `$env:TEMP`.
- **Canonical Full Verification:** Run `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1` (parity check, `pytest tests/python`, all 4 sequential Unity EditMode/PlayMode suites, uncached Android `testDebugUnitTest lintDebug`, XML freshness, and workspace guardrails).
- **Standalone Smoke Test:** Run `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\smoke_test_exe.ps1` after building `unity-miyuki-desktop/Builds/MiyukiDesktopCompanion/MiyukiCompanion.exe`.

## Code Layout
- `packages-shared/com.joyfulpascal.miyuki.core/`: Shared UPM runtime & tests referenced by both Unity projects.
- `unity-miyuki-desktop/`: Unity `6000.6.11f1` Windows Desktop Companion (`Assets/Scripts/`, `Assets/Shaders/`, `Assets/Models/`, `Assets/Tests/`, `Builds/`).
- `unity-miyuki-studio/`: Unity `6000.6.11f1` Studio authoring & verification project (`Assets/Scripts/`, `Assets/Shaders/`, `Assets/Models/`, `Assets/Tests/`).
- `android-companion-app/`: Android Kotlin/Compose + WebView Three.js app (`app/src/main/assets/models/shiba_miyuki.vrm` locked under Option A).
- `scripts/`: Blender 5.3 motion authoring (`author_*.py`, `anime_motion_core.py`, `clip_specs/`), `motion_metrics.py`, `verify_all.ps1`, `smoke_test_exe.ps1`.
- `tools/`: `tools/parity/` (cross-project parity guard), `tools/mocap/` (video-to-VRMA), `tools/comfy3d/`.
- `tests/python/`: Python unit/integration tests (`test_anime_motion_core.py`, `test_motion_metrics.py`, `test_parity.py`, `test_mocap_extraction.py`, `test_mocap_solver.py`).
