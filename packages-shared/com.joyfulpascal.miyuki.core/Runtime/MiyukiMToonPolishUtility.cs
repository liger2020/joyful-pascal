using System;
using System.Collections.Generic;
using UniGLTF;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    public readonly struct V7CraftDetectionReport
    {
        public bool HasEmbeddedFaceSdf { get; }
        public bool HasEmbeddedIlm { get; }
        public bool HasPreAuthoredColor0 { get; }
        public bool UsesFullFaceUv { get; }

        public bool IsV7Craft => HasEmbeddedFaceSdf || HasEmbeddedIlm || (UsesFullFaceUv && HasPreAuthoredColor0);

        public V7CraftDetectionReport(bool hasEmbeddedFaceSdf, bool hasEmbeddedIlm, bool hasPreAuthoredColor0, bool usesFullFaceUv)
        {
            HasEmbeddedFaceSdf = hasEmbeddedFaceSdf;
            HasEmbeddedIlm = hasEmbeddedIlm;
            HasPreAuthoredColor0 = hasPreAuthoredColor0;
            UsesFullFaceUv = usesFullFaceUv;
        }

        public string FormatBadge()
        {
            if (!IsV7Craft) return string.Empty;
            var parts = new List<string>(3);
            if (HasEmbeddedFaceSdf) parts.Add("SDF");
            if (HasEmbeddedIlm) parts.Add("ILM");
            if (HasPreAuthoredColor0) parts.Add("COLOR_0");
            return parts.Count > 0 ? $"v7 Craft: {string.Join(" + ", parts)}" : string.Empty;
        }
    }

    /// <summary>
    /// Shared anime MToon10 / AAAAnime material polish, outline/rim configuration,
    /// multi-row Ramp LUT binding, v7 VRM craft auto-ingestion, and smooth tangent-space
    /// outline normal baking utility.
    /// </summary>
    public static class MiyukiMToonPolishUtility
    {
        public const string AnimeRampLutResourcePath = "Textures/MiyukiAnimeRampLut";
        public static readonly Vector4 VroidTopLeftFaceUvScaleOffset = new Vector4(2f, 2f, 0f, -1f);
        public static readonly Vector4 FullUvFaceScaleOffset = new Vector4(1f, 1f, 0f, 0f);

        public const float RampRowSkinFace = 0f;
        public const float RampRowHairBangs = 1f;
        public const float RampRowWhiteFabric = 2f;
        public const float RampRowEmeraldUniform = 3f;
        public const float RampRowGoldMetal = 4f;
        public const float RampRowSheerKnit = 5f;
        public const float RampRowDarkLeather = 6f;
        public const float RampRowCrystalIdol = 7f;

        private static readonly string[] IlmSlotPropertyNames =
        {
            "_SpecMaskMap",
            "_MetallicGlossMap",
            "_OcclusionMap",
            "_RimTex",
            "_ParameterMap"
        };

        /// <summary>
        /// Auto-detects whether the Face submesh uses VRoid's top-left quadrant UV atlas ([0..0.5, 0.5..1.0])
        /// or standard full-UV [0..1, 0..1] (such as local-3d-studio v7 VRMs).
        /// </summary>
        public static Vector4 DetectFaceUvScaleOffset(Mesh mesh, int subMeshIndex)
        {
            if (mesh == null || !mesh.isReadable) return VroidTopLeftFaceUvScaleOffset;
            Vector2[] uvs = mesh.uv;
            if (uvs == null || uvs.Length == 0) return VroidTopLeftFaceUvScaleOffset;

            float minU = float.MaxValue;
            float maxU = float.MinValue;
            float minV = float.MaxValue;
            float maxV = float.MinValue;
            bool any = false;

            if (subMeshIndex >= 0 && subMeshIndex < mesh.subMeshCount)
            {
                int[] tris = mesh.GetTriangles(subMeshIndex);
                for (int i = 0; i < tris.Length; i++)
                {
                    int idx = tris[i];
                    if ((uint)idx >= (uint)uvs.Length) continue;
                    Vector2 uv = uvs[idx];
                    if (uv.x < minU) minU = uv.x;
                    if (uv.x > maxU) maxU = uv.x;
                    if (uv.y < minV) minV = uv.y;
                    if (uv.y > maxV) maxV = uv.y;
                    any = true;
                }
            }
            else
            {
                for (int i = 0; i < uvs.Length; i++)
                {
                    Vector2 uv = uvs[i];
                    if (uv.x < minU) minU = uv.x;
                    if (uv.x > maxU) maxU = uv.x;
                    if (uv.y < minV) minV = uv.y;
                    if (uv.y > maxV) maxV = uv.y;
                    any = true;
                }
            }

            if (!any) return VroidTopLeftFaceUvScaleOffset;
            if (maxU <= 0.56f && minV >= 0.44f)
            {
                return VroidTopLeftFaceUvScaleOffset;
            }
            return FullUvFaceScaleOffset;
        }

        private static bool IsDefaultMiyukiFaceSdf(Texture tex)
        {
            return tex != null && string.Equals(tex.name, "MiyukiFaceSdfMap", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSdfTextureName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            if (n == "miyukifacesdfmap") return false;
            return n.Contains("face_sdf") || n.Contains("facesdf") || n.Contains("sdf_face") || n.Contains("sdfmap") || n.Contains("_sdf") || n.EndsWith("sdf");
        }

        private static bool IsIlmTextureName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            if (n.Contains("specmask")) return false;
            return n == "ilm" || n.Contains("_ilm") || n.Contains("ilm_") || n.Contains("ilmmap") || n.Contains("ilmmask") || n.EndsWith("ilm");
        }

        private static bool IsGenericUnnamedTexture(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = name.Trim().ToLowerInvariant();
            return n.StartsWith("image_") || n.StartsWith("texture_") || n.StartsWith("tex_");
        }

        private static bool IsGenericSharedIlmName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim().ToLowerInvariant();
            return n == "ilm" || n == "ilm_map" || n == "ilmmap" || n == "ilmmask" ||
                   n == "v7_ilm" || n == "character_ilm" || n == "avatar_ilm" || n == "shared_ilm";
        }

        private static bool MatchesMaterialNameToTexture(string matName, string texNameLower)
        {
            if (string.IsNullOrEmpty(matName) || string.IsNullOrEmpty(texNameLower)) return false;
            string clean = matName.Replace(" (instance)", string.Empty).Trim().ToLowerInvariant();
            if (clean.StartsWith("miyuki.")) clean = clean.Substring("miyuki.".Length);
            if (clean.StartsWith("mat_")) clean = clean.Substring("mat_".Length);
            if (clean.StartsWith("mi_")) clean = clean.Substring("mi_".Length);
            if (clean.StartsWith("m_")) clean = clean.Substring("m_".Length);
            if (string.IsNullOrEmpty(clean)) return false;
            if (texNameLower.Contains(clean)) return true;

            string[] tokens = clean.Split(new[] { '_', '-', '.', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i];
                if (tok.Length < 4) continue;
                if (tok == "v7" || tok == "mat" || tok == "mesh" || tok == "mtoon" || tok == "material" || tok == "outfit") continue;
                if (texNameLower.Contains(tok)) return true;
            }
            return false;
        }

        public static Texture FindEmbeddedFaceSdfTexture(Material faceMat, IReadOnlyList<Texture> gltfTextures, bool isFullFaceUv)
        {
            if (faceMat != null)
            {
                if (faceMat.HasProperty("_FaceSdfMap"))
                {
                    Texture t = faceMat.GetTexture("_FaceSdfMap");
                    if (t != null && !IsDefaultMiyukiFaceSdf(t) &&
                        !string.Equals(t.name, RuntimeFaceSdfBaker.BakedTextureName, StringComparison.OrdinalIgnoreCase))
                    {
                        return t;
                    }
                }
                if (faceMat.HasProperty("_ShadingShiftTex"))
                {
                    Texture t = faceMat.GetTexture("_ShadingShiftTex");
                    if (t != null &&
                        !string.Equals(t.name, RuntimeFaceSdfBaker.BakedTextureName, StringComparison.OrdinalIgnoreCase) &&
                        (IsSdfTextureName(t.name) || (isFullFaceUv && IsGenericUnnamedTexture(t.name))))
                    {
                        return t;
                    }
                }
            }
            if (gltfTextures != null)
            {
                for (int i = 0; i < gltfTextures.Count; i++)
                {
                    Texture t = gltfTextures[i];
                    if (t != null &&
                        !string.Equals(t.name, RuntimeFaceSdfBaker.BakedTextureName, StringComparison.OrdinalIgnoreCase) &&
                        IsSdfTextureName(t.name))
                    {
                        return t;
                    }
                }
            }
            return null;
        }

        public static Texture FindEmbeddedIlmTexture(Material mat, IReadOnlyList<Texture> gltfTextures, bool allowGenericFallback = false)
        {
            if (mat != null)
            {
                if (mat.HasProperty("_SpecMaskMap") && mat.HasProperty("_SpecMaskLayout") && mat.GetFloat("_SpecMaskLayout") > 0.5f)
                {
                    Texture t = mat.GetTexture("_SpecMaskMap");
                    if (t != null) return t;
                }
                for (int p = 0; p < IlmSlotPropertyNames.Length; p++)
                {
                    string prop = IlmSlotPropertyNames[p];
                    if (!mat.HasProperty(prop)) continue;
                    Texture t = mat.GetTexture(prop);
                    if (t != null && IsIlmTextureName(t.name)) return t;
                }
            }
            if (gltfTextures != null)
            {
                string mName = (mat?.name ?? string.Empty).Replace(" (Instance)", string.Empty).ToLowerInvariant();
                Texture sharedAtlasIlm = null;
                int totalIlmCount = 0;
                for (int i = 0; i < gltfTextures.Count; i++)
                {
                    Texture t = gltfTextures[i];
                    if (t == null || !IsIlmTextureName(t.name)) continue;
                    totalIlmCount++;
                    string tLower = t.name.ToLowerInvariant();
                    if (MatchesMaterialNameToTexture(mName, tLower)) return t;
                    if (sharedAtlasIlm == null && IsGenericSharedIlmName(tLower)) sharedAtlasIlm = t;
                }
                if (allowGenericFallback && totalIlmCount == 1 && sharedAtlasIlm != null)
                {
                    return sharedAtlasIlm;
                }
            }
            return null;
        }

        /// <summary>
        /// Inspects an avatar hierarchy for local-3d-studio v7 VRM craft markers: embedded Face SDF,
        /// embedded Genshin/v7 ILM masks, full-UV face atlas layout, and pre-authored COLOR_0 smooth normals.
        /// </summary>
        public static IReadOnlyList<Texture> FindAvatarRuntimeGltfTextures(GameObject avatarRoot)
        {
            RuntimeGltfInstance inst = FindAvatarRuntimeGltfInstance(avatarRoot);
            return inst != null ? inst.Textures : null;
        }

        private static RuntimeGltfInstance FindAvatarRuntimeGltfInstance(GameObject avatarRoot)
        {
            if (avatarRoot == null) return null;
            RuntimeGltfInstance[] instances = avatarRoot.GetComponentsInChildren<RuntimeGltfInstance>(true);
            for (int i = 0; i < instances.Length; i++)
            {
                RuntimeGltfInstance inst = instances[i];
                if (inst == null) continue;
                if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(inst.transform, avatarRoot.transform)) continue;
                return inst;
            }
            return null;
        }

        public static V7CraftDetectionReport DetectV7Craft(GameObject avatarRoot)
        {
            if (avatarRoot == null)
            {
                return new V7CraftDetectionReport(false, false, false, false);
            }

            RuntimeGltfInstance gltfInst = FindAvatarRuntimeGltfInstance(avatarRoot);
            IReadOnlyList<Texture> gltfTextures = gltfInst != null ? gltfInst.Textures : null;
            StudioUrpSidecarBinding sidecar = avatarRoot.GetComponent<StudioUrpSidecarBinding>();

            bool hasEmbeddedSdf = sidecar != null && sidecar.HasFaceSdf;
            bool hasEmbeddedIlm = false;
            bool hasPreAuthoredColor0 = false;
            bool usesFullFaceUv = sidecar != null && sidecar.ResolveUsesFullFaceUv(false);

            if (gltfTextures != null)
            {
                for (int i = 0; i < gltfTextures.Count; i++)
                {
                    Texture t = gltfTextures[i];
                    if (t == null) continue;
                    if (IsSdfTextureName(t.name)) hasEmbeddedSdf = true;
                    if (IsIlmTextureName(t.name)) hasEmbeddedIlm = true;
                }
            }

            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;
                if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, avatarRoot.transform)) continue;

                Mesh rendMesh = null;
                if (rend is SkinnedMeshRenderer smr) rendMesh = smr.sharedMesh;
                else if (rend is MeshRenderer)
                {
                    MeshFilter mf = rend.GetComponent<MeshFilter>();
                    if (mf != null) rendMesh = mf.sharedMesh;
                }

                if (rendMesh != null && MiyukiOutlineNormalUtility.HasPreAuthoredSmoothOutlineNormals(rendMesh))
                {
                    hasPreAuthoredColor0 = true;
                }

                Material[] mats = rend.sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null) continue;
                    string mName = (mat.name ?? string.Empty).ToLowerInvariant();
                    bool isBrowLash = mName.Contains("brow_lash") || mName.Contains("eyelash") || (mName.Contains("brow") && mName.Contains("lash"));
                    bool isEyeHighlight = mName.Contains("eye_highlight") || mName.Contains("eyehighlight");
                    bool isFaceEye = !isBrowLash && !isEyeHighlight && (mName.Contains("face_eye") || (mName.Contains("eye") && !mName.Contains("lash")));
                    bool isFace = !isFaceEye && !isBrowLash && !isEyeHighlight && !mName.Contains("blush") && !mName.Contains("mouth") && mName.Contains("face");

                    if (isFace)
                    {
                        Vector4 uvSO = DetectFaceUvScaleOffset(rendMesh, i);
                        bool fullUv = Mathf.Approximately(uvSO.x, 1f) && Mathf.Approximately(uvSO.y, 1f);
                        if (fullUv) usesFullFaceUv = true;
                        if (FindEmbeddedFaceSdfTexture(mat, gltfTextures, fullUv) != null)
                        {
                            hasEmbeddedSdf = true;
                        }
                    }
                    else if (!isFaceEye && !isBrowLash && !isEyeHighlight && !mName.Contains("mouth"))
                    {
                        if (FindEmbeddedIlmTexture(mat, gltfTextures) != null)
                        {
                            hasEmbeddedIlm = true;
                        }
                    }
                }
            }

            return new V7CraftDetectionReport(hasEmbeddedSdf, hasEmbeddedIlm, hasPreAuthoredColor0, usesFullFaceUv);
        }

        private static bool ConfigureRampLut(Material mat, Texture2D rampLut, float rampRowId)
        {
            if (mat == null) return false;
            bool changed = false;
            if (mat.HasProperty("_RampLutTex") && rampLut != null && mat.GetTexture("_RampLutTex") != rampLut)
            {
                mat.SetTexture("_RampLutTex", rampLut);
                changed = true;
            }
            if (mat.HasProperty("_UseRampLut"))
            {
                float targetUse = rampLut != null ? 1f : 0f;
                if (!Mathf.Approximately(mat.GetFloat("_UseRampLut"), targetUse))
                {
                    mat.SetFloat("_UseRampLut", targetUse);
                    changed = true;
                }
            }
            if (mat.HasProperty("_RampRowId") && !Mathf.Approximately(mat.GetFloat("_RampRowId"), rampRowId))
            {
                mat.SetFloat("_RampRowId", rampRowId);
                changed = true;
            }
            return changed;
        }

        private static bool ConfigureOutlineTint(Material mat, float albedoTint, float tintPower)
        {
            if (mat == null) return false;
            bool changed = false;
            if (mat.HasProperty("_OutlineAlbedoTint") && !Mathf.Approximately(mat.GetFloat("_OutlineAlbedoTint"), albedoTint))
            {
                mat.SetFloat("_OutlineAlbedoTint", albedoTint);
                changed = true;
            }
            if (mat.HasProperty("_OutlineTintPower") && !Mathf.Approximately(mat.GetFloat("_OutlineTintPower"), tintPower))
            {
                mat.SetFloat("_OutlineTintPower", tintPower);
                changed = true;
            }
            return changed;
        }

        public static void ApplyAnimeMToonPolish(GameObject targetRoot, bool useSharedMaterials = false)
        {
            if (targetRoot == null) return;

            Texture2D faceSdfMap = Resources.Load<Texture2D>("Textures/MiyukiFaceSdfMap");
            Texture2D animeRampLut = Resources.Load<Texture2D>(AnimeRampLutResourcePath);
            if (animeRampLut != null)
            {
                Shader.SetGlobalTexture(MiyukiCharacterShaderGlobals.ShaderIdRampLutTex, animeRampLut);
            }
            RuntimeGltfInstance gltfInst = FindAvatarRuntimeGltfInstance(targetRoot);
            IReadOnlyList<Texture> gltfTextures = gltfInst != null ? gltfInst.Textures : null;
            StudioUrpSidecarBinding sidecar = targetRoot.GetComponent<StudioUrpSidecarBinding>();

            Shader aaaFaceShader = Shader.Find("JoyfulPascal/AAAAnimeFace");
            Shader aaaHairShader = Shader.Find("JoyfulPascal/AAAAnimeHair");
            Shader bangsShader = Shader.Find("JoyfulPascal/MToon10Bangs");
            Shader browShader = Shader.Find("JoyfulPascal/MToon10BrowThroughBangs");
            Shader aaaEyeShader = Shader.Find("JoyfulPascal/AAAAnimeEye");
            Shader aaaEyeHighlightShader = Shader.Find("JoyfulPascal/AAAAnimeEyeHighlight");
            Shader aaaMouthShader = Shader.Find("JoyfulPascal/AAAAnimeMouth");
            Shader aaaSheerShader = Shader.Find("JoyfulPascal/AAAAnimeSheer");
            Shader aaaToonShader = Shader.Find("JoyfulPascal/AAAAnimeToon");
            Shader glassLensShader = Shader.Find("JoyfulPascal/MiyukiGlassLens");

            Renderer[] renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;
                if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, targetRoot.transform)) continue;

                Mesh rendMesh = null;
                if (rend is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    rendMesh = smr.sharedMesh;
                    MiyukiOutlineNormalUtility.EnsureTangentSpaceSmoothNormals(rendMesh);
                }
                else if (rend is MeshRenderer)
                {
                    MeshFilter mf = rend.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        rendMesh = mf.sharedMesh;
                        MiyukiOutlineNormalUtility.EnsureTangentSpaceSmoothNormals(rendMesh);
                    }
                }

                Material[] mats = (!useSharedMaterials && Application.isPlaying) ? rend.materials : rend.sharedMaterials;
                if (mats == null)
                {
                    rend.receiveShadows = false;
                    continue;
                }

                bool hasHeadOrHairMat = false;
                bool hasClothingOrBodyShadowReceiver = false;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null || mat.shader == null) continue;
                    string sName = mat.shader.name ?? string.Empty;
                    bool isMToonOrAaa =
                        sName.IndexOf("MToon10", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        sName.StartsWith("JoyfulPascal/AAAAnime", StringComparison.OrdinalIgnoreCase) ||
                        sName.Equals("JoyfulPascal/MiyukiGlassLens", StringComparison.OrdinalIgnoreCase);
                    if (!isMToonOrAaa)
                    {
                        if (sidecar != null && sName.StartsWith("Local3DStudio/AAA_Anime", StringComparison.OrdinalIgnoreCase))
                        {
                            Vector4 fallbackUv = DetectFaceUvScaleOffset(rendMesh, i);
                            bool fallbackFull = Mathf.Approximately(fallbackUv.x, 1f) && Mathf.Approximately(fallbackUv.y, 1f);
                            StudioUrpSidecarIngestUtility.ApplyToLocal3DStudioUrpMaterial(mat, sidecar, fallbackFull);
                            continue;
                        }
                        SanitizeTransparentUrpPbrMaterial(mat);
                        continue;
                    }

                    bool matChanged = false;
                    string mName = (mat.name ?? string.Empty).ToLowerInvariant();
                    int alphaMode = mat.HasProperty("_AlphaMode") ? mat.GetInt("_AlphaMode") : 0;

                    if (mat.HasProperty("_ReceiveShadowRate") && !Mathf.Approximately(mat.GetFloat("_ReceiveShadowRate"), 0f))
                    {
                        mat.SetFloat("_ReceiveShadowRate", 0f);
                        matChanged = true;
                    }
                    if (mat.HasProperty("_GiEqualization") && !Mathf.Approximately(mat.GetFloat("_GiEqualization"), 0.38f))
                    {
                        mat.SetFloat("_GiEqualization", 0.38f);
                        matChanged = true;
                    }

                    bool isBangs = mName.Contains("hair_bangs");
                    bool isBrowLash = mName.Contains("brow_lash") || mName.Contains("eyelash") || (mName.Contains("brow") && mName.Contains("lash"));
                    bool isEyeHighlight = mName.Contains("eye_highlight") || mName.Contains("eyehighlight");
                    bool isMouth = mName.Contains("mouth");
                    bool isGlassesLens = mName.Contains("glasses_lens");
                    bool isCrystalRibbon = mName.Contains("crystal_ribbon");
                    bool isSheer = mName.Contains("sheer") || isCrystalRibbon;
                    bool isFaceEye = !isBrowLash && !isEyeHighlight && (mName.Contains("face_eye") || (mName.Contains("eye") && !mName.Contains("lash")));
                    bool isFace = !isFaceEye && !isBrowLash && !isEyeHighlight && !mName.Contains("blush") && mName.Contains("face");
                    bool isHairpin = mName.Contains("hairpin");
                    bool isHair = !isBangs && !isHairpin && mName.Contains("hair");
                    bool isBlush = mName.Contains("blush");
                    bool isNails = mName.Contains("nails");
                    bool isEmissiveCrystal = mName.Contains("crystal_brooch") || mName.Contains("headphones_emblem");
                    bool isGlassesFrame = mName.Contains("glasses_frame");
                    bool isHeadphonesBody = mName.Contains("headphones_body");
                    bool isCozyKnit = mName.Contains("outfit_cozy_knit");
                    bool isCrystalIdol = mName.Contains("outfit_crystal_idol");
                    bool isDressShirt = mName.Contains("outfit_dress_shirt");
                    bool isBoots = mName.Contains("boot") || mName.Contains("shoe");
                    bool isUniform = !isDressShirt && (mName.Contains("uniform") || mName.Contains("skirt"));
                    bool isMetal = mName.Contains("crest") || mName.Contains("tassel") || mName.Contains("metal") || isHairpin || isEmissiveCrystal || isGlassesFrame;
                    bool isSkin = !isFace && !isNails && (mName.Contains("skin") || mName.Contains("body"));
                    bool isGenericClothing = !isMetal && !isSkin && !isNails && !isHeadphonesBody && !isGlassesFrame && !isSheer && !isBlush &&
                        (mName.Contains("cloth") || mName.Contains("jacket") || mName.Contains("coat") || mName.Contains("dress") ||
                         mName.Contains("shirt") || mName.Contains("tops") || mName.Contains("bottoms") || mName.Contains("pants") ||
                         mName.Contains("sweater") || mName.Contains("outfit") || mName.Contains("sleeve") || mName.Contains("collar"));
                    bool isBodyOrClothingShadowSurface = isUniform || isDressShirt || isCozyKnit || isCrystalIdol || isSkin || isBoots || isGenericClothing;

                    if (isFace || isFaceEye || isMouth || isBrowLash || isEyeHighlight || isBangs || isHair || isBlush)
                    {
                        hasHeadOrHairMat = true;
                    }
                    if (isBodyOrClothingShadowSurface && alphaMode != 2)
                    {
                        hasClothingOrBodyShadowReceiver = true;
                    }

                    if (isBangs)
                    {
                        if (bangsShader != null && mat.shader != bangsShader)
                        {
                            mat.shader = bangsShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry + 1)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry + 1;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_BumpScale"))
                        {
                            float targetHairBump = mat.GetTexture("_BumpMap") != null ? 0.68f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_BumpScale"), targetHairBump))
                            {
                                mat.SetFloat("_BumpScale", targetHairBump);
                                matChanged = true;
                            }
                        }
                        matChanged |= ConfigureRampLut(mat, animeRampLut, RampRowHairBangs);
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0024f, new Color(0.28f, 0.34f, 0.56f, 1f), new Color(0.24f, 0.44f, 0.76f, 1f), 4.4f, 0.026f);
                        matChanged |= ConfigureOutlineTint(mat, 0.72f, 0.85f);
                    }
                    else if (isBrowLash)
                    {
                        if (browShader != null && mat.shader != browShader)
                        {
                            mat.shader = browShader;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_AlphaMode") && mat.GetInt("_AlphaMode") != 2)
                        {
                            mat.SetInt("_AlphaMode", 2);
                            matChanged = true;
                        }
                        if (!mat.IsKeywordEnabled("_ALPHABLEND_ON"))
                        {
                            mat.EnableKeyword("_ALPHABLEND_ON");
                            matChanged = true;
                        }
                        if (mat.IsKeywordEnabled("_ALPHATEST_ON"))
                        {
                            mat.DisableKeyword("_ALPHATEST_ON");
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent + 2)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 2;
                            matChanged = true;
                        }
                        if (sidecar != null && mat.HasProperty("_ThroughBangsAlpha"))
                        {
                            float targetThroughAlpha = sidecar.ResolvedThroughBangsAlpha;
                            if (!Mathf.Approximately(mat.GetFloat("_ThroughBangsAlpha"), targetThroughAlpha))
                            {
                                mat.SetFloat("_ThroughBangsAlpha", targetThroughAlpha);
                                matChanged = true;
                            }
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isEyeHighlight)
                    {
                        if (aaaEyeHighlightShader != null && mat.shader != aaaEyeHighlightShader)
                        {
                            mat.shader = aaaEyeHighlightShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent + 3)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 3;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isMouth)
                    {
                        if (aaaMouthShader != null && mat.shader != aaaMouthShader)
                        {
                            mat.shader = aaaMouthShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isGlassesLens)
                    {
                        if (glassLensShader != null && mat.shader != glassLensShader)
                        {
                            mat.shader = glassLensShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent + 4)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent + 4;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isSheer)
                    {
                        if (aaaSheerShader != null && mat.shader != aaaSheerShader)
                        {
                            mat.shader = aaaSheerShader;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Cutoff") && !Mathf.Approximately(mat.GetFloat("_Cutoff"), 0.04f))
                        {
                            mat.SetFloat("_Cutoff", 0.04f);
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Color"))
                        {
                            Color curCol = mat.GetColor("_Color");
                            Color targetCol = isCrystalRibbon
                                ? new Color(0.62f, 0.90f, 1.00f, 0.24f)
                                : new Color(curCol.r, curCol.g, curCol.b, 0.80f);
                            if (curCol != targetCol)
                            {
                                mat.SetColor("_Color", targetCol);
                                matChanged = true;
                            }
                        }
                        if (isCrystalRibbon && mat.HasProperty("_ShadeColor"))
                        {
                            Color targetShade = new Color(0.40f, 0.68f, 0.96f, 0.24f);
                            if (mat.GetColor("_ShadeColor") != targetShade)
                            {
                                mat.SetColor("_ShadeColor", targetShade);
                                matChanged = true;
                            }
                        }
                        if (mat.renderQueue != (int)RenderQueue.Transparent)
                        {
                            mat.renderQueue = (int)RenderQueue.Transparent;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isFaceEye)
                    {
                        if (aaaEyeShader != null && mat.shader != aaaEyeShader)
                        {
                            mat.shader = aaaEyeShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else if (isFace)
                    {
                        Vector4 detectedUvScaleOffset = DetectFaceUvScaleOffset(rendMesh, i);
                        bool detectedFullUv = Mathf.Approximately(detectedUvScaleOffset.x, 1f) && Mathf.Approximately(detectedUvScaleOffset.y, 1f);
                        bool isFullFaceUv = sidecar != null ? sidecar.ResolveUsesFullFaceUv(detectedFullUv) : detectedFullUv;
                        Vector4 faceUvScaleOffset = isFullFaceUv ? FullUvFaceScaleOffset : VroidTopLeftFaceUvScaleOffset;
                        Texture embeddedFaceSdf = FindEmbeddedFaceSdfTexture(mat, gltfTextures, isFullFaceUv);
                        RuntimeBakedFaceSdfBinding runtimeBakedSdf = targetRoot.GetComponent<RuntimeBakedFaceSdfBinding>();
                        Texture autoBakedFaceSdf = (runtimeBakedSdf != null && runtimeBakedSdf.HasBakedSdf) ? runtimeBakedSdf.BakedSdfTexture : null;
                        // Priority: 1. Sidecar -> 2. Embedded -> 3. Auto-Baked -> 4. Default MiyukiFaceSdfMap
                        Texture targetFaceSdf = (sidecar != null && sidecar.FaceSdfTexture != null)
                            ? sidecar.FaceSdfTexture
                            : (embeddedFaceSdf != null ? embeddedFaceSdf : (autoBakedFaceSdf != null ? autoBakedFaceSdf : faceSdfMap));

                        if (aaaFaceShader != null && mat.shader != aaaFaceShader)
                        {
                            mat.shader = aaaFaceShader;
                            matChanged = true;
                        }
                        if (targetFaceSdf != null && mat.HasProperty("_FaceSdfMap") && mat.GetTexture("_FaceSdfMap") != targetFaceSdf)
                        {
                            mat.SetTexture("_FaceSdfMap", targetFaceSdf);
                            matChanged = true;
                        }
                        if (mat.HasProperty("_FaceUvScaleOffset") && mat.GetVector("_FaceUvScaleOffset") != faceUvScaleOffset)
                        {
                            mat.SetVector("_FaceUvScaleOffset", faceUvScaleOffset);
                            matChanged = true;
                        }
                        if (sidecar != null && sidecar.FaceBangShadowTexture != null && mat.HasProperty("_FaceBangShadowMap"))
                        {
                            if (mat.GetTexture("_FaceBangShadowMap") != sidecar.FaceBangShadowTexture)
                            {
                                mat.SetTexture("_FaceBangShadowMap", sidecar.FaceBangShadowTexture);
                                matChanged = true;
                            }
                            if (mat.HasProperty("_UseBakedBangShadow") && !Mathf.Approximately(mat.GetFloat("_UseBakedBangShadow"), 1f))
                            {
                                mat.SetFloat("_UseBakedBangShadow", 1f);
                                matChanged = true;
                            }
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        matChanged |= ConfigureRampLut(mat, animeRampLut, RampRowSkinFace);
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0036f, new Color(0.46f, 0.28f, 0.26f, 1f), new Color(0.14f, 0.24f, 0.32f, 1f), 5.0f, 0.025f);
                        matChanged |= ConfigureOutlineTint(mat, 0.72f, 1.05f);
                    }
                    else if (isHair)
                    {
                        Shader targetHairShader = (sidecar != null && sidecar.StencilBrowOverBangEnabled && bangsShader != null)
                            ? bangsShader
                            : aaaHairShader;
                        if (targetHairShader != null && mat.shader != targetHairShader)
                        {
                            mat.shader = targetHairShader;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Cull") && mat.GetInt("_Cull") != 0)
                        {
                            mat.SetInt("_Cull", 0);
                            matChanged = true;
                        }
                        int targetHairQueue = (targetHairShader == bangsShader && bangsShader != null)
                            ? (int)RenderQueue.Geometry + 1
                            : (int)RenderQueue.Geometry;
                        if (mat.renderQueue != targetHairQueue)
                        {
                            mat.renderQueue = targetHairQueue;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_BumpScale"))
                        {
                            float targetHairBump = mat.GetTexture("_BumpMap") != null ? 0.68f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_BumpScale"), targetHairBump))
                            {
                                mat.SetFloat("_BumpScale", targetHairBump);
                                matChanged = true;
                            }
                        }
                        matChanged |= ConfigureRampLut(mat, animeRampLut, RampRowHairBangs);
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0024f, new Color(0.28f, 0.34f, 0.56f, 1f), new Color(0.24f, 0.44f, 0.76f, 1f), 4.4f, 0.026f);
                        matChanged |= ConfigureOutlineTint(mat, 0.72f, 0.85f);
                    }
                    else if (isBlush || alphaMode == 2)
                    {
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else
                    {
                        bool allowGenericIlmFallback = !isSkin && !isNails && !isEmissiveCrystal && !isGlassesFrame && !isHairpin;
                        Texture embeddedIlmTex = FindEmbeddedIlmTexture(mat, gltfTextures, allowGenericIlmFallback);
                        if (aaaToonShader != null && mat.shader != aaaToonShader)
                        {
                            mat.shader = aaaToonShader;
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Cull"))
                        {
                            int targetCull = (isMetal || isHeadphonesBody || isCozyKnit || isCrystalIdol || isDressShirt || isUniform || isBoots) ? 0 : 2;
                            if (mat.GetInt("_Cull") != targetCull)
                            {
                                mat.SetInt("_Cull", targetCull);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_BumpScale"))
                        {
                            bool hasBump = mat.GetTexture("_BumpMap") != null;
                            float targetBump = !hasBump ? 0f
                                : (isSkin ? 0f
                                : (isCozyKnit ? 0.40f
                                : ((isMetal || isHeadphonesBody || isGlassesFrame) ? 0.58f
                                : (isBoots ? 0.42f
                                : (isUniform ? 0.26f
                                : (isDressShirt ? 0.24f
                                : (isCrystalIdol ? 0.38f : 0.35f)))))));
                            if (!Mathf.Approximately(mat.GetFloat("_BumpScale"), targetBump))
                            {
                                mat.SetFloat("_BumpScale", targetBump);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_SpecMaskMap") && mat.HasProperty("_SpecMaskStrength"))
                        {
                            float targetSpecLayout = 0f;
                            Texture specMaskTex = null;
                            if (embeddedIlmTex != null)
                            {
                                specMaskTex = embeddedIlmTex;
                                targetSpecLayout = 1f;
                                if (mat.GetTexture("_SpecMaskMap") != specMaskTex)
                                {
                                    mat.SetTexture("_SpecMaskMap", specMaskTex);
                                    matChanged = true;
                                }
                            }
                            else
                            {
                                specMaskTex = mat.GetTexture("_SpecMaskMap");
                                if (specMaskTex == null)
                                {
                                    string cleanKey = mName.Replace(" (instance)", string.Empty).Replace(".", "_").Trim();
                                    specMaskTex = Resources.Load<Texture2D>("Textures/SpecMasks/" + cleanKey + "_specmask");
                                    if (specMaskTex != null)
                                    {
                                        mat.SetTexture("_SpecMaskMap", specMaskTex);
                                        matChanged = true;
                                    }
                                }
                                targetSpecLayout = (specMaskTex != null && IsIlmTextureName(specMaskTex.name)) ? 1f : 0f;
                            }
                            if (mat.HasProperty("_SpecMaskLayout") && !Mathf.Approximately(mat.GetFloat("_SpecMaskLayout"), targetSpecLayout))
                            {
                                mat.SetFloat("_SpecMaskLayout", targetSpecLayout);
                                matChanged = true;
                            }
                            float targetSpecMaskStrength = specMaskTex != null ? 0.85f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_SpecMaskStrength"), targetSpecMaskStrength))
                            {
                                mat.SetFloat("_SpecMaskStrength", targetSpecMaskStrength);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_ReceiveShadowStrength"))
                        {
                            float targetRecvShadow = isBodyOrClothingShadowSurface ? 0.32f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_ReceiveShadowStrength"), targetRecvShadow))
                            {
                                mat.SetFloat("_ReceiveShadowStrength", targetRecvShadow);
                                matChanged = true;
                            }
                        }
                        float targetRampRow = isSkin ? RampRowSkinFace
                            : (isDressShirt ? RampRowWhiteFabric
                            : (isUniform ? RampRowEmeraldUniform
                            : (isMetal ? RampRowGoldMetal
                            : (isCozyKnit ? RampRowSheerKnit
                            : ((isBoots || isHeadphonesBody) ? RampRowDarkLeather
                            : (isCrystalIdol ? RampRowCrystalIdol : RampRowWhiteFabric))))));
                        matChanged |= ConfigureRampLut(mat, animeRampLut, targetRampRow);

                        if (mat.HasProperty("_EmissionColor"))
                        {
                            Color targetEmissive = isEmissiveCrystal ? new Color(0.28f, 0.88f, 1.0f, 1f) : Color.black;
                            if (mat.GetColor("_EmissionColor") != targetEmissive)
                            {
                                mat.SetColor("_EmissionColor", targetEmissive);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_ClearCoatStrength"))
                        {
                            bool hasSpecMask = mat.HasProperty("_SpecMaskMap") && mat.GetTexture("_SpecMaskMap") != null;
                            float coat = isNails ? 0.85f : (isHeadphonesBody ? 0.54f : (isCrystalIdol ? (hasSpecMask ? 0f : 0.24f) : 0f));
                            if (!Mathf.Approximately(mat.GetFloat("_ClearCoatStrength"), coat))
                            {
                                mat.SetFloat("_ClearCoatStrength", coat);
                                matChanged = true;
                            }
                        }
                        if (mat.HasProperty("_MetallicSpecStrength"))
                        {
                            bool hasSpecMask = mat.HasProperty("_SpecMaskMap") && mat.GetTexture("_SpecMaskMap") != null;
                            float metalSpec = isMetal ? 0.86f : (isHeadphonesBody ? 0.28f : (isCrystalIdol ? (hasSpecMask ? 0f : 0.28f) : 0f));
                            if (!Mathf.Approximately(mat.GetFloat("_MetallicSpecStrength"), metalSpec))
                            {
                                mat.SetFloat("_MetallicSpecStrength", metalSpec);
                                matChanged = true;
                            }
                        }

                        float width = isNails ? 0.00035f
                            : (isGlassesFrame ? 0.00045f
                            : ((isHairpin || mName.Contains("crest")) ? 0.00050f
                            : (isHeadphonesBody ? 0.00075f
                            : (isBoots ? 0.0010f
                            : (isMetal ? 0.0012f
                            : (isSkin ? 0.0019f : 0.0019f))))));
                        Color outCol = isNails
                            ? new Color(0.46f, 0.28f, 0.28f, 1f)
                            : (isEmissiveCrystal || isCrystalIdol || isHairpin
                                ? new Color(0.26f, 0.42f, 0.66f, 1f)
                                : (isBoots
                                    ? new Color(0.24f, 0.28f, 0.38f, 1f)
                                    : (isHeadphonesBody || isGlassesFrame
                                        ? new Color(0.30f, 0.38f, 0.52f, 1f)
                                        : (isCozyKnit
                                            ? new Color(0.42f, 0.40f, 0.38f, 1f)
                                            : (isMetal
                                                ? new Color(0.36f, 0.32f, 0.22f, 1f)
                                                : (isSkin
                                                    ? new Color(0.46f, 0.28f, 0.26f, 1f)
                                                    : new Color(0.38f, 0.44f, 0.52f, 1f)))))));
                        float outlineTint = isSkin ? 0.72f
                            : ((isUniform || isDressShirt) ? 0.84f
                            : (isCozyKnit ? 0.80f
                            : (isBoots ? 0.70f : 0.78f)));
                        float outlinePower = isSkin ? 1.05f
                            : ((isUniform || isDressShirt) ? 1.15f
                            : (isBoots ? 0.90f : 1.08f));
                        Color rimCol = isSkin
                            ? new Color(0.14f, 0.24f, 0.32f, 1f)
                            : ((isCrystalIdol || isEmissiveCrystal || isHairpin)
                                ? new Color(0.35f, 0.82f, 1.0f, 1f)
                                : (isBoots
                                    ? new Color(0.24f, 0.34f, 0.50f, 1f)
                                    : (isHeadphonesBody || isGlassesFrame
                                        ? new Color(0.32f, 0.56f, 0.78f, 1f)
                                        : (isCozyKnit
                                            ? new Color(0.28f, 0.34f, 0.30f, 1f)
                                            : (isMetal ? new Color(0.38f, 0.34f, 0.22f, 1f) : new Color(0.16f, 0.36f, 0.34f, 1f))))));
                        if (isNails)
                        {
                            matChanged |= DisableMaterialOutline(mat);
                        }
                        else
                        {
                            matChanged |= ConfigureMaterialOutlineAndRim(mat, width, outCol, rimCol, 4.6f, 0.025f);
                            matChanged |= ConfigureOutlineTint(mat, outlineTint, outlinePower);
                        }
                    }

#if UNITY_EDITOR
                    if (matChanged && !Application.isPlaying)
                    {
                        UnityEditor.EditorUtility.SetDirty(mat);
                    }
#endif
                }

                // Selective soft shadow receiving: keep Face/Eye/Mouth/Brow/Bangs/Hair shadow-acne free,
                // while enabling soft architectural shadows on dedicated Body/Clothing renderers.
                rend.receiveShadows = !hasHeadOrHairMat && hasClothingOrBodyShadowReceiver;
            }
        }

        public static bool DisableMaterialOutline(Material mat)
        {
            if (mat == null) return false;
            bool changed = false;
            if (mat.HasProperty("_OutlineWidthMode") && mat.GetInt("_OutlineWidthMode") != 0)
            {
                mat.SetInt("_OutlineWidthMode", 0);
                changed = true;
            }
            if (mat.HasProperty("_OutlineWidth") && !Mathf.Approximately(mat.GetFloat("_OutlineWidth"), 0f))
            {
                mat.SetFloat("_OutlineWidth", 0f);
                changed = true;
            }
            if (mat.IsKeywordEnabled("_MTOON_OUTLINE_WORLD")) { mat.DisableKeyword("_MTOON_OUTLINE_WORLD"); changed = true; }
            if (mat.IsKeywordEnabled("_MTOON_OUTLINE_SCREEN")) { mat.DisableKeyword("_MTOON_OUTLINE_SCREEN"); changed = true; }
            return changed;
        }

        public static bool ConfigureMaterialOutlineAndRim(
            Material mat,
            float targetWidth,
            Color targetOutline,
            Color rimColor,
            float rimPower,
            float rimLift)
        {
            if (mat == null) return false;
            bool changed = false;
            if (mat.HasProperty("_OutlineWidthMode") && mat.GetInt("_OutlineWidthMode") != 1)
            {
                mat.SetInt("_OutlineWidthMode", 1);
                changed = true;
            }
            if (mat.shader != null && mat.shader.name.IndexOf("MToon10", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (!mat.IsKeywordEnabled("_MTOON_OUTLINE_WORLD")) { mat.EnableKeyword("_MTOON_OUTLINE_WORLD"); changed = true; }
                if (mat.IsKeywordEnabled("_MTOON_OUTLINE_SCREEN")) { mat.DisableKeyword("_MTOON_OUTLINE_SCREEN"); changed = true; }
            }
            else if (mat.shader != null && mat.shader.name.StartsWith("JoyfulPascal/AAAAnime", StringComparison.OrdinalIgnoreCase))
            {
                string[] stale = { "_MTOON_OUTLINE_WORLD", "_MTOON_OUTLINE_SCREEN", "_ALPHATEST_ON", "_ALPHABLEND_ON", "_NORMALMAP", "_MTOON_EMISSIVEMAP", "_MTOON_RIMMAP", "_MTOON_PARAMETERMAP" };
                for (int k = 0; k < stale.Length; k++)
                {
                    if (mat.IsKeywordEnabled(stale[k])) { mat.DisableKeyword(stale[k]); changed = true; }
                }
            }
            if (mat.HasProperty("_OutlineWidth") && !Mathf.Approximately(mat.GetFloat("_OutlineWidth"), targetWidth))
            {
                mat.SetFloat("_OutlineWidth", targetWidth);
                changed = true;
            }
            if (mat.HasProperty("_OutlineColor") && mat.GetColor("_OutlineColor") != targetOutline)
            {
                mat.SetColor("_OutlineColor", targetOutline);
                changed = true;
            }
            if (mat.HasProperty("_ShadingToonyFactor") && mat.GetFloat("_ShadingToonyFactor") < 0.88f)
            {
                mat.SetFloat("_ShadingToonyFactor", 0.89f);
                changed = true;
            }
            if (mat.HasProperty("_RimColor") && mat.GetColor("_RimColor").maxColorComponent < 0.01f)
            {
                mat.SetColor("_RimColor", rimColor);
                if (mat.HasProperty("_RimFresnelPower")) mat.SetFloat("_RimFresnelPower", rimPower);
                if (mat.HasProperty("_RimLift")) mat.SetFloat("_RimLift", rimLift);
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// Ensures transparent glTF/VRM materials imported onto Unity 6 URP 17.6 Lit / Simple Lit
        /// shaders configure separate alpha-channel blending (<c>_SrcBlendAlpha</c> / <c>_DstBlendAlpha</c>)
        /// and disable premultiplied specular preservation on Alpha-blended transparent quads.
        /// Fixes UniGLTF's UrpBaseShaderContext omitting <c>_DstBlendAlpha</c>, which otherwise lets
        /// low-alpha cornea or holographic fin cards punch transparent holes in Overlay / OBS Alpha renders.
        /// </summary>
        public static bool SanitizeTransparentUrpPbrMaterial(Material mat)
        {
            if (mat == null || mat.shader == null) return false;
            string sName = mat.shader.name ?? string.Empty;
            bool isUrpPbr =
                sName.Equals("Universal Render Pipeline/Lit", StringComparison.OrdinalIgnoreCase) ||
                sName.Equals("Universal Render Pipeline/Simple Lit", StringComparison.OrdinalIgnoreCase);
            if (!isUrpPbr) return false;

            if (!mat.HasProperty("_Surface") || mat.GetFloat("_Surface") < 0.5f)
            {
                return false;
            }

            int blendMode = mat.HasProperty("_Blend") ? Mathf.RoundToInt(mat.GetFloat("_Blend")) : 0;
            float targetSrcAlpha;
            float targetDstAlpha;
            switch (blendMode)
            {
                case 2: // Additive
                    targetSrcAlpha = (float)BlendMode.One;
                    targetDstAlpha = (float)BlendMode.One;
                    break;
                case 3: // Multiply
                    targetSrcAlpha = (float)BlendMode.Zero;
                    targetDstAlpha = (float)BlendMode.One;
                    break;
                default: // Alpha (0) & Premultiply (1)
                    targetSrcAlpha = (float)BlendMode.One;
                    targetDstAlpha = (float)BlendMode.OneMinusSrcAlpha;
                    break;
            }

            bool changed = false;
            if (mat.HasProperty("_SrcBlendAlpha") && !Mathf.Approximately(mat.GetFloat("_SrcBlendAlpha"), targetSrcAlpha))
            {
                mat.SetFloat("_SrcBlendAlpha", targetSrcAlpha);
                changed = true;
            }
            if (mat.HasProperty("_DstBlendAlpha") && !Mathf.Approximately(mat.GetFloat("_DstBlendAlpha"), targetDstAlpha))
            {
                mat.SetFloat("_DstBlendAlpha", targetDstAlpha);
                changed = true;
            }
            if (blendMode == 0 && mat.HasProperty("_BlendModePreserveSpecular") && !Mathf.Approximately(mat.GetFloat("_BlendModePreserveSpecular"), 0f))
            {
                mat.SetFloat("_BlendModePreserveSpecular", 0f);
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// Applies <see cref="SanitizeTransparentUrpPbrMaterial"/> across all renderers under <paramref name="targetRoot"/>.
        /// </summary>
        public static int SanitizeTransparentUrpPbrMaterials(GameObject targetRoot, bool useSharedMaterials = false)
        {
            if (targetRoot == null) return 0;
            int fixedCount = 0;
            Renderer[] renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;
                if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(rend.transform, targetRoot.transform)) continue;
                Material[] mats = (!useSharedMaterials && Application.isPlaying) ? rend.materials : rend.sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (SanitizeTransparentUrpPbrMaterial(mats[i]))
                    {
                        fixedCount++;
                    }
                }
            }
            return fixedCount;
        }
    }

    /// <summary>
    /// Per-character shader global driver owning head orientation basis, eye micro-jiggle spring,
    /// eye sparkle/dilation, and wardrobe shimmer pulse uniforms.
    /// </summary>
    public sealed class MiyukiCharacterShaderGlobals
    {
        public static readonly int ShaderIdHeadForwardWS = Shader.PropertyToID("_HeadForwardWS");
        public static readonly int ShaderIdHeadRightWS = Shader.PropertyToID("_HeadRightWS");
        public static readonly int ShaderIdHeadUpWS = Shader.PropertyToID("_HeadUpWS");
        public static readonly int ShaderIdEyeMicroJiggle = Shader.PropertyToID("_EyeMicroJiggle");
        public static readonly int ShaderIdEyeSparklePulse = Shader.PropertyToID("_EyeSparklePulse");
        public static readonly int ShaderIdEyeDilation = Shader.PropertyToID("_EyeDilation");
        public static readonly int ShaderIdMiyukiRimColor = Shader.PropertyToID("_MiyukiRimColor");
        public static readonly int ShaderIdMiyukiRimIntensity = Shader.PropertyToID("_MiyukiRimIntensity");
        public static readonly int ShaderIdMiyukiFillColor = Shader.PropertyToID("_MiyukiFillColor");
        public static readonly int ShaderIdWardrobeShimmerPulse = Shader.PropertyToID("_MiyukiWardrobeShimmerPulse");
        public static readonly int ShaderIdRampTimeBlend = Shader.PropertyToID("_MiyukiRampTimeBlend");
        public static readonly int ShaderIdRampLutTex = Shader.PropertyToID("_RampLutTex");
        public static readonly int ShaderIdOverlaySsaaActive = Shader.PropertyToID("_MiyukiOverlaySsaaActive");
        public static readonly int ShaderIdOverlaySsaaTex = Shader.PropertyToID("_MiyukiOverlaySsaaTex");
        public static readonly int ShaderIdOverlaySsaaTexelSize = Shader.PropertyToID("_MiyukiOverlaySsaaTex_TexelSize");
        public static readonly int ShaderIdFaceMicroDetailWeights = Shader.PropertyToID("_MiyukiFaceMicroDetailWeights");

        private Quaternion _headRestLocalToRootRot = Quaternion.identity;
        private bool _headRestCaptured;
        private Vector2 _eyeSpringPos;
        private Vector2 _eyeSpringVel;
        private Vector3 _lastHeadFwdForJiggle;
        private bool _hasLastHeadFwdForJiggle;
        private float _wardrobeShimmerRemaining;
        private float _wardrobeShimmerDuration = 0.35f;
        private Vector4 _smoothedMicroDetailWeights;
        private MiyukiAvatarContext _context;

        public void BindContext(MiyukiAvatarContext context) => _context = context;

        public Vector2 EyeSpringPos => _eyeSpringPos;
        public float WardrobeShimmerRemaining => _wardrobeShimmerRemaining;
        public bool HeadRestCaptured => _headRestCaptured;
        public Vector4 CurrentMicroDetailWeights => _smoothedMicroDetailWeights;

        public void UpdateMicroDetailGlobals(float dt, FaceMicroDetailWeights targetWeights)
        {
            Vector4 target = targetWeights.ToVector4();
            _smoothedMicroDetailWeights = FaceMicroDetailEvaluator.DampToward(_smoothedMicroDetailWeights, target, dt);
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalVector(ShaderIdFaceMicroDetailWeights, _smoothedMicroDetailWeights);
            }
        }

        public void SetHeadRest(Quaternion localToRootRot, bool captured)
        {
            _headRestLocalToRootRot = localToRootRot;
            _headRestCaptured = captured;
        }

        public void ResetHeadRest()
        {
            _headRestLocalToRootRot = Quaternion.identity;
            _headRestCaptured = false;
        }

        public void TriggerWardrobeShimmerPulse(float durationSec = 0.35f)
        {
            _wardrobeShimmerDuration = Mathf.Max(0.10f, durationSec);
            _wardrobeShimmerRemaining = _wardrobeShimmerDuration;
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalFloat(ShaderIdWardrobeShimmerPulse, 1f);
            }
        }

        public void UpdateGlobals(
            float dt,
            Transform rootTf,
            Transform headBone,
            float happyWeight,
            float elapsedDynamicsTime,
            MiyukiAvatarPoseCompositor poseCompositor = null)
        {
            if (rootTf == null) return;

            Vector3 headFwd = rootTf.forward;
            Vector3 headRight = rootTf.right;
            Vector3 headUp = rootTf.up;

            if (headBone != null)
            {
                if (!_headRestCaptured)
                {
                    if (poseCompositor != null && poseCompositor.TryGetRestPose(headBone, out MiyukiBoneRestPose pose))
                    {
                        _headRestLocalToRootRot = pose.initWorldRotation;
                    }
                    else
                    {
                        _headRestLocalToRootRot = Quaternion.Inverse(rootTf.rotation) * headBone.rotation;
                    }
                    _headRestCaptured = true;
                }

                Quaternion restWorld = rootTf.rotation * _headRestLocalToRootRot;
                Quaternion delta = headBone.rotation * Quaternion.Inverse(restWorld);
                headFwd = (delta * rootTf.forward).normalized;
                headRight = (delta * rootTf.right).normalized;
                headUp = (delta * rootTf.up).normalized;
            }

            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalVector(ShaderIdHeadForwardWS, new Vector4(headFwd.x, headFwd.y, headFwd.z, 0f));
                Shader.SetGlobalVector(ShaderIdHeadRightWS, new Vector4(headRight.x, headRight.y, headRight.z, 0f));
                Shader.SetGlobalVector(ShaderIdHeadUpWS, new Vector4(headUp.x, headUp.y, headUp.z, 0f));
            }

            if (!_hasLastHeadFwdForJiggle)
            {
                _lastHeadFwdForJiggle = headFwd;
                _hasLastHeadFwdForJiggle = true;
            }
            if (dt > 1e-5f)
            {
                Vector3 fwdDelta = headFwd - _lastHeadFwdForJiggle;
                Vector2 accel = new Vector2(-Vector3.Dot(fwdDelta, headRight), -Vector3.Dot(fwdDelta, headUp)) * 0.35f;
                const float omega = 24f;
                const float zeta = 0.55f;
                Vector2 springForce = -omega * omega * _eyeSpringPos - 2f * zeta * omega * _eyeSpringVel + accel / Mathf.Max(dt, 0.008f);
                _eyeSpringVel += springForce * dt;
                _eyeSpringPos += _eyeSpringVel * dt;
                if (_eyeSpringPos.magnitude > 0.009f)
                {
                    _eyeSpringPos = _eyeSpringPos.normalized * 0.009f;
                }
            }
            _lastHeadFwdForJiggle = headFwd;

            float sparklePulse = 0.88f + 0.12f * Mathf.Sin(elapsedDynamicsTime * 2.6f) + happyWeight * 0.18f;
            float dilation = Mathf.Clamp(happyWeight * 0.22f, -0.15f, 0.30f);

            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalVector(ShaderIdEyeMicroJiggle, new Vector4(_eyeSpringPos.x, _eyeSpringPos.y, 0f, 0f));
                Shader.SetGlobalFloat(ShaderIdEyeSparklePulse, sparklePulse);
                Shader.SetGlobalFloat(ShaderIdEyeDilation, dilation);
            }

            if (_wardrobeShimmerRemaining > 0f)
            {
                _wardrobeShimmerRemaining = Mathf.Max(0f, _wardrobeShimmerRemaining - dt);
                float p = _wardrobeShimmerDuration > 1e-4f ? (_wardrobeShimmerRemaining / _wardrobeShimmerDuration) : 0f;
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    Shader.SetGlobalFloat(ShaderIdWardrobeShimmerPulse, Mathf.Sin(p * Mathf.PI));
                }
            }
            else if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Shader.SetGlobalFloat(ShaderIdWardrobeShimmerPulse, 0f);
            }
        }
    }
}
