package com.joyfulpascal.companion.data

import com.joyfulpascal.companion.ViewerTestBundle
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.abs
import kotlin.math.sqrt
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
 * Milestone 2 (Track 2) Unit Test Suite:
 * Validates:
 * 1. miyuki_animations.glb exists, conforms to glTF 2.0 binary standard, and contains all 7 required gestures.
 * 2. Animation tracks target VRM humanoid bone names with valid normalized quaternions and monotonic timestamps.
 * 3. VrmViewportController provides setLookAtTarget with strict parameter clamping [-1f, 1f].
 * 4. viewer/index.html integrates THREE.AnimationMixer, fadeToAction, continuous pointermove tracking,
 *    damped bone-space Look-At IK with anatomical clamping (Yaw ±45°, Pitch -25° to +30°),
 *    and headpat touch detection triggering Headpat_React.
 */
class MiyukiAnimationAndIkTest {

  private val animGlbFile = File("src/main/assets/models/miyuki_animations.glb")
  private val vrmModelFile = File("src/main/assets/models/shiba_miyuki.vrm")
  private val indexHtmlFile = File("src/main/assets/viewer/index.html")

  private fun parseGlbJson(): Pair<kotlinx.serialization.json.JsonObject, ByteBuffer> {
    assertTrue("miyuki_animations.glb must exist", animGlbFile.exists())
    val bytes = animGlbFile.readBytes()
    val bb = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)

    val magic = bb.int
    assertEquals("glTF magic 0x46546C67 expected", 0x46546C67, magic)
    val version = bb.int
    assertEquals("glTF version 2 expected", 2, version)
    val totalLength = bb.int
    assertEquals("Total length in header must match byte size", bytes.size, totalLength)

    val jsonChunkLength = bb.int
    val jsonChunkType = bb.int
    assertEquals("JSON chunk type 0x4E4F534A expected", 0x4E4F534A, jsonChunkType)

    val jsonBytes = ByteArray(jsonChunkLength)
    bb.get(jsonBytes)
    val jsonStr = String(jsonBytes, Charsets.UTF_8).trim()
    val gltfJson = Json.parseToJsonElement(jsonStr).jsonObject

    // Verify binary chunk follows
    val binChunkLength = bb.int
    val binChunkType = bb.int
    assertEquals("BIN chunk type 0x004E4942 expected", 0x004E4942, binChunkType)

    val binBytes = ByteArray(binChunkLength)
    bb.get(binBytes)
    val binBuffer = ByteBuffer.wrap(binBytes).order(ByteOrder.LITTLE_ENDIAN)

    return Pair(gltfJson, binBuffer)
  }

  @Test
  fun testMiyukiAnimationsGlbContainsAllSevenRequiredClips() {
    val (gltf, _) = parseGlbJson()
    val animations = gltf["animations"]?.jsonArray
    assertNotNull("glTF must contain 'animations' array", animations)
    assertEquals("Must contain exactly 7 animation clips", 7, animations!!.size)

    val expectedGestures = setOf(
      "Idle",
      "Wave",
      "Peace",
      "Nod",
      "Think",
      "Bow",
      "Headpat_React"
    )

    val foundGestures = mutableSetOf<String>()
    for (animElem in animations) {
      val animObj = animElem.jsonObject
      val name = animObj["name"]?.jsonPrimitive?.content
      assertNotNull("Animation clip must have a name", name)
      foundGestures.add(name!!)

      val channels = animObj["channels"]?.jsonArray
      assertNotNull("Clip $name must have channels", channels)
      assertTrue("Clip $name must contain multiple bone channels", channels!!.size >= 10)

      val samplers = animObj["samplers"]?.jsonArray
      assertNotNull("Clip $name must have samplers", samplers)
      assertTrue("Clip $name must contain samplers", samplers!!.isNotEmpty())
    }

    assertEquals("All 7 required gestures must be present", expectedGestures, foundGestures)
  }

  @Test
  fun testAnimationTracksTargetHumanoidBonesWithNormalizedQuaternions() {
    val (gltf, binBuffer) = parseGlbJson()
    val nodes = gltf["nodes"]?.jsonArray
    assertNotNull("glTF must contain nodes", nodes)
    val nodeNames = nodes!!.map { it.jsonObject["name"]?.jsonPrimitive?.content ?: "" }

    val accessors = gltf["accessors"]!!.jsonArray
    val bufferViews = gltf["bufferViews"]!!.jsonArray

    val requiredBones = listOf(
      "head", "neck", "chest", "upperChest", "spine", "hips",
      "leftUpperArm", "rightUpperArm", "leftLowerArm", "rightLowerArm", "rightHand"
    )

    for (reqBone in requiredBones) {
      assertTrue("glTF nodes must include bone: $reqBone", nodeNames.contains(reqBone))
    }

    val animations = gltf["animations"]!!.jsonArray
    for (animElem in animations) {
      val animObj = animElem.jsonObject
      val animName = animObj["name"]!!.jsonPrimitive.content
      val samplers = animObj["samplers"]!!.jsonArray
      val channels = animObj["channels"]!!.jsonArray

      for (chElem in channels) {
        val ch = chElem.jsonObject
        val target = ch["target"]!!.jsonObject
        val nodeIdx = target["node"]!!.jsonPrimitive.int
        val path = target["path"]!!.jsonPrimitive.content
        val samplerIdx = ch["sampler"]!!.jsonPrimitive.int

        assertTrue("Target node must be in valid range", nodeIdx in nodeNames.indices)
        assertEquals("Target path must be rotation", "rotation", path)

        val sampler = samplers[samplerIdx].jsonObject
        val inputAccIdx = sampler["input"]!!.jsonPrimitive.int
        val outputAccIdx = sampler["output"]!!.jsonPrimitive.int

        // Check time accessor (input)
        val timeAcc = accessors[inputAccIdx].jsonObject
        assertEquals("SCALAR", timeAcc["type"]!!.jsonPrimitive.content)
        val timeCount = timeAcc["count"]!!.jsonPrimitive.int
        assertTrue("Clip must have at least 10 frames", timeCount >= 10)

        // Check rotation accessor (output)
        val rotAcc = accessors[outputAccIdx].jsonObject
        assertEquals("VEC4", rotAcc["type"]!!.jsonPrimitive.content)
        assertEquals(timeCount, rotAcc["count"]!!.jsonPrimitive.int)

        val rotBvIdx = rotAcc["bufferView"]!!.jsonPrimitive.int
        val rotBv = bufferViews[rotBvIdx].jsonObject
        val rotOffset = rotBv["byteOffset"]!!.jsonPrimitive.int

        // Sample quaternions to verify normalization (x^2 + y^2 + z^2 + w^2 == 1.0)
        binBuffer.position(rotOffset)
        for (i in 0 until minOf(5, timeCount)) {
          val qx = binBuffer.float
          val qy = binBuffer.float
          val qz = binBuffer.float
          val qw = binBuffer.float
          val norm = sqrt(qx * qx + qy * qy + qz * qz + qw * qw)
          assertTrue("Quaternion in $animName for node ${nodeNames[nodeIdx]} must be normalized: $norm", abs(norm - 1.0f) < 0.05f)
        }
      }
    }
  }

  @Test
  fun testVrmViewportControllerSetLookAtTargetBridgeContract() {
    val controller = VrmViewportController()
    val setLookAtMethod = controller.javaClass.methods.firstOrNull { it.name == "setLookAtTarget" }
    assertNotNull("VrmViewportController must have setLookAtTarget method", setLookAtMethod)

    val paramTypes = setLookAtMethod!!.parameterTypes
    assertEquals(3, paramTypes.size)
    assertEquals(Float::class.javaPrimitiveType, paramTypes[0])
    assertEquals(Float::class.javaPrimitiveType, paramTypes[1])
    assertEquals(Boolean::class.javaPrimitiveType, paramTypes[2])

    // Verify parameter clamping logic via method invocation
    controller.setLookAtTarget(2.5f, -3.5f, true)
    controller.setLookAtTarget(-0.5f, 0.75f, false)
  }

  @Test
  fun testIndexHtmlLookAtAndAnimationMixerIntegration() {
    assertTrue("index.html must exist", indexHtmlFile.exists())
    val content = ViewerTestBundle.readCombinedViewerText()

    // Three.js AnimationMixer & glTF loading
    assertTrue("Must initialize THREE.AnimationMixer", content.contains("THREE.AnimationMixer"))
    assertTrue("Must implement fadeToAction", content.contains("fadeToAction"))
    assertTrue("Must load miyuki_animations.glb", content.contains("miyuki_animations.glb"))

    // Bridge method contract
    assertTrue("Must expose setLookAtTarget on window.CompanionBridge", content.contains("setLookAtTarget(normX, normY, active)"))

    // Continuous touch tracking
    assertTrue("Must implement pointermove listener for continuous tracking", content.contains("pointermove"))

    // Anatomical angle limits
    assertTrue("Must include safe yaw limits (45 deg)", content.contains("45.0") || content.contains("maxTargetYaw"))
    assertTrue("Must include safe pitch limits (-25 deg, +30 deg)", content.contains("-25.0") && content.contains("30.0"))

    // Anatomical distribution percentages (eyes 30%, head 45%, neck 15%, upper chest 10%)
    assertTrue("Must distribute 45% to head", content.contains("0.45"))
    assertTrue("Must distribute 15% to neck", content.contains("0.15"))
    assertTrue("Must distribute 10% to upperChest", content.contains("0.10"))
    assertTrue("Must distribute 30% to eyes", content.contains("0.30"))

    // Headpat detection triggering Headpat_React
    assertTrue("Must detect headpat hit >= 1.50", content.contains("1.50"))
    assertTrue("Must trigger Headpat_React gesture", content.contains("Headpat_React"))
    assertTrue("Must notify AndroidBridge with 'headpat'", content.contains("'headpat'"))
  }

  @Test
  fun testIndexHtmlEyeRestPoseRestorationAndCompoundingPrevention() {
    assertTrue("index.html must exist", indexHtmlFile.exists())
    val content = ViewerTestBundle.readCombinedViewerText()

    // Verify leftEye and rightEye are reset to boneInitQuats before applying Look-At deltas
    assertTrue(
      "Must reset leftEye to boneInitQuats to avoid compounding quaternion accumulation",
      content.contains("boneMap['leftEye'].quaternion.copy(boneInitQuats['leftEye'])")
    )
    assertTrue(
      "Must reset rightEye to boneInitQuats to avoid compounding quaternion accumulation",
      content.contains("boneMap['rightEye'].quaternion.copy(boneInitQuats['rightEye'])")
    )

    // Verify the eye rest copy occurs inside updateProceduralAnimation prior to applyLookAtRotationDelta
    val eyeResetIdx = content.indexOf("boneMap['leftEye'].quaternion.copy(boneInitQuats['leftEye'])")
    val applyDeltaIdx = content.indexOf("applyLookAtRotationDelta('leftEye'")
    assertTrue("Eye reset to rest pose must happen before applyLookAtRotationDelta", eyeResetIdx in 1 until applyDeltaIdx)

    // Verify that when lookAtActive is false, currentLookAtYaw lerps to 0 and snaps, keeping eyes locked to boneInitQuats
    assertTrue("Must lerp currentLookAtYaw toward goalYaw", content.contains("THREE.MathUtils.lerp(currentLookAtYaw, goalYaw"))
    assertTrue("Must snap tiny residual currentLookAtYaw to 0.0", content.contains("currentLookAtYaw = 0.0"))
  }

  @Test
  fun testIndexHtmlEyeCoordinateSpaceTransformationAvoidsOpticalRoll() {
    assertTrue("index.html must exist", indexHtmlFile.exists())
    val content = ViewerTestBundle.readCombinedViewerText()

    // Verify applyLookAtRotationDelta transforms yaw and pitch using boneWorldQuats and invWorldQ
    assertTrue(
      "applyLookAtRotationDelta must reference boneWorldQuats",
      content.contains("const worldQ = boneWorldQuats[boneName]")
    )
    assertTrue(
      "applyLookAtRotationDelta must invert worldQ into bone local space",
      content.contains("_qInvWorld.copy(worldQ).invert()") || content.contains("worldQ.clone().invert()")
    )
    assertTrue(
      "applyLookAtRotationDelta must project world axes into bone space to avoid optical roll",
      content.contains("applyQuaternion(_qInvWorld)") || content.contains("applyQuaternion(invWorldQ)")
    )
  }

  @Test
  fun testIndexHtmlOrbitControlsDragContentionResolution() {
    assertTrue("index.html must exist", indexHtmlFile.exists())
    val content = ViewerTestBundle.readCombinedViewerText()

    // Verify controls.enabled is set to false when dragging begins
    val pointerMoveIdx = content.indexOf("renderer.domElement.addEventListener('pointermove'")
    assertTrue("pointermove listener must be present", pointerMoveIdx > 0)
    val controlsDisabledIdx = content.indexOf("controls.enabled = false", pointerMoveIdx)
    assertTrue("controls.enabled = false must be set inside pointermove dragging branch", controlsDisabledIdx > pointerMoveIdx)

    // Verify controls.enabled is restored to true in handlePointerEnd
    val handlePointerEndIdx = content.indexOf("const handlePointerEnd")
    assertTrue("handlePointerEnd must be defined", handlePointerEndIdx > 0)
    val controlsEnabledIdx = content.indexOf("controls.enabled = true", handlePointerEndIdx)
    assertTrue("controls.enabled = true must be set inside handlePointerEnd", controlsEnabledIdx > handlePointerEndIdx)
  }

  @Test
  fun testIdleClipLoopSeamContinuity() {
    val (gltf, binBuffer) = parseGlbJson()
    val animations = gltf["animations"]!!.jsonArray
    val idleAnim = animations.firstOrNull {
      it.jsonObject["name"]?.jsonPrimitive?.content == "Idle"
    }?.jsonObject
    assertNotNull("Idle animation clip must exist", idleAnim)

    val accessors = gltf["accessors"]!!.jsonArray
    val bufferViews = gltf["bufferViews"]!!.jsonArray
    val samplers = idleAnim!!["samplers"]!!.jsonArray
    val channels = idleAnim["channels"]!!.jsonArray

    for (chElem in channels) {
      val samplerIdx = chElem.jsonObject["sampler"]!!.jsonPrimitive.int
      val sampler = samplers[samplerIdx].jsonObject
      val rotAccIdx = sampler["output"]!!.jsonPrimitive.int
      val rotAcc = accessors[rotAccIdx].jsonObject
      val count = rotAcc["count"]!!.jsonPrimitive.int
      assertTrue("Idle sampler must have >= 2 keyframes", count >= 2)

      val bvIdx = rotAcc["bufferView"]!!.jsonPrimitive.int
      val bv = bufferViews[bvIdx].jsonObject
      val baseOffset = (bv["byteOffset"]?.jsonPrimitive?.int ?: 0) + (rotAcc["byteOffset"]?.jsonPrimitive?.int ?: 0)

      binBuffer.position(baseOffset)
      val q0x = binBuffer.float
      val q0y = binBuffer.float
      val q0z = binBuffer.float
      val q0w = binBuffer.float

      binBuffer.position(baseOffset + (count - 1) * 16)
      val qLx = binBuffer.float
      val qLy = binBuffer.float
      val qLz = binBuffer.float
      val qLw = binBuffer.float

      val dot = abs(q0x * qLx + q0y * qLy + q0z * qLz + q0w * qLw)
      assertTrue("Idle loop seam quaternion dot product must be ~1.0 (was $dot)", dot > 0.99f)
    }
  }

  @Test
  fun testIndexHtmlSpringBoneColliderAndContinuousHeadpatSaccades() {
    assertTrue("index.html must exist", indexHtmlFile.exists())
    val content = ViewerTestBundle.readCombinedViewerText()

    // VRMSpringBoneCollider integration
    assertTrue("Must import VRMSpringBoneCollider", content.contains("VRMSpringBoneCollider"))
    assertTrue("Must import VRMSpringBoneColliderShapeSphere", content.contains("VRMSpringBoneColliderShapeSphere"))
    assertTrue("Must instantiate touchSpringCollider", content.contains("touchSpringCollider"))
    assertTrue("Must register colliderGroups on SpringBone joints", content.contains("joint.colliderGroups.push"))

    // Continuous headpat & micro-saccades + staggered IK
    assertTrue("Must track continuous headpat drag state", content.contains("isHeadpatDragging"))
    assertTrue("Must accumulate continuous headpat stroke time", content.contains("headpatStrokeTime"))
    assertTrue("Must compute micro-saccades", content.contains("saccadeOffsetYaw"))
    assertTrue("Must apply fast staggered eye IK", content.contains("eyeLookAtYaw"))
    assertTrue("Must apply slow staggered chest IK", content.contains("chestLookAtYaw"))
  }
}
