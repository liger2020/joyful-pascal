using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Platform.Win32;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class DesktopVirtualCam2AndAudioStemsTests
    {
        private sealed class FakeTextureSink : IVirtualCameraTextureSink
        {
            public string SinkId => "FakeSpout2Dx11Sink";
            public bool IsAvailableOnPlatform { get; set; } = true;
            public bool IsActive { get; private set; }
            public string ActiveSenderName { get; private set; } = string.Empty;
            public string StatusDetail { get; private set; } = "Standby";
            public long FramesSubmitted { get; private set; }
            public bool FailNextPublish { get; set; }
            public int LastWidth { get; private set; }
            public int LastHeight { get; private set; }
            public bool LastStraightAlpha { get; private set; }
            public int StopCalls { get; private set; }
            public int DisposeCalls { get; private set; }

            public bool Start(string senderName, int width, int height, bool straightAlpha)
            {
                if (!IsAvailableOnPlatform) return false;
                IsActive = true;
                ActiveSenderName = senderName;
                LastWidth = width;
                LastHeight = height;
                LastStraightAlpha = straightAlpha;
                StatusDetail = $"FakeSpout2 Live ({senderName}, {width}x{height})";
                return true;
            }

            public bool PublishTexture(IntPtr nativeTexturePtr, int width, int height, bool straightAlpha)
            {
                if (!IsActive || FailNextPublish)
                {
                    IsActive = false;
                    StatusDetail = "Simulated Spout2 failure";
                    return false;
                }
                LastWidth = width;
                LastHeight = height;
                LastStraightAlpha = straightAlpha;
                FramesSubmitted++;
                return true;
            }

            public void Stop()
            {
                IsActive = false;
                StopCalls++;
                StatusDetail = "Stopped";
            }

            public void Dispose()
            {
                Stop();
                DisposeCalls++;
            }
        }

        private sealed class FakeAudioStemSink : IAudioStemSink
        {
            public string SinkId => "FakeAudioStemSink";
            public bool IsAvailableOnPlatform => true;
            public string StatusDetail => "Fake Cable Ready";
            public readonly Dictionary<AudioStemKind, int> OpenedDevices = new Dictionary<AudioStemKind, int>();
            public readonly Dictionary<AudioStemKind, int> WrittenSamples = new Dictionary<AudioStemKind, int>();

            public IReadOnlyList<AudioDeviceDescriptor> EnumerateOutputDevices()
            {
                return new[]
                {
                    new AudioDeviceDescriptor(-1, "Default Mix (Unity)", false),
                    new AudioDeviceDescriptor(0, "CABLE Input (VB-Audio Virtual Cable)", true),
                    new AudioDeviceDescriptor(1, "VoiceMeeter Aux Input (VB-Audio)", true)
                };
            }

            public bool OpenStem(AudioStemKind kind, int deviceId, int sampleRate, int channels)
            {
                OpenedDevices[kind] = deviceId;
                return true;
            }

            public bool WriteSamples(AudioStemKind kind, float[] interleavedSamples, int sampleCount)
            {
                WrittenSamples[kind] = (WrittenSamples.TryGetValue(kind, out int prev) ? prev : 0) + sampleCount;
                return true;
            }

            public void CloseStem(AudioStemKind kind) => OpenedDevices.Remove(kind);
            public void CloseAll() => OpenedDevices.Clear();
            public void Dispose() => CloseAll();
        }

        [Test]
        public void Spout2Protocol_SharedTextureInfo280Bytes_And_SenderRegistryRoundTrip()
        {
            byte[] info = Win32SpoutDx11TextureSink.BuildSharedTextureInfoBytes(
                shareHandleLow32: 0x1234ABCDu,
                width: 3840u,
                height: 2160u,
                dxgiFormat: Win32SpoutDx11TextureSink.DxgiFormatR8G8B8A8Unorm,
                usage: 0u,
                description: "Shiba Miyuki Spout2 Straight-Alpha",
                partnerId: 4242u);

            Assert.That(info.Length, Is.EqualTo(Win32SpoutDx11TextureSink.SharedTextureInfoBytes));
            Assert.That(info.Length, Is.EqualTo(280));

            bool parsed = Win32SpoutDx11TextureSink.TryParseSharedTextureInfoBytes(
                info,
                out uint handle,
                out uint w,
                out uint h,
                out uint fmt,
                out uint usage,
                out string desc,
                out uint pid);

            Assert.That(parsed, Is.True);
            Assert.That(handle, Is.EqualTo(0x1234ABCDu));
            Assert.That(w, Is.EqualTo(3840u));
            Assert.That(h, Is.EqualTo(2160u));
            Assert.That(fmt, Is.EqualTo(28u));
            Assert.That(usage, Is.EqualTo(0u));
            Assert.That(desc, Is.EqualTo("Shiba Miyuki Spout2 Straight-Alpha"));
            Assert.That(pid, Is.EqualTo(4242u));

            // Sender name sanitization strips traversal/special chars
            Assert.That(Win32SpoutDx11TextureSink.SanitizeSenderName("..\\evil/name<>!"), Is.EqualTo("evilname"));
            Assert.That(Win32SpoutDx11TextureSink.SanitizeSenderName("   "), Is.EqualTo("MiyukiCompanion_Primary"));

            // Fixed 256 x 256-byte SpoutSenderNames registry insert (idempotent) + remove
            var reg = new byte[Win32SpoutDx11TextureSink.SpoutSenderNamesMapBytes];
            Assert.That(Win32SpoutDx11TextureSink.InsertSenderNameIntoRegistryBuffer(reg, "MiyukiCompanion_Primary"), Is.True);
            Assert.That(Win32SpoutDx11TextureSink.InsertSenderNameIntoRegistryBuffer(reg, "MiyukiCompanion_Primary"), Is.True);
            Assert.That(Win32SpoutDx11TextureSink.InsertSenderNameIntoRegistryBuffer(reg, "MiyukiCompanion_CloseUp"), Is.True);
            Assert.That(Win32SpoutDx11TextureSink.FindFirstSenderNameInRegistryBuffer(reg), Is.EqualTo("MiyukiCompanion_Primary"));
            Assert.That(Win32SpoutDx11TextureSink.RemoveSenderNameFromRegistryBuffer(reg, "MiyukiCompanion_Primary"), Is.True);
            Assert.That(Win32SpoutDx11TextureSink.FindFirstSenderNameInRegistryBuffer(reg), Is.EqualTo("MiyukiCompanion_CloseUp"));
            Assert.That(Win32SpoutDx11TextureSink.RemoveSenderNameFromRegistryBuffer(reg, "MiyukiCompanion_Primary"), Is.False);
            Assert.That(Win32SpoutDx11TextureSink.RemoveSenderNameFromRegistryBuffer(reg, "MiyukiCompanion_CloseUp"), Is.True);
            Assert.That(Win32SpoutDx11TextureSink.FindFirstSenderNameInRegistryBuffer(reg), Is.EqualTo(string.Empty));

            // Linear-space DXGI typeless/sRGB normalization to Spout2-compatible UNORM formats
            Assert.That(Win32SpoutDx11TextureSink.NormalizeDxgiFormatForSpout(Win32SpoutDx11TextureSink.DxgiFormatR8G8B8A8Typeless), Is.EqualTo(28u));
            Assert.That(Win32SpoutDx11TextureSink.NormalizeDxgiFormatForSpout(Win32SpoutDx11TextureSink.DxgiFormatR8G8B8A8UnormSrgb), Is.EqualTo(28u));
            Assert.That(Win32SpoutDx11TextureSink.NormalizeDxgiFormatForSpout(Win32SpoutDx11TextureSink.DxgiFormatB8G8R8A8Typeless), Is.EqualTo(87u));
            Assert.That(Win32SpoutDx11TextureSink.NormalizeDxgiFormatForSpout(Win32SpoutDx11TextureSink.DxgiFormatB8G8R8A8UnormSrgb), Is.EqualTo(87u));
        }

        [Test]
        public void VirtualCamera2_ZeroCopySpoutFastPath_DualCam_And_SeamlessLoopbackFallback()
        {
            var primarySink = new FakeTextureSink();
            var closeupSink = new FakeTextureSink();
            var bus = new CompanionEventBus();

            using var svc = new VirtualCameraOutputService(
                bridge: null,
                eventBus: bus,
                secondarySinkOverride: null,
                frameCaptureOverride: null,
                probeOverride: () => new VirtualCameraBridgeProbeResult { Available = false, Detail = "Loopback Ready" },
                primaryTextureSinkOverride: primarySink,
                closeupTextureSinkOverride: closeupSink,
                ownsTextureSinks: true);

            svc.SetResolutionPreset("4K60");
            Assert.That(svc.Config.Width, Is.EqualTo(3840));
            Assert.That(svc.Config.Height, Is.EqualTo(2160));
            Assert.That(svc.Config.TargetFps, Is.EqualTo(60));

            svc.SetBackgroundMode(CleanCaptureBackgroundMode.TransparentAlpha);
            svc.SetDualCameraCloseup(true);

            Assert.That(svc.Start(probeDeviceBridge: false), Is.True);
            Assert.That(svc.Status.ZeroCopySpoutActive, Is.True);
            Assert.That(svc.Status.DualCameraActive, Is.True);
            Assert.That(svc.ZeroCopySpoutFramesPublished, Is.EqualTo(1));
            Assert.That(svc.AsyncReadbackFramesPublished, Is.EqualTo(0), "Zero-copy fast path must skip CPU GPU readback!");
            Assert.That(primarySink.LastWidth, Is.EqualTo(3840));
            Assert.That(primarySink.LastHeight, Is.EqualTo(2160));
            Assert.That(primarySink.LastStraightAlpha, Is.True);
            Assert.That(closeupSink.FramesSubmitted, Is.EqualTo(1));
            Assert.That(closeupSink.LastWidth, Is.EqualTo(1280));
            Assert.That(closeupSink.LastHeight, Is.EqualTo(720));

            // Advance 2 frames at 60 FPS -> Spout2 advances without triggering CPU readback
            svc.Tick(0.020f);
            svc.Tick(0.020f);
            Assert.That(svc.ZeroCopySpoutFramesPublished, Is.EqualTo(3));
            Assert.That(svc.AsyncReadbackFramesPublished, Is.EqualTo(0));

            // Toggling PreferZeroCopySpout in-place must preserve loopback port & auth token
            int initialPort = svc.Status.Port;
            string initialToken = svc.Status.AuthToken;
            svc.SetPreferZeroCopySpout(false);
            Assert.That(svc.Status.ZeroCopySpoutActive, Is.False);
            Assert.That(svc.Status.Port, Is.EqualTo(initialPort));
            Assert.That(svc.Status.AuthToken, Is.EqualTo(initialToken));
            svc.SetPreferZeroCopySpout(true);
            Assert.That(svc.Status.ZeroCopySpoutActive, Is.True);
            Assert.That(svc.Status.Port, Is.EqualTo(initialPort));
            Assert.That(svc.Status.AuthToken, Is.EqualTo(initialToken));

            // Simulate runtime DX11/Spout2 failure -> seamless automatic fallback to Loopback MJPEG
            primarySink.FailNextPublish = true;
            svc.Tick(0.020f);
            Assert.That(svc.Status.ZeroCopySpoutActive, Is.False);
            Assert.That(svc.Status.DualCameraActive, Is.False);
            Assert.That(svc.IsRunning, Is.True, "Loopback MJPEG fallback must keep Virtual Camera running!");
            Assert.That(svc.Status.ObsBrowserSourceUrl, Does.StartWith("http://127.0.0.1:"));

            svc.Stop();
            Assert.That(primarySink.StopCalls, Is.GreaterThanOrEqualTo(1));
            Assert.That(closeupSink.StopCalls, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void AudioStemRouter_MatrixGainMuteSolo_WavExport_And_VirtualCableSink()
        {
            var fakeSink = new FakeAudioStemSink();
            var bus = new CompanionEventBus();
            using var router = new AudioStemRoutingService(fakeSink, bus, sapiFallbackProbe: () => false);

            // Default gain == 1.0 across all 4 stems
            foreach (AudioStemKind kind in Enum.GetValues(typeof(AudioStemKind)))
            {
                Assert.That(router.GetEffectiveGain(kind), Is.EqualTo(1.0f).Within(1e-4f));
            }

            // Mute + Solo matrix rules
            router.SetStemGain(AudioStemKind.Voice, 1.35f);
            Assert.That(router.GetEffectiveGain(AudioStemKind.Voice), Is.EqualTo(1.35f).Within(1e-4f));
            router.SetStemSolo(AudioStemKind.Singing, true);
            Assert.That(router.GetEffectiveGain(AudioStemKind.Singing), Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(router.GetEffectiveGain(AudioStemKind.Voice), Is.EqualTo(0f));
            Assert.That(router.GetEffectiveGain(AudioStemKind.Music), Is.EqualTo(0f));
            router.SetStemSolo(AudioStemKind.Singing, false);
            router.SetStemMuted(AudioStemKind.Music, true);
            Assert.That(router.GetEffectiveGain(AudioStemKind.Music), Is.EqualTo(0f));
            Assert.That(router.GetEffectiveGain(AudioStemKind.Voice), Is.EqualTo(1.35f).Within(1e-4f));

            // Route Voice stem to virtual cable #0 and verify lock-free SPSC ring drain -> sink write
            Assert.That(router.SetStemOutputDevice(AudioStemKind.Voice, 0), Is.True);
            Assert.That(router.IsRoutingActive, Is.True);
            Assert.That(fakeSink.OpenedDevices[AudioStemKind.Voice], Is.EqualTo(0));

            var testPcm = new float[256];
            for (int i = 0; i < testPcm.Length; i++) testPcm[i] = Mathf.Sin(i * 0.1f) * 0.6f;
            router.SubmitStemSamplesFromAudioThread(AudioStemKind.Voice, testPcm, testPcm.Length, 2, 0.6f);
            router.Tick(0.016f);
            Assert.That(fakeSink.WrittenSamples[AudioStemKind.Voice], Is.EqualTo(256));
            Assert.That(router.GetChannelState(AudioStemKind.Voice).PeakLevel01, Is.GreaterThan(0.4f));

            // Unrouted Singing stem drains into valid 16-bit PCM WAV header
            router.SubmitStemSamplesFromAudioThread(AudioStemKind.Singing, testPcm, testPcm.Length, 2, 0.6f);
            byte[] wav = router.ExportBufferedStemWav(AudioStemKind.Singing, 48000, 2);
            Assert.That(wav.Length, Is.EqualTo(44 + testPcm.Length * 2));
            Assert.That(System.Text.Encoding.ASCII.GetString(wav, 0, 4), Is.EqualTo("RIFF"));
            Assert.That(System.Text.Encoding.ASCII.GetString(wav, 8, 4), Is.EqualTo("WAVE"));

            // Pure-managed PCM16 converter clamps NaN / +Inf / out-of-range safely
            var badFloat = new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 2.5f, -2.5f, 0.5f };
            var pcmOut = new byte[badFloat.Length * 2];
            int writtenBytes = Win32AudioStemSink.ConvertFloatInterleavedToPcm16(badFloat, badFloat.Length, pcmOut);
            Assert.That(writtenBytes, Is.EqualTo(12));
            Assert.That(BitConverter.ToInt16(pcmOut, 0), Is.EqualTo(0));
            Assert.That(BitConverter.ToInt16(pcmOut, 2), Is.EqualTo(0));
            Assert.That(BitConverter.ToInt16(pcmOut, 4), Is.EqualTo(0));
            Assert.That(BitConverter.ToInt16(pcmOut, 6), Is.EqualTo(32767));
            Assert.That(BitConverter.ToInt16(pcmOut, 8), Is.EqualTo(-32767));
            Assert.That(Win32AudioStemSink.IsLikelyVirtualCableName("CABLE Input (VB-Audio Virtual Cable)"), Is.True);
            Assert.That(Win32AudioStemSink.IsLikelyVirtualCableName("Speakers (Realtek High Definition)"), Is.False);
        }

        [Test]
        public void VoiceEmitter_BinauralAsmrFilter_ExecutesBefore_AudioStemTap()
        {
            var go = new GameObject("TestMiyukiVoiceEmitter");
            try
            {
                AudioSource src = go.AddComponent<AudioSource>();
                MiyukiBinauralAsmrFilter asmr = go.AddComponent<MiyukiBinauralAsmrFilter>();
                MiyukiAudioStemTap tap = go.AddComponent<MiyukiAudioStemTap>();

                Component[] comps = go.GetComponents<Component>();
                int asmrIdx = Array.IndexOf(comps, asmr);
                int tapIdx = Array.IndexOf(comps, tap);
                Assert.That(asmrIdx, Is.GreaterThan(0));
                Assert.That(tapIdx, Is.GreaterThan(asmrIdx),
                    "MiyukiAudioStemTap MUST be ordered AFTER MiyukiBinauralAsmrFilter so spatial ASMR runs upstream!");

                Assert.That(src, Is.Not.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
