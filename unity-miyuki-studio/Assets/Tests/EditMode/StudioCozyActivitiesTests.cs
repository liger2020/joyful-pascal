using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioCozyActivitiesTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        private GameObject BuildSyntheticStudio30FingerRig(
            out MiyukiUnityBridge bridge,
            out MiyukiActivityController activity,
            out Transform leftHand,
            out Transform rightHand)
        {
            var root = new GameObject("StudioCozyActivitiesRig");
            _created.Add(root);

            Transform hips = CreateBone("J_Bip_C_Hips", root.transform, new Vector3(0f, 0.94f, 0f));
            Transform spine = CreateBone("J_Bip_C_Spine", hips, new Vector3(0f, 0.14f, 0f));
            Transform chest = CreateBone("J_Bip_C_Chest", spine, new Vector3(0f, 0.10f, 0f));
            Transform upperChest = CreateBone("J_Bip_C_UpperChest", chest, new Vector3(0f, 0.08f, 0f));
            Transform neck = CreateBone("J_Bip_C_Neck", upperChest, new Vector3(0f, 0.10f, 0f));
            CreateBone("J_Bip_C_Head", neck, new Vector3(0f, 0.07f, 0f));

            Transform lShoulder = CreateBone("J_Bip_L_Shoulder", upperChest, new Vector3(-0.08f, 0.08f, 0f));
            Transform lUpper = CreateBone("J_Bip_L_UpperArm", lShoulder, new Vector3(-0.08f, 0f, 0f));
            Transform lLower = CreateBone("J_Bip_L_LowerArm", lUpper, new Vector3(0f, -0.26f, 0f));
            leftHand = CreateBone("J_Bip_L_Hand", lLower, new Vector3(0f, -0.24f, 0f));
            BuildSyntheticHandFingers(leftHand, isLeft: true);

            Transform rShoulder = CreateBone("J_Bip_R_Shoulder", upperChest, new Vector3(0.08f, 0.08f, 0f));
            Transform rUpper = CreateBone("J_Bip_R_UpperArm", rShoulder, new Vector3(0.08f, 0f, 0f));
            Transform rLower = CreateBone("J_Bip_R_LowerArm", rUpper, new Vector3(0f, -0.26f, 0f));
            rightHand = CreateBone("J_Bip_R_Hand", rLower, new Vector3(0f, -0.24f, 0f));
            BuildSyntheticHandFingers(rightHand, isLeft: false);

            activity = root.AddComponent<MiyukiActivityController>();
            root.AddComponent<MiyukiIkController>();
            bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.ResolveReferences();
            bridge.CaptureRestPoses();
            return root;
        }

        private static void BuildSyntheticHandFingers(Transform hand, bool isLeft)
        {
            string side = isLeft ? "L" : "R";
            string[] digits = { "Thumb", "Index", "Middle", "Ring", "Little" };
            float[] zOffsets = { 0.036f, 0.024f, 0.008f, -0.008f, -0.024f };
            for (int d = 0; d < digits.Length; d++)
            {
                Transform b1 = CreateBone($"J_Bip_{side}_{digits[d]}1", hand, new Vector3(0f, -0.06f, zOffsets[d]));
                Transform b2 = CreateBone($"J_Bip_{side}_{digits[d]}2", b1, new Vector3(0f, -0.03f, 0f));
                CreateBone($"J_Bip_{side}_{digits[d]}3", b2, new Vector3(0f, -0.025f, 0f));
            }
        }

        private static Transform CreateBone(string name, Transform parent, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }

        [Test]
        public void StudioBridge_RhythmCheerTimingCombosAndAsmrGuard_HaveFullParity()
        {
            BuildSyntheticStudio30FingerRig(out MiyukiUnityBridge bridge, out MiyukiActivityController activity, out _, out _);

            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(64f), Is.EqualTo(RhythmHitJudgment.Perfect));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(129f), Is.EqualTo(RhythmHitJudgment.Great));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(199f), Is.EqualTo(RhythmHitJudgment.Good));
            Assert.That(MiyukiRhythmCheerController.ClassifyTimingErrorMs(210f), Is.EqualTo(RhythmHitJudgment.Miss));

            bridge.StartRhythmCheerSession(45f, 128f);
            Assert.That(bridge.IsRhythmCheerActive, Is.True);

            for (int b = 1; b <= 10; b++)
            {
                RhythmCheerTapResult res = bridge.EvaluateRhythmCheerTap(beatFloatOverride: b + 0.02f, bpmOverride: 128f);
                Assert.That(res.Judgment, Is.EqualTo(RhythmHitJudgment.Perfect));
            }
            Assert.That(bridge.RhythmCheerController.CurrentCombo, Is.EqualTo(10));
            Assert.That(bridge.RhythmCheerController.ActiveComboTier, Is.EqualTo(2));
            Assert.That(bridge.RhythmCheerController.TotalWinksTriggered, Is.GreaterThanOrEqualTo(2));
            Assert.That(bridge.RhythmCheerController.TotalVfxBurstsTriggered, Is.GreaterThanOrEqualTo(2));

            // Entering AsmrHeadRest cleanly blocks and stops Rhythm Cheer
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            bridge.SetActivity("AsmrHeadRest", syncCamera: false);
            Assert.That(bridge.IsRhythmCheerActive, Is.False);
        }

        [Test]
        public void StudioBridge_HandPose30FingersAndRpsPresentation_FaceCameraAndYieldToAsmr()
        {
            GameObject root = BuildSyntheticStudio30FingerRig(out MiyukiUnityBridge bridge, out MiyukiActivityController activity, out Transform leftHand, out Transform rightHand);
            MiyukiAvatarPoseCompositor compositor = bridge.AvatarContext.PoseCompositor;

            int posed = MiyukiHandPoseLibrary.ApplyBilateralHandSignPose(
                MiyukiHandSignKind.Paper,
                MiyukiHandSignKind.Scissors,
                compositor,
                animator: null,
                vrmInstance: null,
                weight01: 1f);
            Assert.That(posed, Is.EqualTo(30));

            Quaternion qRight = MiyukiHandPoseLibrary.ComputePresentedHandWorldRotation(
                root.transform, rightHand, compositor, null, null, isLeft: false, MiyukiHandSignKind.Scissors);
            Quaternion qLeft = MiyukiHandPoseLibrary.ComputePresentedHandWorldRotation(
                root.transform, leftHand, compositor, null, null, isLeft: true, MiyukiHandSignKind.Paper);
            Assert.That(Vector3.Dot(qRight * Vector3.left, Vector3.forward), Is.GreaterThan(0.90f));
            Assert.That(Vector3.Dot(qLeft * Vector3.right, Vector3.forward), Is.GreaterThan(0.90f));

            bridge.SetPresentedHandSign(MiyukiHandSignKind.Scissors, useLeftHand: false, holdSeconds: 4f, immediate: true);
            Assert.That(bridge.IsPresentingHandSign, Is.True);
            Assert.That(bridge.ActivePresentedHandSign, Is.EqualTo(MiyukiHandSignKind.Scissors));

            // ASMR Head-Rest clears active RPS hand presentation immediately
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            bridge.SetActivity("AsmrHeadRest", syncCamera: false);
            Assert.That(bridge.IsPresentingHandSign, Is.False);
            Assert.That(bridge.ActivePresentedHandSign, Is.EqualTo(MiyukiHandSignKind.Neutral));
        }
    }
}
