using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum WardrobeLayerSlot
    {
        Eyewear = 0,
        Headwear = 1,
        Neckwear = 2,
        Shoulders = 3
    }

    public enum BuiltInAccessoryId
    {
        None = 0,
        ScholarGlasses = 1,
        StarlightVisor = 2,
        VelvetRibbonBow = 3,
        WinterBeret = 4,
        SilkScarf = 5,
        CrystalChoker = 6,
        FrostCapelet = 7
    }

    public enum FabricWeaveMode
    {
        Smooth = 0,
        CottonTwill = 1,
        CozyKnit = 2,
        SilkSatin = 3,
        VelvetSheen = 4
    }

    public enum FabricPresetId
    {
        HonorAcademy = 0,
        MidnightVelvet = 1,
        SakuraSilk = 2,
        SnowflakeSatin = 3,
        CozyKnitWarm = 4,
        CyberNeon = 5,
        Custom = 6
    }

    public enum WardrobeMaterialSlotRole
    {
        Protected = 0,
        PrimaryFabric = 1,
        AccentFabric = 2,
        SheerFabric = 3,
        MetallicTrim = 4
    }

    [Serializable]
    public sealed class FabricStudioProfile
    {
        public string presetId = "HonorAcademy";
        public string weaveMode = "Smooth";
        public string primaryTintHex = "#FFFFFF";
        public string accentTintHex = "#FFFFFF";
        public float roughness01 = 0.72f;
        public float sheen01 = 0.0f;
        public float metallicTrim01 = 0.0f;

        public bool IsNeutralDefault =>
            string.Equals(presetId, "HonorAcademy", StringComparison.OrdinalIgnoreCase) &&
            WardrobeStudioCatalog.ParseWeaveMode(weaveMode) == FabricWeaveMode.Smooth &&
            string.Equals(WardrobeStudioCatalog.NormalizeHexColor(primaryTintHex, "#FFFFFF"), "#FFFFFF", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(WardrobeStudioCatalog.NormalizeHexColor(accentTintHex, "#FFFFFF"), "#FFFFFF", StringComparison.OrdinalIgnoreCase) &&
            sheen01 <= 0.005f &&
            metallicTrim01 <= 0.005f &&
            Mathf.Abs(roughness01 - 0.72f) <= 0.02f;

        public FabricStudioProfile Clone()
        {
            return new FabricStudioProfile
            {
                presetId = presetId,
                weaveMode = weaveMode,
                primaryTintHex = primaryTintHex,
                accentTintHex = accentTintHex,
                roughness01 = roughness01,
                sheen01 = sheen01,
                metallicTrim01 = metallicTrim01
            };
        }

        public static FabricStudioProfile CreateDefault() => WardrobeStudioCatalog.CreatePresetProfile(FabricPresetId.HonorAcademy);
    }

    [Serializable]
    public sealed class ModularLayerBinding
    {
        public WardrobeLayerSlot slot;
        public BuiltInAccessoryId builtInId;
        public string customGlbPath = string.Empty;
        public string displayName = string.Empty;
        public bool visible = true;
    }

    public readonly struct BuiltInAccessorySpec
    {
        public readonly BuiltInAccessoryId Id;
        public readonly WardrobeLayerSlot Slot;
        public readonly string IdString;
        public readonly string DisplayName;
        public readonly HumanBodyBones AttachBone;
        public readonly bool HideInAsmr;

        public BuiltInAccessorySpec(
            BuiltInAccessoryId id,
            WardrobeLayerSlot slot,
            string idString,
            string displayName,
            HumanBodyBones attachBone,
            bool hideInAsmr)
        {
            Id = id;
            Slot = slot;
            IdString = idString;
            DisplayName = displayName;
            AttachBone = attachBone;
            HideInAsmr = hideInAsmr;
        }
    }

    public readonly struct WardrobeStudioDiagnostics
    {
        public readonly string ActiveFabricPresetId;
        public readonly string ActiveWeaveMode;
        public readonly bool IsFabricNeutral;
        public readonly int CustomMaterialCount;
        public readonly int ProtectedMaterialCount;
        public readonly int ActiveModularLayerCount;
        public readonly int DisposedModularLayerCount;
        public readonly bool DeskChairCollidersEnabled;
        public readonly int StageColliderGroupCount;

        public WardrobeStudioDiagnostics(
            string activeFabricPresetId,
            string activeWeaveMode,
            bool isFabricNeutral,
            int customMaterialCount,
            int protectedMaterialCount,
            int activeModularLayerCount,
            int disposedModularLayerCount,
            bool deskChairCollidersEnabled,
            int stageColliderGroupCount)
        {
            ActiveFabricPresetId = activeFabricPresetId ?? "HonorAcademy";
            ActiveWeaveMode = activeWeaveMode ?? "Smooth";
            IsFabricNeutral = isFabricNeutral;
            CustomMaterialCount = customMaterialCount;
            ProtectedMaterialCount = protectedMaterialCount;
            ActiveModularLayerCount = activeModularLayerCount;
            DisposedModularLayerCount = disposedModularLayerCount;
            DeskChairCollidersEnabled = deskChairCollidersEnabled;
            StageColliderGroupCount = stageColliderGroupCount;
        }
    }

    /// <summary>
    /// Classifies avatar materials strictly so skin, face, eyes, brows/lashes, mouth, blush,
    /// nails, hair strands, and optical lenses are NEVER mutated by Live Fabric Studio.
    /// </summary>
    public static class MiyukiMaterialSlotClassifier
    {
        public static WardrobeMaterialSlotRole Classify(string rawMaterialName)
        {
            if (string.IsNullOrWhiteSpace(rawMaterialName))
            {
                return WardrobeMaterialSlotRole.Protected;
            }

            string m = rawMaterialName.Replace(" (Instance)", string.Empty).Trim().ToLowerInvariant();

            // Modular layered accessories are always customizable unless explicitly optical lenses
            if (m.StartsWith("miyukimodularlayer_", StringComparison.Ordinal))
            {
                if (m.Contains("lens") || m.Contains("glass_lens")) return WardrobeMaterialSlotRole.Protected;
                if (m.Contains("metal") || m.Contains("gold") || m.Contains("crystal") || m.Contains("brooch") || m.Contains("frame"))
                {
                    return WardrobeMaterialSlotRole.MetallicTrim;
                }
                if (m.Contains("sheer") || m.Contains("cape") || m.Contains("veil"))
                {
                    return WardrobeMaterialSlotRole.SheerFabric;
                }
                return WardrobeMaterialSlotRole.AccentFabric;
            }

            // Explicit non-clothing biological & optical protection (highest priority)
            bool isHairpin = m.Contains("hairpin");
            if (m.Contains("glasses_lens") || m.Contains("eyelash") || m.Contains("brow") ||
                m.Contains("lash") || m.Contains("eye_highlight") ||
                m.Contains("eyehighlight") || m.Contains("cornea") || m.Contains("iris") ||
                m.Contains("sclera") || m.Contains("pupil") || m.Contains("face_eye") ||
                m.Contains("mouth") || m.Contains("teeth") || m.Contains("tongue") ||
                m.Contains("lip") || m.Contains("blush") || m.Contains("cheek") ||
                m.Contains("scalp") || m.Contains("nail") || m.Contains("skin") || m.Contains("face"))
            {
                return WardrobeMaterialSlotRole.Protected;
            }

            if (m.Contains("eye") && !m.Contains("eyewear") && !m.Contains("glasses_frame") && !m.Contains("visor_frame"))
            {
                return WardrobeMaterialSlotRole.Protected;
            }

            if (!isHairpin && (m.Contains("hair") || m.Contains("bangs")))
            {
                return WardrobeMaterialSlotRole.Protected;
            }

            if (m.Contains("body") && !m.Contains("headphones_body"))
            {
                return WardrobeMaterialSlotRole.Protected;
            }

            // Customizable garment, sheer, trim, and accessory slots
            if (m.Contains("sheer") || m.Contains("crystal_ribbon"))
            {
                return WardrobeMaterialSlotRole.SheerFabric;
            }

            if (isHairpin || m.Contains("metallic") || m.Contains("crest") || m.Contains("tassel") ||
                m.Contains("brooch") || m.Contains("emblem") || m.Contains("glasses_frame") ||
                m.Contains("gold") || m.Contains("silver") || m.Contains("metal"))
            {
                return WardrobeMaterialSlotRole.MetallicTrim;
            }

            if (m.Contains("boot") || m.Contains("shoe") || m.Contains("leather") ||
                m.Contains("headphones_body") || m.Contains("ribbon") || m.Contains("scarf") ||
                m.Contains("beret") || m.Contains("hat") || m.Contains("bow") || m.Contains("acc_"))
            {
                return WardrobeMaterialSlotRole.AccentFabric;
            }

            if (m.Contains("uniform") || m.Contains("outfit") || m.Contains("dress") ||
                m.Contains("shirt") || m.Contains("knit") || m.Contains("sweater") ||
                m.Contains("skirt") || m.Contains("cloth") || m.Contains("jacket") ||
                m.Contains("coat") || m.Contains("sleeve") || m.Contains("collar") ||
                m.Contains("tops") || m.Contains("bottoms") || m.Contains("pants") ||
                m.Contains("idol") || m.Contains("cape") || m.Contains("fabric"))
            {
                return WardrobeMaterialSlotRole.PrimaryFabric;
            }

            // Default safe posture for unknown third-party VRM materials: do not risk tinting skin/eyes
            return WardrobeMaterialSlotRole.Protected;
        }

        public static bool IsProtected(string rawMaterialName) =>
            Classify(rawMaterialName) == WardrobeMaterialSlotRole.Protected;
    }

    public static class WardrobeStudioCatalog
    {
        public static readonly BuiltInAccessorySpec[] BuiltInAccessories =
        {
            new BuiltInAccessorySpec(BuiltInAccessoryId.ScholarGlasses, WardrobeLayerSlot.Eyewear, "ScholarGlasses", "Scholar Glasses", HumanBodyBones.Head, hideInAsmr: false),
            new BuiltInAccessorySpec(BuiltInAccessoryId.StarlightVisor, WardrobeLayerSlot.Eyewear, "StarlightVisor", "Starlight Visor", HumanBodyBones.Head, hideInAsmr: true),
            new BuiltInAccessorySpec(BuiltInAccessoryId.VelvetRibbonBow, WardrobeLayerSlot.Headwear, "VelvetRibbonBow", "Velvet Ribbon Bow", HumanBodyBones.Head, hideInAsmr: false),
            new BuiltInAccessorySpec(BuiltInAccessoryId.WinterBeret, WardrobeLayerSlot.Headwear, "WinterBeret", "Winter Beret", HumanBodyBones.Head, hideInAsmr: true),
            new BuiltInAccessorySpec(BuiltInAccessoryId.SilkScarf, WardrobeLayerSlot.Neckwear, "SilkScarf", "Silk Scarf", HumanBodyBones.Neck, hideInAsmr: true),
            new BuiltInAccessorySpec(BuiltInAccessoryId.CrystalChoker, WardrobeLayerSlot.Neckwear, "CrystalChoker", "Crystal Choker", HumanBodyBones.Neck, hideInAsmr: false),
            new BuiltInAccessorySpec(BuiltInAccessoryId.FrostCapelet, WardrobeLayerSlot.Shoulders, "FrostCapelet", "Frost Capelet", HumanBodyBones.UpperChest, hideInAsmr: true)
        };

        public static readonly string[] CanonicalPresetIds =
        {
            "HonorAcademy",
            "MidnightVelvet",
            "SakuraSilk",
            "SnowflakeSatin",
            "CozyKnitWarm",
            "CyberNeon"
        };

        public static readonly string[] CanonicalWeaveModes =
        {
            "Smooth",
            "CottonTwill",
            "CozyKnit",
            "SilkSatin",
            "VelvetSheen"
        };

        public static FabricStudioProfile CreatePresetProfile(FabricPresetId preset)
        {
            return preset switch
            {
                FabricPresetId.MidnightVelvet => new FabricStudioProfile
                {
                    presetId = "MidnightVelvet",
                    weaveMode = "VelvetSheen",
                    primaryTintHex = "#343B66",
                    accentTintHex = "#B898E8",
                    roughness01 = 0.84f,
                    sheen01 = 0.78f,
                    metallicTrim01 = 0.45f
                },
                FabricPresetId.SakuraSilk => new FabricStudioProfile
                {
                    presetId = "SakuraSilk",
                    weaveMode = "SilkSatin",
                    primaryTintHex = "#F7C8DA",
                    accentTintHex = "#FFEAF2",
                    roughness01 = 0.34f,
                    sheen01 = 0.62f,
                    metallicTrim01 = 0.25f
                },
                FabricPresetId.SnowflakeSatin => new FabricStudioProfile
                {
                    presetId = "SnowflakeSatin",
                    weaveMode = "SilkSatin",
                    primaryTintHex = "#CFEFFF",
                    accentTintHex = "#9AD9FF",
                    roughness01 = 0.30f,
                    sheen01 = 0.72f,
                    metallicTrim01 = 0.55f
                },
                FabricPresetId.CozyKnitWarm => new FabricStudioProfile
                {
                    presetId = "CozyKnitWarm",
                    weaveMode = "CozyKnit",
                    primaryTintHex = "#E6CCB2",
                    accentTintHex = "#C99A74",
                    roughness01 = 0.90f,
                    sheen01 = 0.28f,
                    metallicTrim01 = 0.05f
                },
                FabricPresetId.CyberNeon => new FabricStudioProfile
                {
                    presetId = "CyberNeon",
                    weaveMode = "CottonTwill",
                    primaryTintHex = "#293954",
                    accentTintHex = "#48F0FF",
                    roughness01 = 0.42f,
                    sheen01 = 0.50f,
                    metallicTrim01 = 0.88f
                },
                _ => new FabricStudioProfile
                {
                    presetId = "HonorAcademy",
                    weaveMode = "Smooth",
                    primaryTintHex = "#FFFFFF",
                    accentTintHex = "#FFFFFF",
                    roughness01 = 0.72f,
                    sheen01 = 0.0f,
                    metallicTrim01 = 0.0f
                }
            };
        }

        public static FabricStudioProfile CreatePresetProfile(string rawPresetId) =>
            CreatePresetProfile(ParsePresetId(rawPresetId));

        public static FabricPresetId ParsePresetId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return FabricPresetId.HonorAcademy;
            string clean = raw.Trim().Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            return clean switch
            {
                "midnightvelvet" => FabricPresetId.MidnightVelvet,
                "sakurasilk" => FabricPresetId.SakuraSilk,
                "snowflakesatin" => FabricPresetId.SnowflakeSatin,
                "cozyknitwarm" => FabricPresetId.CozyKnitWarm,
                "cyberneon" => FabricPresetId.CyberNeon,
                "custom" => FabricPresetId.Custom,
                _ => FabricPresetId.HonorAcademy
            };
        }

        public static string ToPresetIdString(FabricPresetId id)
        {
            return id switch
            {
                FabricPresetId.MidnightVelvet => "MidnightVelvet",
                FabricPresetId.SakuraSilk => "SakuraSilk",
                FabricPresetId.SnowflakeSatin => "SnowflakeSatin",
                FabricPresetId.CozyKnitWarm => "CozyKnitWarm",
                FabricPresetId.CyberNeon => "CyberNeon",
                FabricPresetId.Custom => "Custom",
                _ => "HonorAcademy"
            };
        }

        public static FabricWeaveMode ParseWeaveMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return FabricWeaveMode.Smooth;
            string clean = raw.Trim().Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            return clean switch
            {
                "cottontwill" or "twill" or "cotton" => FabricWeaveMode.CottonTwill,
                "cozyknit" or "knit" => FabricWeaveMode.CozyKnit,
                "silksatin" or "silk" or "satin" => FabricWeaveMode.SilkSatin,
                "velvetsheen" or "velvet" => FabricWeaveMode.VelvetSheen,
                _ => FabricWeaveMode.Smooth
            };
        }

        public static string ToWeaveModeString(FabricWeaveMode mode)
        {
            return mode switch
            {
                FabricWeaveMode.CottonTwill => "CottonTwill",
                FabricWeaveMode.CozyKnit => "CozyKnit",
                FabricWeaveMode.SilkSatin => "SilkSatin",
                FabricWeaveMode.VelvetSheen => "VelvetSheen",
                _ => "Smooth"
            };
        }

        public static WardrobeLayerSlot ParseLayerSlot(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return WardrobeLayerSlot.Headwear;
            string clean = raw.Trim().ToLowerInvariant();
            return clean switch
            {
                "eyewear" or "eyes" or "glasses" => WardrobeLayerSlot.Eyewear,
                "neckwear" or "neck" or "scarf" or "choker" => WardrobeLayerSlot.Neckwear,
                "shoulders" or "shoulder" or "cape" or "capelet" => WardrobeLayerSlot.Shoulders,
                _ => WardrobeLayerSlot.Headwear
            };
        }

        public static string ToLayerSlotString(WardrobeLayerSlot slot)
        {
            return slot switch
            {
                WardrobeLayerSlot.Eyewear => "Eyewear",
                WardrobeLayerSlot.Neckwear => "Neckwear",
                WardrobeLayerSlot.Shoulders => "Shoulders",
                _ => "Headwear"
            };
        }

        public static BuiltInAccessoryId ParseAccessoryId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return BuiltInAccessoryId.None;
            string clean = raw.Trim().Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            return clean switch
            {
                "scholarglasses" => BuiltInAccessoryId.ScholarGlasses,
                "starlightvisor" => BuiltInAccessoryId.StarlightVisor,
                "velvetribbonbow" => BuiltInAccessoryId.VelvetRibbonBow,
                "winterberet" => BuiltInAccessoryId.WinterBeret,
                "silkscarf" => BuiltInAccessoryId.SilkScarf,
                "crystalchoker" => BuiltInAccessoryId.CrystalChoker,
                "frostcapelet" => BuiltInAccessoryId.FrostCapelet,
                _ => BuiltInAccessoryId.None
            };
        }

        public static string ToAccessoryIdString(BuiltInAccessoryId id)
        {
            return id switch
            {
                BuiltInAccessoryId.ScholarGlasses => "ScholarGlasses",
                BuiltInAccessoryId.StarlightVisor => "StarlightVisor",
                BuiltInAccessoryId.VelvetRibbonBow => "VelvetRibbonBow",
                BuiltInAccessoryId.WinterBeret => "WinterBeret",
                BuiltInAccessoryId.SilkScarf => "SilkScarf",
                BuiltInAccessoryId.CrystalChoker => "CrystalChoker",
                BuiltInAccessoryId.FrostCapelet => "FrostCapelet",
                _ => "None"
            };
        }

        public static bool TryGetAccessorySpec(BuiltInAccessoryId id, out BuiltInAccessorySpec spec)
        {
            for (int i = 0; i < BuiltInAccessories.Length; i++)
            {
                if (BuiltInAccessories[i].Id == id)
                {
                    spec = BuiltInAccessories[i];
                    return true;
                }
            }
            spec = default;
            return false;
        }

        public static BuiltInAccessoryId NormalizeAccessoryForSlot(WardrobeLayerSlot slot, string rawId)
        {
            BuiltInAccessoryId parsed = ParseAccessoryId(rawId);
            if (parsed == BuiltInAccessoryId.None) return BuiltInAccessoryId.None;
            if (TryGetAccessorySpec(parsed, out BuiltInAccessorySpec spec) && spec.Slot == slot)
            {
                return parsed;
            }
            return BuiltInAccessoryId.None;
        }

        public static FabricStudioProfile SanitizeProfile(FabricStudioProfile input)
        {
            FabricStudioProfile src = input ?? FabricStudioProfile.CreateDefault();
            return new FabricStudioProfile
            {
                presetId = ToPresetIdString(ParsePresetId(src.presetId)),
                weaveMode = ToWeaveModeString(ParseWeaveMode(src.weaveMode)),
                primaryTintHex = NormalizeHexColor(src.primaryTintHex, "#FFFFFF"),
                accentTintHex = NormalizeHexColor(src.accentTintHex, "#FFFFFF"),
                roughness01 = Sanitize01(src.roughness01, 0.72f),
                sheen01 = Sanitize01(src.sheen01, 0.0f),
                metallicTrim01 = Sanitize01(src.metallicTrim01, 0.0f)
            };
        }

        public static string NormalizeHexColor(string raw, string fallback = "#FFFFFF")
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string s = raw.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6) return fallback;
            for (int i = 0; i < 6; i++)
            {
                char ch = s[i];
                bool isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
                if (!isHex) return fallback;
            }
            return "#" + s.ToUpperInvariant();
        }

        public static Color ParseHexColor(string raw, Color fallback)
        {
            string norm = NormalizeHexColor(raw, string.Empty);
            if (norm.Length != 7) return fallback;
            if (byte.TryParse(norm.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
                byte.TryParse(norm.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
                byte.TryParse(norm.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                return new Color(r / 255f, g / 255f, b / 255f, 1f);
            }
            return fallback;
        }

        private static float Sanitize01(float val, float fallback)
        {
            if (float.IsNaN(val) || float.IsInfinity(val)) return fallback;
            return Mathf.Clamp01(val);
        }
    }
}
