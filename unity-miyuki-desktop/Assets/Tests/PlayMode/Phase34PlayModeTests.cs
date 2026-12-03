using System.Collections;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase34PlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        [UnityTest]
        public IEnumerator EnvironmentDirector_CrossFadesSmoothly_BetweenMorningAndSunset()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.SetDesktopOverlayMode(false);
            bridge.SetBackdropPreset("Cozy Study Desk");
            yield return null;

            var env = bridge.EnvironmentDirector ?? Object.FindAnyObjectByType<MiyukiEnvironmentDirector>(FindObjectsInactive.Include);
            Assert.That(env, Is.Not.Null);

            env.SetWorkPeriod(WorkPeriod.Morning, immediate: true);
            Color morningSky = env.CurrentEvaluatedState.skyHorizonColor;

            env.SetWorkPeriod(WorkPeriod.Sunset, immediate: false);
            for (int i = 0; i < 6; i++)
            {
                env.StepTransition(0.1f);
            }
            Color midSky = env.CurrentEvaluatedState.skyHorizonColor;
            Color sunsetTarget = MiyukiEnvironmentDirector.GetPaletteForPeriod(WorkPeriod.Sunset).skyHorizonColor;

            Assert.That(Vector4.Distance((Vector4)midSky, (Vector4)morningSky), Is.GreaterThan(0.05f));
            Assert.That(Vector4.Distance((Vector4)midSky, (Vector4)sunsetTarget), Is.GreaterThan(0.05f));

            for (int i = 0; i < 10; i++)
            {
                env.StepTransition(0.1f);
            }
            Assert.That(Vector4.Distance((Vector4)env.CurrentEvaluatedState.skyHorizonColor, (Vector4)sunsetTarget), Is.LessThan(0.02f));
        }

        [UnityTest]
        public IEnumerator CameraDirector_AndActivityController_RespondToPomodoroEventsAndTeacupGrip()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var camDir = Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var activity = Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.SetDesktopOverlayMode(false);
            bridge.SetBackdropPreset("Cozy Study Desk");
            yield return null;

            var bus = new CompanionEventBus();
            activity.BindEventBus(bus);

            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.FocusWork, 1500f, 0, false));
            yield return null;
            Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.WorkingFocus));
            Assert.That(bridge.CurrentGesture, Is.EqualTo("Seated_Typing_CAD"));

            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.ShortBreak, 300f, 1, false));
            yield return null;
            Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.BreakStretch));
            Assert.That(bridge.CurrentGesture, Is.EqualTo("Seated_Overhead_Stretch_Yawn"));

            // Camera smooth interpolation from FrontSeated (28°) toward DeskHeadRestAsmr (26°)
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            camDir.SetView(CameraViewAngle.DeskHeadRestAsmr, "face", immediate: false);
            for (int i = 0; i < 18; i++)
            {
                camDir.Step(0.05f);
            }
            Assert.That(Camera.main.fieldOfView, Is.EqualTo(26f).Within(0.25f));
            Assert.That(camDir.IsBackgroundBokehEnabled, Is.True);

            // StandUp_Wave_And_Sit must smoothly release Sit_Chair_Drape toward 0 while standing
            activity.SetActivity(MiyukiActivityState.GreetingWave, syncCamera: false);
            for (int i = 0; i < 25; i++)
            {
                activity.StepActivityEffects(0.1f);
            }
            yield return null;
            SkinnedMeshRenderer uniformSmr = null;
            foreach (var smr in bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Uniform", System.StringComparison.OrdinalIgnoreCase) >= 0) { uniformSmr = smr; break; }
            }
            Assert.That(uniformSmr, Is.Not.Null);
            int drapeIdx = uniformSmr.sharedMesh.GetBlendShapeIndex("Sit_Chair_Drape");
            Assert.That(drapeIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(uniformSmr.GetBlendShapeWeight(drapeIdx), Is.LessThan(15f), "Sit_Chair_Drape must relax toward 0 when standing in StandUp_Wave_And_Sit");

            // AsmrHeadRest must drive micro-blinks over its 3.4s cycle
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            SkinnedMeshRenderer faceSmr = null;
            foreach (var smr in bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Face", System.StringComparison.OrdinalIgnoreCase) >= 0) { faceSmr = smr; break; }
            }
            Assert.That(faceSmr, Is.Not.Null);
            int blinkIdx = faceSmr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_EYE_Close");
            Assert.That(blinkIdx, Is.GreaterThanOrEqualTo(0));
            float peakBlink = 0f;
            for (int i = 0; i < 40; i++)
            {
                activity.StepActivityEffects(0.1f);
                yield return null;
                peakBlink = Mathf.Max(peakBlink, faceSmr.GetBlendShapeWeight(blinkIdx));
            }
            Assert.That(peakBlink, Is.GreaterThan(20f), "AsmrHeadRest must emit periodic micro-blinks");

            // Verify live PlayMode playback + speaking keeps Option 1 hands grounded and HoloKeyboard hidden until exit
            GameObject holoKbd = FindDescendant(bridge.transform.parent != null ? bridge.transform.parent.gameObject : GameObject.Find("MiyukiStudioBackdrop"), "HoloKeyboard");
            if (holoKbd == null)
            {
                var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
                if (backdrop != null) holoKbd = FindDescendant(backdrop.gameObject, "HoloKeyboard");
            }
            Assert.That(holoKbd, Is.Not.Null);
            Assert.That(holoKbd.activeSelf, Is.False, "HoloKeyboard must hide in PlayMode AsmrHeadRest");

            bridge.SetSpeaking(true);
            yield return new WaitForSeconds(0.65f);
            var anim = bridge.AvatarRoot.GetComponentInChildren<Animator>(true);
            Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rIdx3 = anim.GetBoneTransform(HumanBodyBones.RightIndexDistal);
            Transform lIdx3 = anim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
            Assert.That(rHand.position.y, Is.InRange(0.73f, 0.77f));
            Assert.That(rIdx3.position.y, Is.InRange(0.714f, 0.748f));
            Assert.That(lHand.position.y, Is.InRange(0.76f, 0.81f));
            Assert.That(lIdx3.position.x, Is.GreaterThan(lHand.position.x + 0.06f));
            bridge.SetSpeaking(false);

            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            yield return null;
            Assert.That(holoKbd.activeSelf, Is.True, "HoloKeyboard must restore when exiting AsmrHeadRest");
        }

        private static GameObject FindDescendant(GameObject root, string targetName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, targetName, System.StringComparison.OrdinalIgnoreCase)) return root;
            Transform tf = root.transform;
            for (int i = 0; i < tf.childCount; i++)
            {
                GameObject hit = FindDescendant(tf.GetChild(i).gameObject, targetName);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
