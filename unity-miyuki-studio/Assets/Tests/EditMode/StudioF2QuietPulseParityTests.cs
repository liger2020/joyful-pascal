using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioF2QuietPulseParityTests
    {
        [Test]
        public void StudioParity_F2QuietPulse_Preserves11BaselineConstants_AndSharedCoreContracts()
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

            // Shared QuietPulseProtocol strict 8-key allowlist & round-trip inside Studio assembly
            var payload = new QuietPulseSignalPayload
            {
                Direction = QuietPulseProtocol.DirectionDesktopToPhone,
                Pattern = QuietPulsePatternKind.AsmrBreathPulse,
                Gesture = QuietPulseGestureKind.None,
                Action = QuietPulseActionKind.None,
                Intensity01 = 0.48f,
                BreathHz = 0.14f,
                TimestampMs = 1735689605000L
            };
            string wire = QuietPulseProtocol.SerializeSignalWireJson(in payload);
            Assert.That(QuietPulseProtocol.TryParseSignalWireJson(wire, out QuietPulseSignalPayload parsed), Is.True);
            Assert.That(parsed.Direction, Is.EqualTo(QuietPulseProtocol.DirectionDesktopToPhone));
            Assert.That(parsed.Pattern, Is.EqualTo(QuietPulsePatternKind.AsmrBreathPulse));
            Assert.That(parsed.Intensity01, Is.EqualTo(0.48f).Within(1e-3f));
            Assert.That(parsed.BreathHz, Is.EqualTo(0.14f).Within(1e-3f));

            // Rejects PII / unknown keys / Unicode escape smuggling
            Assert.That(
                QuietPulseProtocol.TryParseSignalWireJson(
                    "{\"schemaVersion\":1,\"direction\":\"poll\",\"\\u006e\\u006f\\u0074\\u0065\":1}",
                    out _),
                Is.False);

            // Shared 30-finger scoring & hysteresis state machine parity
            HandFingerFeatures pinchFeat = QuietPulseFingerExtractor.ScoreFromRawCurls(0.70f, 0.78f, 0.18f, 0.15f, 0.12f, 0.58f);
            Assert.That(pinchFeat.AirPinchScore01, Is.GreaterThan(0.95f));
            Assert.That(pinchFeat.PeaceSignScore01, Is.LessThan(0.05f));

            var sm = new QuietPulseGestureStateMachine();
            Assert.That(sm.Step(0.85f, 0f, 0f, 1000L), Is.EqualTo(QuietPulseGestureKind.None));
            Assert.That(sm.Step(0.10f, 0f, 0f, 1200L), Is.EqualTo(QuietPulseGestureKind.None));
            Assert.That(sm.Step(0.88f, 0f, 0f, 1350L), Is.EqualTo(QuietPulseGestureKind.DoublePinch));
        }
    }
}
