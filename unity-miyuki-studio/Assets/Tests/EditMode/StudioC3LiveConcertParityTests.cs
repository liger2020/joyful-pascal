using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioC3LiveConcertParityTests
    {
        [Test]
        public void SharedCore_LiveConcert_VramCapsDmxBaselineLockAndRemoteAllowlist_Intact()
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

            Assert.That(LiveConcertSolver.ResolveMaxDancersForVramProfile("Desktop12Gb"), Is.EqualTo(5));
            Assert.That(LiveConcertSolver.ResolveMaxDancersForVramProfile("Laptop8Gb"), Is.EqualTo(3));
            Assert.That(LiveConcertSolver.ResolveMaxDancersForVramProfile("Longevity6Gb"), Is.EqualTo(2));

            LiveConcertDmxFrame lockedFrame = LiveConcertSolver.ComputeBeatDmxFrame(
                LiveConcertCatalog.MainSetlist[0], 0f, 0.9f, 0.8f, true,
                canWriteGlobals: true, isStudioBaselineLocked: true, externalLightingOverrideActive: false);
            Assert.That(lockedFrame.AllowGlobalStageWrite, Is.False);
            Assert.That(lockedFrame.RimPulseBoost01, Is.EqualTo(0f));

            Assert.That(LiveConcertSolver.TryValidateRemoteCommand("Encore", "", 32, out _, out _), Is.True);
            Assert.That(LiveConcertSolver.TryValidateRemoteCommand("ExecShell", "rm", 32, out _, out _), Is.False);
            Assert.That(LiveConcertSolver.TryValidateRemoteCommand("StatusPoll", "", 4097, out _, out _), Is.False);
        }
    }
}
