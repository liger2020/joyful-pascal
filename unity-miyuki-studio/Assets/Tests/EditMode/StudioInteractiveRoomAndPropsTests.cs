using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioInteractiveRoomAndPropsTests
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

        private GameObject BuildSyntheticRig(
            out MiyukiUnityBridge bridge,
            out MiyukiActivityController activity,
            out MiyukiDanceController dance,
            out MiyukiBackdropController backdrop)
        {
            var root = new GameObject("StudioRoomPropsRig");
            _created.Add(root);

            var hips = CreateBone("J_Bip_C_Hips", root.transform, new Vector3(0f, 0.94f, 0f));
            var spine = CreateBone("J_Bip_C_Spine", hips, new Vector3(0f, 0.14f, 0f));
            var chest = CreateBone("J_Bip_C_Chest", spine, new Vector3(0f, 0.10f, 0f));
            var upperChest = CreateBone("J_Bip_C_UpperChest", chest, new Vector3(0f, 0.08f, 0f));
            var neck = CreateBone("J_Bip_C_Neck", upperChest, new Vector3(0f, 0.10f, 0f));
            CreateBone("J_Bip_C_Head", neck, new Vector3(0f, 0.07f, 0f));

            var lShoulder = CreateBone("J_Bip_L_Shoulder", upperChest, new Vector3(-0.08f, 0.08f, 0f));
            var lUpper = CreateBone("J_Bip_L_UpperArm", lShoulder, new Vector3(-0.08f, 0f, 0f));
            var lLower = CreateBone("J_Bip_L_LowerArm", lUpper, new Vector3(-0.26f, 0f, 0f));
            var lHand = CreateBone("J_Bip_L_Hand", lLower, new Vector3(-0.24f, 0f, 0f));
            CreateBone("J_Bip_L_Index1", lHand, new Vector3(-0.06f, 0f, 0.02f));
            CreateBone("J_Bip_L_Middle1", lHand, new Vector3(-0.07f, 0f, 0f));
            CreateBone("J_Bip_L_Little1", lHand, new Vector3(-0.055f, 0f, -0.02f));

            var rShoulder = CreateBone("J_Bip_R_Shoulder", upperChest, new Vector3(0.08f, 0.08f, 0f));
            var rUpper = CreateBone("J_Bip_R_UpperArm", rShoulder, new Vector3(0.08f, 0f, 0f));
            var rLower = CreateBone("J_Bip_R_LowerArm", rUpper, new Vector3(0.26f, 0f, 0f));
            var rHand = CreateBone("J_Bip_R_Hand", rLower, new Vector3(0.24f, 0f, 0f));
            CreateBone("J_Bip_R_Index1", rHand, new Vector3(0.06f, 0f, 0.02f));
            CreateBone("J_Bip_R_Middle1", rHand, new Vector3(0.07f, 0f, 0f));
            CreateBone("J_Bip_R_Little1", rHand, new Vector3(0.055f, 0f, -0.02f));

            var lUpLeg = CreateBone("J_Bip_L_UpperLeg", hips, new Vector3(-0.09f, -0.04f, 0f));
            var lLowLeg = CreateBone("J_Bip_L_LowerLeg", lUpLeg, new Vector3(0f, -0.41f, 0f));
            var lFoot = CreateBone("J_Bip_L_Foot", lLowLeg, new Vector3(0f, -0.41f, 0f));
            CreateBone("J_Bip_L_ToeBase", lFoot, new Vector3(0f, -0.06f, 0.10f));

            var rUpLeg = CreateBone("J_Bip_R_UpperLeg", hips, new Vector3(0.09f, -0.04f, 0f));
            var rLowLeg = CreateBone("J_Bip_R_LowerLeg", rUpLeg, new Vector3(0f, -0.41f, 0f));
            var rFoot = CreateBone("J_Bip_R_Foot", rLowLeg, new Vector3(0f, -0.41f, 0f));
            CreateBone("J_Bip_R_ToeBase", rFoot, new Vector3(0f, -0.06f, 0.10f));

            var backdropGo = new GameObject("StudioBackdrop");
            _created.Add(backdropGo);
            backdrop = backdropGo.AddComponent<MiyukiBackdropController>();
            var cozyRoot = new GameObject("CozyStudyDeskRoot");
            cozyRoot.transform.SetParent(backdropGo.transform, false);
            var lampLightGo = new GameObject("DeskLampLight");
            lampLightGo.transform.SetParent(cozyRoot.transform, false);
            Light lampLight = lampLightGo.AddComponent<Light>();
            lampLight.intensity = 2.4f;
            backdrop.ConfigureCozyDeskReferences(cozyRoot, lampLight, null, null, null);

            var camGo = new GameObject("StudioTestCam");
            _created.Add(camGo);
            Camera cam = camGo.AddComponent<Camera>();
            var camDir = camGo.AddComponent<MiyukiCameraDirector>();
            camDir.ConfigureReferences(cam, null);

            var ik = root.AddComponent<MiyukiIkController>();
            activity = root.AddComponent<MiyukiActivityController>();
            dance = root.AddComponent<MiyukiDanceController>();
            bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.BindContext(new MiyukiAvatarContext
            {
                AvatarId = root.name,
                IsPrimaryAvatar = true,
                AvatarRoot = root,
                IkController = ik,
                ActivityController = activity,
                DanceController = dance,
                BackdropController = backdrop,
                CameraDirector = camDir,
                MainCamera = cam
            });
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
        public void StudioBridge_All5Props_All5RoomObjects_AndAnchorNavigation_HaveFullParity()
        {
            BuildSyntheticRig(out MiyukiUnityBridge bridge, out MiyukiActivityController activity, out MiyukiDanceController dance, out MiyukiBackdropController backdrop);

            // 1. All 5 handable props reach, attach (< 2cm drift), use, release + unit normals
            InteractivePropKind[] props =
            {
                InteractivePropKind.TeaCup,
                InteractivePropKind.Snack,
                InteractivePropKind.Plushie,
                InteractivePropKind.Notebook,
                InteractivePropKind.Umbrella
            };
            foreach (InteractivePropKind kind in props)
            {
                Mesh mesh = bridge.InteractivePropController.GetProceduralPropMesh(kind);
                Assert.That(mesh, Is.Not.Null);
                for (int i = 0; i < mesh.normals.Length; i++)
                {
                    Assert.That(mesh.normals[i].magnitude, Is.InRange(0.98f, 1.02f));
                }

                Assert.That(bridge.BeginPropHandOff(kind), Is.True);
                for (int s = 0; s < 30; s++)
                {
                    bridge.RestoreRestPosesPublic();
                    bridge.StepInteractivePlayForPreview(0.03f);
                }
                Assert.That(bridge.IsHoldingInteractiveProp, Is.True);
                Assert.That(bridge.MeasureInteractivePropGripDriftMeters(), Is.LessThan(0.02f));
                bridge.ReleaseInteractiveProp(immediate: true);
                Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
            }

            // 2. All 5 clickable room objects fire callbacks & light/curtain/radio state
            int radioToggles = 0;
            int foleyCalls = 0;
            bridge.OnRadioRoomObjectToggled += () => radioToggles++;
            bridge.OnInteractiveFoleyRequested += (_, _) => foleyCalls++;

            bridge.RefreshClickableRoomObjects();
            Assert.That(bridge.ClickableRoomObjectController.RegisteredInteractableCount, Is.EqualTo(5));

            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
            Assert.That(backdrop.DeskLampLight.enabled, Is.False);
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
            Assert.That(backdrop.DeskLampLight.enabled, Is.True);

            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Sheer));
            Assert.That(bridge.ClickableRoomObjectController.CurrentAmbientScale, Is.LessThan(0.95f));
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Closed));
            Assert.That(bridge.ClickableRoomObjectController.CurrentAmbientScale, Is.LessThan(0.75f));
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Open));
            Assert.That(bridge.ClickableRoomObjectController.CurrentAmbientScale, Is.EqualTo(1.0f).Within(1e-3f));

            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.Radio), Is.True);
            Assert.That(radioToggles, Is.EqualTo(1));
            Assert.That(bridge.ClickableRoomObjectController.IsRadioPulsing, Is.True);

            bridge.SetSeatedMode(true);
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.BalconyRail), Is.True);
            Assert.That(bridge.RoomNavigationController.TargetAnchor, Is.EqualTo(RoomAnchorKind.Window));
            Assert.That(bridge.IsSeatedMode, Is.False, "Studio BalconyRail click from seated Desk must stand up immediately.");
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.Chair), Is.True);
            Assert.That(bridge.RoomNavigationController.TargetAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            Assert.That(foleyCalls, Is.GreaterThanOrEqualTo(8));

            // 3. Smooth anchor walk + floor clearance + Overlay & ASMR/Dance priority guards
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.True);
            for (int s = 0; s < 160 && bridge.IsWalkingBetweenAnchors; s++)
            {
                bridge.RestoreRestPosesPublic();
                bridge.StepInteractivePlayForPreview(0.03f);
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(0.002f));
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Window));

            bridge.PickUpInteractiveProp(InteractivePropKind.Snack, new Vector3(0.4f, 1.2f, 0.9f));
            bridge.SetDesktopOverlayMode(true);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None), "Overlay must release dragged prop.");
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Sofa), Is.False);
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            bridge.SetDesktopOverlayMode(false);

            bridge.BeginPropHandOff(InteractivePropKind.Plushie);
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));

            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.BeginPropHandOff(InteractivePropKind.Umbrella);
            dance.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
            dance.ExitDanceMode();
        }
    }
}
