# Shiba Miyuki Companion — Unified 4-Feature Master Implementation Plan (`U14` → `U5` → `U15` → `C8`)

> **Program Scope:** One cohesive architectural plan executing 4 high-impact roadmap features across Windows Desktop (`unity-miyuki-desktop`), Unity Studio (`unity-miyuki-studio`), Shared Core (`packages-shared/com.joyfulpascal.miyuki.core`), Python Mocap Tools (`tools/mocap/`), Unity Mobile UaaL (`unity-miyuki-mobile`), and Android Pixel 10 Pro XL (`android-companion-app`).
>
> **Execution Discipline (`AGENTS.md` + `/boost`):** Execute sequentially in **4 bounded 2-phase milestone rounds** (`R1` → `R4`), each with its own golden contract vectors, **independent `/boost` Adversarial Code Critic**, `1280×720+` visual QA render inspection via `read_file`, full sequential `scripts/verify_all.ps1` verification, and a clean verified commit on `master` (ideally using `/compact` or a fresh conversation per round so Round 4 gets the same depth as Round 1).

---

## 1. Dependency Order & Why These 4 Features Interlock

```mermaid
flowchart LR
    CP0["CP-0 Pre-Flight<br/>912/912 Green<br/>ViewModel Headroom"]
    R1["Round 1: #13 (U14)<br/>3-Slot VRAM Scheduler<br/>+ Pinned-RAM KV-Cache<br/>+ Taint-Tracked MCP 2.0"]
    R2["Round 2: #2 (U5)<br/>30-Finger & ARKit-52<br/>Webcam Mocap 2.0<br/>+ 2-Person Duet"]
    R3["Round 3: #4 (U15)<br/>Zero-Copy DX11/Spout2<br/>4K60 Alpha VCam 2.0<br/>+ Split Audio Stems"]
    R4["Round 4: #19 (C8)<br/>Living Memory Scrapbook<br/>& Anniversary Episodes<br/>(Desktop + Android)"]

    CP0 --> R1 --> R2 --> R3 --> R4
```

| Round | Feature | Roadmap Horizon | Key Cross-Feature Interlock |
| :---: | :--- | :---: | :--- |
| **R1** | **`#13` (`U14`)** — 3-Slot VRAM Budget Scheduler, Pinned-RAM KV-Cache & Taint-Tracked Local MCP 2.0 | Year 2 (Infra Foundation) | **Must go first:** Gives `U5` its Slot-3 transient GPU lease (`<=1.2 GB`), gives `C8` taint/redaction safety, and adds Android `MainScreenViewModel.kt` line-budget headroom (`1,523 → ~1,410`) via `LanSyncDelegate.kt`. |
| **R2** | **`#2` (`U5`)** — Live 30-Finger & ARKit-52 Webcam Mocap Mirror 2.0 (+ Offline 2-Person Duet) | Year 1 (5/6) | Plugs directly into `U14` Slot-3 VRAM lease and extends `U8`'s `FacialBlendArbiter` across all 23 speech ARKit-52 shapes vs. upper-face webcam tracking. |
| **R3** | **`#4` (`U15`)** — Zero-Copy Alpha Virtual Camera 2.0 (Spout2/DX11 & Split Audio Stems) | Year 1 (**6/6 Complete!**) | Broadcasts `U5`'s 30-finger + ARKit-52 mirrored poses at 4K60 straight alpha via zero-copy DX11 shared textures + isolated voice/singing/soundscape audio stems. |
| **R4** | **`#19` (`C8`)** — Living Memory Scrapbook & Anniversary Episodes | Year 2 (Story Finale) | Combines Memory Mind Map, Photo Diary, Focus Heatmap, Living Photo-Wall, and Story Arcs into user-editable, taint-safe playable 3D "Season Finale" episodes synced via DTO v2 across Desktop & Android. |

---

## 2. Hard Workspace Guardrails & Verified Architectural Locks

Every round and every `/boost` adversarial critic MUST enforce these live repo invariants (verified directly against `AGENTS.md`, `DesktopArchitectureHardeningTests.cs`, `tools/parity/check_parity.py`, and Android test suites):

1. **Single Unity Process Only:** Verify `@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0` before any Unity launch; NEVER pass `-nographics` to PlayMode tests or visual captures; direct all `-logFile` and `-testResults` to `$env:TEMP`; leave `0` root `unity_*.log` files.
2. **Hard Composition Locks (Desktop):**
   - `DesktopCompanionApp.Modules.Count == 15` (`CompanionUi` last) — register ALL new Desktop services via `Context.RegisterService(...)` and tick in `DesktopCompanionApp.Update()`. Never add a 16th `ICompanionModule`.
   - `DesktopCompanionUi._controllers.Count == 15` — implement new UI controls as collaborator section classes owned by existing controllers (`SettingsAiTabSection`, `MemoryAndMcpController`, `CreativeStudioController`, `CreativeBroadcastModPackSection`, `CreativePhotoDiarySection`), with nested view structs instead of adding fields to `DesktopUiView.cs` (`681/700`) or `DesktopCompanionUi.cs` (`640/650`).
   - Hard file line caps: `Assets/Scripts/UI/**/*.cs` `< 700` lines (except `DesktopUiTheme.cs`), `UI/Controllers/*.cs` & `DesktopCompanionUi.cs` `< 650` lines; `0` `DllImport`, `0` `async void`, `0` bare `catch {` in `UI/**`.
   - `Assets/Scripts/` root strictly `1` file (`DesktopCompanionApp.cs`); `Assets/Scripts/Avatar/` strictly `2` files (`MiyukiUnityBridge.cs`, `MiyukiUrpSetup.cs`); `allowUnsafeCode: false` on ALL 6 Desktop asmdefs.
   - Win32 P/Invoke strictly under `Assets/Scripts/Platform/Win32/` with `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` (currently `6` files asserted in `DesktopArchitectureHardeningTests.cs:561` — update intentionally only in Round 3 `U15` when adding System32 DX11/Spout2 & WASAPI adapters).
3. **Cross-Project & Mobile Locks:**
   - `tools/parity/check_parity.py` MUST exit `0` (shared core lives in `packages-shared/com.joyfulpascal.miyuki.core/`; zero duplicate same-name `.cs` files outside the 5 tracked pairs).
   - All `11` `Baseline*` constants in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs` remain untouched.
   - Android `android-companion-app/app/src/main/assets/models/` locked to **5 files**; `shiba_miyuki.vrm` SHA-256 locked to `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`.
   - Android `MainScreenViewModel.kt` strictly `< 1,550` lines (currently `1,523` — refactored down to `~1,410` in Round 1 `R1-B` via `LanSyncDelegate.kt`!) and Studio tabs strictly locked to **`0..8`** (`3` modes × `3` tabs).
   - Android `cleartextTrafficPermitted="false"`, zero raw webcam/screen/audio frames written to disk, Option 1 Visible-Hands ASMR (`Desk_HeadRest_ASMR_Loop`) intact (`HoloKeyboard` hidden, limb sway locked during speech, unobstructed subtitles).
   - `C:\Users\super\Documents\ComfyUI\.venv` strictly untouched.

---

## 3. Pre-Flight Baseline Checkpoint (`CP-0`)

Before Round 1 edits begin:
- Confirm clean git tree at `f8b886f` (`master`), `0` running `Unity.exe` processes, and baseline `912/912` checks green.
- Confirm current line counts of guarded files (`DesktopUiView.cs`: `681/700`, `DesktopCompanionUi.cs`: `640/650`, `StudioHudAndStoryController.cs`: `648/650`, `WatchAlongRagController.cs`: `644/650`, `MainScreenViewModel.kt`: `1,523/1,550`).

---

## 4. Round 1 — `#13` (`U14`) Serialized 8–12 GB VRAM Budget Scheduler, Pinned-RAM KV-Cache & Taint-Tracked Local MCP 2.0

### Goals & Design
- **Deterministic 3-Slot VRAM Orchestrator (`GpuVramBudgetScheduler.cs`):**
  - **Slot 1 — Permanent Render Reserve (`1.5–3.0 GB` on 12 GB / `1.3–2.2 GB` on 8 GB / `1.0–1.5 GB` on 6 GB):** Always locked for Unity URP 60 FPS; never evicted.
  - **Slot 2 — Unified Active Brain (Single-Flight LLM/VLM Lease):** Serializes all local LLM/VLM callers (`ChatDrawerController`, `WatchAlongVlmService`, `LocalRagStudyService`, `GroupChatDirectorService`, `TactileReactionService`, `SocraticDebateService`, `DoodleGuessActivityService`, `LivingPhotoWallService`, `MemoryDistillationService`) via priority-aware `AcquireBrainLeaseAsync(callerId, priority, estimatedVramMb, ct)` so background Watch-Along/Distillation never collides with foreground Chat/Debate.
  - **Slot 3 — Transient Burst Sidecar (Single Job at a Time):** Serializes heavy GPU sidecars (Webcam Mocap `U5`, Dance/Video Mocap extraction, heavy PDF OCR). On `<=8 GB` VRAM profiles, automatically parks Slot 2 to Pinned Host RAM (`UnloadModelAsync` / Ollama `keep_alive: 0`) before granting Slot 3 and restores Slot 2 cleanly on release.
- **Pinned-RAM Prefix KV-Cache Support:**
  - Extend `LmStudioProcessManager.cs` with `UnloadModelAsync(modelId, ct)` (`lms unload`), safe GPU-offload / context-length load flags, and `LlmChatRequest` / `LocalLlmClient.cs` with stable prompt-prefix slot tags (`cache_prompt: true`, `id_slot`, `n_keep` for llama.cpp; `keep_alive` & `num_ctx` for Ollama; deterministic prefix ordering for LM Studio) so persona switches (Miyuki ↔ Socratic Debate ↔ Study Coach) avoid full prefill stalls without duplicating VRAM.
- **Taint-Tracked Local MCP 2.0 + Dry-Run / Undo Journal:**
  - Introduce `ContextTaintLevel` (`Clean`, `UntrustedRagChunk`, `WatchAlongScreen`, `ExternalMcpOutput`, `ClipboardInput`) and `McpTaintContext` propagated through `LocalLlmClient`, `LocalMcpBridgeService`, and `PersonalAssistantActionService`.
  - **Taint Firewall Rule:** Any turn or tool invocation carrying untrusted taint **hard-blocks automatic writes** and forces explicit manual re-confirmation displaying the exact taint provenance banner; read-only tools downgrade `AllowReadOnly` → `AskBeforeRun` when triggered from untrusted cross-source chains.
  - **Dry-Run Diff & Undo Journal (`McpActionUndoJournal.cs`):** Every `ReadWrite` MCP tool (`notes.append_note`, calendar `.ics` append, assistant reminder/note mutations) first produces a structured `McpDryRunPreview` (target path/record + exact diff summary) and records a DPAPI-encrypted reversible undo entry (capped at `32` entries) with 1-click **Undo Last Write** (`RollbackEntryAsync`).
- **Android Parity + `MainScreenViewModel.kt` Headroom Extraction:**
  - Extract `LanSyncDelegate.kt` from `MainScreenViewModel.kt` (shrinking `MainScreenViewModel.kt` from `1,523` → `~1,410` lines, permanently clearing headroom for Rounds 1–4!).
  - Add `AssistantTaintAndUndoDelegate.kt` wiring prompt-injection taint badges, Dry-Run preview lines, and 1-click Undo for vault reminders/notes on `AssistantActionConfirmCard.kt` & Tab 2 (`StudioRigAndNanoTab.kt`), plus thermal/budget telemetry integration with `ThermalPerformanceMonitor.kt` and `GeminiNanoEngine.kt`.

### Bounded 2-Phase Checkpoints (`R1`)
- **Phase R1-A (`CP-1A` — Shared Contracts, Desktop Scheduler, MCP 2.0 & UI):**
  - Create `tests/golden/u14_vram_mcp_taint_vectors.json`.
  - Add `GpuVramBudgetScheduler.cs`, `McpTaintAndUndoModels.cs`, `McpActionUndoJournal.cs`; upgrade `LmStudioProcessManager.cs`, `LocalLlmClient.cs`, `LocalMcpBridgeService.cs`, `LocalMcpAdapters.cs`, `PersonalAssistantActionService.cs`, and register in `DesktopCompanionApp.cs` (`Modules.Count == 15`).
  - Add VRAM Slot Budget HUD meter + Dry-Run Preview & Undo Journal controls inside `SettingsAiTabSection.cs` / `MemoryAndMcpController.cs` / `StudioFeatureModalsBuilder.cs` (zero new controllers -> `_controllers.Count == 15`; `DesktopUiView.cs < 700`).
  - Add `DesktopVramSchedulerAndMcp2Tests.cs` (EditMode) + `DesktopVramMcpPlayModeTests.cs` (GPU PlayMode capturing `1280×720` renders under `renders/round_u14/vram_scheduler_settings_studio.png` & `mcp2_dryrun_taint_undo_studio.png`).
- **Phase R1-B (`CP-1B` — Android Parity, `/boost` Critic & Full Verification):**
  - Extract `LanSyncDelegate.kt`; add `AssistantTaintAndUndoDelegate.kt` + UI wiring + `U14VramAndMcpTaintTest.kt`.
  - Run independent read-only `/boost` Adversarial Critic (`U14 Adversarial Auditor`) targeting VRAM lease deadlocks, CTS cancellation races, taint bypasses, Undo path-traversal/symlink attacks, and Android ViewModel headroom. Fix all findings.
  - Run full `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect regenerated `1280×720` PNGs via `read_file`; commit & push Round 1.

---

## 5. Round 2 — `#2` (`U5`) Live 30-Finger & ARKit-52 Webcam Mocap Mirror 2.0 (+ Offline 2-Person Duet)

### Goals & Design
- **Python Live Streamer 2.0 (`tools/mocap/webcam_pose_streamer.py`):**
  - Expand `STREAMER_BONES` from **17 → 47 bones** (17 body + all **30 finger bones**: `Left/Right{Thumb,Index,Middle,Ring,Little}{Proximal,Intermediate,Distal}`) using RTMW3D-x 133 keypoints (L hand `91..111`, R hand `112..132`) reusing `clean_and_solve_motion.py`'s curl/splay/thumb-opposition math + confidence-gated rest decay.
  - Expand face stream from **4 → 52 canonical ARKit blendshape weights** (jaw, mouth smile/frown/pucker/funnel/stretch, brow inner/outer/down, eye blink/wide/squint/gaze, cheek puff/squint, nose sneer) from face keypoints `23..90` (plus optional lightweight ONNX blendshape head capped `<=1.2 GB` on 12 GB / `<=0.8 GB` on 8 GB).
  - Add **stance-foot contact locking** (eliminating floor float/skate during standing mirror).
  - Keep loopback UDP packet compact (`~3.5 KB << 16 KB`), strictly authenticated by `MIYUKI_WEBCAM_TOKEN` env var (`ConstantTimeEquals`), zero raw video frames written to disk.
- **Offline 2-Person Duet Extractor (`tools/mocap/`):**
  - Add `--duet` flag across `extract_video_pose3d.py` (dual `PrimaryPersonTracker` with cross-track IoU exclusion + single batched pose inference), `clean_and_solve_motion.py` (shared floor plane + anti-collision horizontal separation), `vrma_inject_expressions.py` (custom ARKit-52 expression tracks), and `video_to_vrma.py` (emits `<stem>_dancerA.vrma` + `<stem>_dancerB.vrma` + duet manifest JSON ready for `GroupDanceConfig` `"Duo"`).
- **Shared Core, Desktop & Studio Parity:**
  - Upgrade `LivePoseFrame` (`MiyukiCoreInterfaces.cs`) to 56-bone capacity + full ARKit-52 weight dictionary.
  - Extend `FacialBlendArbiter` (`SpeechArticulationEngine.cs`) to arbitrate all **23 lower-face ARKit-52 speech shapes** against webcam mouth/jaw (`CrossFadeSeconds = 0.12f`) while preserving webcam eye blink/gaze/brow + prosody max-blend.
  - Upgrade `MiyukiFacialExpressionController.cs` so live ARKit-52 weights drive Tier 1/2 native shapes (with post-VRM reapply) AND synthesize cleanly onto Tier 3 (`shiba_miyuki.vrm`) VRM10 presets + eye gaze + micro-expressions.
  - Upgrade `WebcamPoseMirrorService.cs`: acquire `U14` Slot-3 VRAM lease on start & release on stop; expand `SagittalSwapPairs` with all **15 L↔R finger pairs** + L↔R ARKit-52 expression swaps; parse all 52 ARKit weights in `UdpWebcamPoseProvider`.
  - Update BOTH `unity-miyuki-desktop/.../MiyukiUnityBridge.cs` and `unity-miyuki-studio/.../MiyukiUnityBridge.cs` (`check_parity.py` exit `0`) to reset finger bones cleanly when frames omit fingers and upon exiting live pose mirror!
- **Android Front-Camera Live Mirror & Three.js Viewer Parity:**
  - Upgrade `OnDeviceGestureMirrorController.kt` + `DancePracticeOverlay.kt` with an opt-in **Live Practice Mirror** toggle (strictly RAM-only Camera2 Y-plane landmarks/upper-body/expression tracking, mutually exclusive with `ArCameraPreview`, auto-paused on `performanceTier == "severe"`, immediate `ON_PAUSE` buffer wipe + teardown).
  - Expand `bridge.js` (`59 → 61` methods: `setLivePoseFrame(frameJson)`, `clearLivePose()`) + `vrmaPlayer.js` / `expressions.js` (driving 30 fingers + ARKit-52 / Tier-3 synthesis with `U8` lip-sync arbitration) + full Unity Mobile UaaL parity (`MiyukiViewportBackend.kt`, `UnityViewportBackend.kt`, `MiyukiMobileBridge.cs`, `MiyukiMobileBootstrap.cs`).

### Bounded 2-Phase Checkpoints (`R2`)
- **Phase R2-A (`CP-2A` — Python 30-Finger/ARKit-52/Duet, Shared Core, Desktop/Studio Parity & Visual QA):**
  - Create `tests/golden/u5_mocap_mirror_vectors.json`.
  - Upgrade `tools/mocap/*`, Shared Core (`MiyukiCoreInterfaces.cs`, `SpeechArticulationEngine.cs`, `MiyukiFacialExpressionController.cs`), `WebcamPoseMirrorService.cs`, Desktop & Studio `MiyukiUnityBridge.cs`, and Creative Studio Tab 1 UI (`StudioCreativeModeBuilder.cs` / `CreativeStudioController.cs`).
  - Add Python tests (`tests/python/test_mocap_u5_mirror_and_duet.py`) + Unity EditMode/PlayMode tests (`DesktopWebcamMocap2Tests.cs`, `StudioWebcamMocap2Tests.cs`, `DesktopWebcamMocap2PlayModeTests.cs` capturing `renders/round_u5/mocap_u5_finger_heart_arkit52_studio.png` & `mocap_u5_duet_stage_studio.png`).
- **Phase R2-B (`CP-2B` — Android Live Mirror, Three.js/UaaL Parity, `/boost` Critic & Full Verification):**
  - Wire Android `DancePracticeOverlay.kt`, `OnDeviceGestureMirrorController.kt`, `VrmWebViewViewport.kt`, `bridge.js` (`59 → 61`), `MiyukiMobileBridge.cs`/`MiyukiMobileBootstrap.cs`, V8 tests in `test_android_viewer_js_modules.py`, and `WebcamMocapU5Test.kt`.
  - Run independent read-only `/boost` Adversarial Critic (`U5 Mocap Adversarial Auditor`) targeting UDP auth/DoS bounds, finger-reset leaks, U5↔U8 face arbiter glitches, duet ID swaps, Android camera lifecycle/privacy leaks, and Slot-3 VRAM release. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect `1280×720` PNGs via `read_file`; commit & push Round 2.

---

## 6. Round 3 — `#4` (`U15`) Zero-Copy Alpha Virtual Camera 2.0 (Spout2/DX11 & Split Audio Stems)

### Goals & Design
- **Zero-Copy DX11 / Spout2 Straight-Alpha Virtual Camera (`<=4K60`):**
  - Define backend-agnostic `IVirtualCameraTextureSink` & `IAudioStemRouter` contracts in `unity-miyuki-desktop/Assets/Scripts/Core/Contracts/Release30DModels.cs` (keeping `Services` strictly acyclic from `Platform.Win32`!).
  - Implement `Assets/Scripts/Platform/Win32/Win32SpoutDx11TextureSink.cs` using **zero `unsafe` code** (`Marshal` + `IntPtr` + `GetDelegateForFunctionPointer`, matching `WindowsSapiVoice.cs`) and `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` (`d3d11.dll`, `dxgi.dll`, `kernel32.dll`) to publish Unity's live `RenderTexture.GetNativeTexturePtr()` via the standard **Spout2 shared DXGI handle + named shared-memory sender registry + named mutex** protocol — delivering **4K60 straight-alpha transparent textures directly to OBS Spout2** with zero CPU `AsyncGPUReadback`, zero JPEG/PNG re-encoding, and zero green-screen hair haloing!
  - Verify `BridgeCleanCaptureHelper.cs` (`packages-shared`) produces clean straight-alpha output (checking `MiyukiHairShadowRenderFeature` / `MiyukiOutlineRenderFeature` alpha writes in `TransparentAlpha` mode while leaving all `11` Studio `Baseline*` constants untouched!).
  - Add optional **Dual-Camera Output** (Primary Studio/Alpha + Secondary Close-Up face feed) and strictly preserve `LoopbackMjpegVirtualCameraSink` (`127.0.0.1` + 16-byte random auth token + Host check) as zero-driver fallback!
- **Isolated Audio Stem Routing (`Voice` / `Singing` / `Music` / `Ambience+Foley`):**
  - Add zero-allocation `OnAudioFilterRead` stem tap component (`MiyukiAudioStemTap.cs` in `packages-shared` or `Services/Voice/`) attached cleanly to the segregated AudioSource hosts (`MiyukiVoiceEmitter` ordered after `MiyukiBinauralAsmrFilter`, `MiyukiSingingVocalAudio`, `MiyukiSoundscapeAudioHost` + `Ambient_*` + `Foley_*`).
  - Add `AudioStemRoutingService.cs` with per-stem gain/mute/solo matrix (`Voice`, `Singing`, `Music`, `Ambience`), real-time peak meters, loopback authenticated PCM/WAV stem preview, and optional Win32 WASAPI virtual-cable device routing isolated strictly inside `Assets/Scripts/Platform/Win32/Win32AudioStemSink.cs` (with clear UI note that SAPI 5 fallback uses Windows default endpoint while Kokoro/VOICEVOX/bundled audio routes per-stem!).
- **Creative Studio Tab 3 UI & Hardening Lock Update:**
  - Extend `StudioRelease30DBuilder.cs` (`303/700`) and `CreativeBroadcastModPackSection.cs` (`310/650`) with Spout2/DX11 Zero-Copy toggle, Resolution/FPS presets (`1080p60`, `1440p60`, `4K60`), Straight-Alpha preview, Dual-Cam toggle, and 4-stem Audio Routing matrix (`DesktopUiView.cs` untouched, `_controllers.Count == 15`, `0` `DllImport` in `UI/**`).
  - Intentionally update `win32DllImportFiles` assertion in `DesktopArchitectureHardeningTests.cs:561` from `6 → 8` (documenting `Win32SpoutDx11TextureSink.cs` & `Win32AudioStemSink.cs` strictly inside `Platform/Win32/`).

### Bounded 2-Phase Checkpoints (`R3`)
- **Phase R3-A (`CP-3A` — Zero-Copy DX11/Spout2 Sender, Straight-Alpha Audit & Dual-Cam):**
  - Create `tests/golden/u15_vcam_audio_stems_vectors.json`.
  - Implement `IVirtualCameraTextureSink`, `Win32SpoutDx11TextureSink.cs` (with clean Editor/non-D3D11 test stub), straight-alpha verification in `BridgeCleanCaptureHelper.cs`, and zero-copy fast path + dual-cam support in `VirtualCameraOutputService.cs`.
  - Add EditMode/PlayMode tests verifying zero-copy sink handoff, fallback to `LoopbackMjpegVirtualCameraSink`, straight-alpha pixel transparency (`alpha == 0` background, `alpha > 0.9` hair/uniform edges), and capture `renders/round_u15/vcam_u15_straight_alpha_checker_studio.png`.
- **Phase R3-B (`CP-3B` — Isolated Audio Stem Router, Broadcast UI, `/boost` Critic & Full Verification):**
  - Implement `MiyukiAudioStemTap.cs`, `AudioStemRoutingService.cs`, `Win32AudioStemSink.cs`, and Broadcast Tab 3 UI (`StudioRelease30DBuilder.cs`, `CreativeBroadcastModPackSection.cs`), plus `DesktopVirtualCam2AndAudioStemsTests.cs` & `DesktopVirtualCam2PlayModeTests.cs` capturing `renders/round_u15/broadcast_u15_spout_stems_modal_studio.png`.
  - Run independent read-only `/boost` Adversarial Critic (`U15 Broadcast Adversarial Auditor`) targeting DX11 COM/handle leaks, Spout mutex deadlocks, audio-thread GC allocations in `OnAudioFilterRead`, P/Invoke search-path safety, ASMR filter ordering, and `DesktopArchitectureHardeningTests` locks. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect `1280×720` PNGs via `read_file`; commit & push Round 3 (**completing 6/6 Year-1 `v3.x`!**); then rebuild `MiyukiCompanion.exe` (verified via `scripts/smoke_test_exe.ps1`) and Android APKs for live PC + Pixel 10 Pro XL testing!

---

## 7. Round 4 — `#19` (`C8`) Living Memory Scrapbook & Anniversary Episodes

### Goals & Design
- **Lockstep DTO v2 Schema & Encrypted LAN Sync (`scrapbookState`):**
  - Add optional nullable `scrapbookState` (`ScrapbookStateDto` / `ScrapbookState`: `firstCompanionDayIso`, `chapters` capped at `24` with tombstones, `watchedAnniversaryEpisodeIds`, `redactedMemoryIds`, `updatedAtUtcMs`) to `schemas/companion_dto_v2.schema.json`, Desktop `DesktopModels.cs` / `CompanionBackupSerializer.cs` / `DesktopStateRepository.cs` / `LanSyncMergeEngine.cs`, and Android `CompanionModels.kt` / `ScrapbookStoreManager.kt` (fail-closed AES-256-GCM) / `ChatAndMemoryStore.kt` / `LanSyncMergeEngine.kt`.
  - Enforce strictly commutative, associative, idempotent join-semilattice merge with deterministic tie-breaks + `tests/python/test_schema_contract.py` + `tests/golden/c8_scrapbook_anniversary_vectors.json`.
- **Living Memory Scrapbook Curator & Editable User Preview/Redaction:**
  - Desktop `LivingScrapbookService.cs` (registered on `Context`, `Modules.Count == 15`) and Android `LivingScrapbookDelegate.kt` (keeping `MainScreenViewModel.kt < 1,460 < 1,550`):
    - Aggregates verified provenance across **Memory Mind Map** (`MemoryBlockDto` milestones/projects), **Photo Diary** (`PhotoDiaryEntrySummaryDto` snapshots), **Focus Heatmap** (`DailyFocusBucketDto` + Desktop `DailyFocusArchiveStoreDto` multi-year cold archive), and **Bond Level/Streaks** (`CompanionBondStateDto`).
    - Builds a chronological **Memory Scrapbook** with exact source citations (`sourceMemoryIds`, `sourcePhotoEntryId`, `focusSummary`) and **mandatory user-editable preview with 1-click Redact / Exclude / Delete** before rendering or saving any Anniversary Episode!
    - Connects directly to `LivingPhotoWallService` / `LivingPhotoWallDelegate` so any scrapbook chapter can be framed on Miyuki's 3D desk wall or trigger a voiced recollection (honoring `U14` untrusted-memory taint boundaries & Option 1 Visible-Hands ASMR!).
- **Playable, Voiced 3D "Season Finale" Anniversary Episodes:**
  - Extend `StoryTriggerKind` with `AnniversaryMilestone` on BOTH Desktop (`MiyukiStoryController.cs`) and Android (`MiyukiStoryEngine.kt`) — strictly additive (never locks any existing default Lv.1 content!).
  - Author 4 milestone-grounded Anniversary Episodes (`anniv_first_week`, `anniv_30_day_streak`, `anniv_100_focus_hours`, `anniv_season_finale`) that stage across the actual room stages from your scrapbook, float/frame linked Photo Diary shots (RAM-only `<=512px`, zero temp disk writes), interpolate sanitized user-approved memory quotes & focus stats, play a warm nostalgia arrangement in `MiyukiSoundscapeMixer` / `SoundscapeAudioEngine`, and offer a branching choice to launch your next 3-Day Story Arc!
- **Clean UI Integration Within All Guardrails:**
  - **Desktop:** New modular `StudioScrapbookBuilder.cs` (`< 700`) + `CreativeScrapbookSection.cs` (`< 650`) mounted as a `Diary | Scrapbook & Anniversaries` switcher inside Creative Studio Tab 2 (zero changes to `DesktopUiView.cs` / `DesktopCompanionUi.cs` / `StudioHudAndStoryController.cs` (`648/650`); `_controllers.Count == 15`), plus a quick Scrapbook jump chip in `MemoryAndMcpController.cs` (`497/650`).
  - **Android:** New `StudioScrapbookSection.kt` mounted inside Tab 7 (`StudioPhotoDiaryTab.kt` `Diary | Scrapbook` toggle) + Anniversary Episodes chip row inside Tab 3 (`StudioSoundStoryDanceTab.kt`), launching directly into `StoryCinemaLowerThirdBar` (tabs strictly locked to `0..8`!).

### Bounded 2-Phase Checkpoints (`R4`)
- **Phase R4-A (`CP-4A` — Schema/Sync, Desktop Scrapbook & Anniversary Episodes + Visual QA):**
  - Create `tests/golden/c8_scrapbook_anniversary_vectors.json`; update `schemas/companion_dto_v2.schema.json` + C#/Kotlin DTOs & `LanSyncMergeEngine` + `tests/python/test_schema_contract.py`.
  - Implement Desktop `LivingScrapbookService.cs`, `StoryTriggerKind.AnniversaryMilestone` episodes in `MiyukiStoryController.cs`, and `StudioScrapbookBuilder.cs` + `CreativeScrapbookSection.cs`.
  - Add `DesktopScrapbookAnniversaryTests.cs` (EditMode), `StudioScrapbookTests.cs` (EditMode), and `DesktopScrapbookPlayModeTests.cs` (GPU PlayMode capturing `renders/round_c8/scrapbook_c8_timeline_modal_studio.png` & `scrapbook_c8_anniversary_episode_studio.png`).
- **Phase R4-B (`CP-4B` — Android Scrapbook/Anniversaries, `/boost` Critic, Full Verification & Optional Release Rebuild):**
  - Implement Android `ScrapbookStoreManager.kt`, `LivingScrapbookDelegate.kt`, `MiyukiStoryEngine.kt` anniversary episodes, `StudioScrapbookSection.kt`, Tab 3 & Tab 7 hooks, and `LivingScrapbookC8Test.kt`.
  - Run independent read-only `/boost` Adversarial Critic (`C8 Scrapbook Adversarial Auditor`) targeting redaction/privacy leaks (ensuring redacted memories NEVER leak into Story beats, wall quotes, or LLM continuations), fail-closed encryption, C#/Kotlin LAN Sync commutativity, ASMR/Dance priority arbitration, and Android line/tab caps. Fix all findings.
  - Run full `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`; inspect regenerated `1280×720` PNGs (`renders/round_c8/*.png` + `renders/phase6_story_asmr_closeup.png`) via `read_file`; commit & push Round 4.
  - *(Confirmed Release Rebuild)* Rebuild `MiyukiCompanion.exe` (run `scripts/smoke_test_exe.ps1`) and Android APKs after Round 4 as well so the full `U14 + U5 + U15 + C8` milestone runs live on PC and Pixel 10 Pro XL.

---

## 8. Ready-to-Copy `/boost` Prompts for Every Round

> **How to use:** Run one round at a time (either continuing with `/compact` between rounds or opening a fresh chat per round and pasting the prompt below).

### Round 1 Prompt — `#13` (`U14`) VRAM Budget Scheduler & Taint-Tracked Local MCP 2.0
```text
/boost Execute Round 1 (#13 / U14 — Serialized 8-12 GB VRAM Budget Scheduler, Pinned-RAM KV-Cache & Taint-Tracked Local MCP 2.0) from docs/V3X_V40_MASTER_PROGRAM_PLAN.md.
Follow both phases strictly:
- Phase R1-A (CP-1A): Golden vectors, Desktop GpuVramBudgetScheduler (Slot 1/2/3), LmStudioProcessManager unload/KV flags, LocalLlmClient single-flight brain lease & prefix-cache params, McpTaintContext + Dry-Run/Undo Journal in LocalMcpBridgeService/Adapters/PersonalAssistantActionService, Settings AI VRAM meter & MCP Dry-Run/Undo UI (preserving Modules.Count == 15, _controllers.Count == 15, DesktopUiView < 700), EditMode + GPU PlayMode tests & 1280x720 renders.
- Phase R1-B (CP-1B): Extract LanSyncDelegate.kt from MainScreenViewModel.kt (< 1,430 lines), add Android AssistantTaintAndUndoDelegate + UI badges + U14 unit tests, spawn an independent read-only /boost Adversarial Code Auditor, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect all regenerated 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 1.
```

### Round 2 Prompt — `#2` (`U5`) Live 30-Finger & ARKit-52 Webcam Mocap Mirror 2.0 (+ 2-Person Duet)
```text
/boost Execute Round 2 (#2 / U5 — Live 30-Finger & ARKit-52 Webcam Mocap Mirror 2.0 + Offline 2-Person Duet) from docs/V3X_V40_MASTER_PROGRAM_PLAN.md.
Follow both phases strictly:
- Phase R2-A (CP-2A): Golden vectors, Python webcam_pose_streamer.py (47 bones: 17 body + 30 fingers + 52 ARKit face weights + stance-foot lock, MIYUKI_WEBCAM_TOKEN loopback UDP <=16 KB, zero disk frames), offline --duet 2-person extractor across extract_video_pose3d.py / clean_and_solve_motion.py / video_to_vrma.py / vrma_inject_expressions.py, Shared Core LivePoseFrame + extended FacialBlendArbiter (U5 vs U8) + Tier 1/2/3 ARKit-52 synthesis, WebcamPoseMirrorService (U14 Slot-3 VRAM lease + 15 L/R finger + ARKit sagittal mirror), Desktop & Studio MiyukiUnityBridge parity (finger reset on exit), Python/EditMode/GPU PlayMode tests & 1280x720 renders.
- Phase R2-B (CP-2B): Android opt-in RAM-only front-camera live mirror in DancePracticeOverlay.kt + OnDeviceGestureMirrorController.kt (AR mutual exclusion, severe-thermal pause, immediate ON_PAUSE teardown), Three.js CompanionBridge (59 -> 61: setLivePoseFrame, clearLivePose) + Unity Mobile UaaL parity, V8 + Android tests, independent read-only /boost Adversarial Code Auditor, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 2.
```

### Round 3 Prompt — `#4` (`U15`) Zero-Copy Alpha Virtual Camera 2.0 (Spout2/DX11 & Split Audio Stems)
```text
/boost Execute Round 3 (#4 / U15 — Zero-Copy Alpha Virtual Camera 2.0: Spout2/DX11 Shared Texture & Isolated Audio Stem Routing) from docs/V3X_V40_MASTER_PROGRAM_PLAN.md.
Follow both phases strictly:
- Phase R3-A (CP-3A): Golden vectors, Core/Contracts IVirtualCameraTextureSink & IAudioStemRouter, Platform/Win32/Win32SpoutDx11TextureSink.cs (safe Marshal/GetDelegateForFunctionPointer, allowUnsafeCode: false, System32 search paths, 4K60 straight-alpha via BridgeCleanCaptureHelper, preserving LoopbackMjpegVirtualCameraSink fallback & Studio's 11 Baseline* constants), optional Dual-Camera output, EditMode/GPU PlayMode alpha-transparency verification & 1280x720 renders.
- Phase R3-B (CP-3B): Zero-alloc OnAudioFilterRead MiyukiAudioStemTap + AudioStemRoutingService (Voice/Singing/Music/Ambience matrix, post-ASMR ordering) + Platform/Win32/Win32AudioStemSink.cs, Broadcast Tab 3 UI (StudioRelease30DBuilder & CreativeBroadcastModPackSection, zero DllImport in UI/**), intentional Win32 file-count test update in DesktopArchitectureHardeningTests.cs, independent read-only /boost Adversarial Code Auditor, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs via read_file, and pause for approval before committing/pushing Round 3.
```

### Round 4 Prompt — `#19` (`C8`) Living Memory Scrapbook & Anniversary Episodes
```text
/boost Execute Round 4 (#19 / C8 — Living Memory Scrapbook & Anniversary Episodes) from docs/V3X_V40_MASTER_PROGRAM_PLAN.md.
Follow both phases strictly:
- Phase R4-A (CP-4A): Golden vectors, lockstep DTO v2 schema scrapbookState + commutative/associative/idempotent C#/Kotlin LanSyncMergeEngine merge + test_schema_contract.py, Desktop LivingScrapbookService (Memory Mind Map + Photo Diary + Focus Heatmap + editable preview/1-click redaction + U14 taint guard + LivingPhotoWallService framing hook), 4 additive StoryTriggerKind.AnniversaryMilestone episodes in MiyukiStoryController, Desktop UI (StudioScrapbookBuilder + CreativeScrapbookSection inside Creative Studio Tab 2, preserving Modules.Count == 15, _controllers.Count == 15, StudioHudAndStoryController < 650), EditMode/GPU PlayMode tests & 1280x720 renders.
- Phase R4-B (CP-4B): Android ScrapbookStoreManager (fail-closed AES-256-GCM) + LivingScrapbookDelegate (MainScreenViewModel < 1,550) + MiyukiStoryEngine anniversary episodes + StudioScrapbookSection (Tab 7 toggle & Tab 3 Anniversary chips, keeping tabs strictly 0..8), Android unit tests, independent read-only /boost Adversarial Code Auditor, fix every finding, run full scripts/verify_all.ps1 + :app:compileDebugAndroidTestKotlin, inspect 1280x720 PNGs (including phase6_story_asmr_closeup.png) via read_file, and pause for approval before committing/pushing Round 4 (and optional release rebuild).
```
