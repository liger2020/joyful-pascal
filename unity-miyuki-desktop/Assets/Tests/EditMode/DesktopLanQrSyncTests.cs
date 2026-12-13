using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopLanQrSyncTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1765200000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 11, 14, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 1f;
        }

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, 1280, 720);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => new Vector2Int(640, 360);
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = 640; cy = 360; cw = 1280; ch = 720; return true; }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() => true;
            public void UnregisterSummonHotkey() { }
            public bool RegisterPushToTalkHotkey() => true;
            public void UnregisterPushToTalkHotkey() { }
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() { }
        }

        private sealed class FakeVoiceProvider : Voice.IVoiceProvider
        {
            public bool IsSpeaking => false;
            public string ActiveVoiceName => "StubVoice";
            public void Speak(string text, float rate, float volume) { }
            public void Stop() { }
            public void Dispose() { }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiRound24B_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void LanSyncCrypto_MatchesCrossPlatformGoldenVector_AndRejectsTamperReplayAndExpiry()
        {
            byte[] masterKey = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            byte[] iv = Enumerable.Range(0xA0, 16).Select(i => (byte)i).ToArray();
            const string sessionId = "golden_sid_01";
            const long timestampMs = 1765200000000L;
            const string nonce = "nonce_golden_12345";
            const string plaintext = "{\"hello\":\"miyuki-sync-v2\",\"count\":42}";

            Assert.That(LanSyncCrypto.ToBase64UrlNoPadding(masterKey), Is.EqualTo("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8"));

            LanSyncCrypto.DeriveSubkeys(masterKey, out byte[] encKey, out byte[] macKey);
            Assert.That(Convert.ToBase64String(encKey), Is.EqualTo("Q6b07keVBJnrwVrP7YOxUDo1dsN+XDQuML+OostQ6JQ="));
            Assert.That(Convert.ToBase64String(macKey), Is.EqualTo("DoeK0RIM60jpO2t4GOoKh4lk66hyi7WIUtepg/K73Kk="));

            LanSyncEnvelope env = LanSyncCrypto.EncryptEnvelope(
                masterKey,
                sessionId,
                LanSyncCrypto.DirectionClientToDesktop,
                timestampMs,
                plaintext,
                ivOverride: iv,
                nonceOverride: nonce);

            Assert.That(env.ciphertextB64, Is.EqualTo("ZSk7Wj0fiv21g4L0OWTIibLAOjPhuMs9QXMg5qqV8TK6waIMWJ8jfV5RskZXgTMP"));
            Assert.That(env.macB64, Is.EqualTo("fLFoeAbPJuDTVVUSwJOIz2rfgYWuIeyyXM91a4A9Hjo="));

            string envJson = env.ToJson();
            var seenNonces = new HashSet<string>(StringComparer.Ordinal);

            // Valid decrypt
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(
                    masterKey,
                    sessionId,
                    LanSyncCrypto.DirectionClientToDesktop,
                    envJson,
                    timestampMs + 5000L,
                    out string decrypted,
                    out string err,
                    seenNonces),
                Is.True,
                err);
            Assert.That(decrypted, Is.EqualTo(plaintext));

            // Replay rejection
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(
                    masterKey,
                    sessionId,
                    LanSyncCrypto.DirectionClientToDesktop,
                    envJson,
                    timestampMs + 5000L,
                    out _,
                    out string replayErr,
                    seenNonces),
                Is.False);
            Assert.That(replayErr, Does.Contain("Replay"));

            // Ciphertext tamper rejection
            string tamperedCt = envJson.Replace(env.ciphertextB64, "AA" + env.ciphertextB64.Substring(2));
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, sessionId, LanSyncCrypto.DirectionClientToDesktop, tamperedCt, timestampMs, out _, out _),
                Is.False);

            // IV tamper rejection
            byte[] badIv = (byte[])iv.Clone();
            badIv[0] ^= 0xFF;
            string tamperedIv = envJson.Replace(env.ivB64, Convert.ToBase64String(badIv));
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, sessionId, LanSyncCrypto.DirectionClientToDesktop, tamperedIv, timestampMs, out _, out _),
                Is.False);

            // MAC tamper rejection
            string tamperedMac = envJson.Replace(env.macB64, "AA" + env.macB64.Substring(2));
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, sessionId, LanSyncCrypto.DirectionClientToDesktop, tamperedMac, timestampMs, out _, out _),
                Is.False);

            // Nonce tamper rejection (MAC covers nonce)
            string tamperedNonce = envJson.Replace(nonce, "nonce_tampered_999");
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, sessionId, LanSyncCrypto.DirectionClientToDesktop, tamperedNonce, timestampMs, out _, out string nonceTamperErr),
                Is.False);
            Assert.That(nonceTamperErr, Does.Contain("MAC"));

            // Session ID mismatch & direction mismatch
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, "wrong_sid", LanSyncCrypto.DirectionClientToDesktop, envJson, timestampMs, out _, out _),
                Is.False);
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, sessionId, LanSyncCrypto.DirectionDesktopToClient, envJson, timestampMs, out _, out _),
                Is.False);

            // Timestamp skew rejection (> 5 min)
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, sessionId, LanSyncCrypto.DirectionClientToDesktop, envJson, timestampMs + 400_000L, out _, out _),
                Is.False);

            // 64-bit integer truncation bypass rejection ("v": 4294967298 == (1L << 32) + 2)
            string overflowVersion = envJson.Replace("\"v\":2", "\"v\":4294967298");
            Assert.That(
                LanSyncCrypto.TryDecryptEnvelope(masterKey, sessionId, LanSyncCrypto.DirectionClientToDesktop, overflowVersion, timestampMs, out _, out _),
                Is.False);
        }

        [Test]
        public void LanIpValidator_AndPairingUri_EnforcePrivateLanOnly()
        {
            string[] allowed = { "192.168.1.42", "10.0.0.5", "172.16.5.4", "172.31.255.1", "127.0.0.1", "::1", "[::1]", "fc00::1", "fd12:3456::1" };
            foreach (string ip in allowed)
            {
                Assert.That(LanIpValidator.IsAllowedPrivateLanOrLoopback(ip), Is.True, $"Expected allowed IP: {ip}");
            }

            string[] denied = { "8.8.8.8", "1.1.1.1", "169.254.169.254", "172.15.0.1", "172.32.0.1", "0.0.0.0", "224.0.0.1", "fe80::1", "example.com", "localhost", "127.1", "", "192.168.01.1" };
            foreach (string bad in denied)
            {
                Assert.That(LanIpValidator.IsAllowedPrivateLanOrLoopback(bad), Is.False, $"Expected denied host: {bad}");
            }

            byte[] key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            string uri = LanSyncPairingUri.Build("192.168.1.42", 54321, "sid_abc123", key, 1765200300000L);
            Assert.That(LanSyncPairingUri.TryParse(uri, 1765200000000L, out LanSyncPairingUri parsed, out string err), Is.True, err);
            Assert.That(parsed.Host, Is.EqualTo("192.168.1.42"));
            Assert.That(parsed.Port, Is.EqualTo(54321));
            Assert.That(parsed.SessionId, Is.EqualTo("sid_abc123"));
            Assert.That(parsed.MasterKey, Is.EqualTo(key));

            // Expired URI rejected
            Assert.That(LanSyncPairingUri.TryParse(uri, 1765200400000L, out _, out _), Is.False);

            // Public IP URI rejected
            string evilUri = uri.Replace("192.168.1.42", "8.8.8.8");
            Assert.That(LanSyncPairingUri.TryParse(evilUri, 1765200000000L, out _, out _), Is.False);
        }

        [Test]
        public void QrMatrixEncoder_GeneratesValidModulesAndSharpTexture2D()
        {
            byte[] key = Enumerable.Range(0, 32).Select(i => (byte)(i * 3)).ToArray();
            string uri = LanSyncPairingUri.Build("192.168.1.42", 51234, "abcdef0123456789", key, 1765200300000L);

            bool[,] modules = QrMatrixEncoder.EncodeUtf8(uri, out int version);
            Assert.That(version, Is.GreaterThanOrEqualTo(4).And.LessThanOrEqualTo(12));
            int size = version * 4 + 17;
            Assert.That(modules.GetLength(0), Is.EqualTo(size));
            Assert.That(modules.GetLength(1), Is.EqualTo(size));

            // Verify top-left, top-right, bottom-left 7x7 finder centers & dark module
            Assert.That(modules[3, 3], Is.True);
            Assert.That(modules[1, 1], Is.False);
            Assert.That(modules[3, size - 4], Is.True);
            Assert.That(modules[size - 4, 3], Is.True);
            Assert.That(modules[size - 8, 8], Is.True);
            // Timing pattern alternating on row 6
            Assert.That(modules[6, 8], Is.True);
            Assert.That(modules[6, 9], Is.False);

            Texture2D tex = QrMatrixEncoder.RenderToTexture2D(modules, pixelsPerModule: 6, quietZone: 4);
            _created.Add(tex);
            Assert.That(tex.filterMode, Is.EqualTo(FilterMode.Point));
            int expectedPx = (size + 8) * 6;
            Assert.That(tex.width, Is.EqualTo(expectedPx));
            Assert.That(tex.height, Is.EqualTo(expectedPx));
            // Quiet zone corner pixel must be pure white
            Color32 corner = tex.GetPixel(0, 0);
            Assert.That(corner.r, Is.EqualTo(255));
            Assert.That(corner.g, Is.EqualTo(255));
            Assert.That(corner.b, Is.EqualTo(255));
        }

        [Test]
        public void LanSyncMergeEngine_MergesIdempotently_PreservesDesktopModel_AndAcceptsTopLevelFocusHistory()
        {
            var local = new CompanionBackupBundleDto
            {
                exportedAtMs = 1000L,
                settings = new CompanionSettingsDto
                {
                    characterName = "Miyuki",
                    activeModelSource = "C:/Custom/my_desktop_avatar.vrm",
                    backdropPreset = "Anime Room",
                    workPeriod = "Morning"
                },
                desktopSettings = new DesktopSettingsDto
                {
                    totalFocusMinutes = 40,
                    totalFocusSessions = 2,
                    todayFocusMinutes = 40,
                    lastFocusDateIso = "2026-12-10",
                    dailyFocusHistory = new List<DailyFocusBucketDto>
                    {
                        new DailyFocusBucketDto { dateIso = "2026-12-10", focusMinutes = 40, sessions = 2 }
                    }
                },
                memoryBlocks = new List<MemoryBlockDto>
                {
                    new MemoryBlockDto { id = "mem1", category = "Preferences", content = "Likes green tea", updatedAtMs = 500L, isPinned = false }
                },
                chatHistory = new List<ChatMessageDto>
                {
                    new ChatMessageDto { id = "c1", role = "USER", text = "Hello from Desktop", timestampMs = 100L }
                }
            };

            // Simulate Android JSON payload with top-level dailyFocusHistory and newer exportedAtMs
            const string androidJson =
                "{\n" +
                "  \"schemaVersion\": 2,\n" +
                "  \"exportedAtMs\": 2000,\n" +
                "  \"settings\": {\n" +
                "    \"characterName\": \"Miyuki-Mobile\",\n" +
                "    \"activeModelSource\": \"shiba_miyuki_v2_mobile.vrm\",\n" +
                "    \"weatherPreset\": \"LightRain\",\n" +
                "    \"workPeriod\": \"Sunset\"\n" +
                "  },\n" +
                "  \"memoryBlocks\": [\n" +
                "    {\"id\":\"mem1\",\"category\":\"Preferences\",\"content\":\"Likes green tea and jazz\",\"updatedAtMs\":1500,\"isPinned\":true},\n" +
                "    {\"id\":\"mem2\",\"category\":\"Projects\",\"content\":\"Testing LAN sync\",\"updatedAtMs\":1600,\"isPinned\":true}\n" +
                "  ],\n" +
                "  \"chatHistory\": [\n" +
                "    {\"id\":\"c1\",\"role\":\"USER\",\"text\":\"Hello from Desktop\",\"timestampMs\":100},\n" +
                "    {\"id\":\"c2\",\"role\":\"ASSISTANT\",\"text\":\"Hello from Android!\",\"timestampMs\":200,\"tokensPerSec\":18.5}\n" +
                "  ],\n" +
                "  \"dailyFocusHistory\": [\n" +
                "    {\"dateIso\":\"2026-12-10\",\"focusMinutes\":40,\"sessions\":2},\n" +
                "    {\"dateIso\":\"2026-12-11\",\"focusMinutes\":55,\"sessions\":3}\n" +
                "  ]\n" +
                "}";

            Assert.That(CompanionBackupSerializer.TryImportJson(androidJson, out CompanionBackupBundleDto remote, out string impErr), Is.True, impErr);
            Assert.That(remote.desktopSettings.dailyFocusHistory.Count, Is.EqualTo(2));
            Assert.That(remote.settings.weatherPreset, Is.EqualTo("Light Rain"));

            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(local, remote, out LanSyncMergeReport report);
            Assert.That(report.AdoptedRemoteSettings, Is.True);
            Assert.That(merged.settings.characterName, Is.EqualTo("Miyuki-Mobile"));
            Assert.That(merged.settings.activeModelSource, Is.EqualTo("C:/Custom/my_desktop_avatar.vrm"), "Desktop VRM path must never be overwritten by Android model");
            Assert.That(merged.settings.backdropPreset, Is.EqualTo("Anime Room"));
            Assert.That(merged.memoryBlocks.Count, Is.EqualTo(2));
            Assert.That(merged.memoryBlocks.First(m => m.id == "mem1").content, Is.EqualTo("Likes green tea and jazz"));
            Assert.That(merged.memoryBlocks.First(m => m.id == "mem1").isPinned, Is.True);
            Assert.That(merged.chatHistory.Count, Is.EqualTo(2));

            // Focus buckets must NEVER double count on 2026-12-10 (40 max 40 == 40)
            var dec10 = merged.desktopSettings.dailyFocusHistory.First(b => b.dateIso == "2026-12-10");
            var dec11 = merged.desktopSettings.dailyFocusHistory.First(b => b.dateIso == "2026-12-11");
            Assert.That(dec10.focusMinutes, Is.EqualTo(40));
            Assert.That(dec10.sessions, Is.EqualTo(2));
            Assert.That(dec11.focusMinutes, Is.EqualTo(55));
            Assert.That(merged.desktopSettings.totalFocusMinutes, Is.EqualTo(95));
            Assert.That(merged.desktopSettings.totalFocusSessions, Is.EqualTo(5));
            Assert.That(merged.desktopSettings.todayFocusMinutes, Is.EqualTo(55));

            // Merging again with identical remote must be 100% idempotent
            CompanionBackupBundleDto mergedAgain = LanSyncMergeEngine.MergeBundles(merged, remote, out _);
            Assert.That(mergedAgain.desktopSettings.totalFocusMinutes, Is.EqualTo(95));
            Assert.That(mergedAgain.memoryBlocks.Count, Is.EqualTo(2));
            Assert.That(mergedAgain.chatHistory.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task LanQrSyncService_LiveLoopbackRoundTrip_AndModuleCountAndUiBounds()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            repo.SaveMemoryBlocks(new[]
            {
                new MemoryBlockDto { id = "desk_m1", category = "Identity", content = "Desktop user Sora", updatedAtMs = 1000L, isPinned = true }
            });

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var syncSvc = new LanQrSyncService();
            syncSvc.Initialize(ctx);
            Assert.That(syncSvc.IsListening, Is.False, "Service must stay idle with zero sockets until started");

            try
            {
                LanSyncSession session = syncSvc.StartPairingSession(
                    ttlSeconds: 300,
                    bindAddressOverride: IPAddress.Loopback,
                    advertisedHostOverride: "127.0.0.1");
                Assert.That(syncSvc.IsListening, Is.True);
                Assert.That(syncSvc.QrTexture, Is.Not.Null);
                Assert.That(LanSyncPairingUri.TryParse(session.PairingUri, clock.UtcNowMs, out LanSyncPairingUri parsedUri, out _), Is.True);

                // Client sends encrypted bundle over TCP
                var clientBundle = new CompanionBackupBundleDto
                {
                    exportedAtMs = clock.UtcNowMs + 100L,
                    memoryBlocks = new List<MemoryBlockDto>
                    {
                        new MemoryBlockDto { id = "mob_m1", category = "Projects", content = "Android sync test", updatedAtMs = 1200L, isPinned = true }
                    },
                    chatHistory = new List<ChatMessageDto>
                    {
                        new ChatMessageDto { id = "mob_c1", role = "USER", text = "Synced from phone", timestampMs = 500L }
                    }
                };
                string clientJson = CompanionBackupSerializer.ExportJson(clientBundle, prettyPrint: false);
                LanSyncEnvelope reqEnv = LanSyncCrypto.EncryptEnvelope(
                    parsedUri.MasterKey,
                    parsedUri.SessionId,
                    LanSyncCrypto.DirectionClientToDesktop,
                    clock.UtcNowMs,
                    clientJson);

                using (var tcp = new TcpClient())
                {
                    await tcp.ConnectAsync(IPAddress.Loopback, parsedUri.Port);
                    using NetworkStream stream = tcp.GetStream();
                    await LanSyncCrypto.WriteFramedUtf8Async(stream, reqEnv.ToJson(), CancellationToken.None);
                    string replyEnvJson = await LanSyncCrypto.ReadFramedUtf8Async(stream, CancellationToken.None);

                    Assert.That(
                        LanSyncCrypto.TryDecryptEnvelope(
                            parsedUri.MasterKey,
                            parsedUri.SessionId,
                            LanSyncCrypto.DirectionDesktopToClient,
                            replyEnvJson,
                            clock.UtcNowMs,
                            out string replyPlain,
                            out string replyErr),
                        Is.True,
                        replyErr);

                    Assert.That(CompanionBackupSerializer.TryImportJson(replyPlain, out CompanionBackupBundleDto replyBundle, out _), Is.True);
                    Assert.That(replyBundle.memoryBlocks.Any(b => b.id == "desk_m1"), Is.True);
                    Assert.That(replyBundle.memoryBlocks.Any(b => b.id == "mob_m1"), Is.True);
                    Assert.That(replyBundle.chatHistory.Any(c => c.id == "mob_c1"), Is.True);
                }

                // Tick drains main-thread status/events
                syncSvc.Tick(0.016f);
                Assert.That(syncSvc.CompletedSyncCount, Is.EqualTo(1));
                Assert.That(repo.LoadMemoryBlocks().Any(b => b.id == "mob_m1"), Is.True);

                // Encrypted offline file export/import round-trip
                string encFile = Path.Combine(_tempDir, "sync_export.msync");
                byte[] fileKey = Enumerable.Range(10, 32).Select(i => (byte)i).ToArray();
                Assert.That(syncSvc.ExportEncryptedSyncFile(encFile, fileKey, out string expErr), Is.True, expErr);
                Assert.That(syncSvc.ImportEncryptedSyncFile(encFile, fileKey, out _, out string impErr), Is.True, impErr);

                syncSvc.StopPairingSession();
                Assert.That(syncSvc.IsListening, Is.False);
            }
            finally
            {
                syncSvc.Dispose();
            }

            // Verify unified app.Modules.Count == 15 invariant & UI bounds
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = Path.Combine(_tempDir, "AppRoot");
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();

            var appGo = new GameObject("TestApp24B");
            _created.Add(appGo);
            var app = appGo.AddComponent<DesktopCompanionApp>();
            app.InitializeApp();
            try
            {
                Assert.That(app.Modules.Count, Is.EqualTo(15));
                Assert.That(app.GetModule<LanQrSyncService>(), Is.SameAs(app.LanQrSyncService));
                Assert.That(app.LanQrSyncService, Is.Not.Null);

                DesktopUiView view = app.CompanionUi.View;
                Assert.That(view.HoverDockRect.sizeDelta.x, Is.LessThanOrEqualTo(440f));
                Assert.That(view.LanSyncModalRect, Is.Not.Null);
                Assert.That(view.LanSyncModalRect.sizeDelta.x, Is.LessThanOrEqualTo(412f));
                Assert.That(view.LanSyncModalRect.sizeDelta.y, Is.LessThanOrEqualTo(456f));

                app.CompanionUi.OpenLanSyncModal();
                Assert.That(view.LanSyncModalRoot.activeSelf, Is.True);
            }
            finally
            {
                app.ShutdownApp();
            }

            // Verify zero DllImport in UI/*.cs
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            foreach (string file in Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories))
            {
                Assert.That(File.ReadAllText(file), Does.Not.Contain("DllImport"), file);
            }
        }

        [Test]
        public async Task LanQrSyncService_AbortsStalledClientTimeout_AndEnforcesConcurrentClientGate()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var syncSvc = new LanQrSyncService
            {
                ClientIoTimeoutMsOverride = 250
            };
            syncSvc.Initialize(ctx);

            var stalledClients = new List<TcpClient>();
            try
            {
                LanSyncSession session = syncSvc.StartPairingSession(
                    ttlSeconds: 300,
                    bindAddressOverride: IPAddress.Loopback,
                    advertisedHostOverride: "127.0.0.1");
                Assert.That(LanSyncPairingUri.TryParse(session.PairingUri, clock.UtcNowMs, out LanSyncPairingUri parsedUri, out _), Is.True);

                // Saturate MaxConcurrentClients (4) with silent stalled sockets that never send bytes
                for (int i = 0; i < LanQrSyncService.MaxConcurrentClients; i++)
                {
                    var tcp = new TcpClient();
                    await tcp.ConnectAsync(IPAddress.Loopback, parsedUri.Port);
                    stalledClients.Add(tcp);
                }

                // Wait for the 250ms per-client I/O timeout to abort all 4 stalled peers and release the gate
                await Task.Delay(750);

                // A legitimate sync client must now acquire the gate and complete cleanly
                var clientBundle = new CompanionBackupBundleDto
                {
                    exportedAtMs = clock.UtcNowMs + 50L,
                    memoryBlocks = new List<MemoryBlockDto>
                    {
                        new MemoryBlockDto { id = "gate_ok_1", category = "Projects", content = "Recovered after stalled peers", updatedAtMs = 1500L, isPinned = true }
                    }
                };
                string clientJson = CompanionBackupSerializer.ExportJson(clientBundle, prettyPrint: false);
                LanSyncEnvelope reqEnv = LanSyncCrypto.EncryptEnvelope(
                    parsedUri.MasterKey,
                    parsedUri.SessionId,
                    LanSyncCrypto.DirectionClientToDesktop,
                    clock.UtcNowMs,
                    clientJson);

                using (var goodTcp = new TcpClient())
                {
                    await goodTcp.ConnectAsync(IPAddress.Loopback, parsedUri.Port);
                    using NetworkStream stream = goodTcp.GetStream();
                    await LanSyncCrypto.WriteFramedUtf8Async(stream, reqEnv.ToJson(), CancellationToken.None);
                    string replyEnvJson = await LanSyncCrypto.ReadFramedUtf8Async(stream, CancellationToken.None);

                    Assert.That(
                        LanSyncCrypto.TryDecryptEnvelope(
                            parsedUri.MasterKey,
                            parsedUri.SessionId,
                            LanSyncCrypto.DirectionDesktopToClient,
                            replyEnvJson,
                            clock.UtcNowMs,
                            out string replyPlain,
                            out string replyErr),
                        Is.True,
                        replyErr);
                    Assert.That(CompanionBackupSerializer.TryImportJson(replyPlain, out CompanionBackupBundleDto replyBundle, out _), Is.True);
                    Assert.That(replyBundle.memoryBlocks.Any(b => b.id == "gate_ok_1"), Is.True);
                }

                syncSvc.Tick(0.016f);
                Assert.That(syncSvc.CompletedSyncCount, Is.EqualTo(1));
                syncSvc.StopPairingSession();
            }
            finally
            {
                for (int i = 0; i < stalledClients.Count; i++)
                {
                    try { stalledClients[i].Dispose(); } catch { }
                }
                syncSvc.Dispose();
            }
        }
    }
}
