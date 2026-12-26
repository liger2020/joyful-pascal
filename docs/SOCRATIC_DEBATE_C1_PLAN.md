# Implementation Plan — Roadmap `#5` (`C1`): Socratic Chalkboard Debate Team

> **Hardware & Guardrail Alignment (`AGENTS.md` + 2026 Hardware Forever Pledge):**
> - **VRAM / Asset Budget:** Tier A (`$0` new hardware), sequential single-LLM turn-taking (`0 MB` extra LLM VRAM; `+15–30 MB` for `1024×640` RGBA32 Holo-Chalk board texture on Desktop / `512×360` CanvasTexture on Android), **`0` new tracked binary models**.
> - **Protected Contracts Locked:** Android `assets/models/` strictly `5` files & `shiba_miyuki.vrm` SHA-256 (`2E8F9167…D031FF`) untouched; all `11` Studio `Baseline*` constants in `MiyukiUrpSetup.cs` preserved; Desktop `Modules.Count == 15`, `_controllers.Count == 15`, `Assets/Scripts/Avatar/*.cs == 2`, `Platform/Win32/*.cs == 6`, zero `DllImport` in `UI/*.cs`, UI files `< 650 / < 700` lines; Android `MainScreenViewModel.kt < 1,550` lines & Studio tabs strictly `0..8`; Option 1 Visible-Hands ASMR (`Desk_HeadRest_ASMR_Loop`) and priority order (`Dance > Story > AsmrHeadRest > Debate`) preserved.

## Phase 1 (`CP-1`) — Shared Core, Desktop/Studio Parity, Schema-Locked Sync, UI & Visual QA
- Cross-language golden contract: `tests/golden/c1_socratic_debate_vectors.json`.
- Pure-`UnityEngine` `ChalkBoardTextureRenderer.cs` (`1024×640` RGBA32) & `MiyukiHoloChalkBoardController.cs` (Seated Desk & Co-Present Duo layouts, `HoloMonitor_Sub` auto-hide/restore, ASMR/Overlay/Dance/Story auto-hide, deterministic `Texture2D` disposal).
- `MiyukiHandSignKind.Point` + arm pointing IK (`MiyukiHandPoseLibrary.cs` & `MiyukiUnityBridge.cs` Desktop + Studio 100% parity).
- `SocraticDebateService.cs` (sequential single-LLM Pro/Con rounds grounded in `LocalRagStudyService` `[File §Section]` citations, `<untrusted_study_context>` + `<debate_turn>` prompt-injection guards, offline extractive & built-in fallback, Challenge Claim / Ask Proof / Vote Winner / Export FSRS respecting `allowedDocIds` / Save Takeaway).
- Lockstep DTO v2 `socraticDebateState` across `schemas/companion_dto_v2.schema.json`, Desktop C#, Android Kotlin (`CompanionModels.kt`, `LanSyncMergeEngine.kt`), and `tests/python/test_schema_contract.py`.
- Desktop UI Tab 2 (`Debate`) inside `WatchAlongAndRagModal`: `StudioSocraticDebateBuilder.cs` (`< 700`) + `SocraticDebateController.cs` (`< 650`, owned by `WatchAlongRagController`).
- Desktop/Studio EditMode tests + GPU PlayMode `1280×720` captures under `renders/round_c1/`.
- Independent Phase 1 adversarial audit, fixes, full uncached `scripts/verify_all.ps1`, and visual inspection via `read_file`.

## Phase 2 (`CP-2`) — Android Three.js `holoChalkBoard.js`, Kotlin `SocraticDebateDelegate`, A2UI Card & Unity UaaL Parity
- Android Three.js `holoChalkBoard.js` (`sceneContext.scene` floating easel, Canvas2D `512×360` / `256×180` severe, reused `interactivePlay.js` 2-bone arm IK, 56→59 bridge methods, `ViewerTestBundle.kt`, Chrome V8 test).
- Android Kotlin `SocraticDebateStoreManager.kt`, `SocraticDebateDelegate.kt` (`val debate` on `MainScreenViewModel.kt < 1,550`), `SocraticDebateLauncherCard.kt` (Tab 6) & `SocraticDebateStageCard.kt` (floating A2UI overlay), `VrmWebViewViewport.kt`, Unity Mobile UaaL (`MiyukiViewportBackend.kt`, `UnityViewportBackend.kt`, `MiyukiMobileBridge.cs`, `MiyukiMobileBootstrap.cs`), and `SocraticDebateC1Test.kt`.
- Independent Phase 2 adversarial audit, fixes, full uncached `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`, and visual inspection via `read_file`.
