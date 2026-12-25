# `#6` (`C4`) — Living Photo-Wall & Keepsake Memory Triggers (`/boost` Implementation Plan)

> [!IMPORTANT]
> **Approved Implementation Plan.** Every file path, class name, line count, schema rule, collider coordinate, and test assertion below was verified directly against `master` (`0494ef4`).

---

## 1. Goal & User Experience

Bring together four already-shipped systems — **4K Encrypted Photo Diary**, **3 Modular Desk Slots**, **Agentic Memory Mind Map**, and **Encrypted LAN Sync** — so Miyuki's Cozy Study Desk becomes a living, interactive gallery of your real memories across Windows Desktop and Pixel 10 Pro XL:

1. **Frame Any Photo Diary Memory on Miyuki's 3D Desk:** Pick any encrypted Photo Diary shot (or accept a milestone framing suggestion) to display it live inside `Prop_FramedWallArt` (Desktop/Studio) and `Room_WallArt` (Android Three.js) — **100% RAM-only decrypted textures downsampled to `<=512 px`**, with zero plaintext temp files ever written to disk.
2. **Milestone-Driven Keepsakes & Teacup Glazes (Strictly Additive):** When `MemoryDistillationService` (or Android pinned-memory distillation) records a new `Milestones` or completed `Projects` memory block, Miyuki gently offers to frame a Photo Diary memory linked to that milestone and unlocks additive commemorative desk ornaments & teacup glazes (`MilestoneLantern`, `MemoryHourglass`, `AuroraGlaze`, `KintsugiGold`) — **never locking any existing default keepsake or teacup**.
3. **Click-to-Recollect in 3D & UI:** Clicking the framed Wall Art or Desk Keepsake in 3D (or tapping **Recollect** in the Photo Diary modal) makes Miyuki glance toward the framed memory, play a soft ceramic/frame foley cue, and speak a warm, provenance-grounded recollection (live local LLM / Gemini Nano with instant bilingual EN/JA offline fallback) citing the exact linked photo and memory block, awarding cooldown-bounded Bond XP.
4. **Seamless Encrypted Desktop ↔ Android LAN Sync:** A dedicated, backward-compatible optional `photoWallState` object in DTO v2 syncs your framed photo reference, linked memory quote, active keepsake/teacup, and milestone unlocks commutatively, associatively, and idempotently between PC and Pixel 10 Pro XL — gracefully rendering a stylized framed memory card when a remote-synced photo entry's encrypted `.enc` image blob only resides on the originating device.

---

## 2. Architecture & Data Flow

```mermaid
flowchart LR
    M["Memory Distillation<br/>(Milestones / Projects)"] -->|new milestone| LPW["LivingPhotoWallService (C#)<br/>LivingPhotoWallDelegate (Kt)"]
    PD["Encrypted Photo Diary<br/>(DPAPI .enc / AES-GCM .enc)"] -->|RAM-only <=512px bytes| LPW
    LPW -->|Swap texture + dispose old| D3D["Shared Core DeskSlotsController<br/>& Android deskPhotoWall.js"]
    D3D -->|3D Tap / Click Raycast| LPW
    LPW -->|Grounded prompt + offline fallback| VOX["Debounced LLM / Gemini Nano<br/>+ Voice & Bond XP (+ASMR Guard)"]
    LPW <-->|Join-Semilattice photoWallState| SYNC["Encrypted LAN Sync<br/>(companion_dto_v2.schema.json)"]
```

---

## 3. Verified Codebase Constraints & Critic Hazard Mitigations

Before writing code, two parallel codebase audits identified **8 real constraints** that this plan resolves structurally upfront:

| # | Real Codebase Hazard | Exact Site Verified | Mitigation Built Into Plan |
| :-: | :--- | :--- | :--- |
| **1** | **Radio vs. Keepsake 3D Collider Overlap** | `DeskSlotsController.cs` Keepsake at `(-0.270, 0.716, 0.445)` overlaps `MiyukiClickableRoomObjectController` `Prop_InteractiveRadio` at `(-0.32, 0.712, 0.47)` (`size 0.20×0.14×0.14`) | Add dedicated non-overlapping `BoxCollider` proxies inside `DeskSlotsController` (`Prop_FramedWallArt` at `(-1.28, 1.16, -1.84)` and Keepsake tight proxy at `(-0.225, 0.755, 0.415)` `size (0.09, 0.11, 0.09)`), and tighten/check `TryRaycastDeskMemorySlot` **before** `TryClickRoomObject` so Radio clicks at `(-0.36, 0.712, 0.47)` still pass 100% of existing tests while Keepsake clicks never get swallowed. |
| **2** | **`RegisteredInteractableCount == 5` Lock** | `DesktopInteractiveRoomAndPropsTests.cs:334` & `StudioInteractiveRoomAndPropsTests.cs:153` assert `== 5` | Keep `MiyukiClickableRoomObjectController` completely untouched at `5` interactables; host Wall Art & Keepsake raycast cleanly inside Shared Core `DeskSlotsController.TryRaycastDeskMemorySlot(...)`! |
| **3** | **Strict File Line & Registry Caps** | `MainScreenViewModel.kt` (`1546 / 1550`), `DesktopUiView.cs` (`680 / 700`), `DesktopCompanionUi.cs` (`640 / 650`), `Modules.Count == 15`, `_controllers.Count == 15` | **Desktop:** Register `LivingPhotoWallService` as non-`ICompanionModule` service on `DesktopCompanionApp` (`Context.RegisterService`), keep UI references inside `CreativeStudioModalView` & logic inside `CreativePhotoDiarySection` / `EnvironmentAndDeskSlotsController` (`0` lines added to `DesktopCompanionUi.cs` and `DesktopUiView.cs`).<br>**Android:** Expose `val photoWall = LivingPhotoWallDelegate(...)` with its own `StateFlow<PhotoWallUiState>` and fold 2 multi-line calls in `MainScreenViewModel.kt` so line count stays `<= 1546 < 1550`! |
| **4** | **Zero Plaintext Temp Disk Files + `<=512 px` VRAM Cap** | `DeskSlotsController.SetDeskWallArt` only reads disk paths; `PhotoDiaryStoreManager` stores encrypted `.enc` blobs | **Desktop:** Add `DeskSlotsController.SetDeskWallArtFromImageBytes(byte[] bytes, string sourceKey, int maxDimPx = 512)` using RAM-only bilinear downsample + `Texture2D(..., markNonReadable: true)` + deterministic `DestroyObjectSafe` on replace/`OnDestroy`.<br>**Android:** Decode encrypted bytes on `ioDispatcher` via `StudyImageDecoder.decodeSampledBitmapFromBytes(bytes, 512)` → JPEG q82 `data:image/jpeg;base64,...` (`<=96 KB` validated regex) → `THREE.Texture` (`SRGBColorSpace`) with explicit `.dispose()` of prior texture. |
| **5** | **Schema `additionalProperties: false` & Legacy Compat** | `schemas/companion_dto_v2.schema.json` + `tests/python/test_schema_contract.py` (`DesktopSettings` = 72 fields, `PhotoDiaryEntrySummary` = 10 fields) | Add ONE optional root field `"photoWallState"` (`oneOf: [$ref "#/$defs/PhotoWallState", null]`) — zero breakage to legacy v1/v2 bundles, `DesktopSettings`, or `PhotoDiaryEntrySummary`, with full 3-way C#/Kotlin/Schema parity tests! |
| **6** | **Android Asset & Bridge Locks** | `assets/models/shiba_miyuki.vrm` SHA-256 lock; `assets/models/` file count strictly `== 5`; `EXPECTED_BRIDGE_METHODS == 48`; `ViewerTestBundle.kt` `MODULE_ORDER` | Add **zero** GLB files to `assets/models/`; reuse `Room_WallArt` (UV-mapped quad), `Room_WallFrame`, and `Room_Teacup` already inside `miyuki_studio_room.glb` + lightweight procedural `THREE.Mesh` keepsakes in `deskPhotoWall.js`; update `ViewerTestBundle.kt` `MODULE_ORDER`, `test_android_viewer_js_modules.py` (`48 -> 51`), `MiyukiViewportBackend.kt`, and `UnityViewportBackend.kt`. |
| **7** | **Desktop/Studio `MiyukiUnityBridge.cs` Parity** | `tools/parity/check_parity.py` diffs Desktop vs. Studio `MiyukiUnityBridge.cs` | Mirror every new `MiyukiUnityBridge` wrapper (`SetDeskWallArtFromImageBytes`, `TryRaycastDeskMemorySlot`, `InteractWithDeskMemorySlot`) identically in BOTH `unity-miyuki-desktop` and `unity-miyuki-studio`! |
| **8** | **Option 1 Visible-Hands ASMR & Safety** | `Desk_HeadRest_ASMR_Loop`, `HoloKeyboard` hidden, resting-limb sway locked, unobstructed subtitles | Gate 3D desk memory-slot clicks off during `IsAsmrHeadRestActive || IsBlockedByDanceOrRhythm() || isArPassthrough || isOverlayHidden`; manual UI recollections during `AsmrHeadRest` never override gestures/camera and use whisper prosody; wrap photo/memory text in `<untrusted_memory_context>` tags for LLM safety. |

---

## 4. Shared Data Contract (`PhotoWallState` — DTO v2 Extension)

Added as optional root property `"photoWallState"` (`oneOf: [{ "$ref": "#/$defs/PhotoWallState" }, { "type": "null" }]`) in `schemas/companion_dto_v2.schema.json`, `CompanionBackupBundleDto` (C#), and `CompanionSyncBundle` (Kotlin):

| Field | Type | Bounds / Enum | Merge Rule (Join-Semilattice) |
| :--- | :--- | :--- | :--- |
| `framedPhotoEntryId` | `string` | `maxLength: 64`, `^[A-Za-z0-9_-]{0,64}$` | LWW schedule tuple winner |
| `framedMemoryBlockId` | `string` | `maxLength: 64` | LWW schedule tuple winner |
| `framedMemoryQuote` | `string` | `maxLength: 240` | LWW schedule tuple winner |
| `activeKeepsakeSlot` | `string` | Enum: `CrystalSnowflake`, `SakuraPrism`, `StarlightOrrery`, `AcademyCrest`, `MilestoneLantern`, `MemoryHourglass` | LWW schedule tuple winner |
| `activeTeacupStyle` | `string` | Enum: `PorcelainSnowflake`, `SakuraBlush`, `MidnightGold`, `MatchaCeramic`, `AuroraGlaze`, `KintsugiGold` | LWW schedule tuple winner |
| `unlockedKeepsakeIds` | `string[]` | `maxItems: 16`, item `maxLength: 64` | Monotonic sorted set-union (defaults always included) |
| `unlockedTeacupIds` | `string[]` | `maxItems: 16`, item `maxLength: 64` | Monotonic sorted set-union (defaults always included) |
| `seenMilestoneMemoryIds` | `string[]` | `maxItems: 64`, item `maxLength: 64` | Monotonic sorted set-union (prevents repeat offer spam) |
| `pendingOfferMemoryId` | `string` | `maxLength: 64` | LWW schedule tuple winner (cleared if absent/dismissed) |
| `recollectionCount` | `integer` | `minimum: 0` | Monotonic `max(local, remote)` |
| `updatedAtUtcMs` | `integer` | `minimum: 0` | LWW primary key (`max`) |

> **Commutativity, Associativity & Idempotency Proof:** The mutable selection tuple `(updatedAtUtcMs, framedPhotoEntryId, framedMemoryBlockId, activeKeepsakeSlot, activeTeacupStyle, pendingOfferMemoryId, framedMemoryQuote)` uses a strict total order (independent of the set-union and `max` channels), guaranteeing `(a ⊔ b) == (b ⊔ a)`, `((a ⊔ b) ⊔ c) == (a ⊔ (b ⊔ c))`, and `(a ⊔ b) ⊔ b == (a ⊔ b)` identically in C# and Kotlin.

---

## 5. Phased Execution Plan (1 Bounded 2-Phase Round + Checkpoints)

### Pre-Flight Checkpoint (`CP-0`)
- Confirm clean working tree (`git status --short`), `0` running `Unity.exe` processes, `tools/parity/check_parity.py` exit `0`, and Android VRM SHA-256 intact.

---

### Phase 1 — Schema, Idempotent LAN Sync, Shared Core 3D Living Photo-Wall & Desktop Recollection Engine

#### 1A. Schema & Cross-Platform LAN Sync (`C#`, `Kotlin`, `JSON Schema`, `Python`)
- **`schemas/companion_dto_v2.schema.json`:** Add `$defs/PhotoWallState` (11 required fields, `additionalProperties: false`) + optional root `"photoWallState"`.
- **`tests/python/test_schema_contract.py`:** Add Section `9h. PhotoWallState (11 fields)` + `11w` enum parity (`activeKeepsakeSlot`, `activeTeacupStyle`) + valid Desktop/Android samples + negative validation tests (invalid enum, bad `framedPhotoEntryId`, extra field, legacy bundle omitting `photoWallState`).
- **Desktop Models & Storage:**
  - `unity-miyuki-desktop/Assets/Scripts/Core/Contracts/CreativeStudioModels.cs`: add `PhotoWallStateDto` (with `CreateDefault()`, `Clone()`, and `PhotoWallStateUpdatedEvent`).
  - `unity-miyuki-desktop/Assets/Scripts/Core/Contracts/DesktopModels.cs`: add `public PhotoWallStateDto photoWallState = PhotoWallStateDto.CreateDefault();` to `CompanionBackupBundleDto`.
  - `unity-miyuki-desktop/Assets/Scripts/Core/Contracts/ICompanionStorage.cs` & `DesktopStateRepository.cs`: add DPAPI-encrypted `photo_wall_state.dat` (`LoadPhotoWallState`, `SavePhotoWallState`), wire into `ExportBackupBundle`, `ApplyBackupBundle` (merging via `LanSyncMergeEngine.MergePhotoWallStates` + publishing `PhotoWallStateUpdatedEvent`), and `LanQrSyncService.cs` `_mainThreadQueue` live TCP sync event publish.
  - `unity-miyuki-desktop/Assets/Scripts/Services/Storage/CompanionBackupSerializer.cs`: add `SanitizePhotoWallState`, `ParsePhotoWallState`, `SerializePhotoWallState`, wire into `ExportJson`, `TryImportJson`, `SanitizeBundle`.
  - `unity-miyuki-desktop/Assets/Scripts/Services/Sync/LanSyncMergeEngine.cs`: implement `MergePhotoWallStates` + wire into `MergeBundles`.
- **Android Models, Persistence & Sync:**
  - `android-companion-app/.../data/CompanionModels.kt`: add `@Serializable data class PhotoWallState` + `val photoWallState: PhotoWallState? = null` on `CompanionSyncBundle`.
  - `android-companion-app/.../data/PhotoDiaryStoreManager.kt`: add encrypted `KEY_PHOTO_WALL_STATE_ENCRYPTED` (`loadPhotoWallStateLocked`, `savePhotoWallStateLocked`, `sanitizePhotoWallState`, `VALID_KEEPSAKE_SLOTS`, `VALID_TEACUP_STYLES`) + facade methods in `DataRepository.kt`.
  - `android-companion-app/.../sync/LanSyncMergeEngine.kt`: implement 1:1 `mergePhotoWallStates` + wire into `mergeBundles`.
  - `android-companion-app/.../data/ChatAndMemoryStore.kt`: wire `photoWallState` into `exportSyncBundleLocked`, `applyMergedSyncBundleWithLocalCatchup` (TOCTOU catchup delta), and `applyMergedSyncBundleLocked`.

#### 1B. Shared Core 3D Desk Photo-Wall, Additive Milestone Ornaments & Raycast
- **`packages-shared/.../Runtime/Stages/DeskSlotHelper.cs`:** Add `MilestoneLantern`, `MemoryHourglass` to `DeskKeepsakeKind` and `AuroraGlaze`, `KintsugiGold` to `DeskTeacupStyle`, plus `DeskMemorySlotKind` (`None`, `WallArtFrame`, `DeskKeepsake`) and `DeskWallArtPreset.PhotoDiaryMemory`.
- **`packages-shared/.../Runtime/Stages/DeskSlotsController.cs`:**
  - Add `SetDeskWallArtFromImageBytes(byte[] encodedBytes, string sourceKey, int maxDimPx = 512)` — decodes in RAM, downsamples if `> maxDimPx` using temporary RenderTexture/Graphics.Blit + `ReadPixels` (or CPU bilinear fallback in EditMode) with `markNonReadable: true`, releases temp RTs immediately, swaps `WallArtCanvasMat.mainTexture`, and destroys the prior owned `Texture2D`.
  - Add `SetDeskWallArtMemoryCardPlaceholder(string title, string moodHex)` for metadata-only LAN-synced entries lacking a local `.enc` blob (procedural clean framed emblem card).
  - Add procedural geometry/materials for additive keepsakes (`Keepsake_MilestoneLantern`, `Keepsake_MemoryHourglass`) and teacup glazes (`AuroraGlaze`, `KintsugiGold`).
  - Attach lightweight trigger `BoxCollider` markers (`DeskMemorySlotColliderMarker`) on `Prop_FramedWallArt` and active Keepsake (tight non-overlapping bounds!) + `TryRaycastDeskMemorySlot(Ray, float maxDist, out DeskMemorySlotKind, out Vector3 hitPos)` + subtle warm golden highlight pulse on click!
- **`packages-shared/.../Runtime/Stages/CozyStudyDeskStageBuilder.cs`:** Ensure `Keepsake_MilestoneLantern`, `Keepsake_MemoryHourglass`, and any memory-slot collider proxies hide cleanly during open-floor dance (`OpenFloorHiddenDeskObjects`).
- **`packages-shared/.../Runtime/MiyukiBackdropController.cs` & BOTH `MiyukiUnityBridge.cs` (Desktop + Studio Parity!):** Expose `SetDeskWallArtFromImageBytes`, `SetDeskWallArtMemoryPlaceholder`, `TryRaycastDeskMemorySlot`, `InteractWithDeskMemorySlot`, and `OnDeskMemorySlotInteracted` identically across Desktop & Studio.

#### 1C. Desktop Service, Voiced Recollection & UI
- **NEW `unity-miyuki-desktop/Assets/Scripts/Services/Creative/LivingPhotoWallService.cs`** (wired as non-`ICompanionModule` service on `DesktopCompanionApp.cs`):
  - Subscribes to `MemoryMindMapUpdatedEvent`, `PhotoDiaryUpdatedEvent`, `PhotoWallStateUpdatedEvent`, and `_bridge.OnDeskMemorySlotInteracted`.
  - **Milestone Trigger:** On newly distilled `Milestones` (or high-confidence `Projects` completion) blocks not in `seenMilestoneMemoryIds`, unlocks next commemorative keepsake (`MilestoneLantern` / `MemoryHourglass`) + teacup glaze (`AuroraGlaze` / `KintsugiGold`), sets `pendingOfferMemoryId`, and publishes `PhotoWallStateUpdatedEvent`.
  - **Frame Photo on Desk:** `FramePhotoOnDeskAsync(string entryId, string memoryBlockId = null)` loads decrypted bytes in RAM via `PhotoModeDiaryService` (preferring thumbnail/full downsampled `<=512px`, falling back to placeholder card for remote-only metadata entries), calls `_bridge.SetDeskWallArtFromImageBytes(...)`, persists `PhotoWallStateDto`, and updates `DesktopSettingsDto.deskWallArtPreset`.
  - **Voiced Recollection:** `TriggerVoicedRecollectionAsync(DeskMemorySlotKind slotKind, string explicitEntryId = null)`:
    - Enforces `4.5f` cooldown + single-flight CTS (`LlmTimeoutMs = 1800`, `MaxTokens = 64`), respects `IsAsmrHeadRestActive` (no gesture override, whisper tone), wraps photo/memory metadata in `<untrusted_memory_context>` tags, falls back cleanly to warm bilingual EN/JA lines citing the exact title/memory when offline, publishes `CompanionSpeechRequestedEvent`, awards cooldown-bounded `+8` Bond XP, and increments `recollectionCount`.
- **`DesktopCursorAndTouchController.cs`:** On clean left-click miss on avatar, check `_bridge.TryRaycastDeskMemorySlot(ray)` (skipped during `AsmrHeadRest` / dance / overlay) before `TryClickRoomObject`, firing `_livingPhotoWallService.HandleDeskMemorySlotClick(slotKind)`.
- **Desktop UI (`StudioCreativeModeBuilder.cs`, `CreativePhotoDiarySection.cs`, `EnvironmentAndDeskSlotsController.cs` — ZERO lines added to `DesktopCompanionUi.cs` / `DesktopUiView.cs`!):**
  - In `CreativeStudioModalView` (inside `StudioCreativeModeBuilder.cs`): add compact dismissible **Milestone Offer Banner** (*"Milestone reached! Frame a Photo Diary memory?"* + `Frame Latest` / `Dismiss`) + per-diary-row **`Frame`** & **`Recall`** buttons + `"Framed on Desk"` badge on the active framed entry.
  - In `EnvironmentAndDeskSlotsController.cs`: expose unlocked `MilestoneLantern` / `MemoryHourglass` keepsakes and `AuroraGlaze` / `KintsugiGold` teacups alongside existing defaults (never locking any default!).

#### Checkpoint `CP-1` (End of Phase 1)
- **Automated Tests:**
  - `pytest tests/python/test_schema_contract.py` (3-way `PhotoWallState` parity) + `tools/parity/check_parity.py` (exit `0`).
  - NEW `unity-miyuki-desktop/Assets/Tests/EditMode/DesktopLivingPhotoWallTests.cs`: join-semilattice commutativity/associativity/idempotency, DPAPI persistence, zero temp disk files, `<=512px` texture resize & disposal, milestone offer trigger & dedup, remote-only metadata fallback, non-overlapping Keepsake vs. Radio raycast, ASMR guard, and UI `Frame`/`Recall` actions.
  - NEW/Extended `unity-miyuki-desktop/Assets/Tests/PlayMode/Phase17CreativeStudioPlayModeTests.cs`: live GPU framing of encrypted Photo Diary entry onto `Prop_FramedWallArt` + 3D click recollection + commemorative keepsake render.
  - `StudioEditMode` & `StudioPlayMode`: verify `MiyukiUnityBridge` parity, `RegisteredInteractableCount == 5` intact, and all 11 `Baseline*` constants preserved.
- **Visual QA Gate (`1280×720` PNGs inspected via `read_file`):**
  - `renders/round_c4/living_photo_wall_desk_studio.png` (framed encrypted photo crisp on `Prop_FramedWallArt`, commemorative `MilestoneLantern` / `AuroraGlaze` visible on desk)
  - `renders/round_c4/living_photo_wall_diary_modal_studio.png` (Photo Diary modal showing Milestone Offer banner, `Framed` badge, and `Frame` / `Recall` row actions with zero clipping)
  - `renders/phase6_story_asmr_closeup.png` (Option 1 Visible-Hands ASMR intact)

---

### Phase 2 — Android Living Photo-Wall, Three.js 3D Desk Wall Art & Keepsakes, Compose UI & Final Audit

#### 2A. Android Three.js Viewer (`deskPhotoWall.js` + `bridge.js` + `vrmaPlayer.js`)
- **NEW `android-companion-app/app/src/main/assets/viewer/src/deskPhotoWall.js`** (acyclic ES module; added to `ViewerTestBundle.kt` `MODULE_ORDER`):
  - Resolves `Room_WallArt` (`Mat_Wall_EmblemCanvas`), `Room_WallFrame`, and `Room_Teacup` (`Mat_Porcelain_White`) inside `viewerState.studioRoomRoot` (`miyuki_studio_room.glb` — **0 new GLBs**, `assets/models/` stays strictly `5` files!).
  - `setDeskWallArtDataUrl(dataUrl)`: validates `^data:image/jpeg;base64,[A-Za-z0-9+/=]+$` & length `<= 140_000`, loads into `THREE.Texture` (`SRGBColorSpace`), disposes previous runtime texture, applies to `Room_WallArt` (restoring original canvas texture when empty/reset).
  - `setDeskKeepsakeVisual(slotId)`: builds lightweight procedural `THREE.Group` keepsake (`CrystalSnowflake`, `SakuraPrism`, `StarlightOrrery`, `AcademyCrest`, `MilestoneLantern`, `MemoryHourglass`) seated cleanly on the desk surface (`y = 0.96`) with thermal tier gating (`severe` disables emissive pulse/point lights).
  - `setDeskTeacupStyle(styleId)`: applies palette/roughness glaze tint cleanly to `Room_Teacup` (`PorcelainSnowflake` through `KintsugiGold`).
  - `tryRaycastDeskMemorySlot(pointerNDC)`: raycasts `Room_WallArt`, `Room_WallFrame`, and active keepsake mesh when `studioRoomRoot.visible && !viewerState.isArPassthrough` → returns `'WallArtFrame'` or `'DeskKeepsake'` + pulses warm rim highlight + calls `notifyAndroid('onDeskMemorySlotTapped', slotKind)`.
- **`vrmaPlayer.js` & `state.js`:** Register `viewerState.onDeskMemorySlotTapFn` hook in `attachPointerListeners` when avatar raycast misses (`hits.length === 0`) and `!viewerState.isArPassthrough`.
- **`bridge.js` & `VrmWebViewViewport.kt` & `MiyukiViewportBackend.kt` & `UnityViewportBackend.kt`:**
  - Expose 3 new bridge methods (`setDeskWallArtDataUrl`, `setDeskKeepsakeVisual`, `setDeskTeacupStyle`) + `@JavascriptInterface @JvmOverloads fun onDeskMemorySlotTapped(slotKind: String = "")` (strictly allowlisted to `WallArtFrame` / `DeskKeepsake`).
  - Update `tests/python/test_android_viewer_js_modules.py` `EXPECTED_BRIDGE_METHODS` (`48 -> 51`) + add JS module smoke checks for `deskPhotoWall.js` (texture disposal, data URL validation, acyclic DAG, `index.html < 120` lines).

#### 2B. Android Delegate, Voiced Recollection & Compose UI (`MainScreenViewModel.kt < 1550`!)
- **NEW `android-companion-app/.../ui/main/LivingPhotoWallDelegate.kt`** (owns `StateFlow<PhotoWallUiState>` so `MainScreenViewModel.kt` stays `<= 1546 < 1550` lines!):
  - Hydrates `PhotoWallState` on startup and after `performLanSync`, pushing the framed photo (`StudyImageDecoder.decodeSampledBitmapFromBytes(bytes, 512)` → JPEG q82 base64 in RAM on `ioDispatcher`), keepsake, and teacup glaze to `viewportController` once bridge is ready!
  - Detects newly distilled/pinned `Milestones` or `Projects` memory blocks not in `seenMilestoneMemoryIds`, unlocks additive commemorative keepsakes/glazes, and exposes `pendingOfferMemory`.
  - Handles `framePhotoOnDesk(entryId, memoryBlockId?)`, `selectKeepsake(slotId)`, `selectTeacupStyle(styleId)`, `dismissMilestoneOffer()`, and `recollectMemory(slotKind, entryId?)` (debounced `4500ms` single-flight `GeminiNanoEngine` with grounded offline fallback + `VoiceAndLipSyncManager` + `CompanionBondDelegate.recordInteraction` + Option 1 ASMR guard).
- **`StudioPhotoDiaryTab.kt` & `StudioBottomSheetRouter.kt`:**
  - Add optional defaulted parameters (`photoWallState: PhotoWallUiState = PhotoWallUiState()`, `onFramePhotoOnDesk`, `onRecollectPhoto`, `onSelectKeepsake`, `onSelectTeacupStyle`, `onDismissMilestoneOffer`) so legacy `MainScreenComposeTest` calls keep compiling while adding new tests!
  - Render:
    1. Dismissible **Milestone Framing Offer** card when `pendingOfferMemory != null`.
    2. Compact **Desk Keepsake & Teacup Glaze** selector chips (unlocked milestone items highlighted with a subtle star badge; all `>= 48.dp` accessible touch targets!).
    3. Per-photo **`Frame`** (`"Framed"` active state) + **`Recall`** `48.dp` buttons on both local and remote-synced photo cards.

#### Checkpoint `CP-2` (Final Full Verification, Visual QA & Adversarial Audit)
- **Automated Tests:**
  - NEW `android-companion-app/.../ai/LivingPhotoWallTest.kt`: `mergePhotoWallStates` commutativity/associativity/idempotency, Desktop JSON cross-platform round-trip + legacy bundle compat, TOCTOU catchup delta, `<=512px` RAM downsampler, milestone unlock + dedup, debounced offline recollection + ASMR guard, and `MainScreenViewModel.kt < 1550` check.
  - Update `MainScreenComposeTest.kt` (`compileDebugAndroidTestKotlin` verified) to test the Milestone Offer card, Keepsake/Teacup chips, and `Frame`/`Recall` buttons.
  - Run **independent read-only `/boost` Adversarial Auditor** across the full diff (`Desktop + Studio + Shared Core + Schema + Android + Three.js`).
  - Fix every audit finding, then run **full uncached `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1`** AFTER the final edit (`check_parity.py`, `pytest tests/python`, Desktop EditMode, Desktop GPU PlayMode, Studio EditMode, Studio GPU PlayMode, uncached Android `testDebugUnitTest` + `lintDebug`, XML freshness, Android VRM SHA-256 lock, Studio 11 `Baseline*` constants, `0` root `unity_*.log`, `ComfyUI\.venv` untouched) + `compileDebugAndroidTestKotlin`.
  - Inspect all regenerated `1280×720` PNG renders via `read_file` before reporting complete!

---

## 6. Ready-to-Copy `/boost` Execution Prompts

### Phase 1 Prompt — Schema, LAN Sync, Shared Core 3D Living Photo-Wall & Desktop Engine (`CP-1`)
```text
/boost Implement Phase 1 of `#6 (C4) Living Photo-Wall & Keepsake Memory Triggers` per the approved plan:
1. Add optional `photoWallState` (`$defs/PhotoWallState`, 11 fields, `additionalProperties: false`) to `schemas/companion_dto_v2.schema.json` + 3-way parity & negative checks in `tests/python/test_schema_contract.py`.
2. Implement 1:1 commutative, associative, idempotent `MergePhotoWallStates` / `mergePhotoWallStates` in Desktop `LanSyncMergeEngine.cs` and Android `LanSyncMergeEngine.kt`, wired into `CompanionBackupSerializer.cs`, `DesktopStateRepository.cs`, `LanQrSyncService.cs` (main-thread event), `CompanionModels.kt`, `PhotoDiaryStoreManager.kt`, and `ChatAndMemoryStore.kt` (with TOCTOU catchup).
3. Upgrade Shared Core `DeskSlotHelper.cs`, `DeskSlotsController.cs`, `CozyStudyDeskStageBuilder.cs`, `MiyukiBackdropController.cs`, and BOTH Desktop & Studio `MiyukiUnityBridge.cs` with RAM-only `<=512px` `SetDeskWallArtFromImageBytes` (zero disk temp files, deterministic `Texture2D` disposal), procedural placeholder card for remote-only photos, additive milestone keepsakes (`MilestoneLantern`, `MemoryHourglass`) & teacup glazes (`AuroraGlaze`, `KintsugiGold`), and non-overlapping `TryRaycastDeskMemorySlot` (keeping `MiyukiClickableRoomObjectController` at `RegisteredInteractableCount == 5`!).
4. Implement Desktop `LivingPhotoWallService.cs` (milestone trigger + dedup, debounced single-flight LLM + bilingual offline fallback voiced recollection, Bond XP cooldown, Option 1 ASMR guard), wire 3D clicks in `DesktopCursorAndTouchController.cs`, and add Milestone Offer banner + `Frame`/`Recall` actions in `StudioCreativeModeBuilder.cs` / `CreativePhotoDiarySection.cs` / `EnvironmentAndDeskSlotsController.cs` (strictly keeping `DesktopCompanionUi.cs < 650`, `DesktopUiView.cs < 700`, `Modules.Count == 15`, `_controllers.Count == 15`).
5. Add `DesktopLivingPhotoWallTests.cs` + GPU PlayMode captures (`renders/round_c4/living_photo_wall_desk_studio.png`, `renders/round_c4/living_photo_wall_diary_modal_studio.png`), verify `check_parity.py`, `pytest`, Desktop/Studio EditMode & GPU PlayMode, and inspect the 1280x720 PNGs via `read_file` before pausing at CP-1.
```

### Phase 2 Prompt — Android Living Photo-Wall, Three.js 3D Desk Wall Art & Final Audit (`CP-2`)
```text
/boost Implement Phase 2 of `#6 (C4) Living Photo-Wall & Keepsake Memory Triggers` per the approved plan:
1. Add acyclic Three.js module `android-companion-app/app/src/main/assets/viewer/src/deskPhotoWall.js` (reuse `Room_WallArt`, `Room_WallFrame`, `Room_Teacup` in `miyuki_studio_room.glb` + lightweight procedural keepsakes; 0 new GLBs in `assets/models/`; `<=512px` validated JPEG data URL texture with explicit prior `THREE.Texture.dispose()`; thermal tier gating; tap raycast via `vrmaPlayer.js` -> `onDeskMemorySlotTapped`). Update `bridge.js`, `state.js`, `VrmWebViewViewport.kt`, `MiyukiViewportBackend.kt`, `UnityViewportBackend.kt`, `ViewerTestBundle.kt`, and `tests/python/test_android_viewer_js_modules.py` (`48 -> 51` bridge methods).
2. Add `LivingPhotoWallDelegate.kt` (own `StateFlow<PhotoWallUiState>`, RAM-only `StudyImageDecoder` `<=512px` JPEG encoder, milestone unlock/offer detection, debounced `GeminiNanoEngine` + offline fallback voiced recollection, Bond XP, Option 1 ASMR guard) wired on `MainScreenViewModel.kt` keeping `MainScreenViewModel.kt < 1550` lines!
3. Upgrade `StudioPhotoDiaryTab.kt` (optional defaulted params), `StudioBottomSheetRouter.kt`, and `MainScreenComposeTest.kt` with Milestone Offer card, `48.dp` Keepsake/Teacup chips, and per-photo `Frame` / `Recall` buttons.
4. Add `LivingPhotoWallTest.kt`, run an independent read-only adversarial audit across all Phase 1 + Phase 2 changes, fix any findings, run full uncached `scripts/verify_all.ps1` + `compileDebugAndroidTestKotlin` AFTER the final edit, and inspect regenerated `1280x720` PNGs via `read_file` before presenting results for commit/push.
```

---

## 7. Decisions Needed Before Coding

1. **Plan Persistence:** Save a permanent copy of this plan to `docs/LIVING_PHOTO_WALL_C4_PLAN.md`? *(Recommended: Yes)*
2. **Additive Milestone Unlocks:** Confirm keeping **all 4 existing keepsakes & 4 existing teacups unlocked by default** while making the 4 new commemorative items (`MilestoneLantern`, `MemoryHourglass`, `AuroraGlaze`, `KintsugiGold`) milestone-unlocked? *(Recommended: Yes — preserves zero-lock policy)*
3. **Execution Cadence:** Run **Phase 1 first and pause at `CP-1`** for your visual inspection of the Desktop 3D Photo-Wall renders, or run **Phase 1 → `CP-1` Visual QA → Phase 2 → `CP-2` Final Audit** continuously in one go? *(Recommended: Phase 1 → `CP-1` pause first, or continuous if you prefer!)*
