using System.Collections;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public sealed class StudioBondAndRoutinePlayModeTests
    {
        [UnityTest]
        public IEnumerator StudioBridge_LiveVrmMoodRoutineBiasBondVisualsHeartBowAndAsmrGuard_WorkInPlayMode()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            yield return new WaitForSeconds(0.20f);

            // 1. Morning bright posture bias vs Late-Night drowsy bias on live VRM
            bridge.SetCompanionMoodAndRoutineBias(CompanionMoodKind.Joyful, 0.90f, CircadianRoutineSlot.Morning);
            yield return null;
            Assert.That(bridge.CurrentPostureEnergyMultiplier, Is.InRange(1.05f, 1.15f));
            Assert.That(bridge.CurrentMoodSoftCatSmileBias, Is.GreaterThan(0.15f));

            bridge.SetCompanionMoodAndRoutineBias(CompanionMoodKind.Sleepy, 0.25f, CircadianRoutineSlot.LateNightSleepy);
            yield return null;
            Assert.That(bridge.CurrentPostureEnergyMultiplier, Is.InRange(0.75f, 0.85f));
            Assert.That(bridge.CurrentBlinkCadenceMultiplier, Is.GreaterThan(1.30f));

            // 2. Additive Bond reward visuals (Lv.2 Starlight Lantern on held prop, Lv.6 Velvet Ribbon, Lv.8 Crown Aura)
            bridge.SetBondRewardVisuals(starlightLanternVariant: true, velvetRibbonAccent: true, crownAura: true);
            Assert.That(bridge.BeginPropHandOff(InteractivePropKind.TeaCup), Is.True);
            float deadline = Time.realtimeSinceStartup + 1.8f;
            while (!bridge.IsHoldingInteractiveProp && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(bridge.IsHoldingInteractiveProp, Is.True);
            Assert.That(bridge.IsStarlightLanternVariantEnabled, Is.True);
            Assert.That(bridge.IsBondVelvetRibbonAccentEnabled, Is.True);
            Assert.That(bridge.IsBondCrownAuraEnabled, Is.True);
            Assert.That(bridge.WardrobeController.BondVelvetRibbonAccentObject, Is.Not.Null);
            Assert.That(bridge.WardrobeController.BondVelvetRibbonAccentObject.activeSelf, Is.True);
            Assert.That(bridge.WardrobeController.BondCrownAuraParticles, Is.Not.Null);
            Animator avatarAnim = bridge.AvatarRoot != null ? bridge.AvatarRoot.GetComponentInChildren<Animator>(true) : null;
            Transform headBone = avatarAnim != null && avatarAnim.isHuman ? avatarAnim.GetBoneTransform(HumanBodyBones.Head) : null;
            if (headBone != null)
            {
                Assert.That(bridge.WardrobeController.BondCrownAuraParticles.transform.parent, Is.EqualTo(headBone),
                    "Lv.8 Crown Aura must be parented to the Head bone so it tracks seated/standing/bowing heights accurately.");
            }
            bridge.ReleaseInteractiveProp(immediate: true);

            // 3. Heart-Bow celebratory gesture works in SeatedIdle
            Assert.That(bridge.TriggerHeartBowGesture(2.0f), Is.True);
            yield return new WaitForSeconds(0.25f);

            // 4. Option 1 Visible-Hands ASMR invariance: HoloKeyboard hidden, HeartBow blocked, ribbon & crown aura paused
            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            yield return new WaitForSeconds(0.20f);
            Assert.That(bridge.IsAsmrHeadRestActive, Is.True);
            GameObject holoKb = FindDescendantGo(bridge.BackdropController != null ? bridge.BackdropController.transform : null, "HoloKeyboard");
            Assert.That(holoKb == null || !holoKb.activeInHierarchy, Is.True);
            Assert.That(bridge.WardrobeController.BondVelvetRibbonAccentObject.activeSelf, Is.False,
                "Lv.6 Velvet Ribbon must hide during Option 1 Visible-Hands ASMR to avoid clipping resting arms.");
            Assert.That(bridge.WardrobeController.BondCrownAuraParticles.isPlaying, Is.False,
                "Lv.8 Crown Aura particles must stop during Option 1 Visible-Hands ASMR.");
            Assert.That(bridge.TriggerHeartBowGesture(2.0f), Is.False);

            // Restore clean baseline
            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetBondRewardVisuals(false, false, false);
        }

        private static GameObject FindDescendantGo(Transform root, string targetName)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].name, targetName, System.StringComparison.OrdinalIgnoreCase))
                {
                    return all[i].gameObject;
                }
            }
            return null;
        }
    }
}
