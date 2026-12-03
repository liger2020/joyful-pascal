# Project: Miyuki Companion App — Audit, Security, Architecture & UI/UX Remediation

## Architecture
- **Application Type**: Offline 3D AI Companion (Android 16 / API 36, target Google Pixel 10 Pro XL).
- **Core Subsystems**:
  1. **3D Viewport**: Offline Three.js + `@pixiv/three-vrm` pipeline inside Android `WebView` via `WebViewAssetLoader`, controlled by `VrmViewportController`.
  2. **Voice & Lip-Sync**: Android native `SpeechRecognizer` + `TextToSpeech` with real-time phoneme/viseme mapping (`VoiceAndLipSyncManager`).
  3. **On-Device AI**: Google ML Kit GenAI Prompt API (`com.google.mlkit:genai-prompt`) targeting Google AICore Gemini Nano on Pixel 10 Pro XL, with contextual fallback persona engine (`GeminiNanoEngine`).
  4. **Persistence & Data**: SQLite (`CompanionDatabaseHelper`) for chat transcripts and pinned memories, encrypted/secure storage for settings, and custom model importer (`DataRepository`).
  5. **UI & Compose Layout**: Modern Jetpack Compose UI with Top HUD bar, 3D viewport canvas, collapsible bottom chat card, Studio bottom sheet, Material 3 theming (`MainScreen`).

## Feature Inventory
| # | Feature | Description | Milestone | Source |
|---|---------|-------------|-----------|--------|
| 1 | Gradle & Lint Cleanliness | Fix Windows path escape in `gradle.properties:2` (`[PropertyEscape]`), ensure clean compile & lint | M1 | survey |
| 2 | Backup & Data Extraction Security | Link `data_extraction_rules.xml` & `backup_rules.xml` in manifest, exclude private DB/prefs | M1 | survey |
| 3 | Network Security & Cleartext Policy | Add `network_security_config.xml` with `cleartextTrafficPermitted="false"`, manage transitive permissions | M1 | survey |
| 4 | Proguard & Cold-Boot Theme | Add `proguard-rules.pro`, eliminate cold-boot white flash by inheriting dark theme | M1 | survey |
| 5 | Encrypted Data Storage | Protect chat messages, memory facts, and companion settings against physical/unauthorized extraction | M2 | survey |
| 6 | Database Migration & Indexing | Non-destructive SQLite migration, add index on `timestamp_ms`, transactional batch deletes | M2 | survey |
| 7 | Custom Model Import Validation | Restrict picker MIME types, validate `glTF` magic header (`0x46546C67`), enforce 100MB cap | M2 | survey |
| 8 | Viewport Memory Leak Fix | Decouple `MainScreenViewModel` from direct `WebView` handle to prevent Activity context leak | M3 | survey |
| 9 | WebView Lifecycle Disposal | Add `onRelease` to `AndroidView`, invoke `destroy()`, remove JS interface, stop WebGL loop | M3 | survey |
| 10 | JS Bridge Evaluation Hardening | Replace vulnerable `replace("'", "")` with robust JSON serialization (`JSONObject.quote`) | M3 | survey |
| 11 | Audio & Lip-Sync Concurrency Fix | Reconcile cadence loop and TTS `onRangeStart` visemes, thread-safe `lipSyncFallbackJob` | M3 | survey |
| 12 | SpeechRecognizer Error Recovery | Cleanly destroy and re-create `SpeechRecognizer` on error instead of reusing dead instance | M3 | survey |
| 13 | AI Stream Cancellation Safety | Preserve partial assistant message on cancel, ensure `isStreaming` state resets | M3 | survey |
| 14 | Pixel 10 Pro XL Cutout & Insets | Adapt Top HUD to punch-hole cutout (`displayCutout` / `safeDrawing`), fix IME double padding | M4 | survey |
| 15 | Studio Bottom Sheet Polish | Remove hardcoded 460dp height limit, add `imePadding()`, fix tab title truncation | M4 | survey |
| 16 | Touch Target Accessibility | Enlarge 17 interactive controls to >= 48dp x 48dp (`minimumInteractiveComponentSize`) | M4 | survey |
| 17 | Responsive Top HUD & Nano Pill | Prevent Row 2 text/button collision on 412dp screen, add weight constraint to status pill | M4 | survey |
| 18 | Smooth Chat Auto-Scroll & Empty State | Eliminate stutter on 120Hz display by avoiding animated scrolls per token; add empty state card | M4 | survey |
| 19 | Material 3 Dynamic Theming & Semantics | Enable full M3 color tokens in `Theme.kt`, replace raw hex colors, add TalkBack roles | M4 | survey |
| 20 | Build, Lint & Regression Verification | Verify `assembleDebug`, `lintDebug`, unit tests, and write comprehensive `AUDIT_REPORT.md` | M5 | survey |

## Milestones
| # | Name | Scope | Dependencies | Status |
|---|------|-------|-------------|--------|
| M1 | Build Toolchain, Lint & Manifest Security | `gradle.properties`, `AndroidManifest.xml`, `network_security_config.xml`, `data_extraction_rules.xml`, `backup_rules.xml`, `proguard-rules.pro`, `themes.xml` | none | DONE |
| M2 | Secure Storage, DB Hardening & Model Import | `DataRepository.kt`, `MainScreenViewModel.kt` (settings load dispatch), SQLite encryption & indexes, model validation | M1 | DONE |
| M3 | Architecture, Viewport Lifecycle & Audio Concurrency | `VrmWebViewViewport.kt`, `MainScreenViewModel.kt`, `VoiceAndLipSyncManager.kt`, `GeminiNanoEngine.kt` | M1, M2 | DONE |
| M4 | UI/UX, Pixel 10 Pro XL Layout & Accessibility | `MainScreen.kt`, `Theme.kt`, `Color.kt`, `Type.kt` | M3 | DONE |
| M5 | Build, Lint & Final Audit Verification | Comprehensive Gradle build, Android Lint, feature regression check, `AUDIT_REPORT.md` | M1, M2, M3, M4 | DONE |

## Interface Contracts
### `VrmViewportController` ↔ `VrmWebViewViewport`
- `evalJs(script: String)` must serialize parameters with `org.json.JSONObject.quote` to eliminate string interpolation attacks.
- `controller.webView` must not be strongly retained across configuration changes by `MainScreenViewModel`.
- `AndroidView` `onRelease` must call `webView.destroy()` and remove Javascript interfaces.

### `VoiceAndLipSyncManager` ↔ `VrmViewportController`
- `onVisemeChanged: (String) -> Unit` receives thread-safe viseme updates without fighting between cadence timers and TTS range callbacks.
- `SpeechRecognizer` must reset internal state on `ERROR_NO_MATCH`, `ERROR_SPEECH_TIMEOUT`, and `ERROR_CLIENT`.

### `DataRepository` ↔ `MainScreenViewModel`
- `saveSettings` and `loadSettings` must use secure preferences and execute off the main thread.
- `chat_messages` and `pinned_memories` queries use indexed timestamps and safe migrations.

## Code Layout
- `android-companion-app/gradle.properties`: Gradle JVM and environment properties.
- `android-companion-app/app/build.gradle.kts`: App module build script, compileSdk=36, minSdk=31, targetSdk=36.
- `android-companion-app/app/proguard-rules.pro`: Proguard/R8 rules.
- `android-companion-app/app/src/main/AndroidManifest.xml`: Application manifest.
- `android-companion-app/app/src/main/res/xml/`:
  - `backup_rules.xml`
  - `data_extraction_rules.xml`
  - `network_security_config.xml`
- `android-companion-app/app/src/main/res/values/themes.xml`: XML theme definition.
- `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/data/`:
  - `DataRepository.kt`: Database, preferences, model file importer.
- `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/`:
  - `VrmWebViewViewport.kt`: 3D WebView component and viewport controller.
- `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/audio/`:
  - `VoiceAndLipSyncManager.kt`: Speech-to-text, text-to-speech, and lip-sync cadence.
- `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ai/`:
  - `GeminiNanoEngine.kt`: On-device Gemini Nano via ML Kit GenAI Prompt API.
- `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/`:
  - `MainActivity.kt`: Entry point activity.
  - `MainScreen.kt`: Jetpack Compose main UI, HUD, chat overlay, studio sheet.
  - `MainScreenViewModel.kt`: State management and subsystem coordination.
- `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/theme/`:
  - `Color.kt`, `Theme.kt`, `Type.kt`: Material 3 design tokens.
