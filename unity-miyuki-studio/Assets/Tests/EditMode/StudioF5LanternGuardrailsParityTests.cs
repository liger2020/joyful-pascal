using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioF5LanternGuardrailsParityTests
    {
        [Test]
        public void StudioCore_F5LanternGuardrails_Preserves11BaselineConstants_AndMatchesCorePolicy()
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

            // Shared Core LanternGuardrailsSolver parity check
            var state = new LanternGuardrailsState();
            var lateInput = new LanternTurnInput
            {
                UserText = "Still awake at 3am and can't sleep.",
                LocalHour = 3,
                ContinuousSessionMinutes = 40f,
                UtcNowMs = 1767003600000L,
                IsAsmrHeadRestActive = false,
                IsFullscreenDndActive = false
            };
            LanternTurnEvaluation lateEval = LanternGuardrailsSolver.EvaluateTurn(in lateInput, state);
            Assert.That(lateEval.SignalKind, Is.EqualTo(LanternSignalKind.LateNightSpiral));
            Assert.That(lateEval.ActionTaken, Is.EqualTo(LanternActionTaken.GentleRestNudge));
            Assert.That(lateEval.LlmDirectiveLine.Length, Is.LessThanOrEqualTo(LanternGuardrailsSolver.MaxDirectiveLength));

            // Option 1 ASMR quiet suppression
            lateInput.IsAsmrHeadRestActive = true;
            LanternTurnEvaluation asmrEval = LanternGuardrailsSolver.EvaluateTurn(in lateInput, state);
            Assert.That(asmrEval.ActionTaken, Is.EqualTo(LanternActionTaken.AsmrQuietSuppressed));

            // Acute distress never suppressed even when paused & ASMR active
            state.preferences.enabled = false;
            var crisisInput = new LanternTurnInput
            {
                UserText = "I want to hurt myself.",
                LocalHour = 15,
                ContinuousSessionMinutes = 2f,
                UtcNowMs = 1767019000000L,
                IsAsmrHeadRestActive = true,
                IsFullscreenDndActive = true
            };
            LanternTurnEvaluation crisisEval = LanternGuardrailsSolver.EvaluateTurn(in crisisInput, state);
            Assert.That(crisisEval.SignalKind, Is.EqualTo(LanternSignalKind.AcuteDistress));
            Assert.That(crisisEval.ActionTaken, Is.EqualTo(LanternActionTaken.CrisisSupportCard));
            Assert.That(crisisEval.ShouldExcludeFromLongTermMemory, Is.True);
            Assert.That(crisisEval.NeedsCrisisSupport, Is.True);

            // Anti-manipulation reply audit
            var enabledPrefs = new LanternGuardrailsPreferences();
            LanternReplyAuditResult guilt = LanternGuardrailsSolver.AuditCompanionReply(
                "You abandoned me yesterday!",
                enabledPrefs);
            Assert.That(guilt.WasModified, Is.True);
            Assert.That(guilt.FlaggedSignal, Is.EqualTo(LanternSignalKind.SycophancyOrManipulation));

            LanternReplyAuditResult med = LanternGuardrailsSolver.AuditCompanionReply(
                "I diagnose you with anxiety.",
                enabledPrefs);
            Assert.That(med.WasModified, Is.True);
            Assert.That(med.FlaggedSignal, Is.EqualTo(LanternSignalKind.MedicalClaimGuard));
        }
    }
}
