using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Generates 4x-supersampled (256x256 -> 64x64) anti-aliased SDF vector UI icons
    /// so Studio HUD buttons, transport controls, and environment tiles stay razor sharp
    /// at high DPI without relying on block ASCII or missing Unicode glyphs.
    /// </summary>
    public static class UiVectorIconFactory
    {
        private const int TexSize = 64;
        private const int SuperSample = 4;
        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> KnownIconKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Play", "Pause", "Prev", "Next", "Heart", "Reset", "Home", "Timer",
            "Calendar", "Env", "Auto", "Camera", "ChatBubble", "Overlay", "HideHud",
            "Gear", "Wardrobe", "Dance", "Morning", "Noon", "Sunset", "Night",
            "Clear", "Rain", "Snow", "Sakura", "ShootingStar", "Fireworks"
        };

        public static bool HasIcon(string key)
        {
            return !string.IsNullOrEmpty(key) && KnownIconKeys.Contains(NormalizeKey(key));
        }

        public static Sprite GetIcon(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;

            string norm = NormalizeKey(key);
            if (Cache.TryGetValue(norm, out Sprite existing) && existing != null && existing.texture != null)
            {
                return existing;
            }

            Sprite created = BuildSprite(norm);
            if (created != null)
            {
                Cache[norm] = created;
            }
            return created;
        }

        public static Image AttachIconToButton(
            Button button,
            string iconKey,
            Color tint,
            float iconSize = 13f,
            bool iconOnly = false,
            float spacing = 5f,
            float padX = 7f)
        {
            if (button == null) return null;

            Sprite sprite = GetIcon(iconKey);
            if (sprite == null) return null;

            Transform existingIcon = button.transform.Find("Icon");
            if (existingIcon != null)
            {
                UnityEngine.Object.DestroyImmediate(existingIcon.gameObject);
            }

            GameObject iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.layer = button.gameObject.layer;
            iconGo.transform.SetParent(button.transform, false);
            iconGo.transform.SetAsFirstSibling();

            var iconImg = iconGo.GetComponent<Image>();
            iconImg.sprite = sprite;
            iconImg.color = tint;
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;

            Transform labelTransform = button.transform.Find("Label");
            TextMeshProUGUI labelText = labelTransform != null ? labelTransform.GetComponent<TextMeshProUGUI>() : null;

            if (iconOnly)
            {
                RectTransform irt = iconImg.rectTransform;
                irt.anchorMin = new Vector2(0.5f, 0.5f);
                irt.anchorMax = new Vector2(0.5f, 0.5f);
                irt.pivot = new Vector2(0.5f, 0.5f);
                irt.sizeDelta = new Vector2(iconSize, iconSize);
                irt.anchoredPosition = Vector2.zero;
                if (labelText != null)
                {
                    labelText.text = string.Empty;
                    labelText.enabled = false;
                    var lblLe = labelText.GetComponent<LayoutElement>() ?? labelText.gameObject.AddComponent<LayoutElement>();
                    lblLe.ignoreLayout = true;
                }
                return iconImg;
            }

            var hlg = button.GetComponent<HorizontalLayoutGroup>();
            if (hlg == null)
            {
                hlg = button.gameObject.AddComponent<HorizontalLayoutGroup>();
            }
            int pX = Mathf.RoundToInt(padX);
            hlg.padding = new RectOffset(pX, pX, 2, 2);
            hlg.spacing = spacing;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            var iconLe = iconGo.GetComponent<LayoutElement>() ?? iconGo.AddComponent<LayoutElement>();
            iconLe.minWidth = iconSize;
            iconLe.preferredWidth = iconSize;
            iconLe.minHeight = iconSize;
            iconLe.preferredHeight = iconSize;
            iconLe.flexibleWidth = 0f;

            if (labelText != null)
            {
                labelText.alignment = TextAlignmentOptions.Center;
                labelText.textWrappingMode = TextWrappingModes.NoWrap;
                labelText.overflowMode = TextOverflowModes.Overflow;
                labelText.enableAutoSizing = true;
                labelText.fontSizeMin = 9.5f;
                labelText.fontSizeMax = Mathf.Max(9.5f, labelText.fontSize);
                var lblLe = labelText.GetComponent<LayoutElement>() ?? labelText.gameObject.AddComponent<LayoutElement>();
                lblLe.flexibleWidth = 0f;
                lblLe.preferredHeight = iconSize + 6f;
            }

            return iconImg;
        }

        private static string NormalizeKey(string key)
        {
            return key.Trim() switch
            {
                "WorkPeriod_Morning" => "Morning",
                "WorkPeriod_Noon" => "Noon",
                "WorkPeriod_Sunset" => "Sunset",
                "WorkPeriod_Night" => "Night",
                "WorkPeriod_Auto" => "Auto",
                "Light Rain" => "Rain",
                "Snowflakes" => "Snow",
                "Cherry Blossoms" => "Sakura",
                "Shooting Stars" => "ShootingStar",
                _ => key.Trim()
            };
        }

        private static Sprite BuildSprite(string normKey)
        {
            var tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, mipChain: false, linear: false);
            tex.name = $"UiVectorIcon_{normKey}";
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[TexSize * TexSize];
            float invSub = 1f / (SuperSample * SuperSample);
            float aa = 1.6f / TexSize;

            for (int py = 0; py < TexSize; py++)
            {
                for (int px = 0; px < TexSize; px++)
                {
                    float alphaSum = 0f;
                    for (int sy = 0; sy < SuperSample; sy++)
                    {
                        float ny = ((py + (sy + 0.5f) / SuperSample) / TexSize) * 2f - 1f;
                        for (int sx = 0; sx < SuperSample; sx++)
                        {
                            float nx = ((px + (sx + 0.5f) / SuperSample) / TexSize) * 2f - 1f;
                            float d = EvalIconSdf(normKey, new Vector2(nx, ny));
                            float cov = Mathf.Clamp01(0.5f - d / aa);
                            alphaSum += cov;
                        }
                    }

                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alphaSum * invSub) * 255f);
                    pixels[py * TexSize + px] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            var sprite = Sprite.Create(tex, new Rect(0, 0, TexSize, TexSize), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = $"UiVectorSprite_{normKey}";
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static float EvalIconSdf(string key, Vector2 p)
        {
            switch (key)
            {
                case "Play":
                    return SdTriangle(p - new Vector2(0.06f, 0f), new Vector2(-0.42f, 0.52f), new Vector2(-0.42f, -0.52f), new Vector2(0.54f, 0f)) - 0.05f;

                case "Pause":
                    return Mathf.Min(
                        SdRoundBox(p - new Vector2(-0.26f, 0f), new Vector2(0.14f, 0.48f), 0.05f),
                        SdRoundBox(p - new Vector2(0.26f, 0f), new Vector2(0.14f, 0.48f), 0.05f));

                case "Prev":
                {
                    float bar = SdRoundBox(p - new Vector2(-0.42f, 0f), new Vector2(0.075f, 0.44f), 0.03f);
                    float tri = SdTriangle(p, new Vector2(0.42f, 0.44f), new Vector2(0.42f, -0.44f), new Vector2(-0.24f, 0f)) - 0.03f;
                    return Mathf.Min(bar, tri);
                }

                case "Next":
                {
                    float bar = SdRoundBox(p - new Vector2(0.42f, 0f), new Vector2(0.075f, 0.44f), 0.03f);
                    float tri = SdTriangle(p, new Vector2(-0.42f, 0.44f), new Vector2(-0.42f, -0.44f), new Vector2(0.24f, 0f)) - 0.03f;
                    return Mathf.Min(bar, tri);
                }

                case "Heart":
                    return SdHeart(new Vector2(p.x, p.y + 0.46f) * 0.72f);

                case "Reset":
                {
                    float r = 0.48f;
                    float arc = Mathf.Max(Mathf.Abs(p.magnitude - r) - 0.08f, -p.y + 0.14f * p.x < -0.26f && p.x > 0f && p.y < 0f ? 1f : -1f);
                    // Cleaner C-arc via angle test
                    float ang = Mathf.Atan2(p.y, p.x); // [-pi, pi]
                    bool inGap = ang > 0.35f && ang < 1.15f;
                    float ring = Mathf.Abs(p.magnitude - r) - 0.085f;
                    float dArc = inGap ? 0.5f : ring;
                    float arrow = SdTriangle(p, new Vector2(0.16f, 0.64f), new Vector2(0.52f, 0.46f), new Vector2(0.22f, 0.24f)) - 0.02f;
                    return Mathf.Min(dArc, arrow);
                }

                case "Home":
                {
                    float roof = SdTriangle(p, new Vector2(-0.66f, 0.06f), new Vector2(0.66f, 0.06f), new Vector2(0f, 0.64f)) - 0.03f;
                    float body = SdRoundBox(p - new Vector2(0f, -0.24f), new Vector2(0.42f, 0.34f), 0.04f);
                    float door = SdRoundBox(p - new Vector2(0f, -0.38f), new Vector2(0.14f, 0.22f), 0.03f);
                    return Mathf.Max(Mathf.Min(roof, body), -door);
                }

                case "Timer":
                {
                    float body = Mathf.Abs(Vector2.Distance(p, new Vector2(0f, -0.06f)) - 0.48f) - 0.075f;
                    float cap = SdRoundBox(p - new Vector2(0f, 0.54f), new Vector2(0.18f, 0.07f), 0.03f);
                    float h1 = SdSegment(p, new Vector2(0f, -0.06f), new Vector2(0f, 0.22f)) - 0.055f;
                    float h2 = SdSegment(p, new Vector2(0f, -0.06f), new Vector2(0.22f, -0.14f)) - 0.055f;
                    return Mathf.Min(Mathf.Min(body, cap), Mathf.Min(h1, h2));
                }

                case "Calendar":
                {
                    float frame = Mathf.Abs(SdRoundBox(p - new Vector2(0f, -0.06f), new Vector2(0.52f, 0.46f), 0.10f)) - 0.055f;
                    float topBar = SdRoundBox(p - new Vector2(0f, 0.20f), new Vector2(0.48f, 0.05f), 0.02f);
                    float tabL = SdRoundBox(p - new Vector2(-0.24f, 0.48f), new Vector2(0.06f, 0.12f), 0.03f);
                    float tabR = SdRoundBox(p - new Vector2(0.24f, 0.48f), new Vector2(0.06f, 0.12f), 0.03f);
                    float d1 = Vector2.Distance(p, new Vector2(-0.22f, -0.04f)) - 0.065f;
                    float d2 = Vector2.Distance(p, new Vector2(0.0f, -0.04f)) - 0.065f;
                    float d3 = Vector2.Distance(p, new Vector2(0.22f, -0.04f)) - 0.065f;
                    float d4 = Vector2.Distance(p, new Vector2(-0.22f, -0.28f)) - 0.065f;
                    float d5 = Vector2.Distance(p, new Vector2(0.0f, -0.28f)) - 0.065f;
                    return Mathf.Min(Mathf.Min(Mathf.Min(frame, topBar), Mathf.Min(tabL, tabR)), Mathf.Min(Mathf.Min(d1, d2), Mathf.Min(d3, Mathf.Min(d4, d5))));
                }

                case "Env":
                case "Auto":
                {
                    float s1 = SdFourPointStar(p - new Vector2(-0.10f, -0.04f), 0.56f, 0.16f);
                    float s2 = SdFourPointStar(p - new Vector2(0.42f, 0.38f), 0.24f, 0.07f);
                    float s3 = SdFourPointStar(p - new Vector2(0.38f, -0.40f), 0.18f, 0.05f);
                    return Mathf.Min(s1, Mathf.Min(s2, s3));
                }

                case "Camera":
                {
                    float body = SdRoundBox(p - new Vector2(0f, -0.06f), new Vector2(0.56f, 0.36f), 0.11f);
                    float bump = SdRoundBox(p - new Vector2(0f, 0.36f), new Vector2(0.24f, 0.12f), 0.05f);
                    float outer = Mathf.Min(body, bump);
                    float lensRing = Mathf.Abs(Vector2.Distance(p, new Vector2(0f, -0.06f)) - 0.20f) - 0.055f;
                    float cutout = Vector2.Distance(p, new Vector2(0f, -0.06f)) - 0.26f;
                    return Mathf.Min(Mathf.Max(outer, -cutout), lensRing);
                }

                case "ChatBubble":
                {
                    float bubble = SdRoundBox(p - new Vector2(0f, 0.08f), new Vector2(0.56f, 0.40f), 0.16f);
                    float tail = SdTriangle(p, new Vector2(-0.34f, -0.26f), new Vector2(-0.08f, -0.26f), new Vector2(-0.44f, -0.58f)) - 0.03f;
                    float dotL = Vector2.Distance(p, new Vector2(-0.22f, 0.08f)) - 0.065f;
                    float dotM = Vector2.Distance(p, new Vector2(0f, 0.08f)) - 0.065f;
                    float dotR = Vector2.Distance(p, new Vector2(0.22f, 0.08f)) - 0.065f;
                    float dots = Mathf.Min(dotL, Mathf.Min(dotM, dotR));
                    return Mathf.Max(Mathf.Min(bubble, tail), -dots);
                }

                case "Overlay":
                {
                    float outer = Mathf.Abs(SdRoundBox(p, new Vector2(0.54f, 0.44f), 0.10f)) - 0.06f;
                    float titleBar = SdRoundBox(p - new Vector2(0f, 0.20f), new Vector2(0.50f, 0.05f), 0.02f);
                    float pip = SdRoundBox(p - new Vector2(0.20f, -0.10f), new Vector2(0.20f, 0.15f), 0.04f);
                    return Mathf.Min(outer, Mathf.Min(titleBar, pip));
                }

                case "HideHud":
                {
                    // Smooth almond eye + pupil ring
                    float yScale = 1.6f;
                    Vector2 q = new Vector2(p.x, p.y * yScale);
                    float r = 0.72f;
                    float eyeOuter = Mathf.Abs(Mathf.Max(
                        Vector2.Distance(q, new Vector2(0f, -0.30f)) - r,
                        Vector2.Distance(q, new Vector2(0f, 0.30f)) - r)) - 0.06f;
                    float pupil = Mathf.Abs(p.magnitude - 0.22f) - 0.065f;
                    float slash = SdSegment(p, new Vector2(-0.56f, -0.46f), new Vector2(0.56f, 0.46f)) - 0.055f;
                    return Mathf.Min(Mathf.Min(eyeOuter, pupil), slash);
                }

                case "Gear":
                {
                    float d = p.magnitude - 0.42f;
                    for (int i = 0; i < 8; i++)
                    {
                        float ang = i * Mathf.PI * 0.25f;
                        Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        Vector2 rp = new Vector2(Vector2.Dot(p, dir), p.x * (-dir.y) + p.y * dir.x);
                        float tooth = SdRoundBox(rp - new Vector2(0.46f, 0f), new Vector2(0.14f, 0.095f), 0.03f);
                        d = Mathf.Min(d, tooth);
                    }
                    float hole = p.magnitude - 0.20f;
                    return Mathf.Max(d, -hole);
                }

                case "Wardrobe":
                {
                    // Stylized hanger hook + dress bodice & flared skirt silhouette
                    float hook = Mathf.Abs(Vector2.Distance(p, new Vector2(0f, 0.44f)) - 0.12f) - 0.045f;
                    hook = Mathf.Max(hook, -p.y + 0.36f);
                    float shoulders = SdSegment(p, new Vector2(-0.46f, 0.16f), new Vector2(0f, 0.30f)) - 0.05f;
                    shoulders = Mathf.Min(shoulders, SdSegment(p, new Vector2(0.46f, 0.16f), new Vector2(0f, 0.30f)) - 0.05f);
                    float bodice = SdRoundBox(p - new Vector2(0f, -0.02f), new Vector2(0.22f, 0.16f), 0.04f);
                    float skirt = SdTriangle(p, new Vector2(-0.22f, -0.14f), new Vector2(0.22f, -0.14f), new Vector2(0f, -0.58f));
                    // Flared A-line skirt trapezoid
                    float k1 = Mathf.Max(p.y - (-0.12f), -0.56f - p.y);
                    float halfW = Mathf.Lerp(0.46f, 0.20f, Mathf.Clamp01((p.y + 0.56f) / 0.44f));
                    float skirtTrap = Mathf.Max(Mathf.Abs(p.x) - halfW, k1) - 0.03f;
                    return Mathf.Min(Mathf.Min(hook, shoulders), Mathf.Min(bodice, Mathf.Min(skirt, skirtTrap)));
                }

                case "Morning":
                {
                    float sun = Mathf.Max(Vector2.Distance(p, new Vector2(0f, -0.18f)) - 0.34f, -p.y - 0.18f);
                    float horizon = SdRoundBox(p - new Vector2(0f, -0.26f), new Vector2(0.66f, 0.055f), 0.025f);
                    float rays = 1f;
                    for (int i = -1; i <= 1; i++)
                    {
                        float ang = Mathf.PI * 0.5f + i * 0.65f;
                        Vector2 a = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 0.46f + new Vector2(0f, -0.18f);
                        Vector2 b = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 0.64f + new Vector2(0f, -0.18f);
                        rays = Mathf.Min(rays, SdSegment(p, a, b) - 0.05f);
                    }
                    return Mathf.Min(Mathf.Min(sun, horizon), rays);
                }

                case "Noon":
                {
                    float sun = p.magnitude - 0.30f;
                    float rays = 1f;
                    for (int i = 0; i < 8; i++)
                    {
                        float ang = i * Mathf.PI * 0.25f;
                        Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        rays = Mathf.Min(rays, SdSegment(p, dir * 0.44f, dir * 0.64f) - 0.055f);
                    }
                    return Mathf.Min(sun, rays);
                }

                case "Sunset":
                {
                    float sun = Mathf.Max(Vector2.Distance(p, new Vector2(0f, -0.05f)) - 0.38f, -p.y - 0.05f);
                    float line1 = SdRoundBox(p - new Vector2(0f, -0.16f), new Vector2(0.68f, 0.055f), 0.025f);
                    float line2 = SdRoundBox(p - new Vector2(0f, -0.40f), new Vector2(0.48f, 0.05f), 0.025f);
                    return Mathf.Min(sun, Mathf.Min(line1, line2));
                }

                case "Night":
                {
                    float moonOuter = Vector2.Distance(p, new Vector2(-0.06f, 0f)) - 0.52f;
                    float moonCut = Vector2.Distance(p, new Vector2(0.24f, 0.16f)) - 0.42f;
                    float crescent = Mathf.Max(moonOuter, -moonCut);
                    float star = SdFourPointStar(p - new Vector2(0.42f, 0.36f), 0.22f, 0.06f);
                    return Mathf.Min(crescent, star);
                }

                case "Clear":
                {
                    float s1 = SdFourPointStar(p, 0.58f, 0.16f);
                    float ring = Mathf.Abs(p.magnitude - 0.44f) - 0.045f;
                    return Mathf.Min(s1, ring);
                }

                case "Rain":
                {
                    float cloud = Mathf.Min(
                        Mathf.Min(Vector2.Distance(p, new Vector2(-0.24f, 0.16f)) - 0.24f, Vector2.Distance(p, new Vector2(0.24f, 0.14f)) - 0.22f),
                        Mathf.Min(Vector2.Distance(p, new Vector2(0f, 0.28f)) - 0.28f, SdRoundBox(p - new Vector2(0f, 0.06f), new Vector2(0.32f, 0.14f), 0.08f)));
                    float d1 = SdSegment(p, new Vector2(-0.26f, -0.22f), new Vector2(-0.36f, -0.52f)) - 0.05f;
                    float d2 = SdSegment(p, new Vector2(0.02f, -0.22f), new Vector2(-0.08f, -0.52f)) - 0.05f;
                    float d3 = SdSegment(p, new Vector2(0.30f, -0.22f), new Vector2(0.20f, -0.52f)) - 0.05f;
                    return Mathf.Min(cloud, Mathf.Min(d1, Mathf.Min(d2, d3)));
                }

                case "Snow":
                {
                    float d = p.magnitude - 0.14f;
                    for (int i = 0; i < 3; i++)
                    {
                        float ang = i * Mathf.PI / 3f;
                        Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        Vector2 perp = new Vector2(-dir.y, dir.x);
                        d = Mathf.Min(d, SdSegment(p, -dir * 0.62f, dir * 0.62f) - 0.072f);
                        d = Mathf.Min(d, SdSegment(p, dir * 0.34f, dir * 0.50f + perp * 0.16f) - 0.062f);
                        d = Mathf.Min(d, SdSegment(p, dir * 0.34f, dir * 0.50f - perp * 0.16f) - 0.062f);
                        d = Mathf.Min(d, SdSegment(p, -dir * 0.34f, -dir * 0.50f + perp * 0.16f) - 0.062f);
                        d = Mathf.Min(d, SdSegment(p, -dir * 0.34f, -dir * 0.50f - perp * 0.16f) - 0.062f);
                    }
                    return d;
                }

                case "Sakura":
                {
                    float petals = 1f;
                    for (int i = 0; i < 5; i++)
                    {
                        float ang = Mathf.PI * 0.5f + i * (2f * Mathf.PI / 5f);
                        Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        Vector2 perp = new Vector2(-dir.y, dir.x);
                        float mainLobe = Vector2.Distance(p, dir * 0.30f) - 0.25f;
                        float notch = Vector2.Distance(p, dir * 0.60f) - 0.10f;
                        float petal = Mathf.Max(mainLobe, -notch);
                        float stem = SdSegment(p, Vector2.zero, dir * 0.24f) - 0.11f;
                        petals = Mathf.Min(petals, Mathf.Min(petal, stem));
                    }
                    float centerCut = p.magnitude - 0.10f;
                    return Mathf.Max(petals, -centerCut);
                }

                case "ShootingStar":
                {
                    float star = SdFourPointStar(p - new Vector2(0.28f, 0.28f), 0.38f, 0.11f);
                    float tail1 = SdSegment(p, new Vector2(0.08f, 0.08f), new Vector2(-0.56f, -0.44f)) - 0.045f;
                    float tail2 = SdSegment(p, new Vector2(0.22f, 0.02f), new Vector2(-0.34f, -0.52f)) - 0.035f;
                    float tail3 = SdSegment(p, new Vector2(0.02f, 0.24f), new Vector2(-0.48f, -0.18f)) - 0.035f;
                    return Mathf.Min(Mathf.Min(star, tail1), Mathf.Min(tail2, tail3));
                }

                case "Fireworks":
                {
                    float center = p.magnitude - 0.11f;
                    float d = center;
                    for (int i = 0; i < 8; i++)
                    {
                        float ang = i * Mathf.PI * 0.25f;
                        Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        float ray = SdSegment(p, dir * 0.22f, dir * 0.52f) - 0.045f;
                        float tip = Vector2.Distance(p, dir * 0.62f) - 0.07f;
                        d = Mathf.Min(d, Mathf.Min(ray, tip));
                    }
                    return d;
                }

                case "Dance":
                {
                    // Eighth note pair + idol sparkle
                    float noteL = Vector2.Distance(p, new Vector2(-0.28f, -0.34f)) - 0.16f;
                    float noteR = Vector2.Distance(p, new Vector2(0.24f, -0.22f)) - 0.16f;
                    float stemL = SdSegment(p, new Vector2(-0.16f, -0.32f), new Vector2(-0.16f, 0.38f)) - 0.055f;
                    float stemR = SdSegment(p, new Vector2(0.36f, -0.20f), new Vector2(0.36f, 0.50f)) - 0.055f;
                    float beam = SdSegment(p, new Vector2(-0.16f, 0.38f), new Vector2(0.36f, 0.50f)) - 0.07f;
                    float star = SdFourPointStar(p - new Vector2(-0.46f, 0.34f), 0.18f, 0.05f);
                    return Mathf.Min(Mathf.Min(noteL, noteR), Mathf.Min(Mathf.Min(stemL, stemR), Mathf.Min(beam, star)));
                }

                default:
                    return p.magnitude - 0.40f;
            }
        }

        private static float SdRoundBox(Vector2 p, Vector2 b, float r)
        {
            Vector2 q = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y)) - b + new Vector2(r, r);
            return Mathf.Min(Mathf.Max(q.x, q.y), 0f) + Vector2.Max(q, Vector2.zero).magnitude - r;
        }

        private static float SdSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(1e-6f, Vector2.Dot(ba, ba)));
            return (pa - ba * h).magnitude;
        }

        private static float SdTriangle(Vector2 p, Vector2 p0, Vector2 p1, Vector2 p2)
        {
            Vector2 e0 = p1 - p0, e1 = p2 - p1, e2 = p0 - p2;
            Vector2 v0 = p - p0, v1 = p - p1, v2 = p - p2;
            Vector2 pq0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Vector2.Dot(e0, e0));
            Vector2 pq1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Vector2.Dot(e1, e1));
            Vector2 pq2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Vector2.Dot(e2, e2));
            float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
            Vector2 d = Vector2.Min(
                Vector2.Min(
                    new Vector2(Vector2.Dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
                    new Vector2(Vector2.Dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
                new Vector2(Vector2.Dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));
            return -Mathf.Sqrt(d.x) * Mathf.Sign(d.y);
        }

        private static float SdFourPointStar(Vector2 p, float r, float w)
        {
            float d1 = SdTriangle(p, new Vector2(0f, r), new Vector2(-w, 0f), new Vector2(w, 0f));
            float d2 = SdTriangle(p, new Vector2(0f, -r), new Vector2(w, 0f), new Vector2(-w, 0f));
            float d3 = SdTriangle(p, new Vector2(r, 0f), new Vector2(0f, w), new Vector2(0f, -w));
            float d4 = SdTriangle(p, new Vector2(-r, 0f), new Vector2(0f, -w), new Vector2(0f, w));
            return Mathf.Min(Mathf.Min(d1, d2), Mathf.Min(d3, d4));
        }

        private static float SdHeart(Vector2 p)
        {
            p.x = Mathf.Abs(p.x);
            if (p.y + p.x > 1f)
            {
                return (p - new Vector2(0.25f, 0.75f)).magnitude - Mathf.Sqrt(2f) / 4f;
            }
            return Mathf.Sqrt(Mathf.Min(
                Vector2.SqrMagnitude(p - new Vector2(0f, 1f)),
                Vector2.SqrMagnitude(p - 0.5f * Mathf.Max(p.x + p.y, 0f) * Vector2.one)))
                * Mathf.Sign(p.x - p.y);
        }
    }
}
