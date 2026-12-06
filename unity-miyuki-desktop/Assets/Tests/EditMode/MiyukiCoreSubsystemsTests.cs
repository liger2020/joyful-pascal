using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class MiyukiCoreSubsystemsTests
    {
        private static Mesh CreateTriangleMeshWithBlendShapes(params string[] shapeNames)
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(1f, 0f, 0f),
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
            mesh.triangles = new[] { 0, 1, 2 };

            var dv = new[] { new Vector3(0f, 0.01f, 0f), Vector3.zero, Vector3.zero };
            for (int i = 0; i < shapeNames.Length; i++)
            {
                mesh.AddBlendShapeFrame(shapeNames[i], 100f, dv, null, null);
            }
            return mesh;
        }

        [Test]
        public void MiyukiMToonPolishUtility_AndShaderGlobals_PolishMaterialsAndUpdateUniforms()
        {
            Shader mtoonShader = Shader.Find("VRM10/Universal Render Pipeline/MToon10");
            Shader toonShader = mtoonShader ?? Shader.Find("JoyfulPascal/AAAAnimeToon");
            Assert.That(toonShader, Is.Not.Null, "Expected MToon10 or AAAAnimeToon shader to resolve.");

            var root = new GameObject("PolishTestRoot");
            var head = new GameObject("Head");
            head.transform.SetParent(root.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.5f, 0f);

            Mesh mesh = CreateTriangleMeshWithBlendShapes("blink");
            var mf = root.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = root.AddComponent<MeshRenderer>();
            mr.receiveShadows = true;

            var skinMat = new Material(toonShader) { name = "Miyuki_Skin_Body" };
            skinMat.SetColor("_RimColor", Color.black);
            var faceMat = new Material(toonShader) { name = "Miyuki_Face" };
            faceMat.SetColor("_RimColor", Color.black);
            var bangsMat = new Material(toonShader) { name = "Miyuki_Hair_Bangs" };
            bangsMat.SetColor("_RimColor", Color.black);
            var browMat = new Material(toonShader) { name = "Miyuki_Brow_Lash" };
            var hairMat = new Material(toonShader) { name = "Miyuki_Hair_Back" };
            hairMat.SetColor("_RimColor", Color.black);
            var mouthMat = new Material(toonShader) { name = "Miyuki_Mouth" };
            var sheerMat = new Material(toonShader) { name = "Miyuki_Crystal_Ribbon" };
            var nailMat = new Material(toonShader) { name = "Miyuki_Nails" };
            nailMat.SetInt("_OutlineWidthMode", 1);
            nailMat.SetFloat("_OutlineWidth", 0.002f);
            mr.sharedMaterials = new[] { skinMat, faceMat, bangsMat, browMat, hairMat, mouthMat, sheerMat, nailMat };

            try
            {
                MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(root);

                Assert.That(mr.receiveShadows, Is.False);
                Assert.That(skinMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeToon"));
                Assert.That(faceMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeFace"));
                Assert.That(bangsMat.shader.name, Is.EqualTo("JoyfulPascal/MToon10Bangs"));
                Assert.That(browMat.shader.name, Is.EqualTo("JoyfulPascal/MToon10BrowThroughBangs"));
                Assert.That(hairMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeHair"));
                Assert.That(mouthMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeMouth"));
                Assert.That(sheerMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeSheer"));
                Assert.That(UnityEditor.EditorUtility.IsDirty(skinMat), Is.True);
                if (skinMat.HasProperty("_OutlineWidthMode"))
                {
                    Assert.That(skinMat.GetInt("_OutlineWidthMode"), Is.EqualTo(1));
                }
                Assert.That(skinMat.GetFloat("_OutlineWidth"), Is.EqualTo(0.0019f).Within(1e-5f));
                Assert.That(skinMat.GetFloat("_ShadingToonyFactor"), Is.GreaterThanOrEqualTo(0.88f));
                Assert.That(skinMat.GetColor("_RimColor").maxColorComponent, Is.GreaterThan(0.1f));

                if (nailMat.HasProperty("_OutlineWidthMode"))
                {
                    Assert.That(nailMat.GetInt("_OutlineWidthMode"), Is.EqualTo(0));
                }
                Assert.That(nailMat.GetFloat("_OutlineWidth"), Is.EqualTo(0f).Within(1e-5f));

                var globals = new MiyukiCharacterShaderGlobals();
                globals.SetHeadRest(Quaternion.identity, true);
                globals.TriggerWardrobeShimmerPulse(0.25f);
                Assert.That(Shader.GetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdWardrobeShimmerPulse), Is.EqualTo(1f).Within(1e-4f));

                head.transform.localRotation = Quaternion.Euler(10f, 20f, 0f);
                globals.UpdateGlobals(0.02f, root.transform, head.transform, happyWeight: 0f, elapsedDynamicsTime: 0.1f);
                float neutralDilation = Shader.GetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdEyeDilation);

                head.transform.localRotation = Quaternion.Euler(-5f, -15f, 0f);
                globals.UpdateGlobals(0.02f, root.transform, head.transform, happyWeight: 1.0f, elapsedDynamicsTime: 0.2f);
                float happyDilation = Shader.GetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdEyeDilation);
                Vector4 headFwd = Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdHeadForwardWS);

                Assert.That(happyDilation, Is.GreaterThan(neutralDilation));
                Assert.That(new Vector3(headFwd.x, headFwd.y, headFwd.z).magnitude, Is.EqualTo(1f).Within(1e-3f));

                // Advance past 0.25s shimmer duration -> uniform resets to 0
                globals.UpdateGlobals(0.30f, root.transform, head.transform, happyWeight: 0f, elapsedDynamicsTime: 0.5f);
                Assert.That(Shader.GetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdWardrobeShimmerPulse), Is.EqualTo(0f).Within(1e-4f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(skinMat);
                UnityEngine.Object.DestroyImmediate(faceMat);
                UnityEngine.Object.DestroyImmediate(bangsMat);
                UnityEngine.Object.DestroyImmediate(browMat);
                UnityEngine.Object.DestroyImmediate(hairMat);
                UnityEngine.Object.DestroyImmediate(mouthMat);
                UnityEngine.Object.DestroyImmediate(sheerMat);
                UnityEngine.Object.DestroyImmediate(nailMat);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MiyukiFacialExpressionController_BlinkSuppression_Coarticulation_AndEmptyVrmCacheGuard()
        {
            Assert.That(MiyukiFacialExpressionController.IsBlinkSuppressedEmotion("happy"), Is.True);
            Assert.That(MiyukiFacialExpressionController.IsBlinkSuppressedEmotion("RELAXED"), Is.True);
            Assert.That(MiyukiFacialExpressionController.IsBlinkSuppressedEmotion("neutral"), Is.False);
            Assert.That(MiyukiFacialExpressionController.IsBlinkSuppressedEmotion("sad"), Is.False);

            var exprCtrl = new MiyukiFacialExpressionController();
            exprCtrl.InitializeEmotionWeights("neutral");

            // Guard check: repeated EnsureVrmExpressionCache(null) must not reallocate
            exprCtrl.EnsureVrmExpressionCache(null);
            Assert.That(exprCtrl.IsVrmCacheBuilt, Is.True);
            Assert.That(() => exprCtrl.EnsureVrmExpressionCache(null), Is.Not.AllocatingGCMemory());

            var root = new GameObject("FaceTestRoot");
            Mesh faceMesh = CreateTriangleMeshWithBlendShapes(
                "blink", "aa", "ee", "happy", "relaxed", "cheekBlush", "softCatSmile", "Body_Bust_Size", "Sit_Chair_Drape");
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = faceMesh;
            var meshes = new[] { smr };

            try
            {
                // Neutral allows blink; happy suppresses blink to 0 and clears CurrentBlinkWeight
                exprCtrl.SetBlinkWeight(0.85f, "neutral", null, smr, meshes);
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("blink")), Is.EqualTo(85f).Within(0.1f));

                exprCtrl.SetBlinkWeight(0.85f, "happy", null, smr, meshes);
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("blink")), Is.EqualTo(0f).Within(0.1f));

                // Smooth expression blending & speech warmth (neutral + speaking -> relaxed 0.14)
                exprCtrl.SetExpression("happy", null, smr, meshes);
                Assert.That(exprCtrl.CurrentBlinkWeight, Is.EqualTo(0f).Within(1e-4f));
                string targetEmotion = exprCtrl.BeginTransitionExpression("neutral", 0.10f);
                for (int i = 0; i < 20; i++)
                {
                    exprCtrl.StepExpressionBlending(0.05f, targetEmotion, isSpeaking: true, null, smr, meshes);
                }
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("happy")), Is.LessThan(0.5f));
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("relaxed")), Is.EqualTo(14f).Within(0.5f));

                // Double-blink state machine advances at exact doubleBlinkGap (0.085f) without chaining >2 blinks per cluster
                float peakDoubleBlink = 0f;
                int clusterBlinks = 0;
                int maxClusterBlinks = 0;
                bool wasBlinking = false;
                float silentStepsTime = 0f;
                for (int i = 0; i < 240; i++)
                {
                    float w = exprCtrl.StepDoubleBlinkStateMachine(0.085f, "neutral", null, smr, meshes);
                    if (w > peakDoubleBlink) peakDoubleBlink = w;
                    bool isBlinking = w > 0.01f;
                    if (isBlinking && !wasBlinking)
                    {
                        if (silentStepsTime > 0.5f) clusterBlinks = 0;
                        clusterBlinks++;
                        if (clusterBlinks > maxClusterBlinks) maxClusterBlinks = clusterBlinks;
                        silentStepsTime = 0f;
                    }
                    else if (!isBlinking)
                    {
                        silentStepsTime += 0.085f;
                    }
                    wasBlinking = isBlinking;
                }
                Assert.That(peakDoubleBlink, Is.GreaterThan(0.2f), "Double-blink state machine must trigger blink over 20s window.");
                Assert.That(maxClusterBlinks, Is.LessThanOrEqualTo(2), "Double-blink state machine must never chain >2 blinks at exact doubleBlinkGap.");

                float happyDoubleBlink = exprCtrl.StepDoubleBlinkStateMachine(0.05f, "happy", null, smr, meshes);
                Assert.That(happyDoubleBlink, Is.EqualTo(0f).Within(1e-4f));

                // Coarticulated viseme + coupled jaw/cheek motion
                exprCtrl.SetCoarticulatedVisemeTarget("aa", 0.90f);
                exprCtrl.StepVisemeCoarticulation(0.04f, "neutral", true, null, smr, meshes);
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("aa")), Is.GreaterThan(35f));
                Assert.That(exprCtrl.CurrentCoupledJawOpenWeight, Is.GreaterThan(0.04f));

                // Micro-expression & body proportions
                exprCtrl.SetMicroExpression("cheekBlush", 0.5f, null, smr, meshes);
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("cheekBlush")), Is.EqualTo(50f).Within(0.1f));
                exprCtrl.SetBodyProportions(1.2f, 0f, 0f, 0f, smr, meshes);
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("Body_Bust_Size")), Is.EqualTo(120f).Within(0.1f));

                // Dance facial override + clear
                var danceWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                {
                    { "happy", 0.75f },
                    { "blink", 0.5f }
                };
                exprCtrl.ApplyDanceFacialWeights(danceWeights, null, smr, meshes);
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("happy")), Is.EqualTo(75f).Within(0.1f));
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("blink")), Is.EqualTo(50f).Within(0.1f));

                exprCtrl.ClearDanceFacialOverrides("neutral", false, null, smr, meshes, null);
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("blink")), Is.EqualTo(0f).Within(0.1f));
                Assert.That(smr.GetBlendShapeWeight(faceMesh.GetBlendShapeIndex("happy")), Is.EqualTo(0f).Within(0.1f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(faceMesh);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MiyukiAvatarPoseCompositor_QuinticEase_BoneMapping_ZeroAllocRestPose_AndAsmrLimbLock()
        {
            Assert.That(MiyukiAvatarPoseCompositor.EvaluateQuinticEase01(0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(MiyukiAvatarPoseCompositor.EvaluateQuinticEase01(0.5f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(MiyukiAvatarPoseCompositor.EvaluateQuinticEase01(1f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(MiyukiAvatarPoseCompositor.EvaluateQuinticEase01(0.2f), Is.LessThan(0.10f));
            Assert.That(MiyukiAvatarPoseCompositor.EvaluateQuinticEase01(0.8f), Is.GreaterThan(0.90f));

            Assert.That(MiyukiAvatarPoseCompositor.TryMapVrmBoneToUnity("leftThumbMetacarpal", out HumanBodyBones b1), Is.True);
            Assert.That(b1, Is.EqualTo(HumanBodyBones.LeftThumbProximal));
            Assert.That(MiyukiAvatarPoseCompositor.TryMapVrmBoneToUnity("leftThumbProximal", out HumanBodyBones b2), Is.True);
            Assert.That(b2, Is.EqualTo(HumanBodyBones.LeftThumbIntermediate));
            Assert.That(MiyukiAvatarPoseCompositor.TryMapVrmBoneToUnity("rightThumbMetacarpal", out HumanBodyBones b3), Is.True);
            Assert.That(b3, Is.EqualTo(HumanBodyBones.RightThumbProximal));
            Assert.That(MiyukiAvatarPoseCompositor.TryMapVrmBoneToUnity("rightThumbProximal", out HumanBodyBones b4), Is.True);
            Assert.That(b4, Is.EqualTo(HumanBodyBones.RightThumbIntermediate));
            Assert.That(MiyukiAvatarPoseCompositor.TryMapVrmBoneToUnity("nonexistentBoneName", out _), Is.False);

            var root = new GameObject("RigRoot");
            var hips = new GameObject("J_Bip_C_Hips");
            var spine = new GameObject("J_Bip_C_Spine");
            var head = new GameObject("J_Bip_C_Head");
            var lUpperArm = new GameObject("J_Bip_L_UpperArm");
            var lLowerArm = new GameObject("J_Bip_L_LowerArm");
            var lHand = new GameObject("J_Bip_L_Hand");
            var rUpperArm = new GameObject("J_Bip_R_UpperArm");
            var rLowerArm = new GameObject("J_Bip_R_LowerArm");
            var rHand = new GameObject("J_Bip_R_Hand");
            var outsideSibling = new GameObject("OutsideAccessory");

            hips.transform.SetParent(root.transform, false);
            hips.transform.localPosition = new Vector3(0f, 0.94f, 0f);
            spine.transform.SetParent(hips.transform, false);
            head.transform.SetParent(spine.transform, false);
            lUpperArm.transform.SetParent(spine.transform, false);
            lLowerArm.transform.SetParent(lUpperArm.transform, false);
            lHand.transform.SetParent(lLowerArm.transform, false);
            rUpperArm.transform.SetParent(spine.transform, false);
            rLowerArm.transform.SetParent(rUpperArm.transform, false);
            rHand.transform.SetParent(rLowerArm.transform, false);
            outsideSibling.transform.SetParent(root.transform, false);

            try
            {
                var compositor = new MiyukiAvatarPoseCompositor();
                compositor.RebindHumanoidBoneReferences(root.transform, null, null, null);
                compositor.CaptureRestPoses(root.transform, null, null);

                // Must exclude outsideSibling (10 bones inside hips subtree)
                Assert.That(compositor.RestPoseCount, Is.EqualTo(9));

                head.transform.localRotation = Quaternion.Euler(25f, 15f, -10f);
                compositor.RestoreRestPoses(); // warmup
                Assert.That(() => compositor.RestoreRestPoses(), Is.Not.AllocatingGCMemory());
                Assert.That(Quaternion.Angle(head.transform.localRotation, Quaternion.identity), Is.LessThan(0.01f));

                // T-pose cache guard must prevent reallocation on minimal rig
                compositor.ResetHumanoidNonFingerBonesToVrmaTPose(root.transform, null, null);
                Assert.That(compositor.IsVrmaTPoseCacheBuilt, Is.True);
                Assert.That(() => compositor.ResetHumanoidNonFingerBonesToVrmaTPose(root.transform, null, null), Is.Not.AllocatingGCMemory());

                // Option 1 Visible-Hands ASMR limb-lock invariant:
                // Resting arm/hand tracks must receive zero additive organic sway even during live speech
                Quaternion armTargetRot = Quaternion.Euler(-28f, 12f, -6f);
                Quaternion handTargetRot = Quaternion.Euler(5f, -8f, 10f);
                var asmrClip = new MiyukiRuntimeGestureClip
                {
                    name = "Desk_HeadRest_ASMR_Loop",
                    duration = 2.0f,
                    loop = true,
                    includesLowerBodyPose = false
                };
                asmrClip.tracks.Add(new MiyukiRuntimeBoneTrack
                {
                    humanoidBone = "Head",
                    boneTransform = head.transform,
                    times = new[] { 0f },
                    rotations = new[] { Quaternion.identity },
                    isFingerBone = false,
                    isLimbBone = false
                });
                asmrClip.tracks.Add(new MiyukiRuntimeBoneTrack
                {
                    humanoidBone = "LeftUpperArm",
                    boneTransform = lUpperArm.transform,
                    times = new[] { 0f },
                    rotations = new[] { armTargetRot },
                    isFingerBone = false,
                    isLimbBone = true
                });
                asmrClip.tracks.Add(new MiyukiRuntimeBoneTrack
                {
                    humanoidBone = "RightHand",
                    boneTransform = rHand.transform,
                    times = new[] { 0f },
                    rotations = new[] { handTargetRot },
                    isFingerBone = false,
                    isLimbBone = true
                });

                compositor.BuildGestureLookup(new[] { asmrClip });
                compositor.ActivateGestureClip("Desk_HeadRest_ASMR_Loop", isSeatedMode: true, crossFade: false);

                for (int step = 0; step < 12; step++)
                {
                    compositor.RestoreRestPoses();
                    compositor.EvaluateGesturePose(
                        0.033f,
                        root.transform,
                        "expressive",
                        isSeatedMode: true,
                        isSpeaking: true,
                        isListening: true,
                        listeningIntensity: 0.9f,
                        isThinking: false,
                        isHeadpatStroking: false,
                        headpatStrokeDelta: Vector2.zero,
                        windowDragVelocityPxPerSec: Vector2.zero);
                }

                Assert.That(Quaternion.Angle(lUpperArm.transform.localRotation, armTargetRot), Is.LessThan(0.05f),
                    "Option 1 ASMR must lock resting UpperArm against speech/idle additive sway.");
                Assert.That(Quaternion.Angle(rHand.transform.localRotation, handTargetRot), Is.LessThan(0.05f),
                    "Option 1 ASMR must lock resting Hand against speech/idle additive sway.");
                Assert.That(Quaternion.Angle(head.transform.localRotation, Quaternion.identity), Is.GreaterThan(0.15f),
                    "Head bone should still receive gentle organic motion during ASMR.");

                // 3-tier bone resolution fallback & SpringBone collider custom radii
                Transform resolvedHead = compositor.ResolveBoneByHumanoidName(root.transform, null, null, "J_Bip_C_Head");
                Assert.That(resolvedHead, Is.EqualTo(head.transform));

                var vrm = root.AddComponent<UniVRM10.Vrm10Instance>();
                var upperChest = new GameObject("J_Bip_C_UpperChest");
                upperChest.transform.SetParent(spine.transform, false);
                var lShoulder = new GameObject("J_Bip_L_Shoulder");
                lShoulder.transform.SetParent(upperChest.transform, false);
                compositor.RebindHumanoidBoneReferences(root.transform, null, vrm, null);
                compositor.EnsureTouchSpringCollider(vrm, upperChestRadius: 0.068f, shoulderRadius: 0.048f, upperChestSphereRadius: 0.078f);

                Transform ucColTf = upperChest.transform.Find("MiyukiUpperChestSpringColliders");
                Assert.That(ucColTf, Is.Not.Null);
                var ucCols = ucColTf.GetComponents<UniVRM10.VRM10SpringBoneCollider>();
                Assert.That(ucCols.Length, Is.EqualTo(2));
                Assert.That(ucCols[0].Radius, Is.EqualTo(0.068f).Within(1e-4f));
                Assert.That(ucCols[1].Radius, Is.EqualTo(0.078f).Within(1e-4f));

                Transform shColTf = lShoulder.transform.Find("MiyukiLeftShoulderSpringColliders");
                Assert.That(shColTf, Is.Not.Null);
                Assert.That(shColTf.GetComponent<UniVRM10.VRM10SpringBoneCollider>().Radius, Is.EqualTo(0.048f).Within(1e-4f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MiyukiLightRigController_OverlayModeContrastTuning_AndAllFivePresets()
        {
            var keyGo = new GameObject("KeyLight");
            var fillGo = new GameObject("FillLight");
            var rimGo = new GameObject("RimLight");
            Light keyLight = keyGo.AddComponent<Light>();
            Light fillLight = fillGo.AddComponent<Light>();
            Light rimLight = rimGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            fillLight.type = LightType.Directional;
            rimLight.type = LightType.Directional;

            try
            {
                var opaqueRig = new MiyukiLightRigController();
                var overlayRig = new MiyukiLightRigController();

                opaqueRig.ApplyEnvironmentPreset("Studio Dark", keyLight, fillLight, rimLight, isOverlayMode: false, immediate: true, out bool studioAr);
                Assert.That(studioAr, Is.False);
                Assert.That(fillLight.enabled, Is.False);
                Assert.That(rimLight.enabled, Is.False);

                overlayRig.ApplyEnvironmentPreset("Studio Dark", keyLight, fillLight, rimLight, isOverlayMode: true, immediate: true, out bool overlayAr);
                Assert.That(overlayAr, Is.False);

                // Round 2.2-A overlay cel-contrast tuning: deeper ground/hemi/fill, boosted key/rim
                Assert.That(overlayRig.GoalHemiIntensity, Is.EqualTo(opaqueRig.GoalHemiIntensity * 0.78f).Within(1e-4f));
                Assert.That(overlayRig.GoalFillIntensity, Is.EqualTo(opaqueRig.GoalFillIntensity * 0.74f).Within(1e-4f));
                Assert.That(overlayRig.GoalKeyIntensity, Is.EqualTo(opaqueRig.GoalKeyIntensity * 1.06f).Within(1e-4f));
                Assert.That(overlayRig.GoalRimIntensity, Is.EqualTo(opaqueRig.GoalRimIntensity * 1.08f).Within(1e-4f));
                Assert.That(overlayRig.GoalHemiGround.r, Is.LessThan(opaqueRig.GoalHemiGround.r));

                // AR Desk Mode requests passthrough while non-AR presets do not
                string[] nonArPresets = { "Daylight Sun", "Sunset Warmth", "Midnight Neon", "Studio Dark" };
                for (int i = 0; i < nonArPresets.Length; i++)
                {
                    opaqueRig.ApplyEnvironmentPreset(nonArPresets[i], keyLight, fillLight, rimLight, isOverlayMode: false, immediate: true, out bool ar);
                    Assert.That(ar, Is.False, $"Preset {nonArPresets[i]} should not request AR passthrough.");
                }
                opaqueRig.ApplyEnvironmentPreset("AR Desk Mode", keyLight, fillLight, rimLight, isOverlayMode: false, immediate: true, out bool arDesk);
                Assert.That(arDesk, Is.True);

                // StepLightingTransition respects canRun gate
                float beforeInt = keyLight.intensity;
                opaqueRig.ConfigureLights(
                    Color.white, Color.black, 0.5f,
                    Color.white, 1.5f, Vector3.one,
                    Color.white, 0.3f, Vector3.one,
                    Color.white, 0.5f, Vector3.one,
                    keyLight, fillLight, rimLight,
                    isOverlayMode: false,
                    immediate: false);
                // EditMode (!Application.isPlaying) snaps immediately in ConfigureLights; reset light intensity
                // to verify StepLightingTransition's canRun gate and exponential smoothing directly.
                keyLight.intensity = beforeInt;
                opaqueRig.StepLightingTransition(0.1f, canRun: false, keyLight, fillLight, rimLight);
                Assert.That(keyLight.intensity, Is.EqualTo(beforeInt).Within(1e-4f));
                opaqueRig.StepLightingTransition(0.1f, canRun: true, keyLight, fillLight, rimLight);
                Assert.That(keyLight.intensity, Is.GreaterThan(beforeInt));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(rimGo);
            }
        }
    }
}
