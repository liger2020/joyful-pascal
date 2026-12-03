using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Wraps ASCII digit sequences with &lt;mspace=0.58em&gt; tags at TMP preprocessing time
    /// so Pomodoro &amp; Clock numerals stay fixed-width without altering component .text strings.
    /// </summary>
    public sealed class TabularNumeralPreprocessor : ITextPreprocessor
    {
        public static readonly TabularNumeralPreprocessor Shared = new TabularNumeralPreprocessor();

        public string PreprocessText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            var sb = new StringBuilder(text.Length + 32);
            bool inDigits = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool isDigit = c >= '0' && c <= '9';
                if (isDigit && !inDigits)
                {
                    sb.Append("<mspace=0.58em>");
                    inDigits = true;
                }
                else if (!isDigit && inDigits)
                {
                    sb.Append("</mspace>");
                    inDigits = false;
                }
                sb.Append(c);
            }
            if (inDigits)
            {
                sb.Append("</mspace>");
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 0.16s damped spring scale &amp; alpha open transition for Studio modals, drawers, and toasts.
    /// </summary>
    public sealed class UiSpringPanel : MonoBehaviour
    {
        public const float DefaultDurationSeconds = 0.16f;

        private CanvasGroup _canvasGroup;
        private float _elapsed;
        private float _duration = DefaultDurationSeconds;
        private bool _animating;

        public bool IsAnimating => _animating;
        public float CurrentAlpha => _canvasGroup != null ? _canvasGroup.alpha : 1f;

        private void Awake()
        {
            EnsureCanvasGroup();
        }

        private void OnEnable()
        {
            if (!_animating)
            {
                PlayOpen(immediate: false);
            }
        }

        private void OnDisable()
        {
            _animating = false;
        }

        public void PlayOpen(bool immediate = false)
        {
            EnsureCanvasGroup();
            _duration = DefaultDurationSeconds;
            if (immediate || !Application.isPlaying)
            {
                _animating = false;
                _elapsed = _duration;
                if (_canvasGroup != null) _canvasGroup.alpha = 1f;
                transform.localScale = Vector3.one;
                return;
            }

            _elapsed = 0f;
            _animating = true;
            if (_canvasGroup != null) _canvasGroup.alpha = 0.22f;
            transform.localScale = new Vector3(0.94f, 0.94f, 1f);
        }

        private void Update()
        {
            if (!_animating) return;
            StepAnimation(Time.unscaledDeltaTime);
        }

        public void StepAnimation(float dt)
        {
            if (!_animating) return;
            EnsureCanvasGroup();
            _elapsed += Mathf.Max(0f, dt);
            float t = Mathf.Clamp01(_elapsed / Mathf.Max(0.01f, _duration));

            float alpha = Mathf.SmoothStep(0.22f, 1f, t);
            float damped = 1f - Mathf.Exp(-t * 12f) * Mathf.Cos(t * Mathf.PI * 1.25f) * 0.06f;

            if (_canvasGroup != null) _canvasGroup.alpha = alpha;
            transform.localScale = new Vector3(damped, damped, 1f);

            if (t >= 1f)
            {
                _animating = false;
                if (_canvasGroup != null) _canvasGroup.alpha = 1f;
                transform.localScale = Vector3.one;
            }
        }

        private void EnsureCanvasGroup()
        {
            if (_canvasGroup == null)
            {
                _canvasGroup = GetComponent<CanvasGroup>();
                if (_canvasGroup == null)
                {
                    _canvasGroup = gameObject.AddComponent<CanvasGroup>();
                }
            }
        }
    }

    /// <summary>
    /// Pointer hover tooltip trigger for clean icon-only Studio dock &amp; transport buttons.
    /// </summary>
    public sealed class UiTooltipTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public static event Action OnAnyUiHover;

        public string TooltipText;
        public Action<string, RectTransform> OnHoverEnter;
        public Action OnHoverExit;

        public void OnPointerEnter(PointerEventData eventData)
        {
            var selectable = GetComponent<Selectable>();
            if (selectable != null && !selectable.IsInteractable()) return;
            OnAnyUiHover?.Invoke();
            if (!string.IsNullOrEmpty(TooltipText))
            {
                OnHoverEnter?.Invoke(TooltipText, transform as RectTransform);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            OnHoverExit?.Invoke();
        }

        private void OnDisable()
        {
            OnHoverExit?.Invoke();
        }
    }

    /// <summary>
    /// Holds SDF TextMeshPro fonts, preset materials, 9-slice sprites, and backing textures for the desktop UI,
    /// releasing every procedural GPU object cleanly on shutdown.
    /// </summary>
    public sealed class DesktopUiThemeResources : IDisposable
    {
        private readonly List<UnityEngine.Object> _ownedAssets = new List<UnityEngine.Object>();
        private readonly List<Action> _cleanupActions = new List<Action>();
        private bool _disposed;

        public Font UiFont { get; }
        public TMP_FontAsset PrimarySdfFont { get; }
        public TMP_FontAsset BoldSdfFont { get; }
        public TMP_FontAsset JapaneseSdfFont { get; }
        public TMP_FontAsset OsCjkFallbackSdfFont { get; }
        public Material SdfShadowPresetMaterial { get; }
        public Material SdfBoldShadowPresetMaterial { get; }
        public Material SdfCinemaSubtitleMaterial { get; }
        public Material SdfBoldCinemaSubtitleMaterial { get; }

        public Sprite RoundedPanelSprite { get; }
        public Sprite RoundedBorderSprite { get; }
        public Sprite PillSprite { get; }
        public Sprite CircleSprite { get; }
        public Sprite RingSprite { get; }
        public Sprite RingTrackSprite { get; }
        public Sprite WhitePixelSprite { get; }
        public Shader FrostedGlassShader { get; }

        public Sprite GetIcon(string key) => UiVectorIconFactory.GetIcon(key);

        internal DesktopUiThemeResources(
            Font uiFont,
            bool ownsFont,
            TMP_FontAsset primarySdfFont,
            bool ownsPrimarySdf,
            TMP_FontAsset boldSdfFont,
            bool ownsBoldSdf,
            TMP_FontAsset japaneseSdfFont,
            bool ownsJapaneseSdf,
            TMP_FontAsset osCjkFallbackSdfFont,
            Material sdfShadowPresetMaterial,
            Material sdfBoldShadowPresetMaterial,
            Material sdfCinemaSubtitleMaterial,
            Material sdfBoldCinemaSubtitleMaterial,
            Sprite roundedPanelSprite,
            Sprite roundedBorderSprite,
            Sprite pillSprite,
            Sprite circleSprite,
            Sprite ringSprite,
            Sprite ringTrackSprite,
            Sprite whitePixelSprite,
            Shader frostedGlassShader,
            IEnumerable<Texture2D> textures)
        {
            UiFont = uiFont;
            PrimarySdfFont = primarySdfFont;
            BoldSdfFont = boldSdfFont ?? primarySdfFont;
            JapaneseSdfFont = japaneseSdfFont;
            OsCjkFallbackSdfFont = osCjkFallbackSdfFont;
            SdfShadowPresetMaterial = sdfShadowPresetMaterial;
            SdfBoldShadowPresetMaterial = sdfBoldShadowPresetMaterial ?? sdfShadowPresetMaterial;
            SdfCinemaSubtitleMaterial = sdfCinemaSubtitleMaterial;
            SdfBoldCinemaSubtitleMaterial = sdfBoldCinemaSubtitleMaterial ?? sdfCinemaSubtitleMaterial;
            RoundedPanelSprite = roundedPanelSprite;
            RoundedBorderSprite = roundedBorderSprite;
            PillSprite = pillSprite;
            CircleSprite = circleSprite;
            RingSprite = ringSprite;
            RingTrackSprite = ringTrackSprite;
            WhitePixelSprite = whitePixelSprite;
            FrostedGlassShader = frostedGlassShader;

            if (ownsFont && uiFont != null) _ownedAssets.Add(uiFont);
            if (ownsPrimarySdf && primarySdfFont != null) _ownedAssets.Add(primarySdfFont);
            if (ownsBoldSdf && boldSdfFont != null && boldSdfFont != primarySdfFont) _ownedAssets.Add(boldSdfFont);
            if (ownsJapaneseSdf && japaneseSdfFont != null) _ownedAssets.Add(japaneseSdfFont);
            if (osCjkFallbackSdfFont != null) _ownedAssets.Add(osCjkFallbackSdfFont);
            if (sdfShadowPresetMaterial != null) _ownedAssets.Add(sdfShadowPresetMaterial);
            if (sdfBoldShadowPresetMaterial != null) _ownedAssets.Add(sdfBoldShadowPresetMaterial);
            if (sdfCinemaSubtitleMaterial != null) _ownedAssets.Add(sdfCinemaSubtitleMaterial);
            if (sdfBoldCinemaSubtitleMaterial != null) _ownedAssets.Add(sdfBoldCinemaSubtitleMaterial);

            if (roundedPanelSprite != null) _ownedAssets.Add(roundedPanelSprite);
            if (roundedBorderSprite != null) _ownedAssets.Add(roundedBorderSprite);
            if (pillSprite != null) _ownedAssets.Add(pillSprite);
            if (circleSprite != null) _ownedAssets.Add(circleSprite);
            if (ringSprite != null) _ownedAssets.Add(ringSprite);
            if (ringTrackSprite != null) _ownedAssets.Add(ringTrackSprite);
            if (whitePixelSprite != null) _ownedAssets.Add(whitePixelSprite);

            if (textures != null)
            {
                foreach (Texture2D tex in textures)
                {
                    if (tex != null) _ownedAssets.Add(tex);
                }
            }
        }

        internal void RegisterOwnedAsset(UnityEngine.Object asset)
        {
            if (asset != null && !_disposed)
            {
                _ownedAssets.Add(asset);
            }
        }

        internal void RegisterCleanup(Action action)
        {
            if (action != null && !_disposed)
            {
                _cleanupActions.Add(action);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            for (int i = _cleanupActions.Count - 1; i >= 0; i--)
            {
                try { _cleanupActions[i]?.Invoke(); }
                catch (Exception) { /* Ignore teardown cleanup edge cases */ }
            }
            _cleanupActions.Clear();

            for (int i = _ownedAssets.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object asset = _ownedAssets[i];
                if (asset == null) continue;

                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(asset);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(asset);
                }
            }

            _ownedAssets.Clear();
        }
    }

    /// <summary>
    /// Dark glassmorphic indigo/cyan/rose palette, OFL Dynamic SDF TextMeshProUGUI loaders,
    /// Dual-Kawase frosted panel factories, and shared uGUI builders (zero Win32 P/Invoke).
    /// </summary>
    public static class DesktopUiTheme
    {
        public static readonly Color PanelDeepBg = new Color32(0x0F, 0x17, 0x2A, 0xE6);
        public static readonly Color PanelCardBg = new Color32(0x1E, 0x29, 0x3B, 0xDE);
        public static readonly Color InputBg = new Color32(0x0B, 0x12, 0x22, 0xEC);
        public static readonly Color ButtonBg = new Color32(0x1E, 0x29, 0x3B, 0xEC);
        public static readonly Color ButtonActiveBg = new Color32(0x0E, 0x3A, 0x5A, 0xF2);
        public static readonly Color ButtonSelectedBg = new Color32(0x16, 0x56, 0x80, 0xF6);
        public static readonly Color DockPillBg = new Color32(0x0F, 0x17, 0x2A, 0xEB);
        public static readonly Color AccentCyan = new Color32(0x38, 0xBD, 0xF8, 0xFF);
        public static readonly Color AccentCyanSoft = new Color32(0x38, 0xBD, 0xF8, 0x42);
        public static readonly Color AccentRose = new Color32(0xF4, 0x72, 0xB6, 0xFF);
        public static readonly Color AccentRoseSoft = new Color32(0xF4, 0x72, 0xB6, 0x3D);
        public static readonly Color AccentEmerald = new Color32(0x34, 0xD3, 0x99, 0xFF);
        public static readonly Color AccentAmber = new Color32(0xFB, 0xBF, 0x24, 0xFF);
        public static readonly Color AccentDanger = new Color32(0xFB, 0x71, 0x85, 0xFF);
        public static readonly Color TextPrimary = new Color32(0xF8, 0xFA, 0xFC, 0xFF);
        public static readonly Color TextMuted = new Color32(0x94, 0xA3, 0xB8, 0xFF);
        public static readonly Color BorderSubtle = new Color32(0x94, 0xA3, 0xB8, 0x4C);
        public static readonly Color BorderCyan = new Color32(0x38, 0xBD, 0xF8, 0x6E);
        public static readonly Color FrostedGlassBg = new Color32(0x09, 0x0F, 0x1D, 0xCF);
        public static readonly Color FrostedGlassBorder = new Color32(0xCA, 0xE6, 0xFF, 0x62);
        public static readonly Color FrostedToastBg = new Color32(0x0B, 0x12, 0x22, 0xDC);
        public static readonly Color CinemaPillBg = new Color32(0x0B, 0x14, 0x26, 0xAE);

        private sealed class FrostedGlassRectSync : MonoBehaviour
        {
            public Material TargetMaterial;
            private RectTransform _rt;

            private void Awake()
            {
                _rt = transform as RectTransform;
                Sync();
            }

            private void OnEnable() => Sync();
            private void OnRectTransformDimensionsChange() => Sync();

            public void Sync()
            {
                if (TargetMaterial == null || _rt == null) return;
                Rect r = _rt.rect;
                float w = r.width > 1f ? r.width : Mathf.Abs(_rt.sizeDelta.x);
                float h = r.height > 1f ? r.height : Mathf.Abs(_rt.sizeDelta.y);
                if (w > 1f && h > 1f)
                {
                    TargetMaterial.SetVector("_RectSize", new Vector4(w, h, 0f, 0f));
                }
            }
        }

        public static Font LoadUiFont()
        {
            return LoadUiFontInternal(out _);
        }

        public static DesktopUiThemeResources CreateThemeResources()
        {
            Font font = LoadUiFontInternal(out bool ownsFont);

            // Load bundled OFL Plus Jakarta Sans + Noto Sans JP Dynamic SDF assets, with runtime fallback
            TMP_FontAsset primarySdf = Resources.Load<TMP_FontAsset>("Fonts/PlusJakartaSans-SDF");
            bool ownsPrimarySdf = false;
            if (primarySdf == null)
            {
                primarySdf = CreateRuntimeDynamicSdfFont(font, "RuntimePlusJakartaFallback_SDF");
                ownsPrimarySdf = primarySdf != null;
            }

            TMP_FontAsset boldSdf = Resources.Load<TMP_FontAsset>("Fonts/PlusJakartaSans-Bold-SDF");
            bool ownsBoldSdf = false;
            if (boldSdf == null)
            {
                boldSdf = primarySdf;
            }

            TMP_FontAsset jpSdf = Resources.Load<TMP_FontAsset>("Fonts/NotoSansJP-SDF");
            bool ownsJpSdf = false;

            TMP_FontAsset osCjkSdf = CreateRuntimeOsCjkFallbackSdf();

            AttachFallbackSafely(primarySdf, jpSdf);
            AttachFallbackSafely(primarySdf, osCjkSdf);
            if (boldSdf != null && boldSdf != primarySdf)
            {
                AttachFallbackSafely(boldSdf, jpSdf);
                AttachFallbackSafely(boldSdf, osCjkSdf);
            }
            if (jpSdf != null)
            {
                AttachFallbackSafely(jpSdf, osCjkSdf);
            }

            PrewarmAsciiIfDynamic(primarySdf);
            PrewarmAsciiIfDynamic(boldSdf);

            Material shadowMat = CreateSdfPresetMaterial(primarySdf, isCinemaSubtitle: false);
            Material boldShadowMat = boldSdf != null && boldSdf != primarySdf
                ? CreateSdfPresetMaterial(boldSdf, isCinemaSubtitle: false)
                : shadowMat;
            Material cinemaMat = CreateSdfPresetMaterial(primarySdf, isCinemaSubtitle: true);
            Material boldCinemaMat = boldSdf != null && boldSdf != primarySdf
                ? CreateSdfPresetMaterial(boldSdf, isCinemaSubtitle: true)
                : cinemaMat;

            Texture2D panelTex = BuildRoundedRectTexture(48, 48, 11f, borderOnly: false, borderThickness: 0f);
            Texture2D borderTex = BuildRoundedRectTexture(48, 48, 11f, borderOnly: true, borderThickness: 1.35f);
            Texture2D pillTex = BuildRoundedRectTexture(48, 36, 17f, borderOnly: false, borderThickness: 0f);
            Texture2D circleTex = BuildCircleTexture(28);
            Texture2D ringTex = BuildRingTexture(128, innerRadiusRatio: 0.78f, outerRadiusRatio: 0.96f);
            Texture2D ringTrackTex = BuildRingTexture(128, innerRadiusRatio: 0.80f, outerRadiusRatio: 0.94f);
            Texture2D whiteTex = BuildSolidWhiteTexture();

            Sprite panelSprite = CreateNineSliceSprite(panelTex, new Vector4(13f, 13f, 13f, 13f), "UiRoundedPanel");
            Sprite borderSprite = CreateNineSliceSprite(borderTex, new Vector4(13f, 13f, 13f, 13f), "UiRoundedBorder");
            Sprite pillSprite = CreateNineSliceSprite(pillTex, new Vector4(18f, 17f, 18f, 17f), "UiPill");
            Sprite circleSprite = Sprite.Create(circleTex, new Rect(0f, 0f, circleTex.width, circleTex.height), new Vector2(0.5f, 0.5f), 100f);
            circleSprite.name = "UiCircle";
            Sprite ringSprite = Sprite.Create(ringTex, new Rect(0f, 0f, ringTex.width, ringTex.height), new Vector2(0.5f, 0.5f), 100f);
            ringSprite.name = "UiRing";
            Sprite ringTrackSprite = Sprite.Create(ringTrackTex, new Rect(0f, 0f, ringTrackTex.width, ringTrackTex.height), new Vector2(0.5f, 0.5f), 100f);
            ringTrackSprite.name = "UiRingTrack";
            Sprite whiteSprite = Sprite.Create(whiteTex, new Rect(0f, 0f, whiteTex.width, whiteTex.height), new Vector2(0.5f, 0.5f), 100f);
            whiteSprite.name = "UiWhitePixel";

            Shader frostedShader = Shader.Find("JoyfulPascal/FrostedGlassUI");

            var resources = new DesktopUiThemeResources(
                font,
                ownsFont,
                primarySdf,
                ownsPrimarySdf,
                boldSdf,
                ownsBoldSdf,
                jpSdf,
                ownsJpSdf,
                osCjkSdf,
                shadowMat,
                boldShadowMat != shadowMat ? boldShadowMat : null,
                cinemaMat,
                boldCinemaMat != cinemaMat ? boldCinemaMat : null,
                panelSprite,
                borderSprite,
                pillSprite,
                circleSprite,
                ringSprite,
                ringTrackSprite,
                whiteSprite,
                frostedShader,
                new[] { panelTex, borderTex, pillTex, circleTex, ringTex, ringTrackTex, whiteTex });

            if (osCjkSdf != null)
            {
                resources.RegisterCleanup(() =>
                {
                    primarySdf?.fallbackFontAssetTable?.Remove(osCjkSdf);
                    boldSdf?.fallbackFontAssetTable?.Remove(osCjkSdf);
                    jpSdf?.fallbackFontAssetTable?.Remove(osCjkSdf);
                });
            }

            return resources;
        }

        private static TMP_FontAsset CreateRuntimeDynamicSdfFont(Font sourceFont, string name)
        {
            if (sourceFont == null) return null;
            try
            {
                TMP_FontAsset fa = TMP_FontAsset.CreateFontAsset(sourceFont, 72, 8, GlyphRenderMode.SDFAA, 1024, 1024);
                if (fa != null)
                {
                    fa.name = name;
                    fa.atlasPopulationMode = AtlasPopulationMode.Dynamic;
                    fa.isMultiAtlasTexturesEnabled = true;
                    fa.hideFlags = HideFlags.HideAndDontSave;
                    return fa;
                }
            }
            catch (Exception)
            {
                // Fallback safely if FontEngine is unavailable in headless mode
            }
            return null;
        }

        private static void AttachFallbackSafely(TMP_FontAsset target, TMP_FontAsset fallback)
        {
            if (target == null || fallback == null || target == fallback) return;
            target.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
            if (!target.fallbackFontAssetTable.Contains(fallback))
            {
                target.fallbackFontAssetTable.Add(fallback);
            }
        }

        private static Material CreateSdfPresetMaterial(TMP_FontAsset fontAsset, bool isCinemaSubtitle)
        {
            if (fontAsset == null || fontAsset.material == null) return null;
            var mat = new Material(fontAsset.material)
            {
                name = isCinemaSubtitle ? "SdfCinemaSubtitleMat" : "SdfShadowPresetMat",
                hideFlags = HideFlags.HideAndDontSave
            };

            mat.EnableKeyword("UNDERLAY_ON");
            if (isCinemaSubtitle)
            {
                mat.EnableKeyword("OUTLINE_ON");
                mat.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0.02f, 0.04f, 0.10f, 0.98f));
                mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.22f);
                mat.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0.01f, 0.02f, 0.06f, 0.95f));
                mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.45f);
                mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.65f);
                mat.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.36f);
                mat.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.28f);
            }
            else
            {
                mat.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0.02f, 0.03f, 0.08f, 0.65f));
                mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.28f);
                mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.40f);
                mat.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.10f);
                mat.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.24f);
            }
            return mat;
        }

        private static Font LoadUiFontInternal(out bool ownsFont)
        {
            ownsFont = false;
            Font bundled = Resources.Load<Font>("Fonts/PlusJakartaSans-SemiBold");
            if (bundled != null) return bundled;

            try
            {
                Font osFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Yu Gothic UI Semibold", "Meiryo UI", "Segoe UI Semibold", "Segoe UI", "Arial" },
                    16);
                if (osFont != null)
                {
                    ownsFont = true;
                    return osFont;
                }
            }
            catch (Exception)
            {
                // Fall back to Unity built-in font below.
            }

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static TMP_FontAsset CreateRuntimeOsCjkFallbackSdf()
        {
            string[] candidates = { "Yu Gothic UI", "Meiryo UI", "Segoe UI", "Arial" };
            foreach (string family in candidates)
            {
                try
                {
                    TMP_FontAsset fa = TMP_FontAsset.CreateFontAsset(family, "Regular", 72);
                    if (fa != null)
                    {
                        fa.name = $"RuntimeOsCjkFallback_{family}";
                        fa.isMultiAtlasTexturesEnabled = true;
                        fa.hideFlags = HideFlags.HideAndDontSave;
                        return fa;
                    }
                }
                catch (Exception)
                {
                    // Try next system font family
                }
            }
            return null;
        }

        private static void PrewarmAsciiIfDynamic(TMP_FontAsset fontAsset)
        {
            if (fontAsset == null || fontAsset.atlasPopulationMode == AtlasPopulationMode.Static) return;
            if (fontAsset.characterTable != null && fontAsset.characterTable.Count >= 90) return;
            try
            {
                var sb = new StringBuilder(110);
                for (char c = ' '; c <= '~'; c++) sb.Append(c);
                sb.Append("•×♥…—–");
                fontAsset.TryAddCharacters(sb.ToString(), out _);
            }
            catch (Exception)
            {
                // Safe fallback in headless tests without FontEngine
            }
        }

        private static Sprite CreateNineSliceSprite(Texture2D tex, Vector4 border, string name)
        {
            Sprite sp = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                border);
            sp.name = name;
            return sp;
        }

        private static Texture2D BuildRoundedRectTexture(
            int width,
            int height,
            float radius,
            bool borderOnly,
            float borderThickness)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color32[width * height];
            float hw = width * 0.5f;
            float hh = height * 0.5f;

            for (int y = 0; y < height; y++)
            {
                float py = y + 0.5f;
                for (int x = 0; x < width; x++)
                {
                    float px = x + 0.5f;
                    float dx = Mathf.Abs(px - hw) - (hw - radius);
                    float dy = Mathf.Abs(py - hh) - (hh - radius);
                    float outside = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) +
                                               Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f)) +
                                    Mathf.Min(Mathf.Max(dx, dy), 0f) - radius;

                    float alpha;
                    if (borderOnly)
                    {
                        float outerEdge = Mathf.Clamp01(0.5f - outside);
                        float innerEdge = Mathf.Clamp01(0.5f + (outside + borderThickness));
                        alpha = Mathf.Min(outerEdge, innerEdge);
                    }
                    else
                    {
                        alpha = Mathf.Clamp01(0.5f - outside);
                    }

                    byte aByte = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * width + x] = new Color32(255, 255, 255, aByte);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        private static Texture2D BuildCircleTexture(int diameter)
        {
            var tex = new Texture2D(diameter, diameter, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color32[diameter * diameter];
            float center = diameter * 0.5f;
            float radius = center - 1.5f;

            for (int y = 0; y < diameter; y++)
            {
                float dy = (y + 0.5f) - center;
                for (int x = 0; x < diameter; x++)
                {
                    float dx = (x + 0.5f) - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(0.5f - (dist - radius));
                    pixels[y * diameter + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        private static Texture2D BuildRingTexture(int diameter, float innerRadiusRatio, float outerRadiusRatio)
        {
            var tex = new Texture2D(diameter, diameter, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color32[diameter * diameter];
            float center = diameter * 0.5f;
            float outerR = center * outerRadiusRatio;
            float innerR = center * innerRadiusRatio;

            for (int y = 0; y < diameter; y++)
            {
                float dy = (y + 0.5f) - center;
                for (int x = 0; x < diameter; x++)
                {
                    float dx = (x + 0.5f) - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float outerAlpha = Mathf.Clamp01(0.5f + (outerR - dist));
                    float innerAlpha = Mathf.Clamp01(0.5f + (dist - innerR));
                    float alpha = Mathf.Min(outerAlpha, innerAlpha);
                    pixels[y * diameter + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        private static Texture2D BuildSolidWhiteTexture()
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(new[]
            {
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255)
            });
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        public static Image CreateFrostedPanel(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            Color? frostTint = null,
            Color? borderColor = null,
            float cornerRadius = 16f,
            float blurRadius = 5.5f,
            bool raycastTarget = true,
            bool blockAvatarDrag = false)
        {
            if (theme != null && theme.FrostedGlassShader != null && theme.FrostedGlassShader.isSupported)
            {
                RectTransform rt = CreateRect(name, parent);
                var img = rt.gameObject.AddComponent<Image>();
                img.sprite = theme.WhitePixelSprite;
                img.type = Image.Type.Simple;
                img.color = Color.white;
                img.raycastTarget = raycastTarget;

                var mat = new Material(theme.FrostedGlassShader)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                mat.SetColor("_FrostTint", frostTint ?? FrostedGlassBg);
                mat.SetColor("_BorderColor", borderColor ?? FrostedGlassBorder);
                mat.SetFloat("_CornerRadius", cornerRadius);
                mat.SetFloat("_BlurRadius", blurRadius);
                mat.SetFloat("_BorderThickness", 1.15f);
                theme.RegisterOwnedAsset(mat);
                img.material = mat;

                var sync = rt.gameObject.AddComponent<FrostedGlassRectSync>();
                sync.TargetMaterial = mat;

                if (blockAvatarDrag)
                {
                    var guard = rt.gameObject.AddComponent<Selectable>();
                    guard.transition = Selectable.Transition.None;
                    guard.navigation = new Navigation { mode = Navigation.Mode.None };
                }

                return img;
            }

            return CreatePanel(
                name,
                parent,
                theme != null ? theme.RoundedPanelSprite : null,
                frostTint ?? PanelDeepBg,
                theme != null ? theme.RoundedBorderSprite : null,
                borderColor ?? BorderCyan,
                raycastTarget: raycastTarget,
                blockAvatarDrag: blockAvatarDrag);
        }

        // ---------------------------------------------------------------------
        // Shared SDF TextMeshProUGUI & uGUI Element Builders
        // ---------------------------------------------------------------------

        public static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, worldPositionStays: false);
            rt.localScale = Vector3.one;
            go.layer = parent != null ? parent.gameObject.layer : 5;
            return rt;
        }

        public static Image CreatePanel(
            string name,
            Transform parent,
            Sprite bgSprite,
            Color bgColor,
            Sprite borderSprite = null,
            Color? borderColor = null,
            bool raycastTarget = true,
            bool blockAvatarDrag = false)
        {
            RectTransform rt = CreateRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = bgSprite;
            img.type = Image.Type.Sliced;
            img.color = bgColor;
            img.raycastTarget = raycastTarget;

            if (blockAvatarDrag)
            {
                var guard = rt.gameObject.AddComponent<Selectable>();
                guard.transition = Selectable.Transition.None;
                guard.navigation = new Navigation { mode = Navigation.Mode.None };
            }

            if (borderSprite != null)
            {
                RectTransform borderRt = CreateRect("Border", rt);
                StretchFill(borderRt);
                var borderLe = borderRt.gameObject.AddComponent<LayoutElement>();
                borderLe.ignoreLayout = true;
                var borderImg = borderRt.gameObject.AddComponent<Image>();
                borderImg.sprite = borderSprite;
                borderImg.type = Image.Type.Sliced;
                borderImg.color = borderColor ?? BorderSubtle;
                borderImg.raycastTarget = false;
            }

            return img;
        }

        public static TextMeshProUGUI CreateText(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string content,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft,
            FontStyles fontStyle = FontStyles.Normal,
            bool wrap = false,
            bool supportRichText = false,
            bool tabularNumerals = false,
            Material materialPreset = null)
        {
            RectTransform rt = CreateRect(name, parent);
            var text = rt.gameObject.AddComponent<TextMeshProUGUI>();
            bool isBold = (fontStyle & FontStyles.Bold) != 0;
            TMP_FontAsset fontAsset = (isBold && theme?.BoldSdfFont != null)
                ? theme.BoldSdfFont
                : theme?.PrimarySdfFont;
            if (fontAsset != null)
            {
                text.font = fontAsset;
            }
            if (materialPreset != null && theme != null)
            {
                Material resolvedPreset = materialPreset;
                if (isBold)
                {
                    if (materialPreset == theme.SdfShadowPresetMaterial && theme.SdfBoldShadowPresetMaterial != null)
                    {
                        resolvedPreset = theme.SdfBoldShadowPresetMaterial;
                    }
                    else if (materialPreset == theme.SdfCinemaSubtitleMaterial && theme.SdfBoldCinemaSubtitleMaterial != null)
                    {
                        resolvedPreset = theme.SdfBoldCinemaSubtitleMaterial;
                    }
                }
                if (fontAsset != null && fontAsset.material != null)
                {
                    Texture mainTex = fontAsset.material.GetTexture(ShaderUtilities.ID_MainTex);
                    if (mainTex != null) resolvedPreset.SetTexture(ShaderUtilities.ID_MainTex, mainTex);
                    resolvedPreset.SetFloat(ShaderUtilities.ID_TextureWidth, fontAsset.material.GetFloat(ShaderUtilities.ID_TextureWidth));
                    resolvedPreset.SetFloat(ShaderUtilities.ID_TextureHeight, fontAsset.material.GetFloat(ShaderUtilities.ID_TextureHeight));
                }
                text.fontSharedMaterial = resolvedPreset;
            }
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.fontStyle = fontStyle;
            text.richText = supportRichText || tabularNumerals;
            text.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            if (tabularNumerals)
            {
                text.textPreprocessor = TabularNumeralPreprocessor.Shared;
            }
            text.text = content ?? string.Empty;
            return text;
        }

        public static void ApplyTabularNumerals(TextMeshProUGUI text)
        {
            if (text == null) return;
            text.richText = true;
            text.textPreprocessor = TabularNumeralPreprocessor.Shared;
            text.SetAllDirty();
        }

        public static void AttachSpringPanel(GameObject root)
        {
            if (root == null) return;
            if (root.GetComponent<UiSpringPanel>() == null)
            {
                root.AddComponent<UiSpringPanel>();
            }
        }

        public static void AttachTooltip(Button button, string tooltipText, DesktopUiView view)
        {
            if (button == null || view == null || string.IsNullOrWhiteSpace(tooltipText)) return;
            var trigger = button.GetComponent<UiTooltipTrigger>() ?? button.gameObject.AddComponent<UiTooltipTrigger>();
            trigger.TooltipText = tooltipText;
            trigger.OnHoverEnter = (txt, anchor) => view.ShowTooltip(txt, anchor);
            trigger.OnHoverExit = () => view.HideTooltip();
        }

        public static Button CreateButton(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            Color? bgColor,
            Color? textColor,
            float fontSize,
            float? preferredWidth,
            float? preferredHeight,
            bool pill,
            out TextMeshProUGUI labelText)
        {
            Sprite sprite = pill ? theme.PillSprite : theme.RoundedPanelSprite;
            Color normalCol = bgColor ?? ButtonBg;
            Image bg = CreatePanel(name, parent, sprite, normalCol, raycastTarget: true);

            var button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            bg.gameObject.AddComponent<UiTooltipTrigger>();

            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.16f, 1.16f, 1.16f, 1f);
            colors.pressedColor = new Color(0.84f, 0.88f, 0.94f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            labelText = CreateText(
                "Label",
                bg.transform,
                theme,
                label,
                fontSize,
                textColor ?? TextPrimary,
                TextAlignmentOptions.Center,
                FontStyles.Bold,
                wrap: false);
            StretchFill(labelText.rectTransform, 4f, 2f);

            if (preferredWidth.HasValue || preferredHeight.HasValue)
            {
                var le = bg.gameObject.AddComponent<LayoutElement>();
                if (preferredWidth.HasValue)
                {
                    le.preferredWidth = preferredWidth.Value;
                    le.minWidth = preferredWidth.Value;
                }
                if (preferredHeight.HasValue)
                {
                    le.preferredHeight = preferredHeight.Value;
                    le.minHeight = preferredHeight.Value;
                }
            }

            return button;
        }

        public static TMP_InputField CreateInputField(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string placeholderText,
            float fontSize = 12f,
            bool multiLine = false,
            float preferredHeight = 32f)
        {
            Image bg = CreatePanel(name, parent, theme.RoundedPanelSprite, InputBg, theme.RoundedBorderSprite, BorderSubtle, raycastTarget: true);
            var le = bg.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = preferredHeight;
            le.minHeight = preferredHeight;
            le.flexibleWidth = 1f;

            RectTransform textArea = CreateRect("Text Area", bg.transform);
            StretchFill(textArea, 8f, 4f);
            textArea.gameObject.AddComponent<RectMask2D>();

            TextAlignmentOptions align = multiLine ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;

            TextMeshProUGUI placeholder = CreateText(
                "Placeholder",
                textArea,
                theme,
                placeholderText,
                fontSize,
                TextMuted,
                align,
                FontStyles.Italic,
                wrap: multiLine);
            StretchFill(placeholder.rectTransform, 0f, 0f);

            TextMeshProUGUI textComp = CreateText(
                "Text",
                textArea,
                theme,
                string.Empty,
                fontSize,
                TextPrimary,
                align,
                FontStyles.Normal,
                wrap: multiLine,
                supportRichText: false);
            textComp.overflowMode = multiLine ? TextOverflowModes.Overflow : TextOverflowModes.Masking;
            StretchFill(textComp.rectTransform, 0f, 0f);

            var input = bg.gameObject.AddComponent<TMP_InputField>();
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            input.textViewport = textArea;
            input.textComponent = textComp;
            input.placeholder = placeholder;
            if (theme?.PrimarySdfFont != null)
            {
                input.fontAsset = theme.PrimarySdfFont;
            }
            input.pointSize = fontSize;
            input.lineType = multiLine ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
            input.caretColor = AccentCyan;
            input.customCaretColor = true;
            input.selectionColor = AccentCyanSoft;
            input.richText = false;
            return input;
        }

        public static Toggle CreateToggle(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            float fontSize = 12f,
            bool initialValue = false)
        {
            RectTransform row = CreateRect(name, parent);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 26f;
            le.minHeight = 26f;
            le.flexibleWidth = 1f;

            var rowBg = row.gameObject.AddComponent<Image>();
            rowBg.color = new Color(0f, 0f, 0f, 0.004f);
            rowBg.raycastTarget = true;

            var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.padding = new RectOffset(4, 4, 2, 2);
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            Image box = CreatePanel("CheckBox", row, theme.RoundedPanelSprite, InputBg, theme.RoundedBorderSprite, BorderCyan, raycastTarget: true);
            var boxLe = box.gameObject.AddComponent<LayoutElement>();
            boxLe.preferredWidth = 18f;
            boxLe.preferredHeight = 18f;
            boxLe.minWidth = 18f;
            boxLe.minHeight = 18f;

            Image checkmark = CreatePanel("Checkmark", box.transform, theme.RoundedPanelSprite, AccentCyan, raycastTarget: false);
            StretchFill(checkmark.rectTransform, 3f, 3f);

            TextMeshProUGUI labelText = CreateText("Label", row, theme, label, fontSize, TextPrimary, TextAlignmentOptions.MidlineLeft, wrap: false);
            var labelLe = labelText.gameObject.AddComponent<LayoutElement>();
            labelLe.flexibleWidth = 1f;

            var toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = box;
            toggle.graphic = checkmark;
            toggle.SetIsOnWithoutNotify(initialValue);
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            return toggle;
        }

        public static Slider CreateLabeledSlider(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            string label,
            float minValue,
            float maxValue,
            float initialValue,
            out TextMeshProUGUI valueText,
            Color? fillColor = null)
        {
            RectTransform container = CreateRect(name, parent);
            var containerLe = container.gameObject.AddComponent<LayoutElement>();
            containerLe.preferredHeight = 36f;
            containerLe.minHeight = 36f;
            containerLe.flexibleWidth = 1f;

            var vlg = container.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 2f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            RectTransform topRow = CreateRect("Header", container);
            var topLe = topRow.gameObject.AddComponent<LayoutElement>();
            topLe.preferredHeight = 16f;
            var hlg = topRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            TextMeshProUGUI title = CreateText("Title", topRow, theme, label, 11f, TextPrimary, TextAlignmentOptions.MidlineLeft);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            valueText = CreateText("Value", topRow, theme, initialValue.ToString("0.00"), 11f, AccentCyan, TextAlignmentOptions.MidlineRight, tabularNumerals: true);
            var valLe = valueText.gameObject.AddComponent<LayoutElement>();
            valLe.preferredWidth = 44f;

            RectTransform sliderRt = CreateRect("Slider", container);
            var sliderLe = sliderRt.gameObject.AddComponent<LayoutElement>();
            sliderLe.preferredHeight = 14f;
            sliderLe.minHeight = 14f;

            Image track = CreatePanel("Background", sliderRt, theme.PillSprite, InputBg, raycastTarget: true);
            track.rectTransform.anchorMin = new Vector2(0f, 0.28f);
            track.rectTransform.anchorMax = new Vector2(1f, 0.72f);
            track.rectTransform.offsetMin = Vector2.zero;
            track.rectTransform.offsetMax = Vector2.zero;

            RectTransform fillArea = CreateRect("Fill Area", sliderRt);
            fillArea.anchorMin = new Vector2(0f, 0.28f);
            fillArea.anchorMax = new Vector2(1f, 0.72f);
            fillArea.offsetMin = new Vector2(2f, 0f);
            fillArea.offsetMax = new Vector2(-2f, 0f);

            Image fill = CreatePanel("Fill", fillArea, theme.PillSprite, fillColor ?? AccentCyan, raycastTarget: false);
            StretchFill(fill.rectTransform);

            RectTransform handleArea = CreateRect("Handle Slide Area", sliderRt);
            handleArea.anchorMin = Vector2.zero;
            handleArea.anchorMax = Vector2.one;
            handleArea.offsetMin = new Vector2(7f, 0f);
            handleArea.offsetMax = new Vector2(-7f, 0f);

            Image handle = CreatePanel("Handle", handleArea, theme.CircleSprite, TextPrimary, raycastTarget: true);
            handle.type = Image.Type.Simple;
            handle.preserveAspect = true;
            handle.rectTransform.sizeDelta = new Vector2(14f, 0f);

            var slider = sliderRt.gameObject.AddComponent<Slider>();
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = minValue;
            slider.maxValue = maxValue;
            slider.value = Mathf.Clamp(initialValue, minValue, maxValue);
            slider.navigation = new Navigation { mode = Navigation.Mode.None };

            return slider;
        }

        public static ScrollRect CreateScrollView(
            string name,
            Transform parent,
            DesktopUiThemeResources theme,
            Color bgColor,
            out RectTransform contentRect)
        {
            Image rootImg = CreatePanel(name, parent, theme.RoundedPanelSprite, bgColor, raycastTarget: true);
            var scroll = rootImg.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;

            RectTransform viewport = CreateRect("Viewport", rootImg.transform);
            StretchFill(viewport, 4f, 4f);
            viewport.gameObject.AddComponent<RectMask2D>();

            contentRect = CreateRect("Content", viewport);
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(0f, 0f);

            var vlg = contentRect.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;

            var fitter = contentRect.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport;
            scroll.content = contentRect;
            return scroll;
        }

        public static RectTransform CreateRow(string name, Transform parent, float spacing = 6f, float? preferredHeight = null)
        {
            RectTransform row = CreateRect(name, parent);
            var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            if (preferredHeight.HasValue)
            {
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = preferredHeight.Value;
                le.minHeight = preferredHeight.Value;
            }

            return row;
        }

        public static RectTransform CreateColumn(string name, Transform parent, float spacing = 6f, RectOffset padding = null)
        {
            RectTransform col = CreateRect(name, parent);
            var vlg = col.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = padding ?? new RectOffset(0, 0, 0, 0);
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            return col;
        }

        public static void StretchFill(RectTransform rt, float padX = 0f, float padY = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }
    }
}
