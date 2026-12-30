using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioF4GentleSenseParityTests
    {
        [Test]
        public void StudioCore_F4GentleSense_Preserves11BaselineConstants_DspPitch_AndWideCadenceProfile()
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

            // Classical CPU autocorrelation pitch estimation at 200 Hz
            var pcm = new float[640];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = 0.25f * Mathf.Sin(2f * Mathf.PI * 200f * i / 16000f);
            GentleSenseVocalFeatureSample sample = GentleSenseSolver.AnalyzeVocalPcmFrame(pcm, 0, pcm.Length, 16000, 500.0);
            Assert.That(sample.IsVoiced, Is.True);
            Assert.That(sample.F0Hz, Is.InRange(192f, 208f));

            // Opt-in OFF returns -1f sentinel
            var offPrefs = new GentleSensePreferences { masterOptIn = false };
            GentleSenseEvaluation offEval = GentleSenseSolver.Evaluate(
                offPrefs,
                new[] { sample, sample, sample, sample },
                new[] { 0.15f, 3.0f, 0.15f, 3.0f, 0.15f, 3.0f },
                90f,
                2,
                510.0,
                0.0,
                false,
                false);
            Assert.That(offEval.Tier, Is.EqualTo(GentleSenseTier.Inactive));
            Assert.That(offEval.RelaxationIndex01, Is.EqualTo(-1f));

            // WideCadence (Neurodivergent-friendly) profile dampens burst-pause jitter cleanly
            var ndPrefs = new GentleSensePreferences
            {
                masterOptIn = true,
                vocalProsodyEnabled = false,
                cadenceTimestampsEnabled = true,
                sensitivityProfile = GentleSenseSolver.ProfileWideCadence
            };
            GentleSenseEvaluation ndEval = GentleSenseSolver.Evaluate(
                ndPrefs,
                new List<GentleSenseVocalFeatureSample>(),
                new[] { 0.16f, 1.4f, 0.15f, 1.9f, 0.17f, 1.5f, 0.16f },
                35f,
                15,
                510.0,
                0.0,
                false,
                false);
            Assert.That(ndEval.Tier, Is.EqualTo(GentleSenseTier.Fresh));
            Assert.That(ndEval.WarmthTintR, Is.InRange(0.82f, 1.18f));
            Assert.That(ndEval.WarmthTintG, Is.InRange(0.82f, 1.18f));
            Assert.That(ndEval.WarmthTintB, Is.InRange(0.82f, 1.18f));
        }
    }
}
