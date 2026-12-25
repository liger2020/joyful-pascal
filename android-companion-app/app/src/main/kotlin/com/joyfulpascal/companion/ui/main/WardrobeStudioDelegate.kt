package com.joyfulpascal.companion.ui.main

import android.net.Uri
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.WardrobeStoreManager
import com.joyfulpascal.companion.data.WardrobeStudioState
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

data class WardrobeFabricPresetSpec(
  val presetId: String,
  val displayName: String,
  val weaveMode: String,
  val primaryTintHex: String,
  val accentTintHex: String,
  val roughness01: Float,
  val sheen01: Float,
  val metallicTrim01: Float
)

data class WardrobeStudioUiState(
  val state: WardrobeStudioState = WardrobeStudioState.createDefault(),
  val customSlotUrls: Map<String, String> = emptyMap(),
  val customSlotLabels: Map<String, String> = emptyMap(),
  val isImportingGlb: Boolean = false
)

/**
 * Dedicated modular delegate owning U1 Layered Modular glTF Wardrobe 2.0, Live Fabric Studio,
 * and Analytical SpringBone Desk/Chair Colliders on Android.
 * Keeps MainScreenViewModel strictly below the 1,550-line architectural ceiling.
 */
class WardrobeStudioDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val onStatusBanner: (String) -> Unit,
  private val nowMsProvider: () -> Long = { System.currentTimeMillis() }
) {

  companion object {
    val FABRIC_PRESETS: List<WardrobeFabricPresetSpec> = listOf(
      WardrobeFabricPresetSpec("HonorAcademy", "Honor Academy", "Smooth", "#FFFFFF", "#FFFFFF", 0.72f, 0.0f, 0.0f),
      WardrobeFabricPresetSpec("MidnightVelvet", "Midnight Velvet", "VelvetSheen", "#343B66", "#B898E8", 0.84f, 0.78f, 0.45f),
      WardrobeFabricPresetSpec("SakuraSilk", "Sakura Silk", "SilkSatin", "#F7C8DA", "#FFEAF2", 0.34f, 0.62f, 0.25f),
      WardrobeFabricPresetSpec("SnowflakeSatin", "Snowflake Satin", "SilkSatin", "#CFEFFF", "#9AD9FF", 0.30f, 0.72f, 0.55f),
      WardrobeFabricPresetSpec("CozyKnitWarm", "Cozy Knit Warm", "CozyKnit", "#E6CCB2", "#C99A74", 0.90f, 0.28f, 0.05f),
      WardrobeFabricPresetSpec("CyberNeon", "Cyber Neon", "CottonTwill", "#293954", "#48F0FF", 0.42f, 0.50f, 0.88f)
    )

    val WEAVE_MODES: List<Pair<String, String>> = listOf(
      "Smooth" to "Smooth",
      "CottonTwill" to "Twill",
      "CozyKnit" to "Knit",
      "SilkSatin" to "Silk",
      "VelvetSheen" to "Velvet"
    )

    val TINT_SWATCHES: List<Pair<String, String>> = listOf(
      "#FFFFFF" to "Pure",
      "#343B66" to "Navy",
      "#F7C8DA" to "Sakura",
      "#CFEFFF" to "Ice",
      "#E6CCB2" to "Cream",
      "#293954" to "Cyber",
      "#B898E8" to "Violet",
      "#48F0FF" to "Cyan"
    )

    val SLOT_BUILT_INS: Map<String, List<Pair<String, String>>> = linkedMapOf(
      "Eyewear" to listOf("None" to "None", "ScholarGlasses" to "Scholar Glasses", "StarlightVisor" to "Starlight Visor"),
      "Headwear" to listOf("None" to "None", "VelvetRibbonBow" to "Ribbon Bow", "WinterBeret" to "Winter Beret"),
      "Neckwear" to listOf("None" to "None", "SilkScarf" to "Silk Scarf", "CrystalChoker" to "Crystal Choker"),
      "Shoulders" to listOf("None" to "None", "FrostCapelet" to "Frost Capelet")
    )

    fun buildFabricProfileJson(state: WardrobeStudioState): String {
      return buildJsonObject {
        put("presetId", state.fabricPresetId)
        put("weaveMode", state.weaveMode)
        put("primaryTintHex", state.primaryTintHex)
        put("accentTintHex", state.accentTintHex)
        put("roughness01", state.roughness01)
        put("sheen01", state.sheen01)
        put("metallicTrim01", state.metallicTrim01)
      }.toString()
    }
  }

  private val _state = MutableStateFlow(WardrobeStudioUiState())
  val state: StateFlow<WardrobeStudioUiState> = _state.asStateFlow()

  private val stateMutex = Mutex()
  private var sliderSaveJob: Job? = null
  private val slotGenerations = ConcurrentHashMap<String, AtomicLong>().apply {
    for (slot in WardrobeStoreManager.VALID_SLOTS) put(slot, AtomicLong(0L))
  }
  @Volatile private var hasHydrated: Boolean = false
  @Volatile private var hasUserMutatedBeforeHydration: Boolean = false

  private fun nextSlotGeneration(slot: String): Long =
    slotGenerations.computeIfAbsent(slot) { AtomicLong(0L) }.incrementAndGet()

  private fun currentSlotGeneration(slot: String): Long =
    slotGenerations.computeIfAbsent(slot) { AtomicLong(0L) }.get()

  fun cancelJobs() {
    sliderSaveJob?.cancel()
    sliderSaveJob = null
  }

  suspend fun hydrateFromDisk() {
    val (finalState, customUrls, customLabels) = stateMutex.withLock {
      val loaded = withContext(ioDispatcher) { repository.loadWardrobeStudioState() }
      val localCustomMap = withContext(ioDispatcher) { repository.loadCustomAccessorySlotUrls() }
      val merged = if (hasUserMutatedBeforeHydration) {
        LanSyncMergeEngine.mergeWardrobeStudioStates(loaded, _state.value.state)
      } else {
        loaded
      }
      val persisted = if (merged != loaded) {
        withContext(ioDispatcher) { repository.saveWardrobeStudioState(merged) }
      } else {
        loaded
      }
      val urls = HashMap<String, String>()
      val labels = HashMap<String, String>()
      for ((slot, pair) in localCustomMap) {
        if (getBuiltInForSlot(persisted, slot) == "None") {
          urls[slot] = pair.first
          labels[slot] = pair.second
        } else {
          withContext(ioDispatcher) { repository.clearCustomAccessoryGlb(slot) }
        }
      }
      hasHydrated = true
      _state.update {
        it.copy(
          state = persisted,
          customSlotUrls = urls,
          customSlotLabels = labels
        )
      }
      Triple(persisted, urls, labels)
    }
    pushFullStateToViewport(finalState, customUrls)
  }

  fun reapplyVisualsToViewport() {
    if (!hasHydrated) return
    val snap = _state.value
    pushFullStateToViewport(snap.state, snap.customSlotUrls)
  }

  suspend fun applySyncedState(
    @Suppress("UNUSED_PARAMETER") synced: WardrobeStudioState?
  ) {
    val (finalState, urls) = stateMutex.withLock {
      val persisted = withContext(ioDispatcher) { repository.loadWardrobeStudioState() }
      val diskCustomMap = withContext(ioDispatcher) { repository.loadCustomAccessorySlotUrls() }
      val resolvedUrls = HashMap<String, String>()
      val resolvedLabels = HashMap<String, String>()
      // Reconcile device-local custom .glb layers: if remote equipped a built-in on a slot, delete the
      // overridden local .glb on disk (preventing zombie resurrection); if remote sent "None", preserve local .glb!
      for (slot in WardrobeStoreManager.VALID_SLOTS) {
        if (getBuiltInForSlot(persisted, slot) != "None") {
          withContext(ioDispatcher) { repository.clearCustomAccessoryGlb(slot) }
        } else {
          diskCustomMap[slot]?.let { (url, label) ->
            resolvedUrls[slot] = url
            resolvedLabels[slot] = label
          }
        }
      }
      hasHydrated = true
      _state.update {
        it.copy(
          state = persisted,
          customSlotUrls = resolvedUrls,
          customSlotLabels = resolvedLabels
        )
      }
      Pair(persisted, resolvedUrls)
    }
    pushFullStateToViewport(finalState, urls)
  }

  fun selectFabricPreset(presetId: String) {
    val spec = FABRIC_PRESETS.firstOrNull { it.presetId.equals(presetId.trim(), ignoreCase = true) }
      ?: FABRIC_PRESETS.first()
    mutateAndPersistImmediate { cur ->
      cur.copy(
        fabricPresetId = spec.presetId,
        weaveMode = spec.weaveMode,
        primaryTintHex = spec.primaryTintHex,
        accentTintHex = spec.accentTintHex,
        roughness01 = spec.roughness01,
        sheen01 = spec.sheen01,
        metallicTrim01 = spec.metallicTrim01,
        updatedAtUtcMs = nowMsProvider()
      )
    }
    onStatusBanner("Applied '${spec.displayName}' Live Fabric preset.")
  }

  fun setWeaveMode(weaveMode: String) {
    mutateAndPersistImmediate { cur ->
      cur.copy(
        fabricPresetId = "Custom",
        weaveMode = weaveMode,
        updatedAtUtcMs = nowMsProvider()
      )
    }
  }

  fun setPrimaryTintHex(hex: String) {
    mutateAndPersistImmediate { cur ->
      cur.copy(
        fabricPresetId = "Custom",
        primaryTintHex = WardrobeStudioState.normalizeHexColor(hex, cur.primaryTintHex),
        updatedAtUtcMs = nowMsProvider()
      )
    }
  }

  fun setAccentTintHex(hex: String) {
    mutateAndPersistImmediate { cur ->
      cur.copy(
        fabricPresetId = "Custom",
        accentTintHex = WardrobeStudioState.normalizeHexColor(hex, cur.accentTintHex),
        updatedAtUtcMs = nowMsProvider()
      )
    }
  }

  fun setRoughness(value: Float) {
    val safe = if (value.isFinite()) value.coerceIn(0f, 1f) else 0.72f
    mutateSliderDebounced { cur ->
      cur.copy(fabricPresetId = "Custom", roughness01 = safe, updatedAtUtcMs = nowMsProvider())
    }
  }

  fun setSheen(value: Float) {
    val safe = if (value.isFinite()) value.coerceIn(0f, 1f) else 0f
    mutateSliderDebounced { cur ->
      cur.copy(fabricPresetId = "Custom", sheen01 = safe, updatedAtUtcMs = nowMsProvider())
    }
  }

  fun setMetallicTrim(value: Float) {
    val safe = if (value.isFinite()) value.coerceIn(0f, 1f) else 0f
    mutateSliderDebounced { cur ->
      cur.copy(fabricPresetId = "Custom", metallicTrim01 = safe, updatedAtUtcMs = nowMsProvider())
    }
  }

  fun resetFabricProfile() {
    val def = WardrobeStudioState.createDefault()
    mutateAndPersistImmediate { cur ->
      cur.copy(
        fabricPresetId = def.fabricPresetId,
        weaveMode = def.weaveMode,
        primaryTintHex = def.primaryTintHex,
        accentTintHex = def.accentTintHex,
        roughness01 = def.roughness01,
        sheen01 = def.sheen01,
        metallicTrim01 = def.metallicTrim01,
        updatedAtUtcMs = nowMsProvider()
      )
    }
    onStatusBanner("Reset Live Fabric Studio to Honor Academy default.")
  }

  fun selectBuiltInAccessory(slot: String, accessoryId: String) {
    val cleanSlot = WardrobeStoreManager.normalizeSlot(slot) ?: return
    val cleanId = MiyukiBridgeScriptBuilder.normalizeBuiltInAccessory(accessoryId) ?: "None"
    if (cleanId != "None" && !MiyukiBridgeScriptBuilder.isBuiltInAllowedForSlot(cleanSlot, cleanId)) return
    if (!hasHydrated) hasUserMutatedBeforeHydration = true
    val gen = nextSlotGeneration(cleanSlot)
    var updatedPreview = _state.value.state
    _state.update { ui ->
      val next = WardrobeStudioState.sanitize(
        withBuiltInSlot(ui.state, cleanSlot, cleanId).copy(updatedAtUtcMs = nowMsProvider())
      )
      updatedPreview = next
      ui.copy(
        state = next,
        customSlotUrls = ui.customSlotUrls - cleanSlot,
        customSlotLabels = ui.customSlotLabels - cleanSlot
      )
    }
    val previewId = getBuiltInForSlot(updatedPreview, cleanSlot)
    if (previewId == "None") {
      viewportController.clearModularAccessory(cleanSlot)
    } else {
      viewportController.setModularAccessory(cleanSlot, previewId)
    }
    scope.launch {
      stateMutex.withLock {
        if (gen != currentSlotGeneration(cleanSlot)) return@withLock
        withContext(ioDispatcher) { repository.clearCustomAccessoryGlb(cleanSlot) }
        val next = WardrobeStudioState.sanitize(
          withBuiltInSlot(_state.value.state, cleanSlot, cleanId).copy(updatedAtUtcMs = nowMsProvider())
        )
        val persisted = withContext(ioDispatcher) { repository.saveWardrobeStudioState(next) }
        _state.update { ui ->
          ui.copy(
            state = persisted,
            customSlotUrls = ui.customSlotUrls - cleanSlot,
            customSlotLabels = ui.customSlotLabels - cleanSlot
          )
        }
      }
    }
  }

  fun clearModularSlot(slot: String) {
    selectBuiltInAccessory(slot, "None")
  }

  fun importCustomAccessoryGlb(slot: String, uri: Uri) {
    val cleanSlot = WardrobeStoreManager.normalizeSlot(slot) ?: return
    if (!hasHydrated) hasUserMutatedBeforeHydration = true
    val gen = nextSlotGeneration(cleanSlot)
    scope.launch {
      _state.update { it.copy(isImportingGlb = true) }
      try {
        // Hold stateMutex around disk import & state commit so concurrent built-in swaps cannot delete our committed file
        val resultPair = stateMutex.withLock {
          if (gen != currentSlotGeneration(cleanSlot)) {
            return@withLock null
          }
          val importRes = repository.importCustomAccessoryGlb(cleanSlot, uri)
          if (gen != currentSlotGeneration(cleanSlot)) {
            // Superseded while reading stream: clean up newly imported file
            if (importRes.isSuccess) {
              withContext(ioDispatcher) { repository.clearCustomAccessoryGlb(cleanSlot) }
            }
            return@withLock null
          }
          importRes.fold(
            onSuccess = { (url, label) ->
              val next = WardrobeStudioState.sanitize(
                withBuiltInSlot(_state.value.state, cleanSlot, "None").copy(updatedAtUtcMs = nowMsProvider())
              )
              val persisted = withContext(ioDispatcher) { repository.saveWardrobeStudioState(next) }
              _state.update { ui ->
                ui.copy(
                  state = persisted,
                  customSlotUrls = ui.customSlotUrls + (cleanSlot to url),
                  customSlotLabels = ui.customSlotLabels + (cleanSlot to label),
                  isImportingGlb = false
                )
              }
              Result.success(Pair(url, label))
            },
            onFailure = { err ->
              _state.update { it.copy(isImportingGlb = false) }
              Result.failure(err)
            }
          )
        }
        resultPair?.onSuccess { (url, label) ->
          viewportController.setModularAccessory(cleanSlot, url)
          onStatusBanner("Equipped custom .glb '$label' on $cleanSlot.")
        }?.onFailure { err ->
          onStatusBanner(err.message ?: "Rejected invalid .glb accessory.")
        }
      } finally {
        _state.update { it.copy(isImportingGlb = false) }
      }
    }
  }

  fun setDeskChairCollidersEnabled(enabled: Boolean) {
    if (!hasHydrated) hasUserMutatedBeforeHydration = true
    _state.update { ui ->
      ui.copy(state = ui.state.copy(deskChairCollidersEnabled = enabled, updatedAtUtcMs = nowMsProvider()))
    }
    viewportController.setDeskChairCollidersEnabled(enabled)
    scope.launch {
      stateMutex.withLock {
        val next = _state.value.state.copy(
          deskChairCollidersEnabled = enabled,
          updatedAtUtcMs = nowMsProvider()
        )
        val persisted = withContext(ioDispatcher) { repository.saveWardrobeStudioState(next) }
        _state.update { it.copy(state = persisted) }
      }
    }
  }

  private fun mutateAndPersistImmediate(transform: (WardrobeStudioState) -> WardrobeStudioState) {
    if (!hasHydrated) hasUserMutatedBeforeHydration = true
    sliderSaveJob?.cancel()
    var preview = _state.value.state
    _state.update { ui ->
      val next = WardrobeStudioState.sanitize(transform(ui.state))
      preview = next
      ui.copy(state = next)
    }
    viewportController.setFabricStudioProfile(buildFabricProfileJson(preview))
    scope.launch {
      stateMutex.withLock {
        val next = WardrobeStudioState.sanitize(transform(_state.value.state))
        val persisted = withContext(ioDispatcher) { repository.saveWardrobeStudioState(next) }
        _state.update { it.copy(state = persisted) }
      }
    }
  }

  private fun mutateSliderDebounced(transform: (WardrobeStudioState) -> WardrobeStudioState) {
    if (!hasHydrated) hasUserMutatedBeforeHydration = true
    var preview = _state.value.state
    _state.update { ui ->
      val next = WardrobeStudioState.sanitize(transform(ui.state))
      preview = next
      ui.copy(state = next)
    }
    viewportController.setFabricStudioProfile(buildFabricProfileJson(preview))
    sliderSaveJob?.cancel()
    sliderSaveJob = scope.launch {
      delay(250L)
      stateMutex.withLock {
        val next = WardrobeStudioState.sanitize(transform(_state.value.state))
        val persisted = withContext(ioDispatcher) { repository.saveWardrobeStudioState(next) }
        _state.update { it.copy(state = persisted) }
      }
    }
  }

  private fun pushFullStateToViewport(state: WardrobeStudioState, customUrls: Map<String, String>) {
    viewportController.setDeskChairCollidersEnabled(state.deskChairCollidersEnabled)
    for (slot in WardrobeStoreManager.VALID_SLOTS) {
      val builtIn = getBuiltInForSlot(state, slot)
      val customUrl = customUrls[slot]
      when {
        builtIn != "None" -> viewportController.setModularAccessory(slot, builtIn)
        !customUrl.isNullOrBlank() -> viewportController.setModularAccessory(slot, customUrl)
        else -> viewportController.clearModularAccessory(slot)
      }
    }
    viewportController.setFabricStudioProfile(buildFabricProfileJson(state))
  }

  private fun getBuiltInForSlot(state: WardrobeStudioState, slot: String): String = when (slot) {
    "Eyewear" -> state.eyewearId
    "Headwear" -> state.headwearId
    "Neckwear" -> state.neckwearId
    "Shoulders" -> state.shouldersId
    else -> "None"
  }

  private fun withBuiltInSlot(state: WardrobeStudioState, slot: String, id: String): WardrobeStudioState = when (slot) {
    "Eyewear" -> state.copy(eyewearId = id)
    "Headwear" -> state.copy(headwearId = id)
    "Neckwear" -> state.copy(neckwearId = id)
    "Shoulders" -> state.copy(shouldersId = id)
    else -> state
  }
}
