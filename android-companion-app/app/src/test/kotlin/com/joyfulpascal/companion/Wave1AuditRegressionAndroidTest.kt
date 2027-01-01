package com.joyfulpascal.companion

import android.app.Application
import android.content.ContentValues
import android.content.Context
import android.content.SharedPreferences
import android.media.MediaCodec
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.speech.SpeechRecognizer
import android.speech.tts.TextToSpeech
import android.webkit.WebView
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import com.joyfulpascal.companion.ai.QuantizedVector
import com.joyfulpascal.companion.ai.StreamChunkUpdate
import com.joyfulpascal.companion.camera.AndroidFrontCameraGestureBackend
import com.joyfulpascal.companion.cinema.AndroidMediaCodecMvExporter
import com.joyfulpascal.companion.cinema.CodecDrainPort
import com.joyfulpascal.companion.cinema.YuvPlaneTarget
import com.joyfulpascal.companion.data.ChatAndMemoryStore
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.data.RagChunk
import com.joyfulpascal.companion.data.RagDocumentRecord
import com.joyfulpascal.companion.data.RagKnowledgeStore
import com.joyfulpascal.companion.data.RagVaultDatabaseHelper
import com.joyfulpascal.companion.data.SoundscapeSettings
import com.joyfulpascal.companion.sync.LanMeshSyncClient
import com.joyfulpascal.companion.sync.LanMeshSyncWorker
import com.joyfulpascal.companion.sync.PairedLanPeerRecord
import com.joyfulpascal.companion.ui.components.MiyukiViewportBackend
import com.joyfulpascal.companion.ui.components.MiyukiViewportKind
import com.joyfulpascal.companion.ui.components.ThreeJsWebViewBackend
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import com.joyfulpascal.companion.ui.main.MainScreenViewModelFactory
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import java.io.Closeable
import java.io.File
import java.nio.ByteBuffer
import java.nio.file.Files
import java.util.Base64
import java.util.Collections
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

/**
 * Targeted Android JUnit regression suite verifying Phase 2 Wave 1 High fixes (`BP-03` through `BP-10`).
 */
@OptIn(ExperimentalCoroutinesApi::class)
class Wave1AuditRegressionAndroidTest {

  private class ThreadSafePrefs : SharedPreferences {
    val map = ConcurrentHashMap<String, Any>()
    override fun getAll(): MutableMap<String, *> = HashMap(map)
    override fun getString(key: String?, defValue: String?): String? = (key?.let { map[it] } as? String) ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (key?.let { map[it] } as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = (key?.let { map[it] } as? Int) ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = (key?.let { map[it] } as? Long) ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = (key?.let { map[it] } as? Float) ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = (key?.let { map[it] } as? Boolean) ?: defValue
    override fun contains(key: String?): Boolean = key != null && map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = LinkedHashMap<String, Any?>()
      private var clearAll = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int) = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?) = apply { if (key != null) pending[key] = null }
      override fun clear() = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) map.clear()
        for ((k, v) in pending) {
          if (v == null) map.remove(k) else map[k] = v
        }
      }
    }
  }

  private fun createStubApp(tempDir: File, prefs: SharedPreferences = ThreadSafePrefs()): Application {
    return object : Application() {
      override fun getFilesDir(): File = tempDir
      override fun getApplicationContext(): Context = this
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
  }

  private class ThinkingRecordingBackend : MiyukiViewportBackend {
    override val kind: MiyukiViewportKind = MiyukiViewportKind.UNITY_VULKAN
    override val isReady: Boolean = true
    val thinkingEvents = CopyOnWriteArrayList<Boolean>()

    override fun setExpression(emotion: String) = Unit
    override fun setGesture(gesture: String, durationSec: Float) = Unit
    override fun setViseme(vowel: String?, weight: Float) = Unit
    override fun setSpeaking(speaking: Boolean) = Unit
    override fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) = Unit
    override fun setCameraPreset(preset: String) = Unit
    override fun setEnvironmentPreset(preset: String) = Unit
    override fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) = Unit
    override fun setArPassthrough(enabled: Boolean) = Unit
    override fun setLiveliness(preset: String) = Unit
    override fun setListening(listening: Boolean, intensity: Float) = Unit
    override fun setThinking(thinking: Boolean) { thinkingEvents.add(thinking) }
    override fun setWorkPeriod(period: String) = Unit
    override fun setWeatherPreset(preset: String) = Unit
    override fun setActivity(activity: String) = Unit
    override fun setRenderStyle(style: String) = Unit
    override fun setRoomStage(stage: String) = Unit
    override fun setRoomRealismBlend(blend01: Float) = Unit
    override fun setBodyMorph(name: String, value: Float) = Unit
    override fun resetBodyMorphs() = Unit
    override fun setOutline(enabled: Boolean) = Unit
    override fun setTheme(theme: String) = Unit
    override fun loadModelUrl(url: String, displayName: String) = Unit
    override fun loadVrmaDance(url: String, displayName: String, loop: Boolean) = Unit
    override fun stopVrmaDance() = Unit
    override fun setVrmaDanceSpeed(speed: Float) = Unit
    override fun setGroupDanceSquad(squadJson: String) = Unit
    override fun setGroupFormation(formation: String) = Unit
    override fun setGroupSyncPattern(pattern: String, canonBeatLag: Float) = Unit
    override fun stopGroupDance() = Unit
    override fun setDanceMirror(enabled: Boolean) = Unit
    override fun setSoloPracticeDance(active: Boolean) = Unit
    override fun setPoseFrozen(frozen: Boolean) = Unit
    override fun captureSnapshot(maxDim: Int, quality: Float) = Unit
    override fun loadGaussianSplat(url: String) = Unit
    override fun clearGaussianSplat() = Unit
    override fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) = Unit
    override fun setPerformanceTier(tier: String) = Unit
  }

  // -------------------------------------------------------------------------
  // BP-03: AndroidFrontCameraGestureBackend releases lock BEFORE joining background thread
  // -------------------------------------------------------------------------
  @Test
  fun bp03_gestureMirrorBackend_releasesLockBeforeJoin_andZeroesLumaAfterJoin() {
    val tempDir = Files.createTempDirectory("miyuki_bp03_").toFile()
    try {
      val backend = AndroidFrontCameraGestureBackend(createStubApp(tempDir), Handler(Looper.getMainLooper()))
      backend.fillLumaScratchForTest(0x5A.toByte())
      assertFalse(backend.isLumaScratchZeroedForTest())

      // Background thread acquires backend lock during stopSynchronously(); if join() ran inside lock
      // this would deterministically deadlock for 300ms!
      val started = CountDownLatch(1)
      val callbackAcquiredLock = AtomicBoolean(false)
      val contendingBgThread = object : HandlerThread("ContendingGestureMirrorBg") {
        override fun run() {
          started.countDown()
          Thread.sleep(15L)
          backend.runUnderLockForTest {
            callbackAcquiredLock.set(true)
          }
        }
      }
      backend.setBackgroundThreadForTest(contendingBgThread)
      contendingBgThread.start()
      assertTrue(started.await(1, TimeUnit.SECONDS))

      val t0 = System.nanoTime()
      backend.stopSynchronously()
      val elapsedMs = (System.nanoTime() - t0) / 1_000_000L

      assertTrue("Camera callback contending on backend lock must complete cleanly during shutdown", callbackAcquiredLock.get())
      assertTrue("stopSynchronously must join outside lock without 300ms deadlock (took ${elapsedMs}ms)", elapsedMs < 200L)
      assertTrue("lumaScratch must be zeroed after join completes", backend.isLumaScratchZeroedForTest())

      // Self-join guard: invoking stopSynchronously() from the background thread itself never blocks 300ms
      val selfDone = CountDownLatch(1)
      var selfElapsedMs = -1L
      val selfBgThread = object : HandlerThread("SelfStopGestureMirrorBg") {
        override fun run() {
          backend.setBackgroundThreadForTest(this)
          val s0 = System.nanoTime()
          backend.stopSynchronously()
          selfElapsedMs = (System.nanoTime() - s0) / 1_000_000L
          selfDone.countDown()
        }
      }
      selfBgThread.start()
      assertTrue(selfDone.await(1, TimeUnit.SECONDS))
      assertTrue("Self-stop on background thread must not block 300ms (took ${selfElapsedMs}ms)", selfElapsedMs < 150L)
    } finally {
      tempDir.deleteRecursively()
    }
  }

  // -------------------------------------------------------------------------
  // BP-04: ChatStreamDelegate clearEpoch blocks zombie partial re-insertion & guards thinking indicator
  // -------------------------------------------------------------------------
  @Test
  fun bp04_chatStreamDelegate_blocksZombiePartialAfterClear_andNeverClobbersNewerThinking() = runTest {
    val dispatcher = StandardTestDispatcher(testScheduler)
    Dispatchers.setMain(dispatcher)
    val tempDir = Files.createTempDirectory("miyuki_bp04_").toFile()
    val vmStore = ViewModelStore()
    try {
      val app = createStubApp(tempDir)
      val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = dispatcher)
      val persistedMessages = CopyOnWriteArrayList<ChatMessage>()
      repo.setOnInsertOrUpdateMessageForTest { persistedMessages.add(it) }

      val thinkingBackend = ThinkingRecordingBackend()
      val viewportController = VrmViewportController().apply { setBackend(thinkingBackend) }
      val vm = ViewModelProvider(
        vmStore,
        MainScreenViewModelFactory(
          application = app,
          repositoryFactory = { repo },
          viewportControllerFactory = { viewportController },
          ioDispatcher = dispatcher
        )
      )[MainScreenViewModel::class.java]
      advanceUntilIdle()

      // Sub-test 1: clearChatHistory() during an active stream with partial output must NOT re-insert a zombie partial!
      val firstChunkEmitted = CompletableDeferred<Unit>()
      val holdStream = CompletableDeferred<Unit>()
      vm.chatStreamDelegate.replyStreamFactoryForTest = { _ ->
        flow {
          emit(StreamChunkUpdate("Partial zombie text that must be wiped", 6, 30f, true))
          firstChunkEmitted.complete(Unit)
          holdStream.await()
        }
      }

      persistedMessages.clear()
      vm.sendMessage("Tell me a secret")
      runCurrent()
      firstChunkEmitted.await()
      assertTrue(vm.uiState.value.messages.any { it.text.contains("Partial zombie text") })

      vm.clearChatHistory()
      advanceUntilIdle()

      val persistedAssistantPartials = persistedMessages.filter {
        it.role == MessageRole.ASSISTANT && it.text.contains("Partial zombie text")
      }
      assertTrue(
        "Cancelled stream's NonCancellable finally must NOT re-insert partial message after clearChatHistory()",
        persistedAssistantPartials.isEmpty()
      )
      assertFalse(
        "UI state must not retain wiped partial message",
        vm.uiState.value.messages.any { it.text.contains("Partial zombie text") }
      )
      assertFalse(vm.uiState.value.isGenerating)

      // Sub-test 2: Cancelling Turn 1 before its first token must NOT clobber Turn 2's thinking indicator!
      val turn1Started = CompletableDeferred<Unit>()
      val turn1NeverEmits = CompletableDeferred<Unit>()
      val turn2Release = CompletableDeferred<Unit>()
      val turnCount = AtomicInteger(0)
      vm.chatStreamDelegate.replyStreamFactoryForTest = { _ ->
        val turn = turnCount.incrementAndGet()
        flow {
          if (turn == 1) {
            turn1Started.complete(Unit)
            turn1NeverEmits.await()
          } else {
            turn2Release.await()
            emit(StreamChunkUpdate("Turn two answer!", 4, 25f, true))
          }
        }
      }

      thinkingBackend.thinkingEvents.clear()
      vm.sendMessage("First prompt")
      runCurrent()
      turn1Started.await()
      assertEquals(listOf(true), thinkingBackend.thinkingEvents.toList())

      // Start Turn 2 immediately while Turn 1 still has clearedThinking == false
      vm.sendMessage("Second prompt")
      runCurrent()
      // Turn 1's finally ran while Turn 2 is still waiting for its first token -> thinking MUST stay true!
      assertFalse(
        "Cancelled Turn 1 must NOT invoke setThinking(false) and clobber Turn 2's thinking indicator: ${thinkingBackend.thinkingEvents}",
        thinkingBackend.thinkingEvents.contains(false)
      )
      assertEquals(true, thinkingBackend.thinkingEvents.last())

      // Now let Turn 2 emit its first token and finish -> thinking clears cleanly once
      turn2Release.complete(Unit)
      advanceUntilIdle()
      assertEquals(false, thinkingBackend.thinkingEvents.last())
    } finally {
      vmStore.clear()
      Dispatchers.resetMain()
      tempDir.deleteRecursively()
    }
  }

  // -------------------------------------------------------------------------
  // BP-05: VoiceAndLipSyncManager synchronized generation/utterance state & post-shutdown no-op
  // -------------------------------------------------------------------------
  @Test
  fun bp05_voiceManager_concurrentEnqueueVsOnDoneConsistent_andPostShutdownListeningNoOp() = runTest {
    val dispatcher = StandardTestDispatcher(testScheduler)
    Dispatchers.setMain(dispatcher)
    val tempDir = Files.createTempDirectory("miyuki_bp05_").toFile()
    val app = createStubApp(tempDir)
    val speakingTransitions = CopyOnWriteArrayList<Boolean>()
    val voiceErrors = CopyOnWriteArrayList<String>()
    val bgScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    try {
      val manager = VoiceAndLipSyncManager(
        context = app,
        scope = bgScope,
        onSpeakingStateChanged = { speakingTransitions.add(it) },
        onVisemeChanged = { _, _ -> },
        onListeningStateChanged = {},
        onPartialTranscript = {},
        onFinalTranscript = {},
        onVoiceError = { voiceErrors.add(it) }
      )
      val spokenIds = CopyOnWriteArrayList<String>()
      manager.markTtsInitializedForTest(true)
      manager.ttsSpeakForTest = { _, _, utteranceId ->
        spokenIds.add(utteranceId)
        TextToSpeech.SUCCESS
      }

      // 1. Multi-sentence sequential check: onDone(u1) while u2 is queued must NOT bump generation
      manager.enqueueSentence("First sentence.", flushFirst = true)
      val genAfterFirst = manager.getSpeechGenerationForTest()
      manager.enqueueSentence("Second sentence.", flushFirst = false)
      assertEquals(2, spokenIds.size)
      assertEquals(genAfterFirst, manager.getSpeechGenerationForTest())

      manager.simulateUtteranceDoneForTest(spokenIds[0])
      assertEquals(
        "Completing first sentence while second is active must NOT increment speechGeneration",
        genAfterFirst,
        manager.getSpeechGenerationForTest()
      )
      val activeGens = manager.getActiveUtteranceGenerationsForTest()
      assertEquals(1, activeGens.size)
      assertEquals(genAfterFirst, activeGens[spokenIds[1]])

      // Completing final sentence DOES increment speechGeneration cleanly
      manager.simulateUtteranceDoneForTest(spokenIds[1])
      assertTrue(manager.getSpeechGenerationForTest() > genAfterFirst)
      assertTrue(manager.getActiveUtteranceGenerationsForTest().isEmpty())

      // 2. Multi-threaded concurrency stress: concurrent enqueueSentence vs Binder onDone must never leave
      //    an active utterance stamped with a stale speechGeneration!
      val queueForDone = java.util.concurrent.ConcurrentLinkedQueue<String>()
      val raceError = AtomicReference<Throwable?>(null)
      val doneSignal = AtomicBoolean(false)
      manager.ttsSpeakForTest = { _, _, id ->
        queueForDone.add(id)
        TextToSpeech.SUCCESS
      }

      val enqueuer = Thread {
        try {
          repeat(150) { i ->
            manager.enqueueSentence("Concurrent sentence $i.", flushFirst = false)
            if (i % 7 == 0) Thread.yield()
          }
        } catch (t: Throwable) {
          raceError.compareAndSet(null, t)
        } finally {
          doneSignal.set(true)
        }
      }
      val completer = Thread {
        try {
          while (!doneSignal.get() || queueForDone.isNotEmpty()) {
            val id = queueForDone.poll()
            if (id != null) {
              manager.simulateUtteranceDoneForTest(id)
            } else {
              Thread.yield()
            }
          }
        } catch (t: Throwable) {
          raceError.compareAndSet(null, t)
        }
      }
      enqueuer.start()
      completer.start()
      enqueuer.join(5000L)
      completer.join(5000L)
      assertNull("Concurrent enqueue vs onDone threw: ${raceError.get()}", raceError.get())

      // Enqueue one more sentence and verify its generation matches current speechGeneration exactly
      manager.enqueueSentence("Final consistency check.", flushFirst = false)
      val finalGen = manager.getSpeechGenerationForTest()
      val remaining = manager.getActiveUtteranceGenerationsForTest()
      assertEquals(1, remaining.size)
      assertEquals(
        "Active utterance generation must strictly match current speechGeneration after concurrent race",
        finalGen,
        remaining.values.single()
      )

      // 3. Post-shutdown startVoiceListening is a strict no-op (both direct post-shutdown AND queued-before-shutdown)
      val recognizerCreateAttempts = AtomicInteger(0)
      val scopedManager = VoiceAndLipSyncManager(
        context = app,
        scope = this,
        onSpeakingStateChanged = {},
        onVisemeChanged = { _, _ -> },
        onListeningStateChanged = {},
        onPartialTranscript = {},
        onFinalTranscript = {},
        onVoiceError = { voiceErrors.add(it) }
      )
      scopedManager.isRecognitionAvailableForTest = { true }
      scopedManager.speechRecognizerFactoryForTest = { ctx ->
        recognizerCreateAttempts.incrementAndGet()
        SpeechRecognizer.createSpeechRecognizer(ctx)
      }

      // Queue startVoiceListening on StandardTestDispatcher, then call shutdown() BEFORE Main coroutine executes
      scopedManager.startVoiceListening("en-US")
      scopedManager.shutdown()
      advanceUntilIdle()
      assertEquals(
        "Queued startVoiceListening must re-check isShutdown on Main and never create SpeechRecognizer",
        0,
        recognizerCreateAttempts.get()
      )
      assertFalse(scopedManager.hasSpeechRecognizerForTest())

      // Direct post-shutdown call is also a strict no-op
      scopedManager.startVoiceListening("en-US")
      advanceUntilIdle()
      assertEquals(0, recognizerCreateAttempts.get())
      assertTrue(voiceErrors.isEmpty())

      manager.shutdown()
    } finally {
      bgScope.cancel()
      Dispatchers.resetMain()
      tempDir.deleteRecursively()
    }
  }

  // -------------------------------------------------------------------------
  // BP-06: MiyukiSoundscapeEngine & MiyukiSingingController serialized IO loops + volatile sleep fade
  // -------------------------------------------------------------------------
  @Test
  fun bp06_soundscapeAndSinging_rapidRestartZeroOverlap_andSleepFadePreserved() = runBlocking {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    val engine = MiyukiSoundscapeEngine(scope = scope)
    val singing = MiyukiSingingController(
      scope = scope,
      mainDispatcher = Dispatchers.Unconfined
    )

    try {
      // 1. Verify rapid soundscape start/stop/restart produces ZERO overlapping loops on synthState
      val activeLoops = AtomicInteger(0)
      val maxConcurrentLoops = AtomicInteger(0)
      val loopEntries = AtomicInteger(0)
      engine.onLoopLifecycleForTest = { _, started ->
        if (started) {
          loopEntries.incrementAndGet()
          val cur = activeLoops.incrementAndGet()
          maxConcurrentLoops.updateAndGet { prev -> maxOf(prev, cur) }
        } else {
          activeLoops.decrementAndGet()
        }
      }
      engine.onLoopFrameForTest = { _, _ ->
        delay(8L)
      }

      repeat(10) { i ->
        engine.updateSettings(SoundscapeSettings(isPlaying = true, masterVolume = 0.7f, rainVolume = 0.2f), persist = false)
        delay(12L)
        engine.updateSettings(SoundscapeSettings(isPlaying = false, masterVolume = 0.7f, rainVolume = 0f), persist = false)
        if (i % 2 == 0) delay(3L)
      }
      engine.awaitPlaybackStoppedForTest()

      assertTrue("Expected multiple playback loop starts, got ${loopEntries.get()}", loopEntries.get() >= 2)
      assertEquals("Two soundscape loops must NEVER overlap on synthState", 1, maxConcurrentLoops.get())
      assertEquals("All playback loops must have cleanly exited", 0, activeLoops.get())

      // 2. Sleep sanctuary fade gain is preserved cleanly on stop (not clobbered back to 1.0 while active)
      engine.setSleepSanctuaryAudioProfile(lullabyWarmth01 = 0.7f, pinkSleepBed01 = 0.4f, sleepFadeGain01 = 0.35f)
      delay(25L)
      engine.setSleepSanctuaryAudioProfile(lullabyWarmth01 = 0.7f, pinkSleepBed01 = 0.0f, sleepFadeGain01 = 0.0f)
      engine.updateSettings(SoundscapeSettings(isPlaying = false, masterVolume = 0f, rainVolume = 0f), persist = false)
      engine.awaitPlaybackStoppedForTest()
      assertEquals(
        "Active SilentSleep fadeGain (0.0) must be preserved on loop exit instead of snapping to 1.0",
        0.0f,
        engine.curSleepFadeGainForTest(),
        0.001f
      )
      engine.clearSleepSanctuaryAudioProfile()

      // 3. Rapid singing start/stop/restart produces ZERO overlapping AudioTrack playback loops
      val activeSingLoops = AtomicInteger(0)
      val maxConcurrentSingLoops = AtomicInteger(0)
      singing.onChunkLifecycleForTest = { _, started ->
        if (started) {
          val cur = activeSingLoops.incrementAndGet()
          maxConcurrentSingLoops.updateAndGet { prev -> maxOf(prev, cur) }
        } else {
          activeSingLoops.decrementAndGet()
        }
      }

      repeat(6) {
        singing.startSinging()
        delay(10L)
        singing.stopSinging()
      }
      singing.awaitSingingStoppedForTest()
      assertTrue(
        "Singing loops must never overlap concurrently (max observed=${maxConcurrentSingLoops.get()})",
        maxConcurrentSingLoops.get() <= 1
      )
      assertEquals(0, activeSingLoops.get())
    } finally {
      singing.shutdown()
      engine.shutdown()
      scope.cancel()
    }
  }

  // -------------------------------------------------------------------------
  // BP-07: ThreeJsWebViewBackend strict FIFO onPageReady, 128-entry cap, and transient drops
  // -------------------------------------------------------------------------
  @Test
  fun bp07_threeJsWebViewBackend_enforcesStrictFifo_pendingCap_andTransientDrops() {
    val tempDir = Files.createTempDirectory("miyuki_bp07_").toFile()
    try {
      val app = createStubApp(tempDir)
      val wv = WebView(app)
      val backend = ThreeJsWebViewBackend()
      val postedToMain = ArrayDeque<Runnable>()
      val executedScripts = mutableListOf<String>()
      var simulatedOnMain = false
      var injectedMidDrain = false

      backend.isMainLooperProviderForTest = { simulatedOnMain }
      backend.mainPostForTest = { r -> postedToMain.addLast(r) }
      backend.evaluateJavascriptForTest = { _, script ->
        executedScripts.add(script)
        if (!injectedMidDrain && script == "INIT_1") {
          injectedMidDrain = true
          // Enqueue a script from a background thread WHILE Main is mid-drain; must still run strictly FIFO!
          val prevMain = simulatedOnMain
          simulatedOnMain = false
          backend.evalJs("MID_DRAIN_4")
          simulatedOnMain = prevMain
        }
      }

      backend.attachWebView(wv)
      backend.evalJs("INIT_1")
      backend.evalJs("INIT_2")

      // High-frequency setViseme & setLookAtTarget MUST be dropped while page is not ready
      backend.setViseme("aa", 0.9f)
      backend.setLookAtTarget(0.35f, -0.25f, true)
      assertEquals("Transient viseme/lookAt must not enqueue before page ready", 2, backend.pendingScripts.size)

      // Background thread signals onPageReady() -> posts drain to Main WITHOUT flipping isReady yet
      simulatedOnMain = false
      backend.onPageReady()
      assertFalse("isReady must stay false until posted Main drain finishes", backend.isReady)
      assertEquals(1, postedToMain.size)

      // Main thread immediately calls evalJs BEFORE posted drain runs -> MUST NOT jump ahead of INIT_1 / INIT_2!
      simulatedOnMain = true
      backend.evalJs("POST_READY_3")
      assertTrue("POST_READY_3 must not execute before queued pre-ready commands", executedScripts.isEmpty())

      // Now run the posted Main-thread drain
      while (postedToMain.isNotEmpty()) {
        postedToMain.removeFirst().run()
      }
      assertTrue("isReady must flip true atomically once pendingScripts empties", backend.isReady)
      assertEquals(
        listOf("INIT_1", "INIT_2", "POST_READY_3", "MID_DRAIN_4"),
        executedScripts
      )

      // Once ready, direct evalJs, setViseme, and setLookAtTarget execute cleanly in order
      backend.evalJs("LIVE_5")
      backend.setViseme("oh", 0.75f)
      backend.setLookAtTarget(0.1f, 0.2f, true)
      assertEquals("LIVE_5", executedScripts[4])
      assertTrue(executedScripts[5].contains("setViseme(\"oh\", 0.75)"))
      assertTrue(executedScripts[6].contains("setLookAtTarget(0.1, 0.2, true)"))

      // Verify pendingScripts cap (MAX_PENDING_SCRIPTS = 128)
      backend.detachWebView()
      backend.attachWebView(wv)
      repeat(200) { idx -> backend.evalJs("CAP_CMD_$idx") }
      assertEquals(ThreeJsWebViewBackend.MAX_PENDING_SCRIPTS, backend.pendingScripts.size)
      assertEquals("CAP_CMD_72", backend.pendingScripts.first())
      assertEquals("CAP_CMD_199", backend.pendingScripts.last())
    } finally {
      tempDir.deleteRecursively()
    }
  }

  // -------------------------------------------------------------------------
  // BP-08: SQLite WAL PRAGMAs execute, stale rag_chunk_vectors cleaned, cross-DB sync zero split-brain
  // -------------------------------------------------------------------------
  @Test
  fun bp08_sqliteWalPragmas_staleVectorCleanup_andCrossDbSyncZeroSplitBrain() {
    val tempDir = Files.createTempDirectory("miyuki_bp08_").toFile()
    val prefs = ThreadSafePrefs()
    val app = createStubApp(tempDir, prefs)

    try {
      // 1. Verify RagVaultDatabaseHelper.configureWalPragmas executes PRAGMAs via execSQL AND supports rawQuery fallback
      var walEnabled = false
      val execCalls = mutableListOf<String>()
      val fallbackCalls = mutableListOf<String>()
      RagVaultDatabaseHelper.configureWalPragmas(
        enableWal = { walEnabled = true },
        execSql = { sql -> execCalls.add(sql) },
        queryAndStep = { sql -> fallbackCalls.add(sql) }
      )
      assertTrue(walEnabled)
      assertEquals(
        listOf(
          "PRAGMA synchronous = ${ChatAndMemoryStore.SQLITE_SYNCHRONOUS_MODE}",
          "PRAGMA wal_autocheckpoint = ${ChatAndMemoryStore.SQLITE_WAL_AUTOCHECKPOINT_PAGES}"
        ),
        execCalls
      )
      assertTrue(fallbackCalls.isEmpty())

      // If an Android/SQLite build rejects execSQL for row-returning PRAGMA, fallback steps rawQuery cursor!
      val fallbackOnly = mutableListOf<String>()
      RagVaultDatabaseHelper.configureWalPragmas(
        enableWal = {},
        execSql = { sql ->
          if (sql.contains("wal_autocheckpoint")) throw IllegalStateException("Queries must use rawQuery")
        },
        queryAndStep = { sql -> fallbackOnly.add(sql) }
      )
      assertEquals(listOf("PRAGMA wal_autocheckpoint = ${ChatAndMemoryStore.SQLITE_WAL_AUTOCHECKPOINT_PAGES}"), fallbackOnly)

      // 2. Verify deleteReplacedDocumentChildren deletes BOTH rag_chunks AND rag_chunk_vectors (plus real sqlite3 check)
      val deletedTables = mutableListOf<Pair<String, String>>()
      RagVaultDatabaseHelper.deleteReplacedDocumentChildren(
        deleteFn = { table, where, args -> deletedTables.add(table to "$where:${args.joinToString()}") },
        docId = "doc_notes_1"
      )
      assertEquals(
        listOf(
          "rag_chunks" to "doc_id = ?:doc_notes_1",
          "rag_chunk_vectors" to "doc_id = ?:doc_notes_1"
        ),
        deletedTables
      )

      // Real sqlite3.exe verification of WAL PRAGMAs & orphan vector cleanup on document update
      val sqliteExe = File(System.getProperty("user.home"), "AppData/Local/Android/Sdk/platform-tools/sqlite3.exe")
      if (sqliteExe.isFile) {
        val dbFile = File(tempDir, "bp08_rag_verify.db")
        fun runSql(sql: String): String {
          val p = ProcessBuilder(sqliteExe.absolutePath, dbFile.absolutePath, sql).redirectErrorStream(true).start()
          val out = p.inputStream.bufferedReader().readText().trim()
          assertEquals("sqlite3 failed: $out", 0, p.waitFor())
          return out
        }
        val syncVal = runSql(
          "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA wal_autocheckpoint = 200; PRAGMA synchronous;"
        ).lines().last().trim()
        assertEquals("PRAGMA synchronous = NORMAL must be active (1)", "1", syncVal)

        runSql(
          """
          CREATE TABLE rag_chunks (chunk_id TEXT PRIMARY KEY, doc_id TEXT NOT NULL, chunk_index INTEGER NOT NULL, payload_enc TEXT NOT NULL);
          CREATE TABLE rag_chunk_vectors (chunk_id TEXT PRIMARY KEY, doc_id TEXT NOT NULL, dim INTEGER NOT NULL, vector_enc BLOB NOT NULL);
          INSERT INTO rag_chunks VALUES ('c_old_1','doc_1',0,'enc1'),('c_old_2','doc_1',1,'enc2');
          INSERT INTO rag_chunk_vectors VALUES ('c_old_1','doc_1',4,X'0102'),('c_old_2','doc_1',4,X'0304');
          """.trimIndent()
        )
        // Execute the exact delete clauses emitted by deleteReplacedDocumentChildren
        RagVaultDatabaseHelper.deleteReplacedDocumentChildren(
          deleteFn = { table, where, args ->
            runSql("DELETE FROM $table WHERE ${where.replace("?", "'${args[0]}'")};")
          },
          docId = "doc_1"
        )
        assertEquals("0", runSql("SELECT COUNT(*) FROM rag_chunks WHERE doc_id = 'doc_1';"))
        assertEquals("0", runSql("SELECT COUNT(*) FROM rag_chunk_vectors WHERE doc_id = 'doc_1';"))
      }

      // Also verify JVM fallback purges cached vectors when a document's content changes
      val repo = DataRepository(app, CryptoManager(context = null))
      val docV1 = RagDocumentRecord(
        docId = "doc_vec_1",
        fileName = "math.md",
        contentHash = "hash_v1",
        chunks = listOf(RagChunk("c1", "doc_vec_1", "math.md", "", 0, "Linear algebra v1"))
      )
      repo.saveRagKnowledgeStore(RagKnowledgeStore(documents = listOf(docV1)))
      repo.saveRagDocumentVectors("doc_vec_1", mapOf("c1" to QuantizedVector(1f, byteArrayOf(10, 20))))
      assertNotNull(repo.loadRagDocumentVectors("doc_vec_1"))

      val docV2 = docV1.copy(
        contentHash = "hash_v2",
        chunks = listOf(RagChunk("c2", "doc_vec_1", "math.md", "", 0, "Linear algebra v2 updated"))
      )
      repo.saveRagKnowledgeStore(RagKnowledgeStore(documents = listOf(docV2)))
      assertNull("Stale cached vectors must be purged when doc contentHash updates", repo.loadRagDocumentVectors("doc_vec_1"))

      // 3. Cross-DB LAN sync atomicity: simulated second-DB failure AND primary-commit failure leave ZERO split-brain!
      repo.saveSettings(CompanionSettings(characterName = "BeforeSync"))
      val prefsBeforeFail = HashMap(prefs.map)
      val primaryCommitted = mutableListOf("orig_pin")
      val primaryStaging = mutableListOf<String>()
      var primaryMarkedSuccess = false
      val secondaryCommitted = mutableListOf("orig_rag_meta")

      var failSecondary = true
      var failPrimaryEnd = false
      val driver = object : ChatAndMemoryStore.CrossDbSyncTestDriver {
        override fun snapshotSecondary(): Any = secondaryCommitted.toList()
        override fun beginPrimary() {
          primaryStaging.clear()
          primaryStaging.addAll(primaryCommitted)
          primaryMarkedSuccess = false
        }
        override fun writePrimary(
          encryptedPinnedFacts: List<String>,
          encodedChatRows: List<ContentValues>,
          encodedRemRows: List<ContentValues>,
          encodedNoteRows: List<ContentValues>
        ) {
          primaryStaging.clear()
          primaryStaging.add("mutated_pin")
        }
        override fun commitSecondary() {
          if (failSecondary) {
            throw IllegalStateException("Simulated rag_study_vault.db write failure")
          }
          secondaryCommitted.clear()
          secondaryCommitted.add("mutated_rag_meta")
        }
        override fun markPrimarySuccessful() {
          primaryMarkedSuccess = true
        }
        override fun endPrimary() {
          if (failPrimaryEnd) {
            throw IllegalStateException("Simulated companion_memory.db endTransaction I/O error")
          }
          if (primaryMarkedSuccess) {
            primaryCommitted.clear()
            primaryCommitted.addAll(primaryStaging)
          }
        }
        @Suppress("UNCHECKED_CAST")
        override fun restoreSecondary(snapshot: Any) {
          secondaryCommitted.clear()
          secondaryCommitted.addAll(snapshot as List<String>)
        }
      }
      repo.setCrossDbSyncTestDriverForTest(driver)

      val incomingBundle = CompanionSyncBundle(
        schemaVersion = 2,
        exportedAtMs = 50_000L,
        settings = CompanionSettings(characterName = "AfterSync")
      )

      // Case A: Secondary DB (rag_study_vault.db) throws -> primary DB rolled back natively + SharedPrefs rolled back
      try {
        repo.applyMergedSyncBundle(incomingBundle)
        fail("Expected simulated secondary DB failure to propagate")
      } catch (_: IllegalStateException) {
        // expected
      }
      assertEquals("Primary DB must NOT commit when secondary DB fails (zero split-brain)", listOf("orig_pin"), primaryCommitted)
      assertEquals(listOf("orig_rag_meta"), secondaryCommitted)
      assertEquals("SharedPreferences must roll back cleanly", prefsBeforeFail, prefs.map)
      assertEquals("BeforeSync", repo.loadSettings().characterName)

      // Case B: Primary DB final endTransaction() throws AFTER secondary DB committed -> secondary DB compensated + prefs rolled back
      failSecondary = false
      failPrimaryEnd = true
      try {
        repo.applyMergedSyncBundle(incomingBundle)
        fail("Expected simulated primary endTransaction failure to propagate")
      } catch (_: IllegalStateException) {
        // expected
      }
      assertEquals(listOf("orig_pin"), primaryCommitted)
      assertEquals(
        "Secondary DB must be restored from pre-commit snapshot when primary final commit fails",
        listOf("orig_rag_meta"),
        secondaryCommitted
      )
      assertEquals(prefsBeforeFail, prefs.map)

      // Case C: Both succeed -> all three commit cleanly
      failSecondary = false
      failPrimaryEnd = false
      repo.applyMergedSyncBundle(incomingBundle)
      assertEquals(listOf("mutated_pin"), primaryCommitted)
      assertEquals(listOf("mutated_rag_meta"), secondaryCommitted)
      assertEquals("AfterSync", repo.loadSettings().characterName)

      repo.setCrossDbSyncTestDriverForTest(null)
      repo.close()
    } finally {
      tempDir.deleteRecursively()
    }
  }

  // -------------------------------------------------------------------------
  // BP-09: DataRepository implements Closeable & LanMeshSyncWorker leaks zero SQLite helpers
  // -------------------------------------------------------------------------
  @Test
  fun bp09_dataRepositoryCloseable_andLanMeshSyncWorkerZeroHelperLeaks() = runBlocking {
    val tempDir = Files.createTempDirectory("miyuki_bp09_").toFile()
    val prefs = ThreadSafePrefs()
    val app = createStubApp(tempDir, prefs)

    try {
      // 1. DataRepository implements Closeable and closes both SQLite helpers idempotently
      val repo = DataRepository(app, CryptoManager(context = null))
      assertTrue(
        "DataRepository must implement Closeable",
        Closeable::class.java.isAssignableFrom(DataRepository::class.java)
      )
      assertFalse(repo.isClosedForTest)
      assertEquals(0 to 0, repo.sqliteHelperCloseCountsForTest())

      repo.close()
      assertTrue(repo.isClosedForTest)
      assertEquals(
        "DataRepository.close() must close BOTH CompanionDatabaseHelper and RagVaultDatabaseHelper",
        1 to 1,
        repo.sqliteHelperCloseCountsForTest()
      )
      // Second close() is a safe idempotent no-op
      repo.close()
      assertEquals(1 to 1, repo.sqliteHelperCloseCountsForTest())

      // 2. Repeated LanMeshSyncWorker runs close EVERY created repository (both early-return and error paths)
      val createdRepos = mutableListOf<DataRepository>()
      repeat(5) {
        val result = LanMeshSyncWorker.executeSyncWork(
          appCtx = app,
          repoFactory = { ctx ->
            DataRepository(ctx, CryptoManager(context = null)).also { createdRepos.add(it) }
          }
        )
        assertEquals(androidx.work.ListenableWorker.Result.success(), result)
      }
      assertEquals(5, createdRepos.size)
      assertTrue(
        "Every LanMeshSyncWorker run must close its DataRepository",
        createdRepos.all { it.isClosedForTest && it.sqliteHelperCloseCountsForTest() == (1 to 1) }
      )

      // Error path inside worker still closes repository in finally!
      val seedRepo = DataRepository(app, CryptoManager(context = null))
      seedRepo.enrollPairedLanPeer(
        PairedLanPeerRecord(
          peerId = "peer_err",
          deviceName = "PC",
          longTermKeyB64 = Base64.getEncoder().encodeToString(ByteArray(32) { 3 }),
          lastKnownHost = "192.168.1.55",
          lastKnownPort = 45124,
          pairedAtUtcMs = 1_766_800_000_000L
        ),
        autoMesh = true
      )
      seedRepo.close()

      var failedRunRepo: DataRepository? = null
      try {
        LanMeshSyncWorker.executeSyncWork(
          appCtx = app,
          repoFactory = { ctx ->
            DataRepository(ctx, CryptoManager(context = null)).also { failedRunRepo = it }
          },
          clientFactory = { throw IllegalStateException("Simulated socket failure") }
        )
        fail("Expected worker failure to propagate")
      } catch (_: IllegalStateException) {
        // expected
      }
      val failedRepo = checkNotNull(failedRunRepo)
      assertTrue("Repository must still be closed when sync worker throws", failedRepo.isClosedForTest)
      assertEquals(1 to 1, failedRepo.sqliteHelperCloseCountsForTest())

      // 3. MainScreenViewModel closes owned repository on onCleared(), but leaves externally shared repo open
      val dispatcher = UnconfinedTestDispatcher()
      Dispatchers.setMain(dispatcher)
      try {
        val sharedRepo = DataRepository(app, CryptoManager(context = null), ioDispatcher = dispatcher)
        val sharedStore = ViewModelStore()
        ViewModelProvider(
          sharedStore,
          MainScreenViewModelFactory(app, repositoryFactory = { sharedRepo }, ioDispatcher = dispatcher)
        )[MainScreenViewModel::class.java]
        sharedStore.clear()
        assertFalse("Externally injected shared DataRepository must remain open after ViewModel clear", sharedRepo.isClosedForTest)
        sharedRepo.close()

        val ownedRepo = DataRepository(app, CryptoManager(context = null), ioDispatcher = dispatcher)
        val ownedStore = ViewModelStore()
        val ownedVm = MainScreenViewModel(
          application = app,
          repository = ownedRepo,
          ioDispatcher = dispatcher,
          closeRepositoryOnCleared = true
        )
        ViewModelProvider(
          ownedStore,
          object : ViewModelProvider.Factory {
            @Suppress("UNCHECKED_CAST")
            override fun <T : androidx.lifecycle.ViewModel> create(modelClass: Class<T>): T = ownedVm as T
          }
        )[MainScreenViewModel::class.java]
        ownedStore.clear()
        assertTrue("ViewModel-owned DataRepository must close on onCleared()", ownedRepo.isClosedForTest)
        assertEquals(1 to 1, ownedRepo.sqliteHelperCloseCountsForTest())
      } finally {
        Dispatchers.resetMain()
      }
    } finally {
      tempDir.deleteRecursively()
    }
  }

  // -------------------------------------------------------------------------
  // BP-10: AndroidMediaCodecMvExporter atomic move, EOS timeout failure, and strided YUV copying
  // -------------------------------------------------------------------------
  @Test
  fun bp10_mediaCodecExporter_atomicPromote_eosTimeoutFailure_andStridedYuvPlaneCopy() {
    val tempDir = Files.createTempDirectory("miyuki_bp10_").toFile()
    try {
      // 1. Atomic promotion preserves existing outputFile when temp is empty or missing
      val outputFile = File(tempDir, "miyuki_mv.mp4")
      val originalBytes = "EXISTING_VALID_MP4_DATA".toByteArray(Charsets.UTF_8)
      outputFile.writeBytes(originalBytes)

      val emptyTmp = File(tempDir, "miyuki_mv.mp4.empty.tmp").apply { writeBytes(ByteArray(0)) }
      try {
        AndroidMediaCodecMvExporter.promoteTempFileAtomically(emptyTmp, outputFile)
        fail("Empty temp file must fail promotion")
      } catch (_: IllegalStateException) {
        // expected
      }
      assertTrue(outputFile.exists())
      assertArrayEquals("Existing outputFile must be preserved when temp is empty", originalBytes, outputFile.readBytes())

      val missingTmp = File(tempDir, "miyuki_mv.mp4.missing.tmp")
      try {
        AndroidMediaCodecMvExporter.promoteTempFileAtomically(missingTmp, outputFile)
        fail("Missing temp file must fail promotion")
      } catch (_: IllegalStateException) {
        // expected
      }
      assertArrayEquals("Existing outputFile must be preserved when temp is missing", originalBytes, outputFile.readBytes())

      val goodTmp = File(tempDir, "miyuki_mv.mp4.good.tmp")
      val newBytes = "NEW_ATOMICALLY_PROMOTED_MP4".toByteArray(Charsets.UTF_8)
      goodTmp.writeBytes(newBytes)
      AndroidMediaCodecMvExporter.promoteTempFileAtomically(goodTmp, outputFile)
      assertArrayEquals(newBytes, outputFile.readBytes())
      assertFalse("Promoted temp file must be moved away", goodTmp.exists())

      // 2. EOS drain timeout returns failure instead of silently succeeding on truncated output
      val stalledPort = object : CodecDrainPort {
        private var formatSent = false
        override fun dequeueOutputBuffer(bufInfo: MediaCodec.BufferInfo, timeoutUs: Long): Int {
          if (!formatSent) {
            formatSent = true
            return MediaCodec.INFO_OUTPUT_FORMAT_CHANGED
          }
          Thread.sleep(2L)
          return MediaCodec.INFO_TRY_AGAIN_LATER
        }
        override fun addTrackAndStart(): Int = 0
        override fun writeSampleIfAvailable(outIdx: Int, trackIndex: Int, bufInfo: MediaCodec.BufferInfo) = Unit
        override fun releaseOutputBuffer(outIdx: Int) = Unit
      }

      val eosTimeoutRes = runCatching {
        AndroidMediaCodecMvExporter.drainCodecWithPort(
          port = stalledPort,
          bufInfo = MediaCodec.BufferInfo(),
          initialTrack = -1,
          initialStarted = false,
          drainUntilEos = true,
          timeoutNs = 20_000_000L,
          onEosRequiredFailure = true
        )
      }
      assertTrue("EOS timeout MUST fail instead of returning success", eosTimeoutRes.isFailure)
      assertTrue(
        "Failure message must mention END_OF_STREAM",
        eosTimeoutRes.exceptionOrNull()?.message?.contains("END_OF_STREAM") == true
      )

      // Positive check: receiving BUFFER_FLAG_END_OF_STREAM sets sawEos = true
      val eosPort = object : CodecDrainPort {
        private var step = 0
        override fun dequeueOutputBuffer(bufInfo: MediaCodec.BufferInfo, timeoutUs: Long): Int {
          return when (step++) {
            0 -> MediaCodec.INFO_OUTPUT_FORMAT_CHANGED
            1 -> {
              bufInfo.flags = MediaCodec.BUFFER_FLAG_END_OF_STREAM
              bufInfo.size = 0
              0
            }
            else -> MediaCodec.INFO_TRY_AGAIN_LATER
          }
        }
        override fun addTrackAndStart(): Int = 0
        override fun writeSampleIfAvailable(outIdx: Int, trackIndex: Int, bufInfo: MediaCodec.BufferInfo) = Unit
        override fun releaseOutputBuffer(outIdx: Int) = Unit
      }
      val okDrain = AndroidMediaCodecMvExporter.drainCodecWithPort(
        port = eosPort,
        bufInfo = MediaCodec.BufferInfo(),
        initialTrack = -1,
        initialStarted = false,
        drainUntilEos = true,
        timeoutNs = 100_000_000L,
        onEosRequiredFailure = true
      )
      assertTrue(okDrain.sawEos)
      assertTrue(okDrain.muxerStarted)

      // 3. Strided YUV420 / NV12 plane copying where rowStride > width AND pixelStride == 2
      val w = 6
      val h = 4
      val cw = w / 2 // 3
      val ch = h / 2 // 2
      val ySize = w * h // 24
      val uvPlaneSize = cw * ch // 6
      val packedYuv = ByteArray(ySize + 2 * uvPlaneSize) { idx -> (idx + 1).toByte() }

      val yRowStride = 10 // > width (6), 4 padding bytes per row
      val uvRowStride = 12 // > cw*2 (6), 6 padding bytes per row
      val sentinel = 0xEE.toByte()
      val yBacking = ByteArray(yRowStride * h) { sentinel }
      val uvInterleavedBacking = ByteArray(uvRowStride * ch) { sentinel }

      val yBuf = ByteBuffer.wrap(yBacking)
      val uBuf = ByteBuffer.wrap(uvInterleavedBacking)
      // Simulate real Android MediaImage NV12 V-plane view offset by +1 byte into the same interleaved UV buffer
      val vBuf = ByteBuffer.wrap(uvInterleavedBacking, 1, uvInterleavedBacking.size - 1).slice()

      val written = AndroidMediaCodecMvExporter.copyPackedYuvToPlanes(
        yuv = packedYuv,
        width = w,
        height = h,
        planes = listOf(
          YuvPlaneTarget(yBuf, rowStride = yRowStride, pixelStride = 1),
          YuvPlaneTarget(uBuf, rowStride = uvRowStride, pixelStride = 2),
          YuvPlaneTarget(vBuf, rowStride = uvRowStride, pixelStride = 2)
        ),
        bytesPerSample = 1
      )
      assertEquals(packedYuv.size, written)

      // Verify every Y pixel and every padding byte
      for (row in 0 until h) {
        for (col in 0 until w) {
          assertEquals(packedYuv[row * w + col], yBacking[row * yRowStride + col])
        }
        for (pad in w until yRowStride) {
          assertEquals("Y padding byte must remain untouched", sentinel, yBacking[row * yRowStride + pad])
        }
      }
      // Verify every interleaved U & V pixel and every UV row padding byte
      for (row in 0 until ch) {
        for (col in 0 until cw) {
          val expectedU = packedYuv[ySize + row * cw + col]
          val expectedV = packedYuv[ySize + uvPlaneSize + row * cw + col]
          assertEquals("U mismatch at ($row,$col)", expectedU, uvInterleavedBacking[row * uvRowStride + col * 2])
          assertEquals("V mismatch at ($row,$col)", expectedV, uvInterleavedBacking[row * uvRowStride + col * 2 + 1])
        }
        for (pad in (cw * 2) until uvRowStride) {
          assertEquals("UV padding byte must remain untouched", sentinel, uvInterleavedBacking[row * uvRowStride + pad])
        }
      }

      // 4. 10-bit P010 2-plane strided copy (bytesPerSample = 2, rowStride > width * 2)
      val p010Packed = ByteArray(w * h * 3) { idx -> ((idx * 3 + 7) and 0xFF).toByte() }
      val p010YStride = 16 // > 6*2 = 12
      val p010UvStride = 16 // > 3*4 = 12
      val p010YBacking = ByteArray(p010YStride * h) { sentinel }
      val p010UvBacking = ByteArray(p010UvStride * ch) { sentinel }
      val p010Written = AndroidMediaCodecMvExporter.copyPackedYuvToPlanes(
        yuv = p010Packed,
        width = w,
        height = h,
        planes = listOf(
          YuvPlaneTarget(ByteBuffer.wrap(p010YBacking), rowStride = p010YStride, pixelStride = 2),
          YuvPlaneTarget(ByteBuffer.wrap(p010UvBacking), rowStride = p010UvStride, pixelStride = 4)
        ),
        bytesPerSample = 2
      )
      assertEquals(p010Packed.size, p010Written)
      // First Y sample (2 bytes) & first interleaved U/V 16-bit pair (4 bytes)
      assertEquals(p010Packed[0], p010YBacking[0])
      assertEquals(p010Packed[1], p010YBacking[1])
      assertEquals(sentinel, p010YBacking[12])
      val uBase16 = w * h * 2
      val vBase16 = uBase16 + cw * ch * 2
      assertEquals(p010Packed[uBase16], p010UvBacking[0])
      assertEquals(p010Packed[uBase16 + 1], p010UvBacking[1])
      assertEquals(p010Packed[vBase16], p010UvBacking[2])
      assertEquals(p010Packed[vBase16 + 1], p010UvBacking[3])
      assertEquals(sentinel, p010UvBacking[12])
    } finally {
      tempDir.deleteRecursively()
    }
  }
}
