# Milestone 3 Handoff Report: Architecture, Viewport Lifecycle, JS Bridge & Audio Concurrency Hardening

**Agent**: `worker_m3` (Teamwork Worker: implementer, qa, specialist)  
**Assigned Directory**: `c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\worker_m3`  
**Milestone**: Milestone 3 — Architecture, Viewport Lifecycle, Audio Concurrency & JS Bridge Hardening  
**Date**: 2026-11-07  

---

## 1. Observation

### 1.1 Pre-Change Architectural, Security & Concurrency Defects Observed

1. **Activity Context Leak & Unreleased Native Viewport Resources**:
   - In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/VrmWebViewViewport.kt`:
     - Line 22: `internal var webView: WebView? = null` held a direct strong reference to `WebView`.
     - In `MainScreenViewModel.kt` line 51: `val viewportController = VrmViewportController()`.
     - Because `MainScreenViewModel` persists across Activity configuration changes (re-creations, window sizing), holding a strong reference to `WebView` pinned the destroyed Activity context in memory, causing a classic Android Activity context memory leak.
     - Lines 115–187: The `AndroidView` composable lacked an `onRelease` callback. When navigating away or when the composable left the composition tree, `WebView.destroy()`, `removeJavascriptInterface()`, and `loadUrl("about:blank")` were never called, leaving GPU surface buffers and WebGL requestAnimationFrame loops running in the background.
     - Lines 143–164: In `AndroidBridge`, callbacks (`onModelLoaded`, `onModelError`, `onAvatarTouched`) captured the initial composition scope inside the factory lambda, causing stale closure issues on recomposition.

2. **Insecure JavaScript Bridge String Manipulation**:
   - In `VrmWebViewViewport.kt` lines 44–101:
     ```kotlin
     fun setExpression(emotion: String) {
       val safe = emotion.replace("'", "")
       evalJs("window.CompanionBridge && window.CompanionBridge.setExpression('$safe');")
     }
     ```
     Sanitization only stripped single quotes (`'`). Strings containing backslashes `\` or unescaped characters could escape delimiters, trigger JavaScript syntax errors, or execute injected code in the `https://appassets.androidplatform.net/` context.

3. **Viseme Conflict, AudioFocus & SpeechRecognizer Threading Vulnerabilities**:
   - In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/voice/VoiceAndLipSyncManager.kt`:
     - Line 35: `private var lipSyncFallbackJob: Job? = null` was a mutable, non-volatile property accessed across background TTS threads (`UtteranceProgressListener`) and the Main thread without synchronization or atomic reference.
     - Lines 53 & 56–66: When TTS started, `onStart()` launched `startPhonemeCadenceJob(text)` (a 95ms synthetic loop emitting `"aa"`, `"ee"`, etc.). Concurrently, `onRangeStart` extracted dominant visemes from real-time word boundaries. Both routines concurrently updated `onVisemeChanged`, creating rapid viseme collisions and unnatural mouth jitter.
     - Lines 176–225: In `onError(error: Int)`, the dead `SpeechRecognizer` instance was kept in memory. Subsequent attempts to invoke `startVoiceListening()` reused this dead instance, throwing `ERROR_CLIENT` (code 5) or deadlocking voice input.
     - Neither TTS playback nor speech recognition requested or released `AudioManager` audio focus, allowing companion audio to talk over external media or play without ducking.

4. **AI Stream Cancellation Safety & Main-Thread Blocking in ViewModel**:
   - In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt`:
     - Lines 85–101: `val savedSettings = repository.loadSettings()` ran synchronously on the main UI thread during ViewModel `init`.
     - Lines 156 & 191–284: When `generationJob?.cancel()` was triggered mid-stream, the assistant message remained in an incomplete state with `isStreaming = true` in UI state and was not committed to SQLite.
     - Line 369: `repository.saveSettings(newSettings)` ran synchronously on the UI thread.

5. **Token Estimation for Multi-Script Languages**:
   - In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ai/GeminiNanoEngine.kt`:
     - Lines 130 & 164: `tokenEstimate += maxOf(1, piece.trim().split(Regex("\\s+")).size)` failed to account for non-space-delimited scripts (e.g. Japanese Kanji/Kana).

---

### 1.2 Implemented File Modifications

#### File 1: `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/VrmWebViewViewport.kt`
- **WeakReference & Explicit Attach/Detach**:
  Replaced direct strong reference with `WeakReference<WebView>?`, providing safe property getters/setters and explicit `attachWebView(view: WebView)` and `detachWebView()`.
- **`onRelease` Lifecycle Hook**:
  Added `onRelease` block to `AndroidView`:
  ```kotlin
  onRelease = { webView ->
    webView.removeJavascriptInterface("AndroidBridge")
    webView.loadUrl("about:blank")
    webView.stopLoading()
    webView.destroy()
    controller.detachWebView()
  }
  ```
- **Stale Closure Prevention**:
  Wrapped `onModelLoaded`, `onModelError`, and `onAvatarTouched` with `rememberUpdatedState` so recompositions update bridge callbacks dynamically.
- **Robust JavaScript Serialization (`JSONObject.quote`)**:
  Replaced naive `.replace("'", "")` string manipulation with `org.json.JSONObject.quote(str)` in:
  - `setExpression(emotion: String)`
  - `setGesture(gesture: String, durationSec: Float)`
  - `setViseme(vowel: String?, weight: Float)`
  - `setBodyMorph(name: String, value: Float)`
  - `setCameraView(preset: String)`
  - `setTheme(theme: String)`
  - `loadModelUrl(url: String, displayName: String)`

#### File 2: `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/voice/VoiceAndLipSyncManager.kt`
- **Thread-Safe Concurrency**:
  Migrated `lipSyncFallbackJob` to `AtomicReference<Job?>(null)` with atomic `getAndSet` and cancellation guarantees across thread boundaries.
- **Viseme Cadence & Real-Time Word Boundary Reconciliation**:
  Introduced `@Volatile private var lastRangeVisemeTimestampMs: Long = 0L`. `onRangeStart` updates timestamp and emits word phonemes. The fallback cadence loop checks `System.currentTimeMillis() - lastRangeVisemeTimestampMs >= 300L` before emitting synthetic visemes. This prioritizes real spoken words while retaining natural cadence fallback during pauses or on engines lacking range callbacks.
- **SpeechRecognizer Recovery**:
  In `onError(error: Int)`, cleanly invoked `speechRecognizer?.destroy()` and reset `speechRecognizer = null` so subsequent user voice activations allocate a fresh instance without `ERROR_CLIENT` deadlock.
- **AudioFocus Integration**:
  Added `requestAudioFocus` and `abandonAudioFocus` using `AudioFocusRequest` with `AudioAttributes.USAGE_ASSISTANT` (transient ducking for TTS; transient exclusive for speech recognition). Focus is automatically abandoned on utterance completion, cancellation, recognition stop/error, or shutdown.

#### File 3: `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt`
- **Stream Cancellation Safety**:
  Wrapped `generateCompanionReplyStream` collection and persistence inside `try { ... } finally { ... }`. If cancelled mid-stream (`!streamCompletedNormally`), executed `withContext(NonCancellable)` to persist the accumulated partial message with `isStreaming = false` to SQLite and restore UI state (`nanoStatus = Available`).
- **Main-Thread I/O Offloading**:
  - Moved `repository.loadSettings()` and initial history/memory queries to `viewModelScope.launch(Dispatchers.IO)` in `init`.
  - Moved `repository.saveSettings(newSettings)` in `updateSettings` to `Dispatchers.IO`.
- **Lifecycle Cleanup**:
  In `onCleared()`, added `generationJob?.cancel()`, `viewportController.detachWebView()`, and exposed `stopGeneration()`.

#### File 4: `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ai/GeminiNanoEngine.kt`
- **Multi-Script Token Estimation**:
  Implemented `estimateTokens(text: String)` combining CJK ideographs/syllabaries (`0x4E00..0x9FFF`, `0x3040..0x309F`, `0x30A0..0x30FF`, `0xAC00..0xD7AF`) with whitespace-delimited Latin words, ensuring accurate tokens/sec metrics for both English and Japanese dialogue.

---

## 2. Logic Chain

1. **Activity Context Leak Remediation**:
   - *Observation*: `MainScreenViewModel` held `viewportController.webView`, which strongly retained `WebView` whose context was the hosting `Activity`.
   - *Reasoning*: Because `ViewModel` outlives `Activity` across configuration changes, storing a strong reference to any View leaks the Activity. Storing a `WeakReference<WebView>` ensures that if the Activity is destroyed, the GC can collect it immediately.
   - *Deduction*: Adding `detachWebView()` in `AndroidView.onRelease` and `MainScreenViewModel.onCleared()` guarantees deterministic reference release. Calling `webView.destroy()` stops the underlying WebKit WebGL render loop and frees native graphics memory.

2. **JS Bridge Injection Hardening**:
   - *Observation*: String parameters were sanitized solely by `.replace("'", "")`.
   - *Reasoning*: JavaScript string evaluation via `evaluateJavascript` is vulnerable to escape sequences (e.g., `\\`, line breaks, unicode escapes). `org.json.JSONObject.quote()` properly encodes all control characters, backslashes, and quote marks per the RFC 8259 JSON specification, producing a valid double-quoted string literal.
   - *Deduction*: Passing the quoted string into `window.CompanionBridge.setExpression($json)` eliminates script breakout and execution errors.

3. **Audio Concurrency & Viseme Harmonization**:
   - *Observation*: `startPhonemeCadenceJob` and `onRangeStart` fired concurrently, causing 95ms overrides that broke lip synchronization.
   - *Reasoning*: Actual spoken word timing from TTS `onRangeStart` represents ground truth lip phonemes. Synthetic cadence loops are only needed when range callbacks are absent (such as TTS engine warmup, inter-sentence pauses, or on engines without range support).
   - *Deduction*: By checking `timeSinceLastRangeViseme >= 300L`, the cadence loop yields while words are actively spoken and steps in during silence, eliminating mouth twitching and viseme desync.
   - *Reasoning on SpeechRecognizer*: Android `RecognitionService` transitions to an unrecoverable state on error. Destroying the dirty instance and setting `speechRecognizer = null` ensures the next activation allocates a clean instance, resolving `ERROR_CLIENT`.

4. **ViewModel Concurrency & Stream Safety**:
   - *Observation*: Cancelling `generationJob` aborted coroutine execution prior to database insertion, leaving messages stuck in `isStreaming = true`.
   - *Reasoning*: In Kotlin coroutines, `finally` always executes on cancellation. Because cancellation causes child coroutines to immediately cancel, cleanup persistence must execute within `NonCancellable`.
   - *Deduction*: Committing the partial text in `withContext(NonCancellable)` ensures chat history integrity and clears the streaming spinner.

---

## 3. Caveats

- **AICore Hardware Execution**: Actual on-device NPU inference through Google ML Kit GenAI Prompt API requires a physical Pixel 8/9/10 Pro device with Google AICore service installed. In emulator and standard unit test environments, the contextual fallback path (`craftContextualFallbackReply`) executes seamlessly.
- **AudioFocus External Policy**: Audio focus requests are configured with `AudioAttributes.USAGE_ASSISTANT`. On Android 12+, system policy determines whether ducking or pausing external media takes effect based on the active media app.
- **No caveats** regarding Milestone 3 implementation or test/lint compliance.

---

## 4. Conclusion

Milestone 3 is completely fulfilled:
- Activity context leak and native WebView lifecycle issues resolved via `WeakReference<WebView>`, `rememberUpdatedState`, and `onRelease` disposal.
- Insecure JS string evaluation remediated with RFC-compliant `JSONObject.quote` serialization.
- Audio and lip-sync concurrency hardened: `lipSyncFallbackJob` uses `AtomicReference`, viseme cadence loop is reconciled with TTS `onRangeStart`, dead `SpeechRecognizer` instances are cleanly destroyed on error, and `AudioManager` audio focus is handled end-to-end.
- AI stream cancellation is safe: partial assistant messages are persisted and `isStreaming` is reset on cancellation. ViewModel `init` and settings writes are offloaded to `Dispatchers.IO`.
- Unit tests (`testDebugUnitTest`) pass cleanly, Android Lint (`lintDebug`) passes with **0 errors**, and `assembleDebug` builds cleanly.

---

## 5. Verification Method

To independently verify Milestone 3 deliverables, execute the following commands in powershell:

1. **Verify Unit Tests**:
   ```powershell
   $env:JAVA_HOME = "C:\Users\super\.android\jdk21\jdk-21.0.13+9"
   $env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
   $env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
   Set-Location "c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app"
   .\gradlew.bat testDebugUnitTest
   ```
   *Verified Result*: `BUILD SUCCESSFUL in 47s`. All unit tests pass.

2. **Verify Android Lint Cleanliness (0 errors)**:
   ```powershell
   .\gradlew.bat lintDebug
   ```
   *Verified Result*: `BUILD SUCCESSFUL in 1m 12s`. Inspect `app/build/reports/lint-results-debug.txt` line 148: `0 errors, 19 warnings`.

3. **Verify Debug APK Assembly**:
   ```powershell
   .\gradlew.bat assembleDebug
   ```
   *Verified Result*: `BUILD SUCCESSFUL in 27s`. Debug APK generated at `app/build/outputs/apk/debug/app-debug.apk`.

4. **Code Inspection**:
   - Inspect `app/src/main/kotlin/com/joyfulpascal/companion/ui/components/VrmWebViewViewport.kt` to verify `WeakReference<WebView>`, `attachWebView`, `detachWebView`, `onRelease`, `rememberUpdatedState`, and `JSONObject.quote`.
   - Inspect `app/src/main/kotlin/com/joyfulpascal/companion/voice/VoiceAndLipSyncManager.kt` to verify `AtomicReference<Job?>`, `lastRangeVisemeTimestampMs`, `requestAudioFocus`, `abandonAudioFocus`, and `SpeechRecognizer` recovery in `onError`.
   - Inspect `app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt` to verify `Dispatchers.IO` in `init` and `updateSettings`, and `try/finally` with `NonCancellable` in `generationJob`.
   - Inspect `app/src/main/kotlin/com/joyfulpascal/companion/ai/GeminiNanoEngine.kt` to verify `estimateTokens` multi-script counting.
