using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DpapiAndBackupTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1763540000000L;
            public DateTime LocalNow => new DateTime(2026, 11, 19, 14, 0, 0);
            public float RealtimeSinceStartup => 1f;
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiM2StorageTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void DpapiCryptoProvider_RoundTripsUtf8AndEmptyBytes_AndRejectsTampering()
        {
            var dpapi = new DpapiCryptoProvider();
            byte[] plain = Encoding.UTF8.GetBytes("Shiba Miyuki 日本語 Secret Payload ❄");

            byte[] cipher = dpapi.Protect(plain);
            Assert.That(cipher.Length, Is.GreaterThan(4));
            Assert.That(Encoding.ASCII.GetString(cipher, 0, 4), Is.EqualTo("MKD1"));
            Assert.That(cipher, Is.Not.EqualTo(plain));

            byte[] decrypted = dpapi.Unprotect(cipher);
            Assert.That(decrypted, Is.EqualTo(plain));

            byte[] emptyCipher = dpapi.Protect(Array.Empty<byte>());
            Assert.That(dpapi.Unprotect(emptyCipher), Is.Empty);

            byte[] tamperedPayload = (byte[])cipher.Clone();
            tamperedPayload[tamperedPayload.Length - 3] ^= 0x5A;
            Assert.Throws<CryptographicException>(() => dpapi.Unprotect(tamperedPayload));

            byte[] tamperedHeader = (byte[])cipher.Clone();
            tamperedHeader[0] = (byte)'X';
            Assert.Throws<CryptographicException>(() => dpapi.Unprotect(tamperedHeader));

            Assert.Throws<CryptographicException>(() => dpapi.Unprotect(new byte[] { (byte)'M', (byte)'K', (byte)'D' }));
        }

        [Test]
        public void DesktopStateRepository_SeedsOncePersistsAtomicallyAndQuarantinesCorruptStores()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var addedMessages = new List<ChatMessageDto>();
            int settingsEvents = 0;
            int taskEvents = 0;
            bus.Subscribe<ChatMessageAddedEvent>(e => addedMessages.Add(e.Message));
            bus.Subscribe<SettingsUpdatedEvent>(_ => settingsEvents++);
            bus.Subscribe<TasksAndRemindersUpdatedEvent>(_ => taskEvents++);

            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);

            // First load seeds defaults
            IReadOnlyList<ChatMessageDto> initialChat = repo.LoadChatHistory();
            IReadOnlyList<string> initialMemories = repo.LoadPinnedMemories();
            Assert.That(initialChat.Count, Is.EqualTo(1));
            Assert.That(initialMemories.Count, Is.GreaterThanOrEqualTo(1));

            // Explicit clear does not re-seed on subsequent load
            repo.SaveChatHistory(Array.Empty<ChatMessageDto>());
            repo.SavePinnedMemories(Array.Empty<string>());
            Assert.That(repo.LoadChatHistory(), Is.Empty);
            Assert.That(repo.LoadPinnedMemories(), Is.Empty);

            // Settings & tasks persist encrypted
            var settings = new CompanionSettingsDto { characterName = "Miyuki-Desktop", temperature = 0.8f };
            var desktop = new DesktopSettingsDto { windowMode = "Studio", scale = 1.25f, lmStudioUrl = "http://localhost:1234" };
            var tasks = new TasksAndRemindersStateDto
            {
                todos = new List<TodoItemDto> { new TodoItemDto { id = "t1", title = "Review PR", completed = false, createdAtMs = 100 } },
                reminders = new List<CompanionReminderDto> { new CompanionReminderDto { id = "r1", title = "Stretch", dueAtMs = 2000, repeatIntervalMinutes = 30, enabled = true } }
            };

            repo.SaveCompanionSettings(settings);
            repo.SaveDesktopSettings(desktop);
            repo.SaveTasksAndReminders(tasks);
            repo.AppendChatMessage(new ChatMessageDto
            {
                id = "m1",
                role = "USER",
                text = "Hello!",
                emotion = "happy",
                gesture = "Wave",
                timestampMs = 500
            });

            var reloadedRepo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock);
            Assert.That(reloadedRepo.LoadCompanionSettings().characterName, Is.EqualTo("Miyuki-Desktop"));
            Assert.That(reloadedRepo.LoadDesktopSettings().windowMode, Is.EqualTo("Studio"));
            Assert.That(reloadedRepo.LoadDesktopSettings().scale, Is.EqualTo(1.25f).Within(0.001f));
            Assert.That(reloadedRepo.LoadTasksAndReminders().todos.Count, Is.EqualTo(1));
            Assert.That(reloadedRepo.LoadChatHistory().Count, Is.EqualTo(1));
            Assert.That(addedMessages.Count, Is.EqualTo(1));
            Assert.That(settingsEvents, Is.EqualTo(2));
            Assert.That(taskEvents, Is.EqualTo(1));
            Assert.That(Directory.GetFiles(_tempDir, "*.tmp.*"), Is.Empty);

            // Corrupt settings.dat and verify quarantine recovery
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Quarantined corrupt store"));
            File.WriteAllBytes(Path.Combine(_tempDir, DesktopStateRepository.CompanionSettingsFileName), new byte[] { 1, 2, 3, 4, 5, 6 });
            CompanionSettingsDto recovered = reloadedRepo.LoadCompanionSettings();

            Assert.That(recovered.characterName, Is.EqualTo("Miyuki"));
            Assert.That(Directory.GetFiles(_tempDir, "settings.dat.corrupt.*").Length, Is.EqualTo(1));
        }

        [Test]
        public void CompanionBackupSerializer_SupportsAndroidSchemaSanitizesAndEnforces5MbLimit()
        {
            const string androidExportJson =
                "{\n" +
                "  \"exportedAtMs\": 1763500000000,\n" +
                "  \"settings\": {\n" +
                "    \"characterName\": \"  Miyuki  \",\n" +
                "    \"temperature\": 0.65,\n" +
                "    \"topK\": 20,\n" +
                "    \"maxOutputTokens\": 256,\n" +
                "    \"bodyProportions\": { \"bustSize\": 0.2 }\n" +
                "  },\n" +
                "  \"pinnedMemories\": [\"Loves matcha\", \"  \"],\n" +
                "  \"chatHistory\": [\n" +
                "    {\n" +
                "      \"id\": \"c1\",\n" +
                "      \"role\": \"ASSISTANT\",\n" +
                "      \"text\": \"Welcome back!\",\n" +
                "      \"emotion\": \"HAPPY\",\n" +
                "      \"gesture\": \"headpat_react\",\n" +
                "      \"isStreaming\": false,\n" +
                "      \"tokensPerSec\": null\n" +
                "    }\n" +
                "  ]\n" +
                "}";

            Assert.That(
                CompanionBackupSerializer.TryImportJson(androidExportJson, out CompanionBackupBundleDto androidBundle, out string androidErr),
                Is.True,
                androidErr);
            Assert.That(androidBundle.settings.characterName, Is.EqualTo("Miyuki"));
            Assert.That(androidBundle.desktopSettings.lmStudioUrl, Is.EqualTo(DesktopSettingsDto.DefaultLmStudioUrl));
            Assert.That(androidBundle.desktopSettings.launchOnStartup, Is.False);
            Assert.That(androidBundle.pinnedMemories, Is.EqualTo(new[] { "Loves matcha" }));
            Assert.That(androidBundle.chatHistory[0].emotion, Is.EqualTo("happy"));
            Assert.That(androidBundle.chatHistory[0].gesture, Is.EqualTo("Headpat_React"));

            // > 5 MB rejection
            string oversizedJson = "{\"pinnedMemories\":[\"" + new string('a', CompanionBackupSerializer.MaxBackupUtf8Bytes + 32) + "\"]}";
            Assert.That(CompanionBackupSerializer.TryImportJson(oversizedJson, out _, out string sizeErr), Is.False);
            Assert.That(sizeErr, Does.Contain("exceeds"));

            // Malicious / NaN / Infinity / out-of-range / SSRF URL sanitization
            const string hostileJson =
                "{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"settings\": {\n" +
                "    \"temperature\": NaN,\n" +
                "    \"topK\": 999,\n" +
                "    \"maxOutputTokens\": 10,\n" +
                "    \"speechRate\": 1e50,\n" +
                "    \"speechPitch\": -Infinity,\n" +
                "    \"bodyProportions\": { \"bustSize\": 9.5, \"waistSlim\": -2.0, \"hipWidth\": \"NaN\", \"thighFull\": 0.5 }\n" +
                "  },\n" +
                "  \"desktopSettings\": {\n" +
                "    \"windowMode\": \"Hacked\",\n" +
                "    \"scale\": 99.0,\n" +
                "    \"lmStudioUrl\": \"https://evil.example.com/steal\",\n" +
                "    \"neuralTtsUrl\": \"http://169.254.169.254/latest/meta-data\",\n" +
                "    \"pomodoroWorkMinutes\": 500\n" +
                "  },\n" +
                "  \"chatHistory\": [\n" +
                "    { \"id\": \"m1\", \"role\": \"ADMIN\", \"text\": \"spoof\", \"emotion\": \"rage\", \"gesture\": \"Fly\" }\n" +
                "  ]\n" +
                "}";

            Assert.That(
                CompanionBackupSerializer.TryImportJson(hostileJson, out CompanionBackupBundleDto clean, out string hostileErr),
                Is.True,
                hostileErr);

            Assert.That(clean.settings.temperature, Is.EqualTo(0.65f).Within(0.001f));
            Assert.That(clean.settings.topK, Is.EqualTo(100));
            Assert.That(clean.settings.maxOutputTokens, Is.EqualTo(32));
            Assert.That(clean.settings.speechRate, Is.EqualTo(1.04f).Within(0.001f));
            Assert.That(clean.settings.speechPitch, Is.EqualTo(1.10f).Within(0.001f));
            Assert.That(clean.settings.bodyProportions.bustSize, Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(clean.settings.bodyProportions.waistSlim, Is.EqualTo(0f).Within(0.001f));
            Assert.That(clean.settings.bodyProportions.hipWidth, Is.EqualTo(0f).Within(0.001f));
            Assert.That(clean.desktopSettings.windowMode, Is.EqualTo("Overlay"));
            Assert.That(clean.desktopSettings.scale, Is.EqualTo(1.60f).Within(0.001f));
            Assert.That(clean.desktopSettings.lmStudioUrl, Is.EqualTo(DesktopSettingsDto.DefaultLmStudioUrl));
            Assert.That(clean.desktopSettings.neuralTtsUrl, Is.EqualTo(DesktopSettingsDto.DefaultNeuralTtsUrl));
            Assert.That(clean.desktopSettings.pomodoroWorkMinutes, Is.EqualTo(120));
            Assert.That(clean.chatHistory[0].role, Is.EqualTo("USER"));
            Assert.That(clean.chatHistory[0].emotion, Is.EqualTo("neutral"));
            Assert.That(clean.chatHistory[0].gesture, Is.EqualTo("Idle"));

            // Export round-trip preserves valid loopback URL
            clean.desktopSettings.lmStudioUrl = "http://[::1]:1234";
            string exported = CompanionBackupSerializer.ExportJson(clean);
            Assert.That(CompanionBackupSerializer.TryImportJson(exported, out CompanionBackupBundleDto roundTripped, out _), Is.True);
            Assert.That(roundTripped.desktopSettings.lmStudioUrl, Is.EqualTo("http://[::1]:1234"));
        }

        [Test]
        public void CompanionBackupSerializer_EnforcesCollectionCaps()
        {
            var bundle = new CompanionBackupBundleDto();
            for (int i = 0; i < 250; i++)
            {
                bundle.chatHistory.Add(new ChatMessageDto { id = $"m{i}", role = "USER", text = $"msg {i}" });
            }
            for (int i = 0; i < 80; i++) bundle.pinnedMemories.Add($"mem {i}");
            for (int i = 0; i < 50; i++) bundle.todos.Add(new TodoItemDto { id = $"t{i}", title = $"todo {i}" });
            for (int i = 0; i < 40; i++) bundle.reminders.Add(new CompanionReminderDto { id = $"r{i}", title = $"rem {i}" });

            string json = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto capped, out _), Is.True);

            Assert.That(capped.chatHistory.Count, Is.EqualTo(CompanionBackupSerializer.MaxChatMessages));
            Assert.That(capped.chatHistory[0].id, Is.EqualTo("m50"));
            Assert.That(capped.pinnedMemories.Count, Is.EqualTo(CompanionBackupSerializer.MaxPinnedMemories));
            Assert.That(capped.todos.Count, Is.EqualTo(CompanionBackupSerializer.MaxTodos));
            Assert.That(capped.reminders.Count, Is.EqualTo(CompanionBackupSerializer.MaxReminders));
        }

        [Test]
        public void CompanionBackupSerializer_SanitizesAndRoundTripsInteractionLiveliness()
        {
            var bundle = new CompanionBackupBundleDto();
            bundle.settings.interactionLiveliness = "EXPRESSIVE";
            string json = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out string err), Is.True, err);
            Assert.That(imported.settings.interactionLiveliness, Is.EqualTo("expressive"));

            bundle.settings.interactionLiveliness = "hyper_bogus_mode";
            string badJson = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(badJson, out CompanionBackupBundleDto sanitized, out _), Is.True);
            Assert.That(sanitized.settings.interactionLiveliness, Is.EqualTo("natural"));
        }

        [Test]
        public void CompanionBackupSerializer_NormalizesEnvironmentPresetAndRejectsInvalidSchemaVersion()
        {
            var bundle = new CompanionBackupBundleDto();
            bundle.settings.environmentPreset = "sunset-warmth";
            string json = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out string err), Is.True, err);
            Assert.That(imported.settings.environmentPreset, Is.EqualTo("Sunset Warmth"));

            CompanionSettingsDto badEnv = CompanionBackupSerializer.SanitizeCompanionSettings(
                new CompanionSettingsDto { environmentPreset = "Volcano Lair" });
            Assert.That(badEnv.environmentPreset, Is.EqualTo("Studio Dark"));

            string[] invalidBundles =
            {
                "{}",
                "{\"schemaVersion\": 0, \"settings\": {}}",
                "{\"schemaVersion\": -1, \"settings\": {}}",
                "{\"schemaVersion\": 3, \"settings\": {}}",
                "{\"schemaVersion\": \"2\", \"settings\": {}}",
                "{\"schemaVersion\": null, \"settings\": {}}"
            };
            foreach (string bad in invalidBundles)
            {
                Assert.That(
                    CompanionBackupSerializer.TryImportJson(bad, out _, out string badErr),
                    Is.False,
                    $"Expected rejection for payload: {bad}");
                Assert.That(badErr, Is.Not.Empty);
            }
        }
    }
}
