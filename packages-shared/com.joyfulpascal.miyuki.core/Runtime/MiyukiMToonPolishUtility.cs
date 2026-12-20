using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Shared anime MToon10 / AAAAnime material polish, outline/rim configuration,
    /// and smooth tangent-space outline normal baking utility.
    /// </summary>
    public static class MiyukiMToonPolishUtility
    {
        public static void ApplyAnimeMToonPolish(GameObject targetRoot, bool useSharedMaterials = false)
        {
            if (targetRoot == null) return;

            Texture2D faceSdfMap = Resources.Load<Texture2D>("Textures/MiyukiFaceSdfMap");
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
                rend.receiveShadows = false;

                if (rend is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    MiyukiOutlineNormalUtility.EnsureTangentSpaceSmoothNormals(smr.sharedMesh);
                }
                else if (rend is MeshRenderer)
                {
                    MeshFilter mf = rend.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        MiyukiOutlineNormalUtility.EnsureTangentSpaceSmoothNormals(mf.sharedMesh);
                    }
                }

                Material[] mats = (!useSharedMaterials && Application.isPlaying) ? rend.materials : rend.sharedMaterials;
                if (mats == null) continue;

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
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0024f, new Color(0.02f, 0.03f, 0.09f, 1f), new Color(0.24f, 0.44f, 0.76f, 1f), 4.4f, 0.026f);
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
                        if (aaaFaceShader != null && mat.shader != aaaFaceShader)
                        {
                            mat.shader = aaaFaceShader;
                            matChanged = true;
                        }
                        if (faceSdfMap != null && mat.HasProperty("_FaceSdfMap") && mat.GetTexture("_FaceSdfMap") != faceSdfMap)
                        {
                            mat.SetTexture("_FaceSdfMap", faceSdfMap);
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
                            matChanged = true;
                        }
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0036f, new Color(0.25f, 0.12f, 0.11f, 1f), new Color(0.14f, 0.24f, 0.32f, 1f), 5.0f, 0.025f);
                    }
                    else if (isHair)
                    {
                        if (aaaHairShader != null && mat.shader != aaaHairShader)
                        {
                            mat.shader = aaaHairShader;
                            matChanged = true;
                        }
                        if (mat.HasProperty("_Cull") && mat.GetInt("_Cull") != 0)
                        {
                            mat.SetInt("_Cull", 0);
                            matChanged = true;
                        }
                        if (mat.renderQueue != (int)RenderQueue.Geometry)
                        {
                            mat.renderQueue = (int)RenderQueue.Geometry;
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
                        matChanged |= ConfigureMaterialOutlineAndRim(mat, 0.0024f, new Color(0.02f, 0.03f, 0.09f, 1f), new Color(0.24f, 0.44f, 0.76f, 1f), 4.4f, 0.026f);
                    }
                    else if (isBlush || alphaMode == 2)
                    {
                        matChanged |= DisableMaterialOutline(mat);
                    }
                    else
                    {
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
                            Texture specMaskTex = mat.GetTexture("_SpecMaskMap");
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
                            float targetSpecMaskStrength = specMaskTex != null ? 0.85f : 0f;
                            if (!Mathf.Approximately(mat.GetFloat("_SpecMaskStrength"), targetSpecMaskStrength))
                            {
                                mat.SetFloat("_SpecMaskStrength", targetSpecMaskStrength);
                                matChanged = true;
                            }
                        }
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
                            ? new Color(0.30f, 0.14f, 0.14f, 1f)
                            : (isEmissiveCrystal || isCrystalIdol || isHairpin
                                ? new Color(0.06f, 0.16f, 0.34f, 1f)
                                : (isBoots
                                    ? new Color(0.04f, 0.05f, 0.09f, 1f)
                                    : (isHeadphonesBody || isGlassesFrame
                                        ? new Color(0.14f, 0.20f, 0.30f, 1f)
                                        : (isCozyKnit
                                            ? new Color(0.22f, 0.20f, 0.18f, 1f)
                                            : (isMetal
                                                ? new Color(0.14f, 0.12f, 0.08f, 1f)
                                                : (isSkin ? new Color(0.25f, 0.12f, 0.11f, 1f) : new Color(0.06f, 0.17f, 0.18f, 1f)))))));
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
                        }
                    }

#if UNITY_EDITOR
                    if (matChanged && !Application.isPlaying)
                    {
                        UnityEditor.EditorUtility.SetDirty(mat);
                    }
#endif
                }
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
        public static readonly int ShaderIdOverlaySsaaActive = Shader.PropertyToID("_MiyukiOverlaySsaaActive");
        public static readonly int ShaderIdOverlaySsaaTex = Shader.PropertyToID("_MiyukiOverlaySsaaTex");
        public static readonly int ShaderIdOverlaySsaaTexelSize = Shader.PropertyToID("_MiyukiOverlaySsaaTex_TexelSize");

        private Quaternion _headRestLocalToRootRot = Quaternion.identity;
        private bool _headRestCaptured;
        private Vector2 _eyeSpringPos;
        private Vector2 _eyeSpringVel;
        private Vector3 _lastHeadFwdForJiggle;
        private bool _hasLastHeadFwdForJiggle;
        private float _wardrobeShimmerRemaining;
        private float _wardrobeShimmerDuration = 0.35f;
        private MiyukiAvatarContext _context;

        public void BindContext(MiyukiAvatarContext context) => _context = context;

        public Vector2 EyeSpringPos => _eyeSpringPos;
        public float WardrobeShimmerRemaining => _wardrobeShimmerRemaining;
        public bool HeadRestCaptured => _headRestCaptured;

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
