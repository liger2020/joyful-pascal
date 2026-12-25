# Roadmap `#3` (`U8`) — Audio-Driven ARKit-52 Lip-Sync & Micro-Expression Co-Articulation (`/boost` Implementation Plan)

> [!IMPORTANT]
> **Goal:** Upgrade Shiba Miyuki's speech and singing animation across **Windows Desktop (`unity-miyuki-desktop`)**, **Unity Studio (`unity-miyuki-studio`)**, **Shared Core (`packages-shared/com.joyfulpascal.miyuki.core`)**, and **Android Pixel 10 Pro XL (`android-companion-app`)** from 5 coarse mutually-exclusive vowels (`aa/ih/ou/ee/oh`) to a **zero-VRAM (`0 MB` GPU), `<2.5 ms/frame` CPU audio + phoneme/prosody ARKit-52 co-articulation engine** with crisp bilabials (`p/b/m`), labiodentals (`f/v`), sibilant/tongue cues, stressed-syllable brow lifts, warm cheek squints, soft breath inhales, a **deterministic Webcam vs. TTS Facial Blend Arbiter**, and **3-tier retargeting** across every avatar topology.

---

## 1. Grounded Codebase Reality & 3-Tier Retargeting Architecture

Binary inspection of our bundled VRMs confirmed three distinct avatar blendshape topologies that U8 must drive cleanly **without modifying any locked VRM file**:

| Avatar Topology | Concrete Models in Repo | Face Blendshapes Available | U8 Retargeting Strategy |
| :--- | :--- | :--- | :--- |
| **Tier 1 — Pure ARKit-52** | Imported PBR / third-party GLB/VRM (`HasArkit52Fallback == true`) | Up to 52 canonical ARKit blendshapes | Direct 22-channel ARKit-52 speech + prosody drive (`jawOpen`, `mouthClose`, `mouthFunnel`, `mouthPucker`, `mouthRollLower/Upper`, `mouthPressL/R`, `mouthStretchL/R`, `mouthSmileL/R`, `mouthLowerDownL/R`, `mouthUpperUpL/R`, `mouthShrugUpper`, `tongueOut`, `browInnerUp`, `browOuterUpL/R`, `cheekSquintL/R`) |
| **Tier 2 — Hybrid VRM 1.0 + ARKit-52** | `local-3d-studio` v8 / PerfectSync VRMs (`DetectedArkit52Count > 0`, `HasArkit52Fallback == false`) | Both VRM 1.0 presets AND ARKit-52 shapes | Direct ARKit-52 speech + upper-face channels written *after* VRM10 update while zeroing overlapping VRM10 vowel presets (`aa/ih/ou/ee/oh`) so mouths are never double-driven |
| **Tier 3A — VRM 1.0 + 5 Custom Micro-Expressions** | Desktop/Studio `shiba_miyuki.vrm` & Android `shiba_miyuki_v2_mobile.vrm` (20 face morphs) | 18 VRM10 presets + `cheekBlush`, `softCatSmile`, `sleepyHalfLid`, `curiousPout`, `yawnOpen` | Simultaneous **multi-vowel chords** (`aa/ih/ou/ee/oh` blended concurrently), crisp bilabial closure dips (`mouthClose` rapidly suppressing open vowels on `p/b/m`), `f/v` tuck (`ih/ou` + `curiousPout`), stressed-syllable micro-brow lift (`surprised <= 0.16`), warm speech squint (`softCatSmile` + `cheekBlush`), and soft inhale (`ou` + micro-`yawnOpen`) |
| **Tier 3B — Locked Base VRM 1.0** | Android locked `shiba_miyuki.vrm` (`SHA256: 2E8F9167…D031FF`, 15 face morphs) | 18 VRM10 presets only | Simultaneous multi-vowel chords + bilabial closure dips + gentle prosodic emphasis accents (`surprised <= 0.14`, warm `happy <= 0.14`, emphasis blink modulation) — **0 bytes modified on locked VRM** |

### Core Signal Pipeline (`0 MB` GPU VRAM · `<1.0 ms/frame` CPU · Zero External Downloads)

```mermaid
flowchart LR
    PCM["Live PCM Window (512 samples)<br/>Kokoro 24kHz · VOICEVOX 24kHz<br/>Curated OGG · Singing PCM"] --> DSP["6-Band Bark/Formant Goertzel DSP<br/>RMS · Onset · ZCR · F1/F2 · Fricative"]
    PHON["Phoneme / Mora / SAPI-5 Viseme<br/>VOICEVOX Consonants · EN/JA G2A<br/>SAPI SpVoiceStatus.VisemeId · Android onRangeStart"] --> FUSE["SpeechArticulationEngine<br/>Lookahead Co-Articulation + Prosody<br/>(brow lift · cheek squint · breath inhale)"]
    DSP --> FUSE
    FUSE --> SCALE["Style & Mode Scaler<br/>AnimeToon (crisp clamp) vs PBR (full)<br/>Option 1 ASMR Whisper Guard (0.55x)"]
    SCALE --> ARB["FacialBlendArbiter<br/>Live Speech owns mouth/jaw<br/>Webcam owns eyes/gaze + blends brows"]
    ARB --> RET["3-Tier Retargeter<br/>Tier 1 Pure ARKit-52 · Tier 2 Hybrid<br/>Tier 3A VRM+Micro · Tier 3B Locked VRM"]
```

### Key Guardrails & Protected Contracts Enforced
- **Zero VRM / Asset Lock Violations:** Android `shiba_miyuki.vrm` SHA-256 (`2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`) and `assets/models/` count (`== 5`) remain untouched; Desktop/Studio `shiba_miyuki.vrm` SHA-256 unchanged; zero new tracked binaries `>10 MiB`.
- **Desktop / Studio Parity & Structural Caps:** Shared engine lives in `packages-shared/com.joyfulpascal.miyuki.core/Runtime/`; `MiyukiUnityBridge.cs` stays 100% parity-locked across Desktop and Studio (`check_parity.py`); `DesktopCompanionApp.Modules.Count == 15`; `DesktopCompanionUi._controllers.Count == 15`; `Platform/Win32` count `== 6` (extend existing `WindowsSapiVoice.cs` rather than adding a 7th Win32 file); zero `DllImport` in `UI/*.cs`; zero `Find*` in `Update()`/`LateUpdate()`; all 11 Studio `Baseline*` constants preserved.
- **Android Line & Queue Caps:** `MainScreenViewModel.kt` stays strictly `< 1,550` lines (currently `1,500`; add `<= 8` lines); high-frequency articulation frames use **`evalTransientJsIfReady`** (`VrmWebViewViewport.kt`) and **`sendTransientIfReady`** (`UnityViewportBackend.kt`) so `pendingScripts` / `pendingEnvelopes` never flood before WebView/Unity readiness.
- **Option 1 Visible-Hands ASMR Contract:** During `AsmrHeadRest`, whisper speech scales mouth amplitude to `0.55x`, suppresses sharp `surprised` brow spikes, dampens `ApplyCoupledJawAndHeadSyllableMotion` head pitch to `<= 0.12x` so Miyuki's cheek stays gently planted on her visible hands, keeps `HoloKeyboard` hidden, and keeps resting limbs locked.
- **Multi-Avatar Isolation (`MiyukiAvatarContext`):** Secondary squad avatars keep independent articulation dampers and never touch primary global state.

---

## 2. Bounded 2-Phase Delivery Plan (`/boost` Cadence)

### Phase 1 (`CP-1`) — Shared Core Engine, Desktop/Studio ARKit-52 Co-Articulation, All 5 Desktop Audio Paths & Facial Blend Arbiter

#### 1.1 Cross-Language Golden Vectors
- **NEW `tests/golden/u8_arkit52_lipsync_vectors.json`**:
  - Deterministic test vectors covering:
    1. Pure-PCM spectral frames (bilabial silence dip, open `/a/` formant peak, rounded `/u/` low-F2, spread `/i/` high-F2, high-ZCR `/s/`/`/f/` fricative).
    2. EN & JA grapheme/phoneme co-articulation sequences (`"please"`, `"very"`, `"thought"`, `"shiba"`, `"ありがとう"`, `"amazing!"`, `"really?"`).
    3. `AnimeToon` vs `SemiRealisticPBR` vs `AsmrWhisper` amplitude-scaled ARKit-52 frames + VRM10 Tier-3 projection outputs.

#### 1.2 Shared Core (`packages-shared/com.joyfulpascal.miyuki.core/Runtime/`)
- **NEW `SpeechArticulationEngine.cs`** (pure C#, zero per-frame heap allocations, zero Unity `Find*`):
  - `SpeechArticulationFrame` struct: 16 compact symmetric/individual speech & prosody weights (`JawOpen`, `MouthClose`, `MouthFunnel`, `MouthPucker`, `MouthRollLower`, `MouthRollUpper`, `MouthPress`, `MouthStretch`, `MouthSmile`, `MouthLowerDown`, `MouthUpperUp`, `MouthShrugUpper`, `TongueOut`, `BrowInnerUp`, `BrowOuterUp`, `CheekSquint`, `BreathInhale`, `SyllableStress`, `AudioRms`, plus projected 5-vowel chord `Aa`, `Ih`, `Ou`, `Ee`, `Oh`).
  - `AcousticFeatureExtractor`: 512-sample Hann-windowed 6-band Goertzel filterbank (`F0 180 Hz`, `F1L 420 Hz`, `F1H 780 Hz`, `F2L 1350 Hz`, `F2H 2250 Hz`, `Fric 4800 Hz`) + RMS + onset energy delta + ZCR, running in `<0.3 ms/frame` with zero allocations.
  - `SpeechPhonemeCoarticulator`: EN + JA text/mora/SAPI-viseme co-articulation timeline with anticipatory lip rounding, bilabial `p/b/m` closure pulses, labiodental `f/v` lower-lip roll, alveolar/dental `th/l/t/d/n` tongue cue, sibilant `s/z/sh/ch` stretch, and punctuation prosody (`?` brow raise, `!` stressed brow+cheek squint, `,`/`…` inhale).
  - `SpeechArticulationDamper`: asymmetric per-channel exponential smoothing (`22 ms` snappy bilabial closure, `32 ms` mouth open, `78 ms` release, `95 ms` upper-face prosody) + `AnimeToon` vs `SemiRealisticPbr` vs `AsmrWhisper` profile scaling.
  - `FacialBlendArbiter`: deterministic blend policy when `ILivePoseOverrideProvider` (Webcam Mocap) overlaps active TTS/Singing speech — smooth `120 ms` cross-fade giving speech ownership of mouth/jaw/visemes while preserving webcam eyes/gaze/blinks and clamped upper-face brow/cheek blending.
- **MODIFY `Arkit52BlendShapeRemapper.cs`**:
  - Add `SpeechArkit52ShapeNames` (22 canonical ARKit-52 speech & prosody targets) and `EvaluateSpeechCoarticulationArkit52Weights(in SpeechArticulationFrame frame, ...)` so both Pure ARKit-52 (Tier 1) and Hybrid VRM10+ARKit-52 (Tier 2) meshes receive direct ARKit-52 lip-sync & micro-expression channels.
- **MODIFY `MiyukiFacialExpressionController.cs`**:
  - Add `SetRenderProfile(ResolvedAvatarRenderProfile profile)` and `SetSpeechArticulationTarget(in SpeechArticulationFrame frame)` / `StepSpeechArticulation(float dt, bool isSpeaking, bool isAsmrHeadRest)`.
  - Implement 3-tier flush (Tier 1 Pure ARKit-52, Tier 2 Hybrid VRM10+ARKit-52 zeroing conflicting VRM10 vowels when ARKit mouth channels are bound, Tier 3 VRM10 multi-vowel chords + custom micro-expressions).
  - Dampen `ApplyCoupledJawAndHeadSyllableMotion` head pitch by `0.12x` when `isAsmrHeadRest == true` so Miyuki's cheek stays planted on her hands during ASMR whispers.
  - Integrate `FacialBlendArbiter` into `ApplyLivePoseOverrideFrame` / `SampleActiveSpeechVisemesForDance`.
- **MODIFY `unity-miyuki-desktop/Assets/Scripts/Avatar/MiyukiUnityBridge.cs` & `unity-miyuki-studio/Assets/Scripts/MiyukiUnityBridge.cs`** (100% parity-locked!):
  - Sync `ActiveRenderProfile` into `ExpressionController` on `ResolveReferences`, `RebindAvatarRoot`, and `SetAvatarRenderStyle`.
  - Expose `SetSpeechArticulationTarget(in SpeechArticulationFrame frame)` (and keep legacy `SetViseme` / `SetCoarticulatedVisemeTarget` 100% backward compatible!).
  - Route `LateUpdate()` live-pose webcam branch through `FacialBlendArbiter` when `IsSpeaking` is true instead of skipping speech co-articulation!

#### 1.3 Desktop Voice, SAPI-5, VOICEVOX, Curated Clips & Singing Wiring
- **MODIFY `unity-miyuki-desktop/Assets/Scripts/Core/Contracts/IVoiceProvider.cs` & `VoiceTypes.cs`**:
  - Add optional `IVisemeVoiceProvider : IVoiceProvider` exposing `int CurrentVisemeId { get; }` (SAPI 5 viseme `0..21`, `-1` when idle) and add optional `string consonant` / `string phoneme` field on `PhonemeVisemeSlice` (backward-compatible default `""`).
- **MODIFY `unity-miyuki-desktop/Assets/Scripts/Platform/Win32/WindowsSapiVoice.cs`** (no new Win32 file; keeps count `== 6`):
  - Poll `status.VisemeId` from the existing `SpVoiceStatus` struct during `Speak` progress loop and expose via `IVisemeVoiceProvider.CurrentVisemeId` (thread-safe `volatile int`, reset to `-1` on stop/done).
- **MODIFY `unity-miyuki-desktop/Assets/Scripts/Services/Voice/VoiceVoxClient.cs`**:
  - Preserve Japanese consonant phonemes (`p/b/m/f/v/s/sh/z/ch/ts/t/d/n/r/k/g/w/y/N`) on `PhonemeVisemeSlice` when parsing `/audio_query` moras so bilabials and fricatives articulate accurately during Japanese speech!
- **MODIFY `unity-miyuki-desktop/Assets/Scripts/Services/Voice/DesktopVoiceManager.cs`**:
  - Upgrade `TickNeuralLipSync` (Kokoro 24 kHz PCM + EN co-articulation, VOICEVOX 24 kHz PCM + consonant mora timeline, Curated `.ogg` clips extracting readable PCM samples safely with graceful timeline fallback) and `TickSapiLipSync` (using `IVisemeVoiceProvider.CurrentVisemeId` when available, falling back to EN/JA co-articulation cadence) to emit `SpeechArticulationFrame` to `_bridge.SetSpeechArticulationTarget(...)` while retaining `PreUtteranceBreathSeconds` inhale shaping!
- **MODIFY `unity-miyuki-desktop/Assets/Scripts/Services/Voice/MiyukiSingingService.cs`**:
  - Retain synthesized `float[] _activeVocalSamples` + `int _activeVocalSampleRate` (released cleanly on stop/dispose) and feed live 24 kHz vocal PCM + lyric/note vowel & vibrato into `SpeechArticulationEngine` for rich singing articulation!

#### 1.4 Phase 1 Tests, Independent Audit & Visual QA (`CP-1`)
- **NEW `unity-miyuki-desktop/Assets/Tests/EditMode/DesktopArkit52LipSyncTests.cs`**:
  - Verifies `tests/golden/u8_arkit52_lipsync_vectors.json` parity, zero-GC hot path (`AcousticFeatureExtractor` + `SpeechArticulationDamper`), SAPI 5 viseme `0..21` mapping, VOICEVOX consonant timeline, Tier 1/2/3 retargeting (pure ARKit-52, hybrid VRM+ARKit-52 non-double-driving, `shiba_miyuki.vrm` multi-vowel chord + bilabial closure), `AnimeToon` vs `SemiRealisticPbr` scaling, `FacialBlendArbiter` (Webcam + TTS overlap), and Option 1 ASMR head-pitch damping.
- **NEW `unity-miyuki-studio/Assets/Tests/EditMode/StudioArkit52LipSyncTests.cs`**:
  - Verifies Studio bridge parity (`SetSpeechArticulationTarget`, `ActiveRenderProfile` propagation, Webcam+TTS arbiter).
- **UPDATE `unity-miyuki-desktop/Assets/Tests/PlayMode/Phase910PlayModeTests.cs`** (or dedicated PlayMode test):
  - Captures `1280×720` GPU renders in `renders/round_u8/`:
    - `lipsync_coarticulation_bilabial_studio.png` (crisp bilabial closure + warm cheek squint)
    - `lipsync_coarticulation_open_vowel_studio.png` (open vowel + stressed-syllable brow emphasis)
- Run **independent read-only `/boost` Phase 1 Adversarial Auditor** → fix all findings → run full `scripts/verify_all.ps1` → inspect `renders/round_u8/*.png` & `renders/phase6_story_asmr_closeup.png` via `read_file` → **pause for user approval before Phase 2**.

---

### Phase 2 (`CP-2`) — Android Kotlin Co-Articulation, Transient Bridge, Three.js `lipSyncCoarticulation.js`, Unity UaaL Parity & Final Audit

#### 2.1 Android Kotlin Co-Articulation Engine & Voice/Singing Integration
- **NEW `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/voice/SpeechArticulationEngine.kt`**:
  - 1:1 Kotlin port of `SpeechArticulationFrame`, 6-band Goertzel PCM analyzer, EN/JA `SpeechPhonemeCoarticulator` (bilabials, labiodentals, sibilants, tongue/alveolars, punctuation prosody `?`/`!`/`,`, breath inhales), and compact JSON serializer matching `tests/golden/u8_arkit52_lipsync_vectors.json`.
- **MODIFY `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/voice/VoiceAndLipSyncManager.kt`**:
  - Add optional `onSpeechArticulationFrame: (SpeechArticulationFrame?) -> Unit = {}` callback (keeping `onVisemeChanged` 100% intact for UI indicators & legacy tests!).
  - Upgrade `onRangeStart` word sub-stepping (20–30 Hz cadence) and fallback cadence to drive full consonant+vowel+prosody `SpeechArticulationFrame`s (with pre-utterance soft inhale and crisp bilabial closures on `p/b/m`, labiodental `f/v`, question brow lift, exclamation emphasis!).
- **MODIFY `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/voice/MiyukiSingingSynthesizer.kt`**:
  - Analyze each 1024-sample (`46.4 ms`) live 22.05 kHz PCM16 chunk right inside `MiyukiSingingController`'s streaming loop + active `SingingNote` vowel/syllable/vibrato to emit rich `SpeechArticulationFrame`s!
- **MODIFY `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt`** *(strictly `<= 1,508` lines, well below `1,550`)*:
  - Forward `onSpeechArticulationFrame` from `voiceManager` and `singingController` to `viewportController.setSpeechArticulationFrame(...)` (and clear on speech/singing stop).

#### 2.2 Android Viewport Bridge (WebView Transient + Unity UaaL Parity)
- **MODIFY `VrmWebViewViewport.kt`**:
  - `MiyukiBridgeScriptBuilder.buildSetSpeechArticulationFrame(frameJson: String)` (validates compact JSON object with numeric clamped channels `[0..1]`, rejects oversize `>1024` chars & HTML angle brackets).
  - `VrmViewportController.setSpeechArticulationFrame(frameJson: String)` using **`evalTransientJsIfReady(...)`** so 25–30 Hz frames NEVER flood `pendingScripts`!
- **MODIFY `MiyukiViewportBackend.kt`**, **`UnityViewportBackend.kt`**, and **`unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBridge.cs`**:
  - Default no-op `setSpeechArticulationFrame(frameJson: String)` on `MiyukiViewportBackend`, `UnityCommandEnvelopeBuilder.buildSetSpeechArticulationFrame`, **`sendTransientIfReady(...)`** override in `UnityViewportBackend.kt`, and `case "setSpeechArticulationFrame"` handler in `MiyukiMobileBridge.cs`.

#### 2.3 Android Three.js `lipSyncCoarticulation.js` & 52-Method Bridge
- **NEW `android-companion-app/app/src/main/assets/viewer/src/lipSyncCoarticulation.js`** (strictly acyclic ES module importing ONLY `three`, `state.js`, `expressions.js`):
  - Parses & clamps incoming compact articulation JSON (zero per-frame object allocations in `stepLipSyncCoarticulation(dt)` via module-level pooled target/current structs!).
  - Asymmetric smoothing (`22 ms` bilabial closure, `32 ms` mouth open, `78 ms` release, `95 ms` upper-face prosody) + `350 ms` frame expiry fallback.
  - Calibrated `viewerState.resolvedRenderProfile` scaling (`AnimeToon` vs `SemiRealisticPBR`) + `AsmrHeadRest` whisper damping (`0.55x`, head-nod damping) + `PERFORMANCE_TIER_PROFILES` respect (`severe` disables upper-face micro-saccade/brow extras while preserving crisp lip-sync!).
  - **3-tier retargeting:**
    - Pure ARKit-52 (`hasArkit52Fallback`) & Hybrid VRM+ARKit-52 (`arkit52MorphCount > 0`): writes direct ARKit-52 speech & prosody channels after `currentVRM.update(dt)` without double-driving VRM10 vowels.
    - VRM 1.0 + Micro-Expressions (`shiba_miyuki_v2_mobile.vrm`) & Locked Base VRM 1.0 (`shiba_miyuki.vrm`): drives simultaneous blended multi-vowel chords + bilabial closure suppression + gentle micro-expression/emotion prosody accents!
- **MODIFY `state.js`**, **`expressions.js`** (expose `viewerState.arkit52MorphCount` separately from `hasArkit52Fallback`!), **`bridge.js`** (`51 → 52` methods: `setSpeechArticulationFrame`), **`animationLoop.js`**, **`main.js`**, **`ViewerTestBundle.kt`** (add `"lipSyncCoarticulation.js"` before `"bridge.js"`), and **`tests/python/test_android_viewer_js_modules.py`** (`51 → 52` + real Chrome V8 tests verifying golden-vector parity, 3-tier retargeting across Pure ARKit-52 / Hybrid VRM+ARKit-52 / Locked VRM10, `AnimeToon` vs `SemiRealisticPBR` scaling, and `AsmrHeadRest` whisper guard!).

#### 2.4 Phase 2 Tests, Independent Adversarial Audit & Final `CP-2` Verification
- **NEW `android-companion-app/app/src/test/kotlin/com/joyfulpascal/companion/voice/Arkit52LipSyncCoarticulationTest.kt`**:
  - Loads `tests/golden/u8_arkit52_lipsync_vectors.json` and verifies 1:1 Kotlin ↔ C# DSP & phoneme co-articulation parity, `VoiceAndLipSyncManager` `onRangeStart` bilabial/labiodental/question-prosody emission, `MiyukiSingingController` live PCM frame emission, `VrmViewportController` transient drop-when-not-ready behavior (zero `pendingScripts` growth!), and `MiyukiBridgeScriptBuilder` / `UnityCommandEnvelopeBuilder` sanitization.
- Run **independent read-only `/boost` Phase 2 Adversarial Auditor** across all Phase 1 + Phase 2 changes → fix all findings.
- Run **full uncached `scripts/verify_all.ps1` + `:app:compileDebugAndroidTestKotlin`** AFTER the final edit.
- Inspect regenerated `1280×720` PNGs (`renders/round_u8/lipsync_coarticulation_bilabial_studio.png`, `lipsync_coarticulation_open_vowel_studio.png`, and `renders/phase6_story_asmr_closeup.png`) via `read_file`.

---

## 3. Decisions to Confirm Before Starting Phase 1

1. **Plan Persistence:** Save this approved plan to `docs/ARKIT52_LIPSYNC_U8_PLAN.md` in the repository? *(Recommended: Yes)*
2. **Engine Approach:** Use our zero-VRAM (`0 MB` GPU, `<1 ms/frame` CPU) deterministic **6-Band Goertzel Formant/Fricative DSP + EN/JA Phoneme/Mora/SAPI-5 Co-Articulation Engine** (0 MB new binaries, instant offline execution across Kokoro, VOICEVOX, Curated OGG, Windows SAPI 5, Android TTS, and Singing) rather than shipping an external 15 MB ONNX model download? *(Recommended: Yes — zero external downloads, fits all 2026–2030 longevity & `<10 MiB` repo hygiene caps, and cleanly leaves an `ISpeechArticulationBackend` seam if you ever want an optional neural ONNX plugin later)*
3. **Execution Cadence:** Execute **Phase 1 (`CP-1`: Shared Core + Desktop/Studio + Golden Vectors + Visual QA + Audit)** first and pause for visual inspection before starting **Phase 2 (`CP-2`: Android Kotlin + Three.js + Unity UaaL)**, waiting until you request before rebuilding `MiyukiCompanion.exe` / APKs or pushing to GitHub? *(Recommended: Yes)*
