using System.Collections;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public sealed class StudioTactilePlayPlayModeTests
    {
        [UnityTest]
        public IEnumerator StudioBridge_LiveVrmTactileTouchHandIkFireflyToyAndAsmrAutoClear_WorkInPlayMode()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            yield return new WaitForSeconds(0.25f);

            Transform head = bridge.HeadBone;
            Transform rightShoulder = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightUpperArm);
            Transform rightHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Assert.That(head, Is.Not.Null);
            Assert.That(rightShoulder, Is.Not.Null);
            Assert.That(rightHand, Is.Not.Null);

            // 1. Live cheek poke blush + shy lean-away
            Quaternion headFrame = bridge.AvatarContext?.PoseCompositor != null &&
                                   bridge.AvatarContext.PoseCompositor.TryGetRestPose(head, out MiyukiBoneRestPose headRest)
                ? Quaternion.Normalize(head.rotation * Quaternion.Inverse(headRest.initWorldRotation))
                : bridge.AvatarRoot.transform.rotation;
            Vector3 cheekPos = head.position + headFrame * new Vector3(-0.045f, 0.012f, 0.105f);
            Assert.That(bridge.ClassifyTouchZone(cheekPos, "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekLeft));
            Assert.That(bridge.ClassifyTouchZone(head.position + headFrame * new Vector3(0.045f, 0.012f, 0.105f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.CheekRight));
            Assert.That(bridge.ClassifyTouchZone(head.position + headFrame * new Vector3(0f, 0.026f, 0.110f), "HeadHitCollider"), Is.EqualTo(TouchZoneKind.NoseBoop));
            bridge.TriggerTouchZone(TouchZoneKind.CheekLeft, cheekPos);
            yield return new WaitForSeconds(0.25f);
            Assert.That(bridge.TactilePlayController.ActiveCheekBlushWeight, Is.GreaterThan(0.60f));

            // 2. Live 2-bone IK hand high-five < 2.5 cm error
            Vector3 highFiveTarget = rightShoulder.position + bridge.AvatarRoot.transform.TransformVector(new Vector3(0.08f, 0.06f, 0.34f));
            bridge.SetHandReachTarget(highFiveTarget, active: true, holdHand: false, preferredHand: TouchZoneKind.HandRight);
            yield return new WaitForSeconds(0.38f);
            Assert.That(bridge.TactilePlayController.LastHandReachErrorMeters, Is.LessThan(0.025f));
            bridge.SetHandReachTarget(Vector3.zero, active: false);
            yield return new WaitForSeconds(0.20f);

            // 3. Live Firefly cursor toy track & catch + auto-clear on AsmrHeadRest & DanceMode
            int catches = 0;
            bridge.OnCursorToyCaught += (_, _, count) => catches = count;
            bridge.SetActiveCursorToy(CursorToyKind.GlowingFirefly);
            Vector3 toyTarget = rightShoulder.position + bridge.AvatarRoot.transform.TransformVector(new Vector3(0.02f, 0.08f, 0.33f));
            float deadline = Time.realtimeSinceStartup + 1.5f;
            while (catches == 0 && Time.realtimeSinceStartup < deadline)
            {
                bridge.UpdateCursorToyWorldPosition(toyTarget);
                yield return null;
            }
            Assert.That(bridge.IkController.ikActive, Is.True);
            Assert.That(catches, Is.GreaterThanOrEqualTo(1));

            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            yield return null;
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
            Assert.That(bridge.CursorToyController.IsToyVisualVisible, Is.False);

            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetActiveCursorToy(CursorToyKind.PaperPlane);
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.PaperPlane));

            bridge.DanceController.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            yield return null;
            Assert.That(bridge.ActiveCursorToy, Is.EqualTo(CursorToyKind.None));
            bridge.DanceController.ExitDanceMode();
        }
    }
}
