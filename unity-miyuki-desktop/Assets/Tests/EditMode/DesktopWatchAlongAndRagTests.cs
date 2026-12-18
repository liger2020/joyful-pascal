using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopWatchAlongAndRagTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1765600000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 13, 19, 30, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class StubLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState { get; set; } = LlmConnectionState.Connected;
            public string ActiveBackendLabel { get; set; } = "Stub Vision LLM";
            public bool SimulateOfflineFallback { get; set; }
            public string ResponseRawText { get; set; } = "[emotion:happy][gesture:Nod] That scene looks really exciting!";
            public List<LlmChatRequest> ReceivedRequests { get; } = new List<LlmChatRequest>();

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "stub-vlm" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "stub-vlm" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(true);

            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                ct.ThrowIfCancellationRequested();
                ReceivedRequests.Add(request);

                if (SimulateOfflineFallback)
                {
                    const string fallbackMsg = "Local LM Studio is offline at the moment.";
                    onPartialCleanText?.Invoke(fallbackMsg);
                    return Task.FromResult(new LlmChatResponse(
                        $"[emotion:relaxed][gesture:Think] {fallbackMsg}",
                        fallbackMsg,
                        "relaxed",
                        "Think",
                        usedFallback: true,
                        statusNote: "Offline fallback",
                        tokensPerSec: 0f,
                        modelUsed: "offline-miyuki-persona"));
                }

                ParsedCompanionReply parsed = EmotionGestureParser.Parse(ResponseRawText);
                onPartialCleanText?.Invoke(parsed.CleanText);
                return Task.FromResult(new LlmChatResponse(
                    ResponseRawText,
                    parsed.CleanText,
                    parsed.Emotion,
                    parsed.Gesture,
                    usedFallback: false,
                    statusNote: "Stub VLM",
                    tokensPerSec: 28f,
                    modelUsed: "stub-vlm",
                    spokenJapaneseText: parsed.SpokenJapaneseText));
            }
        }

        private sealed class FakeScreenCaptureProvider : IScreenCaptureProvider
        {
            public bool IsSupported => true;
            public string ForegroundTitle { get; set; } = "Episode 12 - Anime Player";
            public ScreenCaptureFrame NextFrame { get; set; }
            public int CaptureCallCount { get; private set; }
            public bool Disposed { get; private set; }

            public string GetForegroundWindowTitle() => ForegroundTitle;

            public ScreenCaptureFrame CaptureFrame(
                ScreenCaptureMode mode = ScreenCaptureMode.ForegroundWindow,
                int maxWidth = 640,
                int maxHeight = 360,
                int jpegQuality = 72)
            {
                CaptureCallCount++;
                return NextFrame ?? new ScreenCaptureFrame
                {
                    Success = true,
                    WindowTitle = ForegroundTitle,
                    ProcessName = "player.exe",
                    Width = 64,
                    Height = 64,
                    ImageBase64Jpeg = "AQIDBA==",
                    LumaGrid8x8 = new float[64],
                    PerceptualHash64 = 0x0F0F0F0F0F0F0F0FUL
                };
            }

            public void Dispose() => Disposed = true;
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiWatchRag_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.ScreenCaptureOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Test]
        public void EncodeArrayToJpg_InBatchmode_SucceedsInRamWithoutGpuLeaks()
        {
            const int width = 64;
            const int height = 36;
            byte[] rgb24 = new byte[width * height * 3];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = (y * width + x) * 3;
                    bool leftHalf = x < width / 2;
                    rgb24[idx] = (byte)(leftHalf ? 220 : 30 + (x % 16) * 4);
                    rgb24[idx + 1] = (byte)(leftHalf ? 180 : 20 + (y % 12) * 5);
                    rgb24[idx + 2] = (byte)(leftHalf ? 240 - y * 2 : 10);
                }
            }

            ScreenFrameMetrics.ComputeLumaAndDHash(rgb24, width, height, out float[] lumaGrid, out ulong dHash);
            Assert.That(lumaGrid, Has.Length.EqualTo(64));
            Assert.That(dHash, Is.Not.EqualTo(0UL));
            Assert.That(WatchAlongVlmService.ComputeFrameChangeScore01(dHash, lumaGrid, dHash, lumaGrid), Is.EqualTo(0f).Within(1e-5f));

            byte[] jpg = ImageConversion.EncodeArrayToJPG(
                rgb24,
                GraphicsFormat.R8G8B8_SRGB,
                (uint)width,
                (uint)height,
                (uint)(width * 3),
                72);

            Assert.That(jpg, Is.Not.Null);
            Assert.That(jpg.Length, Is.GreaterThan(100));
            // JPEG SOI marker: FF D8
            Assert.That(jpg[0], Is.EqualTo(0xFF));
            Assert.That(jpg[1], Is.EqualTo(0xD8));

            // Verify pixel row orientation between EncodeArrayToJPG and Texture2D.LoadImage (y=0 bottom vs top)
            byte[] orientRgb = new byte[16 * 16 * 3];
            for (int y = 0; y < 16; y++)
            {
                bool bottomHalf = y < 8;
                for (int x = 0; x < 16; x++)
                {
                    int idx = (y * 16 + x) * 3;
                    orientRgb[idx] = (byte)(bottomHalf ? 240 : 10);
                    orientRgb[idx + 1] = 10;
                    orientRgb[idx + 2] = (byte)(bottomHalf ? 10 : 240);
                }
            }
            byte[] orientJpg = ImageConversion.EncodeArrayToJPG(
                orientRgb,
                GraphicsFormat.R8G8B8_SRGB,
                16u,
                16u,
                16u * 3u,
                90);
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, mipChain: false);
            _created.Add(tex);
            Assert.That(tex.LoadImage(orientJpg), Is.True);
            Color bottomPx = tex.GetPixel(8, 2);
            Color topPx = tex.GetPixel(8, 13);
            Assert.That(bottomPx.r, Is.GreaterThan(topPx.r), "EncodeArrayToJPG row 0 must map to Texture2D bottom (matching GetDIBits biHeight=+dstH).");
            Assert.That(topPx.b, Is.GreaterThan(bottomPx.b));
        }

        [Test]
        public void WatchAlongPrivacyFilter_BlocksAllSensitiveTitles_AndCaptureWritesZeroFiles()
        {
            string[] sensitiveTitles =
            {
                "1Password Vault",
                "Bitwarden Password Manager",
                "KeePassXC - database.kdbx",
                "New Incognito Tab - Chrome",
                "InPrivate Browsing - Edge",
                "Firefox Private Browsing",
                "Reset Your Password",
                "Sign in to your account",
                "Online Bank Checking",
                "Microsoft Authenticator",
                "Windows Security Prompt"
            };

            foreach (string title in sensitiveTitles)
            {
                Assert.That(WatchAlongPrivacyFilter.IsSensitiveWindowTitle(title), Is.True, $"Expected blocked: {title}");
            }

            Assert.That(WatchAlongPrivacyFilter.IsSensitiveWindowTitle("Visual Studio Code - Program.cs"), Is.False);
            Assert.That(WatchAlongPrivacyFilter.IsSensitiveWindowTitle(string.Empty), Is.False);

            string scratchWatchDir = Path.Combine(_tempDir, "ZeroDiskWatch");
            Directory.CreateDirectory(scratchWatchDir);
            int beforeFiles = Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories).Length;

            using var provider = new Win32ScreenCaptureProvider(
                (_, _, _, _) => new ScreenCaptureFrame
                {
                    Success = true,
                    WindowTitle = "1Password - Unlock",
                    ImageBase64Jpeg = "AQID"
                },
                () => "1Password - Unlock");

            ScreenCaptureFrame blocked = provider.CaptureFrame();
            Assert.That(blocked.Success, Is.False);
            Assert.That(blocked.BlockedByPrivacy, Is.True);

            int afterFiles = Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories).Length;
            Assert.That(afterFiles, Is.EqualTo(beforeFiles), "Screen capture must create zero files on disk.");
        }

        [Test]
        public async Task WatchAlongVlmService_StartsDisarmed_SkipsStaticFrames_SuppressesFallback_AndHandlesQaAndGroupBanter()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var llm = new StubLlmProvider();
            var capture = new FakeScreenCaptureProvider();

            var roster = new CharacterRosterService(repo, bus, clock, _tempDir);
            var groupDirector = new GroupChatDirectorService(roster, repo, llm, null, bus, clock);
            groupDirector.SetGroupRoomActiveForTesting(true);

            // Even if someone tries to save enabled=true, storage forces enabled=false on disk & load!
            repo.SaveWatchAlongSettings(new WatchAlongSettingsDto
            {
                enabled = true,
                mode = "CodingStudy",
                intervalSeconds = 6,
                groupBanterEnabled = true
            });
            WatchAlongSettingsDto reloaded = repo.LoadWatchAlongSettings();
            Assert.That(reloaded.enabled, Is.False);

            bool dndActive = false;
            var speechEvents = new List<CompanionSpeechRequestedEvent>();
            var observationEvents = new List<WatchAlongObservationEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speechEvents.Add(e));
            bus.Subscribe<WatchAlongObservationEvent>(e => observationEvents.Add(e));

            using var watchAlong = new WatchAlongVlmService(
                capture,
                repo,
                llm,
                groupDirector,
                windowController: null,
                bridge: null,
                eventBus: bus,
                clock: clock,
                fullscreenDndOverride: () => dndActive);

            // 1. Always disarmed on boot
            Assert.That(watchAlong.IsWatching, Is.False);
            watchAlong.Tick(20f);
            Assert.That(capture.CaptureCallCount, Is.EqualTo(0));

            // 2. Opt-in starts watching, but DND pauses cleanly
            watchAlong.StartWatching(WatchAlongMode.AnimeMovie, intervalSec: 5, groupBanter: false);
            Assert.That(watchAlong.IsWatching, Is.True);
            dndActive = true;
            watchAlong.Tick(6f);
            Assert.That(capture.CaptureCallCount, Is.EqualTo(0));
            dndActive = false;

            // 3. First dynamic frame triggers VLM reaction + speech
            float[] gridA = new float[64];
            capture.NextFrame = new ScreenCaptureFrame
            {
                Success = true,
                WindowTitle = "Anime Episode 1",
                Width = 64,
                Height = 64,
                ImageBase64Jpeg = "AQIDBA==",
                LumaGrid8x8 = gridA,
                PerceptualHash64 = 0x1111111111111111UL
            };
            watchAlong.Tick(5f);
            WatchAlongReactionDto firstReaction = await watchAlong.LastObservationTask;
            Assert.That(firstReaction, Is.Not.Null);
            Assert.That(firstReaction.usedVlm, Is.True);
            Assert.That(speechEvents.Count, Is.EqualTo(1));
            Assert.That(observationEvents.Count, Is.EqualTo(1));

            // 4. Static second frame below threshold is skipped
            watchAlong.Tick(5f);
            Assert.That(watchAlong.SkippedStaticFrameCount, Is.EqualTo(1));
            Assert.That(llm.ReceivedRequests.Count, Is.EqualTo(1));

            // 5. Offline fallback boilerplate is suppressed on periodic Tick!
            float[] gridB = new float[64];
            for (int i = 0; i < 64; i++) gridB[i] = 1f;
            capture.NextFrame = new ScreenCaptureFrame
            {
                Success = true,
                WindowTitle = "Anime Episode 1 - Action Scene",
                Width = 64,
                Height = 64,
                ImageBase64Jpeg = "BQYHCA==",
                LumaGrid8x8 = gridB,
                PerceptualHash64 = 0xEEEEEEEEEEEEEEEEUL
            };
            llm.SimulateOfflineFallback = true;
            watchAlong.Tick(5f);
            WatchAlongReactionDto suppressed = await watchAlong.LastObservationTask;
            Assert.That(suppressed, Is.Null);
            Assert.That(watchAlong.SuppressedFallbackCount, Is.EqualTo(1));
            Assert.That(speechEvents.Count, Is.EqualTo(1), "Fallback must NOT emit ambient speech spam on Tick.");

            // 6. Privacy block prevents capture on sensitive foreground window
            capture.ForegroundTitle = "Bitwarden - Vault";
            int capturesBeforePrivacy = capture.CaptureCallCount;
            watchAlong.Tick(5f);
            Assert.That(capture.CaptureCallCount, Is.EqualTo(capturesBeforePrivacy));
            Assert.That(watchAlong.LastReaction.blockedByPrivacy, Is.True);

            // 7. 1-click Screenshot Q&A + Group Watch Banter
            capture.ForegroundTitle = "C# Study IDE";
            capture.NextFrame = new ScreenCaptureFrame
            {
                Success = true,
                WindowTitle = "C# Study IDE",
                Width = 64,
                Height = 64,
                ImageBase64Jpeg = "CQ0LDA==",
                LumaGrid8x8 = gridA,
                PerceptualHash64 = 0xAAAAAAAAAAAAAAAAUL
            };
            llm.SimulateOfflineFallback = false;
            watchAlong.SetGroupBanterEnabled(true);
            WatchAlongReactionDto qaReaction = await watchAlong.AskAboutCurrentScreenAsync("What bug is on screen?");
            Assert.That(qaReaction, Is.Not.Null);
            Assert.That(qaReaction.usedVlm, Is.True);
            Assert.That(groupDirector.LastBanterTurnCount, Is.EqualTo(1));
            Assert.That(groupDirector.LastTurns.Count, Is.EqualTo(2));

            groupDirector.Dispose();
        }

        [Test]
        public void LocalLlmClient_FormatsMultimodalOpenAiAndOllamaPayloads_AndPreservesTextOnlyJson()
        {
            // 1. Unchanged text-only payload
            var textReq = new LlmChatRequest
            {
                SystemPrompt = "Base system",
                UserMessage = "Hello Miyuki"
            };
            string textJson = LocalLlmClient.BuildChatCompletionsPayloadJson(textReq, "qwen");
            Assert.That(MiniJson.TryDeserialize(textJson, out object parsedTextObj, out _), Is.True);
            var textRoot = (Dictionary<string, object>)parsedTextObj;
            var textMsgs = (List<object>)textRoot["messages"];
            var textUserMsg = (Dictionary<string, object>)textMsgs[1];
            Assert.That(textUserMsg["content"], Is.TypeOf<string>());
            Assert.That((string)textUserMsg["content"], Is.EqualTo("Hello Miyuki"));
            Assert.That((string)((Dictionary<string, object>)textMsgs[0])["content"], Is.EqualTo("Base system"));

            // 2. OpenAI /v1/chat/completions multimodal + data URI prefix normalization + RAG context
            var openAiImgReq = new LlmChatRequest
            {
                SystemPrompt = "Base system",
                UserMessage = string.Empty, // Image-only user turn
                ImageBase64Jpeg = "data:image/jpeg;base64, AQID\r\nBA== ",
                RagContextChunks = new[] { "[Notes.md §Chapter 1] Covariance measures joint variability." }
            };
            string openAiJson = LocalLlmClient.BuildChatCompletionsPayloadJson(openAiImgReq, "qwen-vl");
            Assert.That(MiniJson.TryDeserialize(openAiJson, out object parsedOpenAi, out _), Is.True);
            var openAiMsgs = (List<object>)((Dictionary<string, object>)parsedOpenAi)["messages"];
            Assert.That(openAiMsgs.Count, Is.EqualTo(2));
            Assert.That((string)((Dictionary<string, object>)openAiMsgs[0])["content"], Does.Contain("Covariance measures joint variability"));
            var openAiParts = (List<object>)((Dictionary<string, object>)openAiMsgs[1])["content"];
            Assert.That(openAiParts.Count, Is.EqualTo(2));
            var imagePart = (Dictionary<string, object>)openAiParts[1];
            Assert.That((string)imagePart["type"], Is.EqualTo("image_url"));
            var imageUrlObj = (Dictionary<string, object>)imagePart["image_url"];
            Assert.That((string)imageUrlObj["url"], Is.EqualTo("data:image/jpeg;base64,AQIDBA=="));

            // 3. Ollama /api/chat native images array
            var ollamaReq = new LlmChatRequest
            {
                SystemPrompt = "Base system",
                UserMessage = "What do you see?",
                ImageBase64Jpeg = "AQIDBA=="
            };
            string ollamaJson = LocalLlmClient.BuildOllamaChatPayloadJson(ollamaReq, "llava");
            Assert.That(MiniJson.TryDeserialize(ollamaJson, out object parsedOllama, out _), Is.True);
            var ollamaMsgs = (List<object>)((Dictionary<string, object>)parsedOllama)["messages"];
            var ollamaUser = (Dictionary<string, object>)ollamaMsgs[1];
            Assert.That((string)ollamaUser["content"], Is.EqualTo("What do you see?"));
            var imagesArr = (List<object>)ollamaUser["images"];
            Assert.That(imagesArr.Count, Is.EqualTo(1));
            Assert.That((string)imagesArr[0], Is.EqualTo("AQIDBA=="));

            // 4. LocalPersonaFallback handles hasScreenImage cleanly
            string offlineScreenReply = new LocalPersonaFallback(new FakeClock()).GenerateReply("Look at this", hasScreenImage: true);
            Assert.That(offlineScreenReply, Does.Contain("vision LLM is currently offline"));
        }

        [Test]
        public void ManagedPdfTextExtractor_ExtractsUncompressedAndFlateStreams_AndRejectsDecompressionBombs()
        {
            // 1. Uncompressed literal + hex Tj/TJ stream
            const string rawPdf =
                "%PDF-1.4\n" +
                "1 0 obj << /Length 120 >>\nstream\n" +
                "BT /F1 12 Tf (Hello ) Tj [(World) -200 (from)] TJ <20504446> Tj ET\n" +
                "endstream\nendobj\n%%EOF";
            Assert.That(ManagedPdfTextExtractor.TryExtractText(Encoding.ASCII.GetBytes(rawPdf), out string rawText, out string rawErr), Is.True, rawErr);
            Assert.That(rawText, Does.Contain("Hello World from PDF"));

            // 2. FlateDecode compressed stream (with RFC 1950 zlib header)
            byte[] compressed = BuildZlibBytes(Encoding.ASCII.GetBytes("BT (Linear Algebra Eigenvalues) Tj ET"));
            byte[] flatePdf = ConcatBytes(
                Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Filter /FlateDecode >>\nstream\n"),
                compressed,
                Encoding.ASCII.GetBytes("\nendstream\nendobj\n%%EOF"));
            Assert.That(ManagedPdfTextExtractor.TryExtractText(flatePdf, out string flateText, out string flateErr), Is.True, flateErr);
            Assert.That(flateText, Does.Contain("Linear Algebra Eigenvalues"));

            // 3. Malformed header rejected
            Assert.That(ManagedPdfTextExtractor.TryExtractText(Encoding.ASCII.GetBytes("NOT_A_PDF_HEADER"), out _, out _), Is.False);

            // 4. Decompression bomb (> 8 MB decompressed stream) rejected cleanly
            byte[] nineMbZeroes = new byte[(9 * 1024 * 1024)];
            byte[] bombCompressed = BuildZlibBytes(nineMbZeroes);
            byte[] bombPdf = ConcatBytes(
                Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Filter /FlateDecode >>\nstream\n"),
                bombCompressed,
                Encoding.ASCII.GetBytes("\nendstream\nendobj\n%%EOF"));
            Assert.That(ManagedPdfTextExtractor.TryExtractText(bombPdf, out _, out string bombErr), Is.False);
            Assert.That(bombErr, Does.Contain("8 MB"));

            // 5. Multi-object PDF: image/Flate/ASCII85 objects before uncompressed text stream do NOT bleed into next object
            const string multiObjPdf =
                "%PDF-1.4\n" +
                "1 0 obj << /Type /XObject /Subtype /Image /Filter /DCTDecode /Length 4 >>\nstream\nABCD\nendstream\nendobj\n" +
                "2 0 obj << /Filter /ASCII85Decode /Length 4 >>\nstream\n9jqo\nendstream\nendobj\n" +
                "3 0 obj << /Length 32 >>\nstream\nBT (Multi Object Text) Tj ET\nendstream\nendobj\n%%EOF";
            Assert.That(ManagedPdfTextExtractor.TryExtractText(Encoding.ASCII.GetBytes(multiObjPdf), out string multiText, out string multiErr), Is.True, multiErr);
            Assert.That(multiText, Does.Contain("Multi Object Text"));
        }

        [Test]
        public async Task LocalRagStudyService_ValidatesSafety_RanksWithCitations_ScoresQuiz_AndSurvivesBackupApply()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var llm = new StubLlmProvider
            {
                ResponseRawText = "[emotion:happy][gesture:Nod] Eigenvalues satisfy det(A - lambda I) = 0 [LinearAlgebra.md §Eigenvalues]."
            };
            using var rag = new LocalRagStudyService(repo, llm, bus, clock);

            // 1. Reject oversized > 16 MB file (create sparse/large temp file or test validation)
            string bigPath = Path.Combine(_tempDir, "too_big.txt");
            using (var fs = new FileStream(bigPath, FileMode.Create, FileAccess.Write))
            {
                fs.SetLength(LocalRagStudyService.MaxFileBytes + 64);
            }
            Assert.That(rag.IngestFile(bigPath, out string bigErr), Is.Null);
            Assert.That(bigErr, Does.Contain("exceeds"));

            // 2. Reject ReparsePoint (junction directory if permitted on OS)
            string outsideDir = Path.Combine(Path.GetTempPath(), "MiyukiRagOutside_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outsideDir);
            string outsideFile = Path.Combine(outsideDir, "secret.txt");
            File.WriteAllText(outsideFile, "Outside junction content.");
            string junctionDir = Path.Combine(_tempDir, "junction_docs");
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c mklink /J \"{junctionDir}\" \"{outsideDir}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = System.Diagnostics.Process.Start(psi);
                proc?.WaitForExit(3000);
                if (proc != null && proc.ExitCode == 0 && Directory.Exists(junctionDir))
                {
                    Assert.That(rag.IngestFile(Path.Combine(junctionDir, "secret.txt"), out string linkErr), Is.Null);
                    Assert.That(linkErr, Does.Contain("reparse point"));
                }
            }
            finally
            {
                if (Directory.Exists(junctionDir)) Directory.Delete(junctionDir, recursive: false);
                if (Directory.Exists(outsideDir)) Directory.Delete(outsideDir, recursive: true);
            }

            // 3. Ingest relevant & distractor Markdown files and verify dedup
            string mdA = Path.Combine(_tempDir, "LinearAlgebra.md");
            File.WriteAllText(mdA,
                "# Eigenvalues\n" +
                "An eigenvector of a square matrix transforms by a scalar eigenvalue lambda when multiplied. " +
                "To compute eigenvalues, solve the characteristic equation det(A - lambda I) = 0.\n\n" +
                "# Orthogonality\n" +
                "Two vectors are orthogonal when their dot product equals zero.");
            string mdB = Path.Combine(_tempDir, "CulinaryNotes.md");
            File.WriteAllText(mdB,
                "# Matcha Preparation\n" +
                "Whisk ceremonial matcha powder with hot water at seventy degrees Celsius using a bamboo chasen.");

            RagDocumentRecordDto docA = rag.IngestFile(mdA, out string errA);
            Assert.That(docA, Is.Not.Null, errA);
            RagDocumentRecordDto dupA = rag.IngestFile(mdA, out _);
            Assert.That(dupA.docId, Is.EqualTo(docA.docId));
            Assert.That(rag.GetDocumentSummaries().Count, Is.EqualTo(1));

            RagDocumentRecordDto docB = rag.IngestFile(mdB, out string errB);
            Assert.That(docB, Is.Not.Null, errB);
            Assert.That(rag.GetDocumentSummaries().Count, Is.EqualTo(2));

            // 4. Hybrid BM25 + trigram retrieval ranks LinearAlgebra above CulinaryNotes with [File §Section] citation
            IReadOnlyList<RagSearchHitDto> hits = rag.Search("characteristic equation eigenvalue matrix", topK: 2);
            Assert.That(hits.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(hits[0].fileName, Is.EqualTo("LinearAlgebra.md"));
            Assert.That(hits[0].sectionHeading, Is.EqualTo("Eigenvalues"));
            Assert.That(hits[0].FormatCitation(), Is.EqualTo("[LinearAlgebra.md §Eigenvalues]"));

            IReadOnlyList<string> augContext = rag.BuildAugmentedPromptContext("eigenvalue", maxChunks: 2);
            Assert.That(augContext.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(augContext[0], Does.Contain("[LinearAlgebra.md §Eigenvalues]"));

            // 5. Quiz card generation & scoring persistence
            RagQuizCardDto card = rag.GenerateQuizCard(docA.docId);
            Assert.That(card, Is.Not.Null);
            Assert.That(card.options.Count, Is.EqualTo(4));
            Assert.That(rag.EvaluateQuizAnswer(card, card.answer), Is.True);
            Assert.That(rag.EvaluateQuizAnswer(card, "wrong_distractor_xyz"), Is.False);
            (int correct, int total) = rag.GetQuizStats();
            Assert.That(correct, Is.EqualTo(1));
            Assert.That(total, Is.EqualTo(2));

            // 6. AskDocumentQuestionAsync uses RagContextChunks
            LlmChatResponse qaResp = await rag.AskDocumentQuestionAsync("How do I compute eigenvalues?", docA.docId);
            Assert.That(qaResp.CleanText, Does.Contain("LinearAlgebra.md"));

            // 7. ExportBackupBundle includes ragDocuments summaries; ApplyBackupBundle PRESERVES local chunks!
            CompanionBackupBundleDto exported = repo.ExportBackupBundle();
            Assert.That(exported.ragDocuments.Count, Is.EqualTo(2));
            string backupJson = CompanionBackupSerializer.ExportJson(exported);
            Assert.That(CompanionBackupSerializer.TryImportJson(backupJson, out CompanionBackupBundleDto parsed, out string parseErr), Is.True, parseErr);
            Assert.That(parsed.ragDocuments.Count, Is.EqualTo(2));

            // Wipe ragDocuments on incoming backup bundle and apply -> local rag_knowledge.dat chunks MUST remain intact!
            parsed.ragDocuments.Clear();
            repo.ApplyBackupBundle(parsed);
            RagKnowledgeStoreDto afterApply = repo.LoadRagKnowledgeStore();
            Assert.That(afterApply.documents.Count, Is.EqualTo(2));
            Assert.That(afterApply.documents[0].chunks.Count, Is.GreaterThan(0));

            // 8. LanSyncMergeEngine merges ragDocuments deterministically
            var localMerge = new CompanionBackupBundleDto { ragDocuments = new List<RagDocumentSummaryDto> { docA.ToSummary() } };
            var remoteMerge = new CompanionBackupBundleDto { ragDocuments = new List<RagDocumentSummaryDto> { docB.ToSummary() } };
            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(localMerge, remoteMerge, out _);
            Assert.That(merged.ragDocuments.Count, Is.EqualTo(2));

            // 9. Empty 0-byte file rejection, SummarizeDocumentAsync, RemoveDocument, and post-Dispose async safety
            string emptyPath = Path.Combine(_tempDir, "empty.txt");
            File.WriteAllText(emptyPath, string.Empty);
            Assert.That(rag.IngestFile(emptyPath, out string emptyErr), Is.Null);
            Assert.That(emptyErr, Does.Contain("empty"));

            LlmChatResponse summaryResp = await rag.SummarizeDocumentAsync(docA.docId);
            Assert.That(summaryResp, Is.Not.Null);
            Assert.That(summaryResp.CleanText, Does.Contain("LinearAlgebra.md"));

            Assert.That(rag.RemoveDocument(docB.docId), Is.True);
            Assert.That(rag.GetDocumentSummaries().Count, Is.EqualTo(1));

            rag.Dispose();
            LlmChatResponse disposedQa = await rag.AskDocumentQuestionAsync("eigenvalues", docA.docId);
            LlmChatResponse disposedSum = await rag.SummarizeDocumentAsync(docA.docId);
            Assert.That(disposedQa.UsedFallback, Is.True);
            Assert.That(disposedSum.UsedFallback, Is.True);
        }

        [Test]
        public async Task WatchAlongVlmService_ConcurrentQa_PreservesInFlightFlag_AndNullLlmReturnsLocalNote()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var capture = new FakeScreenCaptureProvider();

            using (var noLlmWatch = new WatchAlongVlmService(capture, repo, llmProvider: null, eventBus: bus, clock: clock))
            {
                WatchAlongReactionDto note = await noLlmWatch.AskAboutCurrentScreenAsync("Explain this");
                Assert.That(note, Is.Not.Null);
                Assert.That(note.reactionText, Does.Contain("unavailable"));
            }

            var firstCallTcs = new TaskCompletionSource<LlmChatResponse>();
            var secondCallTcs = new TaskCompletionSource<LlmChatResponse>();
            var slowLlm = new ConcurrentStubLlmProvider(firstCallTcs, secondCallTcs);

            using var watchAlong = new WatchAlongVlmService(capture, repo, slowLlm, eventBus: bus, clock: clock);
            watchAlong.StartWatching(WatchAlongMode.CodingStudy, intervalSec: 5, groupBanter: false);

            // Trigger slow Tick observation (call #1)
            watchAlong.Tick(5f);
            Assert.That(watchAlong.IsRequestInFlight, Is.True);

            // Interrupt with Screenshot Q&A (call #2) while call #1 is still pending
            Task<WatchAlongReactionDto> qaTask = watchAlong.AskAboutCurrentScreenAsync("What is on screen?");
            Assert.That(watchAlong.IsRequestInFlight, Is.True);

            // Complete/cancel call #1 while call #2 is STILL awaiting -> IsRequestInFlight MUST stay true!
            firstCallTcs.TrySetCanceled();
            await Task.Yield();
            Assert.That(watchAlong.IsRequestInFlight, Is.True, "Canceled stale Tick must not clear IsRequestInFlight while Q&A is pending.");

            // Now complete call #2 -> IsRequestInFlight drops cleanly to false
            secondCallTcs.TrySetResult(new LlmChatResponse(
                "[emotion:happy][gesture:Nod] Looks like clean C# code!",
                "Looks like clean C# code!",
                "happy",
                "Nod",
                usedFallback: false,
                statusNote: "OK",
                tokensPerSec: 30f,
                modelUsed: "stub-vlm"));
            WatchAlongReactionDto qaResult = await qaTask;
            Assert.That(qaResult, Is.Not.Null);
            Assert.That(qaResult.reactionText, Is.EqualTo("Looks like clean C# code!"));
            Assert.That(watchAlong.IsRequestInFlight, Is.False);
        }

        [Test]
        public async Task LocalLlmClient_StreamChatAsync_FallsBackToOllamaNativeImages_AndDesktopCompanionAppWiresServices()
        {
            var seenUrls = new List<string>();
            var seenBodies = new List<string>();
            var client = new LocalLlmClient(
                new FakeClock(),
                new LocalPersonaFallback(new FakeClock()),
                new CompanionEventBus(),
                (method, url, jsonBody, ct) =>
                {
                    seenUrls.Add(url);
                    seenBodies.Add(jsonBody ?? string.Empty);
                    if (url.EndsWith("/v1/chat/completions", StringComparison.Ordinal))
                    {
                        return Task.FromResult((false, 400L, string.Empty, "Use native /api/chat for vision"));
                    }
                    return Task.FromResult((true, 200L, "{\"message\":{\"content\":\"[emotion:happy][gesture:Nod] Vision ok!\"},\"done\":true}\n", string.Empty));
                });

            LlmChatResponse ollamaResp = await client.StreamChatAsync(new LlmChatRequest
            {
                BaseUrl = "http://127.0.0.1:11434",
                BackendKind = LlmBackendKind.Ollama,
                Model = "llava:latest",
                UserMessage = "Check this",
                ImageBase64Jpeg = "AQIDBA==",
                RagContextChunks = new[] { "[Notes.md §Intro] Important context." },
                TimeoutSeconds = 12
            }, null);

            Assert.That(ollamaResp.UsedFallback, Is.False);
            Assert.That(ollamaResp.CleanText, Is.EqualTo("Vision ok!"));
            Assert.That(seenUrls.Count, Is.EqualTo(2));
            Assert.That(seenUrls[1], Does.EndWith("/api/chat"));
            Assert.That(seenBodies[1], Does.Contain("\"images\":[\"AQIDBA==\"]"));
            Assert.That(seenBodies[1], Does.Contain("Important context."));

            // Composition root wiring: 15 modules, services registered, WatchAlong disarmed, clean disposal
            var fakeCapture = new FakeScreenCaptureProvider();
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = Path.Combine(_tempDir, "AppRoot");
            DesktopCompanionApp.ScreenCaptureOverrideForTests = fakeCapture;
            DesktopCompanionApp.LlmProviderOverrideForTests = new StubLlmProvider();

            var go = new GameObject("TestDesktopAppHost");
            _created.Add(go);
            var app = go.AddComponent<DesktopCompanionApp>();
            app.InitializeApp();

            try
            {
                Assert.That(app.Modules.Count, Is.EqualTo(15));
                Assert.That(app.ScreenCaptureProvider, Is.SameAs(fakeCapture));
                Assert.That(app.RagStudyService, Is.Not.Null);
                Assert.That(app.WatchAlongService, Is.Not.Null);
                Assert.That(app.WatchAlongService.IsWatching, Is.False);
                Assert.That(app.Context.GetService<IScreenCaptureProvider>(), Is.SameAs(fakeCapture));
                Assert.That(app.Context.GetService<LocalRagStudyService>(), Is.SameAs(app.RagStudyService));
                Assert.That(app.Context.GetService<WatchAlongVlmService>(), Is.SameAs(app.WatchAlongService));
            }
            finally
            {
                app.ShutdownApp();
            }
            Assert.That(fakeCapture.Disposed, Is.True);
        }

        [Test]
        public async Task WatchAlongRagController_HandlesEmptyResponses_QuizWithoutCard_AndDocRemovalCleanly()
        {
            var camGo = new GameObject("TestWatchRagCam");
            _created.Add(camGo);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var capture = new FakeScreenCaptureProvider();
            var emptyLlm = new StubLlmProvider { ResponseRawText = string.Empty };
            using var watch = new WatchAlongVlmService(capture, repo, emptyLlm, eventBus: bus, clock: clock);
            using var rag = new LocalRagStudyService(repo, emptyLlm, bus, clock);

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(watch);
            ctx.RegisterService(rag);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                ui.OpenWatchAlongAndRagModal(1);
                WatchAlongRagModalView v = ui.View.WatchAlongRagView;

                // 1. Clicking Got It! before Quiz Me gives guidance without scoring
                v.QuizGotItButton.onClick.Invoke();
                Assert.That(v.QuizAnswerText.text, Does.Contain("Quiz Me first"));
                Assert.That(v.QuizScoreText.text, Is.EqualTo("Score: 0 / 0"));

                // 2. Deleting the doc that backs the active quiz card clears the quiz state cleanly
                RagDocumentRecordDto doc = rag.IngestText("notes.md", "# Blur\nDual-Kawase blur renders frosted glass smoothly.", "md", out string err);
                Assert.That(doc, Is.Not.Null, err);
                ui.RefreshAllFromStorage();
                v.QuizMeButton.onClick.Invoke();
                Assert.That(v.QuizQuestionText.text, Does.Contain("notes.md"));
                var delBtn = v.DocsListContent.GetChild(0).Find("DelBtn")?.GetComponent<UnityEngine.UI.Button>();
                Assert.That(delBtn, Is.Not.Null);
                delBtn.onClick.Invoke();
                Assert.That(rag.GetDocumentSummaries().Count, Is.EqualTo(0));
                Assert.That(v.QuizAnswerText.text, Is.Empty);

                // 3. Ask Screen when LLM returns empty clears loading status instead of sticking
                ui.OpenWatchAlongAndRagModal(0);
                v.AskScreenButton.onClick.Invoke();
                if (watch.LastObservationTask != null) await watch.LastObservationTask;
                await Task.Yield();
                Assert.That(v.WatchReactionText.text, Does.Not.Contain("Analyzing active foreground window"));
            }
            finally
            {
                ui.Shutdown();
            }
        }

        [Test]
        public void Win32ScreenCaptureProvider_TrySelectNonSelfForegroundCandidate_WalksZOrderAndEnforcesPrivacy()
        {
            const uint selfPid = 1001u;
            var candidates = new[]
            {
                new Win32ScreenCaptureProvider.WindowCandidate(selfPid, "Shiba Miyuki", "UnityWndClass", "MiyukiCompanion.exe", true, false, false, 1280, 720),
                new Win32ScreenCaptureProvider.WindowCandidate(2002u, "Minimized Browser", "Chrome_WidgetWin_1", "chrome.exe", true, true, false, 1200, 800),
                new Win32ScreenCaptureProvider.WindowCandidate(2003u, "Program Manager", "Progman", "explorer.exe", true, false, false, 1920, 1080),
                new Win32ScreenCaptureProvider.WindowCandidate(2004u, "Joyful Pascal - Visual Studio Code", "Chrome_WidgetWin_1", "Code.exe", true, false, false, 1600, 900)
            };

            bool ok = Win32ScreenCaptureProvider.TrySelectNonSelfForegroundCandidate(
                candidates, selfPid, out var selected, out bool blocked, out string reason);
            Assert.That(ok, Is.True);
            Assert.That(blocked, Is.False);
            Assert.That(selected.Title, Is.EqualTo("Joyful Pascal - Visual Studio Code"));
            Assert.That(reason, Is.Empty);

            // Sensitive window immediately behind Miyuki must block before pixel reads
            var sensitiveBehind = new[]
            {
                new Win32ScreenCaptureProvider.WindowCandidate(selfPid, "Shiba Miyuki", "UnityWndClass", "MiyukiCompanion.exe", true, false, false, 1280, 720),
                new Win32ScreenCaptureProvider.WindowCandidate(3003u, "Bitwarden - Vault", "Chrome_WidgetWin_1", "Bitwarden.exe", true, false, false, 1000, 700),
                new Win32ScreenCaptureProvider.WindowCandidate(2004u, "Safe Window", "Notepad", "notepad.exe", true, false, false, 800, 600)
            };
            bool okSensitive = Win32ScreenCaptureProvider.TrySelectNonSelfForegroundCandidate(
                sensitiveBehind, selfPid, out _, out bool sensitiveBlocked, out _);
            Assert.That(okSensitive, Is.False);
            Assert.That(sensitiveBlocked, Is.True);

            // Only self + shell windows returns a friendly non-privacy guidance reason
            var onlySelf = new[]
            {
                new Win32ScreenCaptureProvider.WindowCandidate(selfPid, "Shiba Miyuki", "UnityWndClass", "MiyukiCompanion.exe", true, false, false, 1280, 720),
                new Win32ScreenCaptureProvider.WindowCandidate(2003u, string.Empty, "Shell_TrayWnd", "explorer.exe", true, false, false, 1920, 48)
            };
            bool okNone = Win32ScreenCaptureProvider.TrySelectNonSelfForegroundCandidate(
                onlySelf, selfPid, out _, out bool noneBlocked, out string noneReason);
            Assert.That(okNone, Is.False);
            Assert.That(noneBlocked, Is.False);
            Assert.That(noneReason, Is.EqualTo(Win32ScreenCaptureProvider.NoBackgroundWindowReason));
        }

        [Test]
        public async Task WatchAlongVlmService_PreservesAsmrHeadRestPoseDuringObservations()
        {
            var repo = new DesktopStateRepository(_tempDir);
            var bus = new CompanionEventBus();
            var clock = new FakeClock();
            var capture = new FakeScreenCaptureProvider { ForegroundTitle = "Unity Docs - URP" };
            var llm = new StubLlmProvider { ResponseRawText = "[emotion:happy][gesture:Wave] Looks great!" };

            var hostGo = new GameObject("WatchAlongAsmrGuardHost");
            var bridge = hostGo.AddComponent<MiyukiUnityBridge>();
            var activity = hostGo.AddComponent<MiyukiActivityController>();
            bridge.SetGesture("Desk_HeadRest_ASMR_Loop", 0f);
            activity.SetActivity("AsmrHeadRest", syncCamera: false);

            var speechEvents = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speechEvents.Add(e));

            using var watch = new WatchAlongVlmService(capture, repo, llm, bridge: bridge, eventBus: bus, clock: clock);
            try
            {
                WatchAlongReactionDto reaction = await watch.AskAboutCurrentScreenAsync("What do you think?");
                Assert.That(reaction, Is.Not.Null);
                Assert.That(reaction.blockedByPrivacy, Is.False);
                Assert.That(bridge.CurrentGesture, Is.EqualTo("Desk_HeadRest_ASMR_Loop"),
                    "Watch-Along reactions must not overwrite Option 1 ASMR desk-rest pose.");
                Assert.That(speechEvents.Count, Is.EqualTo(1));
                Assert.That(speechEvents[0].Gesture, Is.EqualTo("Desk_HeadRest_ASMR_Loop"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostGo);
            }
        }

        [Test]
        public void LocalRagStudyService_Round3RelevanceGateIndexCacheQuizStopwordsAndOptionButtons()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var llm = new StubLlmProvider();
            using var rag = new LocalRagStudyService(repo, llm, bus, clock);

            string mdA = Path.Combine(_tempDir, "EigenNotes.md");
            File.WriteAllText(mdA,
                "# Eigenvalues\n" +
                "Actually, typically an eigenvector is really transformed by a scalar eigenvalue lambda during matrix multiplication.");
            Assert.That(rag.IngestFile(mdA, out string errA), Is.Not.Null, errA);
            long revAfterFirst = repo.RagStoreRevision;
            Assert.That(revAfterFirst, Is.GreaterThan(0));

            // 1. Relevance gate rejects casual greeting (no noisy chunk injection) while retaining relevant hits
            IReadOnlyList<string> casualCtx = rag.BuildAugmentedPromptContext("Hey Miyuki, how are you doing today?", maxChunks: 3);
            Assert.That(casualCtx, Is.Empty, "Casual greetings must not trigger noisy RAG chunk injection.");

            IReadOnlyList<string> relevantCtx = rag.BuildAugmentedPromptContext("How does an eigenvalue transform an eigenvector?", maxChunks: 3);
            Assert.That(relevantCtx.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(relevantCtx[0], Does.Contain("[EigenNotes.md §Eigenvalues]"));

            // 2. Cached index invalidates immediately when a second doc is ingested
            string mdB = Path.Combine(_tempDir, "Thermo.md");
            File.WriteAllText(mdB, "# Second Law\nEntropy in an isolated thermodynamic chamber increases monotonically.");
            Assert.That(rag.IngestFile(mdB, out string errB), Is.Not.Null, errB);
            Assert.That(repo.RagStoreRevision, Is.GreaterThan(revAfterFirst));
            IReadOnlyList<RagSearchHitDto> thermoHits = rag.Search("entropy isolated thermodynamic", topK: 2);
            Assert.That(thermoHits.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(thermoHits[0].fileName, Is.EqualTo("Thermo.md"));

            // 3. Quiz blank skips stopwords & common adverbs
            RagQuizCardDto card = rag.GenerateQuizCard();
            Assert.That(card, Is.Not.Null);
            string ansLower = (card.answer ?? string.Empty).Trim().ToLowerInvariant();
            Assert.That(ansLower, Is.Not.EqualTo("actually"));
            Assert.That(ansLower, Is.Not.EqualTo("typically"));
            Assert.That(ansLower, Is.Not.EqualTo("really"));
            Assert.That(ansLower, Is.Not.EqualTo("during"));

            // 4. Desktop Quiz card exposes Review button + 4 A/B/C/D option buttons that grade cleanly
            var camGo = new GameObject("Round3RagCam");
            _created.Add(camGo);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService(rag);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                ui.OpenWatchAlongAndRagModal(1);
                var v = ui.View.WatchAlongRagView;
                Assert.That(v.QuizReviewAgainButton, Is.Not.Null);
                Assert.That(v.QuizOptionButtons.Count, Is.EqualTo(4));

                v.QuizMeButton.onClick.Invoke();
                Assert.That(v.QuizQuestionText.text, Is.Not.Empty);
                Assert.That(v.QuizOptionsGridRoot.activeSelf, Is.True);

                // Click option 0 -> grades attempt and increments total count
                v.QuizOptionButtons[0].onClick.Invoke();
                (int _, int totalAfterOpt) = rag.GetQuizStats();
                Assert.That(totalAfterOpt, Is.EqualTo(1));

                // Generate a fresh card and click Review -> records an incorrect attempt
                v.QuizMeButton.onClick.Invoke();
                v.QuizReviewAgainButton.onClick.Invoke();
                (int _, int totalAfterReview) = rag.GetQuizStats();
                Assert.That(totalAfterReview, Is.EqualTo(2));
            }
            finally
            {
                ui.Shutdown();
            }
        }

        private sealed class ConcurrentStubLlmProvider : ILlmProvider
        {
            private readonly TaskCompletionSource<LlmChatResponse> _first;
            private readonly TaskCompletionSource<LlmChatResponse> _second;
            private int _callCount;

            public ConcurrentStubLlmProvider(TaskCompletionSource<LlmChatResponse> first, TaskCompletionSource<LlmChatResponse> second)
            {
                _first = first;
                _second = second;
            }

            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "ConcurrentStub";
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(new[] { "stub" });
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(new[] { "stub" });
            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default) => Task.FromResult(true);

            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                int n = Interlocked.Increment(ref _callCount);
                return n == 1 ? _first.Task : _second.Task;
            }
        }

        private static byte[] BuildZlibBytes(byte[] raw)
        {
            using var ms = new MemoryStream();
            // Standard zlib header (CMF=0x78, FLG=0x9C)
            ms.WriteByte(0x78);
            ms.WriteByte(0x9C);
            using (var deflate = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            {
                deflate.Write(raw, 0, raw.Length);
            }
            return ms.ToArray();
        }

        private static byte[] ConcatBytes(params byte[][] arrays)
        {
            int total = 0;
            foreach (byte[] a in arrays) total += a.Length;
            byte[] res = new byte[total];
            int offset = 0;
            foreach (byte[] a in arrays)
            {
                Buffer.BlockCopy(a, 0, res, offset, a.Length);
                offset += a.Length;
            }
            return res;
        }
    }
}
