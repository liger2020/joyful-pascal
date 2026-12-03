# BRIEFING — 2026-11-07T07:42:30Z

## Mission
Deep-dive architectural, native integration, core engine, and build toolchain inspection of Miyuki Companion App.

## 🔒 My Identity
- Archetype: explorer
- Roles: codebase inspector, architectural analyst, engine and toolchain specialist
- Working directory: c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\explorer_survey_2
- Original parent: 19e39a16-8940-4826-890f-41fa9661257b
- Milestone: Architectural, Native Integration, Core Engine, and Build Toolchain Deep-Dive

## 🔒 Key Constraints
- Read-only investigation — do NOT implement
- Target environment: Google Pixel 10 Pro XL, Android 36 (compileSdk = 36, minSdk = 31), JDK 21
- Keep metadata in working directory, never place source/test code in .agents/teamwork/
- Self-contained handoff with 5 components: Observation, Logic Chain, Caveats, Conclusion, Verification Method

## Current Parent
- Conversation ID: 19e39a16-8940-4826-890f-41fa9661257b
- Updated: not yet

## Investigation State
- **Explored paths**:
  - `app/build.gradle.kts`, `build.gradle.kts`, `settings.gradle.kts`, `gradle/libs.versions.toml`, `gradle.properties`, `local.properties`
  - `AndroidManifest.xml`, `backup_rules.xml`, `data_extraction_rules.xml`
  - `MainActivity.kt`, `MainScreen.kt`, `MainScreenViewModel.kt`
  - `VrmWebViewViewport.kt`, `app/src/main/assets/viewer/index.html`
  - `VoiceAndLipSyncManager.kt`
  - `GeminiNanoEngine.kt`
  - `DataRepository.kt`, `CompanionModels.kt`
  - `Theme.kt`, `Color.kt`, `Type.kt`
  - `MainScreenViewModelTest.kt`
- **Key findings**:
  1. Gradle Lint Failure: `gradle.properties` line 2 unescaped colon in Windows path (`C:\\Users...` instead of `C\:\\Users...`) triggers `[PropertyEscape]` build failure under `lintDebug`.
  2. Severe Memory Leak: `MainScreenViewModel` holds `VrmViewportController` which holds `var webView: WebView?`, retaining destroyed Activity context across recreation.
  3. WebView Lifecycle & Resource Leak: `VrmWebViewViewport` lacks `onRelease`, never calling `webView.destroy()`, `removeJavascriptInterface`, or canceling WebGL rendering loops.
  4. Stale Closures in JavascriptInterface: Callbacks inside `AndroidBridge` are bound in `factory` lambda and retain stale initial Composable references.
  5. Voice Concurrency Violation: `VoiceAndLipSyncManager.lipSyncFallbackJob` is mutated across TTS IPC thread and Main thread without synchronization.
  6. Conflicting Viseme Generators: Looping phoneme cadence job (`startPhonemeCadenceJob`) and real-time word viseme callback (`onRangeStart`) fire simultaneously, fighting for lip sync state every 95ms.
  7. SpeechRecognizer State Bug: Errored `SpeechRecognizer` instance is reused without reset/destroy, causing `ERROR_CLIENT` failures.
  8. Missing AudioFocus: No `AudioManager` / `AudioFocusRequest` usage for TTS playback or microphone input.
  9. Destructive Database Migration & Missing Index: `CompanionDatabaseHelper.onUpgrade` executes `DROP TABLE IF EXISTS`, wiping all chat history. No index on `timestamp_ms` in `chat_messages`.
  10. Main-Thread I/O: `loadSettings()` runs synchronously on main thread during ViewModel initialization.
  11. Missing `proguard-rules.pro` file despite reference in `app/build.gradle.kts`.
- **Unexplored areas**: None. Complete inspection conducted across all 6 targeted subsystem and architectural areas.

## Key Decisions Made
- Executed actual Gradle builds (`assembleDebug`, `test`, `lintDebug`) to uncover latent build/lint breakages.
- Isolated exact file paths and line numbers for all architectural flaws, threading bugs, and lifecycle leaks to enable immediate remediation.

## Artifact Index
- handoff.md — Comprehensive 5-component architectural and toolchain report
- progress.md — Liveness heartbeat and milestone tracker
- DISPATCH.md — Initial dispatch record
