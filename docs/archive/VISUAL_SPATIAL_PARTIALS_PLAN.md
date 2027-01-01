# Visual & Spatial Partials Completion Plan (`#8 U3` → `#25 U4` → `#35 F6`)

**Program Goal:** Complete all **3 Visual & Spatial `[PARTIAL]` features** from [ROADMAP_2027_2030.md](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/docs/ROADMAP_2027_2030.md) sequentially in **3 bounded `/boost` milestone rounds** (each split into a 2-phase checkpoint pair `R#-A` + `R#-B` with an independent read-only Adversarial Critic, full 5-suite verification, and `1280×720+` Visual QA inspection before commit/push).

Finishing this program advances the live roadmap from **12 Shipped / 6 Partial** to **15 Shipped / 3 Partial** (`#11 U16`, `#40 U7`, `#42 C14`), while staying **100% within existing 2026 hardware** (RTX 4070 Ti 12 GB, 8 GB laptop, 6 GB `F8` longevity tier, and Pixel 10 Pro XL).

---

## 1. Dependency Order & Execution Flow

```mermaid
flowchart LR
    R1["Round 1 — #8 (U3)<br/>.spz SH1-3 + KHR_gaussian_splatting<br/>48B SH3 GPU + Depth Occlusion"]
    R2["Round 2 — #25 (U4)<br/>Runtime Face SDF Baker<br/>ARKit-52 Micro-Creases + Shader Lab"]
    R3["Round 3 — #35 (F6)<br/>L2 SH3 Probe Grid + Half-Res SSGI-Lite<br/>3-Band Cel Quantizer + F8/U14 Coupling"]
    REL["Final Release Gate<br/>Update ROADMAP_2027_2030.md<br/>Rebuild EXE + WebGL2/Vulkan APKs"]

    R1 -->|"Provides SH3 splat radiance + depth-occluded rooms"| R3
    R2 -->|"Provides Look-Dev Lab UI surface + face normal/micro-detail pipeline"| R3
    R1 --> R2
    R3 --> REL
```

| Round | Roadmap Feature | Current State | Remaining Scope | Target VRAM / Mobile Budget |
| :---: | :--- | :---: | :--- | :--- |
| **Round 1** | **`#8 (U3)`** Compressed `.spz` & `KHR_gaussian_splatting` GPU-Compute Splat Engine | ~65% *(boosted by `U18`)* | `.spz` SH1–3 decode, pure-managed `KHR_gaussian_splatting` `.glb`/`.gltf` loader, 48 B/splat packed SH3 GPU buffer, `_CameraDepthTexture` ellipsoid foreground occlusion, Android SH3 + depth occlusion + V8 tests | Desktop: `<= 198 MB` (1.5M, 12 GB) / `<= 79 MB` (600K, 8 GB) / `<= 33 MB` (250K, 6 GB); Android: `~22.4 MB` (`<= 220 MB` cap) |
| **Round 2** | **`#25 (U4)`** Auto SDF Face-Shadow Baker, Expression Micro-Crease Maps & Live Dual-Style Shader Lab | ~60% | Pure-managed runtime Face SDF baker for arbitrary imported VRMs (cached in `%LOCALAPPDATA%`), ARKit-52 brow-furrow/dimple/blush/tear-line shader drivers, non-destructive AnimeToon↔PBR Shader Lab across Desktop & Android | Desktop: `+5 MB` runtime (`< 2 s` import bake); Android: `+3 MB` runtime |
| **Round 3** | **`#35 (F6)`** Hybrid SH3 Probe-Grid & Screen-Space Cel/PBR Relighting ("Lumen Mirror Light") | ~30% | Dynamic L2 SH3 probe grid (sampling `StageDirectionalBounceSh`, lights, U3 `.spz` SH3 splats, clamped `<=±18%` external tint), URP 17 RenderGraph half-res compute `MiyukiSsgiLite.compute`, PBR bounce + analytical 3-band Anime cel quantizer (facial normal clamp), F8/U14 tier coupling, Android `THREE.LightProbe` + cel modulator | Desktop: `~32–90 MB` (8 GB) / `~64–180 MB` (12 GB, `< 1.0 ms` SSGI-Lite) / `0 MB` (`EcoOff`); Android: `< 20 MB` (`<= 35 MB` cap) |

---

## 2. Hard Workspace Contracts & Protected Guardrails (Verified Against Live Codebase)

Every round MUST pass all 14 invariant locks below (enforced by `DesktopArchitectureHardeningTests.cs`, `StudioArchitectureHardeningTests.cs`, `tools/parity/check_parity.py`, `tests/python/test_schema_contract.py`, `tests/python/test_android_viewer_js_modules.py`, and Android JVM tests):

| # | Protected Contract | Exact Baseline / Limit | How This Plan Preserves It |
| :---: | :--- | :--- | :--- |
| **1** | **Desktop / Studio Core Parity** | `check_parity.py` exit `0`; zero core files duplicated in `Assets/` | Place ALL new shared C#, `.shader`, `.hlsl`, and `.compute` files inside `packages-shared/com.joyfulpascal.miyuki.core/` (`Runtime/`, `Shaders/`, `Runtime/Resources/Shaders/`). Keep `MiyukiUnityBridge.cs`, `MiyukiUrpSetup.cs`, `DesktopScenePopulator.cs`/`MiyukiScenePopulator.cs` synced. |
| **2** | **Studio 11 `Baseline*` Constants** | `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs:30-40` | Zero edits to any of the 11 `public const Baseline*` fields. When `useCalibratedStudioLook = false`, baseline URP and lighting remain bit-exact. |
| **3** | **Android Locked VRM & Model Count** | `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` (`SHA256: 2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`), strictly `5` files in `assets/models/` | All U4 SDF maps, micro-creases, and Shader Lab overrides are strictly runtime / cached under app-private storage. Never touch bundled `.vrm`. |
| **4** | **Desktop Module & Controller Counts** | `DesktopCompanionApp.Modules.Count == 15` (`CompanionUi` last); `DesktopCompanionUi._controllers.Count == 15` | Register new Desktop services (`LookDevShaderLabService`, `LumenMirrorRuntimeService`) via `Context.RegisterService<T>()`. Mount new UI sections as collaborator classes inside existing controllers (`EnvironmentAndDeskSlotsController` `385/650`, `SettingsDrawerController` `547/650`, `ImportCalibrationController` `279/650`). |
| **5** | **Desktop Script & Win32 P/Invoke Boundaries** | `Assets/Scripts/*.cs == 1`; `Assets/Scripts/Avatar/*.cs == 2`; `win32DllImportFiles == 8`; `allowUnsafeCode: false` | Zero new `DllImport` across all 3 rounds (100% pure managed C# + HLSL/Compute). Acyclic `.asmdef` layering untouched. |
| **6** | **Desktop UI Line Caps & Hygiene** | All `UI/**/*.cs < 700` (except `DesktopUiTheme.cs`); `UI/Controllers/*.cs` & `DesktopCompanionUi.cs < 650`; zero `DllImport`/`async void`/`catch {` | `DesktopCompanionUi.cs` (`644/650`) remains **untouched**. `DesktopUiView.cs` (`682/700`) adds at most **1 field** (`VisualLabUiView`, `683/700`). All new UI builders/sections live in focused files `< 400` lines. |
| **7** | **Zero `Find*` in Shared Core Loops** | `SharedCoreRuntime_ZeroSceneFindCallsInsideUpdateOrLateUpdate` | Zero `FindAnyObjectByType`, `FindObjectsByType`, or `GameObject.Find` inside any `Update()` / `LateUpdate()` in `packages-shared/`. Cache references on `Awake`/`BindContext`/`OnEnable`. |
| **8** | **Multi-Avatar Global Write Guard** | `MiyukiAvatarContext.CanWriteGlobals(_context)` | Secondary avatars (`IsPrimaryAvatar == false`) NEVER call `Shader.SetGlobal*`, `RenderSettings.*`, or mutate RenderFeature state. |
| **9** | **Schema Field Count Locks** | `CompanionSettings == 24`, `DesktopSettings == 82`, `LanSyncEnvelope == 8`, `BodyProportions == 4`, `AvatarCalibrationEntry == 5` | Persist U4 Look-Dev Lab profile & F6 Lumen Mirror tier in a dedicated sidecar JSON (`lookdev_and_lighting_lab.json` / `LookDevLabStoreManager.kt` SharedPreferences) — **zero mutation** to locked DTO field counts! |
| **10** | **Android `bridge.js` & ViewModel Locks** | `window.CompanionBridge` strictly `61` methods (`test_android_viewer_js_modules.py:505,2996` & `WebcamMocapU5Test.kt:109`); `MainScreenViewModel.kt < 1,350` (currently `1,304`); `index.html < 120` (`28`); `3×3` Studio tabs (`0..8`) | Keep `window.CompanionBridge` at **exact 61 methods**! Expose U4/F6 WebView commands cleanly on a dedicated sibling namespace **`window.MiyukiVisualLabBridge`** (sanitized by `MiyukiBridgeScriptBuilder` + default-body methods on `MiyukiViewportBackend.kt`). Delegate Android U4/F6 VM state to `LookDevShaderLabDelegate.kt` (adds `<= 8` lines to `MainScreenViewModel.kt`, staying `<= 1,312 < 1,350`). Mount UI inside existing **Tab 0 (`StudioAvatarTab.kt`)**. |
| **11** | **Gaussian Splat Queue & CozyDesk Locks** | `Miyuki/GaussianSplat` `renderQueue == 2950 < 2990` (`MiyukiContactShadow`); `CozyStudyDeskRoot` stays `JoyfulPascal/AnimeCelToon`; `SplatGpuData == 64 B`, `SplatShL1Packed == 20 B` | Keep `Queue = "Transparent-50"` (`2950`), keep `SplatGpuData` (`64 B`) and `SplatShL1Packed` (`20 B`) intact alongside new `SplatShL3Packed` (`48 B`). |
| **12** | **Option 1 Visible-Hands ASMR** | `Desk_HeadRest_ASMR_Loop`, `HoloKeyboard` hidden, speech sway locked, unobstructed subtitles | Verified by PlayMode + high-res inspection of `renders/phase6_story_asmr_closeup.png` at every round gate. |
| **13** | **Execution & Visual QA Discipline** | Single Unity process (`Get-Process Unity == 0`), **NO `-nographics`** for PlayMode/captures/builds, logs/XMLs in `$env:TEMP`, `0` root `unity_*.log`, `ComfyUI\.venv` untouched | Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin` after every round's final edit and visually inspect all regenerated `1280×720+` PNG renders via `read_file`. |
| **14** | **Clean Security Boundaries** | `PathSecurityHelper` UNC/reparse guards, zero external URIs in `.glb`/`.gltf`, anti-zip-bomb `.spz` caps, `cleartextTrafficPermitted="false"`, zero pixel persistence | Enforce strict parser/bounds/overflow validation across C#, Kotlin, and JS and verify with an independent read-only `/boost` Adversarial Critic in every round. |

---

## 3. Round 1 — `#8 (U3)`: Compressed `.spz` & `KHR_gaussian_splatting` GPU-Compute Splat Engine (SH3 & Depth Occlusion)

### Architectural Design

1. **Cross-Language Golden Vectors (`tests/golden/u3_gsplat_sh3_spz_glb_vectors.json`):**
   - Author deterministic reference fixtures verified identically in **Python**, **Unity Desktop EditMode**, **Unity Studio EditMode**, **Android Kotlin JVM**, and **Headless Chromium WebGL2/V8**:
     - `.spz` v2 + v3 (descending smallest-three quaternion) with **SH degree 0, 1, 2, and 3** (`shDegree = 3`, 15 RGB coeffs/splat) + `flags` antialias bit (`0x01`).
     - Minimal binary `KHR_gaussian_splatting` **`.glb`** (glTF 2.0 primitive with `POSITION`, `KHR_gaussian_splatting:SCALE`, `KHR_gaussian_splatting:ROTATION`, `KHR_gaussian_splatting:OPACITY`, `KHR_gaussian_splatting:SH_DEGREE_{0..3}_COEF_{n}`) AND a `KHR_gaussian_splatting_compression_spz_2` embedded-SPZ `.glb`.
     - Malformed security fixtures: `.glb` with external buffer `uri`, out-of-bounds `bufferView`, integer overflow accessor count, NaN/Inf coords, and `> 64 MiB` SPZ gzip bomb.
     - Exact reference RGB outputs for **SH degree 1, 2, and 3** at 4 canonical unit view directions (`+Z`, `+X`, `normalize(1,1,1)`, `normalize(-1,0.5,-0.5)`) + exact `SplatShL3Packed` round-trip tolerance (`<= 0.015`).

2. **Shared Core Parser & Packed SH3 Layout (`packages-shared/com.joyfulpascal.miyuki.core/Runtime/Stages/GaussianSplatParser.cs`):**
   - Preserve `SplatGpuData` (`64 B`) and `SplatShL1Packed` (`20 B`) untouched for backward compatibility.
   - Add **`SplatShL3Packed`** (`48 bytes`, `12 × uint32`, `[StructLayout(LayoutKind.Sequential)]`):
     - Packs all **15 RGB SH coefficients** (`3 L1 + 5 L2 + 7 L3 = 45` signed `sbyte` values quantized against per-band peak scale `[scaleL1_u8, scaleL2_u8, scaleL3_u8]` → `45 + 3 = 48 bytes` exact!).
     - Dynamic range: each band scale encodes `0..MaxShBandCoeff` (`2.5f`), preserving sub-`0.005` subtle view-dependent specular highlights at only **48 B/splat** (`250K = 12 MB`, `600K = 28.8 MB`, `1.5M = 72 MB`).
   - Extend `GaussianSplatAsset` with: `int ShDegree` (`0..3`), `bool Antialiased`, `SplatShL3Packed[] ShL3`, `bool HasShL3`, and optional `SplatForegroundOccluderBox[] ForegroundOccluders` (parsed from non-splat opaque meshes/bounds in hybrid `.glb` scenes when present).
   - **Upgrade `.spz` parser (`TryParseSpzBytes`):**
     - Decode header byte 14 `flags` (`antialias = (flags & 0x01) != 0`).
     - Decode SH bytes for `shDegree = 1` (9 B/pt), `2` (24 B/pt), `3` (45 B/pt) via canonical SPZ uint8 dequantization `(b - 128) / 128f` into both `SplatShL1Packed[]` (compat) and `SplatShL3Packed[]`!
     - Keep `TryValidateSpzBytes` default cap at `250_000` (preserving `u18_lan_mesh_binary_vectors.json` & LAN/mobile safety) while adding an explicit `maxSplatCount` overload for Desktop local loads (`1_500_000` on 12 GB / `600_000` on 8 GB / `250_000` on 6 GB, driven by `VramProfileCatalog`).
   - **Upgrade `.ply` parser (`TryParsePlyBytes`):**
     - Decode full `f_rest_0..44` (channel-major L1=9, L2=24, L3=45 layouts) into `SplatShL3Packed[]` while keeping `SplatShL1Packed[]` populated for L1+ assets.
   - **Add pure-managed `KHR_gaussian_splatting` `.glb` / `.gltf` parser (`GaussianSplatGltfParser.cs` in `packages-shared/.../Runtime/Stages/`):**
     - Pure managed C# (`allowUnsafeCode: false`), strict `<= 64 MiB` file size, zero external `uri` resolution (rejects any non-embedded URI / `data:` traversal / `..`), strict GLB v2 header + JSON + BIN chunk bounds validation, overflow-safe accessor byte-range checks.
     - Supports BOTH raw `KHR_gaussian_splatting` primitive attributes (`SH_DEGREE_0..3_COEF_*`, `SCALE`, `ROTATION`, `OPACITY`, `POSITION`, including both quaternion `[x,y,z,w]` and log-scale/linear-opacity conventions per Khronos spec) AND `KHR_gaussian_splatting_compression_spz_2` embedded SPZ `bufferView` delegation straight into `TryParseSpzBytes`!
     - Dispatched automatically by `GaussianSplatParser.TryLoadFromFile` for `.glb` / `.gltf` (and allowlisted with mandatory `KHR_gaussian_splatting` validation in `CreatorModPackService.cs`, `LanMeshProtocol.cs`, `LanContinuousMeshSyncService.cs`, and Desktop file picker in `EnvironmentAndDeskSlotsController.cs` + `StudioRelease30DBuilder.cs`).

3. **GPU SH3 Evaluation & Foreground Mesh Depth Occlusion (`GaussianSplatRenderer.cs` + `MiyukiGaussianSplat.shader`):**
   - Upload `_shL3Buffer` (`48 B/splat`, or 1-element dummy when `ShDegree == 0`), `_ShDegree`, `_SplatWorldToLocal`, `_DepthOcclusionEnabled`, and `_DepthOcclusionSoftness` (`0.08f` default).
   - **SH3 Vertex Evaluation (`MiyukiGaussianSplat.shader`):**
     - Transform view direction into splat local space (`normalize(mul((float3x3)_SplatWorldToLocal, centerWS - _WorldSpaceCameraPos))`).
     - Unpack `SplatShL3Packed` (`12 × uint32`) and evaluate exact real spherical harmonics basis:
       - Degree `>= 1`: 3 basis functions (`C1 = 0.48860251`)
       - Degree `>= 2`: 5 basis functions (`C2_0..C2_4`: `1.09254843`, `-1.09254843`, `0.31539156`, `-1.09254843`, `0.54627422`)
       - Degree `>= 3`: 7 basis functions (`C3_0..C3_6`: `-0.59004359`, `2.89061144`, `-0.45704580`, `0.37317633`, `-0.45704580`, `1.44530572`, `-0.59004359`)
     - Maintain clean `ShL1`-only fallback path if `_ShDegree == 1` and `_HasShL3 == 0`.
   - **True Foreground Mesh Depth Occlusion (`MiyukiGaussianSplat.shader`, keeping `Queue = Transparent-50` `2950`!):**
     - Include `Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl`.
     - Pass `float viewDepthCenter` and `float viewDepthHalfThickness` (derived from the ellipsoid's projected camera-axis radius, clamped `[0.015, 0.35]`) from `Vert` → `Frag`.
     - In `Frag`: sample `float rawSceneDepth = SampleSceneDepth(GetNormalizedScreenSpaceUV(input.positionCS))`; check `hasSceneDepth` using `UNITY_REVERSED_Z` guard (`rawSceneDepth > 0.0001` vs `rawSceneDepth < 0.9999`, matching `MiyukiGpuWeatherParticle.shader:216-226`) so empty sky and Transparent Overlay (`alpha == 0`) are **never** clipped!
     - When `hasSceneDepth`, convert via `LinearEyeDepth(rawSceneDepth, _ZBufferParams)` and modulate alpha by smooth ellipsoid occlusion `saturate((sceneEyeDepth - (splatEyeDepth - thickness)) / max(2.0 * thickness, 0.02))`, discarding when fully occluded behind opaque foreground geometry (Miyuki, desk, props, hybrid foreground meshes) while allowing splats *in front* of the mesh to composite smoothly!

4. **Android WebView & Kotlin Parity:**
   - **`android-companion-app/app/src/main/assets/viewer/src/gaussianSplat.js`:**
     - Decode `.spz` SH1–3 + flags byte 14, `.ply` `f_rest_0..44`, and add pure-JS `parseGlbGaussianSplatBuffer(arrayBuffer)` supporting `KHR_gaussian_splatting` & `KHR_gaussian_splatting_compression_spz_2` (zero external URIs, strict bounds + `MAX_MOBILE_SPLATS = 200_000` cap).
     - Upload compact `RGBA8` `DataTexture` (`THREE.NearestFilter`, 12 texels/splat = `48 B/splat`, `<= 9.6 MB` at 200K splats — total GPU `~22.4 MB << 220 MB` cap!) and evaluate L1/L2/L3 real SH in `SPLAT_VERTEX_SHADER` gated by `uShDegree`.
     - Add foreground mesh depth occlusion via WebGL2 `THREE.DepthTexture` (in `postfx.js` / `gaussianSplat.js`: non-MSAA depth resolve or ellipsoid view-space depth bias with clean `depthTest: true` fallback when postFx is off under `severe` thermal tier).
   - **Kotlin (`CreatorPackStoreManager.kt`, `VrmWebViewViewport.kt`, `LanMeshProtocol.kt`):**
     - Allow `.glb`/`.gltf` splat rooms with strict `validateGltfGaussianSplatStream` (rejecting non-splat meshes, external URIs, `> 64 MiB`, overflow counts), update `SAFE_CUSTOM_SPLAT_FILE_REGEX` to `\.(splat|ply|spz|glb|gltf)$`, and wire `loadGaussianSplat` / `clearGaussianSplat` in `unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBridge.cs` cleanly (no-op-safe guard if asset missing).

### Bounded 2-Phase Checkpoints (`R1`)
- **Phase R1-A (`CP-1A` — Golden Vectors, Shared Core SH3/GLB/SPZ Parser, GPU Depth Occlusion & Desktop/Studio Tests):**
  - Save this approved plan to `docs/VISUAL_SPATIAL_PARTIALS_PLAN.md` and fix the stale line `docs/ROADMAP_2027_2030.md:417`.
  - Create `tests/golden/u3_gsplat_sh3_spz_glb_vectors.json` + `tests/python/test_u3_gsplat_sh3_contract.py`.
  - Implement `SplatShL3Packed`, `.spz` SH1–3 + flags decode, `.ply` SH3 decode, `GaussianSplatGltfParser.cs`, `GaussianSplatRenderer.cs` SH3 buffer & depth occlusion toggle, `MiyukiGaussianSplat.shader` SH3 + `_CameraDepthTexture` ellipsoid occlusion, and Desktop `CreatorModPackService.cs` / `LanMeshProtocol.cs` / `EnvironmentAndDeskSlotsController.cs` `.spz`/`.glb` support.
  - Add EditMode (`DesktopU3SplatSh3AndOcclusionTests.cs` + `StudioU3SplatParityTests.cs`) & GPU PlayMode (`DesktopU3SplatOcclusionPlayModeTests.cs` capturing `1280×720` renders: `renders/round_u3/splat_u3_sh3_reflections_studio.png` & `renders/round_u3/splat_u3_depth_occlusion_studio.png`).
- **Phase R1-B (`CP-1B` — Android SH3/GLB/Depth Occlusion, V8 Tests, `/boost` Critic & Full Verification):**
  - Upgrade `gaussianSplat.js`, `postfx.js`, `CreatorPackStoreManager.kt`, `VrmWebViewViewport.kt`, `LanMeshProtocol.kt`; add `U3GaussianSplatSh3AndroidTest.kt` + headless Chromium WebGL2/V8 tests in `test_android_viewer_js_modules.py` (covering `.spz` v3 SH3, `KHR_gaussian_splatting` `.glb`, SH3 color shift, foreground mesh depth occlusion, and security rejection of external URIs/bombs).
  - Spawn independent read-only `/boost` Adversarial Critic (`U3 Splat Engine Adversarial Auditor`) checking integer overflows in GLB/SPZ parsing, zip bombs, external URI SSRF, SH basis sign/norm accuracy, `UNITY_REVERSED_Z` sky/Transparent-Overlay false clipping, `Queue == 2950` lock, VRAM caps (`<= 360 MB` 12G / `<= 180 MB` 8G / `<= 220 MB` mobile), and Desktop/Studio parity. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`, inspect `renders/round_u3/*.png` + `renders/phase6_story_asmr_closeup.png` via `read_file`, and pause for approval before committing/pushing Round 1.

---

## 4. Round 2 — `#25 (U4)`: Automatic SDF Face-Shadow Baker, Expression Micro-Crease Maps & Live Dual-Style Shader Lab

### Architectural Design

1. **Cross-Language Golden Vectors (`tests/golden/u4_sdf_microcrease_shaderlab_vectors.json`):**
   - Pin:
     - Synthetic canonical hemisphere/nose-bridge face mesh test → deterministic runtime-baked SDF shadow thresholds (`R`), cheek/nose blush mask (`G`), forehead bang-shadow mask (`B`) at 9 canonical UV sample points (symmetry, monotonicity across azimuth, strict `[0.02..0.98]` bounds).
     - Exact ARKit-52 + emotion → `_MiyukiFaceMicroDetailWeights` (`browFurrow`, `smileDimple`, `cheekBlush`, `tearMeniscus`) vectors across 6 expressions (`neutral`, `angry/browDown`, `happy/smile+cheekSquint`, `sad/teary`, `shy/blush`, `surprised`), verified byte-identically in C#, Kotlin, Python, and JS.
     - Look-Dev Shader Lab preset clamp bounds & round-trip JSON serialization (`LookDevShaderLabProfile`).

2. **Pure-Managed Runtime In-Unity SDF Face-Shadow Baker (`packages-shared/com.joyfulpascal.miyuki.core/Runtime/RuntimeFaceSdfBaker.cs`):**
   - Pure managed C# (`allowUnsafeCode: false`, zero external tools, zero `DllImport`, `< 2 s` on custom VRM import, typical `~120 ms` at `256×256` or `~400 ms` at `512×512`).
   - **Algorithm:**
     1. Locate the imported VRM's face `SkinnedMeshRenderer` + head bone basis (`headFwd`, `headRight`, `headUp`) and detect face UV bounding rect via `MiyukiMToonPolishUtility.DetectFaceUvScaleOffset` (handling both VRoid `[0..0.5, 0..0.5]` quadrant and full `[0..1, 0..1]` UV maps!).
     2. Rasterize face triangles into a 2D UV grid (`256×256` default for fast interactive bake; `512×512` optional high-detail) storing head-local position `(x, y, z)` and smoothed horizontal normal `proxyN`, mirrored cleanly around the face midline (`x = 0`) with 4-pixel gutter dilation to eliminate UV seam halos.
     3. Sweep `K = 36` horizontal light azimuth angles `theta ∈ [0°, 180°]` (front-right → profile → back), computing lit/shadowed binary masks from `dot(proxyN, lightDir(theta))` plus analytical nose-ridge horizon occlusion, applying exact linear-time **Felzenszwalb-Huttenlocher 2-pass 1D Euclidean Distance Transform** (`O(W×H)` per slice!), and integrating smooth normalized thresholds into **R** (`[0.02..0.98]`), anatomical cheek/nose blush mask into **G**, and forehead/temple bang-shadow receiver mask into **B**.
     4. Cache baked PNG under `%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\vrm_sdf_cache\<sha256_16>.png` (strictly via `PathSecurityHelper`, max 64 cached files / LRU prune) — **never mutating any `.vrm` file**.
     5. Wire into `VrmRuntimeAvatarLoader.cs` (`L155`, right after `StudioUrpSidecarIngestUtility.AttachFromVrmPath`) and `MiyukiMToonPolishUtility.ApplyAnimeMToonPolish` (`L679`):
        - Priority: **`1. Sidecar FaceSdfTexture`** → **`2. Embedded VRM FaceSDF`** → **`3. Runtime-Baked VRM FaceSDF`** (for custom VRMs) → **`4. Bundled MiyukiFaceSdfMap`** (default for Miyuki!).
        - Attach a lightweight `RuntimeBakedFaceSdfBinding : MonoBehaviour` that destroys owned `Texture2D` cleanly in `OnDestroy()` (zero GPU texture leaks!).
     6. Update `ImportCalibrationController.cs` (`279/650`) badge to report exact SDF source (`SDF: Sidecar / Embedded / Auto-Baked / Default`) + 1-click **"Re-Bake Face SDF"** button.

3. **ARKit-52 Dynamic Expression Micro-Crease, Blush & Wet Tear-Line Meniscus Maps:**
   - **CPU Driver (`FaceMicroDetailEvaluator.cs` in `packages-shared` + `MiyukiFacialExpressionController.cs` + `MiyukiCharacterShaderGlobals`):**
     - Computes deterministic 4-channel `Vector4(browFurrow, smileDimple, cheekBlush, tearMeniscus)` every frame from active ARKit-52 weights (`browDownLeft/Right`, `browInnerUp`, `noseSneerLeft/Right`, `mouthSmileLeft/Right`, `cheekSquintLeft/Right`, `eyeSquintLeft/Right`) and emotion fallbacks (`angry`, `sad`, `happy`, `shy`, `surprised`), smoothly damped with zero per-frame heap allocations!
     - Uploads `_MiyukiFaceMicroDetailWeights` (`float4`) and `_MiyukiFaceMicroDetailScale` (`float4`) via `MiyukiCharacterShaderGlobals` (strictly guarded by `MiyukiAvatarContext.CanWriteGlobals(_context)`!).
   - **Shader Enhancements (Additive & Backward-Compatible, Zero Baseline Regression):**
     - **`MiyukiAAAAnimeFace.shader`:** Uses `_MiyukiFaceMicroDetailWeights` + face-UV analytical micro-zones (glabella brow-furrow shadow line, cheek smile-dimple warm tint, dynamic coral blush boost on channel `G`, subtle lower-lid wet highlight) scaled by `_MicroDetailStrength` (default `0.45`, `0` when weights are neutral so neutral renders stay crisp!).
     - **`MiyukiPbrSkinSSS.shader`:** Perturbs tangent-space normal smoothly at glabella / nasolabial / crow's-feet micro-zones driven by `browFurrow` & `smileDimple`, adds dynamic cheek capillary blush (subsurface scatter tint modulation), and boosts lower-eyelid specular smoothness (`tearMeniscus`).
     - **`MiyukiAAAAnimeEye.shader` & `MiyukiPbrEyeCornea.shader`:** Modulates existing `_MeniscusStrength` / `_CatchlightBoost` cleanly by `_MiyukiFaceMicroDetailWeights.w` (`tearMeniscus`, clamped `[0..1]`).

4. **Live Non-Destructive Dual-Style Shader Lab (Desktop, Studio & Android):**
   - **Shared Core (`LookDevShaderLabContracts.cs` & `MiyukiLookDevShaderLabApplier.cs` in `packages-shared`):**
     - `LookDevShaderLabProfile`: `presetId` (`MiyukiCalibrated`, `CelCrisp`, `PorcelainEditorial`, `WarmGolden`, `MidnightNeon`, `Custom`), `sdfSoftness`, `coralSssStrength`, `pbrSkinSssStrength`, `rimIntensityScale`, `outlineWidthScale`, `hairAnisoStrength`, `microCreaseStrength`, `tearMeniscusBoost`, `blushBoost`.
     - Purely non-destructive material/global overlay on top of active `AnimeToon` or `SemiRealisticPBR` materials; calling `ResetToCalibrated()` restores exact calibrated defaults (and Studio's 11 `Baseline*` constants are NEVER modified!).
     - Persisted in dedicated `%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\lookdev_shader_lab.json` via `LookDevShaderLabService.cs` (registered via `Context.RegisterService<LookDevShaderLabService>()`, keeping `Modules.Count == 15` and `DesktopSettings == 82` untouched!).
   - **Desktop UI (Strictly Respecting All Line Caps!):**
     - Create `StudioLookDevLabBuilder.cs` (`< 320` lines) + `VisualLabUiView` (adds **1 field** to `DesktopUiView.cs`: `682 → 683 / 700`) + `SettingsLookDevLabSection.cs` (`< 300` lines, collaborator owned by `SettingsDrawerController.cs` `547/650` — keeping `_controllers.Count == 15` & `DesktopCompanionUi.cs` untouched at `644/650`!).
     - Exposed inside Settings → Avatar tab (collapsible **"Live Dual-Style Shader Lab"** card with Preset pills, Style toggle, 6 live sliders, Re-Bake VRM SDF button, SDF badge, and Reset button).
   - **Android Parity:**
     - Create `android-companion-app/app/src/main/assets/viewer/src/lookDevLab.js` (registered in `ViewerTestBundle.kt` `MODULE_ORDER` and `test_android_viewer_js_modules.py`):
       - Implements runtime lightweight `256×256` custom-VRM Face SDF bake (skipped for locked bundled `shiba_miyuki.vrm`), ARKit-52 micro-detail evaluator matching `u4_sdf_microcrease_shaderlab_vectors.json` (modulating MToon blush/rim/meniscus & PBR skin SSS/clearcoat/sheen), and live `LookDevShaderLabProfile` apply/reset exposed via **`window.MiyukiVisualLabBridge`** (keeping `window.CompanionBridge` strictly at **61 methods**!).
     - Create `LookDevLabStoreManager.kt`, `LookDevShaderLabDelegate.kt` (adds `<= 4` lines to `MainScreenViewModel.kt`, staying `<= 1,308 / 1,350`!), and `StudioLookDevLabCard.kt` mounted inside **Tab 0 (`StudioAvatarTab.kt`)**, plus default-body methods on `MiyukiViewportBackend.kt` + `VrmWebViewViewport.kt` + `UnityViewportBackend.kt` + `MiyukiMobileBridge.cs`.

### Bounded 2-Phase Checkpoints (`R2`)
- **Phase R2-A (`CP-2A` — Golden Vectors, Runtime SDF Baker, Micro-Crease Shaders & Desktop Look-Dev Lab):**
  - Create `tests/golden/u4_sdf_microcrease_shaderlab_vectors.json` + `tests/python/test_u4_lookdev_shaderlab_contract.py`.
  - Implement `RuntimeFaceSdfBaker.cs`, `FaceMicroDetailEvaluator.cs`, `LookDevShaderLabContracts.cs`, `MiyukiLookDevShaderLabApplier.cs`, shader updates (`MiyukiAAAAnimeFace/Eye`, `MiyukiPbrSkinSSS/EyeCornea`), `MiyukiFacialExpressionController` + `MiyukiCharacterShaderGlobals` micro-detail hook, `VrmRuntimeAvatarLoader` auto-bake fallback, `LookDevShaderLabService.cs`, `StudioLookDevLabBuilder.cs`, `SettingsLookDevLabSection.cs`, and `ImportCalibrationController` SDF badge/re-bake button.
  - Add EditMode (`DesktopU4SdfBakerAndShaderLabTests.cs`, `StudioU4LookDevParityTests.cs`) & GPU PlayMode (`DesktopU4ShaderLabPlayModeTests.cs` capturing `renders/round_u4/lookdev_u4_shader_lab_anime_studio.png`, `renders/round_u4/lookdev_u4_shader_lab_pbr_studio.png`, `renders/round_u4/lookdev_u4_microcrease_closeup_studio.png`).
- **Phase R2-B (`CP-2B` — Android Look-Dev Lab, Custom VRM SDF Bake, `/boost` Critic & Full Verification):**
  - Implement `lookDevLab.js` (`window.MiyukiVisualLabBridge`), `LookDevLabStoreManager.kt`, `LookDevShaderLabDelegate.kt`, `StudioLookDevLabCard.kt`, viewport backend wiring, `U4LookDevShaderLabAndroidTest.kt`, and V8 contract tests in `test_android_viewer_js_modules.py`.
  - Spawn independent read-only `/boost` Adversarial Critic (`U4 Shader Lab and SDF Adversarial Auditor`) targeting locked Android `shiba_miyuki.vrm` SHA-256, Studio 11 `Baseline*` constants, `Texture2D` memory leaks on VRM swap, `%LOCALAPPDATA%` path traversal on SDF cache, secondary-avatar global write leaks (`CanWriteGlobals`), NaN slider/JSON injection, `UI/**/*.cs` line caps, `MainScreenViewModel.kt < 1,350`, and `bridge.js == 61`. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`, inspect `renders/round_u4/*.png` + `renders/phase6_story_asmr_closeup.png` via `read_file`, and pause for approval before committing/pushing Round 2.

---

## 5. Round 3 — `#35 (F6)`: Hybrid SH3 Probe-Grid & Screen-Space Cel/PBR Relighting ("Lumen Mirror Light")

### Architectural Design

1. **Cross-Language Golden Vectors (`tests/golden/f6_lumen_mirror_light_vectors.json`):**
   - Pin:
     - Exact L2 9-coefficient SH3 projection & evaluation for directional + tri-band hemisphere + Gaussian Splat point contributions (`dot` against exact L0/L1/L2 basis functions, non-negative clamped radiance, energy conservation).
     - Exact **`QuantizeAnimeCelRadiance3Band(linearRadiance, bandSoftness)`** reference outputs across 8 shadow/mid/key luminance inputs (verifying exact hue preservation and monotonic 3-band step transitions across C#, HLSL, Kotlin, and JS!).
     - Exact `Chameleon Light` / external ambient tint clamping (`<= ±18%` deviation from neutral white so MToon cel gamut is never blown out).
     - Exact `LumenMirrorQualityTier` resolution matrix across `VramProfileKind` (`12GB`/`8GB`/`6GB`) × `LongevityPowerTier` (`Performance`/`Balanced`/`EcoBattery`/`Survival6Gb`/`ColdHibernated`) × Android `ThermalPerformanceTier`.

2. **Dynamic Runtime L2 SH3 Irradiance Probe Grid (`packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiSh3ProbeGridController.cs`):**
   - Contracts in `LumenMirrorLightContracts.cs`: `LumenMirrorQualityTier` (`Auto`, `Ultra12Gb`, `Balanced8Gb`, `Compact6Gb`, `EcoOff`), `LumenMirrorTierSpec`, `LumenMirrorProfileDto`, and optional `SystemInfo.supportsRayTracing` probe (`HasHardwareRtCapability`).
   - **Grid Dimensions & Tiny Footprint:**
     - `Ultra12Gb`: `8 × 4 × 8 = 256` probes (`36.9 KB` GPU StructuredBuffer: `9 × float4` per probe = `144 B/probe`, world AABB covering Miyuki + desk + immediate room `[(-2.4, 0, -2.0) .. (2.4, 2.8, 2.0)]`).
     - `Balanced8Gb`: `6 × 3 × 6 = 108` probes (`15.6 KB`).
     - `Compact6Gb`: `4 × 3 × 4 = 48` probes (`6.9 KB`; SSGI-Lite disabled).
     - `EcoOff`: disabled (`0 B` active GPU buffers, zero shader cost).
   - **Async / Time-Sliced Radiance Injection (Zero `Find*` in `Update`!):**
     - Samples:
       1. `MiyukiEnvironmentDirector.LastAppliedStageBounceSh` (`skyTopBounce`, `windowHorizonBounce`, `warmFloorBounce`, `dominantBounceDir`),
       2. Cached scene directional/accent lights,
       3. Active `GaussianSplatRenderer.ActiveAsset` splat clusters & **U3 SH3 radiance** (directly turning `.spz`/`KHR_gaussian_splatting` rooms into live dynamic room lighting!),
       4. Optional external scalar tint API `SetExternalBounceTint(Color tint, float weight)` (clamped strictly to `<= ±18%` MToon cel-safe gamut — ready for Wave 3.1 `Chameleon Light` and Android `ArLightEstimate`!).
     - Updates `32` probes/frame during steady-state or immediate burst on stage/period/splat swap (`< 0.15 ms/frame`), uploading `_MiyukiSh3ProbeBuffer`, `_MiyukiSh3GridMin`, `_MiyukiSh3GridInvSize`, `_MiyukiSh3GridDims`, and `_MiyukiLumenMirrorConfig` strictly under `MiyukiAvatarContext.CanWriteGlobals(_context)` and resetting globals cleanly in `OnDisable`/`OnDestroy`.

3. **Half-Res Compute Screen-Space Contact Bounce (`MiyukiSsgiLite.compute` + `MiyukiLumenMirrorRenderFeature.cs`):**
   - Compute shader at `packages-shared/com.joyfulpascal.miyuki.core/Runtime/Resources/Shaders/MiyukiSsgiLite.compute` (loaded via `Resources.Load<ComputeShader>("Shaders/MiyukiSsgiLite")`).
   - URP 17 RenderGraph `ScriptableRendererFeature` (`MiyukiLumenMirrorRenderFeature.cs`) registered in BOTH Desktop & Studio `PC_Renderer.asset` (and safely gated on `Mobile_Renderer.asset`) via `DesktopScenePopulator.cs` & `MiyukiScenePopulator.cs`:
     - Runs at `RenderPassEvent.AfterRenderingOpaques` (zero extra geometry passes! Reads URP's already-available `activeColorTexture`, `cameraDepthTexture`, and `cameraNormalsTexture`).
     - Dispatches half-resolution compute pass (`ceil(w/2) × ceil(h/2)`, `RGBAHalf` `RTHandle` `< 4 MB` at 1080p):
       - **Kernel 1 (`CS_SsgiRaymarch`):** Horizon-based multi-direction screen-space bounce (`8` taps on `Ultra12Gb`, `4` taps on `Balanced8Gb`, interleaved gradient noise + thickness rejection + energy clamp) producing raw diffuse contact bounce.
       - **Kernel 2 (`CS_SsgiBilateralTemporal`):** Edge-preserving depth/normal bilateral spatial filter + temporal EMA stabilization (`alpha = 0.20`) into persistent history `RTHandle`, published globally as `_MiyukiSsgiBounceTex` + `_MiyukiSsgiWeight` (`1`-frame-latency contact bounce with zero read/write hazard into opaque `UniversalForward`!).
     - Automatically skips on `Reflection`, `Preview`, `MiyukiUiOverlayCamera`, `MiyukiOverlaySsaaCamera`, whenever `_MiyukiOverlaySsaaActive >= 0.5` (Transparent Overlay alpha preservation!), or when tier is `Compact6Gb`/`EcoOff`/`ColdHibernated`.
     - **Optional RTX 4070 Ti RT Tier Hook:** When `SystemInfo.supportsRayTracing` is true AND user enables `Ultra12Gb + High-Accuracy Bounce`, doubles probe directional visibility samples (`12`-tap high-precision contact bounce + directional probe occlusion) with zero forced RT hardware dependency on non-RT GPUs!

4. **Unified Dual-Style HLSL Integration (`packages-shared/com.joyfulpascal.miyuki.core/Shaders/MiyukiLumenMirrorCommon.hlsl`):**
   - Included by BOTH `MiyukiPbrCommon.hlsl` and `MiyukiCharacterCommon.hlsl`:
     - `EvaluateMiyukiSh3ProbeGrid(float3 posWS, float3 N)`: trilinear interpolation over the 8 enclosing L2 SH3 probes (zero-cost early-out `0` when `_MiyukiLumenMirrorConfig.x < 0.5`).
     - `SampleMiyukiSsgiBounce(float2 screenUV)`: samples half-res `_MiyukiSsgiBounceTex` scaled by `_MiyukiSsgiWeight`.
     - `QuantizeAnimeCelRadiance3Band(half3 linearRadiance, half softness)`: preserves chromaticity (`hue = linearRadiance / max(luma, 1e-4)`) while snapping luminance into crisp 3-band theatrical Anime cel levels (deep shadow / mid-bounce / highlight bounce)!
   - **SemiRealisticPBR (`MiyukiPbrCommon.hlsl` → `MiyukiPbrSkinSSS`, `MiyukiPbrHairAniso`, `MiyukiPbrEyeCornea`, `MiyukiArchitecturalStage`):**
     - Blends dynamic SH3 probe irradiance + half-res SSGI-Lite contact bounce seamlessly into `EvaluateCalibratedPbrIrradiance` & `EvaluatePbrIbl` (warm desk/window/splat indirect bounce on skin, hair, clothing, and stage surfaces).
   - **AnimeToon (`MiyukiAAAAnimeFace`, `MiyukiAAAAnimeHair`, `MiyukiAAAAnimeToon`, `MiyukiMToonBangs`):**
     - Routes the exact same SH3 + SSGI-Lite field through `QuantizeAnimeCelRadiance3Band`, replacing the flat constant `_MiyukiFillColor * 0.44` ceiling with live theatrical color bounce while clamping peak bounce safely below skin washout.
     - **CRITICAL FACE GUARDRAIL (`MiyukiAAAAnimeFace.shader`):** Evaluates SH3 strictly using the **artist-authored horizon-clamped `proxyN` / `GetCalibratedHeadBasis`** normal (NEVER raw cheek/nose vertex normals!) + high `_GiEqualization` floor so anime face cel edges stay 100% clean and jitter-free!
   - **Studio 11 `Baseline*` Protection:** Default `LumenMirror` strength respects `useCalibratedStudioLook` (zero effect when `useCalibratedStudioLook = false`, preserving all 11 `Baseline*` Studio tests bit-exact!).

5. **Longevity (`F8`) & VRAM (`U14`) Coupling + 1-Click Override + Android Parity:**
   - **Desktop (`DesktopCompanionApp.cs`, `SettingsLookDevLabSection.cs`, `EnvironmentAndDeskSlotsController.cs`):**
     - Subscribe to `LongevityStateChangedEvent` & `VramBudgetChangedEvent` to auto-resolve `LumenMirrorQualityTier` (`Performance/12GB → Ultra12Gb`, `Balanced/8GB → Balanced8Gb`, `Survival6Gb → Compact6Gb`, `ColdHibernated → EcoOff`) with 1-click manual override (`Auto / Ultra / Balanced / Compact / Off`) persisted inside `lookdev_shader_lab.json` (zero `DesktopSettings` DTO churn!).
   - **Android (`lumenMirrorLight.js` + `pbrStyle.js` + `animePolish.js` + `rooms.js` + `MiyukiMobileBootstrap.cs`):**
     - Synthesizes an L2 9-coeff `THREE.SphericalHarmonics3` + `THREE.LightProbe` from active stage bounce, work period, `.spz` room color, and `arLightEstimate` (clamped `<= ±18%`), adds it cleanly to `scene` for PBR indirect bounce, and drives the exact same golden-vector-verified analytical 3-band cel shade/rim modulator for `AnimeToon`!
     - Coupled directly into `PERFORMANCE_TIER_PROFILES` (`nominal` full SH3 + 60 Hz, `moderate` 2-frame cadence, `moderate_30` 4-frame cadence, `severe` lightweight static fallback) — preserving all existing `PERFORMANCE_TIER_PROFILES` keys!
     - Controlled via `window.MiyukiVisualLabBridge.setLumenMirrorConfig(json)` (keeping `window.CompanionBridge` strictly at **61 methods**!) + 1-click selector inside **Tab 0 (`StudioLookDevLabCard.kt`)** + mirrored on `UnityViewportBackend.kt` / `MiyukiMobileBridge.cs` / `MiyukiMobileBootstrap.cs`.

### Bounded 2-Phase Checkpoints (`R3`)
- **Phase R3-A (`CP-3A` — Golden Vectors, Shared Core SH3 Probe Grid, URP 17 SSGI-Lite RenderFeature & Dual-Style HLSL):**
  - Create `tests/golden/f6_lumen_mirror_light_vectors.json` + `tests/python/test_f6_lumen_mirror_light_contract.py`.
  - Implement `LumenMirrorLightContracts.cs`, `MiyukiSh3ProbeGridController.cs`, `MiyukiSsgiLite.compute`, `MiyukiLumenMirrorRenderFeature.cs`, `MiyukiLumenMirrorCommon.hlsl`, wire into `MiyukiPbrCommon.hlsl`, `MiyukiCharacterCommon.hlsl`, AAA Anime & PBR shaders, `DesktopScenePopulator.cs`, `MiyukiScenePopulator.cs`, `DesktopCompanionApp.cs` F8/U14 event coupling, and 1-click UI tier override.
  - Add EditMode (`DesktopF6LumenMirrorLightTests.cs`, `StudioF6LumenMirrorParityTests.cs`) & GPU PlayMode (`DesktopF6LumenMirrorPlayModeTests.cs` capturing `renders/round_f6/lumen_f6_anime_cel_bounce_studio.png`, `renders/round_f6/lumen_f6_pbr_ssgi_bounce_studio.png`, `renders/round_f6/lumen_f6_splat_relight_studio.png`).
- **Phase R3-B (`CP-3B` — Android SH3 LightProbe + 3-Band Cel Parity, `/boost` Critic, Full Verification, Roadmap Update & Final Binary Rebuilds):**
  - Implement `lumenMirrorLight.js`, wire into `pbrStyle.js`, `animePolish.js`, `rooms.js`, `PERFORMANCE_TIER_PROFILES`, `ViewerTestBundle.kt`, `LookDevShaderLabDelegate.kt`, `StudioLookDevLabCard.kt`, `MiyukiMobileBridge.cs`, `MiyukiMobileBootstrap.cs`; add `F6LumenMirrorLightAndroidTest.kt` + V8 tests in `test_android_viewer_js_modules.py`.
  - Spawn independent read-only `/boost` Adversarial Critic (`F6 Lumen Mirror Light Adversarial Auditor`) targeting Studio 11 `Baseline*` constants, anime face normal clamping (zero jitter/artifact), Transparent Overlay (`_MiyukiOverlaySsaaActive`) alpha preservation, `RTHandle` leak on resize/dispose, `CanWriteGlobals` multi-avatar isolation, zero `Find*` in `Update`, `F8` Cold Hibernation (`0 MB` / SSGI pause), Android `shiba_miyuki.vrm` SHA-256, and `MainScreenViewModel.kt < 1,350`. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect `renders/round_f6/*.png` + `renders/phase6_story_asmr_closeup.png` via `read_file`; update `docs/ROADMAP_2027_2030.md` (`#8 U3`, `#25 U4`, `#35 F6` → **Shipped**, live count **15 Shipped / 1 Superseded / 3 Partial / 31 Remaining**); pause for approval before committing/pushing Round 3 and rebuilding Windows **`MiyukiCompanion.exe`** (`scripts/smoke_test_exe.ps1`) + both Android APKs (**`miyuki-companion-webgl2-debug.apk`** and **`miyuki-companion-unity-vulkan-debug.apk`**)!

---

## 6. Verification & Visual QA Matrix (Enforced at Every Round Gate)

At the end of **every** round (`R1`, `R2`, `R3`), before requesting commit approval:
1. **Single-Unity Guardrail:** Verify `@(Get-Process Unity -ErrorAction SilentlyContinue | Where-Object { $_.Path -notmatch "WindowsApps" }).Count -eq 0`.
2. **Full 5-Suite Pipeline (`scripts/verify_all.ps1` + Android Instrumentation Compile):**
   - `tools/parity/check_parity.py` (exit `0`)
   - `pytest tests/python -q` (including headless Chromium WebGL2/V8 tests)
   - Sequential Unity Desktop EditMode, Desktop GPU PlayMode (NO `-nographics`), Studio EditMode, Studio GPU PlayMode (NO `-nographics`) with `$env:TEMP` logs/XMLs verified **FRESH** after the final source edit
   - Uncached Android `.\gradlew.bat testDebugUnitTest lintDebug --rerun-tasks --no-daemon` + `:app:compileDebugAndroidTestKotlin --no-daemon`
   - Zero root `unity_*.log`, `ComfyUI\.venv` untouched, Android `shiba_miyuki.vrm` SHA-256 unchanged, all 11 Studio `Baseline*` intact
3. **Mandatory High-Res Visual QA (`read_file` on `1280×720+` PNGs):**
   - **Round 1 (`U3`):** `renders/round_u3/splat_u3_sh3_reflections_studio.png`, `renders/round_u3/splat_u3_depth_occlusion_studio.png`, `renders/phase6_story_asmr_closeup.png`
   - **Round 2 (`U4`):** `renders/round_u4/lookdev_u4_shader_lab_anime_studio.png`, `renders/round_u4/lookdev_u4_shader_lab_pbr_studio.png`, `renders/round_u4/lookdev_u4_microcrease_closeup_studio.png`, `renders/phase6_story_asmr_closeup.png`
   - **Round 3 (`F6`):** `renders/round_f6/lumen_f6_anime_cel_bounce_studio.png`, `renders/round_f6/lumen_f6_pbr_ssgi_bounce_studio.png`, `renders/round_f6/lumen_f6_splat_relight_studio.png`, `renders/phase6_story_asmr_closeup.png`
4. **Final Release Rebuild (End of Round 3):**
   - Rebuild Windows `unity-miyuki-desktop/Builds/MiyukiDesktopCompanion/MiyukiCompanion.exe` via `DesktopPlayerBuilder.BuildWindowsX64` and verify `scripts/smoke_test_exe.ps1` **PASSED**.
   - Rebuild Android WebGL2 APK (`miyuki-companion-webgl2-debug.apk`) + Unity Vulkan UaaL APK (`miyuki-companion-unity-vulkan-debug.apk`, using Unity's `AndroidPlayer\OpenJDK` for `jlink.exe`), restoring any Unity build-time churn so `git status --short` ends clean.

---

## 7. Ready-to-Copy `/boost` Execution Prompts

### Round 1 Prompt — `#8 (U3)` Compressed `.spz` & `KHR_gaussian_splatting` GPU-Compute Splat Engine
```text
/boost Execute Round 1 (#8 / U3 — Compressed .spz SH1–3, KHR_gaussian_splatting GLB/glTF Streaming, 48B Packed SH3 GPU Reflections & Foreground Mesh Depth Occlusion) from the approved Visual & Spatial Partials Plan.
Follow both phases strictly:
- Phase R1-A (CP-1A): Save the plan to docs/VISUAL_SPATIAL_PARTIALS_PLAN.md (and fix the stale line docs/ROADMAP_2027_2030.md:417), create tests/golden/u3_gsplat_sh3_spz_glb_vectors.json + test_u3_gsplat_sh3_contract.py, implement SplatShL3Packed (48B/splat, preserving SplatGpuData == 64B & SplatShL1Packed == 20B), .spz SH1–3 + flags decode, .ply SH3 decode, pure-managed KHR_gaussian_splatting & KHR_gaussian_splatting_compression_spz_2 parser (GaussianSplatGltfParser.cs, allowUnsafeCode: false, zero external URIs), GPU SH3 + _CameraDepthTexture ellipsoid foreground occlusion in GaussianSplatRenderer.cs & MiyukiGaussianSplat.shader (preserving Queue == 2950 & UNITY_REVERSED_Z sky/overlay guard), wire .spz/.glb allowlists into CreatorModPackService/LanMeshProtocol/EnvironmentAndDeskSlotsController, add Desktop/Studio EditMode & GPU PlayMode tests + 1280x720 renders.
- Phase R1-B (CP-1B): Upgrade Android gaussianSplat.js (SH1–3 RGBA8 DataTexture, .spz SH1–3, KHR_gaussian_splatting GLB, depth occlusion), postfx.js, CreatorPackStoreManager.kt, VrmWebViewViewport.kt, LanMeshProtocol.kt, and MiyukiMobileBridge.cs; add Kotlin JVM & headless Chromium V8 tests (preserving bridge.js == 61 & shiba_miyuki.vrm SHA-256); spawn an independent read-only /boost Adversarial Critic, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 1.
```

### Round 2 Prompt — `#25 (U4)` Automatic SDF Face-Shadow Baker, Expression Micro-Crease Maps & Live Dual-Style Shader Lab
```text
/boost Execute Round 2 (#25 / U4 — Automatic Runtime SDF Face-Shadow Baker, ARKit-52 Expression Micro-Crease/Blush/Tear-Line Maps & Live Non-Destructive Dual-Style Shader Lab) from docs/VISUAL_SPATIAL_PARTIALS_PLAN.md.
Follow both phases strictly:
- Phase R2-A (CP-2A): Create tests/golden/u4_sdf_microcrease_shaderlab_vectors.json + test_u4_lookdev_shaderlab_contract.py, implement pure-managed RuntimeFaceSdfBaker.cs (2-pass Felzenszwalb-Huttenlocher EDT, %LOCALAPPDATA% cache, never mutating VRM, priority Sidecar -> Embedded -> Auto-Baked -> Default), FaceMicroDetailEvaluator.cs + ARKit-52 shader globals guarded by CanWriteGlobals, additive micro-crease/blush/meniscus support in MiyukiAAAAnimeFace/Eye & MiyukiPbrSkinSSS/EyeCornea (preserving all 11 Studio Baseline* constants), LookDevShaderLabService.cs (sidecar JSON, keeping Modules.Count == 15 & DesktopSettings == 82), StudioLookDevLabBuilder.cs + SettingsLookDevLabSection.cs (keeping _controllers.Count == 15, DesktopUiView < 700, DesktopCompanionUi untouched at 644), ImportCalibrationController SDF badge & re-bake button, Desktop/Studio EditMode & GPU PlayMode tests + 1280x720 renders.
- Phase R2-B (CP-2B): Implement Android lookDevLab.js (registered in ViewerTestBundle.kt & test_android_viewer_js_modules.py, exposing window.MiyukiVisualLabBridge while keeping window.CompanionBridge strictly at 61 methods), LookDevLabStoreManager.kt, LookDevShaderLabDelegate.kt (MainScreenViewModel.kt < 1,350), StudioLookDevLabCard.kt in Tab 0, viewport backend wiring, Kotlin JVM & V8 tests; spawn an independent read-only /boost Adversarial Critic, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 2.
```

### Round 3 Prompt — `#35 (F6)` Hybrid SH3 Probe-Grid & Screen-Space Cel/PBR Relighting ("Lumen Mirror Light")
```text
/boost Execute Round 3 (#35 / F6 — Hybrid L2 SH3 Probe-Grid, Half-Res Compute SSGI-Lite & Analytical 3-Band Cel/PBR Relighting "Lumen Mirror Light") from docs/VISUAL_SPATIAL_PARTIALS_PLAN.md.
Follow both phases strictly:
- Phase R3-A (CP-3A): Create tests/golden/f6_lumen_mirror_light_vectors.json + test_f6_lumen_mirror_light_contract.py, implement LumenMirrorLightContracts.cs, MiyukiSh3ProbeGridController.cs (sampling StageDirectionalBounceSh, scene lights, U3 .spz SH3 splats, and <=±18% clamped external tint, zero Find* in Update, guarded by CanWriteGlobals), MiyukiSsgiLite.compute + URP 17 RenderGraph MiyukiLumenMirrorRenderFeature.cs (AfterRenderingOpaques half-res temporal EMA, skipping OverlaySsaa/Reflection/Preview/Compact6Gb/EcoOff), MiyukiLumenMirrorCommon.hlsl feeding PBR indirect bounce & QuantizeAnimeCelRadiance3Band (with facial proxyN normal clamp in MiyukiAAAAnimeFace.shader), wire PC_Renderer/Mobile_Renderer via DesktopScenePopulator & MiyukiScenePopulator, couple to F8 Longevity + U14 VRAM tiers in DesktopCompanionApp.cs with 1-click override in SettingsLookDevLabSection, add Desktop/Studio EditMode & GPU PlayMode tests + 1280x720 renders.
- Phase R3-B (CP-3B): Implement Android lumenMirrorLight.js (THREE.SphericalHarmonics3 LightProbe + 3-band cel modulator coupled to PERFORMANCE_TIER_PROFILES, exposed via window.MiyukiVisualLabBridge keeping CompanionBridge == 61), Tab 0 1-click tier selector, MiyukiMobileBridge/Bootstrap parity, Kotlin JVM & V8 tests; spawn an independent read-only /boost Adversarial Critic, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs (including phase6_story_asmr_closeup.png) via read_file, update docs/ROADMAP_2027_2030.md (#8 U3, #25 U4, #35 F6 -> Shipped), and pause for approval before committing/pushing Round 3 and rebuilding MiyukiCompanion.exe + both Android APKs.
```
