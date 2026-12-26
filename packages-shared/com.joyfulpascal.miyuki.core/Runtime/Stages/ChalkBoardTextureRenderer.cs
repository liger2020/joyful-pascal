using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Active emphasis column/region on the 3D Holo-Chalk Board.
    /// </summary>
    public enum HoloChalkHighlightSide
    {
        None = 0,
        Pro = 1,
        Con = 2,
        Synthesis = 3
    }

    /// <summary>
    /// Immutable-style render snapshot pushed into <see cref="ChalkBoardTextureRenderer"/>
    /// and <see cref="MiyukiHoloChalkBoardController"/>.
    /// </summary>
    public sealed class HoloChalkBoardRenderData
    {
        public string Topic = string.Empty;
        public string ProSpeakerName = "Miyuki";
        public string ConSpeakerName = "Hana";
        public string[] ProBullets = Array.Empty<string>();
        public string[] ConBullets = Array.Empty<string>();
        public string ActiveCitation = string.Empty;
        public string SynthesisLine = string.Empty;
        public HoloChalkHighlightSide HighlightSide = HoloChalkHighlightSide.None;
        public int HighlightBulletIndex = -1;
        public string StatusBadge = string.Empty;
        public Color ProAccentColor = new Color(0.36f, 0.85f, 0.96f, 1f);
        public Color ConAccentColor = new Color(0.22f, 0.82f, 0.62f, 1f);
        public bool IsDuoLayout;

        public HoloChalkBoardRenderData Clone()
        {
            return new HoloChalkBoardRenderData
            {
                Topic = Topic ?? string.Empty,
                ProSpeakerName = ProSpeakerName ?? "Miyuki",
                ConSpeakerName = ConSpeakerName ?? "Partner",
                ProBullets = ProBullets != null ? (string[])ProBullets.Clone() : Array.Empty<string>(),
                ConBullets = ConBullets != null ? (string[])ConBullets.Clone() : Array.Empty<string>(),
                ActiveCitation = ActiveCitation ?? string.Empty,
                SynthesisLine = SynthesisLine ?? string.Empty,
                HighlightSide = HighlightSide,
                HighlightBulletIndex = HighlightBulletIndex,
                StatusBadge = StatusBadge ?? string.Empty,
                ProAccentColor = ProAccentColor,
                ConAccentColor = ConAccentColor,
                IsDuoLayout = IsDuoLayout
            };
        }
    }

    /// <summary>
    /// Zero-dependency pure-UnityEngine RGBA32 texture rasterizer for the 3D Socratic Holo-Chalk Board.
    /// Compiles identically in Desktop and Studio (no TMPro or UnityEngine.UI dependency) and keeps all
    /// chalk colors strictly below URP Studio bloom threshold (1.06) so text stays crisp at 1280x720+.
    /// </summary>
    public sealed class ChalkBoardTextureRenderer : IDisposable
    {
        public const int DefaultWidth = 1024;
        public const int DefaultHeight = 640;

        private const int FontCols = 5;
        private const int FontRows = 7;

        private readonly int _width;
        private readonly int _height;
        private Color32[] _pixels;
        private Texture2D _texture;
        private bool _disposed;

        // Pre-computed normalized [0..1] UV centers (u=0 left, v=1 top) of the latest rendered bullet cards.
        private readonly Vector2[] _proBulletUvs = new Vector2[3];
        private readonly Vector2[] _conBulletUvs = new Vector2[3];
        private Vector2 _synthesisUv = new Vector2(0.50f, 0.14f);

        private static readonly Color32 BgTop = new Color32(15, 25, 38, 255);
        private static readonly Color32 BgBottom = new Color32(11, 19, 30, 255);
        private static readonly Color32 CardBg = new Color32(20, 34, 52, 255);
        private static readonly Color32 CardHighlightTint = new Color32(34, 58, 82, 255);
        private static readonly Color32 GridColor = new Color32(42, 74, 102, 48);
        private static readonly Color32 ChalkWhite = new Color32(226, 236, 242, 255);
        private static readonly Color32 ChalkMuted = new Color32(156, 178, 198, 255);
        private static readonly Color32 ChalkGold = new Color32(236, 200, 96, 255);
        private static readonly Color32 ChalkDivider = new Color32(82, 134, 172, 185);
        private static readonly Color32 TextShadow = new Color32(6, 10, 16, 205);

        public int Width => _width;
        public int Height => _height;
        public Texture2D Texture => _texture;
        public bool IsDisposed => _disposed;

        public ChalkBoardTextureRenderer(int width = DefaultWidth, int height = DefaultHeight)
        {
            _width = Mathf.Clamp(width, 256, 2048);
            _height = Mathf.Clamp(height, 160, 1280);
            _pixels = new Color32[_width * _height];
            _texture = new Texture2D(_width, _height, TextureFormat.RGBA32, mipChain: false)
            {
                name = "HoloChalkBoardTexture",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4,
                hideFlags = HideFlags.HideAndDontSave
            };
            ResetDefaultBulletUvs();
        }

        /// <summary>
        /// Renders the complete 2-column PRO/CON chalk layout, active highlight card, and citation footer
        /// into the reusable RGBA32 Texture2D.
        /// </summary>
        public Texture2D Render(HoloChalkBoardRenderData data)
        {
            if (_disposed || _texture == null || _pixels == null)
            {
                return null;
            }

            HoloChalkBoardRenderData safe = data ?? new HoloChalkBoardRenderData();
            ResetDefaultBulletUvs();

            Color32 proCol = ClampBloomSafe(safe.ProAccentColor, new Color32(92, 214, 242, 255));
            Color32 conCol = ClampBloomSafe(safe.ConAccentColor, new Color32(64, 212, 162, 255));
            Color32 borderAccent = safe.HighlightSide == HoloChalkHighlightSide.Con ? conCol : proCol;

            FillSlateBackground();
            DrawSubtleGrid();
            DrawHologramFrame(borderAccent);

            // Header bar (top-down y coordinates in pixels; y=0 is top edge).
            int padX = Math.Max(22, _width / 36);
            int headerH = Math.Max(68, _height / 8);
            FillRect(padX, 18, _width - padX * 2, headerH, new Color32(18, 32, 48, 245));
            DrawRectOutline(padX, 18, _width - padX * 2, headerH, ScaleAlpha(borderAccent, 180), 2);

            int titleScale = _width >= 900 ? 3 : 2;
            int badgeScale = _width >= 900 ? 2 : 1;
            int bodyScale = _width >= 900 ? 2 : 1;

            int headerW = _width - padX * 2;
            string badgeText = SanitizeChalkText(string.IsNullOrWhiteSpace(safe.StatusBadge) ? "SOCRATIC CHALKBOARD" : safe.StatusBadge, 24).ToUpperInvariant();
            int badgeW = MeasureTextWidth(badgeText, badgeScale) + 24;
            int badgeH = FontRows * badgeScale + 12;
            int badgeX = _width - padX - badgeW - 14;
            int badgeY = 18 + (headerH - badgeH) / 2;
            FillRect(badgeX, badgeY, badgeW, badgeH, new Color32(28, 52, 74, 255));
            DrawRectOutline(badgeX, badgeY, badgeW, badgeH, borderAccent, 2);
            DrawText(badgeX + 12, badgeY + 6, badgeText, badgeScale, borderAccent, badgeX + badgeW - 6);

            int titleX = padX + 18;
            int titleMaxRight = Math.Max(titleX + 80, badgeX - 16);
            int titleCharStep = (FontCols + 1) * titleScale;
            int maxTitleChars = Math.Max(12, (titleMaxRight - titleX) / Math.Max(1, titleCharStep));
            string topicText = SanitizeChalkText(string.IsNullOrWhiteSpace(safe.Topic) ? "SOCRATIC DEBATE" : safe.Topic, maxTitleChars);
            int titleY = 18 + (headerH - FontRows * titleScale) / 2;
            DrawText(titleX, titleY, topicText.ToUpperInvariant(), titleScale, ChalkWhite, titleMaxRight);

            // Two-column PRO / CON geometry.
            int contentTop = 18 + headerH + 18;
            int footerH = Math.Max(82, _height / 7);
            int contentBottom = _height - footerH - 20;
            int contentH = Math.Max(120, contentBottom - contentTop);
            int colGap = 24;
            int colW = (_width - padX * 2 - colGap) / 2;
            int leftColX = padX;
            int rightColX = padX + colW + colGap;

            // Vertical luminous chalk divider between columns.
            int divX = padX + colW + colGap / 2;
            FillRect(divX - 1, contentTop + 8, 2, contentH - 16, ChalkDivider);

            DrawColumn(
                leftColX, contentTop, colW, contentH,
                $"PRO | {SanitizeChalkText(safe.ProSpeakerName, 18).ToUpperInvariant()}",
                safe.ProBullets,
                proCol,
                safe.HighlightSide == HoloChalkHighlightSide.Pro,
                safe.HighlightBulletIndex,
                bodyScale,
                _proBulletUvs);

            DrawColumn(
                rightColX, contentTop, colW, contentH,
                $"CON | {SanitizeChalkText(safe.ConSpeakerName, 18).ToUpperInvariant()}",
                safe.ConBullets,
                conCol,
                safe.HighlightSide == HoloChalkHighlightSide.Con,
                safe.HighlightBulletIndex,
                bodyScale,
                _conBulletUvs);

            // Footer: citation pill + optional synthesis takeaway.
            int footerY = _height - footerH - 14;
            bool highlightSynth = safe.HighlightSide == HoloChalkHighlightSide.Synthesis;
            FillRect(padX, footerY, headerW, footerH, highlightSynth ? CardHighlightTint : new Color32(17, 29, 44, 245));
            DrawRectOutline(padX, footerY, headerW, footerH, highlightSynth ? ChalkGold : ScaleAlpha(ChalkGold, 165), highlightSynth ? 3 : 2);

            int footerTextX = padX + 16;
            int footerMaxRight = padX + headerW - 14;
            int bodyCharStep = (FontCols + 1) * bodyScale;
            int footerMaxChars = Math.Max(20, (footerMaxRight - footerTextX) / Math.Max(1, bodyCharStep));

            string citeLabel = string.IsNullOrWhiteSpace(safe.ActiveCitation)
                ? "EVIDENCE: [STUDY VAULT]"
                : SanitizeChalkText($"EVIDENCE: {safe.ActiveCitation}", footerMaxChars);
            DrawText(footerTextX, footerY + 12, citeLabel.ToUpperInvariant(), bodyScale, ChalkGold, footerMaxRight);

            string synthText = string.IsNullOrWhiteSpace(safe.SynthesisLine)
                ? SanitizeChalkText("ASK PROOF, CHALLENGE CLAIM, OR VOTE WINNER TO EXPORT FSRS.", footerMaxChars)
                : SanitizeChalkText($"SYNTHESIS: {safe.SynthesisLine}", footerMaxChars);
            DrawText(footerTextX, footerY + 14 + FontRows * bodyScale + 12, synthText, bodyScale, ChalkWhite, footerMaxRight);

            _synthesisUv = new Vector2(0.50f, 1f - ((footerY + footerH * 0.5f) / _height));

            _texture.SetPixels32(_pixels);
            _texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return _texture;
        }

        /// <summary>
        /// Returns normalized [0..1] UV coordinates (u=0 left, v=1 top) of the requested highlight region
        /// so 3D controllers can point Miyuki's index finger accurately at the active chalk bullet.
        /// </summary>
        public Vector2 ComputeHighlightNormalizedUV(HoloChalkHighlightSide side, int bulletIndex = -1)
        {
            int idx = Mathf.Clamp(bulletIndex < 0 ? 0 : bulletIndex, 0, 2);
            return side switch
            {
                HoloChalkHighlightSide.Pro => _proBulletUvs[idx],
                HoloChalkHighlightSide.Con => _conBulletUvs[idx],
                HoloChalkHighlightSide.Synthesis => _synthesisUv,
                _ => new Vector2(0.50f, 0.55f)
            };
        }

        public static string SanitizeChalkText(string raw, int maxChars)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string cleaned = raw
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Replace('\t', ' ')
                .Replace('\u2014', '-')
                .Replace('\u2013', '-')
                .Replace('\u2018', '\'')
                .Replace('\u2019', '\'')
                .Replace('\u201C', '"')
                .Replace('\u201D', '"')
                .Replace("\u2026", "...")
                .Trim();
            while (cleaned.Contains("  "))
            {
                cleaned = cleaned.Replace("  ", " ");
            }
            if (maxChars > 3 && cleaned.Length > maxChars)
            {
                cleaned = cleaned.Substring(0, maxChars - 3).TrimEnd() + "...";
            }
            return cleaned;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_texture != null)
            {
                StageBuilderUtilities.DestroyObjectSafe(_texture);
                _texture = null;
            }
            _pixels = null;
        }

        private void ResetDefaultBulletUvs()
        {
            for (int i = 0; i < 3; i++)
            {
                float v = 0.68f - i * 0.18f;
                _proBulletUvs[i] = new Vector2(0.26f, v);
                _conBulletUvs[i] = new Vector2(0.74f, v);
            }
            _synthesisUv = new Vector2(0.50f, 0.13f);
        }

        private void DrawColumn(
            int colX,
            int colY,
            int colW,
            int colH,
            string headerLabel,
            string[] bullets,
            Color32 accent,
            bool isColumnHighlighted,
            int highlightBulletIndex,
            int bodyScale,
            Vector2[] outBulletUvs)
        {
            int colHeaderH = FontRows * bodyScale + 18;
            FillRect(colX, colY, colW, colHeaderH, isColumnHighlighted ? BlendColor(CardBg, accent, 0.24f) : new Color32(18, 30, 44, 240));
            DrawRectOutline(colX, colY, colW, colHeaderH, isColumnHighlighted ? accent : ScaleAlpha(accent, 150), isColumnHighlighted ? 3 : 2);
            FillRect(colX + 6, colY + 6, 8, colHeaderH - 12, accent);
            int colMaxRight = colX + colW - 8;
            DrawText(colX + 22, colY + 9, headerLabel, bodyScale, accent, colMaxRight);

            int cardsTop = colY + colHeaderH + 12;
            int availableH = Math.Max(80, colH - colHeaderH - 12);
            const int maxCards = 3;
            int cardGap = 10;
            int cardH = (availableH - cardGap * (maxCards - 1)) / maxCards;

            int activeIdx = highlightBulletIndex >= 0
                ? Mathf.Clamp(highlightBulletIndex, 0, maxCards - 1)
                : Math.Max(0, Math.Min(maxCards - 1, (bullets != null ? bullets.Length : 1) - 1));

            for (int i = 0; i < maxCards; i++)
            {
                int cy = cardsTop + i * (cardH + cardGap);
                outBulletUvs[i] = new Vector2(
                    (colX + colW * 0.5f) / _width,
                    1f - ((cy + cardH * 0.5f) / _height));

                string text = (bullets != null && i < bullets.Length) ? SanitizeChalkText(bullets[i], 120) : string.Empty;
                bool hasText = !string.IsNullOrWhiteSpace(text);
                bool highlightThis = isColumnHighlighted && i == activeIdx;

                Color32 fill = highlightThis
                    ? BlendColor(CardHighlightTint, accent, 0.20f)
                    : (hasText ? CardBg : new Color32(15, 25, 38, 180));
                Color32 stroke = highlightThis
                    ? accent
                    : (hasText ? ScaleAlpha(accent, 110) : new Color32(45, 66, 90, 95));

                FillRect(colX, cy, colW, cardH, fill);
                DrawRectOutline(colX, cy, colW, cardH, stroke, highlightThis ? 3 : 1);

                // Bullet pip indicator.
                FillRect(colX + 12, cy + 15, 8, 8, hasText ? accent : ScaleAlpha(ChalkMuted, 110));

                if (hasText)
                {
                    int textX = colX + 28;
                    int maxTextW = Math.Max(40, colW - 40);
                    List<string> lines = WrapLines(text, maxTextW, bodyScale, maxLines: 3);
                    int lineAdvance = FontRows * bodyScale + 7;
                    for (int l = 0; l < lines.Count; l++)
                    {
                        DrawText(textX, cy + 12 + l * lineAdvance, lines[l], bodyScale, highlightThis ? ChalkWhite : new Color32(210, 224, 236, 255), colMaxRight);
                    }
                }
                else if (i == 0)
                {
                    DrawText(colX + 28, cy + 14, "AWAITING ARGUMENT...", bodyScale, ChalkMuted, colMaxRight);
                }
            }
        }

        private void FillSlateBackground()
        {
            for (int y = 0; y < _height; y++)
            {
                float t = y / (float)Math.Max(1, _height - 1);
                byte r = (byte)Mathf.RoundToInt(Mathf.Lerp(BgTop.r, BgBottom.r, t));
                byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(BgTop.g, BgBottom.g, t));
                byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(BgTop.b, BgBottom.b, t));
                int rowStart = (_height - 1 - y) * _width;

                // Subtle deterministic chalk dust texture (zero RNG allocations).
                for (int x = 0; x < _width; x++)
                {
                    int hash = ((x * 73856093) ^ (y * 19349663)) & 7;
                    int dust = hash == 0 ? 3 : (hash == 7 ? -2 : 0);
                    _pixels[rowStart + x] = new Color32(
                        (byte)Mathf.Clamp(r + dust, 0, 255),
                        (byte)Mathf.Clamp(g + dust, 0, 255),
                        (byte)Mathf.Clamp(b + dust, 0, 255),
                        255);
                }
            }
        }

        private void DrawSubtleGrid()
        {
            const int spacing = 48;
            for (int x = spacing; x < _width; x += spacing)
            {
                FillRect(x, 12, 1, _height - 24, GridColor);
            }
            for (int y = spacing; y < _height; y += spacing)
            {
                FillRect(12, y, _width - 24, 1, GridColor);
            }
        }

        private void DrawHologramFrame(Color32 accent)
        {
            DrawRectOutline(6, 6, _width - 12, _height - 12, ScaleAlpha(accent, 140), 2);
            // Four luminous L-shaped holographic corner brackets.
            int arm = 34;
            int thick = 4;
            // Top-Left
            FillRect(4, 4, arm, thick, accent);
            FillRect(4, 4, thick, arm, accent);
            // Top-Right
            FillRect(_width - 4 - arm, 4, arm, thick, accent);
            FillRect(_width - 4 - thick, 4, thick, arm, accent);
            // Bottom-Left
            FillRect(4, _height - 4 - thick, arm, thick, accent);
            FillRect(4, _height - 4 - arm, thick, arm, accent);
            // Bottom-Right
            FillRect(_width - 4 - arm, _height - 4 - thick, arm, thick, accent);
            FillRect(_width - 4 - thick, _height - 4 - arm, thick, arm, accent);
        }

        private List<string> WrapLines(string text, int maxWidthPx, int scale, int maxLines)
        {
            var lines = new List<string>(maxLines);
            if (string.IsNullOrWhiteSpace(text)) return lines;

            int charW = (FontCols + 1) * scale;
            int maxCharsPerLine = Math.Max(8, maxWidthPx / Math.Max(1, charW));
            string[] words = text.Split(' ');
            string current = string.Empty;

            for (int i = 0; i < words.Length; i++)
            {
                string word = words[i];
                if (string.IsNullOrEmpty(word)) continue;

                if (word.Length > maxCharsPerLine)
                {
                    word = word.Substring(0, maxCharsPerLine);
                }

                string candidate = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
                if (candidate.Length <= maxCharsPerLine)
                {
                    current = candidate;
                }
                else
                {
                    if (!string.IsNullOrEmpty(current))
                    {
                        lines.Add(current);
                    }
                    if (lines.Count >= maxLines)
                    {
                        // Append ellipsis on last line to indicate truncation cleanly.
                        string last = lines[maxLines - 1];
                        if (last.Length > 3)
                        {
                            lines[maxLines - 1] = last.Substring(0, Math.Min(last.Length, maxCharsPerLine - 3)).TrimEnd() + "...";
                        }
                        return lines;
                    }
                    current = word;
                }
            }

            if (!string.IsNullOrEmpty(current) && lines.Count < maxLines)
            {
                lines.Add(current);
            }
            return lines;
        }

        private static int MeasureTextWidth(string text, int scale)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return text.Length * (FontCols + 1) * scale - scale;
        }

        private void DrawText(int x, int y, string text, int scale, Color32 color, int maxRightX = -1)
        {
            if (string.IsNullOrEmpty(text) || scale <= 0) return;
            int rightLimit = maxRightX > 0 ? Math.Min(_width - 10, maxRightX) : (_width - 10);
            int cursorX = x;
            int stepX = (FontCols + 1) * scale;
            for (int i = 0; i < text.Length; i++)
            {
                if (cursorX + FontCols * scale > rightLimit) break;
                byte[] glyph = GetGlyph(text[i]);
                if (glyph != null)
                {
                    DrawGlyph(cursorX + 1, y + 1, glyph, scale, TextShadow);
                    DrawGlyph(cursorX, y, glyph, scale, color);
                }
                cursorX += stepX;
            }
        }

        private void DrawGlyph(int x, int y, byte[] rows, int scale, Color32 color)
        {
            for (int r = 0; r < FontRows; r++)
            {
                byte bits = rows[r];
                if (bits == 0) continue;
                for (int c = 0; c < FontCols; c++)
                {
                    if ((bits & (1 << (FontCols - 1 - c))) == 0) continue;
                    FillRect(x + c * scale, y + r * scale, scale, scale, color);
                }
            }
        }

        private void DrawRectOutline(int x, int y, int w, int h, Color32 color, int thickness)
        {
            int t = Math.Max(1, thickness);
            FillRect(x, y, w, t, color);
            FillRect(x, y + h - t, w, t, color);
            FillRect(x, y, t, h, color);
            FillRect(x + w - t, y, t, h, color);
        }

        private void FillRect(int x, int y, int w, int h, Color32 color)
        {
            if (w <= 0 || h <= 0 || color.a == 0) return;
            int x0 = Math.Max(0, x);
            int y0 = Math.Max(0, y);
            int x1 = Math.Min(_width, x + w);
            int y1 = Math.Min(_height, y + h);
            if (x0 >= x1 || y0 >= y1) return;

            bool opaque = color.a == 255;
            float alpha = color.a / 255f;
            float invAlpha = 1f - alpha;

            for (int py = y0; py < y1; py++)
            {
                int rowStart = (_height - 1 - py) * _width;
                for (int px = x0; px < x1; px++)
                {
                    int idx = rowStart + px;
                    if (opaque)
                    {
                        _pixels[idx] = color;
                    }
                    else
                    {
                        Color32 dst = _pixels[idx];
                        _pixels[idx] = new Color32(
                            (byte)(color.r * alpha + dst.r * invAlpha),
                            (byte)(color.g * alpha + dst.g * invAlpha),
                            (byte)(color.b * alpha + dst.b * invAlpha),
                            255);
                    }
                }
            }
        }

        private static Color32 ClampBloomSafe(Color color, Color32 fallback)
        {
            if (!float.IsFinite(color.r) || !float.IsFinite(color.g) || !float.IsFinite(color.b))
            {
                return fallback;
            }
            // Keep max channel <= 0.94 so URP Studio bloom threshold (1.06) never blurs chalk text.
            float r = Mathf.Clamp(color.r, 0.12f, 0.94f);
            float g = Mathf.Clamp(color.g, 0.12f, 0.94f);
            float b = Mathf.Clamp(color.b, 0.12f, 0.94f);
            return new Color32(
                (byte)Mathf.RoundToInt(r * 255f),
                (byte)Mathf.RoundToInt(g * 255f),
                (byte)Mathf.RoundToInt(b * 255f),
                255);
        }

        private static Color32 ScaleAlpha(Color32 c, byte alpha) => new Color32(c.r, c.g, c.b, alpha);

        private static Color32 BlendColor(Color32 a, Color32 b, float t)
        {
            return new Color32(
                (byte)Mathf.RoundToInt(Mathf.Lerp(a.r, b.r, t)),
                (byte)Mathf.RoundToInt(Mathf.Lerp(a.g, b.g, t)),
                (byte)Mathf.RoundToInt(Mathf.Lerp(a.b, b.b, t)),
                255);
        }

        // Crisp 5x7 uppercase + lowercase + digits + punctuation + § bitmap font (each byte is 5 MSB-left bits).
        private static readonly Dictionary<char, byte[]> Glyphs = new Dictionary<char, byte[]>
        {
            ['A'] = new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
            ['B'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E },
            ['C'] = new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E },
            ['D'] = new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C },
            ['E'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F },
            ['F'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 },
            ['G'] = new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F },
            ['H'] = new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
            ['I'] = new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E },
            ['J'] = new byte[] { 0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C },
            ['K'] = new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 },
            ['L'] = new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F },
            ['M'] = new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 },
            ['N'] = new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 },
            ['O'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
            ['P'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 },
            ['Q'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D },
            ['R'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 },
            ['S'] = new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E },
            ['T'] = new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 },
            ['U'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
            ['V'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 },
            ['W'] = new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 },
            ['X'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 },
            ['Y'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 },
            ['Z'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F },
            ['0'] = new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E },
            ['1'] = new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E },
            ['2'] = new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F },
            ['3'] = new byte[] { 0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E },
            ['4'] = new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 },
            ['5'] = new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E },
            ['6'] = new byte[] { 0x0E, 0x10, 0x10, 0x1E, 0x11, 0x11, 0x0E },
            ['7'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 },
            ['8'] = new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E },
            ['9'] = new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x01, 0x0E },
            ['.'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C },
            [','] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x04, 0x04, 0x08 },
            [':'] = new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00 },
            [';'] = new byte[] { 0x00, 0x04, 0x04, 0x00, 0x04, 0x04, 0x08 },
            ['!'] = new byte[] { 0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04 },
            ['?'] = new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x04, 0x00, 0x04 },
            ['-'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
            ['_'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F },
            ['/'] = new byte[] { 0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10 },
            ['\\'] = new byte[] { 0x10, 0x08, 0x08, 0x04, 0x02, 0x02, 0x01 },
            ['|'] = new byte[] { 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 },
            ['('] = new byte[] { 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02 },
            [')'] = new byte[] { 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08 },
            ['['] = new byte[] { 0x0E, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0E },
            [']'] = new byte[] { 0x0E, 0x02, 0x02, 0x02, 0x02, 0x02, 0x0E },
            ['+'] = new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 },
            ['='] = new byte[] { 0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00 },
            ['\''] = new byte[] { 0x04, 0x04, 0x08, 0x00, 0x00, 0x00, 0x00 },
            ['"'] = new byte[] { 0x0A, 0x0A, 0x00, 0x00, 0x00, 0x00, 0x00 },
            ['#'] = new byte[] { 0x0A, 0x1F, 0x0A, 0x0A, 0x1F, 0x0A, 0x00 },
            ['%'] = new byte[] { 0x19, 0x1A, 0x04, 0x04, 0x0B, 0x13, 0x00 },
            ['&'] = new byte[] { 0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D },
            ['*'] = new byte[] { 0x00, 0x15, 0x0E, 0x1F, 0x0E, 0x15, 0x00 },
            ['<'] = new byte[] { 0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02 },
            ['>'] = new byte[] { 0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08 },
            ['@'] = new byte[] { 0x0E, 0x11, 0x17, 0x15, 0x17, 0x10, 0x0E },
            ['§'] = new byte[] { 0x0E, 0x10, 0x0C, 0x12, 0x0C, 0x02, 0x1C },
            ['•'] = new byte[] { 0x00, 0x00, 0x0E, 0x0E, 0x0E, 0x00, 0x00 }
        };

        private static byte[] GetGlyph(char ch)
        {
            if (ch == ' ') return null;
            if (Glyphs.TryGetValue(ch, out byte[] exact)) return exact;
            char upper = char.ToUpperInvariant(ch);
            if (Glyphs.TryGetValue(upper, out byte[] up)) return up;
            return Glyphs['?'];
        }
    }
}
