using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioU7MotionMatchingParityTests
    {
        [Test]
        public void StudioCore_U7CpuMotionMatching_Preserves11BaselineConstants_AndMatchesContactIk()
        {
            // All 11 Studio URP Baseline* constants untouched
            Assert.That(MiyukiUrpSetup.BaselineTonemappingMode, Is.EqualTo(TonemappingMode.Neutral));
            Assert.That(MiyukiUrpSetup.BaselineBloomThreshold, Is.EqualTo(0.88f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineBloomIntensity, Is.EqualTo(0.65f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineBloomScatter, Is.EqualTo(0.65f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineVignetteIntensity, Is.EqualTo(0.24f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineDofMode, Is.EqualTo(DepthOfFieldMode.Gaussian));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianStart, Is.EqualTo(1.8f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianEnd, Is.EqualTo(4.5f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineKeyIntensity, Is.EqualTo(1.45f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineFillIntensity, Is.EqualTo(0.75f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineRimIntensity, Is.EqualTo(0.85f).Within(1e-5f));

            // Shared Core CPU Motion Matching runs cleanly in Studio with <6 MB CPU RAM (0 MB GPU VRAM)
            var matcher = new CpuMotionMatcher();
            Assert.That(matcher.Database.FrameCount, Is.GreaterThanOrEqualTo(250));
            Assert.That(matcher.Database.EstimatedCpuBytes, Is.LessThan(6 * 1024 * 1024));
            Assert.That(matcher.Step(1f / 30f, new Vector2(0f, 0.88f), 0f, forceQuery: true), Is.True);
            Assert.That(matcher.Diagnostics.ActiveTag, Is.EqualTo(LocomotionActionTag.WalkNormal));

            // Surface Contact IK clamps extreme 45 deg slopes strictly to +/-22 deg & -0.18m pelvis drop
            SurfaceContactIkSolver.ComputeSurfaceContactMetrics(
                0f, -0.35f, 0f, new Vector3(0.7071068f, 0.7071068f, 0f), 1f,
                out float pelvisDrop, out float pitchDeg, out float rollDeg);
            Assert.That(pelvisDrop, Is.EqualTo(-0.18f).Within(1e-4f));
            Assert.That(pitchDeg, Is.EqualTo(0f).Within(1e-2f));
            Assert.That(rollDeg, Is.EqualTo(-22.0f).Within(0.05f));
        }
    }
}
