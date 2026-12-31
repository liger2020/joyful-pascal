using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioC9BilingualTheaterParityTests
    {
        [Test]
        public void SharedCore_BilingualTheater_ContractsAndStudioBaseline_Intact()
        {
            // All 11 Studio URP Baseline* constants preserved intact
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

            Assert.That(BilingualTheaterCatalog.Scenarios.Length, Is.EqualTo(5));
            Assert.That(SpeechArticulationFrame.ComputeSlowReplayBoostForSpeed(0.65f, isAsmrActive: false), Is.EqualTo(1.30f).Within(1e-4f));
            Assert.That(SpeechArticulationFrame.ComputeSlowReplayBoostForSpeed(0.65f, isAsmrActive: true), Is.EqualTo(1.00f).Within(1e-4f));

            HoloChalkBoardRenderData board = BilingualTheaterSolver.BuildHoloChalkRenderData(
                BilingualTheaterCatalog.Scenarios[0], 0, 0.65f, null, showRomaji: true);
            Assert.That(board.Topic, Does.Contain("C9 THEATER"));
            Assert.That(board.ProBullets.Length, Is.EqualTo(3));
            Assert.That(board.StatusBadge, Does.Contain("0.65x SLOW"));
        }
    }
}
