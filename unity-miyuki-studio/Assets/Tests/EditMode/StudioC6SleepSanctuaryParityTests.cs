using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioC6SleepSanctuaryParityTests
    {
        [Test]
        public void SharedCore_SleepSanctuary_BreathEntrainment_BinauralFilter_AndStudioBaselineContract_Intact()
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

            // Shared C6 presets, fade curve, cel-safe warmth & rate limit
            Assert.That(SleepSanctuarySolver.ResolvePresetBaseHz(SleepBreathPreset.Coherent55), Is.EqualTo(0.0917f).Within(1e-4f));
            Assert.That(SleepSanctuarySolver.ComputeExponentialFadeGain(0f), Is.EqualTo(1f));
            Assert.That(SleepSanctuarySolver.ComputeExponentialFadeGain(1f), Is.EqualTo(0f));
            Assert.That(SleepSanctuarySolver.ShouldAllowAmbientHearthUpdate(1000L, 1080L), Is.False);
            Assert.That(SleepSanctuarySolver.ShouldAllowAmbientHearthUpdate(1000L, 1100L), Is.True);

            var prefs = new SleepSanctuaryPreferences { preset = SleepBreathPreset.Relaxed478, timerMinutes = 25, fadeOutMinutes = 6, softenNightLamp = true };
            SleepSanctuaryEvaluation activeEval = SleepSanctuarySolver.Evaluate(prefs, true, 300f, false, 0f, SleepBioSignalSample.Unavailable, 1_767_100_000.0, 0.5f);
            Assert.That(activeEval.Stage, Is.EqualTo(SleepSanctuaryStage.BreathEntrainment));
            Assert.That(activeEval.ShouldLockAsmrPose, Is.True);
            Assert.That(activeEval.ShouldMuteEndChime, Is.True);
            Assert.That(activeEval.WarmthTintR, Is.InRange(0.82f, 1.18f));
            Assert.That(activeEval.WarmthTintG, Is.InRange(0.82f, 1.18f));
            Assert.That(activeEval.WarmthTintB, Is.InRange(0.82f, 1.18f));

            // Pose compositor forwards SleepBreathRateHzOverride cleanly without disturbing rest pose
            var compositor = new MiyukiAvatarPoseCompositor();
            Assert.That(compositor.SleepBreathRateHzOverride, Is.EqualTo(0f));
            compositor.SetSleepBreathRateHz(SleepSanctuarySolver.Coherent55Hz);
            Assert.That(compositor.SleepBreathRateHzOverride, Is.EqualTo(SleepSanctuarySolver.Coherent55Hz).Within(1e-5f));
            compositor.SetSleepBreathRateHz(0f);
            Assert.That(compositor.SleepBreathRateHzOverride, Is.EqualTo(0f));

            // Binaural ASMR filter runs zero-alloc at entrained 0.0917 Hz without NaN/clipping
            var go = new GameObject("StudioC6BinauralTest");
            try
            {
                var filter = go.AddComponent<MiyukiBinauralAsmrFilter>();
                filter.FilterEnabled = true;
                filter.BreathRateHz = SleepSanctuarySolver.Coherent55Hz;
                Assert.That(filter.BreathRateHz, Is.EqualTo(SleepSanctuarySolver.Coherent55Hz).Within(1e-4f));

                var buf = new float[1024];
                for (int i = 0; i < 512; i++)
                {
                    float s = Mathf.Sin(2f * Mathf.PI * 220f * (i / 44100f)) * 0.25f;
                    buf[i * 2] = s;
                    buf[i * 2 + 1] = s;
                }
                filter.ProcessBuffer(buf, 2, 44100);
                for (int i = 0; i < buf.Length; i++)
                {
                    Assert.That(float.IsFinite(buf[i]), Is.True);
                    Assert.That(Mathf.Abs(buf[i]), Is.LessThanOrEqualTo(1.0f));
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
