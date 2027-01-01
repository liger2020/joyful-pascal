# Shiba Miyuki Companion — Visual Mastery & Shipped-Feature Polish Implementation Plan

> [!IMPORTANT]
> **Goal:** Unlock the full visual capability of **Unity 6 URP 17.6** on Desktop/Studio and elevate **Android** visual fidelity while fixing **14 verified bugs and rough edges** across already-shipped features — **before** starting any 2027 roadmap features.
>
> **Hardware Pledge ("2026 Hardware Forever"):** Every upgrade is budgeted for your existing **RTX 4070 Ti (12 GB)** scaling smoothly down to **8 GB VRAM laptops** (leaving `> 6 GB` free for concurrent local LLMs/Whisper/TTS) and your **Pixel 10 Pro XL** kept 4–5+ years (`\$0` mandatory hardware upgrades).

---

## 1. Executive Architecture & Round Sequencing

A 3-way forensic audit (Unity 6 URP Graphics, Android Graphics & UaaL, Shipped-Feature QA) followed by a Principal Architecture Critic pass surfaced **8 critical rendering/CI traps** and confirmed that fixing broken desktop interactions **before** capturing visual showcases avoids rebuilding QA twice.

Per workspace guardrails (`AGENTS.md`), execution is organized into **5 strictly bounded 2-phase milestone rounds** (plus an **Optional Round 6** Unity-as-a-Library gate for Android), each ending with the full 5-suite verification pipeline (`scripts/verify_all.ps1`), parity/hygiene checks, and direct `read_file` inspection of regenerated `1280×720+` GPU renders.

```mermaid
flowchart TD
    R1["Round 1: Core Desktop Polish (P1 + P2)\nWatch-Along, Custom VRM, HUD, MV & Dance"] --> R2["Round 2: Desktop URP 17.6 & Stages (V1 + V2)\nForward+ Light Layers, HDRI/PBR, Blender GLB Stages"]
    R2 --> R3["Round 3: AI/Voice & Android Polish (P3 + P4)\nVoice Duplex, RAG, Practice, Singing, Android UX"]
    R3 --> R4["Round 4: Desktop GPU Compute & Cinema (V3-A + V3-B)\nGPU 3DGS Radix Sort, GPU Weather, Spline Bokeh DoF"]
    R4 --> R5["Round 5: Android Visual Leap (M1-A + M1-B)\nAlpha-Safe Bloom, HDRIs, Draco/KTX2 Stages, Worker 3DGS"]
    R5 --> G{"Post-Round-5 Decision Gate\nInspect Pixel 10 Pro XL Visuals"}
    G -- "Ship Light (~45 MB APK)" --> Done["Release Ready (Start 2027 Roadmap)"]
    G -- "Opt-In Native Unity on Mobile" --> R6["Optional Round 6: Android UaaL (M2-A + M2-B)\nunityLibrary ARM64 Vulkan + AGP 9.0.1 Patcher"]
```

---

## 2. Critic-Verified Guardrails & Pre-Resolved Technical Traps

Every round below explicitly neutralizes the **8 real codebase traps** caught during Critic verification:

1. **Unity 6 URP 17.6 Forward+ & Light Layers (6 Anime/Stage + 3 PBR Shaders):**
   - `PC_Renderer.asset` runs Forward+ (`m_RenderingMode: 2`), which in URP 17.6 requires `#pragma multi_compile _ _CLUSTER_LIGHT_LOOP` (NOT deprecated `_FORWARD_PLUS` currently in **6** shaders: `MiyukiAAAAnimeFace`, `MiyukiAAAAnimeHair`, `MiyukiAAAAnimeToon`, `MiyukiAnimeCelToon`, `MiyukiMToonBangs`, `MiyukiMToonBrowThroughBangs`).
   - Isolating `SemiRealisticPBR` studio fill lights on **URP Light Layer 2 (`PbrCharacterFill`)** in mixed-style squads requires `#pragma multi_compile_fragment _ _LIGHT_LAYERS` + `IsMatchingLightLayer(addLight.layerMask, GetMeshRenderingLayer())` in **all 6 anime/stage shaders + all 3 PBR shaders**, syncing `m_PrefilterWriteRenderingLayers: 1` in Studio's `PC_RPAsset.asset`, and saving/restoring `rend.renderingLayerMask` in `MiyukiAvatarStyleSnapshot`.
2. **Alpha-Safe Multiplicative Contact Shadows:**
   - Switching `MiyukiContactShadow.shader` to multiplicative darkening MUST use `Blend DstColor Zero, Zero One` (preserving destination alpha `> 0.98` for RGBA/Overlay captures), output `half4(lerp(1, _Color.rgb, alpha), 1.0h)` inside the oval and `half4(1, 1, 1, 1)` outside `r2 >= 1.0`, preserve `Queue = Transparent-10` (`2990 > GaussianSplat 2950`), and wire the new torso oval into `SetCaptureHidden(true)`.
3. **Preserving `ActiveCubemap` `64×64` Test Identity:**
   - Existing tests assert `ActiveCubemap.width == 64` AND `ReferenceEquals(RenderSettings.customReflectionTexture, ActiveCubemap)`. Keep `RenderSettings.customReflectionTexture = ActiveCubemap` (`64×64` readable) while binding the new `256×256` HDR `ActiveHdriCubemap` to `_probe.customBakedTexture` (`importance = 2`). Switching all 3 PBR shaders to URP 17's 5-arg Forward+ `GlossyEnvironmentReflection(R, positionWS, roughness, occlusion, normalizedScreenSpaceUV)` samples the `256×256` probe directly while keeping all 64×64 tests green.
4. **Studio 11 `Baseline*` Constant Lock & Desktop Contrast Parity:**
   - Never alter the 11 `Baseline*` constants in [MiyukiUrpSetup.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs). Instead, moderate Desktop's `+34.0f` contrast down to `6–8f` inside `MiyukiUrpSharedHelpers.ApplyVolumeProfileSettings` strictly when `renderProfileOverride == SemiRealisticPbr` (ACES).
5. **Repo Hygiene (`10 MiB` Binary Cap) & `CozyStudyDesk` Lock:**
   - `check_repo_hygiene.py` enforces a hard `10 MiB` limit on every new tracked binary. Every Blender 5.3 stage GLB targets **`4–7 MiB`** (`< 9.5 MiB` hard ceiling). Add `*.ktx2 -text` and `*.wasm -text` to `.gitattributes`. Keep `CozyStudyDeskRoot` locked to `JoyfulPascal/AnimeCelToon` and Option 1 Visible-Hands ASMR 100% untouched.
6. **Android `assets/models/` 5-File Lock & WebView CSP Hash Lock:**
   - Never touch locked `shiba_miyuki.vrm` (`SHA256: 2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`) or add files to `assets/models/` (put new mobile stages in `assets/stages/` and HDRIs in `assets/env/`).
   - Keep `viewer/index.html`'s 4-entry inline `<script type="importmap">` SHA-256 CSP hash untouched by importing new Three.js addons (`RGBELoader`, `DRACOLoader`, `KTX2Loader`) via relative `../lib/...` paths. Use a same-origin `./src/splatSortWorker.js` (`worker-src 'self'`, `'wasm-unsafe-eval'`, never `blob:`) and `THREE.NearestFilter` on `RGBA32F` splat textures for WebGL2/SwiftShader safety.
7. **`MainScreenViewModel.kt` 1,550-Line Cap:**
   - `MainScreenViewModel.kt` is currently 1,427 lines (checked by `test_round_s4_docs_and_hygiene.py`). Route all Round 3 Android logic into `RosterAndDanceDelegate.kt`, `StudyCoachDelegate.kt`, and `CreativeAndPackDelegate.kt`.
8. **Zero `DllImport` in Desktop `UI/*.cs` & Single-Process GPU Unity:**
   - All Win32 Z-order logic stays inside `Platform/Win32/Win32ScreenCaptureProvider.cs`; file pickers use `_ctx.WindowAdapter.OpenFileDialog`. Never run concurrent `Unity.exe` instances or pass `-nographics` to PlayMode/captures.

---

## 3. Anti-Bloat Cuts & Deferrals (Included for Your Confirmation)

| Item | Decision | Reason |
|---|---|---|
| `MiyukiTimelineCinematicBridge.cs` (`com.unity.timeline`) | **Cut** | Zero code uses `PlayableDirector`; `MusicVideoDirectorService` + `MiyukiCameraSplineEvaluator` already drive beat-synced camera shots cleanly without extra serialization surface. |
| 3DGS Spherical Harmonics Band L2 | **Trim to L0 + FP16 L1** | Cuts `+22.5 MB` VRAM at 250K splats with virtually imperceptible difference on room backdrops. |
| 6th Redundant Desktop HDRI (`Studio_Softbox`) | **Trim to 5 HDRIs** | Morning, Noon (shared with Daylight Sun), Sunset, Night, MidnightNeon (`~1.5 MB` total BC6H VRAM). |
| Android Track M1-C (WebGPU + Three.js `r175+` + TSL) | **Defer to 2027+** | `@pixiv/three-vrm` WebGPU `MToonNodeMaterial` is still churning, breaks the pinned `"r170"` notice test, and adds WebView driver risk over 4–5 years for minimal gain over M1-A/M1-B WebGL2. |
| Android Track M2 (`unityLibrary` UaaL) | **Gate as Optional Round 6** | Requires installing ~6 GB Unity Android Build Support + NDK, adds ~50–95 MB APK & ~250–350 MB RAM alongside Gemini Nano. Decide **after** visually reviewing Round 5 on Pixel 10 Pro XL. |

---

## 4. Detailed Phased Implementation Plan

### Round 1 — Core Desktop Feature Polish (`P1` + `P2`)
*Goal: Fix the 6 highest-impact shipped Desktop bugs before running visual showcases.*

#### Phase P1 — Watch-Along Self-Capture Fix, Custom VRM Seated Retargeting & Winged/Tall Ergonomics
- **#1 Watch-Along "Ask Screen" & ASMR Guard:**
  - *Files:* [Win32ScreenCaptureProvider.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Platform/Win32/Win32ScreenCaptureProvider.cs), [WatchAlongVlmService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/AI/WatchAlongVlmService.cs), [WatchAlongRagController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/Controllers/WatchAlongRagController.cs).
  - When `ForegroundWindow` resolves to Miyuki's own process (`fgPid == selfPid`), walk Win32 Z-order (`GW_HWNDNEXT`) to find the topmost visible non-minimized non-self window behind Miyuki and pass it through `WatchAlongPrivacyFilter` *before* pixel capture (returning a non-privacy guidance hint if no background window exists).
  - Suppress `SetGesture` inside `WatchAlongVlmService` whenever `CurrentActivity == MiyukiActivityState.AsmrHeadRest`.
- **#2 Custom VRM Seated Pose Preservation & Activity/Teacup Bone Rebind:**
  - *Files:* [VrmRuntimeAvatarLoader.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Desktop/VrmRuntimeAvatarLoader.cs), Desktop & Studio `MiyukiUnityBridge.cs`, [MiyukiActivityController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiActivityController.cs).
  - Preserve `includesLowerBodyPose` and scaled hips `localPositions` (`targetRestHipsY / sourceRestHipsY`) in `RetargetGestureClips()`.
  - Update `_avatarContext` and re-invoke `activityController?.BindContext(_avatarContext)` inside `RebindAvatarRoot()` (both Desktop & Studio), and unconditionally reset `_hasSipGripOffset = false` on rebind.
- **#3 Tall/Winged VRM Rest-Pose Auto-Calibration, Per-Avatar Persistence & Shared Eye Anchor:**
  - *Files:* [AvatarCalibrationProfile.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/AvatarCalibrationProfile.cs), [MiyukiAvatarPoseCompositor.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiAvatarPoseCompositor.cs), [MiyukiCameraDirector.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiCameraDirector.cs), [ImportCalibrationController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/Controllers/ImportCalibrationController.cs), [DesktopModels.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Core/Contracts/DesktopModels.cs), [DesktopCompanionApp.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/DesktopCompanionApp.cs).
  - Compute `AutoCalibrateFromAvatar()` from captured standing rest-pose bone metrics (deriving body height from head/eye bones + crown offset so wings never skew height, while preserving exact synthetic wingless test outputs `-0.10f / 0.14f / > 1.75f`).
  - Apply `_seatHeightOffsetMeters` during lower-body seated clips + automatic clamped seated Z-forward clearance when back-wing meshes sit behind `UpperChest`.
  - Persist per-avatar `avatarCalibrationsById` in `DesktopSettingsDto` (re-applied *after* async custom VRM restore, cleanly `0,0,0` for default Shiba Miyuki).
  - Add one shared **`GetAvatarEyeWorldPosition()`** helper (reused by MV framing here and Bokeh autofocus in Round 4) and apply `_eyeLevelOffsetMeters` to `ComputeBuiltInMvShot()`.

#### Phase P2 — Desktop Studio HUD Layout Polish, MV Director Auto-Release & Dance Motion Continuity
- **#4 Desktop Studio HUD Overlap & Tooltip Fixes:**
  - *Files:* [StudioHudBuilder.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/Builders/StudioHudBuilder.cs), [StudioWatchAlongRagBuilder.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/Builders/StudioWatchAlongRagBuilder.cs), [StudioCreativeModeBuilder.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/Builders/StudioCreativeModeBuilder.cs), [DesktopUiView.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/DesktopUiView.cs), [StudioHudAndStoryController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/Controllers/StudioHudAndStoryController.cs), [RosterAndGroupController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/UI/Controllers/RosterAndGroupController.cs).
  - Wrap `StudioPomodoroCard` + quick-pill strip in a top-left `VerticalLayoutGroup` (updating `DesktopRosterAndGroupTests.cs:338-339` layout expectation while keeping `HoverDockRect <= 440f` and `ImportCalibrationModalRect <= 404×456`); stack `AsmrHeadphonesToast`, `WatchAlongLiveBadge`, and `WebcamLiveBadge` in a top-center layout group; shift `PhotoModeToolbar` to `y = 120` when `StudioDanceBarRoot` is active; trim `StudioMiniMusicBar`/`StudioPillDock` widths for `>= 26 px` gap at `1280×720`; clamp `ShowTooltip()` inside `canvasRt.rect`; add `Truncate`, `PlayOpen`, and `StudioSquadPill` highlight.
- **#5 AI MV Director Auto-Stop & Cut-Start Smoothness:**
  - *Files:* [MusicVideoDirectorService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Creative/MusicVideoDirectorService.cs), [MiyukiCameraDirector.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiCameraDirector.cs).
  - Subscribe to Solo & Group Dance state changes to auto-stop MV Director and call `ClearExternalCameraOverride()` on dance exit.
  - Eliminate post-cut `SmoothDamp` ramp lag on moving trajectories (`CraneOrbit`, `DollyPan`) and factor `EyeLevelOffsetMeters` into `SoloistCloseUp`.
- **#6 Dance 1-Frame Choreography Pop, Group Dance Pause Clock & VRMA Loop Seam:**
  - *Files:* [MiyukiDanceController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiDanceController.cs), [GroupDanceDirector.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/GroupDance/GroupDanceDirector.cs), [GroupDancerActor.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/GroupDance/GroupDancerActor.cs), [VrmaMotionLoader.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/VrmaMotionLoader.cs).
  - Evaluate choreography transition crossfades on the exact transition frame (zero 1-frame snap); replace raw `dspTime - origin` with pause-aware delta DSP accumulation in `GroupDanceDirector`; scale `GroupDancerActor` contact shadow elevation by `CurrentFootScaleRatio` (deduplicated with Round 2); interpolate `CurrentLookAt` across VRMA loop seams and remove the 2048-char regex limit in `ExtractPresetLookCurves()`.

- **Round 1 Verification & Visual QA:**
  - Automated tests in `DesktopWatchAlongAndRagTests.cs`, `OverlayAlphaAndVrmLoaderTests.cs`, `DesktopDualStylePbrTests.cs`, `UiAndCompositionTests.cs`, `DesktopCreativeStudioTests.cs`, `Phase1314DanceTests.cs`, `Phase15GroupDancePlayModeTests.cs` + full `scripts/verify_all.ps1`.
  - GPU `1280×720+` PNG inspection via `read_file`: `ete_aerial_pilot_unity_hybrid_pbr.vrm` seated/sipping/ASMR/MV-Shot-3, expanded Pomodoro + Dance/Photo HUD, Watch-Along Ask Screen + ASMR preservation.

---

### Round 2 — Desktop Unity 6 URP 17.6 Rendering & Authored Blender 5.3 Stages (`V1` + `V2`)
*Goal: Deliver the single biggest visual jump across Desktop & Studio — studio-grade lighting, luminous PBR skin alongside AnimeToon, grounded shadows, and real textured architectural stages.*

#### Phase V1 — Forward+ `_CLUSTER_LIGHT_LOOP`, URP Light Layers, 1K HDRI Skyboxes, Calibrated PBR & Multiplicative Contact Shadows
- **Forward+ & Light Layer Upgrade (All 6 Anime/Stage + 3 PBR Shaders):**
  - *Files:* Desktop & Studio `Assets/Shaders/` (`MiyukiAAAAnimeFace`, `MiyukiAAAAnimeHair`, `MiyukiAAAAnimeToon`, `MiyukiAnimeCelToon`, `MiyukiMToonBangs`, `MiyukiMToonBrowThroughBangs`), `packages-shared` (`MiyukiPbrCommon.hlsl`, `MiyukiPbrSkinSSS`, `MiyukiPbrHairAniso`, `MiyukiPbrEyeCornea`), Studio `PC_RPAsset.asset`, `MiyukiPbrMaterialUtility.cs`.
  - Replace deprecated `_FORWARD_PLUS` with `_CLUSTER_LIGHT_LOOP` across all 6 anime/stage shaders; add `#pragma multi_compile_fragment _ _LIGHT_LAYERS` + `IsMatchingLightLayer` to all 9 shaders; sync Studio `PC_RPAsset.asset` (`m_HDRColorBufferPrecision: 1`, `m_PrefilteringModeAdditionalLightShadows: 2`, `m_PrefilterWriteRenderingLayers: 1`, soft shadow prefiltering); snapshot & restore `rend.renderingLayerMask` in `MiyukiAvatarStyleSnapshot`.
- **5 Bundled 1K HDRIs + Panoramic Skybox + 6 PBR Skin/Lighting Fixes:**
  - *Files:* `scripts/generate_hdri_skyboxes.py` (new), `Assets/Resources/HDRI/*.exr` (5 files, both projects, added to `check_parity.py`), `MiyukiPanoramicSkybox.shader` (new in `packages-shared`), [MiyukiIblProbeController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiIblProbeController.cs), [MiyukiUrpSharedHelpers.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiUrpSharedHelpers.cs), [GroupDanceModels.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/GroupDance/GroupDanceModels.cs), `DesktopScenePopulator.cs`, `MiyukiScenePopulator.cs`.
  - Generate 5 license-free `1024×512` `.exr` HDRIs (Morning, Noon, Sunset, Night, MidnightNeon), bind `256×256` HDR `ActiveHdriCubemap` to `_probe.customBakedTexture` (keeping `ActiveCubemap` `64×64` on `RenderSettings.customReflectionTexture` for test identity!), upgrade all 3 PBR shaders to 5-arg Forward+ `GlossyEnvironmentReflection` + `_ADDITIONAL_LIGHT_SHADOWS` / `_SCREEN_SPACE_OCCLUSION` / `_REFLECTION_PROBE_BLENDING` / `_REFLECTION_PROBE_BOX_PROJECTION`.
  - Fix all 6 PBR skin muddiness bugs: normalized Valve/Jimenez wrap diffuse, rose-peach pre-integrated RGB wrap SSS (`float3(0.45, 0.28, 0.20)`), soft front-key fallback on backlit stages, gentler face self-shadow (`0.58` floor), calibrated HDRI hemisphere diffuse irradiance floor (`>= 0.52`), URP Light Layer 2 (`PbrCharacterFill`) wide 3-point fill covering 5-dancer mixed squads without touching AnimeToon Miyuki, and Desktop ACES contrast moderation (`6–8f`) inside `MiyukiUrpSharedHelpers` (leaving all 11 Studio `Baseline*` constants untouched!).
- **Alpha-Safe Multiplicative Contact Shadows & 6 Forward+ Concert Lights:**
  - *Files:* [MiyukiContactShadow.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiContactShadow.cs), `MiyukiContactShadow.shader`, [CrystalHoloStageBuilder.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/Stages/CrystalHoloStageBuilder.cs), [GroupDanceDirector.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/GroupDance/GroupDanceDirector.cs).
  - Dynamic stage floor clearance (never sinking below `LoftAreaRug`), `Blend DstColor Zero, Zero One` multiplicative darkening with `half4(1,1,1,1)` outside the oval (`Queue = Transparent-10`), 3rd soft torso/pelvis oval wired into `SetCaptureHidden(true)`, Slot 0 hangout shadow updates, and 6 Forward+ lights (2 shadowed spots, 2 beat rims, 2 floor uplights) on `CrystalHoloStage`.

#### Phase V2 — Blender 5.3 Authored Textured GLB Stages (`ModernLoft`, `CafeWindow`, `NightBalcony`)
- **Headless Blender 5.3 Authoring Pipeline + Unified Architectural Stage Shader:**
  - *Files:* `scripts/stage_art_utils.py`, `scripts/author_modern_loft.py`, `scripts/author_cafe_window.py`, `scripts/author_night_balcony.py`, `scripts/build_all_assets.py`, `packages-shared/.../Shaders/MiyukiArchitecturalStage.shader` (new), `Assets/Models/miyuki_{modern_loft,cafe_window,night_balcony}.glb` (`4–7 MiB` each, `< 9.5 MiB` cap, both Desktop & Studio), `tools/parity/check_parity.py` (`BINARY_PARITY_PATHS`).
  - Export 3 detailed, beveled, 2K-textured + Cycles OIDN Day/Sunset/Night GI-baked architectural GLB stages:
    - **Modern Loft:** Wide-plank oak floor, flush woven rug (`<= 0.0015m`), cast-concrete feature wall, black-steel mullion window with rain-streaked glass & panoramic city vista, walnut credenza, Monstera plant, brass arc lamp + volumetric sunbeam shafts + 3 Forward+ practical lights.
    - **Cafe Window:** Herringbone walnut floor, fluted timber wainscoting, arched brass French window with raindrop glass, exterior twilight streetscape + bokeh lamps, marble bistro table, bentwood chair, latte cup, amber pendant + 2 wall sconces + volumetric sun shafts.
    - **Night Balcony:** Wet-sheen basalt tiles, stone parapet, wrought-iron railing (`z <= -2.15m`, preserving full 5-dancer floor clearance `x ∈ [-2.8, 2.8], z ∈ [-1.9, 1.8]`), timber pergola + warm catenary fairy-bulb strings, brass/washi corner lantern, multi-layer 3D silhouette skyline + panoramic starry sky dome + exponential height/distance horizon fog + 5 Forward+ practical lights.
- **Runtime Stage Builder Integration & Multi-Stage Rain/Weather:**
  - *Files:* `ModernLoftStageBuilder.cs`, `CafeWindowStageBuilder.cs`, `NightBalconyStageBuilder.cs`, [MiyukiEnvironmentDirector.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiEnvironmentDirector.cs), `MiyukiBackdropController.cs`.
  - Load authored GLB prefabs with procedural fallback for minimal EditMode tests; enable `ComputeWeatherBackdropVisible` and dynamic rain-glass/skyline binding across all 4 stages; keep `CozyStudyDesk` (`JoyfulPascal/AnimeCelToon`) and Option 1 Visible-Hands ASMR 100% untouched.

- **Round 2 Verification & Visual QA:**
  - Automated tests: PBR cheek luminance parity in mixed-style trio, `_CLUSTER_LIGHT_LOOP` + `_LIGHT_LAYERS` shader assertions, `ActiveCubemap` 64×64 identity + `256×256` HDRI probe assertions, Studio 11 `Baseline*` lock, GLB stage mesh/GI/clearance assertions, `check_parity.py`, `check_repo_hygiene.py`, full `scripts/verify_all.ps1`.
  - GPU `1280×720+` PNG inspection via `read_file`: mixed-style trio on CrystalHoloStage & NightBalcony, PBR solo across Morning/Sunset/Night, authored ModernLoft (Day + Rain Night), CafeWindow (Sunset), NightBalcony (Solo + 5-Dancer), and `CozyStudyDesk` regression check.

---

### Round 3 — AI/Voice/Study/Singing & Android Core Polish (`P3` + `P4`)
*Goal: Finish the remaining 8 shipped-feature polish fixes across Desktop and Android.*

#### Phase P3 — Full-Duplex Voice, Local RAG Study Coach, Practice Mode & Singing Polish
- **#8 Full-Duplex Voice Persistence, Seated Nods & Adaptive Noise Floor:**
  - *Files:* [FullDuplexVoiceService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Voice/FullDuplexVoiceService.cs), `SettingsVoiceDuplexSection.cs`, `DesktopModels.cs`.
  - Persist `fullDuplexMicDevice`, `fullDuplexBargeInMultiplier`, and `fullDuplexBackChannelEnabled` in `DesktopSettingsDto`; permit gentle back-channel nods during `Seated_Idle_Breathe` / `Seated_Chat_Listen` (strictly blocked in `AsmrHeadRest`); add slow ambient RMS noise-floor adaptation (`Max(VadThreshold, noiseFloor * 2.4f)`).
- **#9 Local RAG Relevance Gate, Token Cache & Real Desktop Quiz Grading:**
  - *Files:* [LocalRagStudyService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/AI/LocalRagStudyService.cs), `StudioWatchAlongRagBuilder.cs`, `WatchAlongRagController.cs`, [LocalRagStudyEngine.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ai/LocalRagStudyEngine.kt).
  - Tighten automatic chat-injection threshold (`BM25 >= 0.35 || trigram >= 0.22`) on both Desktop & Android so casual greetings never pull unrelated PDF chunks; cache pre-tokenized indices in memory (avoiding main-thread DPAPI decrypt per turn); exclude generic stopwords/adverbs from quiz blanks and add `"Review Again"` + optional A/B/C/D grading to Desktop's Quiz card.
- **#10 Webcam Pose Mirror & Practice Mode Polish:**
  - *Files:* [WebcamPoseMirrorService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Creative/WebcamPoseMirrorService.cs), `MiyukiDanceController.cs`.
  - Preserve active external `.vrma`/`.vmd`/`.choreo.json` routines on `StartPractice()`; remove duplicate `EvaluateDanceFrameAtTime()` per frame; crossfade + seek audio smoothly on A-B loop wrap; apply lightweight One-Euro/SLERP temporal smoothing to 30 Hz UDP pose frames for silky 60 FPS motion.
- **#11 Singing Audio-Clock Lock, Warmer Formants & `.lrc` UI Import:**
  - *Files:* [MiyukiSingingService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Voice/MiyukiSingingService.cs), `StudioRelease30DBuilder.cs`, `PlaylistSoundscapeController.cs`.
  - Lock `_state.ElapsedSeconds` to `_vocalAudioSource.time` when playing; upgrade offline formant synth with raised-cosine envelopes, 35 ms pitch portamento, and subtle breath aspiration; surface `+ .lrc` file picker (via `_ctx.WindowAdapter.OpenFileDialog`, zero `DllImport`) and dimmed `NextLyricLine` row in the Singing card.

#### Phase P4 — Android UX & Performance Polish + Desktop Memory/MCP Trustworthy Controls
- **#7 Android Singing Non-Ducking, True Pure Avatar Mode, Bottom-Sheet UX & Photo-Only Send:**
  - *Files:* [MainScreen.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreen.kt), [StudioBottomSheetRouter.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/StudioBottomSheetRouter.kt), [ChatOverlay.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/ChatOverlay.kt), `CreativeAndPackDelegate.kt`, `StudyCoachDelegate.kt` (keeping `MainScreenViewModel.kt < 1550` lines!).
  - Duck soundscape only for TTS (`isSpeaking`), never `singingState.isSinging`; hide `AvatarStateStrip` and collapse `TopHudBar` to a minimal corner action row in Pure Avatar Mode; use per-tab scroll state (`key(selectedStudioTab)`), `animateFloatAsState` sheet height, suppress duplicate background `StatusBannerBar`, and auto-close the sheet on Story/Group Dance launch; allow photo-only Send (`"Explain this image."`); revert broken `activeModelSource` on `onModelError()` without touching locked `shiba_miyuki.vrm`.
- **#12 Android Off-Main-Thread Encrypted Roster & Dance Persistence:**
  - *Files:* [RosterAndDanceDelegate.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/RosterAndDanceDelegate.kt), `RosterStore.kt`.
  - Apply optimistic `_uiState` updates on Main, dispatch AES-256-GCM persistence and `.vrma` file deletion onto `ioDispatcher`, and debounce `setGroupCanonBeatLag` writes by 200 ms.
- **#13 Memory Distillation Precision & Strict Block Cap:**
  - *Files:* [MemoryDistillationService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/AI/MemoryDistillationService.cs).
  - Honor `_lastDistilledHistoryCount` during automatic idle passes; distinguish `llmUnavailable` (`null`) from `llmFoundNoFacts` (empty list) so casual chatter never falls through to offline regex heuristics; strictly enforce `MaxMemoryBlocks` when all blocks are pinned.
- **#14 Local MCP Bridge Per-Tool Permission Reset & `.ics` File Picker:**
  - *Files:* [LocalMcpBridgeService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/AI/LocalMcpBridgeService.cs), `StudioFeatureModalsBuilder.cs`, `MemoryAndMcpController.cs`.
  - Add a compact Tool Permissions section to the MCP modal (`AskBeforeRun` ↔ `AllowReadOnly` [read-only tools only] ↔ `Deny`, preserving the `AppendNote` write-approval invariant) plus a `Browse` button for `.ics` via `_ctx.WindowAdapter.OpenFileDialog`.

- **Round 3 Verification & Visual QA:**
  - Automated tests across `DesktopRelease30DTests.cs`, `DesktopWatchAlongAndRagTests.cs`, `DesktopCreativeStudioTests.cs`, `DesktopMemoryMcpStoryDeskTests.cs`, `MainScreenViewModelTest.kt`, `RosterAndGroupDanceTest.kt`, `LocalRagAndVisionTest.kt`, plus `test_round_s4_docs_and_hygiene.py` (`MainScreenViewModel.kt < 1550` lines) and full `scripts/verify_all.ps1`.
  - Visual QA PNG inspection: Desktop Settings Voice Duplex, Study RAG Quiz card, Playlist Singing 2-line preview, MCP Bridge modal, Memory Mind Map, and Android Compose Preview (`android preview render`) of Pure Avatar Mode + Studio Sheet.

---

### Round 4 — Desktop GPU Compute & Cinema Camera (`V3-A` + `V3-B`)
*Goal: Eliminate 3DGS CPU stalls, scale weather VFX to GPU compute, and elevate MV/Photo cinematography — staying under `1.7 GB` peak VRAM.*

#### Phase V3-A — HLSL Compute GPU 3DGS (Radix Sort + Frustum Culling + L1 SH) & GPU Weather VFX
- **100% GPU 3DGS Pipeline (Zero CPU Sort Stalls):**
  - *Files:* `packages-shared/.../Shaders/MiyukiGaussianSplatSort.compute` (new), `MiyukiGaussianSplat.shader`, [GaussianSplatParser.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/Stages/GaussianSplatParser.cs), [GaussianSplatRenderer.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/Stages/GaussianSplatRenderer.cs).
  - Implement `CS_FrustumCullAndKeys` + 4-pass 8-bit Device Radix Sort (`CS_RadixHistogram`, `CS_RadixPrefixSum`, `CS_RadixScatter`) + `Graphics.RenderMeshIndirect` (~0.45 ms GPU at 250K splats on RTX 4070 Ti; every-frame continuous sort eliminating `5 cm / 5°` hysteresis pop!).
  - Optionally parse FP16-packed **L1 SH** (`f_rest_0..8`, 18 B/splat; L2 trimmed per Critic) for view-dependent specular sheen when present in `.ply`. Retain EditMode CPU fallback (`TryCopySortIndices`, `SortIfCameraMoved`) so all existing tests stay green.
- **Pure HLSL Compute GPU Weather VFX (`12K–24K` Particles, Zero VFX Graph Bloat):**
  - *Files:* `packages-shared/.../Shaders/MiyukiGpuWeather.compute` (new), `MiyukiGpuWeatherParticle.shader` (new), `packages-shared/.../Runtime/MiyukiGpuWeatherController.cs` (new), `MiyukiEnvironmentDirector.cs`.
  - Render `12K` default (`24K` High tier) GPU curl-noise particles via `RenderMeshIndirect` with `SampleSceneDepth` soft fades for Cherry Blossoms, Light Rain (with ground splashes), Snowflakes, Shooting Stars, Fireworks, plus gentle sunbeam dust motes & bokeh halos.
  - Keep the 5 legacy `ParticleSystem` GameObjects active (disabling only `ParticleSystemRenderer.enabled`), honor `env.IsWeatherCaptureHidden`, skip `MiyukiUiOverlayCamera`/`MiyukiOverlaySsaaCamera`, and expose deterministic `SimulateToTime(float seconds)` for batch QA.

#### Phase V3-B — Centripetal Catmull-Rom Spline Camera, Eye-Autofocus Optical `Bokeh` DoF & Subtle `ScreenSpaceLensFlare`
- **Cinema Spline Camera & Rack-Focus Optical Bokeh:**
  - *Files:* `packages-shared/.../Runtime/MiyukiCameraSplineEvaluator.cs` (new), `MiyukiCameraDirector.cs`, `MusicVideoDirectorService.cs`, `PhotoModeDiaryService.cs`, `MiyukiStoryController.cs`, Desktop Photo Mode UI builder/controller (zero `DllImport`).
  - Upgrade MV Director & Story Cinema sweeps to arc-length-parameterized Centripetal Catmull-Rom splines (`alpha = 0.5`).
  - Add critically-damped eye-bone autofocus (`GetAvatarEyeWorldPosition()` from Round 1!) driving `DepthOfFieldMode.Bokeh` (`f/1.8–f/8.0`, `35–85 mm`) exclusively in MV Director, Photo Mode (with Aperture / Focus Distance / Auto-Focus Eye Lock sliders), and Story Cinema.
  - Extend `MiyukiCameraDirector.RestoreSavedDofState()` to save/restore Bokeh parameters cleanly, preserving `DeskHeadRestAsmr` (`DepthOfFieldMode.Gaussian`) and `CozyStudyDesk` idle (`DepthOfFieldMode.Off`).
  - Enable subtle bloom-coupled URP 17.6 `ScreenSpaceLensFlare` (`intensity: 0.14–0.20`, disabled in Overlay & CozyStudyDesk default) on `NightBalcony`, `CrystalHoloStage`, and `CafeWindow`. *(Timeline bridge cut per Critic.)*

- **Round 4 Verification & Visual QA:**
  - Automated tests: GPU Radix Sort vs CPU order (0 inversions on 10K & 100K splats, `< 1 ms` CPU dispatch), FP16 L1 SH PLY parse, GPU weather deterministic step + zero capture leak, Catmull-Rom C1 continuity, Bokeh DoF save/restore & CozyStudyDesk/ASMR locks, full `scripts/verify_all.ps1`.
  - GPU `1280×720+` PNG inspection via `read_file`: 3DGS continuous orbit, GPU Sakura on NightBalcony, GPU Rain on CafeWindow, MV Director Bokeh rack-focus, Photo Mode `f/1.8` portrait.

---

### Round 5 — Android Mobile Visual Leap (`M1-A` + `M1-B`)
*Goal: Close ~75% of the visual gap between Desktop and Pixel 10 Pro XL in a lean `~42–48 MB` APK with zero NDK/AGP risk and 4–5 year battery/thermal efficiency.*

#### Phase M1-A — Alpha-Safe Dual-Kawase Bloom, Bundled HDRIs, Hybrid PBR+MToon Fix & Anime Polish
- *Files:* `android-companion-app/app/src/main/assets/viewer/src/` (`postfx.js` [new], `animePolish.js` [new], `contactShadow.js` [new], `scene.js`, `pbrStyle.js`, `groupDance.js`), `assets/viewer/lib/RGBELoader.js` (relative import `../lib/RGBELoader.js` — preserves `index.html` importmap SHA-256 hash!), `assets/env/*.hdr` (`5× 256×128` compressed HDRIs, `~0.3–1.0 MB` total).
- **Alpha-Safe 3-Pass HalfFloat Dual-Kawase Selective Bloom (`postfx.js`):** Preserves `ArCameraPreview` transparent alpha (unlike stock `UnrealBloomPass`) + subtle vignette/contrast polish; lower WebView pixel-ratio clamp from `2.25` to `2.0` (`scene.js:49`) to save ~21% fillrate on 6.8" OLED and offset bloom cost.
- **Bundled HDRI IBL + Hybrid PBR+MToon Fix:** Load matched `256×128` `.hdr` via `PMREMGenerator` inside `ensurePbrEnvironment` (preserving `scene.environment === null` during mixed-style Group Dance as asserted by V8 tests!); preserve `MeshStandardMaterial`/`MeshPhysicalMaterial` IBL on hybrid VRMs like `ete_aerial_pilot_unity_hybrid_pbr.vrm` and scope Miyuki's `0x6ee7b7` mint rim to Shiba Miyuki only.
- **Smooth Weld-Normal Outlines, Anime Face/Hair Polish & Foot Contact Shadows:** Add `animePolish.js` (clean silhouette outlines + subtle anime face shadow lift & hair highlight band) and `contactShadow.js` (grounded foot + pelvis shadow ovals on opaque stages, hidden in AR).
- Preserve all Kotlin literal JS contract strings (`THREE.NeutralToneMapping`, `1.05`, `PMREMGenerator`, `MeshPhysicalMaterial`, `ACESFilmicToneMapping`, `modernLoftGroup`, `cafeWindowGroup`).

#### Phase M1-B — Authored Draco+KTX2 Blender Mobile Stages & 14× Faster Web-Worker 3DGS
- *Files:* `scripts/export_mobile_stages.py` (new, headless Blender 5.3 + Draco/KTX2 export `< 3 MB` per stage), `android-companion-app/app/src/main/assets/stages/{modern_loft,cafe_window,night_balcony}.glb` (never touching `assets/models/` 5-file invariant!), `assets/viewer/lib/` (`DRACOLoader.js`, `KTX2Loader.js`, `draco_decoder.wasm`, `basis_transcoder.wasm`), `assets/viewer/src/splatSortWorker.js` (new, same-origin!), `assets/viewer/src/gaussianSplat.js`, `assets/viewer/index.html` (add `'wasm-unsafe-eval'` + `worker-src 'self'`, staying `< 120` lines!), `android-companion-app/app/build.gradle.kts` (`noCompress += setOf("ktx2", "hdr", "wasm")`), `.gitattributes` (`*.ktx2 -text`, `*.wasm -text`).
- **Authored Mobile Stages with Sync Procedural Fallback:** Keep `modernLoftGroup`, `cafeWindowGroup`, and `nightBalconyGroup` constructed synchronously (preserving `isPointLight` and `userData.baseRoughness` contracts!), then asynchronously upgrade them with lightweight Draco+KTX2 textured GLB architecture (`~2.5–3.0 MB` each).
- **14× Faster Mobile 3DGS:** Move splat geometry into a static `RGBA32F` `DataTexture` using **`THREE.NearestFilter`** (WebGL2/SwiftShader safe) and offload radix/counting depth sort to same-origin `./src/splatSortWorker.js` (raising mobile splat ceiling from `65K` → `200K–250K` with smooth 60 FPS orbiting while preserving synchronous `updateGaussianSplatSort(cam)` return & `600`-splat reset test contract).

- **Round 5 Verification & Visual QA:**
  - Uncached Android Gradle `:app:testDebugUnitTest :app:lintDebug`, pytest `test_android_viewer_js_modules.py` (live SwiftShader WebGL2 boot, zero CSP violations), `test_supply_chain_and_golden.py`, `test_round_s4_docs_and_hygiene.py`, `check_repo_hygiene.py`, plus headless Chromium/WebGL2 rendered visual QA PNGs inspected via `read_file` across Modern Loft, Cafe Window, Night Balcony, Hybrid PBR VRM, and 3DGS.

---

### Optional Round 6 (Post-Round-5 Decision Gate Only) — Android Unity-as-a-Library (`M2-A` + `M2-B`)
> [!WARNING]
> **Only execute if you decide after inspecting Round 5 on Pixel 10 Pro XL that you want native Unity 6 URP shaders on Android**, accepting the tradeoffs: installing ~6 GB Unity `6000.6.11f1` Android Build Support + IL2CPP + NDK via Unity Hub, increasing ARM64 APK size by **~50–95 MB** (`~100+ MB` total), and adding **~250–350 MB RAM** pressure alongside on-device Gemini Nano AICore.

- **Phase M2-A — Shared Shader Consolidation & Lean `unity-miyuki-mobile/` Project:**
  - Consolidate `MiyukiAAAAnime*.shader` into `packages-shared/com.joyfulpascal.miyuki.core/Shaders/` (re-populating both Desktop & Studio scene/material references cleanly to resolve dual `.meta` GUIDs and updating `check_parity.py`).
  - Create lean `unity-miyuki-mobile/` (ARM64 IL2CPP, Vulkan primary, `Mobile_RPAsset.asset` + `Mobile_Renderer.asset`, guarding `R16_UNorm` in `MiyukiHairShadowRenderFeature.cs:46` & compute check in `MiyukiGaussianSplat.shader:31`), loading locked `shiba_miyuki.vrm` directly from APK assets untouched.
  - Build `scripts/export_android_unity_library.ps1` post-export patcher for AGP `9.0.1` + `compileSdk = 36` + `RepositoriesMode.FAIL_ON_PROJECT_REPOS` (stripping legacy `flatDir`).
- **Phase M2-B — `MiyukiViewportBackend` Abstraction & Opt-In Gradle Integration:**
  - Extract `MiyukiViewportBackend` interface in `VrmViewportController` (keeping the Round 5 Three.js WebView backend as default and preserving all 138 existing Android tests!).
  - Gate `:unityLibrary` behind `-PmiyukiEnableUnity=true` so default `scripts/verify_all.ps1` stays fast; manage the process-global `UnityPlayerForActivityOrService` singleton cleanly (`pause()`/detach without `destroy()`).

---

## 5. Hardware-Longevity Budget Summary (2026 Hardware Forever)

| Platform & Tier | Peak Active Memory / APK Impact | Frame Time / FPS Target | Concurrent AI Headroom |
|---|---|---|---|
| **Desktop High** (RTX 4070 Ti 12 GB) | `~1.4–1.7 GB` total VRAM (`+85 MB` delta vs baseline) | **120+ FPS** (`< 2.3 ms` GPU delta, `0 ms` CPU 3DGS stall) | `> 10 GB` VRAM free for local LLM + Whisper + TTS |
| **Desktop Balanced** (8 GB Laptop Floor) | `~1.3–1.5 GB` total VRAM (2× MSAA, `12K` GPU weather, `150K` 3DGS) | **60 FPS locked** (`CozyStudyDesk` idle DoF Off = low fan noise) | `> 6 GB` VRAM free for local AI |
| **Android Round 5** (Pixel 10 Pro XL — Track M1) | `~42–48 MB` APK (`+10–14 MB` delta), DPR clamped to `2.0` | **60 FPS** WebGL2, ~21% fillrate saved vs current `2.25` DPR | Full Gemini Nano AICore RAM headroom preserved |
| **Android Optional Round 6** (Track M2 UaaL) | `~100–135 MB` ARM64-only APK, `+250–350 MB` RAM | **60 FPS** native Vulkan URP | Tighter RAM with Gemini Nano (opt-in only) |

---

## 6. Decisions Needed Before Execution

Please review and confirm these **3 quick choices** so we can start immediately:

1. **Approve Scope & Critic Cuts:** Confirm cutting the unused `com.unity.timeline` bridge, trimming 3DGS SH to L0+FP16 L1 (no L2), and deferring Android WebGPU (`M1-C`) to 2027+.
2. **Android Engine Strategy:** Confirm building **Round 5 (`M1-A + M1-B` Upgraded Three.js)** first and treating **Round 6 (`M2` Unity-as-a-Library)** as an optional decision gate **after** you visually inspect Round 5 on your Pixel 10 Pro XL.
3. **Start with Round 1 (`P1 + P2`)?** Confirm kicking off **Round 1** (fixing Watch-Along Ask Screen, Custom/Winged VRM poses & calibration, Studio HUD overlaps, MV camera hijack & Dance motion polish) first, followed immediately by **Round 2** (Desktop Unity 6 URP 17.6 lighting/PBR/Blender GLB stages) — or tell me if you prefer to jump straight to **Round 2** first!
