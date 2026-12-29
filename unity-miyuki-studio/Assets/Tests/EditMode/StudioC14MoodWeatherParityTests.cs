using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioC14MoodWeatherParityTests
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
        public void StudioCore_C14MoodWeather_Preserves11BaselineConstants_BypassesSh3InBaseline_AndAppliesDensity()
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

            // Studio Baseline Volume bypasses C14 SH3 bounce tint globals cleanly
            var volGo = new GameObject("StudioC14BaselineVol");
            _created.Add(volGo);
            var vol = volGo.AddComponent<Volume>();
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _created.Add(profile);
            var ca = profile.Add<ColorAdjustments>(true);
            ca.active = false;
            vol.sharedProfile = profile;

            var hostGo = new GameObject("StudioC14Host");
            _created.Add(hostGo);
            var env = hostGo.AddComponent<MiyukiEnvironmentDirector>();
            var sh3 = hostGo.AddComponent<MiyukiSh3ProbeGridController>();
            var ctx = new MiyukiAvatarContext
            {
                IsPrimaryAvatar = true,
                AvatarRoot = hostGo,
                EnvironmentDirector = env,
                StudioVolume = vol
            };
            env.BindContext(ctx);
            sh3.BindContext(ctx);

            MoodWeatherAtmosphereSpec indigo = MoodWeatherSolver.BuildPresetSpec(MoodAtmospherePreset.IndigoRainFocus, 0.9f, "nominal");
            env.ApplyMoodWeatherAtmosphere(in indigo, immediate: true);
            sh3.SetExternalBounceTint(indigo.BounceTint, 0.72f);
            sh3.StepProbeGrid(forceFullBurst: true);

            Assert.That(env.IsMoodAtmosphereActive, Is.True);
            Assert.That(env.CurrentWeatherPreset, Is.EqualTo(WeatherPreset.LightRain));
            Assert.That(sh3.IsActive, Is.False, "Studio Baseline mode must keep SH3 probe globals bypassed even under C14 Mood Weather.");
            Assert.That(Shader.GetGlobalFloat("_MiyukiFogDensity"), Is.LessThanOrEqualTo(0.0281f),
                "Studio Baseline mode must not let C14 FogDensityScale amplify _MiyukiFogDensity.");

            env.ClearMoodWeatherAtmosphere(immediate: true, restoreWeather: true);
            Assert.That(env.IsMoodAtmosphereActive, Is.False);
            Assert.That(env.CurrentWeatherPreset, Is.EqualTo(WeatherPreset.Clear),
                "Clearing Mood Weather with restoreWeather=true must restore pre-mood weather preset.");
        }
    }
}
