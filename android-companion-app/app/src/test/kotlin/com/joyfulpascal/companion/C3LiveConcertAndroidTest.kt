package com.joyfulpascal.companion

import com.joyfulpascal.companion.ai.ConcertRemoteCommandVerb
import com.joyfulpascal.companion.ai.LiveConcertCatalog
import com.joyfulpascal.companion.ai.LiveConcertSolver
import com.joyfulpascal.companion.sync.LanMeshProtocol
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class C3LiveConcertAndroidTest {
  private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").absoluteFile
    while (cur != null) {
      if (File(cur, "tests/golden/c3_live_concert_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_vramCapsFormationClampDmxGuardsParityAndRemoteAllowlist_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/c3_live_concert_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    val trackIds = doc["setlistTrackIds"]!!.jsonArray
    assertEquals(trackIds.size, LiveConcertCatalog.MAIN_SETLIST.size)
    trackIds.forEachIndexed { idx, el ->
      assertEquals(el.jsonPrimitive.content, LiveConcertCatalog.MAIN_SETLIST[idx].trackId)
    }

    doc["vramDancerCapCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val cap = LiveConcertSolver.resolveMaxDancersForVramProfile(
        c["vramProfile"]!!.jsonPrimitive.content,
        c["longevityTier"]!!.jsonPrimitive.content
      )
      assertEquals(c["expectedMaxDancers"]!!.jsonPrimitive.int, cap)
      assertEquals(c["expectedBadge"]!!.jsonPrimitive.content, LiveConcertSolver.formatVramCapBadge(cap))
    }

    doc["formationClampCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val (form, count) = LiveConcertSolver.clampFormationAndSquadCount(
        c["requestedFormation"]!!.jsonPrimitive.content,
        c["requestedCount"]!!.jsonPrimitive.int,
        c["maxDancers"]!!.jsonPrimitive.int
      )
      assertEquals(c["expectedFormation"]!!.jsonPrimitive.content, form)
      assertEquals(c["expectedCount"]!!.jsonPrimitive.int, count)
    }

    doc["dmxRateLimitCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val last = c["lastSentSec"]!!.jsonPrimitive.double
      val now = c["nowSec"]!!.jsonPrimitive.double
      val allowed = LiveConcertSolver.canSendDmxPulse(now, last)
      assertEquals(c["expectedAllowed"]!!.jsonPrimitive.boolean, allowed)
    }

    doc["dmxGlobalGuardCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val frame = LiveConcertSolver.computeBeatDmxFrame(
        entry = LiveConcertCatalog.MAIN_SETLIST.first(),
        beatFloat = 4.05f,
        beatPulse01 = 0.90f,
        hypeBoost01 = 0.60f,
        isEncore = false,
        canWriteGlobals = c["canWriteGlobals"]!!.jsonPrimitive.boolean,
        isStudioBaselineLocked = c["baselineLocked"]!!.jsonPrimitive.boolean,
        externalLightingOverrideActive = c["extOverride"]!!.jsonPrimitive.boolean
      )
      assertEquals("Case ${c["id"]}", c["expectedAllowGlobalWrite"]!!.jsonPrimitive.boolean, frame.allowGlobalStageWrite)
      assertTrue(frame.kelvin in LiveConcertSolver.MIN_KELVIN..LiveConcertSolver.MAX_KELVIN)
      assertTrue(frame.brightness01 in LiveConcertSolver.MIN_DMX_BRIGHTNESS..LiveConcertSolver.MAX_DMX_BRIGHTNESS)
      if (!frame.allowGlobalStageWrite) assertEquals(0f, frame.rimPulseBoost01, 1e-5f)
    }

    doc["dmxFrameParityCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val entry = LiveConcertCatalog.getSetlistEntry(
        c["setlistIndex"]!!.jsonPrimitive.int,
        c["isEncore"]!!.jsonPrimitive.boolean
      )
      val frame = LiveConcertSolver.computeBeatDmxFrame(
        entry = entry,
        beatFloat = c["beatFloat"]!!.jsonPrimitive.float,
        beatPulse01 = c["beatPulse01"]!!.jsonPrimitive.float,
        hypeBoost01 = c["hypeBoost01"]!!.jsonPrimitive.float,
        isEncore = c["isEncore"]!!.jsonPrimitive.boolean,
        canWriteGlobals = c["canWriteGlobals"]!!.jsonPrimitive.boolean,
        isStudioBaselineLocked = c["baselineLocked"]!!.jsonPrimitive.boolean,
        externalLightingOverrideActive = c["extOverride"]!!.jsonPrimitive.boolean
      )
      assertEquals("Parity ${c["id"]}", c["expectedAllowGlobalWrite"]!!.jsonPrimitive.boolean, frame.allowGlobalStageWrite)
      assertEquals("Parity ${c["id"]}", c["expectedIsBassDrop"]!!.jsonPrimitive.boolean, frame.isBassDrop)
      assertEquals("Parity ${c["id"]} R", c["expectedRed255"]!!.jsonPrimitive.int, frame.red255)
      assertEquals("Parity ${c["id"]} G", c["expectedGreen255"]!!.jsonPrimitive.int, frame.green255)
      assertEquals("Parity ${c["id"]} B", c["expectedBlue255"]!!.jsonPrimitive.int, frame.blue255)
      assertEquals("Parity ${c["id"]} K", c["expectedKelvin"]!!.jsonPrimitive.int, frame.kelvin)
      assertEquals("Parity ${c["id"]} Bri", c["expectedBrightness01"]!!.jsonPrimitive.float, frame.brightness01, 1e-3f)
      assertEquals("Parity ${c["id"]} Rim", c["expectedRimPulseBoost01"]!!.jsonPrimitive.float, frame.rimPulseBoost01, 1e-3f)
    }

    doc["remoteCommandCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val res = LiveConcertSolver.tryValidateRemoteCommand(
        c["verb"]!!.jsonPrimitive.content,
        c["arg"]!!.jsonPrimitive.content,
        c["bytes"]!!.jsonPrimitive.int
      )
      assertEquals("Case ${c["id"]}", c["expectedValid"]!!.jsonPrimitive.boolean, res.valid)
      if (res.valid) {
        assertEquals(c["expectedArg"]!!.jsonPrimitive.content, res.command?.arg)
      }
    }
  }

  @Test
  fun lanWireKinds_setlistCatalog_andViewModelCeiling_remainLocked() {
    assertEquals("CONCERT_REMOTE_CMD_REQ", LanMeshProtocol.KIND_CONCERT_REMOTE_REQ)
    assertEquals("CONCERT_REMOTE_CMD_RES", LanMeshProtocol.KIND_CONCERT_REMOTE_RES)
    assertEquals(4096, LanMeshProtocol.MAX_CONCERT_REMOTE_JSON_BYTES)
    assertEquals(3, LiveConcertCatalog.MAIN_SETLIST.size)
    assertTrue(LiveConcertCatalog.ENCORE_ENTRY.isEncore)
    assertEquals(10, ConcertRemoteCommandVerb.entries.size)
    assertEquals(3, StudioWorkspaceMode.entries.size)
    assertEquals(9, StudioWorkspaceMode.entries.sumOf { it.tabs.size })

    val vmFile = File(locateRepoRoot(), "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val vmLines = vmFile.readLines().size
    assertTrue("MainScreenViewModel.kt ($vmLines lines) must stay < 1350", vmLines < 1350)
    assertFalse(LiveConcertSolver.tryValidateRemoteCommand("SetFormation", "Hack", 32).valid)
    assertFalse(LiveConcertSolver.tryValidateRemoteCommand("Play", "-0", 32).valid)
  }
}
