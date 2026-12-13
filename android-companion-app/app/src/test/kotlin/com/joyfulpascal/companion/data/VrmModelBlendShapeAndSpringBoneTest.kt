package com.joyfulpascal.companion.data

import com.joyfulpascal.companion.ViewerTestBundle
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.double
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Milestone 1 (Track 3) Unit Test Suite:
 * Verifies that shiba_miyuki.vrm contains:
 * 1. 4 baked native GPU BlendShapes (Body_Bust_Size, Body_Waist_Slim, Body_Hip_Width, Body_Thigh_Full) on glTF meshes.
 * 2. VRMC_vrm custom expressions for all 4 body sliders binding to Body, Sheer, and Uniform nodes.
 * 3. VRMC_springBone hip sphere collider on node 130 (J_Bip_C_Hips) assigned to skirt spring chains.
 * 4. viewer/index.html provides O(1) GPU morph target updates with CPU sculptor fallback.
 */
class VrmModelBlendShapeAndSpringBoneTest {

  private val modelFile = File("src/main/assets/models/shiba_miyuki.vrm")
  private val indexHtmlFile = File("src/main/assets/viewer/index.html")

  private fun parseGltfJson(): kotlinx.serialization.json.JsonObject {
    assertTrue("shiba_miyuki.vrm must exist", modelFile.exists())
    val bytes = modelFile.readBytes()
    val bb = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)

    val magic = bb.int
    assertEquals("GLTF magic 0x46546C67 expected", 0x46546C67, magic)
    val version = bb.int
    assertEquals("GLTF version 2 expected", 2, version)
    val totalLength = bb.int
    assertEquals("Total length in header must match file length", bytes.size, totalLength)

    val jsonChunkLength = bb.int
    val jsonChunkType = bb.int
    assertEquals("JSON chunk type 0x4E4F534A expected", 0x4E4F534A, jsonChunkType)

    val jsonBytes = ByteArray(jsonChunkLength)
    bb.get(jsonBytes)
    val jsonStr = String(jsonBytes, Charsets.UTF_8).trim()
    return Json.parseToJsonElement(jsonStr).jsonObject
  }

  @Test
  fun testVrmContainsFourNativeGpuBodyMorphTargets() {
    val gltf = parseGltfJson()
    val meshes = gltf["meshes"]?.jsonArray
    assertNotNull("meshes must exist", meshes)
    assertTrue("At least 6 meshes expected in model", meshes!!.size >= 6)

    val expectedTargets = listOf("Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full")
    val targetMeshIndices = listOf(0, 4, 5) // Body.baked, Miyuki_Sheer, Miyuki_Uniform

    for (mIdx in targetMeshIndices) {
      val mesh = meshes[mIdx].jsonObject
      val meshName = mesh["name"]?.jsonPrimitive?.content ?: "mesh_$mIdx"
      val prim = mesh["primitives"]!!.jsonArray[0].jsonObject

      assertTrue("Mesh $meshName must contain 'targets' array", prim.containsKey("targets"))
      val targets = prim["targets"]!!.jsonArray
      assertEquals("Mesh $meshName must have exactly 4 morph targets", 4, targets.size)

      for (tIdx in 0 until 4) {
        val targetObj = targets[tIdx].jsonObject
        assertTrue("Target $tIdx in $meshName must have POSITION accessor", targetObj.containsKey("POSITION"))
      }

      val extras = mesh["extras"]?.jsonObject
      assertNotNull("Mesh $meshName must contain extras with targetNames", extras)
      val targetNamesArray = extras!!["targetNames"]!!.jsonArray
      assertEquals("targetNames must contain 4 entries", 4, targetNamesArray.size)
      for (i in 0 until 4) {
        assertEquals("Target name mismatch at index $i", expectedTargets[i], targetNamesArray[i].jsonPrimitive.content)
      }
    }
  }

  @Test
  fun testVrmExpressionsContainFourCustomBodySliders() {
    val gltf = parseGltfJson()
    val extensions = gltf["extensions"]?.jsonObject
    assertNotNull("extensions must exist", extensions)
    val vrm = extensions!!["VRMC_vrm"]?.jsonObject
    assertNotNull("extensions must contain VRMC_vrm", vrm)
    val exprs = vrm!!["expressions"]?.jsonObject
    assertNotNull("VRMC_vrm must contain expressions", exprs)

    val customExprs = exprs!!["custom"]?.jsonObject
    assertNotNull("VRMC_vrm expressions must contain custom", customExprs)
    val expectedSliders = listOf("Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full")

    for (slider in expectedSliders) {
      assertTrue("Custom expressions must contain $slider", customExprs!!.containsKey(slider))
      val expr = customExprs[slider]!!.jsonObject
      val binds = expr["morphTargetBinds"]!!.jsonArray
      assertEquals("$slider must bind across all 3 body meshes (Body, Sheer, Uniform)", 3, binds.size)

      val boundNodes = mutableSetOf<Int>()
      for (b in 0 until binds.size) {
        val bind = binds[b].jsonObject
        boundNodes.add(bind["node"]!!.jsonPrimitive.int)
        assertEquals("Weight in morphTargetBind must be 1.0", 1.0, bind["weight"]!!.jsonPrimitive.double, 1e-4)
      }
      assertTrue("Must bind to Body node 132", boundNodes.contains(132))
      assertTrue("Must bind to Sheer node 137", boundNodes.contains(137))
      assertTrue("Must bind to Uniform node 138", boundNodes.contains(138))
    }
  }

  @Test
  fun testVrmSpringBoneContainsHipsColliderAndSkirtAssignments() {
    val gltf = parseGltfJson()
    val extensions = gltf["extensions"]?.jsonObject
    assertNotNull("extensions must exist", extensions)
    val sb = extensions!!["VRMC_springBone"]?.jsonObject
    assertNotNull("extensions must contain VRMC_springBone", sb)

    val colliders = sb!!["colliders"]?.jsonArray
    assertNotNull("VRMC_springBone colliders must exist", colliders)
    assertTrue("VRMC_springBone must have 9 colliders including Hips", colliders!!.size >= 9)

    // Check collider 8 on node 130 (J_Bip_C_Hips)
    val hipCollider = colliders[8].jsonObject
    assertEquals("Collider 8 must be assigned to node 130 (J_Bip_C_Hips)", 130, hipCollider["node"]!!.jsonPrimitive.int)
    val shape = hipCollider["shape"]!!.jsonObject["sphere"]!!.jsonObject
    val radius = shape["radius"]!!.jsonPrimitive.double
    assertTrue("Hip collider radius must be at least 0.10m to encompass pelvis", radius >= 0.10)

    val colliderGroups = sb["colliderGroups"]?.jsonArray
    assertNotNull("colliderGroups must exist", colliderGroups)
    assertTrue("Must have at least 9 colliderGroups", colliderGroups!!.size >= 9)
    val hipCg = colliderGroups[8].jsonObject
    val hipCols = hipCg["colliders"]!!.jsonArray
    assertEquals("ColliderGroup 8 must contain collider 8", 8, hipCols[0].jsonPrimitive.int)

    // Check skirt springs have hip colliderGroup assigned
    val skirtSpringNames = setOf("Skirt_FL", "Skirt_FR", "Skirt_SL", "Skirt_SR", "Skirt_BL", "Skirt_BR")
    val springs = sb["springs"]!!.jsonArray
    var verifiedSkirtCount = 0

    for (s in 0 until springs.size) {
      val spring = springs[s].jsonObject
      val sName = spring["name"]?.jsonPrimitive?.content ?: ""
      if (sName in skirtSpringNames) {
        val cgs = spring["colliderGroups"]!!.jsonArray
        var hasHipGroup = false
        for (c in 0 until cgs.size) {
          if (cgs[c].jsonPrimitive.int == 8) {
            hasHipGroup = true
            break
          }
        }
        assertTrue("Skirt spring $sName must have hip colliderGroup 8 assigned to prevent pelvis clipping", hasHipGroup)
        verifiedSkirtCount++
      }
    }
    assertEquals("All 6 skirt spring chains must be verified", 6, verifiedSkirtCount)
  }

  @Test
  fun testIndexHtmlSupportsGpuMorphTargetsWithCpuFallback() {
    assertTrue("viewer/index.html must exist", indexHtmlFile.exists())
    val content = ViewerTestBundle.readCombinedViewerText()

    assertTrue(
      "index.html must implement hasNativeBodyMorphTargets()",
      content.contains("function hasNativeBodyMorphTargets()")
    )
    assertTrue(
      "index.html must implement applyBodyProportions()",
      content.contains("function applyBodyProportions()")
    )
    assertTrue(
      "index.html must preserve applyProceduralBodySculpt() as CPU fallback",
      content.contains("function applyProceduralBodySculpt()")
    )
    assertTrue(
      "applyBodyProportions must update mesh.morphTargetInfluences directly",
      content.contains("item.morphTargetInfluences[idx] = morphTargetsCurrent[name]")
    )
    assertTrue(
      "setBodyMorph must invoke applyBodyProportions",
      content.contains("setBodyMorph(name, value)") && content.contains("applyBodyProportions();")
    )
    assertTrue(
      "setBodyProportions must invoke applyBodyProportions",
      content.contains("setBodyProportions(bust, waist, hip, thigh)")
    )
    assertTrue(
      "resetBodyMorphs must invoke applyBodyProportions",
      content.contains("resetBodyMorphs()")
    )
  }
}
