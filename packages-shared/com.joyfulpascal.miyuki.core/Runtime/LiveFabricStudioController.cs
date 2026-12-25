using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Applies Live Fabric Studio tints, procedural micro-weave textures/parameters,
    /// roughness/sheen, and metallic trim boosts across customizable clothing &amp; modular
    /// accessory materials in both AnimeToon and SemiRealisticPBR modes while strictly
    /// protecting skin, face, eyes, lashes, blush, mouth, nails, hair, and optical lenses.
    /// </summary>
    public sealed class LiveFabricStudioController : IDisposable
    {
        private static readonly int ShaderIdFabricTint = Shader.PropertyToID("_MiyukiFabricTint");
        private static readonly int ShaderIdFabricShadeTint = Shader.PropertyToID("_MiyukiFabricShadeTint");
        private static readonly int ShaderIdFabricWeaveMode = Shader.PropertyToID("_MiyukiFabricWeaveMode");
        private static readonly int ShaderIdFabricWeaveScale = Shader.PropertyToID("_MiyukiFabricWeaveScale");
        private static readonly int ShaderIdFabricWeaveStrength = Shader.PropertyToID("_MiyukiFabricWeaveStrength");
        private static readonly int ShaderIdFabricSheen = Shader.PropertyToID("_MiyukiFabricSheen");
        private static readonly int ShaderIdFabricMetallicBoost = Shader.PropertyToID("_MiyukiFabricMetallicBoost");

        private sealed class MaterialBaseRecord
        {
            public Shader Shader;
            public WardrobeMaterialSlotRole Role;
            public bool HasColor;
            public Color Color;
            public bool HasShadeColor;
            public Color ShadeColor;
            public bool HasBaseColor;
            public Color BaseColor;
            public bool HasEmissionColor;
            public Color EmissionColor;
            public bool EmissionKeywordEnabled;
            public bool HasSmoothness;
            public float Smoothness;
            public bool HasMetallic;
            public float Metallic;
            public bool HasBumpMap;
            public Texture BumpMap;
            public Vector2 BumpScaleUv;
            public bool HasBumpScale;
            public float BumpScale;
            public bool NormalMapKeywordEnabled;
        }

        private static Texture2D s_sharedWeaveNormalTwill;
        private static Texture2D s_sharedWeaveNormalKnit;
        private static Texture2D s_sharedWeaveNormalSatin;
        private static Texture2D s_sharedWeaveNormalVelvet;

        private readonly Dictionary<Material, MaterialBaseRecord> _baseRecords = new Dictionary<Material, MaterialBaseRecord>();
        private FabricStudioProfile _activeProfile = FabricStudioProfile.CreateDefault();
        private ResolvedAvatarRenderProfile _activeRenderProfile = ResolvedAvatarRenderProfile.AnimeToon;
        private int _lastCustomMaterialCount;
        private int _lastProtectedMaterialCount;

        public FabricStudioProfile ActiveProfile => _activeProfile.Clone();
        public ResolvedAvatarRenderProfile ActiveRenderProfile => _activeRenderProfile;
        public int LastCustomMaterialCount => _lastCustomMaterialCount;
        public int LastProtectedMaterialCount => _lastProtectedMaterialCount;
        public bool IsNeutralDefault => _activeProfile == null || _activeProfile.IsNeutralDefault;

        public void ApplyProfile(
            GameObject avatarRoot,
            FabricStudioProfile profile,
            ResolvedAvatarRenderProfile renderProfile,
            bool useSharedMaterials = false)
        {
            _activeProfile = WardrobeStudioCatalog.SanitizeProfile(profile);
            _activeRenderProfile = renderProfile;
            ApplyActiveProfileInternal(avatarRoot, useSharedMaterials);
        }

        public void ApplyPreset(
            GameObject avatarRoot,
            FabricPresetId preset,
            ResolvedAvatarRenderProfile renderProfile,
            bool useSharedMaterials = false)
        {
            ApplyProfile(avatarRoot, WardrobeStudioCatalog.CreatePresetProfile(preset), renderProfile, useSharedMaterials);
        }

        public void ResetToDefault(
            GameObject avatarRoot,
            ResolvedAvatarRenderProfile renderProfile,
            bool useSharedMaterials = false)
        {
            _activeProfile = FabricStudioProfile.CreateDefault();
            _activeRenderProfile = renderProfile;
            RestoreAllMaterialRecords();
            ApplyActiveProfileInternal(avatarRoot, useSharedMaterials);
        }

        public void OnRenderStyleApplied(
            GameObject avatarRoot,
            ResolvedAvatarRenderProfile renderProfile,
            bool useSharedMaterials = false)
        {
            _activeRenderProfile = renderProfile;
            _baseRecords.Clear();
            ApplyActiveProfileInternal(avatarRoot, useSharedMaterials);
        }

        public void RebindAvatarRoot(
            GameObject newAvatarRoot,
            ResolvedAvatarRenderProfile renderProfile,
            bool useSharedMaterials = false)
        {
            _baseRecords.Clear();
            _activeRenderProfile = renderProfile;
            ApplyActiveProfileInternal(newAvatarRoot, useSharedMaterials);
        }

        public void ApplyToModularSubtree(
            GameObject subtreeRoot,
            ResolvedAvatarRenderProfile renderProfile,
            bool useSharedMaterials = true)
        {
            if (subtreeRoot == null) return;
            _activeRenderProfile = renderProfile;
            PruneDestroyedMaterialRecords();
            ApplyToRenderers(subtreeRoot, useSharedMaterials: true, updateCounts: false);
        }

        public void Dispose()
        {
            RestoreAllMaterialRecords();
            _baseRecords.Clear();
        }

        private void ApplyActiveProfileInternal(GameObject avatarRoot, bool useSharedMaterials)
        {
            if (avatarRoot == null)
            {
                _lastCustomMaterialCount = 0;
                _lastProtectedMaterialCount = 0;
                return;
            }

            // CRITICAL: Capture unmodified AnimeToon snapshot BEFORE Live Fabric Studio ever tints materials
            // so switching AnimeToon -> Fabric Tint -> SemiRealisticPBR -> AnimeToon is 100% lossless.
            if (!_activeProfile.IsNeutralDefault && _activeRenderProfile == ResolvedAvatarRenderProfile.AnimeToon)
            {
                MiyukiAvatarStyleSnapshot styleSnapshot = avatarRoot.GetComponent<MiyukiAvatarStyleSnapshot>();
                if (styleSnapshot == null)
                {
                    styleSnapshot = avatarRoot.AddComponent<MiyukiAvatarStyleSnapshot>();
                }
                styleSnapshot.CaptureIfMissing(avatarRoot, useSharedMaterials);
            }

            ApplyToRenderers(avatarRoot, useSharedMaterials, updateCounts: true);
        }

        private void ApplyToRenderers(GameObject targetRoot, bool useSharedMaterials, bool updateCounts)
        {
            if (targetRoot == null) return;

            bool isNeutral = _activeProfile.IsNeutralDefault;
            FabricWeaveMode weave = WardrobeStudioCatalog.ParseWeaveMode(_activeProfile.weaveMode);
            Color primaryTint = WardrobeStudioCatalog.ParseHexColor(_activeProfile.primaryTintHex, Color.white);
            Color accentTint = WardrobeStudioCatalog.ParseHexColor(_activeProfile.accentTintHex, Color.white);
            float roughness = Mathf.Clamp01(_activeProfile.roughness01);
            float sheen = Mathf.Clamp01(_activeProfile.sheen01);
            float metallicTrim = Mathf.Clamp01(_activeProfile.metallicTrim01);

            int customCount = 0;
            int protectedCount = 0;
            var visited = new HashSet<Material>();

            Renderer[] renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null || !(rend is MeshRenderer || rend is SkinnedMeshRenderer)) continue;

                // Never call rend.materials on modular layers (already dedicated runtime materials) to prevent GPU leaks
                bool isModularLayer = ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, targetRoot.transform) ||
                                      targetRoot.name.StartsWith(ModularWardrobeLayerManager.LayerRootPrefix, StringComparison.OrdinalIgnoreCase);
                Material[] mats = (useSharedMaterials || isModularLayer || !Application.isPlaying)
                    ? rend.sharedMaterials
                    : rend.materials;
                if (mats == null) continue;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null || !visited.Add(mat)) continue;

                    WardrobeMaterialSlotRole role = MiyukiMaterialSlotClassifier.Classify(mat.name);
                    if (role == WardrobeMaterialSlotRole.Protected)
                    {
                        protectedCount++;
                        continue;
                    }

                    customCount++;
                    MaterialBaseRecord baseRec = GetOrCaptureBaseRecord(mat, role);
                    if (isNeutral)
                    {
                        RestoreSingleMaterial(mat, baseRec);
                        continue;
                    }

                    ApplyMaterialFabricStyle(
                        mat,
                        baseRec,
                        role,
                        weave,
                        primaryTint,
                        accentTint,
                        roughness,
                        sheen,
                        metallicTrim);
                }
            }

            if (updateCounts)
            {
                _lastCustomMaterialCount = customCount;
                _lastProtectedMaterialCount = protectedCount;
            }
        }

        private MaterialBaseRecord GetOrCaptureBaseRecord(Material mat, WardrobeMaterialSlotRole role)
        {
            if (_baseRecords.TryGetValue(mat, out MaterialBaseRecord existing) &&
                existing != null &&
                existing.Shader == mat.shader)
            {
                return existing;
            }

            var rec = new MaterialBaseRecord
            {
                Shader = mat.shader,
                Role = role,
                HasColor = mat.HasProperty("_Color"),
                Color = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white,
                HasShadeColor = mat.HasProperty("_ShadeColor"),
                ShadeColor = mat.HasProperty("_ShadeColor") ? mat.GetColor("_ShadeColor") : Color.white,
                HasBaseColor = mat.HasProperty("_BaseColor"),
                BaseColor = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white,
                HasEmissionColor = mat.HasProperty("_EmissionColor"),
                EmissionColor = mat.HasProperty("_EmissionColor") ? mat.GetColor("_EmissionColor") : Color.black,
                EmissionKeywordEnabled = mat.IsKeywordEnabled("_EMISSION"),
                HasSmoothness = mat.HasProperty("_Smoothness"),
                Smoothness = mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness") : 0.25f,
                HasMetallic = mat.HasProperty("_Metallic"),
                Metallic = mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0f,
                HasBumpMap = mat.HasProperty("_BumpMap"),
                BumpMap = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null,
                BumpScaleUv = mat.HasProperty("_BumpMap") ? mat.GetTextureScale("_BumpMap") : Vector2.one,
                HasBumpScale = mat.HasProperty("_BumpScale"),
                BumpScale = mat.HasProperty("_BumpScale") ? mat.GetFloat("_BumpScale") : 1f,
                NormalMapKeywordEnabled = mat.IsKeywordEnabled("_NORMALMAP")
            };
            _baseRecords[mat] = rec;
            return rec;
        }

        private void ApplyMaterialFabricStyle(
            Material mat,
            MaterialBaseRecord baseRec,
            WardrobeMaterialSlotRole role,
            FabricWeaveMode weave,
            Color primaryTint,
            Color accentTint,
            float roughness,
            float sheen,
            float metallicTrim)
        {
            Color slotTint = ResolveSlotTint(role, primaryTint, accentTint);
            Color shadeTint = new Color(
                Mathf.Clamp01(slotTint.r * 0.90f),
                Mathf.Clamp01(slotTint.g * 0.90f),
                Mathf.Clamp01(slotTint.b * 0.94f),
                1f);

            bool hasAaaFabricProps = mat.HasProperty(ShaderIdFabricTint) && mat.HasProperty(ShaderIdFabricWeaveMode);
            if (_activeRenderProfile == ResolvedAvatarRenderProfile.AnimeToon && hasAaaFabricProps)
            {
                mat.SetColor(ShaderIdFabricTint, slotTint);
                if (mat.HasProperty(ShaderIdFabricShadeTint)) mat.SetColor(ShaderIdFabricShadeTint, shadeTint);
                mat.SetFloat(ShaderIdFabricWeaveMode, role == WardrobeMaterialSlotRole.MetallicTrim ? 0f : (float)weave);
                if (mat.HasProperty(ShaderIdFabricWeaveScale)) mat.SetFloat(ShaderIdFabricWeaveScale, GetWeaveUvScale(weave));
                if (mat.HasProperty(ShaderIdFabricWeaveStrength))
                {
                    float weaveStrength = (weave == FabricWeaveMode.Smooth || role == WardrobeMaterialSlotRole.MetallicTrim)
                        ? 0f
                        : (role == WardrobeMaterialSlotRole.SheerFabric ? 0.35f : 0.72f);
                    mat.SetFloat(ShaderIdFabricWeaveStrength, weaveStrength);
                }
                if (mat.HasProperty(ShaderIdFabricSheen))
                {
                    float effSheen = role == WardrobeMaterialSlotRole.MetallicTrim ? 0f : sheen;
                    mat.SetFloat(ShaderIdFabricSheen, effSheen);
                }
                if (mat.HasProperty(ShaderIdFabricMetallicBoost))
                {
                    float effMetal = role == WardrobeMaterialSlotRole.MetallicTrim
                        ? metallicTrim
                        : metallicTrim * 0.20f;
                    mat.SetFloat(ShaderIdFabricMetallicBoost, effMetal);
                }
                return;
            }

            // SemiRealisticPBR (URP/Lit) or fallback MToon/Standard material path
            if (baseRec.HasBaseColor && mat.HasProperty("_BaseColor"))
            {
                Color tintedBase = MultiplyRgbPreserveAlpha(baseRec.BaseColor, slotTint);
                mat.SetColor("_BaseColor", tintedBase);
            }
            if (baseRec.HasColor && mat.HasProperty("_Color"))
            {
                Color tintedCol = MultiplyRgbPreserveAlpha(baseRec.Color, slotTint);
                mat.SetColor("_Color", tintedCol);
            }
            if (baseRec.HasShadeColor && mat.HasProperty("_ShadeColor"))
            {
                Color tintedShade = MultiplyRgbPreserveAlpha(baseRec.ShadeColor, shadeTint);
                mat.SetColor("_ShadeColor", tintedShade);
            }

            // Preserve ACES cloth-bounce lighting parity under SemiRealisticPBR by scaling _EmissionColor proportionally
            if (baseRec.HasEmissionColor && mat.HasProperty("_EmissionColor") && baseRec.EmissionKeywordEnabled)
            {
                Color tintLinear = slotTint.linear;
                Color scaledEmission = new Color(
                    baseRec.EmissionColor.r * tintLinear.r,
                    baseRec.EmissionColor.g * tintLinear.g,
                    baseRec.EmissionColor.b * tintLinear.b,
                    baseRec.EmissionColor.a);
                mat.SetColor("_EmissionColor", scaledEmission);
            }

            if (baseRec.HasSmoothness && mat.HasProperty("_Smoothness"))
            {
                float targetSmoothness;
                if (role == WardrobeMaterialSlotRole.MetallicTrim)
                {
                    targetSmoothness = Mathf.Clamp01(Mathf.Lerp(baseRec.Smoothness, 0.88f, metallicTrim));
                }
                else
                {
                    float fromRoughness = Mathf.Clamp01(1.0f - roughness);
                    float sheenLift = sheen * 0.14f;
                    targetSmoothness = Mathf.Clamp01(fromRoughness * 0.85f + sheenLift);
                }
                mat.SetFloat("_Smoothness", targetSmoothness);
            }

            if (baseRec.HasMetallic && mat.HasProperty("_Metallic"))
            {
                float targetMetallic = role == WardrobeMaterialSlotRole.MetallicTrim
                    ? Mathf.Clamp01(Mathf.Max(baseRec.Metallic, 0.35f + metallicTrim * 0.60f))
                    : Mathf.Clamp01(Mathf.Lerp(baseRec.Metallic, 0.16f, metallicTrim * 0.35f));
                mat.SetFloat("_Metallic", targetMetallic);
            }

            if (baseRec.HasBumpMap && mat.HasProperty("_BumpMap") && role != WardrobeMaterialSlotRole.MetallicTrim && role != WardrobeMaterialSlotRole.SheerFabric)
            {
                if (weave != FabricWeaveMode.Smooth && baseRec.BumpMap == null)
                {
                    Texture2D weaveTex = GetOrCreateWeaveNormalTexture(weave);
                    if (weaveTex != null)
                    {
                        mat.SetTexture("_BumpMap", weaveTex);
                        mat.SetTextureScale("_BumpMap", Vector2.one * (GetWeaveUvScale(weave) * 0.5f));
                        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", GetPbrWeaveBumpScale(weave));
                        mat.EnableKeyword("_NORMALMAP");
                    }
                }
                else
                {
                    mat.SetTexture("_BumpMap", baseRec.BumpMap);
                    mat.SetTextureScale("_BumpMap", baseRec.BumpScaleUv);
                    if (baseRec.HasBumpScale && mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", baseRec.BumpScale);
                    if (baseRec.NormalMapKeywordEnabled) mat.EnableKeyword("_NORMALMAP");
                    else mat.DisableKeyword("_NORMALMAP");
                }
            }
        }

        private void RestoreAllMaterialRecords()
        {
            foreach (KeyValuePair<Material, MaterialBaseRecord> kvp in _baseRecords)
            {
                if (kvp.Key != null && kvp.Value != null)
                {
                    RestoreSingleMaterial(kvp.Key, kvp.Value);
                }
            }
        }

        private static void RestoreSingleMaterial(Material mat, MaterialBaseRecord baseRec)
        {
            if (mat == null || baseRec == null) return;

            if (mat.HasProperty(ShaderIdFabricTint)) mat.SetColor(ShaderIdFabricTint, Color.white);
            if (mat.HasProperty(ShaderIdFabricShadeTint)) mat.SetColor(ShaderIdFabricShadeTint, Color.white);
            if (mat.HasProperty(ShaderIdFabricWeaveMode)) mat.SetFloat(ShaderIdFabricWeaveMode, 0f);
            if (mat.HasProperty(ShaderIdFabricWeaveScale)) mat.SetFloat(ShaderIdFabricWeaveScale, 24f);
            if (mat.HasProperty(ShaderIdFabricWeaveStrength)) mat.SetFloat(ShaderIdFabricWeaveStrength, 0f);
            if (mat.HasProperty(ShaderIdFabricSheen)) mat.SetFloat(ShaderIdFabricSheen, 0f);
            if (mat.HasProperty(ShaderIdFabricMetallicBoost)) mat.SetFloat(ShaderIdFabricMetallicBoost, 0f);

            if (baseRec.Shader != mat.shader) return;

            if (baseRec.HasBaseColor && mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseRec.BaseColor);
            if (baseRec.HasColor && mat.HasProperty("_Color")) mat.SetColor("_Color", baseRec.Color);
            if (baseRec.HasShadeColor && mat.HasProperty("_ShadeColor")) mat.SetColor("_ShadeColor", baseRec.ShadeColor);
            if (baseRec.HasEmissionColor && mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", baseRec.EmissionColor);
            if (baseRec.EmissionKeywordEnabled) mat.EnableKeyword("_EMISSION");
            else mat.DisableKeyword("_EMISSION");
            if (baseRec.HasSmoothness && mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", baseRec.Smoothness);
            if (baseRec.HasMetallic && mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", baseRec.Metallic);
            if (baseRec.HasBumpMap && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", baseRec.BumpMap);
                mat.SetTextureScale("_BumpMap", baseRec.BumpScaleUv);
            }
            if (baseRec.HasBumpScale && mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", baseRec.BumpScale);
            if (baseRec.NormalMapKeywordEnabled) mat.EnableKeyword("_NORMALMAP");
            else mat.DisableKeyword("_NORMALMAP");
        }

        private static Color ResolveSlotTint(WardrobeMaterialSlotRole role, Color primaryTint, Color accentTint)
        {
            return role switch
            {
                WardrobeMaterialSlotRole.PrimaryFabric => primaryTint,
                WardrobeMaterialSlotRole.AccentFabric => accentTint,
                WardrobeMaterialSlotRole.SheerFabric => Color.Lerp(Color.white, accentTint, 0.72f),
                WardrobeMaterialSlotRole.MetallicTrim => Color.Lerp(Color.white, accentTint, 0.55f),
                _ => Color.white
            };
        }

        private static Color MultiplyRgbPreserveAlpha(Color baseColor, Color tint)
        {
            return new Color(
                Mathf.Clamp01(baseColor.r * tint.r),
                Mathf.Clamp01(baseColor.g * tint.g),
                Mathf.Clamp01(baseColor.b * tint.b),
                baseColor.a);
        }

        private static float GetWeaveUvScale(FabricWeaveMode mode)
        {
            return mode switch
            {
                FabricWeaveMode.CottonTwill => 32f,
                FabricWeaveMode.CozyKnit => 18f,
                FabricWeaveMode.SilkSatin => 42f,
                FabricWeaveMode.VelvetSheen => 54f,
                _ => 24f
            };
        }

        private static float GetPbrWeaveBumpScale(FabricWeaveMode mode)
        {
            return mode switch
            {
                FabricWeaveMode.CozyKnit => 0.42f,
                FabricWeaveMode.CottonTwill => 0.28f,
                FabricWeaveMode.VelvetSheen => 0.24f,
                FabricWeaveMode.SilkSatin => 0.16f,
                _ => 0f
            };
        }

        private void PruneDestroyedMaterialRecords()
        {
            if (_baseRecords.Count == 0) return;
            List<Material> deadKeys = null;
            foreach (KeyValuePair<Material, MaterialBaseRecord> kvp in _baseRecords)
            {
                if (kvp.Key == null)
                {
                    deadKeys ??= new List<Material>();
                    deadKeys.Add(kvp.Key);
                }
            }
            if (deadKeys != null)
            {
                for (int i = 0; i < deadKeys.Count; i++) _baseRecords.Remove(deadKeys[i]);
            }
        }

        private static Texture2D GetOrCreateWeaveNormalTexture(FabricWeaveMode mode)
        {
            switch (mode)
            {
                case FabricWeaveMode.CottonTwill:
                    if (s_sharedWeaveNormalTwill == null) s_sharedWeaveNormalTwill = BuildProceduralWeaveNormalMap("MiyukiFabricWeave_Twill", mode);
                    return s_sharedWeaveNormalTwill;
                case FabricWeaveMode.CozyKnit:
                    if (s_sharedWeaveNormalKnit == null) s_sharedWeaveNormalKnit = BuildProceduralWeaveNormalMap("MiyukiFabricWeave_Knit", mode);
                    return s_sharedWeaveNormalKnit;
                case FabricWeaveMode.SilkSatin:
                    if (s_sharedWeaveNormalSatin == null) s_sharedWeaveNormalSatin = BuildProceduralWeaveNormalMap("MiyukiFabricWeave_Satin", mode);
                    return s_sharedWeaveNormalSatin;
                case FabricWeaveMode.VelvetSheen:
                    if (s_sharedWeaveNormalVelvet == null) s_sharedWeaveNormalVelvet = BuildProceduralWeaveNormalMap("MiyukiFabricWeave_Velvet", mode);
                    return s_sharedWeaveNormalVelvet;
                default:
                    return null;
            }
        }

        private static Texture2D BuildProceduralWeaveNormalMap(string texName, FabricWeaveMode mode)
        {
            const int sz = 64;
            var heights = new float[sz * sz];
            for (int y = 0; y < sz; y++)
            {
                float v = y / (float)sz;
                for (int x = 0; x < sz; x++)
                {
                    float u = x / (float)sz;
                    float h = mode switch
                    {
                        FabricWeaveMode.CottonTwill =>
                            Mathf.Sin((u + v) * Mathf.PI * 16f) * 0.55f +
                            Mathf.Sin((u - v * 0.5f) * Mathf.PI * 32f) * 0.25f,
                        FabricWeaveMode.CozyKnit =>
                            Mathf.Sin(u * Mathf.PI * 12f) * 0.6f +
                            Mathf.Sin((v + Mathf.Abs(Mathf.Repeat(u * 6f, 1f) - 0.5f) * 0.7f) * Mathf.PI * 12f) * 0.4f,
                        FabricWeaveMode.SilkSatin =>
                            Mathf.Sin((u * 2f + v) * Mathf.PI * 16f) * 0.4f +
                            Mathf.Cos(v * Mathf.PI * 24f) * 0.2f,
                        _ =>
                            Mathf.Sin(u * Mathf.PI * 28f) * Mathf.Cos(v * Mathf.PI * 28f) * 0.45f
                    };
                    heights[y * sz + x] = h;
                }
            }

            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, mipChain: true, linear: true)
            {
                name = texName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color[sz * sz];
            for (int y = 0; y < sz; y++)
            {
                int ym = (y - 1 + sz) % sz;
                int yp = (y + 1) % sz;
                for (int x = 0; x < sz; x++)
                {
                    int xm = (x - 1 + sz) % sz;
                    int xp = (x + 1) % sz;
                    float dx = (heights[y * sz + xp] - heights[y * sz + xm]) * 0.45f;
                    float dy = (heights[yp * sz + x] - heights[ym * sz + x]) * 0.45f;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    pixels[y * sz + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return tex;
        }
    }
}
