using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Generates beat-synced ChoreographySequenceDto routines from natural-language prompts
    /// using the active local ILlmProvider when available, with a deterministic musical
    /// keyword-driven fallback when offline or when LLM output cannot be parsed.
    /// </summary>
    public sealed class TextToDanceService : ICompanionModule
    {
        private static readonly Regex CodeFenceRegex = new Regex(
            @"```(?:json)?\s*([\s\S]*?)```",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private ICompanionStorage _storage;
        private ILlmProvider _llmProvider;
        private ISystemClock _clock;
        private MiyukiDanceController _danceController;
        private bool _initialized;
        private bool _isShutdown;

        public string ModuleId => nameof(TextToDanceService);
        public bool LastGenerationUsedLlm { get; private set; }
        public string LastGenerationSource { get; private set; } = "None";

        public TextToDanceService()
        {
        }

        public TextToDanceService(ILlmProvider llmProvider, ICompanionStorage storage = null, ISystemClock clock = null)
        {
            _llmProvider = llmProvider;
            _storage = storage;
            _clock = clock;
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (_initialized) return;

            _clock = context.Clock ?? _clock ?? new SystemClock();
            if (_storage == null) context.TryGetService(out _storage);
            if (_llmProvider == null) context.TryGetService(out _llmProvider);
            _danceController = context.Bridge?.DanceController;
            _isShutdown = false;
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
        }

        public void Shutdown()
        {
            _isShutdown = true;
            _initialized = false;
        }

        public async Task<ChoreographySequenceDto> GenerateFromPromptAsync(
            string prompt,
            float targetBpm = 120f,
            int totalBeats = 16,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

            string cleanPrompt = string.IsNullOrWhiteSpace(prompt)
                ? "sparkling cozy pop dance"
                : prompt.Trim();
            float clampedBpm = ClampBpm(targetBpm);
            int clampedBeats = ClampTotalBeats(totalBeats);

            LastGenerationUsedLlm = false;
            LastGenerationSource = "Heuristic";

            ChoreographySequenceDto llmSeq = await TryGenerateViaLlmAsync(cleanPrompt, clampedBpm, clampedBeats, ct);
            if (llmSeq != null)
            {
                LastGenerationUsedLlm = true;
                LastGenerationSource = "LLM";
                return ChoreographySequenceSerializer.Sanitize(llmSeq);
            }

            return BuildDeterministicChoreographyFromPrompt(cleanPrompt, clampedBpm, clampedBeats);
        }

        public ChoreographySequenceDto BuildDeterministicChoreographyFromPrompt(
            string prompt,
            float targetBpm = 120f,
            int totalBeats = 16)
        {
            string rawPrompt = string.IsNullOrWhiteSpace(prompt) ? "Cozy Studio Groove" : prompt.Trim();
            string lower = rawPrompt.ToLowerInvariant();
            int beats = ClampTotalBeats(totalBeats);

            bool wantsIdol = ContainsAny(lower, "idol", "crystal", "sparkl", "star", "stage", "concert", "shine");
            bool wantsFast = ContainsAny(lower, "fast", "energetic", "hype", "hyper", "pop", "party", "upbeat", "jump");
            bool wantsSlow = ContainsAny(lower, "chill", "mellow", "slow", "waltz", "calm", "cozy", "lofi", "lo-fi", "gentle", "soft");
            bool wantsSpin = ContainsAny(lower, "spin", "turn", "twirl", "pirouette");
            bool wantsCute = ContainsAny(lower, "cute", "heart", "sweet", "finale", "smile", "happy");

            float bpm = targetBpm;
            if (Math.Abs(bpm - 120f) < 0.01f)
            {
                if (wantsFast) bpm = 136f;
                else if (wantsSlow && !wantsIdol) bpm = 92f;
                else if (wantsIdol) bpm = 128f;
            }
            bpm = ClampBpm(bpm);

            string stageMode = (wantsIdol || ContainsAny(lower, "holo", "cyber", "neon"))
                ? "CrystalHoloStage"
                : "CozyRoomOpenFloor";

            string[] phrase;
            if (wantsIdol && !wantsSlow)
            {
                phrase = wantsSpin
                    ? new[] { "IdolWave", "StarSpin", "CrystalPose", "StarSpin", "IdolWave", "PopBounce", "CrystalPose", "HeartFinale" }
                    : new[] { "IdolWave", "PopBounce", "StarSpin", "CrystalPose", "IdolWave", "ArmGroove", "CrystalPose", "HeartFinale" };
            }
            else if (wantsSlow && !wantsFast)
            {
                phrase = wantsSpin
                    ? new[] { "MellowSway", "GentleTurn", "MellowSway", "RestHold", "GentleTurn", "MellowSway", "StepTouch", "RestHold" }
                    : new[] { "MellowSway", "MellowSway", "StepTouch", "GentleTurn", "MellowSway", "RestHold", "GentleTurn", "MellowSway" };
            }
            else if (wantsFast)
            {
                phrase = wantsSpin
                    ? new[] { "PopBounce", "StarSpin", "ArmGroove", "StepTouch", "PopBounce", "StarSpin", "IdolWave", "HeartFinale" }
                    : new[] { "PopBounce", "StepTouch", "ArmGroove", "PopBounce", "IdolWave", "ArmGroove", "StarSpin", "HeartFinale" };
            }
            else
            {
                phrase = new[] { "PopBounce", "IdolWave", "StepTouch", "GentleTurn", "ArmGroove", "StarSpin", "CrystalPose", "HeartFinale" };
            }

            var seq = new ChoreographySequenceDto
            {
                schemaVersion = 1,
                id = BuildSafeSlug(rawPrompt, "prompt_choreo"),
                title = BuildDisplayTitle(rawPrompt),
                bpm = bpm,
                totalBeats = beats,
                stageMode = stageMode,
                promptSummary = rawPrompt.Length > 160 ? rawPrompt.Substring(0, 160) : rawPrompt,
                slots = new List<ChoreographyBeatSlot>(beats)
            };

            for (int i = 0; i < beats; i++)
            {
                string moveId;
                if (i == beats - 1)
                {
                    moveId = wantsSlow && !wantsCute ? "RestHold" : (wantsCute || wantsIdol || wantsFast ? "HeartFinale" : "CrystalPose");
                }
                else if (wantsSpin && i % 4 == 2)
                {
                    moveId = wantsSlow ? "GentleTurn" : "StarSpin";
                }
                else
                {
                    moveId = phrase[i % phrase.Length];
                }

                ChoreographyMoveDefinition def = ChoreographyMoveCatalog.GetByIdOrDefault(moveId);
                string expr = def.DefaultExpression;
                if (wantsCute && (i == beats - 1 || i % 4 == 0))
                {
                    expr = "happy";
                }
                else if (wantsSlow && string.Equals(expr, "happy", StringComparison.Ordinal))
                {
                    expr = "relaxed";
                }

                float energy = wantsFast ? 1.12f : (wantsSlow ? 0.86f : def.DefaultEnergyScale);
                string cue = (i == beats - 1 || (i > 0 && i % 8 == 0)) ? "Close" : (wantsSpin && def.Id == "StarSpin" ? "Orbit" : "Auto");

                seq.slots.Add(new ChoreographyBeatSlot
                {
                    beatIndex = i,
                    moveId = def.Id,
                    expression = expr,
                    cameraCue = cue,
                    energyScale = energy
                });
            }

            return ChoreographySequenceSerializer.Sanitize(seq);
        }

        public string SaveChoreography(ChoreographySequenceDto sequence, string directoryOverride = null)
        {
            ChoreographySequenceDto sanitized = ChoreographySequenceSerializer.Sanitize(sequence);
            string targetDir = !string.IsNullOrWhiteSpace(directoryOverride)
                ? Path.GetFullPath(directoryOverride)
                : (_danceController != null ? _danceController.GetDancesFolderPath() : GetDefaultDancesFolderPath());

            Directory.CreateDirectory(targetDir);

            string baseSlug = BuildSafeSlug(
                !string.IsNullOrWhiteSpace(sanitized.id) ? sanitized.id : sanitized.title,
                "custom_dance");
            string filePath = Path.Combine(targetDir, baseSlug + ".choreo.json");

            string json = ChoreographySequenceSerializer.ToJson(sanitized, prettyPrint: true);
            File.WriteAllText(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return filePath;
        }

        private async Task<ChoreographySequenceDto> TryGenerateViaLlmAsync(
            string prompt,
            float targetBpm,
            int totalBeats,
            CancellationToken ct)
        {
            if (_llmProvider == null || _isShutdown) return null;

            DesktopSettingsDto desktop = _storage?.LoadDesktopSettings();
            string baseUrl = desktop != null ? desktop.ResolveActiveLlmUrl() : "http://127.0.0.1:1234";
            if (!LoopbackUrlValidator.IsValidLoopbackUrl(baseUrl))
            {
                return null;
            }

            var catalogIds = new StringBuilder();
            IReadOnlyList<ChoreographyMoveDefinition> moves = ChoreographyMoveCatalog.Moves;
            for (int i = 0; i < moves.Count; i++)
            {
                if (i > 0) catalogIds.Append(", ");
                catalogIds.Append(moves[i].Id);
            }

            var req = new LlmChatRequest
            {
                BaseUrl = baseUrl,
                BackendKind = desktop != null ? desktop.ResolveLlmBackendKind() : LlmBackendKind.LmStudio,
                Model = desktop != null ? desktop.ResolveActiveChatModel() : string.Empty,
                SystemPrompt =
                    "You are a dance choreographer for anime companion Shiba Miyuki. " +
                    "Return ONLY strict JSON (no prose, no markdown). " +
                    $"Available moveId values: [{catalogIds}]. " +
                    "Available expression values: [happy, relaxed, surprised, neutral]. " +
                    $"Output a JSON array of {totalBeats} objects: " +
                    "[{\"moveId\":\"IdolWave\",\"expression\":\"happy\"}, ...].",
                UserMessage = $"Create a {totalBeats}-beat dance at {Math.Round(targetBpm)} BPM for: {prompt}",
                Temperature = 0.35f,
                MaxTokens = 700,
                MaxHistoryTurns = 0,
                LlmEnabled = true,
                PersonaCacheSlotId = "dance",
                EnablePromptPrefixCache = false,
                RequestPriority = VramLeasePriority.Normal,
                LeaseOwnerTag = "TextToDance"
            };

            try
            {
                LlmChatResponse resp = await _llmProvider.StreamChatAsync(req, null, ct).ConfigureAwait(false);
                if (resp == null || resp.UsedFallback)
                {
                    return null;
                }

                string raw = !string.IsNullOrWhiteSpace(resp.RawText) ? resp.RawText : resp.CleanText;
                return TryParseLlmChoreographyJson(raw, prompt, targetBpm, totalBeats);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[TextToDanceService] LLM choreography fallback: {ex.Message}");
                return null;
            }
        }

        public static ChoreographySequenceDto TryParseLlmChoreographyJson(
            string rawOutput,
            string prompt,
            float targetBpm,
            int totalBeats)
        {
            if (string.IsNullOrWhiteSpace(rawOutput)) return null;

            string candidate = rawOutput.Trim();
            Match fence = CodeFenceRegex.Match(candidate);
            if (fence.Success && fence.Groups.Count > 1)
            {
                candidate = fence.Groups[1].Value.Trim();
            }

            string slice = ExtractFirstJsonContainer(candidate);
            if (string.IsNullOrWhiteSpace(slice)) return null;

            if (!MiniJson.TryDeserialize(slice, out object parsed, out _))
            {
                return null;
            }

            int beats = ClampTotalBeats(totalBeats);
            float bpm = ClampBpm(targetBpm);
            string title = BuildDisplayTitle(prompt);
            string stageMode = ContainsAny((prompt ?? string.Empty).ToLowerInvariant(), "crystal", "idol", "holo", "stage")
                ? "CrystalHoloStage"
                : "CozyRoomOpenFloor";

            IList rawSlots = null;
            if (parsed is IList directList)
            {
                rawSlots = directList;
            }
            else if (parsed is IDictionary dict)
            {
                if (TryGetString(dict, "title", out string parsedTitle) && !string.IsNullOrWhiteSpace(parsedTitle))
                {
                    title = parsedTitle.Trim();
                }
                if (TryGetFloat(dict, "bpm", out float parsedBpm))
                {
                    bpm = ClampBpm(parsedBpm);
                }
                if (TryGetString(dict, "stageMode", out string parsedStage) && !string.IsNullOrWhiteSpace(parsedStage))
                {
                    stageMode = parsedStage.Trim();
                }

                if (dict.Contains("slots") && dict["slots"] is IList slotList)
                {
                    rawSlots = slotList;
                }
                else if (dict.Contains("beats") && dict["beats"] is IList beatList)
                {
                    rawSlots = beatList;
                }
            }

            if (rawSlots == null || rawSlots.Count == 0)
            {
                return null;
            }

            var parsedSlots = new List<ChoreographyBeatSlot>(beats);
            int recognizedCount = 0;
            for (int i = 0; i < rawSlots.Count && i < beats; i++)
            {
                if (rawSlots[i] is IDictionary slotDict)
                {
                    TryGetString(slotDict, "moveId", out string rawMove);
                    if (string.IsNullOrWhiteSpace(rawMove)) TryGetString(slotDict, "move", out rawMove);

                    if (ChoreographyMoveCatalog.TryGetById(rawMove, out ChoreographyMoveDefinition matched))
                    {
                        recognizedCount++;
                    }
                    else
                    {
                        matched = ChoreographyMoveCatalog.GetByIdOrDefault(rawMove);
                    }

                    TryGetString(slotDict, "expression", out string rawExpr);
                    TryGetString(slotDict, "cameraCue", out string rawCue);
                    float energy = TryGetFloat(slotDict, "energyScale", out float eVal) ? eVal : matched.DefaultEnergyScale;

                    parsedSlots.Add(new ChoreographyBeatSlot
                    {
                        beatIndex = i,
                        moveId = matched.Id,
                        expression = string.IsNullOrWhiteSpace(rawExpr) ? matched.DefaultExpression : rawExpr,
                        cameraCue = string.IsNullOrWhiteSpace(rawCue) ? "Auto" : rawCue,
                        energyScale = energy
                    });
                }
                else if (rawSlots[i] is string moveToken)
                {
                    if (ChoreographyMoveCatalog.TryGetById(moveToken, out ChoreographyMoveDefinition matched))
                    {
                        recognizedCount++;
                    }
                    else
                    {
                        matched = ChoreographyMoveCatalog.GetByIdOrDefault(moveToken);
                    }

                    parsedSlots.Add(new ChoreographyBeatSlot
                    {
                        beatIndex = i,
                        moveId = matched.Id,
                        expression = matched.DefaultExpression,
                        cameraCue = "Auto",
                        energyScale = matched.DefaultEnergyScale
                    });
                }
            }

            if (recognizedCount == 0 || parsedSlots.Count == 0)
            {
                return null;
            }

            return ChoreographySequenceSerializer.Sanitize(new ChoreographySequenceDto
            {
                schemaVersion = 1,
                id = BuildSafeSlug(prompt, "llm_choreo"),
                title = title,
                bpm = bpm,
                totalBeats = beats,
                stageMode = stageMode,
                promptSummary = prompt ?? string.Empty,
                slots = parsedSlots
            });
        }

        private static string ExtractFirstJsonContainer(string text)
        {
            int objStart = text.IndexOf('{');
            int arrStart = text.IndexOf('[');
            int start;
            char openCh;
            char closeCh;

            if (arrStart >= 0 && (objStart < 0 || arrStart < objStart))
            {
                start = arrStart;
                openCh = '[';
                closeCh = ']';
            }
            else if (objStart >= 0)
            {
                start = objStart;
                openCh = '{';
                closeCh = '}';
            }
            else
            {
                return string.Empty;
            }

            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = start; i < text.Length; i++)
            {
                char ch = text[i];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (ch == '\\' && inString)
                {
                    escaped = true;
                    continue;
                }
                if (ch == '"')
                {
                    inString = !inString;
                    continue;
                }
                if (inString) continue;

                if (ch == openCh) depth++;
                else if (ch == closeCh)
                {
                    depth--;
                    if (depth == 0)
                    {
                        return text.Substring(start, i - start + 1);
                    }
                }
            }

            return string.Empty;
        }

        private static bool TryGetString(IDictionary dict, string key, out string value)
        {
            value = string.Empty;
            if (dict == null || !dict.Contains(key) || dict[key] == null) return false;
            value = Convert.ToString(dict[key]);
            return true;
        }

        private static bool TryGetFloat(IDictionary dict, string key, out float value)
        {
            value = 0f;
            if (dict == null || !dict.Contains(key) || dict[key] == null) return false;
            try
            {
                value = Convert.ToSingle(dict[key]);
                return !float.IsNaN(value) && !float.IsInfinity(value);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is OverflowException)
            {
                return false;
            }
        }

        private static bool ContainsAny(string haystack, params string[] needles)
        {
            if (string.IsNullOrEmpty(haystack) || needles == null) return false;
            for (int i = 0; i < needles.Length; i++)
            {
                if (haystack.IndexOf(needles[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static string BuildDisplayTitle(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt)) return "Custom Dance";
            string trimmed = prompt.Trim();
            if (trimmed.Length <= 36) return trimmed;
            return trimmed.Substring(0, 33).TrimEnd() + "...";
        }

        public static string BuildSafeSlug(string input, string fallback = "custom_dance")
        {
            if (string.IsNullOrWhiteSpace(input)) return fallback;
            var sb = new StringBuilder(32);
            bool lastUnderscore = false;
            for (int i = 0; i < input.Length && sb.Length < 40; i++)
            {
                char ch = char.ToLowerInvariant(input[i]);
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    lastUnderscore = false;
                }
                else if (!lastUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    lastUnderscore = true;
                }
            }

            string slug = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(slug) ? fallback : slug;
        }

        public static float ClampBpm(float bpm)
        {
            if (float.IsNaN(bpm) || float.IsInfinity(bpm)) return 120f;
            return Math.Max(ChoreographySequenceSerializer.MinBpm, Math.Min(ChoreographySequenceSerializer.MaxBpm, bpm));
        }

        public static int ClampTotalBeats(int totalBeats)
        {
            return Math.Max(ChoreographySequenceSerializer.MinBeats, Math.Min(ChoreographySequenceSerializer.MaxBeats, totalBeats));
        }

        public static string GetDefaultDancesFolderPath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = UnityEngine.Application.persistentDataPath;
            }
            return Path.Combine(localAppData, "JoyfulPascal", "MiyukiDesktop", "dances");
        }
    }
}
