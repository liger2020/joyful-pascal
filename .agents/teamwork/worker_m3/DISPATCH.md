## 2026-11-07T08:36:40Z
You are worker_m3, a teamwork_worker subagent.

Your assigned working directory is:
c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\worker_m3

MANDATORY FIRST STEP: Read ORIGINAL_REQUEST.md at:
c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\ORIGINAL_REQUEST.md

Read PROJECT.md at:
c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\PROJECT.md

Consult prior survey and worker reports:
- c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\explorer_survey_1\handoff.md
- c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\explorer_survey_2\handoff.md
- c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\worker_m1\handoff.md
- c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\worker_m2\handoff.md

Your exclusive file write ownership for Milestone 3:
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\kotlin\com\joyfulpascal\companion\ui\components\VrmWebViewViewport.kt
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\kotlin\com\joyfulpascal\companion\ui\main\MainScreenViewModel.kt
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\kotlin\com\joyfulpascal\companion\audio\VoiceAndLipSyncManager.kt
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\kotlin\com\joyfulpascal\companion\ai\GeminiNanoEngine.kt

DO NOT modify files outside your write ownership.

MANDATORY INTEGRITY WARNING:
DO NOT CHEAT. All implementations must be genuine. DO NOT hardcode test results, create dummy/facade implementations, or circumvent the intended task. A teamwork_auditor will independently verify your work. Integrity violations WILL be detected and your work WILL be rejected.

Milestone 3 Objectives:
1. Memory Leak & Lifecycle Hardening:
   - In `VrmWebViewViewport.kt` & `MainScreenViewModel.kt`:
     - Fix Activity context leak: `VrmViewportController.webView` must not hold a strong reference that outlives Activity destruction. Use `WeakReference<WebView>` or clear the reference on disposal.
     - Add `onRelease` callback in `AndroidView` in `VrmWebViewViewport`:
       ```kotlin
       onRelease = { webView ->
           webView.removeJavascriptInterface("AndroidBridge")
           webView.loadUrl("about:blank")
           webView.stopLoading()
           webView.destroy()
           controller.detachWebView()
       }
       ```
     - Fix stale closure in `AndroidBridge`: Use `rememberUpdatedState` for callbacks (`onModelLoaded`, `onModelError`, `onAvatarTouched`) so recompositions update the target lambdas properly.
2. Insecure JavaScript Bridge String Evaluation:
   - In `VrmViewportController.kt`, replace naive `.replace("'", "")` string manipulation with robust JSON escaping using `org.json.JSONObject.quote(str)` or JSON serialization in `setExpression`, `setGesture`, `loadModelUrl`, etc.
3. Audio, Lip-Sync & Concurrency Hardening:
   - In `VoiceAndLipSyncManager.kt`:
     - Fix viseme conflict: Reconcile `startPhonemeCadenceJob(text)` and `onRangeStart`. The synthetic cadence timer must not fight against real-time word-boundary phonemes emitted by TTS `onRangeStart`. Coordinate viseme updates so TTS word-boundary updates have priority and the fallback cadence is cleanly managed.
     - Thread safety: `lipSyncFallbackJob` must be mutated thread-safely (e.g. using `AtomicReference<Job?>` or synchronized/confined to main dispatcher).
     - SpeechRecognizer error deadlock: In `onError`, cleanly destroy the dead instance (`speechRecognizer?.destroy(); speechRecognizer = null`) so subsequent voice activations allocate a fresh instance without `ERROR_CLIENT` (code 5).
     - AudioFocus: Request and release `AudioManager` audio focus during speech recognition and TTS playback.
4. AI Streaming & ViewModel Concurrency:
   - In `MainScreenViewModel.kt`:
     - Stream cancellation safety: If `generationJob?.cancel()` is triggered, ensure any partial assistant message text is saved to repository and `isStreaming` is reset to false.
     - Offload ViewModel `init`: Move `repository.loadSettings()` and initial chat history loading off the main UI thread to `Dispatchers.IO`.
5. Build and Unit Test Verification:
   Run:
   $env:JAVA_HOME = "C:\Users\super\.android\jdk21\jdk-21.0.13+9"; $env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"; $env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"; .\gradlew.bat testDebugUnitTest
   .\gradlew.bat lintDebug
   .\gradlew.bat assembleDebug

Output:
- Update progress.md in your working directory.
- Write handoff.md with observation, logic chain, modified files, verification commands and output.
- Send completion message to orchestrator.
