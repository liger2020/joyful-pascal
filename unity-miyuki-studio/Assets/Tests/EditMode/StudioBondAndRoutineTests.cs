using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioBondAndRoutineTests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        private GameObject BuildSyntheticStudioBridge(out MiyukiUnityBridge bridge, out MiyukiActivityController activity, out MiyukiWardrobeController wardrobe)
        {
            var root = new GameObject("StudioBondTestRoot");
            _created.Add(root);

            var hips = new GameObject("J_Bip_C_Hips").transform;
            hips.SetParent(root.transform, false);
            hips.localPosition = new Vector3(0f, 0.94f, 0f);
            var spine = new GameObject("J_Bip_C_Spine").transform;
            spine.SetParent(hips, false);
            var chest = new GameObject("J_Bip_C_Chest").transform;
            chest.SetParent(spine, false);
            var head = new GameObject("J_Bip_C_Head").transform;
            head.SetParent(chest, false);

            var ik = root.AddComponent<MiyukiIkController>();
            activity = root.AddComponent<MiyukiActivityController>();
            wardrobe = root.AddComponent<MiyukiWardrobeController>();
            var dance = root.AddComponent<MiyukiDanceController>();
            bridge = root.AddComponent<MiyukiUnityBridge>();
            bridge.BindContext(new MiyukiAvatarContext
            {
                AvatarId = root.name,
                IsPrimaryAvatar = true,
                AvatarRoot = root,
                BridgeBehaviour = bridge,
                IkController = ik,
                ActivityController = activity,
                WardrobeController = wardrobe,
                DanceController = dance
            });
            return root;
        }

        [Test]
        public void CircadianSchedule_AllSlotsProsodyBoundsAndVisualBiases_StayWithinSafeLimits()
        {
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 8, 0, 0)), Is.EqualTo(CircadianRoutineSlot.Morning));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 14, 0, 0)), Is.EqualTo(CircadianRoutineSlot.DaytimeFocus));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 20, 0, 0)), Is.EqualTo(CircadianRoutineSlot.EveningChill));
            Assert.That(CircadianRoutineSchedule.ResolveSlot(new DateTime(2026, 12, 22, 23, 0, 0)), Is.EqualTo(CircadianRoutineSlot.LateNightSleepy));

            foreach (CompanionMoodKind mood in Enum.GetValues(typeof(CompanionMoodKind)))
            {
                foreach (CircadianRoutineSlot slot in Enum.GetValues(typeof(CircadianRoutineSlot)))
                {
                    CompanionVisualBias bias = CircadianRoutineSchedule.ComputeVisualBias(mood, 0.5f, slot);
                    Assert.That(bias.PostureEnergyMultiplier, Is.InRange(0.75f, 1.15f));
                    Assert.That(bias.BlinkCadenceMultiplier, Is.InRange(0.85f, 1.65f));
                    Assert.That(bias.SleepyHalfLidBias, Is.InRange(0f, 1f));
                    Assert.That(bias.SoftCatSmileBias, Is.InRange(0f, 1f));
                    Assert.That(bias.CheekBlushBias, Is.InRange(0f, 1f));
                }

                CompanionVoiceProsodyModifiers prosody = CircadianRoutineSchedule.ComputeVoiceProsodyModifiers(mood, 0.2f);
                Assert.That(prosody.RateMultiplier, Is.InRange(0.90f, 1.08f));
                Assert.That(prosody.PitchMultiplier, Is.InRange(0.95f, 1.06f));
            }
        }

        [Test]
        public void StudioBridge_RoutesMoodBiasRewardVisualsHeartBowAndAsmrGuardCleanly()
        {
            BuildSyntheticStudioBridge(out MiyukiUnityBridge bridge, out MiyukiActivityController activity, out MiyukiWardrobeController wardrobe);

            // Morning bright posture bias vs Late-Night sleepy drowsy bias
            bridge.SetCompanionMoodAndRoutineBias(CompanionMoodKind.Joyful, 0.92f, CircadianRoutineSlot.Morning);
            Assert.That(bridge.CurrentPostureEnergyMultiplier, Is.GreaterThan(1.05f));
            Assert.That(bridge.CurrentPostureEnergyMultiplier, Is.LessThanOrEqualTo(1.15f));
            Assert.That(bridge.CurrentMoodSoftCatSmileBias, Is.GreaterThan(0.15f));

            bridge.SetCompanionMoodAndRoutineBias(CompanionMoodKind.Sleepy, 0.25f, CircadianRoutineSlot.LateNightSleepy);
            Assert.That(bridge.CurrentPostureEnergyMultiplier, Is.InRange(0.75f, 0.85f));
            Assert.That(bridge.CurrentBlinkCadenceMultiplier, Is.GreaterThan(1.30f));
            Assert.That(bridge.CurrentMoodSleepyHalfLidBias, Is.GreaterThan(0.20f));

            // Additive Bond reward visuals (Starlight Lantern, Velvet Ribbon, Crown Aura)
            bridge.SetBondRewardVisuals(starlightLanternVariant: true, velvetRibbonAccent: true, crownAura: true);
            Assert.That(bridge.IsStarlightLanternVariantEnabled, Is.True);
            Assert.That(bridge.IsBondVelvetRibbonAccentEnabled, Is.True);
            Assert.That(bridge.IsBondCrownAuraEnabled, Is.True);

            // Non-locking guarantee: all 4 outfits stay toggleable regardless of reward visual toggles
            bridge.SetBondRewardVisuals(false, false, false);
            foreach (MiyukiOutfitId outfit in Enum.GetValues(typeof(MiyukiOutfitId)))
            {
                wardrobe.SetOutfit(outfit, playShimmerFx: false);
                Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(outfit));
            }

            // HeartBow gesture works normally, and is cleanly blocked during Option 1 Visible-Hands ASMR
            bridge.SetBondRewardVisuals(starlightLanternVariant: true, velvetRibbonAccent: true, crownAura: true);
            Assert.That(wardrobe.BondVelvetRibbonAccentObject, Is.Not.Null);
            Assert.That(wardrobe.BondVelvetRibbonAccentObject.activeSelf, Is.True);
            Assert.That(bridge.TriggerHeartBowGesture(2.4f), Is.True);
            activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            Assert.That(wardrobe.BondVelvetRibbonAccentObject.activeSelf, Is.False,
                "Lv.6 Velvet Ribbon must hide during Option 1 Visible-Hands ASMR.");
            Assert.That(bridge.TriggerHeartBowGesture(2.4f), Is.False);
            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
        }

        [Test]
        public void FacialExpressionController_MoodSleepyHalfLidBias_NotClobberedDuringHeadpat()
        {
            var meshGo = new GameObject("SleepyHeadpatTestMesh");
            _created.Add(meshGo);
            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            var mesh = new Mesh();
            _created.Add(mesh);
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.AddBlendShapeFrame("sleepyHalfLid", 100f, new[] { Vector3.zero, Vector3.zero, Vector3.zero }, null, null);
            smr.sharedMesh = mesh;

            var expr = new MiyukiFacialExpressionController();
            expr.SetMoodMicroExpressionBias(sleepyHalfLidBias: 0.36f, softCatSmileBias: 0f, cheekBlushBias: 0f, blinkCadenceMultiplier: 1.48f);
            expr.StepMicroAndDrapeExpressions(
                isSeatedMode: true,
                headpatDynamicsWeight: 0.20f, // 0.20 * 0.48 = 0.096 < 0.36
                vrmInstance: null,
                characterMesh: smr,
                characterMeshes: new[] { smr });

            Assert.That(smr.GetBlendShapeWeight(0), Is.EqualTo(36f).Within(0.5f),
                "Higher mood sleepyHalfLid bias (0.36) must NOT be clobbered down to headpat weight (0.096).");
        }
    }
}
