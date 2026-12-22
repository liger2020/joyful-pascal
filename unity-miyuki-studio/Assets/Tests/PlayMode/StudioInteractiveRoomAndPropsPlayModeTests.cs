using System.Collections;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public sealed class StudioInteractiveRoomAndPropsPlayModeTests
    {
        [UnityTest]
        public IEnumerator StudioBridge_LiveVrmPropsClickableRoomAnchorWalkAndAsmrGuard_WorkInPlayMode()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.RefreshClickableRoomObjects();
            yield return new WaitForSeconds(0.25f);

            // 1. Live Plushie hug & Umbrella open (< 2cm grip drift)
            Assert.That(bridge.BeginPropHandOff(InteractivePropKind.Plushie), Is.True);
            float deadline = Time.realtimeSinceStartup + 1.8f;
            while (!bridge.IsHoldingInteractiveProp && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(bridge.IsHoldingInteractiveProp, Is.True);
            Assert.That(bridge.MeasureInteractivePropGripDriftMeters(), Is.LessThan(0.02f));

            Assert.That(bridge.BeginPropHandOff(InteractivePropKind.Umbrella), Is.True);
            deadline = Time.realtimeSinceStartup + 1.8f;
            while ((!bridge.IsHoldingInteractiveProp || bridge.InteractivePropController.UmbrellaOpenProgress01 < 0.85f) &&
                   Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(bridge.IsHoldingInteractiveProp, Is.True);
            Assert.That(bridge.InteractivePropController.UmbrellaOpenProgress01, Is.GreaterThan(0.82f));
            Assert.That(bridge.MeasureInteractivePropGripDriftMeters(), Is.LessThan(0.02f));
            bridge.ReleaseInteractiveProp(immediate: true);

            // 2. Clickable room objects (DeskLamp, WindowCurtains, Radio)
            int radioToggles = 0;
            bridge.OnRadioRoomObjectToggled += () => radioToggles++;
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.IsDeskLampOn, Is.False);
            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.DeskLamp), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.IsDeskLampOn, Is.True);

            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.WindowCurtains), Is.True);
            Assert.That(bridge.ClickableRoomObjectController.CurtainState, Is.EqualTo(WindowCurtainState.Sheer));

            Assert.That(bridge.InteractWithRoomObject(ClickableRoomObjectKind.Radio), Is.True);
            Assert.That(radioToggles, Is.EqualTo(1));
            Assert.That(bridge.ClickableRoomObjectController.IsRadioPulsing, Is.True);

            // 3. Live Desk -> Window -> CloseUp walk verifying floor clearance & contact shadow
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window), Is.True);
            float walkDeadline = Time.realtimeSinceStartup + 8.0f;
            while (bridge.IsWalkingBetweenAnchors && Time.realtimeSinceStartup < walkDeadline)
            {
                yield return null;
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY));
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Window));
            Assert.That(bridge.ContactShadow != null && bridge.ContactShadow.AreShadowsVisible, Is.True);

            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.CloseUp), Is.True);
            walkDeadline = Time.realtimeSinceStartup + 6.0f;
            while (bridge.IsWalkingBetweenAnchors && Time.realtimeSinceStartup < walkDeadline)
            {
                yield return null;
                Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY));
            }
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.CloseUp));

            // 4. Overlay & ASMR priority guards
            bridge.SetDesktopOverlayMode(true);
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Sofa), Is.False);
            Assert.That(bridge.CurrentRoomAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            bridge.SetDesktopOverlayMode(false);

            bridge.BeginPropHandOff(InteractivePropKind.TeaCup);
            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            yield return null;
            Assert.That(bridge.ActiveInteractiveProp, Is.EqualTo(InteractivePropKind.None));
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
        }
    }
}
