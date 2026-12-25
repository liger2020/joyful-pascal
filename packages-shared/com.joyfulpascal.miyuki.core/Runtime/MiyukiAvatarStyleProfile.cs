using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum AvatarRenderStyleMode
    {
        Auto = 0,
        AnimeToon = 1,
        SemiRealisticPbr = 2
    }

    public enum ResolvedAvatarRenderProfile
    {
        AnimeToon = 0,
        SemiRealisticPbr = 1
    }

    public readonly struct AvatarStyleDetectionReport
    {
        public AvatarRenderStyleMode RequestedMode { get; }
        public ResolvedAvatarRenderProfile ResolvedProfile { get; }
        public int AnimeMaterialCount { get; }
        public int PbrMaterialCount { get; }
        public int TotalMaterialCount { get; }
        public string Reason { get; }

        public AvatarStyleDetectionReport(
            AvatarRenderStyleMode requestedMode,
            ResolvedAvatarRenderProfile resolvedProfile,
            int animeMaterialCount,
            int pbrMaterialCount,
            int totalMaterialCount,
            string reason)
        {
            RequestedMode = requestedMode;
            ResolvedProfile = resolvedProfile;
            AnimeMaterialCount = animeMaterialCount;
            PbrMaterialCount = pbrMaterialCount;
            TotalMaterialCount = totalMaterialCount;
            Reason = reason ?? string.Empty;
        }
    }

    public static class AvatarStyleProfileHelper
    {
        public const string ModeAuto = "Auto";
        public const string ModeAnimeToon = "AnimeToon";
        public const string ModeSemiRealisticPbr = "SemiRealisticPBR";

        public static AvatarRenderStyleMode ParseMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return AvatarRenderStyleMode.Auto;
            string token = raw.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
            if (token == "animetoon" || token == "animecel" || token == "anime" || token == "toon" || token == "cel")
            {
                return AvatarRenderStyleMode.AnimeToon;
            }
            if (token == "semirealisticpbr" || token == "semirealpbr" || token == "pbr" || token == "semirealistic" || token == "realistic")
            {
                return AvatarRenderStyleMode.SemiRealisticPbr;
            }
            return AvatarRenderStyleMode.Auto;
        }

        public static string NormalizeMode(string raw)
        {
            return ToConfigString(ParseMode(raw));
        }

        public static string ToConfigString(AvatarRenderStyleMode mode)
        {
            return mode switch
            {
                AvatarRenderStyleMode.AnimeToon => ModeAnimeToon,
                AvatarRenderStyleMode.SemiRealisticPbr => ModeSemiRealisticPbr,
                _ => ModeAuto
            };
        }

        public static string ToDisplayLabel(AvatarRenderStyleMode mode)
        {
            return mode switch
            {
                AvatarRenderStyleMode.AnimeToon => "Anime Cel",
                AvatarRenderStyleMode.SemiRealisticPbr => "Semi-Real PBR",
                _ => "Auto"
            };
        }

        public static string ToDisplayLabel(string raw)
        {
            return ToDisplayLabel(ParseMode(raw));
        }
    }

    public static class AvatarStyleDetector
    {
        public static AvatarStyleDetectionReport DetectRenderProfile(
            GameObject avatarRoot,
            AvatarRenderStyleMode requestedMode = AvatarRenderStyleMode.Auto)
        {
            if (requestedMode == AvatarRenderStyleMode.AnimeToon)
            {
                return new AvatarStyleDetectionReport(
                    requestedMode,
                    ResolvedAvatarRenderProfile.AnimeToon,
                    0, 0, 0,
                    "Explicit AnimeToon mode requested.");
            }

            if (requestedMode == AvatarRenderStyleMode.SemiRealisticPbr)
            {
                return new AvatarStyleDetectionReport(
                    requestedMode,
                    ResolvedAvatarRenderProfile.SemiRealisticPbr,
                    0, 0, 0,
                    "Explicit SemiRealisticPBR mode requested.");
            }

            if (avatarRoot == null)
            {
                return new AvatarStyleDetectionReport(
                    requestedMode,
                    ResolvedAvatarRenderProfile.AnimeToon,
                    0, 0, 0,
                    "Avatar root is null; defaulting to AnimeToon.");
            }

            int animeCount = 0;
            int pbrCount = 0;
            int totalCount = 0;

            MiyukiAvatarStyleSnapshot snapshot = avatarRoot.GetComponent<MiyukiAvatarStyleSnapshot>();
            if (snapshot != null && snapshot.CapturedMaterialCount > 0)
            {
                foreach (Shader origShader in snapshot.EnumerateCapturedShaders())
                {
                    if (origShader == null) continue;
                    totalCount++;
                    string sName = origShader.name ?? string.Empty;
                    if (IsAnimeShaderName(sName))
                    {
                        animeCount++;
                    }
                    else if (IsPbrShaderName(sName))
                    {
                        pbrCount++;
                    }
                }
            }
            else
            {
                Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    Renderer rend = renderers[r];
                    if (rend == null || !(rend is MeshRenderer || rend is SkinnedMeshRenderer))
                    {
                        continue;
                    }
                    if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, avatarRoot.transform))
                    {
                        continue;
                    }

                    Material[] mats = rend.sharedMaterials;
                    if (mats == null) continue;

                    for (int i = 0; i < mats.Length; i++)
                    {
                        Material mat = mats[i];
                        if (mat == null || mat.shader == null) continue;

                        totalCount++;
                        string sName = mat.shader.name ?? string.Empty;

                        if (IsAnimeShaderName(sName))
                        {
                            animeCount++;
                        }
                        else if (IsPbrShaderName(sName))
                        {
                            pbrCount++;
                        }
                    }
                }
            }

            if (pbrCount > 0 && animeCount == 0)
            {
                return new AvatarStyleDetectionReport(
                    requestedMode,
                    ResolvedAvatarRenderProfile.SemiRealisticPbr,
                    animeCount,
                    pbrCount,
                    totalCount,
                    $"Auto-detected {pbrCount} PBR material(s) and 0 MToon/Anime materials.");
            }

            return new AvatarStyleDetectionReport(
                requestedMode,
                ResolvedAvatarRenderProfile.AnimeToon,
                animeCount,
                pbrCount,
                totalCount,
                $"Auto-detected {animeCount} MToon/Anime material(s) and {pbrCount} PBR material(s).");
        }

        public static bool IsAnimeShaderName(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return false;
            return shaderName.IndexOf("MToon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   shaderName.IndexOf("AAAAnime", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   shaderName.IndexOf("AnimeCelToon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   shaderName.Equals("JoyfulPascal/MiyukiGlassLens", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsPbrShaderName(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return false;
            if (IsAnimeShaderName(shaderName)) return false;
            return shaderName.Equals("Universal Render Pipeline/Lit", StringComparison.OrdinalIgnoreCase) ||
                   shaderName.Equals("Universal Render Pipeline/Simple Lit", StringComparison.OrdinalIgnoreCase) ||
                   shaderName.Equals("Standard", StringComparison.OrdinalIgnoreCase) ||
                   shaderName.StartsWith("JoyfulPascal/SemiRealistic", StringComparison.OrdinalIgnoreCase) ||
                   shaderName.IndexOf("glTF", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
