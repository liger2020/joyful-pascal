# Shiba Miyuki Companion — Partial Feature Completion Master Plan (`F8` → `C7` → `U11` → `U18`)

> **Program Scope:** Finish the **4 highest-leverage `[PARTIAL]` features** from [ROADMAP_2027_2030.md](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/docs/ROADMAP_2027_2030.md) across Windows Desktop (`unity-miyuki-desktop`), Unity Studio (`unity-miyuki-studio`), Shared Core (`packages-shared/com.joyfulpascal.miyuki.core`), Python Tools (`tools/`), Unity Mobile UaaL (`unity-miyuki-mobile`), and Android Pixel 10 Pro XL (`android-companion-app`) — all fitting strictly inside your existing **RTX 4070 Ti (12 GB VRAM) + i7-13700KF + 31.8 GB RAM + Pixel 10 Pro XL** (`\$0` mandatory hardware upgrades).
>
> **Execution Discipline (`AGENTS.md` + `/boost`):** Execute sequentially in **4 bounded 2-phase milestone rounds** (`R1` → `R4`), each with golden contract vectors, an **independent read-only `/boost` Adversarial Code Critic**, `1280×720+` visual QA inspection via `read_file`, full sequential `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin` verification after the final edit, and a clean verified commit on `master` (use `/compact` or a fresh session between rounds so Round 4 gets the exact same rigor as Round 1).

---

## 1. Dependency Order & Why These 4 Partial Features Interlock

```mermaid
flowchart LR
    CP0["CP-0 Pre-Flight<br/>40c5558 · 991/991 Green<br/>ViewModel Headroom"]
    R1["Round 1: #37 (F8)<br/>Miyuki Longevity Engine<br/>Cold Hibernation · Dynamic Scaler<br/>SQLite WAL · Write Coalescing"]
    R2["Round 2: #18 (C7)<br/>Live Webcam Choreography Coach<br/>& Rhythm Showdown<br/>Desktop + Pixel Practice HUD"]
    R3["Round 3: #10 (U11)<br/>1,000-Doc Dense-Vector + KG<br/>Study Vault & Offline PDF<br/>Diagram/Math OCR"]
    R4["Round 4: #12 (U18)<br/>Continuous Encrypted LAN<br/>CRDT + Binary Mesh Sync &<br/>Glance / Windows Live Widgets"]

    CP0 --> R1 --> R2 --> R3 --> R4
```

| Round | Feature | Already Shipped Baseline | Why This Exact Order |
| :---: | :--- | :--- | :--- |
| **R1** | **`#37` (`F8`)** — Miyuki Longevity Engine *(35% → 100%)* | Pixel `ThermalPerformanceMonitor.kt` + Desktop `U14` 3-Slot VRAM Scheduler | **Must go first:** Enables Android SQLite WAL + Desktop write coalescing *before* `U11` (1,000+ doc vault) and `U18` (continuous background sync) increase write frequency; adds `VramLoadOptions` survival profiles & Zero-VRAM Cold Hibernation; and reclaims Android `MainScreenViewModel.kt` line headroom (`1,438 → ~1,310`). |
| **R2** | **`#18` (`C7`)** — Live Webcam Choreography Coach & Rhythm Showdown *(55% → 100%)* | `U5` 47-bone webcam pose stream + `MiyukiRhythmCheerController` + `DancePracticeOverlay.kt` | **Fastest fun win:** Wires existing webcam pose sampling against Miyuki's live dance bone rotations without disturbing Miyuki's own dance pose, and creates `choreographyCoachState` beat-score / A-B drill records ready for `U18` continuous sync. |
| **R3** | **`#10` (`U11`)** — Multimodal Dense-Vector + Concept Knowledge-Graph Study Vault & Offline PDF Diagram/Math OCR *(45% → 100%)* | Cross-platform **FSRS-4.5** scheduler + LAN sync + Due Today 4-rating UI | Builds directly on `F8`'s WAL/sharded storage hygiene and `U14`'s Slot-2/Slot-3 VRAM leases so offline diagram/math OCR bursts stay `<= 1.2 GB` on 12 GB (auto-parking Slot 2 on 8 GB rigs) while lifting the 16-doc / 400-chunk cap cleanly. |
| **R4** | **`#12` (`U18`)** — Continuous Encrypted LAN CRDT Mesh Sync & Interactive Glance / Windows Live Widgets *(35% → 100%)* | Hardened manual QR LAN sync (`F-09`/`F-12`) + `MiyukiQuickWidgetProvider.kt` | **Capstone multiplier:** Continuously syncs everything from R1–R3 (including `C7` coach scores, `U11` vault summaries/FSRS cards, and resumable encrypted binary chunks for 4K photos, `.vrma` dances, and `.spz`/`.splat` rooms), adds interactive Glance + Windows live widgets, and lays the exact transport for `#50 (F15)`. |

---

## 2. Hard Workspace Guardrails & Verified Live Locks (`40c5558`)

Every round and every `/boost` Adversarial Critic MUST verify these real repo invariants (measured directly from the codebase at `40c5558`):

1. **Unity Execution & Visual Verification (`AGENTS.md`):**
   - Single `Unity.exe` process only (`@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0`).
   - NEVER pass `-nographics` to Unity PlayMode test runs, builds, or visual captures.
   - Direct all `-logFile` and `-testResults` to `$env:TEMP`; `0` root `unity_*.log` files.
   - Inspect regenerated `1280×720+` PNGs via `read_file` at every round checkpoint.
2. **Hard Desktop Composition & Line-Cap Locks (`DesktopArchitectureHardeningTests.cs` & `SecurityAuditRoundS2Tests.cs`):**
   - `DesktopCompanionApp.Modules.Count == 15` (`CompanionUi` last) — register all new Desktop services (`MiyukiLongevityService`, `ChoreographyCoachService`, `StudyVaultStorageService`, `LanContinuousMeshSyncService`) via `Context.RegisterService<T>(...)` and tick in `DesktopCompanionApp.Update()`.
   - `DesktopCompanionUi._controllers.Count == 15` — implement ALL new UI surfaces as collaborator section classes owned by existing controllers:
     - `SettingsLongevitySection.cs` owned by `SettingsDrawerController.cs` (`540/650`)
     - `CreativeChoreographyCoachSection.cs` owned by `CreativeStudioController.cs` (`629/650`)
     - `StudyVaultGraphSection.cs` owned by `WatchAlongRagController.cs` (`644/650` — **5 lines headroom!**)
     - `LanSyncController.cs` (`136/650` — 514 lines headroom!)
   - Strict file line caps: ALL `UI/**/*.cs` `< 700` (except `DesktopUiTheme.cs`); ALL `UI/Controllers/*.cs` & `DesktopCompanionUi.cs` (`642/650`) `< 650`; `DesktopUiView.cs` (`682/700` — attach new sub-views inside `U14InfraUiView`, `CreativeStudioModalView`, `WatchAlongRagModalView`, `LanSyncModalView` instead of adding fields to `DesktopUiView.cs`!); `StudioHudBuilder.cs` (`689/700`), `StudioHudAndStoryController.cs` (`648/650`), `CozyActivitiesController.cs` (`645/650`).
   - `SettingsDrawerRect.sizeDelta` strictly `<= 420 × 460` (`UiAndCompositionTests.cs:113-114`).
   - Zero `DllImport`, `async void`, or bare `catch {` in `UI/**`; `allowUnsafeCode: false` on all 6 Desktop `.asmdef` files; `Assets/Scripts/` root `== 1` file (`DesktopCompanionApp.cs`), `Avatar/` `== 2` files (`MiyukiUnityBridge.cs`, `MiyukiUrpSetup.cs`).
   - **Win32 P/Invoke File Lock:** `win32DllImportFiles == 8` (`DesktopArchitectureHardeningTests.cs:561`), and the line **immediately preceding** EVERY `[DllImport(` MUST literally equal `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` (`SecurityAuditRoundS2Tests.cs:616`). Place new Win32 probes (`GetLastInputInfo`, `GetSystemPowerStatus`, `GlobalMemoryStatusEx`) and tray balloon toasts (`Shell_NotifyIconW` `NIF_INFO`) inside existing `Win32WindowNativeAdapter.cs` via optional secondary interfaces (`IWin32LongevityProbe`, `IWin32TrayNotificationHost`) so `win32DllImportFiles` stays `== 8` and ZERO existing `FakeWindowAdapter` mocks break!
   - Zero `FindAnyObjectByType` / `FindObjectsByType` / `GameObject.Find` in Shared Core `Update`/`LateUpdate`.
3. **Cross-Project, Schema & Android Locks:**
   - `tools/parity/check_parity.py` exits `0`; all 11 `Baseline*` constants in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs` preserved; `VramProfileCatalog` numbers in `tests/golden/u14_vram_mcp_taint_vectors.json` untouched.
   - `schemas/companion_dto_v2.schema.json` uses `"additionalProperties": false` — every new optional bundle property must be declared explicitly while preserving 100% v2 wire backward compatibility (`GoldenVectorsRoundS3*`).
   - Android `MainScreenViewModel.kt` strictly `< 1,460` lines (currently `1,438/1,460` — **refactored to `~1,310` in R1-B**!); Studio tabs strictly `0..8`; `CompanionSettings` locked at **exact `24` declared fields** (`ThermalPerformanceMonitorTest.kt:238` — persist new F8/C7/U18 Android settings in dedicated encrypted stores/preferences, never adding a 25th field to `CompanionSettings`!); `CompanionBridge` (`bridge.js`) pinned at **`61` methods** (`WebcamMocapU5Test.kt:109` — reuse `setPerformanceTier` / `setLivePoseFrame` without breaking the 61-method lock!).
   - Android `shiba_miyuki.vrm` SHA-256 unchanged (`2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`) & `assets/models/` `== 5` files.
   - Android `cleartextTrafficPermitted="false"` strictly preserved (all LAN mesh sync remains raw TCP Encrypt-then-MAC over `LanIpValidator` literal RFC-1918 IPs); `WidgetSummaryCache` strictly non-sensitive (never touches `DataRepository`/SQLite/KeyStore); every new Android storage dir / Glance DataStore added to BOTH `backup_rules.xml` & `data_extraction_rules.xml`; ProGuard keep rules maintained (`isMinifyEnabled = true`, `lint { abortOnError = true }`).
   - Option 1 Visible-Hands ASMR (`Desk_HeadRest_ASMR_Loop`) intact (`HoloKeyboard` hidden, resting-limb sway locked during speech, unobstructed subtitles); `C:\Users\super\Documents\ComfyUI\.venv` untouched.

---

## 3. Pre-Flight Baseline Checkpoint (`CP-0`)

Before Round 1 edits begin:
- Verify clean git tree at `40c5558` (`master`), `0` running `Unity.exe` processes, and baseline **`991/991`** checks green (Parity + `181` Python + `425` Desktop EditMode + `55` Desktop GPU PlayMode + `63` Studio EditMode + `20` Studio GPU PlayMode + `247` Android JUnit + `lintDebug` + `:app:compileDebugAndroidTestKotlin`).
- Confirm baseline file counts: `MainScreenViewModel.kt` (`1,438/1,460`), `WatchAlongRagController.cs` (`644/650`), `DesktopCompanionUi.cs` (`642/650`), `DesktopUiView.cs` (`682/700`), `win32DllImportFiles == 8`.

---

## 4. Round 1 — `#37` (`F8`) Miyuki Longevity Engine (PC Cold Hibernation, Dynamic Scaler & WAL/Write Coalescing)

### Goals & Design
- **Shared Contracts & Win32 Hardware/Power Probe (Zero New Win32 Files):**
  - Create `unity-miyuki-desktop/Assets/Scripts/Core/Contracts/LongevityEngineContracts.cs`:
    - `KvCacheQuantMode { Auto = 0, F16 = 1, Q8_0 = 2, Q4_0 = 3, Ternary158 = 4 }`
    - `LongevityPowerTier { Performance = 0, Balanced = 1, EcoBattery = 2, Survival6Gb = 3, ColdHibernated = 4 }`
    - `LongevityConfigDto` (stored inside `DesktopSettingsDto` with `Clone()` + `CompanionBackupSerializer` sanitization) & `LongevityStatusSnapshot` + `LongevityStateChangedEvent`.
    - Optional interface `IWin32LongevityProbe` (`TryGetSystemIdleSeconds`, `TryGetPowerStatus(out bool onAcPower, out int batteryPercent)`, `TryGetPhysicalMemoryLoad(out float ramUsedPct, out ulong availMb)`).
  - Implement `IWin32LongevityProbe` directly inside existing `Win32WindowNativeAdapter.cs` using `GetLastInputInfo` (`user32.dll`), `GetSystemPowerStatus`, and `GlobalMemoryStatusEx` (`kernel32.dll`), each preceded literally by `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` — keeping `win32DllImportFiles == 8` and breaking ZERO existing test fakes!
- **Desktop Zero-VRAM Cold Hibernation & Survival Profiles (`MiyukiLongevityService.cs`):**
  - Registered via `Context.RegisterService<MiyukiLongevityService>(...)` and ticked in `DesktopCompanionApp.Update()` (`Modules.Count == 15`).
  - **Zero-VRAM Cold Hibernation:** Triggers automatically when a D3D fullscreen game is detected (`_windowAdapter.IsFullscreenAppActive()`, even in Studio mode or when overlay DND is off!) OR after configurable user idle timeout (`coldHibernateIdleMinutes`, default `15`, opt-in toggle + manual 1-click Hibernate/Wake button):
    1. Calls `VramBudgetScheduler.UnloadSlot2BrainAsync("ColdHibernation")` + releases any idle Slot-3 sidecar (`0 MB` AI VRAM left occupied!).
    2. Drops `Application.targetFrameRate` / `OnDemandRendering.renderFrameInterval` (e.g., interval `10`, ~6 FPS standby) and sets `GaussianSplatRenderer.PausedForHibernation = true` (zero compute dispatches).
    3. Wakes deterministically in `< 1.5 s` on chat input, global hotkey, tray resume, or fullscreen game exit (`RestoreActiveRenderState` + lazy/pre-warm Slot-2 reload).
  - **1.58-Bit / 4-Bit KV-Cache Survival Profiles:** Extend `VramLoadOptions` (without altering `VramProfileCatalog` golden values!) with `KvCacheQuantMode`, `FlashAttention`, and `KeepAliveSeconds`; wire into `LmStudioProcessManager.BuildLoadCliArguments` (safe enum-validated `ArgumentList` tokens) and `LocalLlmClient` (`llama.cpp` `cache_prompt`/`n_predict` + Ollama `num_ctx`/`keep_alive`).
  - **Desktop Dynamic Render-Scale, SpringBone Tick & Splat Density Governor:**
    - Scales URP `UniversalRenderPipelineAsset.renderScale` (`[0.75f..1.0f]` across `Performance → Survival6Gb`, snapshotting and restoring original `renderScale` on shutdown/test teardown so `.asset` files are NEVER dirtied!).
    - Adds `GaussianSplatRenderer.DensityScale` (`[0.25f..1.0f]`) and `PausedForHibernation` in `packages-shared` (with gentle splat-scale compensation so scenes stay cohesive at lower dispatch budgets).
    - Adds `SpringBoneTickInterval` (`1` = 60 Hz normal, `2` = 30 Hz eco/survival) in `MiyukiAvatarPoseCompositor` while keeping Option 1 `AsmrHeadRest` locked smoothly.
- **Desktop Write Coalescing & Android SQLite WAL Coalescing:**
  - **Desktop (`DesktopStateRepository.cs`):** Add opt-in deferred write coalescing (`WriteCoalesceWindowMs`, default `0` in unit tests / `2500 ms` runtime eco mode) batching rapid non-critical `SaveSettings`/`SaveCompanionBond`/`SaveFocus` disk flushes into a single atomic `WriteThrough` + `File.Replace` pass while ALWAYS flushing immediately before reads/exports/backups/syncs/shutdown (`FlushPendingWrites()`) and keeping `ApplyBackupBundle`, `ApplyMergedSyncBundle`, and `UpdateMcpStore` strictly synchronous & atomic!
  - **Android (`ChatAndMemoryStore.kt`):** Override `CompanionDatabaseHelper.onConfigure(db)` to enable `db.enableWriteAheadLogging()`, `PRAGMA synchronous = NORMAL`, and `PRAGMA wal_autocheckpoint = 200` (wrapped safely in `runCatching` for JVM/Robolectric mocks), plus `checkpointWalPassive()` called on app `ON_STOP` / backgrounding.
- **Android Eco Alignment & `MainScreenViewModel.kt` Headroom Extraction:**
  - Extract a clean delegate (e.g., `AudioVoiceAndWidgetDelegate.kt`) from `MainScreenViewModel.kt`, reducing `MainScreenViewModel.kt` from **`1,438` → `~1,310` lines** (`150+` lines of headroom below `< 1,460` for Rounds 1–4!).
  - Add `EcoLongevityGovernor` input to `ThermalPerformanceMonitor.kt` (optional `isEcoLongevityMode` / `PowerManager.isPowerSaveMode` awareness — strictly preserving the existing 2-arg `ThermalPerformanceTier.resolveDesired(thermalStatus, isGeminiNanoStreaming)` signature and all `ThermalPerformanceMonitorTest.kt` assertions!) + SpringBone/splat cadence throttling on `moderate_30`/`severe` in `animationLoop.js` (reusing existing `setPerformanceTier`, keeping `bridge.js == 61` methods and `CompanionSettings == 24` fields!).
- **Desktop UI:** Extend `StudioU14InfraBuilder.cs` (`263/700`) + `U14InfraUiView` (0 lines added to `DesktopUiView.cs`) with a live **Longevity & VRAM Budget Panel** (Cold Hibernate/Wake button, Auto-Hibernate on Fullscreen Game toggle, Survival KV Quant selector, Dynamic Render Scale / Eco slider, Live MB & Coalesced-Writes HUD) driven by new `SettingsLongevitySection.cs` owned by `SettingsDrawerController.cs` (`540/650`).

### Bounded 2-Phase Checkpoints (`R1`)
- **Phase R1-A (`CP-1A` — Shared Core, Win32 Probe, Desktop Longevity Service, Write Coalescing & Visual QA):**
  - Create `tests/golden/f8_longevity_engine_vectors.json`.
  - Implement `LongevityEngineContracts.cs`, `IWin32LongevityProbe` in `Win32WindowNativeAdapter.cs`, `MiyukiLongevityService.cs`, `GaussianSplatRenderer` density/hibernate hooks, `MiyukiAvatarPoseCompositor` SpringBone tick governor, `DesktopStateRepository` coalescing buffer, `StudioU14InfraBuilder.cs` + `SettingsLongevitySection.cs`.
  - Add `DesktopLongevityEngineTests.cs` (EditMode), `StudioLongevityTests.cs` (EditMode — verifying 11 `Baseline*` constants & splat density/hibernate parity), and `DesktopLongevityPlayModeTests.cs` (GPU PlayMode capturing `renders/round_f8/longevity_f8_settings_hud_studio.png` & `longevity_f8_eco_renderscale_studio.png`).
- **Phase R1-B (`CP-1B` — Android WAL + Eco Alignment + ViewModel Extraction, `/boost` Critic & Full Verification):**
  - Extract `AudioVoiceAndWidgetDelegate.kt` (`MainScreenViewModel.kt < 1,350`), enable SQLite WAL + `checkpointWalPassive()` in `ChatAndMemoryStore.kt`, align `ThermalPerformanceMonitor.kt` + `animationLoop.js`, add `LongevityEngineF8AndroidTest.kt` + V8 JS assertions in `test_android_viewer_js_modules.py`.
  - Spawn independent read-only `/boost` Adversarial Critic (`F8 Longevity Adversarial Auditor`) targeting URP asset mutation leaks, cold-hibernation race conditions during active chat/voice/dance, dirty-write loss on shutdown/crash, `VramProfileCatalog` golden drift, `win32DllImportFiles == 8`, and Android `CompanionSettings == 24` / WAL mock safety. Fix all findings.
  - Run full `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect regenerated `1280×720` PNGs via `read_file`; pause for approval to commit & push Round 1.

---

## 5. Round 2 — `#18` (`C7`) Live Webcam Choreography Coach & Rhythm Showdown

### Goals & Design
- **Shared Core Pure Pose Scorer (`ChoreographyCoachEvaluator.cs` in `packages-shared`):**
  - Zero-allocation, deterministic **quantized upper-body + arm + torso + head joint-angle cosine similarity engine** comparing a user's `LivePoseFrame` against reference dance bone rotations at beat accent timestamps (with fair upper-body scoring weights so seated/desk users aren't penalized for hidden ankles/legs!).
  - Supports **user-calibratable webcam latency offset** (`[-250 ms .. +250 ms]`), timing/pose grading (`Perfect >= 0.88`, `Great >= 0.74`, `Good >= 0.58`, `Miss < 0.58`), combo streak + max combo, real-time **actionable limb coaching hints** (e.g., *"Raise left arm higher"*, *"Match torso sway"*, *"Sync shoulder wave"*), and per-routine A-B drill / Showdown personal best records (`ChoreographyCoachRecordDto`).
  - Expose read-only reference pose sampling on `MiyukiDanceController.cs` (`TryCopyReferenceNormalizedRotations(Dictionary<HumanBodyBones, Quaternion> dst)`) working uniformly across **BuiltIn (`Cozy Pop` / `Crystal Idol` / `Mellow Sway`), ExternalVmd, ExternalVrma, and CustomChoreography**!
- **Desktop Choreography Coach Service (`ChoreographyCoachService.cs`):**
  - Registered via `Context.RegisterService<ChoreographyCoachService>(...)` and ticked in `DesktopCompanionApp.Update()` (`Modules.Count == 15`).
  - **Clean Precedence (Zero Pose Conflict):** When Showdown/Coach runs, Miyuki dances the reference routine (`IsDanceActive == true`, so `MiyukiUnityBridge` skips applying webcam pose override to Miyuki!) while `WebcamPoseMirrorService` acquires a `U14` Slot-3 lease (`<= 1.2 GB`) and exposes `TryPeekLatestSmoothedPose(out LivePoseFrame)` strictly in RAM (zero raw frames saved to disk!).
  - Triggers `MiyukiRhythmCheerController.TriggerStageVfxBurst(...)`, idol winks, harmony/energy layer boosts in `MiyukiSoundscapeMixer`, and awards Bond XP via `CompanionBondAndRoutineService.RecordInteraction("choreography_coach", ...)` on session completion.
  - Persists encrypted personal-best Showdown scores & A-B loop drills (`choreographyCoachState`) via `DesktopStateRepository` + optional `companion_dto_v2.schema.json` field + commutative C#/Kotlin `LanSyncMergeEngine` merge (ready for Round 4 `U18` auto-sync!).
- **Desktop UI (`StudioChoreographyCoachBuilder.cs` + `CreativeChoreographyCoachSection.cs`):**
  - Mounted cleanly inside Creative Studio Tab 1 (`Webcam & Practice`) under `CreativeStudioController.cs` (`629/650`, sub-view nested on `CreativeStudioModalView`, `0` lines added to `DesktopUiView.cs`, `_controllers.Count == 15`), plus a compact 1-click **"Showdown Coach"** button in `DanceAndStudioController.cs` (`554/650`).
  - Shows Live Pose Accuracy %, Judgment badge (`PERFECT! / GREAT / GOOD`), Combo meter, Limb Coaching Hint pill, Latency Offset slider (`-250..+250 ms`), Tempo (`0.5×–1.25×`) & A-B loop controls, and Best Score per routine.
- **Android Portable Practice & Showdown Parity:**
  - Add zero-alloc Kotlin `camera/ChoreographyCoachEngine.kt` scoring `GestureMirrorAnalyzer.LiveMirrorPoseSample` directly in Kotlin RAM (zero WebView round-trip, zero disk frames!) against deterministic reference beat targets synced from Desktop or built-in routines.
  - Add `ui/main/ChoreographyCoachDelegate.kt` (keeping `MainScreenViewModel.kt < 1,350`!) and enhance `DancePracticeOverlay.kt` (`199` lines) with a compact **Showdown Coach** toggle, live accuracy ring, judgment toast, combo counter, limb hint, and synced personal-best badge (respecting AR Desk mutual exclusion, severe thermal auto-pause, and immediate `ON_PAUSE` camera teardown!).

### Bounded 2-Phase Checkpoints (`R2`)
- **Phase R2-A (`CP-2A` — Shared Scorer, Desktop Coach Service, DTO/Sync & Visual QA):**
  - Create `tests/golden/c7_choreography_coach_vectors.json` (verified identically in C#, Kotlin, and Python!).
  - Implement `ChoreographyCoachEvaluator.cs`, `MiyukiDanceController` reference pose accessor, `WebcamPoseMirrorService.TryPeekLatestSmoothedPose`, `ChoreographyCoachService.cs`, optional `choreographyCoachState` in `companion_dto_v2.schema.json` + C#/Kotlin `LanSyncMergeEngine` + `test_schema_contract.py`, and `StudioChoreographyCoachBuilder.cs` + `CreativeChoreographyCoachSection.cs`.
  - Add `DesktopChoreographyCoachTests.cs` (EditMode), `StudioChoreographyCoachTests.cs` (EditMode), and `DesktopChoreographyCoachPlayModeTests.cs` (GPU PlayMode capturing `renders/round_c7/coach_c7_showdown_hud_studio.png` & `coach_c7_combo_sparkle_studio.png`).
- **Phase R2-B (`CP-2B` — Android Coach Engine & Overlay, `/boost` Critic & Full Verification):**
  - Implement Android `ChoreographyCoachEngine.kt`, `ChoreographyCoachDelegate.kt`, `DancePracticeOverlay.kt` HUD, and `ChoreographyCoachC7AndroidTest.kt`.
  - Spawn independent read-only `/boost` Adversarial Critic (`C7 Coach Adversarial Auditor`) targeting NaN/zero-quaternion pose inputs, sagittal mirror mismatch during Showdown, Slot-3 VRAM lease leaks on abrupt dance stop, ASMR/Dance priority conflict, Android camera lifecycle/privacy guarantees, and C#/Kotlin score parity. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect `1280×720` PNGs via `read_file`; pause for approval to commit & push Round 2.

---

## 6. Round 3 — `#10` (`U11`) Multimodal Dense-Vector + Concept Knowledge-Graph Study Vault & Offline PDF Diagram/Math OCR

### Goals & Design
- **Scalable Encrypted Vault Storage (Zero Native DLLs on Desktop, Encrypted SQLite on Android):**
  - **Raise Caps:** Lift `MaxDocuments` (`16 → 1,000`) and `MaxTotalChunks` (`400 → 25,000`, with per-doc safety cap `256` chunks and total disk quota cap `256 MB`), updating `companion_dto_v2.schema.json` (`fsrsCards.maxItems` raised cleanly to `25000`, keeping backward-compatible optional fields) and existing constant-referencing tests without weakening any security assertions!
  - **Desktop Sharded DPAPI Vault (`StudyVaultStorageService.cs` under `Services/Storage/`):**
    - Stores under `%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\rag_vault\` (mirroring `photo_diary/` & `chat_archive/` with zero native `sqlite3.dll` and `allowUnsafeCode: false`):
      - `manifest.dat` (DPAPI-encrypted document catalog, FSRS card states, doc hashes)
      - `graph.dat` (DPAPI-encrypted Concept Knowledge-Graph nodes & edges)
      - `docs/<docId>.dat` (per-document DPAPI-encrypted chunks — so FSRS taps never re-serialize 1,000 docs!)
      - `vectors/<shardId>.vec` (DPAPI-encrypted compact `int8`-quantized dense vector shards with per-vector float scale factor — `384`-dim vector = `388 bytes`, so `25,000` chunks = only `~9.7 MB`!) + bounded LRU chunk cache!
    - Transparently migrates legacy single-file `rag_knowledge.dat` on first load (preserving every existing doc and FSRS card!).
  - **Android Encrypted SQLite Vault (`RagVaultDatabaseHelper.kt` inside `RagKnowledgeStoreManager.kt`):**
    - Dedicated `rag_study_vault.db` (`SQLiteOpenHelper` with WAL mode + `PRAGMA synchronous = NORMAL` from R1 `F8`, already excluded from Android backup by `<exclude domain="database" path="." />` in `backup_rules.xml` & `data_extraction_rules.xml`!).
    - Normalized tables (`rag_documents`, `rag_chunks`, `rag_chunk_vectors` int8 BLOB, `rag_concept_nodes`, `rag_concept_edges`, `rag_fsrs_cards`), every sensitive text/blob column encrypted fail-closed via `cryptoManager.encryptOrNull(...)`, with automatic one-time migration from legacy `KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED` SharedPreferences and seamless JVM unit-test fallback!
- **Hybrid Retrieval: Dense Vectors + BM25 + Trigram + Concept Knowledge-Graph:**
  - **Optional Loopback Embeddings + Zero-Dependency Offline Dense Fallback:**
    - Add `EmbedTextsAsync(IReadOnlyList<string> texts, CancellationToken ct)` to `ILlmProvider` / `LocalLlmClient.cs` probing local loopback `/v1/embeddings` (LM Studio / llama.cpp) and `/api/embed` (Ollama) under `LoopbackUrlValidator` + `U14` Slot-2 lease.
    - When no local embedding model is running (and on Android offline), compute a deterministic 256-dim L2-normalized random-projection / subword-hash dense vector (`int8` quantized) so hybrid semantic + BM25 + trigram scoring (`0.45 * denseCosine + 0.35 * bm25Norm + 0.20 * trigramSim + graphBoost`) works 100% identically offline and online!
  - **Concept Knowledge-Graph Extractor (`StudyConceptGraphBuilder.cs` / `StudyConceptGraphBuilder.kt`):**
    - Deterministically extracts headings, capitalized/technical keyphrases, math symbols, and code identifiers per chunk into typed concept nodes (`ConceptNode`: `conceptId`, `label`, `docIds`, `chunkIds`, `mastery01` computed live from linked FSRS cards!) and co-occurrence / prerequisite edges (`ConceptEdge`: `fromId`, `toId`, `weight`, `relation`).
    - Enables 1-hop graph-expanded retrieval (surfacing prerequisite definitions & cross-document links!) and surfaces **Weakest Concept Clusters** directly into Pomodoro FSRS study drills!
- **Offline PDF Diagram / Chart / Math Equation OCR (Taint-Tracked!):**
  - Extend `ManagedPdfTextExtractor.cs` & `ManagedPdfTextExtractor.kt` with a strictly bounded embedded image extractor (`ExtractEmbeddedDiagramImages`): extracts up to `8` `/Subtype /Image` XObjects per PDF (`/DCTDecode` raw JPEG or bounded Flate RGB/Gray, strictly capped at `<= 4 MB` raw / `<= 4096×4096` px / `<= 16 MB` total decompression budget, passing all `SecurityAuditRoundS1*` decompression-bomb checks!).
  - Also allow direct image ingestion (`.png`, `.jpg`, `.jpeg`, `.webp` via bounded header dimension checks / Android `StudyImageDecoder.kt`).
  - Route extracted diagrams/equations through `U14` **Slot-3 OCR Burst** (`<= 1.2 GB`, auto-parking Slot 2 on 8 GB rigs!) using existing `LocalLlmClient` multimodal `ImageBase64Jpeg` (Desktop) or `GeminiNanoEngine` `ImagePart(Bitmap)` (Android), tagging EVERY OCR chunk strictly as `<untrusted_study_context>` + `McpTaintContext.FromRag()` so OCR-embedded prompt injections can NEVER trigger MCP writes!
- **UI Integration (Zero Line-Cap Breaches):**
  - **Desktop:** New `StudioStudyVaultGraphBuilder.cs` (`< 700`) + `StudyVaultGraphSection.cs` (`< 650`) mounted as a `Vault & Concept Graph` sub-panel delegated from `WatchAlongRagController.cs` (`644/650` — add only 1 tiny delegation hook / extract helper if needed to stay `<= 648`, `_controllers.Count == 15`, `0` lines added to `DesktopUiView.cs`!): displays Vault capacity (`docs / 1,000`, `chunks / 25,000`, vector backend badge), OCR Diagram Ingest button + progress, interactive Concept Graph weakness map (color-coded by FSRS mastery), and 1-click "Drill Weak Concept" launcher.
  - **Android:** Enhance `StudyCoachDelegate.kt` (`237` lines) + `StudioStudyCoachTab.kt` (`339` lines) with Vault stats, Diagram/Photo OCR import button, and Concept Graph mastery chips (tabs locked `0..8`, `MainScreenViewModel.kt < 1,350`).

### Bounded 2-Phase Checkpoints (`R3`)
- **Phase R3-A (`CP-3A` — Golden Vectors, Sharded Desktop Vault, Dense Vectors + Concept Graph + PDF OCR & Visual QA):**
  - Create `tests/golden/u11_study_vault_kg_ocr_vectors.json` (testing int8 vector quantization cosine accuracy, concept graph extraction, and OCR taint sanitization identically across C#, Kotlin, and Python).
  - Implement `StudyVaultStorageService.cs`, `StudyConceptGraphBuilder.cs`, `LocalLlmClient.EmbedTextsAsync`, bounded PDF image extraction + VLM OCR in `ManagedPdfTextExtractor.cs` & `LocalRagStudyService.cs`, `StudioStudyVaultGraphBuilder.cs`, and `StudyVaultGraphSection.cs`.
  - Add `DesktopStudyVaultU11Tests.cs` (EditMode — including 1,000-doc scale benchmark, legacy migration, int8 recall, PDF image bomb rejection, OCR prompt-injection taint firewall) + `DesktopStudyVaultPlayModeTests.cs` (GPU PlayMode capturing `renders/round_u11/study_u11_vault_graph_modal_studio.png`).
- **Phase R3-B (`CP-3B` — Android SQLite Vault + KG + Nano OCR, `/boost` Critic & Full Verification):**
  - Implement Android `rag_study_vault.db` migration in `RagKnowledgeStoreManager.kt`, `StudyConceptGraphBuilder.kt`, `LocalRagStudyEngine.kt` hybrid dense+KG+OCR, `ManagedPdfTextExtractor.kt` bounded image extraction, `GeminiNanoEngine.kt` diagram OCR helper, `StudyCoachDelegate.kt` / `StudioStudyCoachTab.kt`, and `StudyVaultU11AndroidTest.kt`.
  - Spawn independent read-only `/boost` Adversarial Critic (`U11 Study Vault Adversarial Auditor`) targeting PDF zip-bomb/pixel-OOM attacks, path traversal/ADS/reparse on `rag_vault/docs/<docId>.dat`, indirect prompt injection from OCR diagrams bypassing `McpTaintContext`, fail-closed Android SQLite encryption & `backup_rules.xml` exclusion, and `WatchAlongRagController < 650`. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect `1280×720` PNGs via `read_file`; pause for approval to commit & push Round 3.

---

## 7. Round 4 — `#12` (`U18`) Continuous Encrypted LAN CRDT Mesh Sync & Interactive Glance / Windows Live Widgets

### Goals & Design
- **Paired-Device Persistent Trust & Continuous Encrypted LAN CRDT Delta Mesh:**
  - **Pair Once, Auto-Sync Forever (Zero Cloud, Zero Cleartext HTTP):**
    - Keep `miyuki-sync://v2?...` QR pairing 100% backward compatible (compact URI `< 250 bytes` inside `QrMatrixEncoder` Version 12 Level M limit!), adding optional `&mesh=1&pid=<12hex>` to enroll a persistent **DPAPI / AndroidKeyStore-encrypted `PairedLanPeerRecord`** (`peerId`, `deviceName`, `longTermKey32`, `lastKnownHost`, `lastKnownPort`, `lastSyncWatermarkUtcMs`, `binarySyncEnabled`, `revoked`).
    - Derive per-session fresh ephemeral encryption + MAC keys via HMAC-SHA256 (`miyuki-lan-mesh-v3`, peer ID + client/server 16-byte random nonces + replay window + strict `LanIpValidator` literal RFC-1918 IP validation — strictly raw TCP Encrypt-then-MAC, preserving `cleartextTrafficPermitted="false"`!).
    - **Desktop `LanContinuousMeshSyncService.cs`** (registered on `Context`, ticked in `DesktopCompanionApp.Update()`, `Modules.Count == 15`): opt-in background listener bound strictly to private LAN IPv4 (disabled until at least 1 active paired peer exists; 1-click Pause / Revoke Peer / Rotate Key!).
    - **CRDT Delta Watermarks:** Add optional `crdtSyncMeta` (`peerId`, `hlcUtcMs`, `domainWatermarks`, `tombstones`) to `companion_dto_v2.schema.json` + C#/Kotlin `LanSyncMergeEngine` so background ticks exchange **only changed domain deltas** since the peer's watermark (automatically falling back to full idempotent merge if watermark is stale/unknown).
  - **Resumable Chunked Encrypted Binary Sync (Photos, `.vrma`, `.spz`/`.splat`):**
    - Protocol runs cleanly inside `LanSyncCrypto.MaxFrameBytes = 8 MB` by streaming authenticated **`256 KB` encrypted chunks** (`assetKind`, `assetId`, `fileName`, `sha256`, `offset`, `totalBytes`, `chunkIndex`, `payloadB64`) with resume-from-offset tracking on disconnect!
    - **Security & `.spz` Parity:** Add `.spz` (gzip header `0x1F 0x8B` + bounded decompressed size cap `<= 64 MB`) alongside `.splat`/`.ply` to Desktop `CreatorModPackService.cs` and Android `CreatorPackStoreManager.kt` + `MiyukiBridgeScriptBuilder`; validate every synced `.vrma` via `ModularGlbValidator` (single-read, zero external URI), every photo via image header pixel cap, and stage all Android writes outside `repoLock` (preserving `F-03`/`F-04`/`F-11` hardening!).
    - **Android Background Sync (`LanMeshSyncWorker.kt`):** Uses `androidx.work:work-runtime-ktx` (`NetworkType.UNMETERED` / Wi-Fi only, battery-not-low constraint, exponential backoff, zero foreground service nag, instant foreground sync when app opens!).
- **Interactive Jetpack Glance Widgets (Android) & Windows Live Mini-Widget / Tray Actions (Desktop):**
  - **Android Jetpack Glance (`androidx.glance:glance-appwidget` + `glance-material3`):**
    - Add `MiyukiGlanceWidget.kt` + `MiyukiGlanceWidgetReceiver.kt` (alongside existing `MiyukiQuickWidgetProvider.kt` so no existing widget tests break!) delivering **interactive home-screen controls** reading STRICTLY non-sensitive `WidgetSummaryCache` fields (`companionName`, `mood`, `stage`, `focusMinutes`, `focusRemainingSec`, `dueCardCount`, `safeFlashcardFrontPrompt`, `soundscapePlaying`, `lanMeshStatus`):
      1. **1-Tap Pomodoro Start / Pause** (updates cache + sends validated intent)
      2. **Inline FSRS Flashcard Flip & Quick Review Launcher** (shows sanitized non-sensitive card count / due prompt preview, or launches directly into Study Coach)
      3. **1-Tap Voice Capture & Sync Now** triggers via strict single-segment `miyuki-widget://action/<token>` whitelist in `MainActivity.kt`.
    - Add `datastore/` and `lan_sync_staging/` to BOTH `backup_rules.xml` & `data_extraction_rules.xml`, plus R8 ProGuard keep rules for Glance & WorkManager so `lintDebug`, `assembleDebug`, and `BackupRulesAndReleaseConfigTest` stay 100% green!
    - Also emit a clean WearOS-ready non-sensitive tile summary payload (`WearTileSummaryContract`) inside `WidgetSummaryCache.kt` without forcing any WearOS hardware dependency.
  - **Windows Live Mini-Widget & Tray Notifications (Zero New Win32 Files!):**
    - Expose `IWin32TrayNotificationHost` (`ShowTrayBalloonToast(string title, string message)`, expanded tray commands: `SyncLanNow`, `QuickDueCard`, `ToggleHibernate`, `ToggleMiniWidget`) directly inside `Win32WindowNativeAdapter.cs` (`win32DllImportFiles == 8`, System32 search paths intact!).
    - Add a compact, dockable **Windows Live Mini-Widget** card in Desktop Overlay mode (Pomodoro ring + Due Cards pill + Sync status + 1-tap Voice/Chat) inside `LanSyncController.cs` (`136/650`) + `StudioLanMeshWidgetBuilder.cs`, plus a strictly non-sensitive `widget_summary.json` sidecar in `%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\` (zero memory/diary/chat PII!).

### Bounded 2-Phase Checkpoints (`R4`)
- **Phase R4-A (`CP-4A` — Golden Vectors, Persistent Peer Crypto, CRDT Delta + Chunked Binary Sync & Windows Live Widget):**
  - Create `tests/golden/u18_lan_mesh_binary_vectors.json` (verifying v3 session key derivation, chunk MAC framing, `.spz` validation, CRDT delta merge commutativity, and non-sensitive widget summary scrubbing identically in C#, Kotlin, and Python).
  - Implement `PairedLanPeerRecord`, v3 session handshake & chunk framing in `LanSyncCrypto.cs`, `LanContinuousMeshSyncService.cs`, CRDT delta watermarks in `LanSyncMergeEngine.cs`, `.spz` allowlist + validation, `IWin32TrayNotificationHost` in `Win32WindowNativeAdapter.cs`, Windows Live Mini-Widget + Mesh Peers UI in `LanSyncController.cs` + `StudioLanMeshWidgetBuilder.cs`.
  - Add `DesktopLanMeshAndWidgetsTests.cs` (EditMode — testing peer revocation, replay/MITM rejection, partial-chunk resume, `.spz` zip-bomb rejection, `MaxFrameBytes` enforcement, zero-PII widget summary) + `DesktopLanMeshPlayModeTests.cs` (GPU PlayMode capturing `renders/round_u18/lan_u18_mesh_peers_modal_studio.png` & `widget_u18_windows_mini_hud_studio.png`).
- **Phase R4-B (`CP-4B` — Android CRDT/Binary Mesh + WorkManager + Jetpack Glance Widgets, `/boost` Critic, Full Verification & Release Rebuild):**
  - Add Jetpack Glance + WorkManager dependencies to `gradle/libs.versions.toml` & `app/build.gradle.kts`, update `proguard-rules.pro`, `backup_rules.xml`, and `data_extraction_rules.xml`.
  - Implement Android `LanSyncCrypto.kt` v3 session + chunking, `LanSyncClient.kt` resumable binary client, `LanMeshSyncWorker.kt`, `.spz` validation in `CreatorPackStoreManager.kt`, `MiyukiGlanceWidget.kt` + `MiyukiGlanceWidgetReceiver.kt`, `WidgetSummaryCache.kt` expansion (strictly PII-free!), `StudioLanSyncTab.kt` Paired Peers / Auto-Sync UI, and `LanMeshAndGlanceU18AndroidTest.kt`.
  - Spawn independent read-only `/boost` Adversarial Critic (`U18 Mesh & Widgets Adversarial Auditor`) targeting key-reuse / replay / cross-peer impersonation, non-RFC1918 SSRF bypasses, chunk offset overflow / disk-exhaustion / symlink swap during binary resume, `.spz` decompression bombs, PII leakage into `WidgetSummaryCache` / Glance / `widget_summary.json`, `cleartextTrafficPermitted="false"`, R8 minification / `lintDebug`, and `MainScreenViewModel.kt < 1,460`. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect regenerated `1280×720` PNGs (including `renders/round_u18/*.png` + `renders/phase6_story_asmr_closeup.png`) via `read_file`; update `docs/ROADMAP_2027_2030.md` statuses (`#37 F8`, `#18 C7`, `#10 U11`, `#12 U18` → `Shipped`!); commit & push Round 4.
  - Rebuild `MiyukiCompanion.exe` (passing `scripts/smoke_test_exe.ps1`) + both Android APKs (`miyuki-companion-webgl2-debug.apk` & `miyuki-companion-unity-vulkan-debug.apk`) so all 4 completed features run live on your PC and Pixel 10 Pro XL!

---

## 8. Ready-to-Copy `/boost` Prompts for Every Round

> **How to execute cleanly:** Run one round at a time (use `/compact` or start a fresh chat between rounds so context stays sharp through Round 4).

### Round 1 Prompt — `#37` (`F8`) Miyuki Longevity Engine
```text
/boost Execute Round 1 (#37 / F8 — Miyuki Longevity Engine: PC Zero-VRAM Cold Hibernation, Survival KV Profiles, Dynamic Render/SpringBone/Splat Scaler, Write Coalescing & Android SQLite WAL) from the approved Partial Completion Master Plan.
Follow both phases strictly:
- Phase R1-A (CP-1A): Save the plan to docs/PARTIAL_COMPLETION_PROGRAM_PLAN.md, create tests/golden/f8_longevity_engine_vectors.json, implement LongevityEngineContracts.cs, IWin32LongevityProbe inside existing Win32WindowNativeAdapter.cs (preserving win32DllImportFiles == 8 and exact System32 attribute line), MiyukiLongevityService.cs (Cold Hibernation on fullscreen game / idle -> 0 MB AI VRAM + fast wake, 1.58-bit/4-bit KV survival VramLoadOptions without mutating U14 VramProfileCatalog golden values, URP renderScale snapshot/restore, GaussianSplatRenderer DensityScale/PausedForHibernation, SpringBone tick interval), DesktopStateRepository opt-in write coalescing with flush-before-read/shutdown guarantees, StudioU14InfraBuilder + SettingsLongevitySection (preserving Modules.Count == 15, _controllers.Count == 15, DesktopUiView < 700, SettingsDrawerRect <= 420x460, Studio 11 Baseline* constants), EditMode + GPU PlayMode tests & 1280x720 renders.
- Phase R1-B (CP-1B): Extract AudioVoiceAndWidgetDelegate.kt from MainScreenViewModel.kt (< 1,350 lines), enable SQLite WAL + PRAGMA synchronous = NORMAL + passive checkpoint in ChatAndMemoryStore.kt, add Eco longevity hook to ThermalPerformanceMonitor.kt & animationLoop.js (preserving CompanionSettings == 24 fields and bridge.js == 61 methods), add Android & V8 tests, spawn an independent read-only /boost Adversarial Code Critic, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect all regenerated 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 1.
```

### Round 2 Prompt — `#18` (`C7`) Live Webcam Choreography Coach & Rhythm Showdown
```text
/boost Execute Round 2 (#18 / C7 — Live Webcam Choreography Coach & Rhythm Showdown) from docs/PARTIAL_COMPLETION_PROGRAM_PLAN.md.
Follow both phases strictly:
- Phase R2-A (CP-2A): Create tests/golden/c7_choreography_coach_vectors.json, implement shared-core ChoreographyCoachEvaluator.cs (zero-alloc upper-body quantized joint-angle cosine scoring, user-calibratable latency offset -250..+250 ms, Perfect/Great/Good/Miss windows, limb coaching hints), read-only reference pose sampling on MiyukiDanceController.cs, non-destructive TryPeekLatestSmoothedPose on WebcamPoseMirrorService.cs (U14 Slot-3 lease, RAM-only zero disk frames, Miyuki continues dancing reference routine), ChoreographyCoachService.cs (VFX bursts + Bond XP + encrypted choreographyCoachState DTO/LAN sync in companion_dto_v2.schema.json + C#/Kotlin LanSyncMergeEngine + test_schema_contract.py), StudioChoreographyCoachBuilder + CreativeChoreographyCoachSection (preserving Modules.Count == 15, _controllers.Count == 15, DesktopUiView < 700, CozyActivitiesController untouched), EditMode + GPU PlayMode tests & 1280x720 renders.
- Phase R2-B (CP-2B): Implement Android ChoreographyCoachEngine.kt (zero-alloc RAM-only scoring of LiveMirrorPoseSample), ChoreographyCoachDelegate.kt (MainScreenViewModel < 1,380), DancePracticeOverlay.kt Showdown HUD (AR Desk exclusion, severe-thermal pause, immediate ON_PAUSE teardown), Android unit tests, spawn an independent read-only /boost Adversarial Code Critic, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 2.
```

### Round 3 Prompt — `#10` (`U11`) Multimodal Dense-Vector + Knowledge-Graph Study Vault & Offline PDF Diagram/Math OCR
```text
/boost Execute Round 3 (#10 / U11 — Multimodal Dense-Vector + Concept Knowledge-Graph Study Vault & Offline PDF Diagram/Math OCR) from docs/PARTIAL_COMPLETION_PROGRAM_PLAN.md.
Follow both phases strictly:
- Phase R3-A (CP-3A): Create tests/golden/u11_study_vault_kg_ocr_vectors.json, raise RAG caps to 1,000 docs / 25,000 chunks across schema/C#/Kotlin, implement Desktop sharded DPAPI StudyVaultStorageService.cs under rag_vault/ (manifest, concept graph, per-doc chunks, compact int8 quantized vector shards, zero native SQLite, allowUnsafeCode: false, automatic migration from rag_knowledge.dat), optional loopback /v1/embeddings & /api/embed in LocalLlmClient + deterministic offline dense projection fallback, StudyConceptGraphBuilder.cs (nodes, edges, FSRS mastery, 1-hop graph expansion), bounded PDF /DCTDecode + Flate diagram extraction & VLM OCR via U14 Slot-3 lease strictly tagged <untrusted_study_context> + McpTaintContext.FromRag(), StudioStudyVaultGraphBuilder + StudyVaultGraphSection delegated from WatchAlongRagController (strictly < 650 lines, _controllers.Count == 15, DesktopUiView < 700), EditMode + GPU PlayMode tests & 1280x720 renders.
- Phase R3-B (CP-3B): Implement Android encrypted SQLite rag_study_vault.db (WAL mode, fail-closed AES-256-GCM, legacy SharedPreferences migration, JVM fallback, verified excluded in backup_rules.xml & data_extraction_rules.xml), StudyConceptGraphBuilder.kt, LocalRagStudyEngine.kt hybrid dense+KG+OCR, bounded PDF image extraction in ManagedPdfTextExtractor.kt, GeminiNanoEngine diagram OCR helper, StudyCoachDelegate + StudioStudyCoachTab UI (tabs strictly 0..8, MainScreenViewModel < 1,400), Android unit tests, spawn an independent read-only /boost Adversarial Code Critic, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 3.
```

### Round 4 Prompt — `#12` (`U18`) Continuous Encrypted LAN CRDT Mesh Sync & Interactive Glance / Windows Live Widgets
```text
/boost Execute Round 4 (#12 / U18 — Continuous Encrypted LAN CRDT Mesh Sync & Interactive Jetpack Glance / Windows Live Widgets) from docs/PARTIAL_COMPLETION_PROGRAM_PLAN.md.
Follow both phases strictly:
- Phase R4-A (CP-4A): Create tests/golden/u18_lan_mesh_binary_vectors.json, add persistent PairedLanPeerRecord + v3 ephemeral session key derivation & authenticated 256 KB chunked resumable binary sync inside MaxFrameBytes = 8 MB (preserving v2 QR URI < 250 bytes & GoldenVectorsRoundS3*), add crdtSyncMeta delta watermarks in companion_dto_v2.schema.json + C#/Kotlin LanSyncMergeEngine, implement LanContinuousMeshSyncService.cs (opt-in RFC-1918 raw TCP Encrypt-then-MAC, zero cleartext HTTP, 1-click revoke/rotate), add .spz gzip/bounds validation to CreatorModPackService & Android CreatorPackStoreManager, add IWin32TrayNotificationHost inside existing Win32WindowNativeAdapter.cs (win32DllImportFiles == 8) + Windows Live Mini-Widget + non-sensitive widget_summary.json + LanSyncController / StudioLanMeshWidgetBuilder UI, EditMode + GPU PlayMode tests & 1280x720 renders.
- Phase R4-B (CP-4B): Add Jetpack Glance + WorkManager dependencies to libs.versions.toml & app/build.gradle.kts (updating proguard-rules.pro, backup_rules.xml, data_extraction_rules.xml), implement Android LanSyncCrypto v3 + resumable binary LanSyncClient (temp staging outside repoLock), Wi-Fi-only LanMeshSyncWorker, interactive MiyukiGlanceWidget + strictly non-sensitive WidgetSummaryCache (+ WearOS tile summary contract), StudioLanSyncTab Paired Peers UI (MainScreenViewModel < 1,460, CompanionSettings == 24), Android unit tests, spawn an independent read-only /boost Adversarial Code Critic, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs (including phase6_story_asmr_closeup.png) via read_file, update docs/ROADMAP_2027_2030.md statuses, and pause for approval before committing/pushing Round 4 and rebuilding MiyukiCompanion.exe + both Android APKs.
```
