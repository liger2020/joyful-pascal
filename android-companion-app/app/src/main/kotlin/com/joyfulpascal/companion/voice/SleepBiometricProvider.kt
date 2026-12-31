package com.joyfulpascal.companion.voice

import android.content.Context
import android.content.pm.PackageManager
import android.health.connect.HealthConnectException
import android.health.connect.HealthConnectManager
import android.health.connect.ReadRecordsRequestUsingFilters
import android.health.connect.ReadRecordsResponse
import android.health.connect.TimeInstantRangeFilter
import android.health.connect.datatypes.HeartRateRecord
import android.health.connect.datatypes.HeartRateVariabilityRmssdRecord
import android.os.Build
import android.os.OutcomeReceiver
import androidx.annotation.RequiresApi
import androidx.core.content.ContextCompat
import com.joyfulpascal.companion.ai.SleepBioSignalSample
import com.joyfulpascal.companion.ai.SleepBioSourceKind
import com.joyfulpascal.companion.ai.SleepSanctuarySolver
import java.time.Instant
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import kotlin.coroutines.resume
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Clean abstraction for optional ephemeral RAM-only sleep relaxation signals on Android.
 * Baseline mode requires zero wearables, zero permissions, and zero external SDKs.
 */
interface SleepBiometricProvider {
  val isPlatformHealthConnectSupported: Boolean
  fun hasHealthConnectPermissions(): Boolean
  suspend fun readLatestEphemeralRelaxationSample(): SleepBioSignalSample
  fun close() {}
}

/**
 * Optional native Android 14+ (API 34+, built directly into compileSdk 36) Health Connect HRV/HR
 * reader. Strictly checks runtime permission before querying; immediately reduces records into
 * a single anonymized RAM-only relaxation scalar [0, 1] and discards all raw physiological data.
 */
class PlatformHealthConnectSleepBiometricProvider(
  private val appContext: Context?
) : SleepBiometricProvider {

  companion object {
    const val PERMISSION_READ_HR = "android.permission.health.READ_HEART_RATE"
    const val PERMISSION_READ_HRV = "android.permission.health.READ_HEART_RATE_VARIABILITY"
    private const val LOOKBACK_MINUTES = 30L
    private const val IPC_TIMEOUT_MS = 5_000L
  }

  private val executorLock = Any()
  @Volatile private var callbackExecutor: ExecutorService? = null
  @Volatile private var closed = false

  private fun getOrCreateExecutor(): ExecutorService? = synchronized(executorLock) {
    if (closed) return@synchronized null
    callbackExecutor ?: Executors.newSingleThreadExecutor { r ->
      Thread(r, "MiyukiHealthConnectReader").apply { isDaemon = true }
    }.also { callbackExecutor = it }
  }

  override fun close() {
    synchronized(executorLock) {
      closed = true
      callbackExecutor?.shutdownNow()
      callbackExecutor = null
    }
  }

  override val isPlatformHealthConnectSupported: Boolean
    get() = appContext != null && Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE

  override fun hasHealthConnectPermissions(): Boolean {
    val ctx = appContext ?: return false
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.UPSIDE_DOWN_CAKE) return false
    val hasHr = ContextCompat.checkSelfPermission(ctx, PERMISSION_READ_HR) == PackageManager.PERMISSION_GRANTED
    val hasHrv = ContextCompat.checkSelfPermission(ctx, PERMISSION_READ_HRV) == PackageManager.PERMISSION_GRANTED
    return hasHr || hasHrv
  }

  override suspend fun readLatestEphemeralRelaxationSample(): SleepBioSignalSample {
    val ctx = appContext ?: return SleepBioSignalSample.UNAVAILABLE
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
      return SleepBioSignalSample.UNAVAILABLE
    }
    if (!hasHealthConnectPermissions()) {
      return SleepBioSignalSample.UNAVAILABLE
    }
    return readApi34HealthConnectSample(ctx)
  }

  @RequiresApi(Build.VERSION_CODES.UPSIDE_DOWN_CAKE)
  private suspend fun readApi34HealthConnectSample(ctx: Context): SleepBioSignalSample {
    val manager = runCatching {
      ctx.getSystemService(HealthConnectManager::class.java)
    }.getOrNull() ?: return SleepBioSignalSample.UNAVAILABLE

    val end = Instant.now()
    val start = end.minusSeconds(LOOKBACK_MINUTES * 60L)
    val range = TimeInstantRangeFilter.Builder()
      .setStartTime(start)
      .setEndTime(end)
      .build()

    val hasHrv = ContextCompat.checkSelfPermission(ctx, PERMISSION_READ_HRV) == PackageManager.PERMISSION_GRANTED
    val hasHr = ContextCompat.checkSelfPermission(ctx, PERMISSION_READ_HR) == PackageManager.PERMISSION_GRANTED

    val rmssdMs: Float = if (hasHrv) {
      runCatching { withTimeoutOrNull(IPC_TIMEOUT_MS) { readLatestRmssdMs(manager, range) } ?: -1f }.getOrDefault(-1f)
    } else {
      -1f
    }

    val hrBpm: Float = if (hasHr) {
      runCatching { withTimeoutOrNull(IPC_TIMEOUT_MS) { readLatestHeartRateBpm(manager, range) } ?: -1f }.getOrDefault(-1f)
    } else {
      -1f
    }

    val scalar = SleepSanctuarySolver.normalizeHrvAndHrToRelaxationScalar(rmssdMs, hrBpm)
    if (scalar < 0f) return SleepBioSignalSample.UNAVAILABLE
    return SleepBioSignalSample(
      sourceKind = SleepBioSourceKind.HealthConnectHrv,
      relaxationIndex01 = scalar,
      measuredBreathRateHz = 0f,
      sampleEpochSec = System.currentTimeMillis() / 1000.0
    )
  }

  @RequiresApi(Build.VERSION_CODES.UPSIDE_DOWN_CAKE)
  private suspend fun readLatestRmssdMs(
    manager: HealthConnectManager,
    range: TimeInstantRangeFilter
  ): Float = suspendCancellableCoroutine { cont ->
    val exec = getOrCreateExecutor() ?: return@suspendCancellableCoroutine cont.resume(-1f)
    val req = ReadRecordsRequestUsingFilters.Builder(HeartRateVariabilityRmssdRecord::class.java)
      .setTimeRangeFilter(range)
      .setPageSize(10)
      .build()
    manager.readRecords(
      req,
      exec,
      object : OutcomeReceiver<ReadRecordsResponse<HeartRateVariabilityRmssdRecord>, HealthConnectException> {
        override fun onResult(result: ReadRecordsResponse<HeartRateVariabilityRmssdRecord>) {
          val latest = result.records.maxByOrNull { it.time }
          if (cont.isActive) cont.resume(latest?.heartRateVariabilityMillis?.toFloat() ?: -1f)
        }

        override fun onError(error: HealthConnectException) {
          if (cont.isActive) cont.resume(-1f)
        }
      }
    )
  }

  @RequiresApi(Build.VERSION_CODES.UPSIDE_DOWN_CAKE)
  private suspend fun readLatestHeartRateBpm(
    manager: HealthConnectManager,
    range: TimeInstantRangeFilter
  ): Float = suspendCancellableCoroutine { cont ->
    val exec = getOrCreateExecutor() ?: return@suspendCancellableCoroutine cont.resume(-1f)
    val req = ReadRecordsRequestUsingFilters.Builder(HeartRateRecord::class.java)
      .setTimeRangeFilter(range)
      .setPageSize(10)
      .build()
    manager.readRecords(
      req,
      exec,
      object : OutcomeReceiver<ReadRecordsResponse<HeartRateRecord>, HealthConnectException> {
        override fun onResult(result: ReadRecordsResponse<HeartRateRecord>) {
          val latestSample = result.records
            .flatMap { it.samples }
            .maxByOrNull { it.time }
          if (cont.isActive) cont.resume(latestSample?.beatsPerMinute?.toFloat() ?: -1f)
        }

        override fun onError(error: HealthConnectException) {
          if (cont.isActive) cont.resume(-1f)
        }
      }
    )
  }
}
