using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioTactilePlayTests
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

        private GameObject BuildSyntheticRig(out MiyukiUnityBridge bridge, out MiyukiIkController ik, out Transform head, out Transform rightHand, out Transform leftHand)
        {
            var root = new GameObject("StudioSyntheticRig");
            _created.Add(root);

            var hips = CreateBone("J_Bip_C_Hips", root.transform, new Vector3(0f, 0.94f, 0f));
            var spine = CreateBone("J_Bip_C_Spine", hips, new Vector3(0f, 0.14f, 0f));
            var chest = CreateBone("J_Bip_C_Chest", spine, new Vector3(0f, 0.10f, 0f));
            var upperChest = CreateBone("J_Bip_C_UpperChest", chest, new Vector3(0f, 0.08f, 0f));
            var neck = CreateBone("J_Bip_C_Neck", upperChest, new Vector3(0f, 0.10f, 0f));
            head = CreateBone("J_Bip_C_Head", neck, new Vector3(0f, 0.07f, 0f));

            var lShoulder = CreateBone("J_Bip_L_Shoulder", upperChest, new Vector3(-0.08f, 0.08f, 0f));
            var lUpper = CreateBone("J_Bip_L_UpperArm", lShoulder, new Vector3(-0.08f, 0f, 0f));
            var lLower = CreateBone("J_Bip_L_LowerArm", lUpper, new Vector3(-0.26f, 0f, 0f));
            leftHand = CreateBone("J_Bip_L_Hand", lLower, new Vector3(-0.24f, 0f, 0f));

            var rShoulder = CreateBone("J_Bip_R_Shoulder", upperChest, new Vector3(0.08f, 0.08f, 0f));
            var rUpper = CreateBone("J_Bip_R_UpperArm", rShoulder, new Vector3(0.08f, 0f, 0f));
            var rLower = CreateBone("J_Bip_R_LowerArm", rUpper, new Vector3(0.26f, 0f, 0f));
            rightHand = CreateBone("J_Bip_R_Hand", rLower, new Vector3(0.24f, 0f, 0f));

            ik = root.AddComponent<MiyukiIkController>();
            bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.ResolveReferences();
            bridge.CaptureRestPoses();
            return root;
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
        public void StudioBridge_TactileZones_CheekNoseHandIk_AndHairBrush_HaveFullParity()
        {
            BuildSyntheticRig(out MiyukiUnityBridge bridge, out _, out Transform head, out Transform rightHand, out Transform leftHand);
            Vector3 hp = head.position;

            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0f, 0.08f, 0.16f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.Headpat));
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(-0.055f, 0.036f, 0.11f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekLeft));
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0.055f, 0.036f, 0.11f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekRight));
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0f, 0.042f, 0.12f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.NoseBoop));
            Assert.That(bridge.ClassifyTouchZone(leftHand.position, null), Is.EqualTo(TouchZoneKind.HandLeft));
            Assert.That(bridge.ClassifyTouchZone(rightHand.position, null), Is.EqualTo(TouchZoneKind.HandRight));
            Assert.That(bridge.ClassifyTouchZone(hp + new Vector3(0.115f, 0.045f, 0f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.HairRibbon));
            Assert.That(bridge.ClassifyTouchZone(new Vector3(0f, 1.24f, 0.20f), "BodyHitCollider"), Is.EqualTo(TouchZoneKind.BodyTap));

            // Cheek poke blush + lean away
            bridge.TriggerTouchZone(TouchZoneKind.CheekLeft, hp + new Vector3(-0.055f, 0.036f, 0.11f));
            for (int i = 0; i < 6; i++) bridge.StepInteractivePlayForPreview(0.05f); // t = 0.30s
            Assert.That(bridge.TactilePlayController.ActiveCheekBlushWeight, Is.GreaterThan(0.70f));
            Assert.That(bridge.TactilePlayController.ActiveHeadAdditiveEulerDeg.y, Is.GreaterThan(6f));

            // Hand high-five 2-bone IK error < 2.5 cm
            Vector3 targetWorld = new Vector3(0.24f, 1.40f, 0.36f);
            bridge.SetHandReachTarget(targetWorld, active: true, holdHand: false, preferredHand: TouchZoneKind.HandRight);
            for (int i = 0; i < 45; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.03f);
            }
            Assert.That(bridge.TactilePlayController.LastHandReachErrorMeters, Is.LessThan(0.025f));
            bridge.SetHandReachTarget(Vector3.zero, active: false);
        }

        [Test]
        public void StudioBridge_CursorToys_TrackCatchAndAutoClearOnAsmrAndDance()
        {
            GameObject root = BuildSyntheticRig(out MiyukiUnityBridge bridge, out MiyukiIkController ik, out _, out _, out _);
            var activity = root.AddComponent<MiyukiActivityController>();
            var dance = root.AddComponent<MiyukiDanceController>();
            bridge.ResolveReferences();

            int catches = 0;
            bridge.OnCursorToyCaught += (_, _, _) => catches++;

            bridge.SetActiveCursorToy(CursorToyKind.GlowingFirefly);
            bridge.UpdateCursorToyWorldPosition(new Vector3(0.22f, 1.36f, 0.34f));
            for (int i = 0; i < 60 && catches == 0; i++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.04f);
            }
            Assert.That(ik.ikActive, Is.True);
            Assert.That(catches, Is.GreaterThanOrEqualTo(1));

            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);

            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetActiveCursorToy(CursorToyKind.FloatingPen);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.FloatingPen));

            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);
            dance.ExitDanceMode();

            // Verify PaperPlane mesh normals are non-degenerate unit length and hand palm basis maps palm forward for both hands
            Mesh planeMesh = MiyukiCursorToyController.BuildOrigamiPaperPlaneMesh();
            _created.Add(planeMesh);
            Assert.That(planeMesh.normals.Length, Is.GreaterThanOrEqualTo(30));
            for (int i = 0; i < planeMesh.normals.Length; i++)
            {
                Assert.That(planeMesh.normals[i].magnitude, Is.InRange(0.98f, 1.02f));
            }

            Quaternion qRight = MiyukiTactilePlayController.BuildHandCharSpaceRotation(false, Vector3.up, Vector3.forward, Vector3.down, Vector3.left);
            Quaternion qLeft = MiyukiTactilePlayController.BuildHandCharSpaceRotation(true, Vector3.up, Vector3.forward, Vector3.down, Vector3.right);
            Assert.That(Vector3.Dot(qRight * Vector3.left, Vector3.forward), Is.GreaterThan(0.99f));
            Assert.That(Vector3.Dot(qLeft * Vector3.right, Vector3.forward), Is.GreaterThan(0.99f));
        }
    }
}
