using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    [Serializable]
    public sealed class ChoreographyMoveDefinition
    {
        public string Id { get; }
        public string ShortLabel { get; }
        public string DisplayName { get; }
        public string ClipName { get; }
        public float ClipStartOffsetSec { get; }
        public string DefaultExpression { get; }
        public float DefaultEnergyScale { get; }
        public string ColorHex { get; }

        public ChoreographyMoveDefinition(
            string id,
            string shortLabel,
            string displayName,
            string clipName,
            float clipStartOffsetSec,
            string defaultExpression,
            float defaultEnergyScale,
            string colorHex)
        {
            Id = id;
            ShortLabel = shortLabel;
            DisplayName = displayName;
            ClipName = clipName;
            ClipStartOffsetSec = clipStartOffsetSec;
            DefaultExpression = defaultExpression;
            DefaultEnergyScale = defaultEnergyScale;
            ColorHex = colorHex;
        }
    }

    public static class ChoreographyMoveCatalog
    {
        public const string DefaultMoveId = "IdolWave";

        private static readonly ChoreographyMoveDefinition[] CatalogMoves =
        {
            new ChoreographyMoveDefinition("IdolWave", "Wave", "Idol Wave", MiyukiDanceController.CrystalIdolStepId, 0.0f, "happy", 1.00f, "#38BDF8"),
            new ChoreographyMoveDefinition("StarSpin", "Spin", "Star Spin", MiyukiDanceController.CrystalIdolStepId, 3.5f, "surprised", 1.15f, "#F472B6"),
            new ChoreographyMoveDefinition("CrystalPose", "Pose", "Crystal Pose", MiyukiDanceController.CrystalIdolStepId, 17.0f, "happy", 1.05f, "#38BDF8"),
            new ChoreographyMoveDefinition("PopBounce", "Bounce", "Pop Bounce", MiyukiDanceController.CozyPopGrooveId, 0.0f, "happy", 1.05f, "#34D399"),
            new ChoreographyMoveDefinition("StepTouch", "Step", "Step Touch", MiyukiDanceController.CozyPopGrooveId, 16.5f, "neutral", 0.95f, "#34D399"),
            new ChoreographyMoveDefinition("ArmGroove", "Groove", "Arm Groove", MiyukiDanceController.CozyPopGrooveId, 9.5f, "happy", 1.10f, "#FBBF24"),
            new ChoreographyMoveDefinition("MellowSway", "Sway", "Mellow Sway", MiyukiDanceController.MellowSwayId, 0.0f, "relaxed", 0.85f, "#A78BFA"),
            new ChoreographyMoveDefinition("GentleTurn", "Turn", "Gentle Turn", MiyukiDanceController.MellowSwayId, 9.0f, "relaxed", 0.90f, "#A78BFA"),
            new ChoreographyMoveDefinition("HeartFinale", "Finale", "Heart Finale", MiyukiDanceController.CrystalIdolStepId, 26.0f, "happy", 1.20f, "#F472B6"),
            new ChoreographyMoveDefinition("RestHold", "Hold", "Rest Hold", MiyukiDanceController.MellowSwayId, 16.5f, "neutral", 0.75f, "#94A3B8")
        };

        private static readonly Dictionary<string, ChoreographyMoveDefinition> ByLookupKey = BuildLookup();

        public static IReadOnlyList<ChoreographyMoveDefinition> Moves => CatalogMoves;

        private static Dictionary<string, ChoreographyMoveDefinition> BuildLookup()
        {
            var dict = new Dictionary<string, ChoreographyMoveDefinition>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < CatalogMoves.Length; i++)
            {
                ChoreographyMoveDefinition def = CatalogMoves[i];
                dict[def.Id] = def;
                dict[def.ShortLabel] = def;
                dict[def.DisplayName] = def;
                dict[def.DisplayName.Replace(" ", string.Empty)] = def;
            }
            return dict;
        }

        public static bool TryGetById(string id, out ChoreographyMoveDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                definition = null;
                return false;
            }
            return ByLookupKey.TryGetValue(id.Trim(), out definition);
        }

        public static string NormalizeMoveId(string rawId)
        {
            if (TryGetById(rawId, out ChoreographyMoveDefinition def))
            {
                return def.Id;
            }
            return DefaultMoveId;
        }

        public static ChoreographyMoveDefinition GetByIdOrDefault(string rawId)
        {
            if (TryGetById(rawId, out ChoreographyMoveDefinition def))
            {
                return def;
            }
            return CatalogMoves[0];
        }
    }

    [Serializable]
    public sealed class ChoreographyBeatSlot
    {
        public int beatIndex;
        public string moveId = ChoreographyMoveCatalog.DefaultMoveId;
        public string expression = "happy";
        public string cameraCue = "Auto";
        public float energyScale = 1.0f;

        public ChoreographyBeatSlot Clone()
        {
            return new ChoreographyBeatSlot
            {
                beatIndex = beatIndex,
                moveId = moveId,
                expression = expression,
                cameraCue = cameraCue,
                energyScale = energyScale
            };
        }
    }

    [Serializable]
    public sealed class ChoreographySequenceDto
    {
        public int schemaVersion = 1;
        public string id = string.Empty;
        public string title = "Custom Choreography";
        public float bpm = 120f;
        public int totalBeats = 16;
        public string stageMode = "CozyRoomOpenFloor";
        public string promptSummary = string.Empty;
        public List<ChoreographyBeatSlot> slots = new List<ChoreographyBeatSlot>();

        public ChoreographySequenceDto Clone()
        {
            var copy = new ChoreographySequenceDto
            {
                schemaVersion = schemaVersion,
                id = id,
                title = title,
                bpm = bpm,
                totalBeats = totalBeats,
                stageMode = stageMode,
                promptSummary = promptSummary,
                slots = new List<ChoreographyBeatSlot>(slots != null ? slots.Count : 0)
            };
            if (slots != null)
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i] != null)
                    {
                        copy.slots.Add(slots[i].Clone());
                    }
                }
            }
            return copy;
        }
    }

    public static class ChoreographySequenceSerializer
    {
        public const int MaxJsonUtf8Bytes = 256 * 1024;
        public const float MinBpm = 60f;
        public const float MaxBpm = 180f;
        public const int MinBeats = 8;
        public const int MaxBeats = 64;

        private static readonly HashSet<string> ValidExpressions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "neutral", "happy", "angry", "sad", "relaxed", "surprised"
        };

        private static readonly HashSet<string> ValidCameraCues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Auto", "Wide", "Close", "Orbit", "Low"
        };

        public static string ToJson(ChoreographySequenceDto sequence, bool prettyPrint = true)
        {
            ChoreographySequenceDto sanitized = Sanitize(sequence);
            return JsonUtility.ToJson(sanitized, prettyPrint);
        }

        public static bool TryFromJson(string json, out ChoreographySequenceDto sequence, out string error)
        {
            sequence = null;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "Choreography JSON is empty.";
                return false;
            }

            if (Encoding.UTF8.GetByteCount(json) > MaxJsonUtf8Bytes)
            {
                error = $"Choreography JSON exceeds {MaxJsonUtf8Bytes} byte safety limit.";
                return false;
            }

            string trimmed = json.TrimStart();
            if (!trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                error = "Choreography JSON must be an object.";
                return false;
            }

            try
            {
                ChoreographySequenceDto parsed = JsonUtility.FromJson<ChoreographySequenceDto>(trimmed);
                if (parsed == null)
                {
                    error = "Failed to deserialize choreography JSON.";
                    return false;
                }

                bool hasSlots = parsed.slots != null && parsed.slots.Count > 0;
                bool hasIdentity = !string.IsNullOrWhiteSpace(parsed.id) || !string.IsNullOrWhiteSpace(parsed.title);
                if (!hasSlots && !hasIdentity)
                {
                    error = "Choreography JSON lacks required choreography fields.";
                    return false;
                }

                sequence = Sanitize(parsed);
                return true;
            }
            catch (Exception ex)
            {
                error = $"Invalid choreography JSON: {ex.Message}";
                return false;
            }
        }

        public static ChoreographySequenceDto Sanitize(ChoreographySequenceDto input)
        {
            ChoreographySequenceDto src = input ?? new ChoreographySequenceDto();

            float safeBpm = float.IsNaN(src.bpm) || float.IsInfinity(src.bpm)
                ? 120f
                : Mathf.Clamp(src.bpm, MinBpm, MaxBpm);

            int safeBeats = src.totalBeats <= 0
                ? 16
                : Mathf.Clamp(src.totalBeats, MinBeats, MaxBeats);

            string safeId = string.IsNullOrWhiteSpace(src.id)
                ? Guid.NewGuid().ToString("N")
                : src.id.Trim();
            if (safeId.Length > 64) safeId = safeId.Substring(0, 64);

            string safeTitle = string.IsNullOrWhiteSpace(src.title)
                ? "Custom Choreography"
                : src.title.Trim();
            if (safeTitle.Length > 80) safeTitle = safeTitle.Substring(0, 80);

            string safePrompt = string.IsNullOrWhiteSpace(src.promptSummary)
                ? string.Empty
                : src.promptSummary.Trim();
            if (safePrompt.Length > 240) safePrompt = safePrompt.Substring(0, 240);

            string safeStage = NormalizeStageMode(src.stageMode);

            var slotByBeat = new Dictionary<int, ChoreographyBeatSlot>(safeBeats);
            if (src.slots != null)
            {
                for (int i = 0; i < src.slots.Count; i++)
                {
                    ChoreographyBeatSlot rawSlot = src.slots[i];
                    if (rawSlot == null) continue;
                    int idx = rawSlot.beatIndex >= 0 && rawSlot.beatIndex < safeBeats
                        ? rawSlot.beatIndex
                        : (i < safeBeats && !slotByBeat.ContainsKey(i) ? i : -1);
                    if (idx >= 0 && idx < safeBeats)
                    {
                        slotByBeat[idx] = rawSlot;
                    }
                }
            }

            var denseSlots = new List<ChoreographyBeatSlot>(safeBeats);
            for (int beat = 0; beat < safeBeats; beat++)
            {
                slotByBeat.TryGetValue(beat, out ChoreographyBeatSlot existing);
                string moveId = ChoreographyMoveCatalog.NormalizeMoveId(existing?.moveId);
                ChoreographyMoveDefinition moveDef = ChoreographyMoveCatalog.GetByIdOrDefault(moveId);

                string expr = NormalizeExpression(existing?.expression, moveDef.DefaultExpression);
                string camCue = NormalizeCameraCue(existing?.cameraCue);
                float energy = existing == null || float.IsNaN(existing.energyScale) || float.IsInfinity(existing.energyScale)
                    ? moveDef.DefaultEnergyScale
                    : Mathf.Clamp(existing.energyScale, 0.4f, 1.8f);

                denseSlots.Add(new ChoreographyBeatSlot
                {
                    beatIndex = beat,
                    moveId = moveDef.Id,
                    expression = expr,
                    cameraCue = camCue,
                    energyScale = energy
                });
            }

            return new ChoreographySequenceDto
            {
                schemaVersion = 1,
                id = safeId,
                title = safeTitle,
                bpm = safeBpm,
                totalBeats = safeBeats,
                stageMode = safeStage,
                promptSummary = safePrompt,
                slots = denseSlots
            };
        }

        public static string NormalizeExpression(string raw, string fallback = "happy")
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                string trimmed = raw.Trim().ToLowerInvariant();
                if (ValidExpressions.Contains(trimmed))
                {
                    return trimmed;
                }
            }
            return !string.IsNullOrWhiteSpace(fallback) && ValidExpressions.Contains(fallback)
                ? fallback.ToLowerInvariant()
                : "happy";
        }

        public static string NormalizeCameraCue(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                string trimmed = raw.Trim();
                foreach (string valid in ValidCameraCues)
                {
                    if (string.Equals(valid, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        return valid;
                    }
                }
            }
            return "Auto";
        }

        public static string NormalizeStageMode(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                string norm = raw.Trim().ToLowerInvariant();
                if (norm.Contains("holo") || norm.Contains("crystal"))
                {
                    return "CrystalHoloStage";
                }
            }
            return "CozyRoomOpenFloor";
        }
    }
}
