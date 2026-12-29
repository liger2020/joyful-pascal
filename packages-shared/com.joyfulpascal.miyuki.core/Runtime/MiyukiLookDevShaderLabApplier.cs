using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Stores pre-Lab baseline float and color values per (Material, Shader) pair so Look-Dev Shader Lab
    /// overrides are 100% non-destructive across AnimeToon <-> SemiRealisticPBR toggles and ResetToCalibrated
    /// restores exact calibrated defaults with zero compounding.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LookDevMaterialBaselineSnapshot : MonoBehaviour
    {
        private static readonly string[] TrackedFloatProps =
        {
            "_SdfSoftness",
            "_CoralSssStrength",
            "_BlushIntensity",
            "_OutlineWidth",
            "_SssStrength",
            "_AnisoStrength",
            "_TransmissionStrength",
            "_MeniscusStrength",
            "_CatchlightBoost",
            "_Smoothness"
        };

        private static readonly string[] TrackedColorProps =
        {
            "_PrimarySpecColor",
            "_SecondarySpecColor"
        };

        private readonly struct MatShaderKey : IEquatable<MatShaderKey>
        {
            public readonly Material Mat;
            public readonly Shader Shader;

            public MatShaderKey(Material mat, Shader shader)
            {
                Mat = mat;
                Shader = shader;
            }

            public bool Equals(MatShaderKey other) => ReferenceEquals(Mat, other.Mat) && ReferenceEquals(Shader, other.Shader);
            public override bool Equals(object obj) => obj is MatShaderKey other && Equals(other);
            public override int GetHashCode() =>
                ((Mat != null ? Mat.GetHashCode() : 0) * 397) ^ (Shader != null ? Shader.GetHashCode() : 0);
        }

        private sealed class MaterialBaseline
        {
            public Material Material;
            public Shader ShaderAtCapture;
            public readonly Dictionary<string, float> Floats = new Dictionary<string, float>(12);
            public readonly Dictionary<string, Color> Colors = new Dictionary<string, Color>(4);
        }

        private readonly Dictionary<MatShaderKey, MaterialBaseline> _baselines =
            new Dictionary<MatShaderKey, MaterialBaseline>();

        public void EnsureCaptured(Material mat)
        {
            if (mat == null || mat.shader == null) return;
            var key = new MatShaderKey(mat, mat.shader);
            if (_baselines.TryGetValue(key, out MaterialBaseline existing) &&
                existing.Material == mat &&
                existing.ShaderAtCapture == mat.shader)
            {
                return;
            }

            var entry = new MaterialBaseline
            {
                Material = mat,
                ShaderAtCapture = mat.shader
            };
            for (int i = 0; i < TrackedFloatProps.Length; i++)
            {
                string prop = TrackedFloatProps[i];
                if (mat.HasProperty(prop))
                {
                    entry.Floats[prop] = mat.GetFloat(prop);
                }
            }
            for (int i = 0; i < TrackedColorProps.Length; i++)
            {
                string prop = TrackedColorProps[i];
                if (mat.HasProperty(prop))
                {
                    entry.Colors[prop] = mat.GetColor(prop);
                }
            }
            _baselines[key] = entry;
        }

        public bool TryGetBaseline(Material mat, string prop, out float value)
        {
            value = 0f;
            if (mat == null || mat.shader == null) return false;
            var key = new MatShaderKey(mat, mat.shader);
            if (_baselines.TryGetValue(key, out MaterialBaseline entry) &&
                entry.Material == mat &&
                entry.ShaderAtCapture == mat.shader &&
                entry.Floats.TryGetValue(prop, out value))
            {
                return true;
            }
            if (mat.HasProperty(prop))
            {
                value = mat.GetFloat(prop);
                return true;
            }
            return false;
        }

        public bool TryGetBaselineColor(Material mat, string prop, out Color value)
        {
            value = Color.white;
            if (mat == null || mat.shader == null) return false;
            var key = new MatShaderKey(mat, mat.shader);
            if (_baselines.TryGetValue(key, out MaterialBaseline entry) &&
                entry.Material == mat &&
                entry.ShaderAtCapture == mat.shader &&
                entry.Colors.TryGetValue(prop, out value))
            {
                return true;
            }
            if (mat.HasProperty(prop))
            {
                value = mat.GetColor(prop);
                return true;
            }
            return false;
        }

        public int RestoreAll()
        {
            int restored = 0;
            foreach (var kv in _baselines)
            {
                MaterialBaseline entry = kv.Value;
                if (entry == null || entry.Material == null || entry.Material.shader != entry.ShaderAtCapture)
                {
                    continue;
                }
                foreach (var prop in entry.Floats)
                {
                    if (entry.Material.HasProperty(prop.Key))
                    {
                        entry.Material.SetFloat(prop.Key, prop.Value);
                    }
                }
                foreach (var col in entry.Colors)
                {
                    if (entry.Material.HasProperty(col.Key))
                    {
                        entry.Material.SetColor(col.Key, col.Value);
                    }
                }
                restored++;
            }
            return restored;
        }

        public void ClearSnapshots() => _baselines.Clear();
    }

    /// <summary>
    /// Applies a sanitized LookDevShaderLabProfile non-destructively across both AnimeToon
    /// and SemiRealisticPBR character materials while preserving Studio 11 Baseline* constants
    /// and multi-avatar global write isolation.
    /// </summary>
    public static class MiyukiLookDevShaderLabApplier
    {
        public static readonly int ShaderIdFaceMicroDetailScale = Shader.PropertyToID("_MiyukiFaceMicroDetailScale");
        public static readonly int ShaderIdLookDevRimScale = Shader.PropertyToID("_MiyukiLookDevRimScale");

        public static int ApplyProfile(
            GameObject avatarRoot,
            LookDevShaderLabProfile rawProfile,
            MiyukiAvatarContext context,
            bool useSharedMaterials = false)
        {
            LookDevShaderLabProfile profile = LookDevShaderLabPresetCatalog.Sanitize(rawProfile);
            bool allowGlobalWrites = MiyukiAvatarContext.CanWriteGlobals(context);
            bool isDefault = LookDevShaderLabPresetCatalog.IsCalibratedDefault(profile);

            if (allowGlobalWrites)
            {
                Shader.SetGlobalVector(
                    ShaderIdFaceMicroDetailScale,
                    new Vector4(
                        profile.microCreaseStrength,
                        profile.tearMeniscusBoost,
                        profile.blushBoost,
                        isDefault ? 0f : 1f));
                Shader.SetGlobalFloat(ShaderIdLookDevRimScale, profile.rimIntensityScale);
            }

            if (avatarRoot == null) return 0;

            var snapshot = avatarRoot.GetComponent<LookDevMaterialBaselineSnapshot>();
            if (snapshot == null)
            {
                snapshot = avatarRoot.AddComponent<LookDevMaterialBaselineSnapshot>();
            }

            if (isDefault)
            {
                return snapshot.RestoreAll();
            }

            int updated = 0;
            var seen = new HashSet<Material>();
            var renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null || ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, avatarRoot.transform)) continue;

                var mats = (!useSharedMaterials && Application.isPlaying) ? rend.materials : rend.sharedMaterials;
                if (mats == null) continue;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null || mat.shader == null) continue;
                    if (!seen.Add(mat)) continue;

                    string shaderName = mat.shader.name ?? string.Empty;
                    bool isMiyukiCharShader =
                        shaderName.IndexOf("JoyfulPascal/AAAAnime", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        shaderName.IndexOf("JoyfulPascal/MToon10", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        shaderName.IndexOf("JoyfulPascal/SemiRealistic", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isMiyukiCharShader) continue;

                    snapshot.EnsureCaptured(mat);

                    // Anime Face SDF softness, coral SSS, and blush boost
                    if (shaderName.IndexOf("AAAAnimeFace", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (mat.HasProperty("_SdfSoftness"))
                            mat.SetFloat("_SdfSoftness", profile.sdfSoftness);
                        if (mat.HasProperty("_CoralSssStrength"))
                            mat.SetFloat("_CoralSssStrength", profile.coralSssStrength);
                        if (mat.HasProperty("_BlushIntensity") && snapshot.TryGetBaseline(mat, "_BlushIntensity", out float baseBlush))
                        {
                            float delta = profile.blushBoost - FaceMicroDetailEvaluator.DefaultBlushBoost;
                            mat.SetFloat("_BlushIntensity", Mathf.Clamp(baseBlush + delta * 0.85f, 0f, 1.2f));
                        }
                    }

                    // PBR Skin SSS strength
                    if (shaderName.IndexOf("SemiRealisticSkinSSS", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (mat.HasProperty("_SssStrength"))
                            mat.SetFloat("_SssStrength", profile.pbrSkinSssStrength);
                    }

                    // Anime & Bangs Outline width scale (rim intensity is driven cleanly by _MiyukiLookDevRimScale without double-scaling _RimLift)
                    if (mat.HasProperty("_OutlineWidth") && snapshot.TryGetBaseline(mat, "_OutlineWidth", out float baseOutline))
                    {
                        mat.SetFloat("_OutlineWidth", Mathf.Clamp(baseOutline * profile.outlineWidthScale, 0f, 0.012f));
                    }

                    // Hair Anisotropic / Angel-Ring highlight scale across Anime Hair, MToon10Bangs, and PBR HairAniso
                    if (shaderName.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        shaderName.IndexOf("Bangs", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        ScaleFloatProperty(mat, snapshot, "_AnisoStrength", profile.hairAnisoStrength, 0f, 2.5f);
                        ScaleFloatProperty(mat, snapshot, "_TransmissionStrength", profile.hairAnisoStrength, 0f, 1.0f);
                        ScaleColorProperty(mat, snapshot, "_PrimarySpecColor", profile.hairAnisoStrength, 0f, 2.0f);
                        ScaleColorProperty(mat, snapshot, "_SecondarySpecColor", profile.hairAnisoStrength, 0f, 2.0f);
                    }

                    // Eye Tear Meniscus & Catchlight scale (preserves baseline meniscus floor even when tearMeniscusBoost == 0)
                    if (shaderName.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        float boostDelta = profile.tearMeniscusBoost - FaceMicroDetailEvaluator.DefaultTearMeniscusBoost;
                        if (mat.HasProperty("_CatchlightBoost") && snapshot.TryGetBaseline(mat, "_CatchlightBoost", out float baseCatch))
                        {
                            mat.SetFloat("_CatchlightBoost", Mathf.Clamp(baseCatch * (1f + boostDelta * 0.35f), 0.75f, 2.2f));
                        }
                    }

                    updated++;
                }
            }

            return updated;
        }

        public static int ResetToCalibrated(GameObject avatarRoot, MiyukiAvatarContext context)
        {
            return ApplyProfile(avatarRoot, LookDevShaderLabPresetCatalog.CreateCalibratedDefault(), context);
        }

        private static void ScaleFloatProperty(
            Material mat,
            LookDevMaterialBaselineSnapshot snapshot,
            string prop,
            float scale,
            float minVal,
            float maxVal)
        {
            if (!mat.HasProperty(prop)) return;
            if (snapshot.TryGetBaseline(mat, prop, out float baseVal))
            {
                mat.SetFloat(prop, Mathf.Clamp(baseVal * scale, minVal, maxVal));
            }
        }

        private static void ScaleColorProperty(
            Material mat,
            LookDevMaterialBaselineSnapshot snapshot,
            string prop,
            float scale,
            float minChannel,
            float maxChannel)
        {
            if (!mat.HasProperty(prop)) return;
            if (snapshot.TryGetBaselineColor(mat, prop, out Color baseCol))
            {
                mat.SetColor(prop, new Color(
                    Mathf.Clamp(baseCol.r * scale, minChannel, maxChannel),
                    Mathf.Clamp(baseCol.g * scale, minChannel, maxChannel),
                    Mathf.Clamp(baseCol.b * scale, minChannel, maxChannel),
                    baseCol.a));
            }
        }
    }
}
