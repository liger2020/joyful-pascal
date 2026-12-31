using System;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioU9SingingV2ParityTests
    {
        [Test]
        public void SharedCore_SingingV2_SquadHarmony_VoiceCloningGuard_AndStudioBaselineContract_Intact()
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

            // Diatonic harmony & voice cloning guard parity
            Assert.That(SingingV2Solver.ComputeHarmonyMidiNote(72, SingingHarmonyInterval.Third, SingingVoicePartRole.HarmonyMezzo), Is.EqualTo(69));
            Assert.That(SingingV2Solver.ComputeHarmonyMidiNote(72, SingingHarmonyInterval.Third, SingingVoicePartRole.HarmonyHigh), Is.EqualTo(76));
            Assert.That(SingingVoiceProfileGuard.ValidateSynthesisRequest("miyuki_soprano", null, null, out _), Is.True);
            Assert.That(SingingVoiceProfileGuard.ValidateSynthesisRequest("miyuki_soprano", "clone.wav", null, out _), Is.False);
            Assert.That(SingingVoiceProfileGuard.ValidateSynthesisRequest("unknown_celebrity", null, null, out _), Is.False);

            // Sequential 3-voice stereo Squad Harmony synthesis produces finite bounded output
            var notes = new[]
            {
                new SingingScoreNoteInput(0.0f, 0.45f, 72, "aa", "Star"),
                new SingingScoreNoteInput(0.85f, 0.50f, 79, "oh", "Moon")
            };
            SingingV2SynthesisOutput outMix = SingingV2Synthesizer.SynthesizeSequentialHarmony(
                notes,
                new SingingV2Preferences { harmonyVoices = 3, harmonyInterval = "third", timbrePreset = "idol_bright" });
            Assert.That(outMix.Success, Is.True);
            Assert.That(outMix.Channels, Is.EqualTo(2));
            Assert.That(outMix.SequentialVoicesRendered, Is.EqualTo(3));
            Assert.That(outMix.PeakAmplitude, Is.GreaterThan(0.05f).And.LessThanOrEqualTo(0.88f));

            // ARKit-52 coupler suppresses cleanly under Option 1 ASMR
            SpeechArticulationFrame baseAa = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.8f);
            SpeechArticulationFrame suppressed = SingingArticulationCoupler.ApplySingingExpression(in baseAa, 81, 0.5f, 1f, false, 0f, isAsmrActive: true);
            Assert.That(suppressed.IsNearZero(), Is.True);
        }
    }
}
