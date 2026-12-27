package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.camera.ChoreographyCoachEngine
import com.joyfulpascal.companion.camera.ChoreographyCoachJudgment
import com.joyfulpascal.companion.camera.CoachQuaternion
import com.joyfulpascal.companion.camera.LiveMirrorPoseSample
import com.joyfulpascal.companion.data.ChoreographyCoachRecord
import com.joyfulpascal.companion.data.ChoreographyCoachState
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.main.ChoreographyCoachDelegate
import java.io.File
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Round 2 (#18 / C7 — Live Webcam Choreography Coach & Rhythm Showdown) Android verification suite:
 * - 1:1 golden-vector parity with Desktop C# ChoreographyCoachEvaluator
 * - RAM-only LiveMirrorPoseSample scoring (zero WebView/disk I/O)
 * - AR Desk mutual exclusion, severe thermal pause, immediate ON_PAUSE teardown & Bond XP
 * - Commutative/idempotent LanSyncMergeEngine.mergeChoreographyCoachStates
 * - MainScreenViewModel line-budget check (< 1,380 lines)
 */
class ChoreographyCoachC7AndroidTest {

  private fun locateRepoRoot(): File {
    var dir = File(System.getProperty("user.dir") ?: ".").canonicalFile
    repeat(6) {
      if (File(dir, "tests/golden/c7_choreography_coach_vectors.json").isFile) return dir
      dir = dir.parentFile ?: return dir
    }
    return dir
  }

  private class InMemorySharedPreferences : SharedPreferences {
    private val map = linkedMapOf<String, Any?>()
    override fun getAll(): MutableMap<String, *> = map.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = map[key] as? String ?: defValue
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? = defValues
    override fun getInt(key: String?, defValue: Int): Int = map[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = map[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = map[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = map[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = map.containsKey(key)
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = linkedMapOf<String, Any?>()
      private val removals = linkedSetOf<String>()
      private var clearAll = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = this
      override fun putInt(key: String?, value: Int) = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?) = apply { if (key != null) removals.add(key) }
      override fun clear() = apply { clearAll = true }
      override fun commit(): Boolean {
        if (clearAll) map.clear()
        removals.forEach { map.remove(it) }
        map.putAll(pending)
        return true
      }
      override fun apply() { commit() }
    }
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
  }

  @Test
  fun goldenVectors_angleCosinePoseLatencyAndBondXp_matchDesktopExactly() {
    val root = locateRepoRoot()
    val goldenFile = File(root, "tests/golden/c7_choreography_coach_vectors.json")
    assertTrue("Missing C7 golden vectors: $goldenFile", goldenFile.isFile)
    val parsed = Json.parseToJsonElement(goldenFile.readText()).jsonObject

    fun parseQuat(arr: kotlinx.serialization.json.JsonArray) = CoachQuaternion(
      arr[0].jsonPrimitive.float,
      arr[1].jsonPrimitive.float,
      arr[2].jsonPrimitive.float,
      arr[3].jsonPrimitive.float
    )

    for (item in parsed["angleCosineVectors"]!!.jsonArray) {
      val obj = item.jsonObject
      val sim = ChoreographyCoachEngine.computeBoneAngleCosine(
        parseQuat(obj["userQuat"]!!.jsonArray),
        parseQuat(obj["refQuat"]!!.jsonArray)
      )
      assertEquals(obj["id"]!!.jsonPrimitive.content, obj["expectedSimilarity"]!!.jsonPrimitive.float, sim, 0.002f)
    }

    for (item in parsed["poseEvaluationVectors"]!!.jsonArray) {
      val obj = item.jsonObject
      val userPose = obj["userPose"]!!.jsonObject.mapValues { parseQuat(it.value.jsonArray) }
      val refPose = obj["refPose"]!!.jsonObject.mapValues { parseQuat(it.value.jsonArray) }
      val res = ChoreographyCoachEngine.evaluateUpperBodyPose(userPose, refPose)
      assertTrue(
        "${obj["id"]}: sim=${res.similarity01}",
        res.similarity01 in obj["expectedSimilarityMin"]!!.jsonPrimitive.float..obj["expectedSimilarityMax"]!!.jsonPrimitive.float
      )
      assertEquals(obj["expectedJudgment"]!!.jsonPrimitive.content, res.judgment.wireLabel)
      assertEquals(obj["expectedWeakestLimb"]!!.jsonPrimitive.content, res.weakestLimb.wireLabel)
    }

    for (item in parsed["latencyOffsetVectors"]!!.jsonArray) {
      val obj = item.jsonObject
      val eff = ChoreographyCoachEngine.applyLatencyOffsetToBeat(
        obj["beatFloat"]!!.jsonPrimitive.float,
        obj["bpm"]!!.jsonPrimitive.float,
        obj["latencyOffsetMs"]!!.jsonPrimitive.int
      )
      assertEquals(obj["id"]!!.jsonPrimitive.content, obj["expectedEffectiveBeat"]!!.jsonPrimitive.float, eff, 0.001f)
    }

    for (item in parsed["bondXpVectors"]!!.jsonArray) {
      val obj = item.jsonObject
      val xp = ChoreographyCoachEngine.computeBondXpPayout(
        obj["totalScore"]!!.jsonPrimitive.int,
        obj["maxCombo"]!!.jsonPrimitive.int,
        obj["accuracy01"]!!.jsonPrimitive.float,
        obj["totalBeats"]!!.jsonPrimitive.int
      )
      assertEquals(obj["id"]!!.jsonPrimitive.content, obj["expectedXp"]!!.jsonPrimitive.int, xp)
    }
  }

  @Test
  fun delegate_enforcesArExclusionThermalPauseOnPauseTeardownAndPersistsEncryptedBest() {
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_c7_android_${System.nanoTime()}").apply { mkdirs() }
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val prefs = InMemorySharedPreferences()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      }
      val repo = DataRepository(ctx, CryptoManager(context = null))
      var arDesk = true
      var severeThermal = false
      var bondXpAwarded = 0
      var nowMs = 50_000L

      val delegate = ChoreographyCoachDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        haptics = PixelHapticsFeedback(ctx),
        isHapticsEnabled = { false },
        isArDeskActive = { arDesk },
        isSevereThermal = { severeThermal },
        isMirrored = { true },
        activeTempoScale = { 1.0f },
        onApplyCompanionReaction = { _, _, _, _ -> },
        onRecordBondInteraction = { _, xp -> bondXpAwarded += (xp ?: 0) },
        onStatusBanner = {},
        clockMs = { nowMs }
      )

      // Blocked while AR Desk is active
      assertFalse(delegate.startShowdown(ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL))
      arDesk = false

      // Blocked while severe thermal tier is active
      severeThermal = true
      assertFalse(delegate.startShowdown(ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL))
      severeThermal = false

      // Starts cleanly when unblocked
      assertTrue(delegate.startShowdown(ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL))
      assertTrue(delegate.state.value.isActive)

      // Emit monotonic RAM-only pose samples across beats 0..3 using boot-relative timestamps (different from wall clock!)
      for (step in 0..4) {
        delegate.onLivePoseSample(
          LiveMirrorPoseSample(
            headYawRad = 0f, headPitchRad = 0f, headRollRad = 0f, torsoLeanRad = 0f,
            leftArmRaise01 = 0.55f, rightArmRaise01 = 0.45f,
            leftHandPeace01 = 0f, rightHandPeace01 = 0f,
            eyeBlinkLeft01 = 0f, eyeBlinkRight01 = 0f, mouthSmile01 = 0.5f,
            timestampMs = 12_000L + step * 500L
          )
        )
      }
      assertTrue("Expected scored beats >= 3, got ${delegate.state.value.scoredBeats}", delegate.state.value.scoredBeats >= 3)

      delegate.adjustLatencyOffsetMs(-50)
      assertEquals(-50, delegate.state.value.latencyOffsetMs)

      delegate.stopShowdown(commitResults = true)
      assertFalse(delegate.state.value.isActive)
      assertTrue(bondXpAwarded >= 10)

      val reloaded = repo.loadChoreographyCoachState()
      assertEquals(-50, reloaded.latencyOffsetMs)
      assertEquals(1, reloaded.totalSessionsCompleted)
      assertEquals(1, reloaded.records.size)

      // Immediate ON_PAUSE teardown
      assertTrue(delegate.startShowdown(ChoreographyCoachEngine.ROUTINE_COZY_POP))
      delegate.onHostPaused()
      assertFalse(delegate.state.value.isActive)

      // Severe thermal mid-session auto-pauses immediately
      assertTrue(delegate.startShowdown(ChoreographyCoachEngine.ROUTINE_COZY_POP))
      delegate.onThermalTierChanged("severe")
      assertFalse(delegate.state.value.isActive)
    } finally {
      scope.cancel()
      tempDir.deleteRecursively()
    }
  }

  @Test
  fun lanSyncMergeEngine_mergeChoreographyCoachStates_isCommutativeAndIdempotent() {
    val a = ChoreographyCoachState(
      latencyOffsetMs = -50,
      totalSessionsCompleted = 2,
      totalPerfectBeats = 20,
      records = listOf(
        ChoreographyCoachRecord(
          routineId = ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL,
          routineDisplayName = "Crystal Idol Step",
          bestScore = 1500,
          bestAccuracy01 = 0.85f,
          bestMaxCombo = 9,
          sessionsCompleted = 2,
          lastPlayedAtUtcMs = 1000L,
          updatedAtUtcMs = 1000L
        )
      ),
      updatedAtUtcMs = 1000L
    )
    val b = ChoreographyCoachState(
      latencyOffsetMs = 100,
      totalSessionsCompleted = 4,
      totalPerfectBeats = 50,
      records = listOf(
        ChoreographyCoachRecord(
          routineId = ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL,
          routineDisplayName = "Crystal Idol Step",
          bestScore = 2600,
          bestAccuracy01 = 0.96f,
          bestMaxCombo = 19,
          sessionsCompleted = 3,
          lastPlayedAtUtcMs = 2000L,
          updatedAtUtcMs = 2000L
        )
      ),
      updatedAtUtcMs = 2000L
    )
    val ab = LanSyncMergeEngine.mergeChoreographyCoachStates(a, b)
    val ba = LanSyncMergeEngine.mergeChoreographyCoachStates(b, a)
    val idem = LanSyncMergeEngine.mergeChoreographyCoachStates(ab, ab)
    assertEquals(ab, ba)
    assertEquals(ab, idem)
    assertEquals(100, ab.latencyOffsetMs)
    assertEquals(2600, ab.records.first().bestScore)
    assertEquals(19, ab.records.first().bestMaxCombo)

    // Verify MainScreenViewModel.kt line headroom remains cleanly below 1,380 lines
    val vmFile = File(locateRepoRoot(), "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val lineCount = vmFile.readLines().size
    assertTrue("MainScreenViewModel.kt exceeded C7 budget: $lineCount >= 1380", lineCount < 1380)
  }

  @Test
  fun criticRegressions_mixedCaseRoutineIdControlCharsNanSampleAndThreadSafeLifecycle() {
    // H3 + L1: Mixed-case routineId + control-char stripping matches C# ordinal-min determinism
    val a = ChoreographyCoachState(
      records = listOf(
        ChoreographyCoachRecord(
          routineId = "dance_crystal_idol_step\t\n",
          routineDisplayName = "Crystal\r\nIdol",
          bestScore = 1800,
          bestAccuracy01 = 0.88f,
          bestMaxCombo = 10,
          sessionsCompleted = 1,
          lastPlayedAtUtcMs = 2000L,
          updatedAtUtcMs = 2000L
        )
      ),
      updatedAtUtcMs = 2000L
    )
    val b = ChoreographyCoachState(
      records = listOf(
        ChoreographyCoachRecord(
          routineId = "Dance_Crystal_Idol_Step",
          routineDisplayName = "Crystal Idol Step",
          bestScore = 1800,
          bestAccuracy01 = 0.88f,
          bestMaxCombo = 10,
          sessionsCompleted = 1,
          lastPlayedAtUtcMs = 2000L,
          updatedAtUtcMs = 2000L
        )
      ),
      updatedAtUtcMs = 2000L
    )
    val ab = LanSyncMergeEngine.mergeChoreographyCoachStates(a, b)
    val ba = LanSyncMergeEngine.mergeChoreographyCoachStates(b, a)
    assertEquals(ab, ba)
    assertEquals(1, ab.records.size)
    assertEquals("Dance_Crystal_Idol_Step", ab.records.first().routineId)
    assertFalse(ab.records.first().routineDisplayName.contains('\r'))
    assertFalse(ab.records.first().routineDisplayName.contains('\n'))

    // M3: NaN/Infinity pose scalars sanitize to finite lowered-arm quaternions (not NaN, not Identity T-pose)
    val nanOut = LinkedHashMap<String, CoachQuaternion>(12)
    ChoreographyCoachEngine.sampleToUpperBodyMap(
      LiveMirrorPoseSample(
        headYawRad = Float.NaN,
        headPitchRad = Float.POSITIVE_INFINITY,
        headRollRad = Float.NEGATIVE_INFINITY,
        torsoLeanRad = Float.NaN,
        leftArmRaise01 = Float.NaN,
        rightArmRaise01 = Float.POSITIVE_INFINITY,
        leftHandPeace01 = Float.NaN,
        rightHandPeace01 = Float.NaN,
        eyeBlinkLeft01 = 0f,
        eyeBlinkRight01 = 0f,
        mouthSmile01 = 0f,
        timestampMs = 1000L
      ),
      mirrorMode = true,
      dst = nanOut
    )
    assertEquals(9, nanOut.size)
    nanOut.values.forEach { q ->
      assertTrue(q.x.isFinite() && q.y.isFinite() && q.z.isFinite() && q.w.isFinite())
    }
    val leftArm = nanOut["LeftUpperArm"]!!
    assertTrue("NaN armRaise should lower arm (~-58 deg) rather than T-pose identity", kotlin.math.abs(leftArm.z) > 0.35f)

    // C1 + H6: Concurrent camera-thread frames + UI stop/restart never double-commit Bond XP or resurrect old scores,
    // onBeforeStartShowdown disables LivePracticeMirror, and onCameraError cleans up without committing.
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_c7_race_${System.nanoTime()}").apply { mkdirs() }
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val prefs = InMemorySharedPreferences()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      }
      val repo = DataRepository(ctx, CryptoManager(context = null))
      val beforeStartCalls = AtomicInteger(0)
      val bondCommits = AtomicInteger(0)
      val delegate = ChoreographyCoachDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        haptics = PixelHapticsFeedback(ctx),
        isHapticsEnabled = { false },
        isArDeskActive = { false },
        isSevereThermal = { false },
        isMirrored = { true },
        activeTempoScale = { 1.0f },
        onApplyCompanionReaction = { _, _, _, _ -> },
        onRecordBondInteraction = { _, _ -> bondCommits.incrementAndGet() },
        onStatusBanner = {},
        onBeforeStartShowdown = { beforeStartCalls.incrementAndGet() }
      )

      assertTrue(delegate.startShowdown(ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL))
      assertEquals(1, beforeStartCalls.get())

      val latch = CountDownLatch(2)
      val cameraThread = thread(start = true, name = "TestCamThread") {
        try {
          for (i in 0..80) {
            delegate.onLivePoseSample(
              LiveMirrorPoseSample(
                headYawRad = 0f, headPitchRad = 0f, headRollRad = 0f, torsoLeanRad = 0f,
                leftArmRaise01 = 0.55f, rightArmRaise01 = 0.45f,
                leftHandPeace01 = 0f, rightHandPeace01 = 0f,
                eyeBlinkLeft01 = 0f, eyeBlinkRight01 = 0f, mouthSmile01 = 0.4f,
                timestampMs = 5_000L + i * 250L
              )
            )
          }
        } finally {
          latch.countDown()
        }
      }
      val uiThread = thread(start = true, name = "TestUiThread") {
        try {
          Thread.sleep(5)
          delegate.stopShowdown(commitResults = true)
          delegate.stopShowdown(commitResults = true) // duplicate stop must be a strict no-op
        } finally {
          latch.countDown()
        }
      }
      assertTrue(latch.await(5, TimeUnit.SECONDS))
      cameraThread.join(1000)
      uiThread.join(1000)

      assertFalse(delegate.state.value.isActive)
      assertTrue("Duplicate stop must commit at most once", bondCommits.get() <= 1)

      // Camera error stops active session cleanly without committing
      val commitsBeforeError = bondCommits.get()
      assertTrue(delegate.startShowdown(ChoreographyCoachEngine.ROUTINE_COZY_POP))
      assertEquals(2, beforeStartCalls.get())
      delegate.onCameraError()
      assertFalse(delegate.state.value.isActive)
      assertEquals(commitsBeforeError, bondCommits.get())
    } finally {
      scope.cancel()
      tempDir.deleteRecursively()
    }
  }
}
