using System;
using System.IO;

namespace JoyfulPascal.Miyuki.Core
{
    public enum DeskKeepsakeKind
    {
        CrystalSnowflake = 0,
        SakuraPrism = 1,
        StarlightOrrery = 2,
        AcademyCrest = 3
    }

    public enum DeskTeacupStyle
    {
        PorcelainSnowflake = 0,
        SakuraBlush = 1,
        MidnightGold = 2,
        MatchaCeramic = 3
    }

    public enum DeskWallArtPreset
    {
        AcademyCrestArt = 0,
        WinterGardenArt = 1,
        StarlightChartArt = 2,
        CustomImage = 3
    }

    /// <summary>
    /// Parsing, display formatting, cycling, and safe path validation helpers for Cozy Desk slots.
    /// </summary>
    public static class DeskSlotHelper
    {
        public const int MaxCustomWallArtBytes = 10 * 1024 * 1024;

        public static DeskKeepsakeKind ParseKeepsake(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskKeepsakeKind.CrystalSnowflake;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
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
            _ => "CrystalSnowflake"
        };

        public static string ToKeepsakeDisplayName(DeskKeepsakeKind kind) => kind switch
        {
            DeskKeepsakeKind.SakuraPrism => "Sakura Prism",
            DeskKeepsakeKind.StarlightOrrery => "Starlight Orrery",
            DeskKeepsakeKind.AcademyCrest => "Academy Crest",
            _ => "Crystal Snowflake"
        };

        public static DeskKeepsakeKind CycleNextKeepsake(string currentRaw)
        {
            DeskKeepsakeKind cur = ParseKeepsake(currentRaw);
            return (DeskKeepsakeKind)(((int)cur + 1) % 4);
        }

        public static DeskTeacupStyle ParseTeacupStyle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskTeacupStyle.PorcelainSnowflake;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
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
            _ => "PorcelainSnowflake"
        };

        public static string ToTeacupDisplayName(DeskTeacupStyle style) => style switch
        {
            DeskTeacupStyle.SakuraBlush => "Sakura Blush",
            DeskTeacupStyle.MidnightGold => "Midnight Gold",
            DeskTeacupStyle.MatchaCeramic => "Matcha Ceramic",
            _ => "Porcelain Snowflake"
        };

        public static DeskTeacupStyle CycleNextTeacupStyle(string currentRaw)
        {
            DeskTeacupStyle cur = ParseTeacupStyle(currentRaw);
            return (DeskTeacupStyle)(((int)cur + 1) % 4);
        }

        public static DeskWallArtPreset ParseWallArtPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DeskWallArtPreset.AcademyCrestArt;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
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
            _ => "AcademyCrestArt"
        };

        public static string ToWallArtDisplayName(DeskWallArtPreset preset) => preset switch
        {
            DeskWallArtPreset.WinterGardenArt => "Winter Garden",
            DeskWallArtPreset.StarlightChartArt => "Starlight Chart",
            DeskWallArtPreset.CustomImage => "Custom Art",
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
