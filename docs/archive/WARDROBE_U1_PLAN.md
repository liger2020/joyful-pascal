# Implementation Plan — Roadmap `#1` (`U1`): Layered Modular glTF Wardrobe 2.0, Live Fabric Studio & SpringBone Desk/Chair Colliders

> **Status:** Approved & In Progress (`CP-1`)
> **Hardware & Guardrail Alignment (`AGENTS.md` + 2026 Hardware Forever Pledge):**
> - **VRAM / Asset Budget:** Tier A (`$0` new hardware), `+40–90 MB` Desktop VRAM / `+25–50 MB` mobile RAM, **`0` new tracked binary assets** (built-in modular accessories are procedural; user-imported `.glb` accessories load dynamically from app-private local storage with `<= 16 MB` security caps).
> - **Protected Contracts Locked:** Android `assets/models/shiba_miyuki.vrm` (`SHA-256: 2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`) untouched; Android `assets/models/` strictly `5` files; all 11 Studio `Baseline*` constants in `MiyukiUrpSetup.cs` preserved; Desktop `Modules.Count == 15`, `_controllers.Count == 15`, `Assets/Scripts/Avatar/*.cs == 2`, `Platform/Win32/*.cs == 6`, zero `DllImport` in `UI/*.cs`, UI files `< 650 / < 700` lines; Android `MainScreenViewModel.kt < 1,550` lines; Option 1 Visible-Hands ASMR (`Desk_HeadRest_ASMR_Loop`) clearances & `HoloKeyboard` hiding preserved.

---

## 1. Architecture Overview & Critic-Vetted Design Decisions

1. **Material Snapshot & PBR Cloth Bounce Ordering:** `MiyukiAvatarStyleSnapshot.CaptureIfMissing` must ALWAYS capture unmodified base material properties *before* Live Fabric Studio applies tints/weaves, and both `SetAvatarRenderStyle` and `RebindAvatarRoot` re-apply the active Fabric profile post-polish/post-PBR conversion. Under `SemiRealisticPBR` (`URP/Lit`), `MiyukiPbrMaterialUtility` sets `_EmissionColor = clothBounce * baseColor.linear` — Fabric Studio scales `_EmissionColor` proportionally when tinting `_BaseColor`.
2. **Strict Skin / Face / Eye / Hair Protection:** Shared `MiyukiMaterialSlotClassifier` explicitly protects all non-clothing materials (`face`, `skin`, `body`, `eye`, `brow`, `lash`, `mouth`, `blush`, `nail`, `hair` except `hairpin`, `cornea`, `glasses_lens`) across all 26 `shiba_miyuki.vrm` materials and third-party VRMs.
3. **Desktop UI File Line Ceilings:** `DesktopUiView.cs` (`< 700`) and `DesktopCompanionUi.cs` (`< 650`) stay well under caps via dedicated `WardrobeStudioSubView` + `UI/Builders/StudioWardrobe20Builder.cs` and `UI/Controllers/WardrobeFabricAndLayersSection.cs` owned by `WardrobeDrawerController` (`_controllers.Count == 15`, `app.Modules.Count == 15`).
4. **Desktop Analytical Desk/Chair Colliders & Option 1 ASMR Safety:** Exact Cozy Study Desk coordinates (`miyuki_cozy_study_desk.glb`): tabletop top `Y = 0.715m`, front edge `Z = +0.218m`; chair seat top `Y = 0.450m`, backrest front face `Z = -0.187m`, armrests `X = ±0.265m, Y = 0.640m`. Preserves `CG_StageDeskSurface`, `CG_StageDeskTopPlane`, `CG_StageChairBack`, `CG_StageAsmrArmBolster`, `CG_StageAsmrWristCuffGuard`, adds `CG_StageChairSeat` and `CG_StageChairArmrests`, tracks chair pushback, never protrudes above `Y = 0.715m` or forward of `Z = -0.187m`, keeps `HairBack` off `CG_StageAsmrWristCuffGuard` and `HairBang`/`HairAhoge` off chair colliders, and never calls `ReconstructSpringBone()` per frame.
5. **Android Three.js r170 + `@pixiv/three-vrm` v3.3.0 `colliderMatrix` Contract:** Explicitly calls `collider.updateWorldMatrix(true, false)` whenever positioning/enabling desk/chair colliders before `currentVRM.update(dt)`, using bounded `Capsule`/`Sphere` shapes (never infinite `Plane`).
6. **Android `MainScreenViewModel.kt` (`< 1,550`) & Lockstep Schema (`additionalProperties: false`):** Dedicated `WardrobeStudioDelegate` + lockstep optional nullable `wardrobeStudioState` across `schemas/companion_dto_v2.schema.json`, Desktop C#, Android Kotlin, and `tests/python/test_schema_contract.py`.

---

## 2. Bounded 2-Phase Execution Milestones

### Phase 1 (`CP-1`) — Shared Core, Desktop/Studio Parity, Lockstep Schema/Sync, Desktop UI & Visual QA
- Cross-language golden contract: `tests/golden/u1_wardrobe_fabric_vectors.json`
- Shared Core: `WardrobeStudioTypes.cs`, `ModularGlbValidator.cs`, `MiyukiAAAAnimeToon.shader`, `MiyukiAAAAnimeSheer.shader`, `LiveFabricStudioController.cs`, `ModularWardrobeLayerManager.cs`, `MiyukiAvatarPoseCompositor.cs`, `MiyukiActivityController.cs`, `MiyukiWardrobeController.cs`, parity-locked Desktop/Studio `MiyukiUnityBridge.cs`
- Desktop Service & Lockstep Sync: `WardrobeStudioService.cs`, `schemas/companion_dto_v2.schema.json`, `DesktopModels.cs`, `ICompanionStorage.cs`, `DesktopStateRepository.cs`, `CompanionBackupSerializer.cs`, `LanSyncMergeEngine.cs`, `LanQrSyncService.cs`, `CompanionModels.kt`, `LanSyncMergeEngine.kt`, `tests/python/test_schema_contract.py`
- Desktop UI: `StudioWardrobe20Builder.cs`, `WardrobeFabricAndLayersSection.cs`, `WardrobeDrawerController.cs`, `StudioFeatureModalsBuilder.cs`, `DesktopUiView.cs`
- Tests & Visual QA: `DesktopWardrobeStudio20Tests.cs`, `StudioWardrobeStudio20Tests.cs`, `Phase1112WardrobePlayModeTests.cs` (`renders/round_u1/wardrobe_u1_layered_anime_studio.png`, `wardrobe_u1_layered_pbr_studio.png`, `wardrobe_u1_modal_ui_studio.png`), independent read-only adversarial audit, full uncached `scripts/verify_all.ps1`.

### Phase 2 (`CP-2`) — Android Three.js `wardrobeStudio.js`, SpringBone Desk/Chair Capsules, Kotlin `WardrobeStudioDelegate`, `/custom-accessories/`, UI & Unity UaaL Parity
- Android Three.js: `wardrobeStudio.js` + `state.js`/`loader.js`/`pbrStyle.js`/`bridge.js` (`52 -> 56`)/`animationLoop.js`/`main.js`/`ViewerTestBundle.kt`/`test_android_viewer_js_modules.py`
- Android Kotlin & Unity UaaL: `WardrobeStoreManager.kt`, `WardrobeStudioDelegate.kt`, `StudioWardrobeCard.kt`, `StudioAvatarTab.kt`, `MainScreen.kt`, `VrmWebViewViewport.kt`, `MiyukiViewportBackend.kt`, `UnityViewportBackend.kt`, `MiyukiMobileBridge.cs`, `MiyukiMobileBootstrap.cs`, `WardrobeStudio20Test.kt`
- Independent read-only adversarial audit, full uncached `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`, regenerated `1280x720` Visual QA inspection.
