using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Studio.Tests.EditMode
{
    /// <summary>
    /// Shared-core &amp; Studio parity verification for Round 2 (#18 / C7 — Live Webcam Choreography Coach):
    /// Verifies ChoreographyCoachEvaluator pose scoring, MiyukiRhythmCheerController external coach feedback,
    /// MiyukiDanceController reference pose sampling, and all 11 protected Studio URP Baseline* constants.
    /// </summary>
    public class StudioChoreographyCoachTests
    {
        [Test]
        public void SharedCoreEvaluator_AndRhythmExternalFeedback_WorkCleanlyInStudio()
        {
            var refPose = new Dictionary<HumanBodyBones, Quaternion>(12);
            ChoreographyCoachEvaluator.SampleBuiltInBeatReferencePose(MiyukiDanceController.CrystalIdolStepId, 2, refPose);
            Assert.That(refPose.Count, Is.EqualTo(9));

            ChoreographyPoseScoreResult perfect = ChoreographyCoachEvaluator.EvaluateUpperBodyPose(refPose, refPose);
            Assert.That(perfect.Judgment, Is.EqualTo(ChoreographyCoachJudgment.Perfect));
            Assert.That(perfect.Similarity01, Is.GreaterThan(0.99f));

            using (var cheer = new MiyukiRhythmCheerController())
            {
                Assert.That(cheer.HasActiveFeedback, Is.False);
                cheer.TriggerExternalCoachFeedback(RhythmHitJudgment.Perfect, currentCombo: 10);
                Assert.That(cheer.HasActiveFeedback, Is.True);
                Assert.That(cheer.TotalVfxBurstsTriggered, Is.EqualTo(1));
                Assert.That(cheer.TotalWinksTriggered, Is.EqualTo(1));
            }
        }

        [Test]
        public void StudioUrpSetup_All11BaselineConstants_RemainIntactAfterC7()
        {
            string urpPath = Path.Combine(Application.dataPath, "Scripts", "MiyukiUrpSetup.cs");
            Assert.That(File.Exists(urpPath), Is.True);
            string text = File.ReadAllText(urpPath);
            var expected = new[]
            {
                "BaselineTonemappingMode", "BaselineBloomThreshold", "BaselineBloomIntensity",
                "BaselineBloomScatter", "BaselineVignetteIntensity", "BaselineDofMode",
                "BaselineDofGaussianStart", "BaselineDofGaussianEnd", "BaselineKeyIntensity",
                "BaselineFillIntensity", "BaselineRimIntensity"
            };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(
                    Regex.IsMatch(text, $@"\bconst\b.*\b{Regex.Escape(expected[i])}\b"),
                    Is.True,
                    $"Protected Studio URP constant missing: {expected[i]}");
            }
        }
    }
}
