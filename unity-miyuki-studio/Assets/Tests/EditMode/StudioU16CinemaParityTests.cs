using System.Reflection;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioU16CinemaParityTests
    {
        [Test]
        public void StudioCore_U16CinemaTimeline_Hdr10Pq_Mertens_And11BaselineConstants_Intact()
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

            // Shared Core U16 Timeline & HDR10 PQ parity in Studio
            CinemaTimelineDocument doc = MiyukiCinemaTimelineEvaluator.CreateDefaultTimeline(124f, 32f);
            CinemaCameraSample s0 = MiyukiCinemaTimelineEvaluator.EvaluateCamera(doc.keyframes, 0f);
            CinemaCameraSample sCut = MiyukiCinemaTimelineEvaluator.EvaluateCamera(doc.keyframes, 16f);
            Assert.That(s0.ShotChainIndex, Is.EqualTo(0));
            Assert.That(sCut.ShotChainIndex, Is.EqualTo(1));
            Assert.That(sCut.IsHardCutEntry, Is.True);

            BridgeCleanCaptureHelper.LinearRec709ToPq16(Color.white, 203f, out ushort rw, out ushort gw, out ushort bw);
            Assert.That(rw, Is.InRange(37950, 38150));
            Assert.That(gw, Is.EqualTo(rw).Within(1));
            Assert.That(bw, Is.EqualTo(rw).Within(1));

            // Studio MiyukiUnityBridge mirrors all 4 U16 capture/pose methods
            var bridgeType = typeof(MiyukiUnityBridge);
            Assert.That(bridgeType.GetMethod("CaptureCleanHdrExrBytes", BindingFlags.Public | BindingFlags.Instance), Is.Not.Null);
            Assert.That(bridgeType.GetMethod("CaptureCleanHdr10Rgb48Bytes", BindingFlags.Public | BindingFlags.Instance), Is.Not.Null);
            Assert.That(bridgeType.GetMethod("CaptureExposureBracketHdrBurst", BindingFlags.Public | BindingFlags.Instance), Is.Not.Null);
            Assert.That(bridgeType.GetMethod("TryGetCurrentCameraPose", BindingFlags.Public | BindingFlags.Instance), Is.Not.Null);
        }
    }
}
