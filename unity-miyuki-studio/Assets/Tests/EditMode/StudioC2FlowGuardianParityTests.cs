using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioC2FlowGuardianParityTests
    {
        [Test]
        public void SharedCore_FlowGuardian_Allowlist_Hysteresis_AndStudioBaselineContract_Intact()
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

            // Fail-closed allowlist blocks unapproved, sensitive, and Unicode-obfuscated titles even if allowlisted
            var allow = new List<string> { "code.exe", "1password.exe", "unity.exe" };
            FlowAppFilterResult blocked = FlowAppAllowlistFilter.Evaluate("Vault", "1Password.exe", false, allow);
            Assert.That(blocked.IsAllowed, Is.False);
            Assert.That(blocked.IsBlockedSensitive, Is.True);

            FlowAppFilterResult obfBlocked = FlowAppAllowlistFilter.Evaluate("Sign\u00A0in - 1\u200BPassword", "code.exe", false, allow);
            Assert.That(obfBlocked.IsAllowed, Is.False);
            Assert.That(obfBlocked.IsBlockedSensitive, Is.True);

            FlowAppFilterResult denied = FlowAppAllowlistFilter.Evaluate("News", "chrome.exe", false, allow);
            Assert.That(denied.IsAllowed, Is.False);
            Assert.That(denied.Category, Is.EqualTo(FlowAppCategory.Unallowlisted));

            FlowAppFilterResult allowed = FlowAppAllowlistFilter.Evaluate("Main.cs", "Code.exe", false, allow);
            Assert.That(allowed.IsAllowed, Is.True);
            Assert.That(allowed.Category, Is.EqualTo(FlowAppCategory.Ide));

            // Overload solver respects cel-safe +/-18% tint & <= 10 Hz Ambient Hearth rate cap (including epoch 0.0)
            var prefs = new FlowGuardianPreferences { useGitBuildLogsConsent = true, useCalendarConsent = true };
            var sig = new FlowGuardianSignalInput
            {
                IsArmed = true,
                ManualOverride = FlowManualOverride.ForceCalmRecovery,
                WindowSwitchesPerMinute = 11f,
                BuildErrorCount = 4
            };
            var hyst = new FlowGuardianHysteresisState();
            FlowGuardianEvaluation eval = FlowGuardianSolver.Evaluate(prefs, in sig, ref hyst, 1f, 1000.0);
            Assert.That(eval.State, Is.EqualTo(FlowGuardianState.CalmRecovery));
            Assert.That(eval.WarmthTintR, Is.InRange(0.82f, 1.18f));
            Assert.That(eval.WarmthTintG, Is.InRange(0.82f, 1.18f));
            Assert.That(eval.WarmthTintB, Is.InRange(0.82f, 1.18f));
            Assert.That(FlowGuardianSolver.CanSendAmbientHearthUpdate(0.02, 0.00), Is.False);
            Assert.That(FlowGuardianSolver.CanSendAmbientHearthUpdate(0.12, 0.00), Is.True);
        }
    }
}
