using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioC5RealityLockParityTests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            MiyukiSh3ProbeGridController.ClearGlobalUniforms();
            MiyukiLumenMirrorRenderFeature.DisableRuntime();
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void StudioCore_C5RealityLock_Preserves11BaselineConstants_BypassesSh3AndEnvInBaseline_AndComposesLayeredSlots()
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

            var volGo = new GameObject("StudioC5BaselineVol");
            _created.Add(volGo);
            var vol = volGo.AddComponent<Volume>();
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _created.Add(profile);
            var ca = profile.Add<ColorAdjustments>(true);
            ca.active = false;
            vol.sharedProfile = profile;

            var hostGo = new GameObject("StudioC5Host");
            _created.Add(hostGo);
            var env = hostGo.AddComponent<MiyukiEnvironmentDirector>();
            var sh3 = hostGo.AddComponent<MiyukiSh3ProbeGridController>();
            var acoustics = hostGo.AddComponent<MiyukiRoomAcousticsFilter>();
            var ctx = new MiyukiAvatarContext
            {
                IsPrimaryAvatar = true,
                AvatarRoot = hostGo,
                EnvironmentDirector = env,
                StudioVolume = vol
            };
            env.BindContext(ctx);
            sh3.BindContext(ctx);

            // Layered tint slots compose inside [0.82, 1.18] while Studio Baseline bypasses SH3 probe globals
            Color warm = RealityLockSolver.KelvinToCelSafeTint(2900f, 0.9f);
            env.SetRealityLockChameleonTint(warm, 0.85f, active: true);
            sh3.SetExternalBounceTintSlot(Sh3ExternalTintSlot.MoodWeather, new Color(0.90f, 0.96f, 1.12f, 1f), 0.72f);
            sh3.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, warm, 0.85f);
            sh3.StepProbeGrid(forceFullBurst: true);

            Assert.That(sh3.ClampedExternalTint.r, Is.InRange(0.82f, 1.18f));
            Assert.That(sh3.ClampedExternalTint.b, Is.InRange(0.82f, 1.18f));
            Assert.That(sh3.IsActive, Is.False, "Studio Baseline mode must keep SH3 globals bypassed under C5 Reality Lock.");

            // Shared MiyukiRoomAcousticsFilter enforces ASMR intimate clamp identically on Studio
            RoomAcousticProfile hall = RealityLockSolver.ResolvePresetAcoustics(RoomAcousticPreset.OpenHall, 1f, isAsmrActive: true);
            acoustics.ApplyProfile(in hall, isAsmrActive: true);
            Assert.That(acoustics.EffectiveWetMix01, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxWetMix01 + 1e-4f));
            Assert.That(acoustics.EffectiveRt60Sec, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxRt60Sec + 1e-4f));
        }
    }
}
