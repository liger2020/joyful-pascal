using System;
using System.IO;

namespace JoyfulPascal.Miyuki.Core
{
    public enum DeskKeepsakeKind
    {
        CrystalSnowflake = 0,
        SakuraPrism = 1,
        StarlightOrrery = 2,
        AcademyCrest = 3,
        MilestoneLantern = 4,
        MemoryHourglass = 5
    }

    public enum DeskTeacupStyle
    {
        PorcelainSnowflake = 0,
        SakuraBlush = 1,
        MidnightGold = 2,
        MatchaCeramic = 3,
        AuroraGlaze = 4,
        KintsugiGold = 5
    }

    public enum DeskWallArtPreset
    {
        AcademyCrestArt = 0,
        WinterGardenArt = 1,
        StarlightChartArt = 2,
        CustomImage = 3,
        PhotoDiaryMemory = 4
    }

    public enum DeskMemorySlotKind
    {
        None = 0,
        WallArtFrame = 1,
        DeskKeepsake = 2
    }

    /// <summary>
    /// Parsing, display formatting, cycling, and safe path validation helpers for Cozy Desk slots.
    /// </summary>
    public static class DeskSlotHelper
    {
        public const int MaxCustomWallArtBytes = 10 * 1024 * 1024;
        public const int MaxLivingWallArtDimPx = 512;

        public static readonly string[] DefaultUnlockedKeepsakeIds =
        {
            "AcademyCrest",
            "CrystalSnowflake",
            "SakuraPrism",
            "StarlightOrrery"
        };

        public static readonly string[] DefaultUnlockedTeacupIds =
        {
            "MatchaCeramic",
            "MidnightGold",
            "PorcelainSnowflake",
            "SakuraBlush"
        };

        public static readonly string[] MilestoneKeepsakeUnlockOrder =
        {
            "MilestoneLantern",
            "MemoryHourglass"
        };

        public static readonly string[] MilestoneTeacupUnlockOrder =
        {
            "AuroraGlaze",
            "KintsugiGold"
        };

        public static DeskKeepsakeKind ParseKeepsake(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskKeepsakeKind.CrystalSnowflake;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (n.Contains("lantern")) return DeskKeepsakeKind.MilestoneLantern;
            if (n.Contains("hourglass")) return DeskKeepsakeKind.MemoryHourglass;
            if (n.Contains("sakura") || n.Contains("prism")) return DeskKeepsakeKind.SakuraPrism;
            if (n.Contains("starlight") || n.Contains("orrery")) return DeskKeepsakeKind.StarlightOrrery;
            if (n.Contains("academy") || n.Contains("crest")) return DeskKeepsakeKind.AcademyCrest;
            return DeskKeepsakeKind.CrystalSnowflake;
        }

        public static string ToKeepsakeId(DeskKeepsakeKind kind) => kind switch
        {
            DeskKeepsakeKind.SakuraPrism => "SakuraPrism",
            DeskKeepsakeKind.StarlightOrrery => "StarlightOrrery",
            DeskKeepsakeKind.AcademyCrest => "AcademyCrest",
            DeskKeepsakeKind.MilestoneLantern => "MilestoneLantern",
            DeskKeepsakeKind.MemoryHourglass => "MemoryHourglass",
            _ => "CrystalSnowflake"
        };

        public static string ToKeepsakeDisplayName(DeskKeepsakeKind kind) => kind switch
        {
            DeskKeepsakeKind.SakuraPrism => "Sakura Prism",
            DeskKeepsakeKind.StarlightOrrery => "Starlight Orrery",
            DeskKeepsakeKind.AcademyCrest => "Academy Crest",
            DeskKeepsakeKind.MilestoneLantern => "Milestone Lantern ★",
            DeskKeepsakeKind.MemoryHourglass => "Memory Hourglass ★",
            _ => "Crystal Snowflake"
        };

        public static DeskKeepsakeKind CycleNextKeepsake(string currentRaw)
        {
            DeskKeepsakeKind cur = ParseKeepsake(currentRaw);
            return (DeskKeepsakeKind)(((int)cur + 1) % 4);
        }

        public static DeskKeepsakeKind CycleNextUnlockedKeepsake(string currentRaw, System.Collections.Generic.IReadOnlyList<string> unlockedIds)
        {
            var ordered = new System.Collections.Generic.List<DeskKeepsakeKind>
            {
                DeskKeepsakeKind.CrystalSnowflake,
                DeskKeepsakeKind.SakuraPrism,
                DeskKeepsakeKind.StarlightOrrery,
                DeskKeepsakeKind.AcademyCrest
            };
            if (unlockedIds != null)
            {
                for (int i = 0; i < MilestoneKeepsakeUnlockOrder.Length; i++)
                {
                    string id = MilestoneKeepsakeUnlockOrder[i];
                    for (int j = 0; j < unlockedIds.Count; j++)
                    {
                        if (string.Equals(unlockedIds[j], id, StringComparison.OrdinalIgnoreCase))
                        {
                            ordered.Add(ParseKeepsake(id));
                            break;
                        }
                    }
                }
            }
            DeskKeepsakeKind cur = ParseKeepsake(currentRaw);
            int idx = ordered.IndexOf(cur);
            return ordered[(idx + 1) % ordered.Count];
        }

        public static DeskTeacupStyle ParseTeacupStyle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskTeacupStyle.PorcelainSnowflake;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (n.Contains("aurora")) return DeskTeacupStyle.AuroraGlaze;
            if (n.Contains("kintsugi")) return DeskTeacupStyle.KintsugiGold;
            if (n.Contains("sakura") || n.Contains("blush")) return DeskTeacupStyle.SakuraBlush;
            if (n.Contains("midnight") || n.Contains("gold")) return DeskTeacupStyle.MidnightGold;
            if (n.Contains("matcha") || n.Contains("ceramic")) return DeskTeacupStyle.MatchaCeramic;
            return DeskTeacupStyle.PorcelainSnowflake;
        }

        public static string ToTeacupStyleId(DeskTeacupStyle style) => style switch
        {
            DeskTeacupStyle.SakuraBlush => "SakuraBlush",
            DeskTeacupStyle.MidnightGold => "MidnightGold",
            DeskTeacupStyle.MatchaCeramic => "MatchaCeramic",
            DeskTeacupStyle.AuroraGlaze => "AuroraGlaze",
            DeskTeacupStyle.KintsugiGold => "KintsugiGold",
            _ => "PorcelainSnowflake"
        };

        public static string ToTeacupDisplayName(DeskTeacupStyle style) => style switch
        {
            DeskTeacupStyle.SakuraBlush => "Sakura Blush",
            DeskTeacupStyle.MidnightGold => "Midnight Gold",
            DeskTeacupStyle.MatchaCeramic => "Matcha Ceramic",
            DeskTeacupStyle.AuroraGlaze => "Aurora Glaze ★",
            DeskTeacupStyle.KintsugiGold => "Kintsugi Gold ★",
            _ => "Porcelain Snowflake"
        };

        public static DeskTeacupStyle CycleNextTeacupStyle(string currentRaw)
        {
            DeskTeacupStyle cur = ParseTeacupStyle(currentRaw);
            return (DeskTeacupStyle)(((int)cur + 1) % 4);
        }

        public static DeskTeacupStyle CycleNextUnlockedTeacupStyle(string currentRaw, System.Collections.Generic.IReadOnlyList<string> unlockedIds)
        {
            var ordered = new System.Collections.Generic.List<DeskTeacupStyle>
            {
                DeskTeacupStyle.PorcelainSnowflake,
                DeskTeacupStyle.SakuraBlush,
                DeskTeacupStyle.MidnightGold,
                DeskTeacupStyle.MatchaCeramic
            };
            if (unlockedIds != null)
            {
                for (int i = 0; i < MilestoneTeacupUnlockOrder.Length; i++)
                {
                    string id = MilestoneTeacupUnlockOrder[i];
                    for (int j = 0; j < unlockedIds.Count; j++)
                    {
                        if (string.Equals(unlockedIds[j], id, StringComparison.OrdinalIgnoreCase))
                        {
                            ordered.Add(ParseTeacupStyle(id));
                            break;
                        }
                    }
                }
            }
            DeskTeacupStyle cur = ParseTeacupStyle(currentRaw);
            int idx = ordered.IndexOf(cur);
            return ordered[(idx + 1) % ordered.Count];
        }

        public static DeskWallArtPreset ParseWallArtPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskWallArtPreset.AcademyCrestArt;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (n.Contains("photodiary") || n.Contains("memory")) return DeskWallArtPreset.PhotoDiaryMemory;
            if (n.Contains("winter") || n.Contains("garden")) return DeskWallArtPreset.WinterGardenArt;
            if (n.Contains("starlight") || n.Contains("chart")) return DeskWallArtPreset.StarlightChartArt;
            if (n.Contains("custom")) return DeskWallArtPreset.CustomImage;
            return DeskWallArtPreset.AcademyCrestArt;
        }

        public static string ToWallArtPresetId(DeskWallArtPreset preset) => preset switch
        {
            DeskWallArtPreset.WinterGardenArt => "WinterGardenArt",
            DeskWallArtPreset.StarlightChartArt => "StarlightChartArt",
            DeskWallArtPreset.CustomImage => "CustomImage",
            DeskWallArtPreset.PhotoDiaryMemory => "PhotoDiaryMemory",
            _ => "AcademyCrestArt"
        };

        public static string ToWallArtDisplayName(DeskWallArtPreset preset) => preset switch
        {
            DeskWallArtPreset.WinterGardenArt => "Winter Garden",
            DeskWallArtPreset.StarlightChartArt => "Starlight Chart",
            DeskWallArtPreset.CustomImage => "Custom Art",
            DeskWallArtPreset.PhotoDiaryMemory => "Framed Memory",
            _ => "Academy Crest"
        };

        public static DeskWallArtPreset CycleNextWallArtPreset(string currentRaw)
        {
            DeskWallArtPreset cur = ParseWallArtPreset(currentRaw);
            return cur switch
            {
                DeskWallArtPreset.AcademyCrestArt => DeskWallArtPreset.WinterGardenArt,
                DeskWallArtPreset.WinterGardenArt => DeskWallArtPreset.StarlightChartArt,
                _ => DeskWallArtPreset.AcademyCrestArt
            };
        }

        public static bool IsSafeWallArtPath(string path, out string canonicalPath, out string error)
        {
            canonicalPath = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "Empty wall art path.";
                return false;
            }

            string trimmed = path.Trim();
            if (trimmed.Contains(".."))
            {
                error = "Path traversal ('..') is not allowed.";
                return false;
            }

            try
            {
                canonicalPath = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            string ext = Path.GetExtension(canonicalPath).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg")
            {
                error = "Only .png, .jpg, or .jpeg files are supported.";
                return false;
            }

            if (!File.Exists(canonicalPath))
            {
                error = "Wall art image file not found.";
                return false;
            }

            var info = new FileInfo(canonicalPath);
            if (info.Length <= 0 || info.Length > MaxCustomWallArtBytes)
            {
                error = $"Wall art image must be between 1 byte and {MaxCustomWallArtBytes} bytes.";
                return false;
            }

            return true;
        }
    }
}
