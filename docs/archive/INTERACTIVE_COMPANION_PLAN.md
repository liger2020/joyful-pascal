# Shiba Miyuki — Deeply Interactive Companion Implementation Plan

> [!IMPORTANT]
> **Plan Only — Zero Code Modified.** Every file path, class name, interface, line-count cap, and test suite below is grounded in the current `joyful-pascal` repository (`HEAD` at `525459a` plus the local built-in dance audio-sync work).

---

## 1. Architecture Grounding & Protected Contracts

```mermaid
flowchart LR
    Core["packages-shared/com.joyfulpascal.miyuki.core\n(IK, Pose, Props, RoomNav, HandPoses, Rhythm)"]
    Desktop["unity-miyuki-desktop\n(Win64 Companion, Local LLM/VLM, RAG, LAN Sync)"]
    Studio["unity-miyuki-studio\n(URP Look-Dev & Parity Target)"]
    Android["android-companion-app\n(Kotlin/Compose, Three.js r170, Pixel 10 Pro XL AR/Sensors)"]
    Core --> Desktop
    Core --> Studio
    Desktop <-->|"AES-256-GCM LAN QR Sync\n(CompanionBackupBundleDto)"| Android
```

### Real Codebase Anchors & Non-Negotiable Guardrails

| Guardrail / Contract | Verified Codebase Anchor | Enforcement Rule |
| --- | --- | --- |
| **Single Unity Process Only** | [AGENTS.md](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/AGENTS.md), [verify_all.ps1](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/scripts/verify_all.ps1#L18-L23) | Verify `@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0` before every Unity launch. |
| **GPU Context Required** | [verify_all.ps1](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/scripts/verify_all.ps1#L94-L118) | Never pass `-nographics` to PlayMode tests, builds, or GPU screenshot captures. |
| **Temp Logs & XML Only** | [AGENTS.md](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/AGENTS.md) | Direct all `-logFile` and `-testResults` to `$env:TEMP`; zero `unity_*.log` in repo root. |
| **Desktop / Studio Parity** | [check_parity.py](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/tools/parity/check_parity.py), [MiyukiUnityBridge.cs (Desktop)](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Avatar/MiyukiUnityBridge.cs), [MiyukiUnityBridge.cs (Studio)](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-studio/Assets/Scripts/MiyukiUnityBridge.cs) | Put all shared avatar/IK/prop/room-walk/rhythm/hand-pose logic in `packages-shared/com.joyfulpascal.miyuki.core/Runtime/`; keep Desktop & Studio `MiyukiUnityBridge.cs` thin delegates synchronized (`check_parity.py` exit `0`). |
| **Android VRM Lock (Option A)** | `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` | **Never modify** — `SHA256` must remain `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`. All Android toys/props/IK run strictly at runtime in JS/Kotlin. |
| **Studio URP Baseline Contract** | [MiyukiUrpSetup.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs) | Preserve all 11 `Baseline*` constants (`BaselineTonemappingMode` through `BaselineRimIntensity`). |
| **UI P/Invoke & Assembly Rules** | [DesktopArchitectureHardeningTests.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Tests/EditMode/DesktopArchitectureHardeningTests.cs#L520-L562) | Zero `DllImport` outside `Assets/Scripts/Platform/Win32/` (exact 6 Win32 files); `Assets/Scripts/` root has only `DesktopCompanionApp.cs`; `Assets/Scripts/Avatar/` has only `MiyukiUnityBridge.cs` & `MiyukiUrpSetup.cs`; `Services` cannot reference `UI`; `UI` cannot reference `Win32`; `DesktopCompanionUi` must remain the final module in `DesktopCompanionApp.Modules`. Keep `UI/Controllers/*.cs < 650` lines and `UI/*.cs < 700` lines. |
| **Option 1 Visible-Hands ASMR** | [MiyukiActivityController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiActivityController.cs), [MiyukiAvatarPoseCompositor.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiAvatarPoseCompositor.cs) | Preserve `Desk_HeadRest_ASMR_Loop`, hide `HoloKeyboard` during `AsmrHeadRest`, lock resting-limb additive sway during live speech, keep subtitles unobstructed. |
| **Android Bridge & Flavors** | [bridge.js](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/assets/viewer/src/bridge.js), [MiyukiViewportBackend.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/MiyukiViewportBackend.kt), [UnityViewportBackend.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/unityEnabled/kotlin/com/joyfulpascal/companion/ui/components/UnityViewportBackend.kt) | Preserve the canonical 9-method `window.CompanionBridge` contract unchanged; add new interactive methods strictly as additive sanitized extensions with safe stubs in `UnityViewportBackend.kt` so both default WebGL2 and `-PmiyukiEnableUnity=true` builds stay green. |
| **ComfyUI Venv Isolation** | [verify_all.ps1](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/scripts/verify_all.ps1#L12-L37) | Never touch `C:\Users\super\Documents\ComfyUI\.venv`; use `C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe` or `py -3.12`. |

---

## 2. Bounded 2-Phase Milestone Cadence

| Round | Phases | Scope | Exit Gate |
| --- | --- | --- | --- |
| **Pre-Flight** | `CP-0` | Clean git baseline & full `verify_all.ps1` benchmark | `CP-0` |
| **Round 1** | **Phase 1A** (Feature 1) + **Phase 1B** (Feature 2) | Tactile Touch, IK & Cursor Toys + Interactive 3D Room, Handable Props & Anchor Walking | `CP-1A`, `CP-1B`, **`CP-R1`** |
| **Round 2** | **Phase 2A** (Feature 3) + **Phase 2B** (Feature 4) | Persistent Mood/Energy/Bond/Circadian Routine + LAN Sync + Rhythm Cheer & 30s Desk Activities | `CP-2A`, `CP-2B`, **`CP-R2`** |
| **Round 3** | **Phase 3A** (Feature 5) + **Phase 3B** (Phase 6) | Pixel 10 Pro XL Sensors, AR Tap-to-Walk, Opt-In Gesture Mirror, Three.js Parity + Final Release & Builds | `CP-3A`, **`CP-3B (Final)`** |

---

## 3. Pre-Flight Baseline Checkpoint (`CP-0`)

Before launching Feature 1:
1. Decide whether to commit/push the current uncommitted built-in dance audio-sync fix (`MiyukiDanceController.cs`, `MiyukiSoundscapeMixer.cs`, `track_04/05/06`) so Round 1 starts from a clean git tree.
2. Run the canonical verification baseline:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1
   ```
3. Confirm green baseline: `check_parity.py` exit `0`, `pytest tests/python` (`159/159`), Desktop EditMode (`329/329`), Desktop GPU PlayMode (`43/43`), Studio EditMode (`48/48`), Studio GPU PlayMode (`16/16`), Android uncached `testDebugUnitTest lintDebug` (`BUILD SUCCESSFUL`), and `0` running `Unity.exe`.

---

## 4. Round 1 — Physical Presence & Interactive World (Features 1 & 2)

### Phase 1A — Feature 1: Tactile Touch, IK & Physics Play

**Codebase Grounding & Technical Design**
- **Shared Core (`packages-shared/com.joyfulpascal.miyuki.core/Runtime/`):**
  - Add `MiyukiTactilePlayController.cs`:
    - Defines `TouchZoneKind` (`Headpat`, `CheekLeft`, `CheekRight`, `NoseBoop`, `HandLeft`, `HandRight`, `HairRibbon`, `BodyTap`).
    - Classifies raycast hits on Miyuki's bone-attached colliders (or bone-proximity projection against `Head`, `Neck`, `LeftHand`, `RightHand`, hair SpringBone roots) without breaking existing `Headpat` / `BodyTap` paths.
    - Drives zone-specific micro-reactions:
      - **Cheek poke:** `cheekBlush` + shy head lean away + playful glare/smile via [MiyukiFacialExpressionController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiFacialExpressionController.cs).
      - **Nose boop:** brief `surprised` → amused laugh + cute head recoil.
      - **Hand high-five / hold hand:** invokes [MiyukiIkController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiIkController.cs) (`SolveTwoBoneArmIkWorld` + `StepArmIk`) to reach Miyuki's nearest hand smoothly toward the cursor world target with anatomical elbow pole and palm-open orientation; locks hold gently while pointer stays near palm and releases cleanly on exit.
      - **Hair / ribbon brushing:** routes cursor drag velocity into `MiyukiAvatarPoseCompositor.SetTouchSpringWorldPoint(...)` with gentle brush-follow head tilt while preserving `CG_TurnSafe*` rest-pose clearance.
  - Add `MiyukiCursorToyController.cs`:
    - Spawns & manages 3 lightweight, zero-asset procedural URP toys (`ToyKind`: `None`, `GlowingFirefly`, `PaperPlane`, `FloatingPen`) dragged smoothly in camera-facing depth plane in front of Miyuki.
    - Feeds active toy world position into `MiyukiIkController.SetLookAtPosition(worldPos, true)` (eyes + head tracking) and triggers playful reach-and-catch 2-bone IK swipes when the toy enters reachable radius (emitting a `ToyCaught` callback + sparkle burst + happy micro-reaction).
    - Auto-clears cleanly during `DanceMode`, `AsmrHeadRest`, or `GroupDance`.
- **Desktop & Studio Parity (`MiyukiUnityBridge.cs` both projects):**
  - Expose thin synced pass-throughs (`TriggerTouchZone(...)`, `SetHandReachTarget(...)`, `SetActiveCursorToy(...)`, `UpdateCursorToyPointer(...)`, `ClearCursorToy()`).
- **Desktop Behavior & Debounced Live LLM Micro-Reactions (`unity-miyuki-desktop/Assets/Scripts/Services/Behavior/`):**
  - Keep [DesktopCursorAndTouchController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Behavior/DesktopCursorAndTouchController.cs) (`644` lines) under the 650-line cap by extracting new zone-reaction & debounced LLM micro-reaction logic into a dedicated `TactileReactionService.cs` (in `Services/Behavior/`).
  - Debounce live local LLM micro-reactions (`>= 4.5s` cooldown + single-flight `CancellationTokenSource` so rapid pokes never queue spam), sending compact zone + toy + streak context to `ILlmProvider` (`DesktopChatService` / LM Studio loopback) with instant rich offline bilingual fallback lines (≥ 6 varied lines per zone) whenever LM Studio is offline or times out (`> 1.8s`).
  - Add compact Companion-mode toy selector pill (`Firefly` / `Plane` / `Pen` / `Off`) in Desktop UI (respecting `UI/*.cs < 700` and zero `DllImport`).

**Checkpoint `CP-1A` Verification & Visual QA**
- **Tests to add:**
  - `DesktopTactilePlayTests.cs` (EditMode): zone classification (`Cheek`, `Nose`, `Hand`, `HairRibbon`, `Headpat`), 2-bone IK hand-reach error `< 2.5 cm`, toy drag + catch radius + clean reset on `AsmrHeadRest`/`DanceMode`, LLM debounce cooldown + single-flight cancellation + offline fallback.
  - PlayMode GPU test in `Phase1314DancePlayModeTests.cs` or `DesktopTactilePlayPlayModeTests.cs`: live VRM cheek poke, hand high-five IK reach, and firefly cursor toy tracking/capture + Option 1 ASMR regression check.
  - Studio EditMode parity test in `unity-miyuki-studio/Assets/Tests/EditMode/` verifying `MiyukiTactilePlayController` & `MiyukiCursorToyController` work identically on Studio `MiyukiUnityBridge`.
- **Visual QA renders (`1280×720+`, inspect via `read_file`):**
  - `renders/interactive/cp1a_cheek_poke_blush.png`
  - `renders/interactive/cp1a_hand_highfive_ik.png`
  - `renders/interactive/cp1a_firefly_toy_track.png`
  - `renders/phase6_story_asmr_closeup.png` (Option 1 ASMR regression check)

#### Ready-to-Copy `/boost` Prompt — Feature 1 (`Phase 1A`)
```text
/boost Implement Phase 1A (Feature 1: Tactile Touch, IK & Physics Play) of the Interactive Shiba Miyuki Companion plan across packages-shared/com.joyfulpascal.miyuki.core, unity-miyuki-desktop, and unity-miyuki-studio:
1. Add MiyukiTactilePlayController in packages-shared supporting multi-zone touch (Headpat, CheekLeft/CheekRight blush + lean away, NoseBoop surprised laugh, HandLeft/HandRight 2-bone IK high-five / hold-hand reach via MiyukiIkController, and HairRibbon brushing via SpringBone touch collider) without regressing existing Headpat/BodyTap or Option 1 Visible-Hands ASMR.
2. Add MiyukiCursorToyController in packages-shared with 3 draggable 3D cursor toys (GlowingFirefly, PaperPlane, FloatingPen) that Miyuki actively tracks with eyes/head (SetLookAtPosition) and playfully reaches/catches with 2-bone arm IK, auto-pausing cleanly during Dance, GroupDance, and AsmrHeadRest.
3. Wire thin synced methods in both Desktop and Studio MiyukiUnityBridge.cs (passing tools/parity/check_parity.py), add a Companion-mode Toy selector in Desktop UI (keeping all UI/Controllers/*.cs < 650 lines, UI/*.cs < 700 lines, and zero DllImport outside Platform/Win32), and add a debounced single-flight local LLM micro-reaction service (Services/Behavior/TactileReactionService.cs) with rich bilingual offline fallbacks when LM Studio is unavailable.
4. Add EditMode and GPU PlayMode tests (Desktop + Studio), capture and inspect 1280x720+ GPU PNGs (renders/interactive/cp1a_cheek_poke_blush.png, cp1a_hand_highfive_ik.png, cp1a_firefly_toy_track.png, and phase6_story_asmr_closeup.png), and run full scripts/verify_all.ps1 cleanly after the final edit. Do not modify android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm or any Studio Baseline* constant, and do not commit/push or rebuild .exe yet.
```

---

### Phase 1B — Feature 2: Interactive 3D Room & Props

**Codebase Grounding & Technical Design**
- **Shared Core (`packages-shared/com.joyfulpascal.miyuki.core/Runtime/`):**
  - Add `MiyukiInteractivePropController.cs`:
    - Supports 5 handable 3D props (`InteractivePropKind`: `TeaCup`, `Snack`, `Plushie`, `Notebook`, `Umbrella`), reusing existing desk teacup assets from [DeskSlotsController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/Stages/DeskSlotsController.cs) & [MiyukiActivityController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiActivityController.cs) (`IsHoldingTeacup`, `MeasureTeacupGripDriftMeters`) plus clean procedural URP mesh/material builders for `Snack`, `Plushie`, `Notebook`, and `Umbrella` (zero external asset bloat).
    - Full hand-off lifecycle: `PickUpProp` (user drags prop toward Miyuki) → `ReachOut` (Miyuki extends 2-bone IK hand toward incoming prop) → `AttachToHandSocket` (parented to calibrated `RightHand`/`LeftHand` socket with `< 1.5 cm` grip drift) → `PerformUseAnimation` (`Sip` / `Nibble` / `Hug` two-handed / `Read` open-book look-down / `Open` umbrella hold overhead) → `ReleaseToRest`, emitting themed reaction events to `TactileReactionService` (live LLM + offline fallback).
  - Add `MiyukiRoomNavigationController.cs`:
    - Defines 5 room anchors (`RoomAnchorKind`: `Desk`, `Sofa`, `Window`, `Balcony`, `CloseUp`) mapped per active [StudioBackdropPreset](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiBackdropController.cs#L8) (`CozyStudyDesk`, `ModernLoft`, `CafeWindow`, `NightBalcony`, `AnimeRoom`, `StudioStage`).
    - Smooth anchor-to-anchor walking controller: stands up cleanly from seated pose if at `Desk`, turns smoothly toward target anchor, walks along floor-clamped path using procedural/AIST stride cycle + `MiyukiAvatarPoseCompositor.ApplyDanceFootGrounding` & `EnsureDanceFeetAboveFloor(0.002f)` (`0 mm` floor sink), settles into anchor pose (seated at `Desk`/`Sofa`, leaning/gazing at `Window`/`Balcony`, portrait stance at `CloseUp`), and syncs [MiyukiCameraDirector.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiCameraDirector.cs) framing.
    - **Transparent Overlay Guard:** Gracefully disables room walking & hides world room anchors whenever `IsDesktopOverlayMode == true` (keeps avatar rooted inside transparent overlay bounds).
  - Add `MiyukiClickableRoomObjectController.cs` (or integrate cleanly into `Stages/`):
    - Tags & raycasts 5 clickable room objects across stages: `DeskLamp` (toggles warm desk fill light + emission), `WindowCurtains` (cycles open/sheer/closed + ambient light shift), `Radio` (toggles/skips `MiyukiSoundscapeMixer` track + speaker pulse), `Chair` (invites Miyuki back to `Desk` anchor), `BalconyRail` (walks Miyuki to `Balcony` / `Window` vista).
    - Triggers subtle foley via `MiyukiSoundscapeMixer.PlayFoley(...)` and Miyuki head-glance + micro-comment.
- **Desktop & Studio Parity:**
  - Wire thin delegates in both `MiyukiUnityBridge.cs` files; expose prop hand-off & room anchor pills inside Companion mode (`EnvironmentAndDeskSlotsController.cs` or a new modular UI section under `UI/Controllers/` keeping every controller `< 650` lines).

**Checkpoint `CP-1B` & Round 1 Milestone Gate (`CP-R1`)**
- **Tests to add:**
  - `DesktopInteractiveRoomAndPropsTests.cs` (EditMode + Studio EditMode): all 5 props reach/attach/use/release (`gripDrift < 0.02m`), all 5 clickable room objects fire expected light/curtain/radio/anchor callbacks, anchor-to-anchor walk completes smoothly with `minFootY >= floorClearance`, Transparent Overlay cleanly disables walking, and `AsmrHeadRest` / `HoloKeyboard` / `Baseline*` invariants remain intact.
  - PlayMode GPU test: live prop hand-off (`Plushie` hug & `Umbrella` open) + live `Desk → Window → CloseUp` walk with contact shadow & zero floor penetration.
- **Visual QA renders (`1280×720+`, inspect via `read_file`):**
  - `renders/interactive/cp1b_prop_plushie_hug.png`
  - `renders/interactive/cp1b_prop_umbrella_open.png`
  - `renders/interactive/cp1b_room_walk_window_anchor.png`
  - `renders/interactive/cp1b_clickable_lamp_radio.png`
- **Round 1 Milestone Gate (`CP-R1`):** Run full `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1` and inspect all Round 1 PNGs before moving to Round 2.

#### Ready-to-Copy `/boost` Prompt — Feature 2 (`Phase 1B`)
```text
/boost Implement Phase 1B (Feature 2: Interactive 3D Room & Props) of the Interactive Shiba Miyuki Companion plan across packages-shared/com.joyfulpascal.miyuki.core, unity-miyuki-desktop, and unity-miyuki-studio:
1. Add MiyukiInteractivePropController in packages-shared supporting 5 handable 3D props (TeaCup, Snack, Plushie, Notebook, Umbrella) with 2-bone IK reach-out, calibrated hand-socket attachment (< 2cm drift), themed use animations (sip/nibble/hug/read/open), and debounced LLM/offline reactions via TactileReactionService.
2. Add clickable room object interaction (DeskLamp, WindowCurtains, Radio, Chair, BalconyRail) across the stage builders in packages-shared/Runtime/Stages/ with visual lighting/curtain/audio feedback and foley.
3. Add MiyukiRoomNavigationController in packages-shared enabling smooth anchor-to-anchor movement (Desk -> Sofa -> Window -> Balcony -> CloseUp) with floor-guarded foot planting (EnsureDanceFeetAboveFloor + ApplyDanceFootGrounding), clean seated/standing transitions, and automatic disable when IsDesktopOverlayMode is true.
4. Sync thin bridge wrappers across Desktop and Studio MiyukiUnityBridge.cs (passing tools/parity/check_parity.py), wire compact Companion UI controls without exceeding UI controller line caps or adding any DllImport outside Platform/Win32, add EditMode + GPU PlayMode tests (Desktop + Studio), capture and inspect 1280x720+ PNGs (renders/interactive/cp1b_prop_plushie_hug.png, cp1b_prop_umbrella_open.png, cp1b_room_walk_window_anchor.png, cp1b_clickable_lamp_radio.png), and run full scripts/verify_all.ps1 (Round 1 Milestone Gate CP-R1) after the final edit. Preserve Option 1 Visible-Hands ASMR, all 11 Studio Baseline* constants, and the locked Android VRM. Do not commit/push or rebuild .exe yet.
```

---

## 5. Round 2 — Living Daily Loop & Quick Play-Together Activities (Features 3 & 4)

### Phase 2A — Feature 3: Living Mood, Daily Routine & Bond Loop

**Codebase Grounding & Technical Design**
- **Data Contract & Encrypted LAN Sync (Desktop C# ↔ Android Kotlin):**
  - Add additive `CompanionBondStateDto` / `CompanionBondState` (preserving backward compatibility with schema v1 & v2 backups in [CompanionBackupSerializer.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Storage/CompanionBackupSerializer.cs) and [ChatAndMemoryStore.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/data/ChatAndMemoryStore.kt)):
    - `mood` (`Joyful`, `Cozy`, `Focused`, `Playful`, `Sleepy`, `Shy`), `moodScore01` (`0..1`), `energy01` (`0..1`), `trustXp` (`int`), `bondLevel` (`1..20`), `dailyStreakDays` (`int`), `lastInteractionUtcMs` (`long`), `stateUpdatedUtcMs` (`long`), `unlockedRewardIds` (`List<string>`), `routineOverride` (`Auto` or explicit slot).
  - Add deterministic, **idempotent merge** in BOTH [LanSyncMergeEngine.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Sync/LanSyncMergeEngine.cs) and [LanSyncMergeEngine.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/sync/LanSyncMergeEngine.kt) over existing AES-256-GCM LAN QR Sync ([LanQrSyncService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Sync/LanQrSyncService.cs) ↔ [LanSyncCrypto.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/sync/LanSyncCrypto.kt)):
    - `trustXp = max(local, remote)` (never loses XP), `bondLevel = max(local, remote)`, `dailyStreakDays = max(local, remote)`, `unlockedRewardIds = union(local, remote)`, `mood`/`energy01` = last-write-wins by `stateUpdatedUtcMs` (tie-breaking deterministically).
- **Circadian Daily Routine & Upgraded `IdleAutonomyController.cs`:**
  - Upgrade [IdleAutonomyController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Behavior/IdleAutonomyController.cs) (`432` lines) + shared `CircadianRoutineSchedule` helper:
    - **Morning (`06:00–10:59`):** Morning stretch + warm tea/coffee sip (`BreakStretch` / `SippingTea`), bright posture & higher energy.
    - **Daytime Focus (`11:00–17:59`):** Focused desk posture (`WorkingFocus` / `SeatedIdle`), attentive nudges tied to Pomodoro state.
    - **Evening Chill (`18:00–22:29`):** Relaxed lounge/window sway, cozy mood bias, playful idle glances.
    - **Late-Night Sleepy ASMR (`22:30–05:59`):** Low-energy drowsy blink cadence, softer lean, gentle invitation into Option 1 Visible-Hands `AsmrHeadRest` (preserving `HoloKeyboard` hidden & unobstructed subtitles!).
  - Accepts injectable `Func<DateTime> clockProvider` so all 4 circadian slots are 100% deterministic in unit tests.
- **Cross-System Effects & Non-Destructive Unlocks:**
  - **Posture & Expression:** Subtle posture energy multiplier & idle micro-expression bias routed through `MiyukiUnityBridge` / `MiyukiAvatarPoseCompositor`.
  - **Voice Prosody:** Mood + Energy subtly modulate TTS speaking rate/pitch/emotion tag in [DesktopVoiceManager.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Voice/DesktopVoiceManager.cs) and [VoiceAndLipSyncManager.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/voice/VoiceAndLipSyncManager.kt) (within safe natural bounds, e.g., rate `0.90–1.08`).
  - **LLM Memory Context:** Compact 1-line `[Companion State: Mood=Cozy, Energy=72%, Bond=Lv.4, Routine=EveningChill]` injected into chat prompt context (Desktop & Android) without bloating token budgets.
  - **Additive Bond Unlocks in [MiyukiStoryController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/AI/MiyukiStoryController.cs) & [MiyukiStoryEngine.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ai/MiyukiStoryEngine.kt):**
    - **Strict non-locking guarantee:** ALL existing default outfits (`Uniform`, `Cozy Knit`, `Crystal Idol`, `Dress Shirt`), existing props, gestures, and default story episodes remain **100% unlocked from Level 1**.
    - Bond milestones (`Lv. 2 / 4 / 6 / 8`) unlock **brand-new bonus rewards** (e.g., bonus accessory/accent color variant, special Starlight Lantern prop skin, bonus celebratory Heart-Bow gesture, and 3 new bond-milestone Story Episodes wired through existing `StoryChoiceOption.UnlockFlag`).

**Checkpoint `CP-2A` Verification & Visual QA**
- **Tests to add:**
  - Desktop EditMode (`DesktopBondAndRoutineTests.cs`): all 4 circadian slots via injected clock, mood/energy decay & boost from touch/props/focus, prosody bounds, LLM context formatting, default content 100% unlocked at Level 1, bonus unlocks trigger at target bond XP, backup v1/v2 backward-compatible load + roundtrip, and idempotent `LanSyncMergeEngine.MergeBundles` (`merge(A, B) == merge(merge(A, B), B)`).
  - Android unit tests (`LanSyncCryptoAndMergeTest.kt` & `MiyukiStoryEngineTest.kt`): Kotlin-side identical idempotent bond/mood merge + cross-schema JSON parity with Desktop `CompanionBackupSerializer`.
- **Visual QA renders (`1280×720+`, inspect via `read_file`):**
  - `renders/interactive/cp2a_morning_routine_hud.png`
  - `renders/interactive/cp2a_latenight_sleepy_asmr.png` (verifying Option 1 Visible-Hands ASMR intact)
  - `renders/interactive/cp2a_bond_episode_unlock.png`

#### Ready-to-Copy `/boost` Prompt — Feature 3 (`Phase 2A`)
```text
/boost Implement Phase 2A (Feature 3: Living Mood, Daily Routine & Bond Loop) of the Interactive Shiba Miyuki Companion plan across unity-miyuki-desktop, packages-shared/com.joyfulpascal.miyuki.core, unity-miyuki-studio, and android-companion-app:
1. Add persistent Mood, Energy, Trust XP, Bond Level, and daily streak state (CompanionBondStateDto / CompanionBondState) stored encrypted locally and synced idempotently between Desktop and Android over existing AES-256-GCM LAN QR Sync (CompanionBackupSerializer.cs, LanSyncMergeEngine.cs, LanSyncMergeEngine.kt, ChatAndMemoryStore.kt) with full backward compatibility for existing v1/v2 bundles.
2. Upgrade IdleAutonomyController.cs with a deterministic, clock-injectable Circadian Daily Routine (Morning stretch/tea, Daytime focus, Evening chill, Late-night sleepy ASMR) that modulates Miyuki's posture/expression bias, voice prosody (DesktopVoiceManager.cs & VoiceAndLipSyncManager.kt within natural bounds), and a concise 1-line LLM prompt context block.
3. Add additive Bond-milestone unlocks (bonus prop skin, bonus gesture, and 3 new Bond Story Episodes) in MiyukiStoryController.cs and MiyukiStoryEngine.kt WITHOUT locking or gating any existing default outfit, prop, gesture, or story episode.
4. Surface a clean, non-intrusive Mood/Energy/Bond badge in Desktop Companion UI and Android Companion mode, add Desktop + Studio + Android unit tests (including cross-device idempotent merge & circadian clock tests), capture and inspect 1280x720+ PNGs (renders/interactive/cp2a_morning_routine_hud.png, cp2a_latenight_sleepy_asmr.png, cp2a_bond_episode_unlock.png), and run full scripts/verify_all.ps1 cleanly after the final edit. Preserve Option 1 Visible-Hands ASMR, locked Android VRM SHA-256, and all AGENTS.md guardrails. Do not commit/push or rebuild .exe yet.
```

---

### Phase 2B — Feature 4: Quick "Play-Together" Cozy Activities (30–90s Sessions)

**Codebase Grounding & Technical Design**
- **1. Live Rhythm / Glowstick Cheer-Along (Layered onto Dance & Singing Modes):**
  - Add `MiyukiRhythmCheerController.cs` in `packages-shared/com.joyfulpascal.miyuki.core/Runtime/`:
    - Reads exact audio-locked `CurrentBeatFloat` from [MiyukiDanceController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiDanceController.cs) or active song BPM from [MiyukiSingingService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/Voice/MiyukiSingingService.cs).
    - Evaluates tap/spacebar timing against nearest integer beat (`Perfect <= 65ms`, `Great <= 130ms`, `Good <= 200ms`, `Miss > 200ms`).
    - Drives combo streaks (`5 / 10 / 20+`): triggers Miyuki winks & joyful micro-expressions, bonus idol cheer arm flourishes, [CrystalHoloStageBuilder.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/Stages/CrystalHoloStageBuilder.cs) / [MiyukiGpuWeatherController.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiGpuWeatherController.cs) sparkle bursts, and awards Bond XP at session end (30–90s).
- **2. 30-Second Desk Activities (`Services/Activities/` + Shared Core Hand Poses):**
  - **Rock-Paper-Scissors (`RpsMiniActivityService.cs` + `MiyukiHandPoseLibrary.cs` in `packages-shared`):**
    - `MiyukiHandPoseLibrary.cs` provides exact 30-finger VRM humanoid poses for `Rock` (closed fist), `Paper` (open spread palm), and `Scissors` (index+middle extended V-sign, ring+little curled) applied cleanly over arm presentation pose (`SolveTwoBoneArmIkWorld`).
    - Best-of-3 (~30s) loop with countdown (`Jan-Ken-Pon!`), smug grin on Miyuki win, cute pouting blush on Miyuki loss, surprised laugh on tie, and Bond XP payout.
  - **Pictionary / Doodle Guess (`DoodleGuessActivityService.cs` + `UI/` Sketch Canvas Section):**
    - Compact 30–60s in-memory `Texture2D` (`320×240`) stroke canvas (`Color32[]` pixel buffer — **strictly zero disk writes**!).
    - Encodes PNG strictly in RAM (`ImageConversion.EncodeToPNG`) and streams Base64 over the existing loopback-validated local Vision LLM pipeline ([WatchAlongVlmService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/AI/WatchAlongVlmService.cs) / `ILlmProvider` + `LoopbackUrlValidator`) every ~3.5s while drawing for live spoken guesses!
    - **Offline Fallback:** Deterministic geometric stroke-feature heuristic classifier (circle/loop count, aspect ratio, stroke count, symmetry) guesses basic cozy prompts (`Cat`, `Star`, `Heart`, `House`, `Sun`, `Tree`, `Cup`, `Umbrella`) when no local VLM is running.
  - **RAG Study Trivia / Flashcard Blitz (`StudyTriviaActivityService.cs`):**
    - Powered directly by [LocalRagStudyService.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-desktop/Assets/Scripts/Services/AI/LocalRagStudyService.cs) (`GenerateQuizCard`, `EvaluateQuizAnswer`) on Desktop and [LocalRagStudyEngine.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ai/LocalRagStudyEngine.kt) (`generateQuizCard`, `evaluateQuizAnswer`) on Android.
    - Runs 5-question timed (~45–90s) quick-fire rounds with Miyuki cheering correct streaks, encouraging hints on misses, and an automatic built-in general/cozy study trivia deck whenever the user's RAG store has 0 documents indexed.
- **UI Placement (Respecting Option A 3 Workspace Modes & Line Caps):**
  - Surface a compact **"Play" drawer/tab** under Companion/Creative modes (`CozyActivitiesController.cs` < 650 lines, zero `DllImport`; Android Compose sheet in `StudioBottomSheetRouter.kt`).

**Checkpoint `CP-2B` & Round 2 Milestone Gate (`CP-R2`)**
- **Tests to add:**
  - `DesktopCozyActivitiesTests.cs` (EditMode + Studio EditMode): Rhythm timing windows (`Perfect`/`Great`/`Good`/`Miss`) + combo trigger thresholds, RPS 30-finger bone pose angles & win/loss/tie state machine, Doodle in-memory buffer + zero disk file writes + offline stroke fallback + loopback-only VLM guard, RAG Study Trivia both with indexed docs and 0-doc offline fallback, Bond XP award integration.
  - Android unit test in `LocalRagAndVisionTest.kt`: 5-question Trivia Blitz round + offline fallback deck + Bond XP update.
  - PlayMode GPU test: live Rhythm cheer combo on Holo Stage + live RPS `Scissors` hand pose + live Doodle canvas UI open cleanly in bounds.
- **Visual QA renders (`1280×720+`, inspect via `read_file`):**
  - `renders/interactive/cp2b_rhythm_cheer_combo.png`
  - `renders/interactive/cp2b_rps_scissors_pose.png`
  - `renders/interactive/cp2b_doodle_guess_canvas.png`
  - `renders/interactive/cp2b_rag_trivia_blitz.png`
- **Round 2 Milestone Gate (`CP-R2`):** Run full `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1` and inspect all Round 2 PNGs before starting Round 3.

#### Ready-to-Copy `/boost` Prompt — Feature 4 (`Phase 2B`)
```text
/boost Implement Phase 2B (Feature 4: Quick "Play-Together" Cozy Activities — 30-90s sessions) of the Interactive Shiba Miyuki Companion plan across packages-shared/com.joyfulpascal.miyuki.core, unity-miyuki-desktop, unity-miyuki-studio, and android-companion-app:
1. Add MiyukiRhythmCheerController in packages-shared layered onto MiyukiDanceController and MiyukiSingingService using the audio-locked beat clock (Perfect/Great/Good/Miss timing windows; 5/10/20+ combo streaks trigger Miyuki winks, bonus idol poses, stage VFX bursts, and Bond XP).
2. Add MiyukiHandPoseLibrary in packages-shared (accurate 30-finger VRM Rock/Paper/Scissors poses) + 30s Rock-Paper-Scissors mini-activity with smug/pouting/surprised reactions.
3. Add 30-60s Pictionary / Doodle Guess with an in-memory sketch canvas (strictly zero disk writes) streaming PNG frames in RAM to the loopback-validated local Vision LLM pipeline (WatchAlongVlmService / ILlmProvider + LoopbackUrlValidator) with a deterministic offline stroke-feature fallback when no VLM is running.
4. Add 45-90s RAG Study Trivia / Flashcard Blitz powered by LocalRagStudyService (Desktop) and LocalRagStudyEngine (Android), falling back cleanly to a built-in trivia deck when zero documents are indexed, awarding Bond XP.
5. Wire cleanly into Desktop UI (new modular CozyActivitiesController.cs < 650 lines, zero DllImport) and Android Compose UI, maintain Desktop/Studio parity (check_parity.py), add EditMode + GPU PlayMode + Android unit tests, capture and inspect 1280x720+ PNGs (renders/interactive/cp2b_rhythm_cheer_combo.png, cp2b_rps_scissors_pose.png, cp2b_doodle_guess_canvas.png, cp2b_rag_trivia_blitz.png), and run full scripts/verify_all.ps1 (Round 2 Milestone Gate CP-R2) after the final edit. Do not commit/push or rebuild .exe/APKs yet.
```

---

## 6. Round 3 — Pixel 10 Pro XL Mobile/AR Play & Final Cross-Device Release (Feature 5 + Phase 6)

### Phase 3A — Feature 5: Phone-First Mobile & AR Play (Pixel 10 Pro XL)

**Codebase Grounding & Technical Design**
- **1. Physical Phone Sensors (`android-companion-app/.../sensors/CompanionMotionSensorController.kt`):**
  - Uses Android `SensorManager` (`Sensor.TYPE_GRAVITY` with `TYPE_ACCELEROMETER` fallback) at `SENSOR_DELAY_GAME` (`~50 Hz`), bound strictly to `LifecycleEventObserver` (`ON_RESUME` register, **`ON_PAUSE` immediate unregister** before stopping any background handler, matching [ArCameraPreview.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/ArCameraPreview.kt#L405-L450)).
  - **Gravity Tilt:** Low-pass filtered normalized tilt `(tiltX, tiltY)` forwarded to Three.js viewer (`setDeviceTilt(x, y)`) to gently bias Miyuki's balance sway + SpringBone gravity vector.
  - **Debounced Gentle Shake:** Peak linear-acceleration detector (`1.8g–3.5g` window, `>= 2.2s` cooldown) triggers surprised/dizzy giggle + SpringBone impulse + crisp Pixel `VibrationEffect.createPredefined(EFFECT_TICK / EFFECT_DOUBLE_CLICK)` haptics (user toggleable).
- **2. Interactive AR Desk Tap-to-Walk (`ArCameraPreview.kt`, `VrmWebViewViewport.kt`, `viewer/src/arWalk.js`):**
  - When `isArPassthrough == true`, tapping empty desk space (raycast misses avatar colliders and hits the `y = 0` shadowcatcher ground plane within clamped safe radius `[-1.2m, 1.2m] × [-0.8m, 0.8m]`) invokes `window.CompanionBridge.walkToArPoint(worldX, worldZ)`.
  - `arWalk.js` smoothly turns Miyuki toward `(worldX, worldZ)`, blends a floor-grounded walking stride (`y = 0` contact shadow locked via [contactShadow.js](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/assets/viewer/src/contactShadow.js)), stops cleanly with an idle settle + happy glance, and respects pinch-scale/orbit gesture disambiguation (tap `< 12px` drag & `< 220ms`).
- **3. Privacy-Hardened Strictly Opt-In Front-Camera Gesture Mirror (`android-companion-app/.../camera/OnDeviceGestureMirrorController.kt`):**
  - **Strict Privacy Invariants:**
    - **OFF by default** (`frontCameraGestureMirrorEnabled = false` in `CompanionSettings`, never persisted as auto-start without explicit user action).
    - **Zero disk writes, zero network calls, zero bitmap persistence:** Uses Camera2 `LENS_FACING_FRONT` with low-res `160×120` `YUV_420_888` `ImageReader` (`maxImages = 2`), processing luma plane strictly in-memory inside `image.use { ... }` and immediately closing every frame.
    - **Immediate `ON_PAUSE` / `ON_STOP` teardown:** `LifecycleEventObserver` closes `CameraCaptureSession`, `CameraDevice`, and `ImageReader` synchronously on `ON_PAUSE` (and enforces mutual exclusion with rear AR Desk camera in [ArCameraPreview.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/ArCameraPreview.kt)).
    - **On-device gesture classifier (`GestureMirrorAnalyzer.kt` — pure Kotlin, zero external cloud/model download, 100% unit-testable on synthetic luma frames):** Detects 3 clear interactive gestures with temporal hysteresis & cooldown:
      - **Wave** (lateral upper-frame periodic motion oscillations) → Miyuki waves back (`Wave` + `happy`).
      - **Nod** (vertical center-head rhythmic motion) → Miyuki nods warmly (`Nod` + `relaxed`).
      - **Peace / Hand-Raise** (sustained bright upper-quadrant hand silhouette hold) → Miyuki poses `Peace` + wink.
- **4. Android Three.js Viewer Parity (`android-companion-app/app/src/main/assets/viewer/src/interactivePlay.js`):**
  - Extends `bridge.js`, `state.js`, `vrmaPlayer.js`, and `animationLoop.js` (while keeping the 9-method base contract intact and `shiba_miyuki.vrm` untouched!):
    - **Multi-zone touch raycasting:** `headpat`, `cheekLeft`/`cheekRight`, `noseBoop`, `handLeft`/`handRight` (2-bone analytic JS IK hand reach!), `hairRibbon`, `bodyTap` emitting `notifyAndroid('touchZone', { zone })`.
    - **Draggable finger toys:** `firefly`, `paperPlane`, `floatingPen` with eye/head tracking + reach-and-catch.
    - **Handable 3D props:** `teacup`, `snack`, `plushie`, `notebook`, `umbrella` attached to right/left hand bone sockets with themed use poses.
    - **Thermal Governor Integration (`PERFORMANCE_TIER_PROFILES` in [bridge.js](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/assets/viewer/src/bridge.js#L60-L65)):**
      - `nominal`: 60 fps, full IK every frame, full toy trails & prop shadows.
      - `moderate`: 45 fps, IK every frame, 50% toy trail particles.
      - `moderate_30`: 30 fps, IK every frame, minimal toy glow (no trails).
      - `severe`: 30 fps, simplified look-at + static prop hold, zero particle trails, automatic pause of front-camera gesture mirror to preserve Pixel 10 Pro XL thermal headroom alongside Gemini Nano!
  - Add clean no-op / forwarded method stubs on [MiyukiViewportBackend.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/MiyukiViewportBackend.kt), [UnityViewportBackend.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/unityEnabled/kotlin/com/joyfulpascal/companion/ui/components/UnityViewportBackend.kt), and [MiyukiMobileBridge.cs](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBridge.cs) so both `miyuki-lean-webgl2` and `-PmiyukiEnableUnity=true` flavors build cleanly.

**Checkpoint `CP-3A` Verification**
- **Tests to add (`android-companion-app/app/src/test/kotlin/...`):**
  - `PhoneSensorsAndHapticsTest.kt`: gravity tilt smoothing, shake threshold + debounce cooldown, strict `ON_PAUSE` unregister contract.
  - `GestureMirrorPrivacyAndAnalyzerTest.kt`: default-OFF invariant, synthetic luma Wave/Nod/Peace detection with hysteresis, zero disk writes, immediate `ON_PAUSE` teardown & rear-AR mutual exclusion.
  - `InteractiveThreeJsBridgeAndThermalTest.kt` (extending [MiyukiBridgeContractAndSanitizationTest.kt](file:///c:/Users/super/Documents/Antigravity/joyful-pascal/android-companion-app/app/src/test/kotlin/com/joyfulpascal/companion/MiyukiBridgeContractAndSanitizationTest.kt)): JS syntax/contract validation of `interactivePlay.js` + `arWalk.js`, sanitization of `triggerTouchZone`, `setActiveToy`, `handProp`, `walkToArPoint`, `setDeviceTilt`, and `PERFORMANCE_TIER_PROFILES` thermal degradation assertions.
- **Commands:**
  - Uncached Android Gradle: `.\gradlew.bat testDebugUnitTest lintDebug --rerun-tasks --no-daemon` (using JDK 21 + Windows-ROOT truststore per `PROJECT.md`).
  - Full `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1` (confirming Android VRM SHA-256 unchanged!).

#### Ready-to-Copy `/boost` Prompt — Feature 5 (`Phase 3A`)
```text
/boost Implement Phase 3A (Feature 5: Phone-First Mobile & AR Play for Pixel 10 Pro XL) of the Interactive Shiba Miyuki Companion plan inside android-companion-app (plus thin bridge stubs in unity-miyuki-mobile for opt-in Unity flavor compatibility):
1. Add lifecycle-bounded CompanionMotionSensorController.kt (TYPE_GRAVITY / TYPE_ACCELEROMETER tilt bias + debounced gentle shake detector + Pixel VibrationEffect haptics) that strictly unregisters on ON_PAUSE.
2. Add Interactive AR Desk tap-to-walk (viewer/src/arWalk.js + VrmWebViewViewport.kt): tapping empty ground plane in AR Desk Mode turns and walks Miyuki smoothly to the tapped point with grounded contact shadow and orbit/pinch disambiguation.
3. Add a privacy-hardened, strictly opt-in (OFF by default) on-device front-camera gesture mirror (OnDeviceGestureMirrorController.kt + pure-Kotlin GestureMirrorAnalyzer.kt for Wave, Nod, and Peace detection on 160x120 YUV luma buffers strictly in RAM, zero disk/network frame storage, mutual exclusion with rear AR camera, and immediate ON_PAUSE teardown).
4. Add Android Three.js viewer parity (viewer/src/interactivePlay.js + bridge.js/state.js/vrmaPlayer.js/animationLoop.js) for multi-zone touch, draggable finger toys (firefly/paper plane/floating pen), and handable 3D props (teacup/snack/plushie/notebook/umbrella), wired directly into PERFORMANCE_TIER_PROFILES (degrading trails/cadence and pausing gesture mirror on severe thermal tier), plus safe stubs in MiyukiViewportBackend.kt, UnityViewportBackend.kt, and MiyukiMobileBridge.cs.
5. NEVER modify android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm (SHA-256 2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF). Add comprehensive Kotlin unit tests for sensors, privacy/gesture analyzer, AR tap-to-walk, and JS bridge/thermal profiles, and run full scripts/verify_all.ps1 cleanly after the final edit. Do not commit/push or build APKs yet.
```

---

### Phase 3B — Phase 6: Cross-Device Polish, Performance Audit & Release Builds

**Scope**
1. **Cross-Feature Integration Audit & Polish:**
   - Verify state transitions cleanly arbitrate priority without stuck states or overlapping poses: `GroupDance > Dance/RhythmCheer > StoryEpisode > DeskActivity (RPS/Doodle/Trivia) > RoomWalk > PropUse > ToyPlay > TactileZone > CircadianIdle/ASMR`.
   - Zero-GC allocation check across hot `Tick()` / `LateUpdate()` paths on Desktop & Studio; verify Pixel 10 Pro XL thermal governor keeps memory & GPU stable alongside Gemini Nano.
   - Clean up any non-source Unity PlayMode asset churn (`CozyDeskMaterials`, SDF fonts, `*.slnx`) so the repo stays spotless.
2. **Full 5-Suite Verification + Standalone Windows & Android Builds:**
   - Run full canonical verification after final source edit:
     ```powershell
     powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1
     ```
   - Rebuild standalone Windows x64 executable via `JoyfulPascal.Desktop.Editor.DesktopPlayerBuilder.BuildWindowsX64` (no `-nographics`, log to `$env:TEMP\unity_desktop_build.log`), then run:
     ```powershell
     powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\smoke_test_exe.ps1
     ```
   - Build both Android APKs cleanly (`assembleDebug` lean WebGL2 APK + opt-in `-PmiyukiEnableUnity=true assembleDebug` Unity Vulkan APK if `unityLibrary` is present).
   - Inspect final consolidated `1280×720+` visual QA gallery via `read_file` (`cp1a_*`, `cp1b_*`, `cp2a_*`, `cp2b_*`, `phase6_story_asmr_closeup.png`, `dance_bedroom_open_floor.png`).

**Final Release Gate (`CP-3B`)**
- Every suite in `scripts/verify_all.ps1` passed fresh after final edit (`0` failed, `0` skipped).
- `scripts/smoke_test_exe.ps1` passed (`D3D11` init verified, `0` exceptions/shader errors).
- Android APKs built cleanly with `shiba_miyuki.vrm` SHA-256 unchanged.
- All visual QA PNGs inspected via `read_file` with zero regressions.

#### Ready-to-Copy `/boost` Prompt — Phase 6 (`Phase 3B`: Cross-Device Polish & Release)
```text
/boost Execute Phase 3B (Phase 6: Cross-Device Polish, Performance Audit & Release Builds) of the Interactive Shiba Miyuki Companion plan across packages-shared/com.joyfulpascal.miyuki.core, unity-miyuki-desktop, unity-miyuki-studio, and android-companion-app:
1. Audit and harden interaction priority arbitration (GroupDance > Dance/Rhythm > Story > CozyActivities > RoomWalk > PropUse > ToyPlay > TactileZone > CircadianIdle/ASMR), zero-GC hot loops, Desktop/Android AES-256-GCM LAN sync end-to-end compatibility, and Pixel 10 Pro XL thermal-tier memory/FPS guards.
2. Add an end-to-end cross-feature regression test in Desktop PlayMode and Android unit tests verifying rapid switching across touch -> toy -> prop -> room walk -> RPS/trivia -> dance rhythm -> ASMR -> Idle with zero stuck IK/socket/camera/SpringBone states.
3. Run the complete verification pipeline (powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1) and verify all XMLs are fresh after the final edit with all AGENTS.md guardrails green.
4. Rebuild standalone Windows x64 MiyukiCompanion.exe via DesktopPlayerBuilder.BuildWindowsX64 (live GPU, no -nographics, log in $env:TEMP) and verify with powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\smoke_test_exe.ps1; build fresh Android debug APK(s) (lean WebGL2 and opt-in Unity Vulkan if unityLibrary is present).
5. Inspect the final regenerated 1280x720+ visual QA PNGs via read_file, clean up any unintended Unity build asset churn, and report the complete verification & build summary. Do not commit or push until explicitly approved.
```

---

## 7. Quick-Reference Verification Matrix

| Checkpoint | Required Automated Suites | Visual QA PNGs (`read_file`) | Blocking Guardrails |
| --- | --- | --- | --- |
| **`CP-0`** | `scripts/verify_all.ps1` | Baseline intact | Clean tree decision; `0` Unity running |
| **`CP-1A`** | Parity + Python + Desktop Edit/Play + Studio Edit/Play | `cp1a_cheek_poke_blush.png`, `cp1a_hand_highfive_ik.png`, `cp1a_firefly_toy_track.png`, `phase6_story_asmr_closeup.png` | `UI/*.cs` `0` `DllImport`; `<650` controller lines |
| **`CP-1B` / `CP-R1`** | **Full `scripts/verify_all.ps1`** | `cp1b_prop_plushie_hug.png`, `cp1b_prop_umbrella_open.png`, `cp1b_room_walk_window_anchor.png`, `cp1b_clickable_lamp_radio.png` | Overlay disables walk; `11` `Baseline*` intact |
| **`CP-2A`** | Parity + Desktop Edit/Play + Studio Edit + Android Gradle | `cp2a_morning_routine_hud.png`, `cp2a_latenight_sleepy_asmr.png`, `cp2a_bond_episode_unlock.png` | Zero default content locked; idempotent LAN merge |
| **`CP-2B` / `CP-R2`** | **Full `scripts/verify_all.ps1`** | `cp2b_rhythm_cheer_combo.png`, `cp2b_rps_scissors_pose.png`, `cp2b_doodle_guess_canvas.png`, `cp2b_rag_trivia_blitz.png` | Doodle `0` disk writes; loopback VLM only |
| **`CP-3A`** | **Full `scripts/verify_all.ps1`** (incl. uncached Android Gradle) | Android JS/Kotlin tests + Pixel thermal assertions | VRM SHA-256 lock; Gesture Mirror OFF by default + `ON_PAUSE` teardown |
| **`CP-3B` (Final)** | **Full `scripts/verify_all.ps1`** + `scripts/smoke_test_exe.ps1` + APK build(s) | Full gallery regression pass | `0` root `unity_*.log`; fresh XMLs; clean git diff |
