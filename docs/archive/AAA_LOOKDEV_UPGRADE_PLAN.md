# AAA Look-Dev Upgrade Implementation Plan (`/boost` — Critic-Vetted)

> [!IMPORTANT]
> **Baseline Commit:** Built cleanly on top of verified full-codebase bug-fix commit `2a34d1c` on `master`.
>
> **Goal:** Close the visual quality gap between Shiba Miyuki Companion (Desktop, Studio, and Pixel 10 Pro XL Mobile) and top-tier Unity anime/hybrid-PBR benchmarks (*Genshin Impact*, *Girls' Frontline 2: Exilium*, *E.T.E Chronicle*) using **100% engine-native Unity 6 URP 17.6 + Blender 5.3 OptiX + Three.js WebGL2 / Unity 6 Vulkan Mobile craft** within existing hardware limits (RTX 4070 Ti 12 GB & Pixel 10 Pro XL Tensor G5 running Gemini Nano concurrently).
>
> **Critic-Vetted Architecture:** This plan has been audited by an independent Principal Graphics Critic against live Blender 5.3.0 empirical bakes, URP 17.6 HLSL (`GlobalIllumination.hlsl`, `UberPost.shader`), and all automated test/parity contracts. All 6 discovered landmines (Cycles `float_buffer` HDR bake, PBR URP Lit clothing calibration, ZZZ SpecMask channel preservation, shadow-coord pragmas + 4 real outline passes, cutting overlapping-stage APV in favor of 1024px linear-HDR Cycles GI + directional bounce SH, and exact Android bridge/literal/export contracts) are integrated below.
>
> **Scope Boundary:** All changes live strictly inside `joyful-pascal`. Any `local-3d-studio` v7 VRM upgrades remain in the sibling workspace; Round L2 prepares seamless **auto-ingestion** on the `joyful-pascal` side whenever a v7 VRM is loaded.

---

## 1. Verified Root-Cause Diagnosis (Code + Live Blender/GPU Render Evidence)

Inspections of `packages-shared/`, `scripts/stage_art_utils.py`, `PC_RPAsset.asset`, live Blender 5.3.0 test bakes, and freshly rendered `1280×720+` PNGs (`phase5_studio_hud_default.png`, `phase6_story_asmr_closeup.png`, `pbr_style_showcase_studio.png`, `modern_loft_pbr_studio.png`, `cafe_window_sunset_studio.png`) identified **5 verified visual bottlenecks**:

| # | Root Cause (Verified File & Line) | Visual Symptom Observed | Target Round |
|---|---|---|---|
| **1** | **Non-Linear Clipped Cycles GI Pipeline** — `scripts/stage_art_utils.py:726–770` allocates `bpy.data.images.new(..., alpha=False)` **without `float_buffer=True`**, baking into an 8-bit `sRGB` buffer (hard-clipping HDR irradiance `> 1.0` before rolloff and applying `rgb / (1 + rgb * 0.50)` + 3×3 bilateral blur in non-linear sRGB space, pulling `1.0` sRGB down to `0.667` sRGB = `0.40` linear). Bakes also run CPU 32 samples at 512px (`author_modern_loft.py:242`, `author_cafe_window.py:223`, `author_night_balcony.py:218`) with flat untextured BSDF bounce. | Crushed window bounce highlights, muddy midtone rolloff, flat chroma bounce, and soft 512px corner shadow bleed across Modern Loft, Cafe Window, and Night Balcony. | **Round L1** |
| **2** | **LDR Color Grading + Desktop/Studio Contrast Drift + Unconvolved 256px HDRIs + PBR Lit Cloth Energy** — Both Desktop & Studio `PC_RPAsset.asset:79` use `m_ColorGradingMode: 0` (LDR); Desktop `MiyukiUrpSetup.cs:36` pushes `colorContrast = 34.0f` / `colorSaturation = 13.0f` vs Studio's `6.0f` / `8.0f`; `AuthoredStageSceneBuilder.cs:43` caps `HDRI_*.exr` at `256` without GGX `Specular` convolution; `MiyukiPbrMaterialUtility.cs:406–500` maps clothing to built-in **`Universal Render Pipeline/Lit`** with conservative albedo/reflection calibration under ACES. | Highlights clip before tonemapping; under Semi-Realistic PBR + ACES, Miyuki's white uniform blouse drops to **muddy mid-grey** (`pbr_style_showcase_studio.png`); reflections lack crisp GGX roughness mip progression. | **Round L1** |
| **3** | **Anime Character Shader Craft Gap (vs. Genshin / GFL2 / E.T.E)** — `MiyukiAAAAnimeFace.shader:149` hardcodes VRoid top-left face UV quadrant (`uv.x * 2, (uv.y - 0.5) * 2`); `AAAAnimeFace/Toon/Hair/Bangs` use a single `_ShadeColor` instead of a **Multi-Row Day/Sunset/Night Shadow Ramp LUT** + **4-channel ILM alpha row IDs**; all **4** `MToonOutline` passes (`AAAAnimeFace`, `AAAAnimeToon`, `AAAAnimeHair`, `MToonBangs`) lack `uv` / `_MainTex` sampling and output flat `_OutlineColor.rgb`; `MiyukiAAAAnimeToon.shader:157` calls `GetMainLight()` with no `shadowCoord` / `_SHADOWS_SOFT` pragmas, and `MiyukiMToonPolishUtility.cs:34` disables `receiveShadows` even on body/clothing meshes. | Uniform grey/navy wire-like outlines against white sleeves; single-hue shadow step across Day/Sunset/Night; no grounded architectural shadows on sleeves/uniform; non-VRoid `local-3d-studio` v7 VRMs misalign on Face SDF UV mapping. | **Round L2** |
| **4** | **Stage Vista Silhouette Craft & Value Hierarchy** — `modern_loft_pbr_studio.png` & `cafe_window_sunset_studio.png` show flat low-poly grey rectangles with dot grids (`Loft_Exterior_Skyline`, `Cafe_Exterior_Street`, `Balcony_Skyline`) behind windows; Cozy Study Desk bright cyan holo panels compete with Miyuki's face; interior bounce relies on static flat ambient instead of stage-calibrated directional SH bounce. *(Critic cut: Unity 6 APV was explicitly rejected because all 4 stages overlap `(0,0,0)` in the same scene causing cross-stage occluder leaks, and URP `SampleSH` does not read APV.)* | Background vistas look primitive compared to Cozy Study Desk's painterly skyline; Miyuki's face competes with bright background holo/window luminance. | **Round L3** |
| **5** | **Mobile Look-Dev Parity & Pixel 10 Pro XL Thermal Governor** — Android WebGL2 (`animePolish.js`, `pbrStyle.js`, `scripts/export_mobile_stages.py`) and `unity-miyuki-mobile` (UPM core shaders) lack the upgraded Ramp LUT, tinted outlines, and rebuilt mobile stage GLBs, and have no `PowerManager.OnThermalStatusChangedListener` FPS/DPR governor when **Gemini Nano** runs concurrently. | Visual gap between Desktop and Pixel 10 Pro XL; thermal ramp during long Vulkan/WebGL2 + Gemini Nano voice/chat sessions. | **Round L4** |

---

## 2. `/boost` Execution Protocol & Non-Negotiable Guardrails

Every round (`L1` -> `L2` -> `L3` -> `L4`) executes as a **bounded `/boost` milestone**:

```mermaid
flowchart LR
    A["1. DeepInvestigate\n(Parallel research subagents)"] --> B["2. Implement\n(Core + Parity Edits)"]
    B --> C["3. 5-Gate Checkpoint\n(Parity + Pytest + 5-Suite + Visual QA)"]
    C --> D["4. Fresh-Context Critic\n(Diff & Render Audit)"]
    D -->|"Pass"| E["5. Clean Git Commit\n& Advance"]
    D -->|"Fail / Drift"| B
```

### Protected Contracts (Verified After Every Round)
- **Single Unity Process Only:** Verify `@(Get-Process Unity -ErrorAction SilentlyContinue | Where-Object { $_.Path -notmatch "WindowsApps" }).Count -eq 0` before any Unity launch; never pass `-nographics` to PlayMode or screenshot captures; keep all logs/XMLs in `$env:TEMP`.
- **Android VRM Lock:** Never modify `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` (`SHA256: 2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`) or violate the 5-file `assets/models/` contract.
- **Studio URP Baseline Contract:** Preserve all 11 `Baseline*` constants in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs` (`BaselineTonemappingMode` through `BaselineRimIntensity`) unchanged.
- **UI & File-Size Guardrails:** Zero `DllImport` in `unity-miyuki-desktop/Assets/Scripts/UI/*.cs`; keep `ChatDrawerController.cs < 650` lines (currently 643), `MainScreenViewModel.kt < 1,550` lines (currently 1,456), and `CompanionSettings` at 24 fields.
- **Cozy Study Desk Shader Lock:** Every `MeshRenderer` under `CozyStudyDeskRoot` MUST stay on `JoyfulPascal/AnimeCelToon` (`Phase12CharacterAndStageTests.cs:137–146`, `DesktopDualStylePbrTests.cs:757–765`).
- **Option 1 Visible-Hands ASMR:** Preserve `Desk_HeadRest_ASMR_Loop`, hidden `HoloKeyboard`, locked resting-limb sway during live speech, and unobstructed subtitles.
- **Full-Suite Freshness Rule:** `scripts/verify_all.ps1` must pass cleanly **after** the final edit of every round before advancing or committing.

---

## 3. Four Bounded `/boost` Implementation Rounds

### Round L1 — HDR Color Grading, Linear-HDR OptiX Cycles GI & GGX HDRI / PBR Cloth Calibration
**Objective:** Fix every foundational lighting, HDRI, and linear-space math defect so both Anime Toon and Semi-Realistic PBR start from clean highlights, luminous whites, and unclipped architectural bounce.

#### Concrete File Changes
1. **True Linear-HDR OptiX Cycles GI Pipeline (`scripts/stage_art_utils.py`, `scripts/author_modern_loft.py`, `scripts/author_cafe_window.py`, `scripts/author_night_balcony.py`):**
   - In `scripts/stage_art_utils.py:726`, create `gi_img = bpy.data.images.new(..., width=gi_size, height=gi_size, alpha=False, float_buffer=True)` with `gi_img.colorspace_settings.name = "Linear Rec.709"` (fallback `"Linear"`).
   - Switch Cycles to GPU **`OPTIX`** (fallback `CUDA` -> `CPU`), enable `OPENIMAGEDENOISE`, and bump the 3 stage call sites (`author_modern_loft.py:242`, `author_cafe_window.py:223`, `author_night_balcony.py:218`) to **`gi_size=1024, samples=96`**.
   - Wire each stage's actual `_Albedo.png` into its Cycles Principled BSDF during baking (keeping `pass_filter={"DIRECT", "INDIRECT"}` without `COLOR` so indirect bounce carries real warm wood/brick/foliage chroma while remaining pure irradiance for shader multiplication).
   - Run soft HDR highlight rolloff (`rgb / (1.0 + rgb * 0.35)`) and edge-preserving 3×3 bilateral denoise strictly in **linear HDR space**, then apply exact **IEC 61966-2-1 linear-to-sRGB OETF** (`linear_to_srgb()`) before quantizing `rgb_u8` PNG.
   - Re-bake all 3 authored stages via `scripts/build_all_assets.py --only authored_stages` into Desktop & Studio `Assets/Art/Stages/`.
2. **GGX Specular-Convolved 512×512 HDRIs (`packages-shared/.../Runtime/Stages/AuthoredStageSceneBuilder.cs`):**
   - Upgrade `ConfigureHdriCubemapImporters()` from `maxTextureSize = 256` to **`maxTextureSize = 512`** and set **`imp.cubemapConvolution = TextureImporterCubemapConvolution.Specular`** (keeping `RenderSettings.customReflectionTexture == ActiveCubemap` 64×64 smooth fallback contract intact!).
   - Intentionally update BOTH **`DesktopDualStylePbrTests.cs:701`** AND **`StudioDualStylePbrTests.cs:164`** from `256` -> `512`, plus assert `TextureImporterCubemapConvolution.Specular` on all 5 `Assets/Resources/HDRI/*.exr` assets.
3. **URP 17.6 HDR Color Grading + Overlay Parity + PBR URP Lit Cloth Calibration:**
   - Switch both `unity-miyuki-desktop/Assets/Settings/PC_RPAsset.asset:79` and `unity-miyuki-studio/Assets/Settings/PC_RPAsset.asset:79` from `m_ColorGradingMode: 0` (LDR) to **`m_ColorGradingMode: 1` (HDR, 32-bit LUT)** (verified compatible with `m_AllowPostProcessAlphaOutput: 1` in URP 17.6 `UberPost.shader:8,248` and aligns Studio with `MiyukiOverlaySsaaDownsample.shader:111–118`'s existing HDR grading order!).
   - Recalibrate Desktop `MiyukiUrpSetup.cs:36–37` from extreme `colorContrast = 34.0f` / `colorSaturation = 13.0f` to HDR-calibrated **`colorContrast = 14.0f`, `colorSaturation = 9.0f`** (updating `DesktopDualStylePbrTests.cs:735` from `> 20f` to `InRange(10f, 18f)` and refreshing hunk `04a683b5899f7c3b` in `tools/parity/parity_allowlist.json` while keeping all 11 Studio `Baseline*` constants untouched!).
   - Add subtle per-`WorkPeriod` **`SplitToning`** in `MiyukiUrpSharedHelpers.cs` + `MiyukiEnvironmentDirector.cs`, AND **mirror the same `SplitToning` uniforms into `MiyukiOverlaySsaaRenderFeature.cs` + `MiyukiOverlaySsaaDownsample.shader`** so `Phase1314DancePlayModeTests.cs:500–585` (`<= 10%` luminance/saturation delta between Overlay and Opaque) stays rock-solid green!
   - Calibrate Miyuki's PBR clothing inside **`MiyukiPbrMaterialUtility.cs:406–500`** (where `dress_shirt`, `uniform`, and `skirt` use built-in **`Universal Render Pipeline/Lit`** — NOT `MiyukiPbrCommon.hlsl`!) with calibrated bright-cloth albedo/reflectance + `MiyukiIblProbeController` PBR exposure compensation so white blouses render clean sunlit pearl-white under ACES instead of muddy grey.

#### Round L1 `/boost` Checkpoint & Acceptance Metrics
- **Automated Tests:**
  - `tools/parity/check_parity.py` PASS (including updated `parity_allowlist.json` & Desktop/Studio GI/HDRI parity).
  - Add `tests/python/test_stage_gi_srgb_encoding.py` verifying linear-HDR `linear_to_srgb()` math + non-clipped `GI_Lightmap_{Day,Sunset,Night}.png` sRGB median in `0.50–0.82` (`> 98%` non-saturated pixels).
  - Update `DesktopDualStylePbrTests.cs:701,735` + `StudioDualStylePbrTests.cs:164` + add HDR grading & Overlay `SplitToning` parity assertions.
  - Full `scripts/verify_all.ps1` PASS cleanly after final edit.
- **Visual QA Gate (`read_file` on `1280×720+` PNGs):** Inspect `phase5_studio_hud_default.png`, `pbr_style_showcase_studio.png`, `modern_loft_pbr_studio.png`, `cafe_window_sunset_studio.png`, `desktop_overlay_preview.png`.
  - **Metric 1:** White blouse ROI mean sRGB luminance in `pbr_style_showcase_studio.png` rises from muddy grey (`~0.52`) to clean sunlit ivory (`0.72–0.88`) with highlight clipping `< 2%`.
  - **Metric 2:** Transparent Overlay matches Opaque within `< 5%` luminance & saturation (`Phase1314DancePlayModeTests` PASS).
- **Rollback Plan:** Clean single-round revert of `PC_RPAsset.asset`, `stage_art_utils.py`, `AuthoredStageSceneBuilder.cs`, `MiyukiPbrMaterialUtility.cs`, and re-baked `GI_Lightmap_*.png`.

---

### Round L2 — Genshin / GFL2 / E.T.E Character Shader Craft & `local-3d-studio` v7 Auto-Ingestion
**Objective:** Upgrade our anime character shader suite with Multi-Row Day/Sunset/Night Shadow Ramp LUTs, backward-compatible 4-channel ILM masks, material-tinted outlines on all 4 real outline passes, selective body/clothing soft shadows, and automatic `local-3d-studio` v7 VRM craft ingestion.

#### Concrete File Changes
1. **Multi-Row Day/Sunset/Night Shadow Ramp LUT (`tools/lookdev/generate_anime_ramp_lut.py`, `MiyukiCharacterCommon.hlsl`):**
   - Generate deterministic 256×32 **8-material × 3-time-of-day** `MiyukiAnimeRampLut.png` in `packages-shared/.../Resources/Textures/` (Skin coral SSS, Hair cool indigo/violet, White Fabric lavender-blue, Emerald Uniform deep teal, Gold/Metal crisp step, Sheer/Silk warm edge — repeated cleanly for Day, Sunset, Night rows blended smoothly by global `_MiyukiRampTimeBlend` driven from `MiyukiEnvironmentDirector.ApplyLookState()`).
   - Add `EvaluateMiyukiAnimeRamp(half shadowFactor, half materialRowId)` in `MiyukiCharacterCommon.hlsl`, integrated into `MiyukiAAAAnimeFace.shader`, `MiyukiAAAAnimeToon.shader`, `MiyukiAAAAnimeHair.shader`, and `MiyukiMToonBangs.shader` with `_UseRampLut` toggle (`1.0` when LUT bound, `0.0` legacy `_ShadeColor` fallback).
2. **Backward-Compatible 4-Channel SpecMask / ILM Contract (`MiyukiAAAAnimeToon.shader`, `tools/lookdev/generate_miyuki_ilm_masks.py`):**
   - **Preserve existing channel layout** across all 9 `SpecMasks/*_specmask.png` (`R = Metallic/Spec`, `G = Gloss`, `B = Crease AO / Permanent Shadow Lock`, **`A = Ramp Row ID`** where RGB-only textures default to `A = 1.0` -> material default row!).
   - Add an explicit `_SpecMaskLayout` shader property (`0 = Miyuki ZZZ RGBA`, `1 = Genshin/v7 ILM G=ShadowLock / B=Gloss`) so existing SpecMasks never break AND imported `local-3d-studio` v7 ILM textures work natively without re-swizzling!
   - Keep `scripts/build_all_assets.py:100–129` and `tools/parity/check_parity.py:189–199` Desktop/Studio SHA-256 SpecMask parity green.
3. **Material-Tinted Variable-Width Outlines Across All 4 Real `MToonOutline` Passes:**
   - Update all **4** actual `MToonOutline` passes (`MiyukiAAAAnimeFace.shader:272–306`, `MiyukiAAAAnimeToon.shader:271–294`, `MiyukiAAAAnimeHair.shader:332–360`, `MiyukiMToonBangs.shader:384–412`; `MiyukiAAAAnimeSheer.shader` intentionally has no outline pass):
     - Add `float2 uv : TEXCOORD0` to `Attributes`/`Varyings`, declare `TEXTURE2D(_MainTex)` + `SAMPLER(sampler_MainTex)`, and add `_OutlineAlbedoTint` + `_OutlineTintPower` to `CBUFFER_START(UnityPerMaterial)` **byte-for-byte identically in BOTH `UniversalForward` and `MToonOutline`** (preserving 100% SRP Batcher compatibility!).
     - Evaluate `lerp(_OutlineColor.rgb, pow(max(baseAlbedo, 0.004h), _OutlineTintPower) * _OutlineColor.rgb, _OutlineAlbedoTint)` in `fragOutline`, preserving `COLOR_0.a` variable anatomical width weights.
4. **Selective Body/Clothing Soft Shadow Receiving & Configurable Face SDF UV Mapping:**
   - In `MiyukiAAAAnimeToon.shader`, add `#pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH`, compute `float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);`, call `GetMainLight(shadowCoord)`, and softly blend received shadows (`lerp(0.68h, 1.0h, mainLight.shadowAttenuation)`) into the Ramp LUT coordinate (modulated by `B` crease lock) so window frames & props cast crisp grounded anime shadows onto uniform sleeves without harsh acne.
   - In `MiyukiMToonPolishUtility.cs:34`: keep `rend.receiveShadows = false` whenever **any** material on the renderer is Face, Eye, Mouth, Brow, Bangs, or Hair (which keeps synthetic single-renderer `MiyukiCoreSubsystemsTests.cs:65,71` green AND eliminates face/hair shadow acne!), while setting `rend.receiveShadows = true` on dedicated Body/Clothing renderers (`Uniform`, `DressShirt`, `CozyKnit`, `CrystalIdol`). Update `DesktopDualStylePbrTests.cs:296–300` intentionally to verify clothing `receiveShadows == true` while Face/Hair/Bangs stay `false`.
   - Add `_FaceUvScaleOffset` (`float4(2.0, 2.0, 0.0, -1.0)` default for VRoid top-left quadrant; `float4(1.0, 1.0, 0.0, 0.0)` for standard full-UV `local-3d-studio` v7 VRMs) to `MiyukiAAAAnimeFace.shader:149`, auto-detected from Face mesh UV bounds in `MiyukiMToonPolishUtility.cs`.
   - Fix the minor stray blue hair/ribbon tip clipping near Miyuki's crossed wrist observed in `phase6_story_asmr_closeup.png` via ASMR SpringBone collider/pose clamp check (strictly preserving all Option 1 ASMR invariants!).
5. **Seamless `local-3d-studio` v7 VRM Auto-Ingestion (`MiyukiOutlineNormalUtility.cs`, `MiyukiMToonPolishUtility.cs`, `unity-miyuki-desktop/Assets/Scripts/UI/Controllers/ImportCalibrationController.cs`):**
   - Detect pre-authored smooth normals (`COLOR_0.rgb` non-uniform tangent vectors) + `COLOR_0.a` weights on imported v7 VRMs so `MiyukiOutlineNormalUtility` preserves authored normals/weights instead of recomputing.
   - Auto-detect v7 embedded Face SDF / ILM textures (selecting `_SpecMaskLayout = 1` + `_FaceUvScaleOffset = (1,1,0,0)`) and display `"v7 Craft: SDF + ILM + COLOR_0"` alongside `ARKit52` count in `ImportCalibrationController.cs`.

#### Round L2 `/boost` Checkpoint & Acceptance Metrics
- **Automated Tests:**
  - Add Desktop & Studio EditMode tests verifying: (a) Ramp LUT loads and switches Day/Sunset/Night rows, (b) `_FaceUvScaleOffset` auto-detects VRoid vs full-UV v7 mesh, (c) SRP Batcher `UnityPerMaterial` CBUFFER parity between `UniversalForward` and `MToonOutline` on all 4 outline shaders, (d) `_SpecMaskMap` `R=Metal/G=Gloss/B=AO` backward compatibility, (e) selective body/clothing `receiveShadows` + `MiyukiCoreSubsystemsTests.cs:71` green.
  - Run `unity-miyuki-mobile` shader compilation gate (`MobileSceneBuilder.BuildAndConfigureMobileProject` EXIT 0, 14/14 core shaders clean).
  - Full `scripts/verify_all.ps1` PASS cleanly after final edit.
- **Visual QA Gate (`read_file` on `1280×720+` PNGs):** Inspect `phase5_studio_hud_default.png`, `phase5_environment_sunset_sakura.png`, `phase6_story_asmr_closeup.png`, `photo_mode_f18_bokeh_portrait.png`, plus a Day/Sunset/Night Ramp LUT comparison render.
  - **Metric 1:** White sleeve & collar outlines harmonize softly with fabric hue (zero harsh dark grey/navy wire borders); hair & emerald jacket maintain crisp tinted linework.
  - **Metric 2:** Distinct peach-coral Day terminator, golden-rose Sunset shift, and cool indigo Night ramp with zero shadow acne on Miyuki's face.
  - **Metric 3:** Clean ASMR wrist silhouette with zero ribbon clipping, hidden `HoloKeyboard`, unobstructed subtitles.

---

### Round L3 — High-Craft Layered Stage Vistas, Focal Value Hierarchy & Directional Bounce SH
**Objective:** Replace primitive exterior skyline boxes across all 3 authored stages, elevate Cozy Study Desk figure-ground value hierarchy, and drive rich spatially cohesive bounce color via `1024px` linear-HDR Cycles GI + per-stage directional SH bounce (cleanly avoiding the overlapping-stage APV trap).

#### Concrete File Changes
1. **Replace Dot-Grid Exterior Boxes With Painterly 3-Depth Anime City Vistas (`scripts/stage_art_utils.py`, `scripts/author_modern_loft.py`, `scripts/author_cafe_window.py`, `scripts/author_night_balcony.py`):**
   - Upgrade **`Loft_Exterior_Skyline`**, **`Cafe_Exterior_Street`**, and **`Balcony_Skyline`** from flat grey rectangular boxes with dot grids to **3-depth layered vistas**:
     - Foreground architectural silhouettes (balcony ledges, neighboring gables/rooftop AC units, foliage/lamp silhouettes).
     - Midground high-res **Day / Sunset / Night painted anime city panorama** with warm glowing interior windows, graded atmospheric perspective haze, and distant bokeh towers.
     - Soft exterior bloom-coupled window veil & beveled architectural hero trim (mullions, recessed warm cove strips, sheer curtain folds, beveled cafe/loft tableware) keeping every exported GLB strictly **`< 4 MB`** with exact Desktop/Studio parity (`scripts/build_all_assets.py --only authored_stages`).
2. **Cozy Study Desk Value-Hierarchy & Focal Lighting Direction (`scripts/author_cozy_study_desk.py`, `MiyukiEnvironmentDirector.cs`):**
   - Preserve **`CozyStudyDeskRoot` 100% on `JoyfulPascal/AnimeCelToon`** (`Phase12CharacterAndStageTests.cs:137–146`, `DesktopDualStylePbrTests.cs:757–765`).
   - Rebalance figure-ground luminance hierarchy so Miyuki's face & eyes are the undisputed focal anchor:
     - Attenuate competing cyan holographic monitor peak emission by ~22% and add edge falloff so HUD & face read cleanly.
     - Add subtle warm practical desk-lamp bounce grazing her hands, teacup, and cheek in Night/Sunset without muddying cel shadows.
     - Soften bright window muntin halo behind her silhouette.
3. **Per-Stage Tri-Band Directional Bounce SH (`MiyukiEnvironmentDirector.ApplyLookState()`):**
   - Instead of Unity 6 APV (cut by Critic due to co-located stage `(0,0,0)` occluder leaks & `SampleSH` incompatibility), upgrade `MiyukiEnvironmentDirector.ApplyLookState()` to drive calibrated **per-stage × per-`WorkPeriod` tri-band directional SH bounce** (sky top, window horizon, warm floor bounce + character rim tint) paired with the `1024px` linear-HDR Cycles OptiX GI lightmaps — giving instant, zero-leak, zero-bloat stage transitions across Desktop, Studio, Overlay, and Mobile!

#### Round L3 `/boost` Checkpoint & Acceptance Metrics
- **Automated Tests:**
  - Verify `CozyStudyDeskRoot` remains 100% `JoyfulPascal/AnimeCelToon`.
  - Verify Desktop/Studio SHA-256 parity on all rebuilt authored stage GLBs (`< 4 MB` each) and `Assets/Art/Stages/*` textures (`tools/parity/check_parity.py` PASS).
  - Add EditMode/PlayMode test verifying `MiyukiEnvironmentDirector.ApplyLookState()` produces distinct, finite tri-band bounce palettes across all 4 stages × 4 work periods.
  - Full `scripts/verify_all.ps1` PASS cleanly after final edit.
- **Visual QA Gate (`read_file` on `1280×720+` PNGs):** Inspect `phase5_studio_hud_default.png`, `modern_loft_pbr_studio.png`, `cafe_window_sunset_studio.png`, `round4/gpu_weather_sakura_night_balcony.png`, `round4/photo_mode_f18_bokeh_portrait.png`.
  - **Metric 1 (Focal Separation):** Miyuki's lit face ROI mean luminance exceeds surrounding Cozy Desk background holo/window ROI by `>= +12%` in Night/Sunset.
  - **Metric 2 (Vista Craft):** Zero flat grey dot-grid skyline boxes remain in `modern_loft_pbr_studio.png`, `cafe_window_sunset_studio.png`, or `gpu_weather_sakura_night_balcony.png`; clear foreground/character/background depth separation.

---

### Round L4 — Mobile Look-Dev Parity & Pixel 10 Pro XL Adaptive Thermal Governor
**Objective:** Bring Round L1–L3 visual craft cleanly to both Android viewports (Lean WebGL2 Three.js + Opt-In Unity 6 Vulkan UaaL) while protecting sustained Pixel 10 Pro XL performance alongside **Gemini Nano**.

#### Concrete File Changes
1. **Lean WebGL2 Three.js Parity (`android-companion-app/app/src/main/assets/viewer/src/` + `scripts/export_mobile_stages.py`):**
   - `animePolish.js`: Use `@pixiv/three-vrm`'s **native MToon outline tinting** (`outlineLightingMixFactor = 0.85` + calibrated warm/cool `outlineColorFactor`, zero fragile fragment-shader regex patch!) and synchronize Day/Sunset/Night shadow shade tinting with `setWorkPeriod()`.
   - `pbrStyle.js`: Port Round L1 bright-cloth ACES exposure calibration while strictly preserving the pinned `renderer.toneMappingExposure = 1.05` literal (`MiyukiBridgeContractAndSanitizationTest.kt:433`).
   - Run **`scripts/export_mobile_stages.py`** after Round L3 to rebuild Draco+KTX2 mobile stage GLBs (`assets/stages/{modern_loft,cafe_window,night_balcony}.glb`, each verified `< 3 MiB` by `Round5AndroidVisualLeapTest.kt:84`) with the upgraded painterly vistas and linear-HDR Cycles GI!
2. **Unity 6 Mobile Vulkan UaaL Shader & Core Parity (`unity-miyuki-mobile/`):**
   - `unity-miyuki-mobile` inherits upgraded `com.joyfulpascal.miyuki.core` shaders (Ramp LUT, tinted outlines, ILM, HDR skin/cloth calibration) automatically via local UPM (`unity-miyuki-mobile/Packages/manifest.json`); re-run `MobileSceneBuilder.BuildAndConfigureMobileProject()` + `scripts/export_android_unity_library.ps1` (with our upgraded AGP 9.0.1 patcher) to verify clean ARM64 Vulkan export. *(Note: `unity-miyuki-mobile` renders the lightweight `StudioBackdropQuad` without heavy 3D stage GLBs, keeping RAM lean beside Gemini Nano.)*
3. **Pixel 10 Pro XL Adaptive 30/60 FPS Thermal Governor (`ThermalPerformanceMonitor.kt`, `VrmViewportController.kt`, `MiyukiViewportBackend.kt`, `UnityViewportBackend.kt`, `MiyukiMobileBridge.cs`, `MiyukiMobileBootstrap.cs`, `viewer/src/{scene.js, animationLoop.js, bridge.js}`):**
   - Create a dedicated **`ThermalPerformanceMonitor.kt`** listening to Android `PowerManager.addThermalStatusListener` (API 29+) + `GeminiNanoEngine` active-inference flag with cooldown hysteresis (minimum 8s hold before stepping back up):
     - **`nominal` (`NONE` / `LIGHT`, idle):** `60 FPS`, `thermalDprScale = 1.0`, `postFxEnabled = true`.
     - **`moderate` (`MODERATE` or active Gemini Nano streaming):** `45 FPS` (or `30 FPS` when streaming + moderate), `thermalDprScale = 0.85`, `postFxEnabled = true` (softened).
     - **`severe` (`SEVERE` / `CRITICAL`):** `30 FPS`, `thermalDprScale = 0.65`, `postFxEnabled = false` (reuses `postfx.js:402–407`'s existing clean bypass!).
   - Wire `setPerformanceTier(tier)` end-to-end across **all 4 backend contract sites** (`WebViewViewportBackend`, `UnityViewportBackend`, `RecordingUnityFakeBackend` in `MiyukiViewportBackendAndGradleOptInTest.kt`, and `UnityCommandEnvelopeBuilder` + `MiyukiMobileBridge.DispatchCommand` -> `MiyukiMobileBootstrap.SetPerformanceTier`), plus `viewer/src/bridge.js`, `viewer/src/scene.js` (preserving literal `Math.min(window.devicePixelRatio || 1, 2.0) * thermalDprScale` for `Round5AndroidVisualLeapTest.kt:136`), and `viewer/src/animationLoop.js:699–713` (frame-delta FPS cap).
   - Keep **`MainScreenViewModel.kt < 1,550` lines** (~8 lines of wiring only!) and keep **`CompanionSettings` untouched at 24 fields** (live thermal tier is ephemeral runtime UI state, not persisted settings).
   - Update `EXPECTED_BRIDGE_METHODS` & `bridge_method_count` from `39` -> **`40`** in `tests/python/test_android_viewer_js_modules.py:31–71,480` AND `MiyukiBridgeContractAndSanitizationTest.kt`.

#### Round L4 `/boost` Checkpoint & Acceptance Metrics
- **Automated Tests:**
  - Add `ThermalPerformanceMonitorTest.kt` verifying all `PowerManager` thermal transitions, Gemini Nano concurrent throttling, cooldown hysteresis, and dispatch to both WebView & Unity backends.
  - Update `test_android_viewer_js_modules.py` (40 methods + `setPerformanceTier` JS unit checks) & verify rebuilt mobile stage GLBs `< 3 MiB` (`Round5AndroidVisualLeapTest.kt:84`).
  - Run full `scripts/verify_all.ps1` PASS (including uncached Android `testDebugUnitTest lintDebug` + locked `shiba_miyuki.vrm` SHA-256).
  - Run `scripts/export_android_unity_library.ps1` + Android Gradle `-PmiyukiEnableUnity=true testDebugUnitTest assembleDebug` PASS + Lean WebGL2 `assembleDebug` PASS.
- **Final Release & Visual QA Gate:**
  - Inspect final Desktop + Studio + Mobile showcase renders via `read_file`.
  - Rebuild standalone Desktop `MiyukiCompanion.exe` + both Android APKs (Lean WebGL2 & Unity 6 Vulkan) once Round L4 passes all gates.

---

## 4. Round Dependency & Contract Matrix

| Round | Primary Focus | Test & Parity Contracts Updated Intentionally | Gate Before Next Round |
|---|---|---|---|
| **Round L1** | Linear-HDR OptiX Cycles GI (`float_buffer=True`), HDR Grading, 512px GGX HDRIs, URP Lit PBR Cloth, Overlay `SplitToning` parity | `DesktopDualStylePbrTests.cs:701,735`, `StudioDualStylePbrTests.cs:164`, `parity_allowlist.json` (`04a683b5899f7c3b`), new `test_stage_gi_srgb_encoding.py` | Full `verify_all.ps1` + A/B `read_file` PNG luminance audit |
| **Round L2** | Multi-Row Ramp LUT, backward-compatible RGBA SpecMask/ILM, tinted outlines (4 passes), selective body shadows, v7 VRM Auto-Ingest | `DesktopDualStylePbrTests.cs:296–300` (keeping `MiyukiCoreSubsystemsTests.cs:71` green), CBUFFER parity tests, `MobileSceneBuilder` EXIT 0 | Full `verify_all.ps1` + A/B `read_file` PNG outline/ramp/ASMR audit |
| **Round L3** | Painterly 3-depth Stage Vistas (`Loft_Exterior_Skyline`, `Cafe_Exterior_Street`, `Balcony_Skyline`), Cozy Desk value hierarchy (`AnimeCelToon` locked), directional bounce SH | `CozyStudyDeskRoot` shader lock (`Phase12CharacterAndStageTests.cs:137`), GLB `< 4 MB` parity, `ApplyLookState()` bounce test | Full `verify_all.ps1` + A/B `read_file` PNG vista & focal-separation audit |
| **Round L4** | Three.js native tinted outlines + `export_mobile_stages.py` rebuild + Unity 6 Mobile UPM shader export + `ThermalPerformanceMonitor.kt` (30/45/60 FPS) | 40-method bridge (`test_android_viewer_js_modules.py`, `MiyukiBridgeContractAndSanitizationTest.kt`), 4 `MiyukiViewportBackend` impls, pinned JS literals (`1.05`, `Math.min(..., 2.0)`), `MainScreenViewModel < 1,550`, `CompanionSettings` 24 fields, locked `shiba_miyuki.vrm` | Full `verify_all.ps1` + `-PmiyukiEnableUnity=true` Gradle build/tests + APK & `.exe` sanity check |

---

## 5. Approved Execution Decisions (2026-12-20)

1. **Plan Persistence:** Saved to `docs/AAA_LOOKDEV_UPGRADE_PLAN.md`.
2. **Execution Cadence:** Execute **Round L1 first**, then pause cleanly for visual A/B inspection before advancing to Round L2.
3. **Standalone `.exe` & APK Rebuild Timing:** Wait until **Round L4 completes** to rebuild `MiyukiCompanion.exe` and both Android APKs.
