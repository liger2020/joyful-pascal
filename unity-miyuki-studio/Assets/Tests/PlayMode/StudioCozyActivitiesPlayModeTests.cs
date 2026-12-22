using System.Collections;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public sealed class StudioCozyActivitiesPlayModeTests
    {
        [UnityTest]
        public IEnumerator StudioBridge_LiveVrmRhythmCheerFootSafeFlourish_RpsHandPosesAndAsmrGuard_WorkInPlayMode()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);

            // 1. Live Rhythm Cheer on Crystal Holo Stage: high combo triggers wink, flourish, sparkle burst,
            //    and NEVER breaks foot grounding!
            bridge.DanceController.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CrystalHoloStage, autoPlayMusic: false);
            yield return new WaitForSeconds(0.20f);

            Transform leftFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rightFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Assert.That(leftFoot, Is.Not.Null);
            Assert.That(rightFoot, Is.Not.Null);

            bridge.StartRhythmCheerSession(60f);
            for (int b = 1; b <= 12; b++)
            {
                bridge.EvaluateRhythmCheerTap(beatFloatOverride: b + 0.01f, bpmOverride: bridge.DanceController.EffectiveBpm);
            }
            yield return new WaitForSeconds(0.15f);

            Assert.That(bridge.IsRhythmCheerActive, Is.True);
            Assert.That(bridge.RhythmCheerController.CurrentCombo, Is.EqualTo(12));
            Assert.That(bridge.RhythmCheerController.ActiveComboTier, Is.EqualTo(2));
            Assert.That(bridge.RhythmCheerController.TotalVfxBurstsTriggered, Is.GreaterThanOrEqualTo(2));
            Assert.That(bridge.RhythmCheerController.TotalWinksTriggered, Is.GreaterThanOrEqualTo(2));
            Assert.That(bridge.RhythmCheerController.TotalFlourishesTriggered, Is.GreaterThanOrEqualTo(1));

            // Foot grounding stays safely near stage floor (never lifted into mid-air by upper-body cheer flourish)
            float minFootY = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            Assert.That(minFootY, Is.LessThan(0.35f), $"Upper-body cheer flourish must never break dance foot grounding (minFootY={minFootY:F3}).");

            RhythmCheerSessionSummary summary = bridge.StopRhythmCheerSession(emitSummary: true);
            Assert.That(summary.BondXpAwarded, Is.GreaterThan(0));
            bridge.DanceController.ExitDanceMode();
            yield return new WaitForSeconds(0.20f);

            // 2. Live VRM non-dance (Singing clock) Rhythm Cheer wink overlay works cleanly without wiping visemes
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            yield return new WaitForSeconds(0.20f);

            float simSongBeat = 1.0f;
            bridge.BindExternalRhythmClockProvider(() => (true, simSongBeat, 120f));
            bridge.StartRhythmCheerSession(45f, 120f);
            for (int b = 1; b <= 5; b++)
            {
                simSongBeat = b + 0.01f;
                bridge.EvaluateRhythmCheerTap();
            }
            yield return new WaitForSeconds(0.12f);
            Assert.That(bridge.RhythmCheerController.CurrentCombo, Is.EqualTo(5));
            Assert.That(bridge.RhythmCheerController.CurrentWinkWeight, Is.GreaterThan(0.10f));
            Assert.That(bridge.AvatarContext.ExpressionController.CurrentBlinkLeftExtra, Is.GreaterThan(0.10f),
                "Singing/non-dance Rhythm Cheer 5x combo must drive Miyuki's joyful wink on ExpressionController.");
            bridge.StopRhythmCheerSession(emitSummary: false);
            bridge.BindExternalRhythmClockProvider(null);
            yield return null;
            Assert.That(bridge.AvatarContext.ExpressionController.CurrentBlinkLeftExtra, Is.LessThan(0.05f),
                "Stopping Rhythm Cheer must clear blinkLeft wink cleanly.");

            // 3. Live VRM RPS 30-finger poses (Rock, Paper, Scissors) face camera cleanly

            Vector3 charFwd = bridge.AvatarRoot != null ? bridge.AvatarRoot.transform.forward : Vector3.forward;
            foreach (MiyukiHandSignKind sign in new[] { MiyukiHandSignKind.Rock, MiyukiHandSignKind.Paper, MiyukiHandSignKind.Scissors })
            {
                bridge.SetPresentedHandSign(sign, useLeftHand: false, holdSeconds: 3f, immediate: true);
                yield return new WaitForSeconds(0.12f);
                Assert.That(bridge.IsPresentingHandSign, Is.True);
                Assert.That(bridge.ActivePresentedHandSign, Is.EqualTo(sign));
                float palmDot = Vector3.Dot(bridge.HandPoseController.LastPresentedPalmForwardWorld, charFwd);
                Assert.That(palmDot, Is.GreaterThan(0.50f), $"Studio live VRM {sign} palm must face camera cleanly (dot={palmDot:F2}).");
            }

            // 3. Option 1 Visible-Hands ASMR blocks & clears presented RPS hand immediately
            bridge.ActivityController.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
            bridge.SetActivity("AsmrHeadRest", syncCamera: false);
            yield return new WaitForSeconds(0.15f);
            Assert.That(bridge.IsAsmrHeadRestActive, Is.True);
            Assert.That(bridge.IsPresentingHandSign, Is.False);
            Assert.That(bridge.IsRhythmCheerActive, Is.False);

            bridge.ActivityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetActivity("SeatedIdle", syncCamera: false);
        }
    }
}
