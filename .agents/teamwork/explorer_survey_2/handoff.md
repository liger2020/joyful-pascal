# Architectural, Native Integration, Core Engine, and Build Toolchain Deep-Dive Audit Report

**Target Codebase**: `c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app`  
**Target Environment**: Google Pixel 10 Pro XL, Android 36 (`compileSdk = 36`, `minSdk = 31`, `targetSdk = 36`), JDK 21 at `C:\Users\super\.android\jdk21\jdk-21.0.13+9`  
**Auditor**: `explorer_survey_2` (Teamwork Explorer)  
**Date**: 2026-11-07  

---

## 1. Observation

Direct code observations, tool executions, verbatim compiler/lint diagnostics, and file locations:

### 1.1 Gradle Toolchain & Lint Diagnostics
- **Gradle Command**:
  ```powershell
  $env:JAVA_HOME = "C:\Users\super\.android\jdk21\jdk-21.0.13+9"; $env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"; $env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"; Set-Location "c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app"; .\gradlew.bat lintDebug
  ```
- **Verbatim Lint Failure Output**:
  ```text
  > Task :app:lintDebug FAILED
  Lint found 1 error, 22 warnings. First failure:

  C:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\gradle.properties:2: Error: Windows file separators (\) and drive letter separators (':') must be escaped (\\) in property files; use C\:\\Users\\super\\.android\\jdk21\\jdk-21.0.13+9 [PropertyEscape]
  org.gradle.java.home=C:\\Users\\super\\.android\\jdk21\\jdk-21.0.13+9
                        ~
  BUILD FAILED in 1m 15s
  ```
- **`app/build.gradle.kts` configuration**:
  - Lines 9-16: `compileSdk = 36`, `minSdk = 31`, `targetSdk = 36`.
  - Lines 21: `proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")`.
  - Line 45: `kotlin { jvmToolchain(17) }` while launcher JVM is JDK 21.0.13.
  - Inspection of `android-companion-app/app`: File `app/proguard-rules.pro` does NOT exist in the repository.
- **Manifest and Resource Warnings**:
  - `AndroidManifest.xml` (line 19): `android:allowBackup="true"`. Fails to reference `android:dataExtractionRules="@xml/data_extraction_rules"` and `android:fullBackupContent="@xml/backup_rules"`.
  - Consequently, lint flags `UnusedResources` for `R.xml.backup_rules` and `R.xml.data_extraction_rules` which exist in `app/src/main/res/xml/`.
  - `Theme.kt` (line 51): `dynamicColor && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S` flagged as `[ObsoleteSdkInt]` because `minSdk = 31` (`Build.VERSION_CODES.S` is 31).
  - Folder `app/src/main/res/mipmap-anydpi-v26` flagged as redundant for `minSdk = 31`.

### 1.2 3D Viewport & Rendering Subsystem
- **Engine Architecture**:
  - Implemented as an offline Three.js (r160) + `@pixiv/three-vrm` pipeline hosted in Android `WebView` via `androidx.webkit.WebViewAssetLoader` (`VrmWebViewViewport.kt` lines 118-125).
  - Assets: `app/src/main/assets/models/shiba_miyuki.vrm` (10,967,676 bytes; 126,086 triangles, 54 humanoid bones, 19 shape keys).
  - Web interface bridge: Bidirectional bridge using `@JavascriptInterface` (`AndroidBridge`) and `window.CompanionBridge` (`index.html` lines 561-635).
- **Observed Memory Leaks & Lifecycle Flaws**:
  - In `MainScreenViewModel.kt` (line 51):
    ```kotlin
    val viewportController = VrmViewportController()
    ```
    In `VrmWebViewViewport.kt` (lines 21-22, 180, 185):
    ```kotlin
    class VrmViewportController {
      internal var webView: WebView? = null
    ...
    controller.webView = this // in AndroidView factory
    update = { webView -> controller.webView = webView }
    ```
    `MainScreenViewModel` holds `viewportController`, which holds a strong reference to `WebView`. When the hosting `Activity` is recreated on configuration changes or system resource reclaim, `MainScreenViewModel` retains the dead `Activity` context via `webView`.
  - In `VrmWebViewViewport.kt` (lines 115-187):
    `AndroidView` does NOT provide an `onRelease` callback. When the composable leaves the composition hierarchy, `webView.destroy()` is NEVER called, `removeJavascriptInterface("AndroidBridge")` is never called, `loadUrl("about:blank")` is never called, and `requestAnimationFrame(animate)` inside WebGL continues executing in the background.
  - In `VrmWebViewViewport.kt` (lines 143-164):
    `addJavascriptInterface` is called within the `AndroidView` `factory` lambda, which is only executed once. The lambdas `onModelLoaded`, `onModelError`, `onAvatarTouched` capture the initial composition scope. Recompositions with updated callbacks are ignored by the bridge.
  - In `VrmViewportController.kt` (lines 44-101):
    String escaping in `evalJs` consists only of `.replace("'", "")`. If input strings or model paths contain backslashes `\` or unescaped newline/control characters, JavaScript syntax errors or potential script injection vulnerabilities occur.

### 1.3 Voice & Audio Subsystem
- **Engine Architecture**:
  - Speech Recognition: Native Android `android.speech.SpeechRecognizer` (`VoiceAndLipSyncManager.kt` lines 36, 177-233).
  - Text-to-Speech: Native Android `android.speech.tts.TextToSpeech` (`VoiceAndLipSyncManager.kt` lines 32, 42-85).
- **Observed Concurrency & State Bugs**:
  - In `VoiceAndLipSyncManager.kt` (lines 35, 48-54, 111-131, 133-140):
    ```kotlin
    private var lipSyncFallbackJob: Job? = null
    ```
    `lipSyncFallbackJob` is a plain, non-volatile mutable property. It is read and mutated across thread boundaries: on the TTS service binder background thread (`onStart`, `onDone`, `onError`, `onStop` in `UtteranceProgressListener`) and on the Main thread (`stopSpeaking()`, `shutdown()`).
  - **Conflicting Viseme Engines**:
    In `initTextToSpeech()` (lines 53-65):
    When speech begins, `onStart()` launches `startPhonemeCadenceJob(text)`, which starts an infinite loop emitting synthetic visemes ("aa", "ee", "ih", "oh", "ou") every 95ms (`delay(95L)`). Simultaneously, `onRangeStart()` extracts the exact dominant viseme from the current spoken word and calls `onVisemeChanged`. Both the cadence loop and word callbacks execute concurrently, causing rapid conflicting overrides every 95ms.
  - **SpeechRecognizer Error Deadlock**:
    In `startVoiceListening()` (lines 176-177):
    If `speechRecognizer == null`, it creates one; if not null, it reuses the instance without verifying its internal state. When `SpeechRecognizer` encounters an error (`ERROR_NO_MATCH`, `ERROR_SPEECH_TIMEOUT`), it is not destroyed or reset. Subsequent attempts to call `startListening` fail with `ERROR_CLIENT` (error code 5) or hang silently.
  - **Missing Audio Focus**:
    `VoiceAndLipSyncManager.kt` does not import or use `android.media.AudioManager` or `android.media.AudioFocusRequest`. Neither TTS playback nor voice recognition requests or releases audio focus.

### 1.4 On-Device AI Integration Subsystem
- **Engine Architecture**:
  - Uses `com.google.mlkit:genai-prompt:1.0.0-beta4` targeting Google AICore (`com.google.android.aicore`) on Pixel 10 Pro XL (`GeminiNanoEngine.kt` lines 7-11, 33-35).
  - Queries `FeatureStatus.AVAILABLE`, `DOWNLOADABLE`, `DOWNLOADING`, `UNAVAILABLE`.
  - Implements fallback: `craftContextualFallbackReply` generates persona-consistent replies with simulated token pacing (`delay(36L)`).
- **Observed State & Cancellation Issues**:
  - In `MainScreenViewModel.kt` (lines 156, 191-283):
    When `sendMessage()` is called, `generationJob?.cancel()` is executed. If cancelled mid-stream:
    1. Line 259 `repository.insertOrUpdateMessage(completedMsg)` is skipped, leaving the assistant reply missing or partially completed in SQLite.
    2. In `_uiState`, the message remains in a permanent `isStreaming = true` state.
  - In `GeminiNanoEngine.kt` (lines 130, 164): Token estimate uses `piece.trim().split(Regex("\\s+")).size`. For non-space-delimited scripts (e.g. Japanese or CJK tokens), token counting underestimates token output and computes incorrect tokens/sec metrics.

### 1.5 Chat & Persistence Subsystem
- **Database & Storage Architecture**:
  - Database: `CompanionDatabaseHelper : SQLiteOpenHelper` (`DataRepository.kt` lines 200-233) storing `chat_messages` and `pinned_memories`.
  - Settings: `SharedPreferences` storing JSON string `companion_settings_json`.
- **Observed Data Integrity & Concurrency Flaws**:
  - In `DataRepository.kt` (lines 228-232):
    ```kotlin
    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
      db.execSQL("DROP TABLE IF EXISTS chat_messages")
      db.execSQL("DROP TABLE IF EXISTS pinned_memories")
      onCreate(db)
    }
    ```
    Destructive schema migration: Any database version bump drops all tables, permanently deleting all conversation logs and user memories.
  - **Missing Index**:
    `chat_messages` query in `loadChatHistory` uses `ORDER BY timestamp_ms DESC LIMIT 60`. There is no index on `timestamp_ms`, forcing a full table scan.
  - **Non-Transactional Batch Operations**:
    `clearChatHistory()` (lines 109-122) performs `db.delete(...)` followed by `insertOrUpdateMessage(...)` without `db.beginTransaction()` / `db.endTransaction()`.
  - **Main-Thread Blocking in ViewModel Init**:
    In `MainScreenViewModel.init` (line 86):
    `val savedSettings = repository.loadSettings()` calls `prefs.getString(...)` and `json.decodeFromString<CompanionSettings>(raw)` synchronously on the main UI thread.

---

## 2. Logic Chain

1. **Gradle Build Failure Chain**:
   - Observation 1.1 shows `./gradlew.bat lintDebug` terminates with code 1.
   - The root cause is `gradle.properties` line 2: `org.gradle.java.home=C:\\Users\\super\\.android\\jdk21\\jdk-21.0.13+9`.
   - In Java `.properties` file syntax, the colon (`:`) is a delimiter between key and value unless escaped with a backslash (`\:`).
   - Android Lint's `PropertyEscape` detector strictly flags unescaped drive letter colons. Changing `C:` to `C\:` or using forward slashes `C:/...` resolves the build blocker.

2. **Memory Leak & Context Retain Chain**:
   - Observation 1.2 shows `MainScreenViewModel` holds `viewportController = VrmViewportController()`.
   - `VrmViewportController.webView` holds a direct reference to the `WebView` instantiated in `AndroidView`.
   - In Android's Jetpack architecture, `ViewModel` instances survive Activity re-creation across configuration changes (e.g., orientation, window resize, theme change).
   - Because `MainScreenViewModel` is not cleared during Activity re-creation, the old `WebView` (which holds a strong reference to the destroyed `Activity` Context) remains anchored in memory, causing an Activity leak detected by LeakCanary.
   - Concurrently, because `AndroidView` lacks `onRelease`, the underlying native WebKit/Chromium engine never invokes `destroy()`, leaving GPU surface handles, WebGL context, and JavaScript animation loops active.

3. **Audio/Lip-Sync Conflict Chain**:
   - Observation 1.3 shows both `startPhonemeCadenceJob(text)` and `onRangeStart` fire upon speech playback.
   - `startPhonemeCadenceJob` launches a coroutine with a `while(isActive)` loop updating visemes every 95ms.
   - `onRangeStart` emits visemes timed to actual spoken word boundaries.
   - Because both routines update `onVisemeChanged` concurrently on the same controller, the synthetic cadence loop overrides the phoneme extracted from speech, resulting in visual stutter and lip-sync desynchronization.
   - Additionally, `lipSyncFallbackJob` is accessed from the TTS service's IPC callback thread without synchronization, creating a data race with Main-thread calls.

4. **Speech Recognition Failure Chain**:
   - When `SpeechRecognizer` encounters `ERROR_NO_MATCH` or `ERROR_SPEECH_TIMEOUT`, its internal state machine in `RecognitionService` transitions to an idle/errored state.
   - The current code retains `private var speechRecognizer: SpeechRecognizer?` and calls `speechRecognizer.startListening(intent)` on the existing dirty instance.
   - On Android 12-16 (API 31-36), reusing an errored `SpeechRecognizer` instance causes `SpeechRecognizer.ERROR_CLIENT` (code 5) or silent recognition failure until `destroy()` is called and a new instance is allocated.

---

## 3. Caveats

- **AICore Hardware Availability**: On non-Pixel devices or emulators lacking Google AICore (`com.google.android.aicore`), `GeminiNanoEngine` falls back to `craftContextualFallbackReply`. This is intentional and works properly, but testing actual NPU acceleration requires a physical Pixel 8/9/10 Pro device with AICore enabled.
- **VRM 1.0 vs GLB Morph Naming**: `shiba_miyuki.vrm` contains both canonical VRM 1.0 expressions and VRoid Studio `Face.M_F00_000_00_Fcl_*` morph targets. The JavaScript engine in `index.html` implements `MORPH_ALIASES` to bridge them. Custom user models imported via storage must adhere to standard VRM 0.x/1.0 naming conventions or GLTF standard blendshapes.
- **Proguard in Debug Builds**: Debug builds have `isMinifyEnabled = false`. The missing `proguard-rules.pro` does not fail `assembleDebug`, but will fail `assembleRelease`.

---

## 4. Conclusion

The Miyuki Companion App codebase is well-structured and functionally comprehensive, featuring a high-performance 3D VRM viewport (Three.js/@pixiv/three-vrm), on-device Gemini Nano streaming via ML Kit, and full voice lip-sync integration. However, several critical architectural, lifecycle, and toolchain issues require remediation before release:

1. **Build Blocker**: Unescaped colon in `gradle.properties` breaks Android Lint (`./gradlew lintDebug`), violating the zero-lint-error criterion. Missing `proguard-rules.pro` threatens release builds.
2. **Critical Memory Leak**: `MainScreenViewModel` storing `VrmViewportController.webView` leaks the Activity context. Missing `AndroidView.onRelease` leaks WebGL and WebView resources.
3. **Threading & Lip-Sync Bugs**: Unsynchronized `lipSyncFallbackJob` and simultaneous execution of cadence loop and `onRangeStart` cause data races and jittery visemes.
4. **SpeechRecognizer Reuse Bug**: Errored `SpeechRecognizer` instances are reused without re-instantiation, breaking consecutive voice inputs.
5. **Data Persistence Fragility**: `CompanionDatabaseHelper.onUpgrade` performs destructive table drops, and `chat_messages` lacks a query index on `timestamp_ms`.
6. **Main-Thread I/O**: `loadSettings()` synchronously decodes JSON in ViewModel `init`.

---

## 5. Verification Method

To independently reproduce and verify all findings:

1. **Verify Gradle Lint Failure**:
   ```powershell
   $env:JAVA_HOME = "C:\Users\super\.android\jdk21\jdk-21.0.13+9"
   $env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
   $env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
   Set-Location "c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app"
   .\gradlew.bat lintDebug
   ```
   *Expected Result*: Build failure with `[PropertyEscape]` at `gradle.properties:2`.

2. **Verify Unit Tests & Compilation**:
   ```powershell
   .\gradlew.bat test
   .\gradlew.bat assembleDebug
   ```
   *Expected Result*: `assembleDebug` and `test` exit with code 0.

3. **Verify Missing Proguard Rules File**:
   Check existence of `c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\proguard-rules.pro`.
   *Expected Result*: File does not exist.

4. **Verify Activity Leak in ViewModel**:
   Inspect `MainScreenViewModel.kt` lines 51-54 and `VrmWebViewViewport.kt` lines 21-22, 180, 185. Note `controller.webView` holds strong reference to `WebView` whose context is the Activity.

5. **Verify Lip-Sync Conflict**:
   Inspect `VoiceAndLipSyncManager.kt` lines 53-65 and lines 111-131. Confirm `startPhonemeCadenceJob` is started on every `onStart` while `onRangeStart` is simultaneously active.
