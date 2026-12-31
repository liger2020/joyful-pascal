using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopC5RealityLockTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1_735_660_000_000L;
            public DateTime LocalNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).LocalDateTime;
            public float RealtimeSinceStartup => UtcNowMs / 1000f;
        }

        private sealed class FakeAmbientProbe : IAmbientScreenColorProbe
        {
            public bool Ok { get; set; } = true;
            public float R { get; set; } = 0.95f;
            public float G { get; set; } = 0.62f;
            public float B { get; set; } = 0.30f;
            public float Lux { get; set; } = 0.68f;
            public int SampleCount { get; private set; }

            public bool TrySampleMonitorAmbientRgb(out float r01, out float g01, out float b01, out float lux01, out string reason)
            {
                SampleCount++;
                r01 = R;
                g01 = G;
                b01 = B;
                lux01 = Lux;
                reason = Ok ? string.Empty : "Blocked";
                return Ok;
            }
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC5Edit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Test]
        public void GoldenVectors_KelvinClampAcousticsAndWireValidation_Match1to1()
        {
            // Kelvin -> cel-safe +/-18% gamut
            Color warm = RealityLockSolver.KelvinToCelSafeTint(2700f, 1.0f);
            Assert.That(warm.r, Is.EqualTo(1.18f).Within(2e-3f));
            Assert.That(warm.g, Is.EqualTo(0.9824f).Within(2e-3f));
            Assert.That(warm.b, Is.EqualTo(0.82f).Within(2e-3f));

            Color neutral = RealityLockSolver.KelvinToCelSafeTint(6500f, 1.0f);
            Assert.That(neutral.r, Is.EqualTo(1.0077f).Within(2e-3f));
            Assert.That(neutral.g, Is.EqualTo(1.0042f).Within(2e-3f));
            Assert.That(neutral.b, Is.EqualTo(0.9881f).Within(2e-3f));

            Color cool = RealityLockSolver.KelvinToCelSafeTint(8500f, 1.0f);
            Assert.That(cool.r, Is.EqualTo(0.9261f).Within(2e-3f));
            Assert.That(cool.g, Is.EqualTo(0.9744f).Within(2e-3f));
            Assert.That(cool.b, Is.EqualTo(1.0995f).Within(2e-3f));

            // Extreme raw RGB + Android wide [0.75, 1.25] AR AWB narrowed strictly to [0.82, 1.18]
            Color ext = RealityLockSolver.ClampChameleonTint(3.5f, 0.2f, 0.1f, 1.0f);
            Assert.That(ext.r, Is.EqualTo(1.18f).Within(1e-4f));
            Assert.That(ext.g, Is.EqualTo(0.82f).Within(1e-4f));
            Assert.That(ext.b, Is.EqualTo(0.82f).Within(1e-4f));

            Color arNarrow = RealityLockSolver.ClampChameleonTint(1.25f, 1.0f, 0.75f, 1.0f);
            Assert.That(arNarrow.r, Is.EqualTo(1.18f).Within(1e-4f));
            Assert.That(arNarrow.b, Is.EqualTo(0.82f).Within(1e-4f));

            // Splat room bounds -> Whisper-to-Room Acoustics & Option 1 ASMR intimate clamp
            RoomAcousticProfile bedroom = RealityLockSolver.DeriveAcousticsFromSplatBounds(3.2f, 2.6f, 3.6f, 0.55f, 1.0f, isAsmrActive: false);
            Assert.That(bedroom.RoomVolumeM3, Is.EqualTo(29.952f).Within(1e-2f));
            Assert.That(bedroom.Rt60Sec, Is.EqualTo(0.3910f).Within(2e-3f));
            Assert.That(bedroom.PreDelayMs, Is.EqualTo(13.318f).Within(5e-2f));
            Assert.That(bedroom.WetMix01, Is.EqualTo(0.1816f).Within(2e-3f));
            Assert.That(bedroom.IsAsmrClamped, Is.False);

            RoomAcousticProfile asmrHall = RealityLockSolver.DeriveAcousticsFromSplatBounds(12f, 6f, 10f, 0.30f, 1.0f, isAsmrActive: true);
            Assert.That(asmrHall.RoomVolumeM3, Is.EqualTo(600f).Within(1e-2f));
            Assert.That(asmrHall.Rt60Sec, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxRt60Sec + 1e-4f));
            Assert.That(asmrHall.PreDelayMs, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxPreDelayMs + 1e-4f));
            Assert.That(asmrHall.WetMix01, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxWetMix01 + 1e-4f));
            Assert.That(asmrHall.IsAsmrClamped, Is.True);

            // Fail-closed wire payload rejection for media keys, Unicode escapes, unknown keys, missing fields & oversize
            Assert.That(RealityLockSolver.TryParseScalarWireJson("{\"schemaVersion\":1,\"luxNorm\":0.5,\"tintR\":1,\"tintG\":1,\"tintB\":1,\"pixels\":\"AAAA\"}", out _, out _), Is.False);
            Assert.That(RealityLockSolver.TryParseScalarWireJson("{\"schemaVersion\":1,\"luxNorm\":0.5,\"tintR\":1,\"tintG\":1,\"tintB\":1,\"\\u0070ixels\":\"AAAA\"}", out _, out _), Is.False);
            Assert.That(RealityLockSolver.TryParseScalarWireJson("{\"schemaVersion\":1,\"luxNorm\":0.5,\"tintR\":1,\"tintG\":1,\"tintB\":1,\"rawBlob\":\"xyz\"}", out _, out _), Is.False);
            Assert.That(RealityLockSolver.TryParseScalarWireJson("{\"schemaVersion\":1,\"luxNorm\":0.5,\"tintR\":1,\"tintG\":1,\"tintB\":1,\"pcm\":[0.1]}", out _, out _), Is.False);
            Assert.That(RealityLockSolver.TryParseScalarWireJson("{\"schemaVersion\":1}", out _, out _), Is.False);
            Assert.That(RealityLockSolver.TryParseScalarWireJson(new string(' ', 2100), out _, out _), Is.False);
        }

        [Test]
        public void MiyukiRoomAcousticsFilter_ProducesWetReflectionsAndEnforcesAsmrIntimateCeiling()
        {
            var go = new GameObject("C5RoomAcousticsDspTest");
            _created.Add(go);
            var filter = go.AddComponent<MiyukiRoomAcousticsFilter>();

            RoomAcousticProfile hall = RealityLockSolver.ResolvePresetAcoustics(RoomAcousticPreset.OpenHall, 1.0f, isAsmrActive: false);
            filter.ApplyProfile(in hall, isAsmrActive: false);
            Assert.That(filter.FilterEnabled, Is.True);
            Assert.That(filter.EffectiveWetMix01, Is.GreaterThan(0.20f));

            // Feed stereo impulse + NaN poison sample -> verify deterministic finite bounded output (zero NaN lockout!)
            float[] stereo = new float[4096 * 2];
            stereo[0] = 0.85f;
            stereo[1] = 0.85f;
            stereo[10] = float.NaN;
            stereo[11] = float.PositiveInfinity;
            filter.ProcessBuffer(stereo, 2, 44100);

            float tailEnergy = 0f;
            for (int i = 200; i < stereo.Length; i++)
            {
                Assert.That(float.IsFinite(stereo[i]), Is.True);
                Assert.That(Mathf.Abs(stereo[i]), Is.LessThanOrEqualTo(0.99f));
                tailEnergy += stereo[i] * stereo[i];
            }
            Assert.That(tailEnergy, Is.GreaterThan(1e-4f), "Room acoustics filter must emit audible early/late reflections.");

            // Switch to Option 1 ASMR -> strict intimate ceiling enforced
            filter.ApplyProfile(in hall, isAsmrActive: true);
            Assert.That(filter.AsmrIntimateCeiling, Is.True);
            Assert.That(filter.EffectiveWetMix01, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxWetMix01 + 1e-4f));
            Assert.That(filter.EffectiveRt60Sec, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxRt60Sec + 1e-4f));
            Assert.That(filter.EffectivePreDelayMs, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxPreDelayMs + 1e-4f));
        }

        [Test]
        public void RealityLockService_PersistsPrefsOnly_EnforcesDndAndLanSecurity_AndSyncsOptionalHearth()
        {
            var repo = new DesktopStateRepository(_tempDir);
            var clock = new FakeClock();
            var probe = new FakeAmbientProbe();
            bool isAsmr = false;
            bool isDnd = false;

            string capturedHearthUrl = null;
            string capturedHearthJson = null;
            using var hearth = new LocalAmbientHearthClient((url, json, pin) =>
            {
                capturedHearthUrl = url;
                capturedHearthJson = json;
                return true;
            });

            var fgPrefs = new FlowGuardianPreferences
            {
                ambientHearthEnabled = true,
                ambientHearthHost = "192.168.1.44",
                ambientHearthPort = 443,
                ambientHearthPinnedCertSha256 = new string('a', 64)
            };

            using var svc = new RealityLockService(
                storage: repo,
                bridge: null,
                voiceManager: null,
                ambientProbe: probe,
                ambientHearth: hearth,
                hearthConfigProvider: () => fgPrefs,
                eventBus: new CompanionEventBus(),
                clock: clock,
                isAsmrProbe: () => isAsmr,
                isDndProbe: () => isDnd);

            // Default OFF (opt-in)
            Assert.That(svc.CurrentState.IsActive, Is.False);
            Assert.That(svc.HasEphemeralExternalSample, Is.False);

            // Enable + Monitor Border Ambient + Hearth Sync
            svc.SetMasterEnabled(true);
            svc.SetLightSource(ChameleonLightSource.MonitorBorderAmbient);
            svc.SetAmbientHearthSyncEnabled(true);

            // Fullscreen DND must suppress monitor sampling & hearth calls
            isDnd = true;
            svc.Tick(2.0f);
            Assert.That(probe.SampleCount, Is.EqualTo(0));

            isDnd = false;
            clock.UtcNowMs += 2000L;
            svc.Tick(2.0f);
            Assert.That(probe.SampleCount, Is.EqualTo(1));
            Assert.That(svc.CurrentState.IsActive, Is.True);
            Assert.That(svc.CurrentState.ClampedTint.r, Is.InRange(0.82f, 1.18f));
            Assert.That(svc.CurrentState.ClampedTint.b, Is.InRange(0.82f, 1.18f));
            Assert.That(capturedHearthUrl, Does.StartWith("https://192.168.1.44"));
            Assert.That(capturedHearthJson, Does.Contain("\"mode\":\"reality_lock\""));

            // LAN scalar ingestion accepts valid scalars and rejects media blobs
            string rej = svc.ReceiveEphemeralLanScalarJson("pixel10", "{\"schemaVersion\":1,\"pixels\":\"deadbeef\"}");
            Assert.That(rej, Does.Contain("\"accepted\":false"));

            string okWire = RealityLockSolver.BuildScalarWireJson(svc.CurrentState, clock.UtcNowMs);
            string ack = svc.ReceiveEphemeralLanScalarJson("pixel10", okWire);
            Assert.That(ack, Does.Contain("\"schemaVersion\":1"));
            svc.SetLightSource(ChameleonLightSource.AndroidLightSensorLan);
            svc.Tick(0.1f);
            Assert.That(svc.CurrentState.ActiveSource, Is.EqualTo(ChameleonLightSource.AndroidLightSensorLan));

            // ASMR transition clamps acoustics immediately
            svc.SetAcousticPreset(RoomAcousticPreset.OpenHall);
            isAsmr = true;
            svc.Tick(0.1f);
            Assert.That(svc.CurrentState.IsAsmrSafeClamped, Is.True);
            Assert.That(svc.CurrentState.Acoustics.WetMix01, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxWetMix01 + 1e-4f));

            // Host pause purges ephemeral RAM samples cleanly
            svc.OnHostPaused();
            Assert.That(svc.HasEphemeralExternalSample, Is.False);

            // Persisted repository holds ONLY prefs (reload matches) and protocol constants are locked
            RealityLockPreferences reloaded = repo.LoadRealityLockPreferences();
            Assert.That(reloaded.masterEnabled, Is.True);
            Assert.That(reloaded.acousticsPreset, Is.EqualTo("OpenHall"));
            Assert.That(LanMeshProtocol.WireKindRealityLockSyncReq, Is.EqualTo("REALITY_LOCK_SYNC_REQ"));
            Assert.That(LanMeshProtocol.MaxRealityLockJsonBytes, Is.EqualTo(2048));
        }

        [Test]
        public void Sh3ProbeGridController_LayeredTintSlots_ComposeWithoutClobbering()
        {
            var hostGo = new GameObject("C5Sh3LayeredTest");
            _created.Add(hostGo);
            var sh3 = hostGo.AddComponent<MiyukiSh3ProbeGridController>();

            // Set MoodWeather warm + RealityLock cool -> neither clobbers the other, and result stays inside [0.82, 1.18]
            sh3.SetExternalBounceTintSlot(Sh3ExternalTintSlot.MoodWeather, new Color(1.18f, 1.0f, 0.85f, 1f), 0.72f);
            sh3.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, new Color(0.86f, 0.96f, 1.16f, 1f), 0.80f);
            Color composed = sh3.ClampedExternalTint;
            Assert.That(composed.r, Is.InRange(0.82f, 1.18f));
            Assert.That(composed.g, Is.InRange(0.82f, 1.18f));
            Assert.That(composed.b, Is.InRange(0.82f, 1.18f));

            // Clearing RealityLock restores pure MoodWeather slot cleanly!
            sh3.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, Color.white, 0f);
            Assert.That(sh3.ClampedExternalTint.r, Is.EqualTo(1.18f).Within(1e-3f));
            Assert.That(sh3.ExternalTintWeight, Is.EqualTo(0.72f).Within(1e-3f));
        }
    }
}
