using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Pure managed C# PDF text extractor supporting uncompressed and FlateDecode streams,
    /// literal (...) and hex &lt;...&gt; Tj/TJ operators, with 16 MB file and 8 MB stream caps.
    /// </summary>
    public static class ManagedPdfTextExtractor
    {
        public const int MaxPdfBytes = 16 * 1024 * 1024;
        public const int MaxDecompressedStreamBytes = 8 * 1024 * 1024;
        public const int MaxTotalDecompressedBytes = 16 * 1024 * 1024;
        public const int MaxStreamCount = 256;
        public const int MaxExtractedChars = 2_000_000;

        private static readonly byte[] StreamToken = Encoding.ASCII.GetBytes("stream");
        private static readonly byte[] EndStreamToken = Encoding.ASCII.GetBytes("endstream");
        private static readonly byte[] EndObjToken = Encoding.ASCII.GetBytes("endobj");
        private static readonly string[] SkipDictTokens = { "/Subtype /Image", "/Subtype/Image", "/DCTDecode", "/ASCII85Decode", "/ASCIIHexDecode", "/LZWDecode", "/JPXDecode" };
        private static readonly Regex PdfIntWidthRegex = new Regex(@"/Width\s+(\d{1,6})\b", RegexOptions.Compiled);
        private static readonly Regex PdfIntHeightRegex = new Regex(@"/Height\s+(\d{1,6})\b", RegexOptions.Compiled);
        private static readonly Regex PdfIntBpcRegex = new Regex(@"/BitsPerComponent\s+(\d{1,3})\b", RegexOptions.Compiled);

        public static bool HasReparsePointInPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string full = Path.GetFullPath(path);
            string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmed.Length == 0) trimmed = full;

            if ((File.Exists(trimmed) || Directory.Exists(trimmed)) &&
                (File.GetAttributes(trimmed) & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }

            DirectoryInfo dir;
            if (Directory.Exists(trimmed))
            {
                dir = new DirectoryInfo(trimmed).Parent;
            }
            else
            {
                string parentPath = Path.GetDirectoryName(trimmed);
                dir = !string.IsNullOrEmpty(parentPath) ? new DirectoryInfo(parentPath) : null;
            }

            for (; dir != null; dir = dir.Parent)
            {
                if (!dir.Exists) continue;
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) return true;
            }
            return false;
        }

        public static bool TryReadBoundedFileBytes(string filePath, int maxBytes, out byte[] bytes, out string error)
        {
            bytes = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) { error = "File does not exist."; return false; }
            if (HasReparsePointInPath(filePath)) { error = "Refused reparse point file."; return false; }
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length <= 0) { error = "File is empty."; return false; }
                if (fs.Length > maxBytes) { error = $"File size ({fs.Length} bytes) exceeds {maxBytes / (1024 * 1024)} MB limit."; return false; }
                using var ms = new MemoryStream((int)fs.Length);
                byte[] buf = new byte[16384];
                int total = 0;
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    total += n;
                    if (total > maxBytes) { error = $"File size exceeds {maxBytes / (1024 * 1024)} MB limit."; return false; }
                    ms.Write(buf, 0, n);
                }
                bytes = ms.ToArray();
                if (bytes.Length == 0) { error = "File is empty."; return false; }
                return true;
            }
            catch (Exception ex)
            {
                error = $"Failed reading file: {ex.Message}";
                return false;
            }
        }

        public static bool TryExtractText(string filePath, out string extractedText, out string error)
        {
            extractedText = string.Empty;
            if (!TryReadBoundedFileBytes(filePath, MaxPdfBytes, out byte[] bytes, out error)) return false;
            return TryExtractText(bytes, out extractedText, out error);
        }

        public static bool TryExtractText(byte[] pdfBytes, out string extractedText, out string error)
        {
            extractedText = string.Empty;
            error = string.Empty;
            if (pdfBytes == null || pdfBytes.Length < 8 || pdfBytes.Length > MaxPdfBytes) { error = "PDF payload empty or exceeds 16 MB."; return false; }
            if (!HasPdfHeader(pdfBytes)) { error = "Invalid PDF header (expected %PDF-)."; return false; }

            var output = new StringBuilder(4096);
            int pos = 0;
            int streamCount = 0;
            int totalDecompressedBytes = 0;
            while (pos < pdfBytes.Length)
            {
                int streamIdx = IndexOfToken(pdfBytes, StreamToken, pos);
                if (streamIdx < 0) break;
                if (!IsStreamBoundary(pdfBytes, streamIdx, out int payloadStart)) { pos = streamIdx + StreamToken.Length; continue; }
                int endIdx = IndexOfToken(pdfBytes, EndStreamToken, payloadStart);
                if (endIdx < 0) break;

                streamCount++;
                if (streamCount > MaxStreamCount)
                {
                    error = $"PDF exceeded maximum stream count limit ({MaxStreamCount}).";
                    return false;
                }

                int payloadEnd = endIdx;
                if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\n') payloadEnd--;
                if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\r') payloadEnd--;

                int searchFrom = Math.Max(pos, streamIdx - 2048);
                int lastEndObj = LastIndexOfToken(pdfBytes, EndObjToken, searchFrom, streamIdx);
                int dictStart = lastEndObj >= 0 ? lastEndObj + EndObjToken.Length : searchFrom;
                string dictHeader = Encoding.ASCII.GetString(pdfBytes, dictStart, streamIdx - dictStart);
                bool skipStream = ContainsAnyToken(dictHeader, SkipDictTokens);

                if (!skipStream && payloadEnd > payloadStart)
                {
                    int remainingBudget = MaxTotalDecompressedBytes - totalDecompressedBytes;
                    if (remainingBudget <= 0)
                    {
                        error = "PDF exceeded 16 MB cumulative decompression-bomb limit.";
                        return false;
                    }
                    int streamCap = Math.Min(MaxDecompressedStreamBytes, remainingBudget);
                    byte[] contentBytes;
                    if (dictHeader.IndexOf("/FlateDecode", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (!TryDecompressFlate(pdfBytes, payloadStart, payloadEnd - payloadStart, streamCap, out contentBytes, out error)) return false;
                    }
                    else
                    {
                        int len = payloadEnd - payloadStart;
                        if (len > streamCap)
                        {
                            error = len > MaxDecompressedStreamBytes
                                ? "PDF stream exceeds 8 MB safety cap."
                                : "PDF exceeded 16 MB cumulative decompression-bomb limit.";
                            return false;
                        }
                        contentBytes = new byte[len];
                        Buffer.BlockCopy(pdfBytes, payloadStart, contentBytes, 0, len);
                    }
                    if (contentBytes != null && contentBytes.Length > 0)
                    {
                        totalDecompressedBytes += contentBytes.Length;
                        ExtractTextOperators(contentBytes, output, MaxExtractedChars);
                        if (output.Length >= MaxExtractedChars)
                        {
                            error = "PDF exceeded maximum extracted character budget.";
                            return false;
                        }
                    }
                }
                pos = endIdx + EndStreamToken.Length;
            }

            extractedText = NormalizeWhitespace(output.ToString());
            if (extractedText.Length == 0) { error = "No readable text operators found in PDF."; return false; }
            return true;
        }

        private static bool HasPdfHeader(byte[] data)
        {
            int limit = Math.Min(data.Length - 5, 1024);
            for (int i = 0; i <= limit; i++)
                if (data[i] == '%' && data[i + 1] == 'P' && data[i + 2] == 'D' && data[i + 3] == 'F' && data[i + 4] == '-') return true;
            return false;
        }

        private static bool IsStreamBoundary(byte[] data, int idx, out int payloadStart)
        {
            payloadStart = -1;
            if (idx > 0 && data[idx - 1] is not (byte)'>' and not (byte)' ' and not (byte)'\r' and not (byte)'\n' and not (byte)'\t') return false;
            int after = idx + StreamToken.Length;
            if (after >= data.Length) return false;
            if (data[after] == '\r' && after + 1 < data.Length && data[after + 1] == '\n') { payloadStart = after + 2; return true; }
            if (data[after] == '\n' || data[after] == '\r') { payloadStart = after + 1; return true; }
            return false;
        }

        private static bool TryDecompressFlate(byte[] src, int offset, int length, int maxOutputBytes, out byte[] decompressed, out string error)
        {
            decompressed = null;
            error = string.Empty;
            int start = offset, count = length;
            if (count >= 2 && (src[start] & 0x0F) == 8 && (((src[start] << 8) + src[start + 1]) % 31) == 0)
            {
                int hdr = (src[start + 1] & 0x20) != 0 ? 6 : 2;
                start += hdr; count -= hdr;
            }
            if (count <= 0) { decompressed = Array.Empty<byte>(); return true; }
            try
            {
                using var input = new MemoryStream(src, start, count, writable: false);
                using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream(Math.Min(count * 4, 65536));
                byte[] buffer = new byte[16384];
                int total = 0, read;
                while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxOutputBytes)
                    {
                        error = maxOutputBytes < MaxDecompressedStreamBytes
                            ? "PDF exceeded 16 MB cumulative decompression-bomb limit."
                            : "PDF FlateDecode stream exceeded 8 MB decompression-bomb limit.";
                        return false;
                    }
                    output.Write(buffer, 0, read);
                }
                decompressed = output.ToArray();
                return true;
            }
            catch (Exception ex) { error = $"PDF FlateDecode error: {ex.Message}"; return false; }
        }

        private static void ExtractTextOperators(byte[] streamBytes, StringBuilder sb, int maxChars)
        {
            var pending = new StringBuilder(128);
            bool inArray = false;
            for (int i = 0; i < streamBytes.Length && sb.Length < maxChars;)
            {
                byte b = streamBytes[i];
                if (b == '(') { pending.Append(ReadLiteralString(streamBytes, ref i)); continue; }
                if (b == '<' && i + 1 < streamBytes.Length && streamBytes[i + 1] != '<') { pending.Append(ReadHexString(streamBytes, ref i)); continue; }
                if (b == '[') { inArray = true; i++; continue; }
                if (b == ']') { inArray = false; i++; continue; }
                if (inArray && (b == '-' || (b >= '0' && b <= '9')))
                {
                    int ns = i; if (b == '-') i++;
                    while (i < streamBytes.Length && ((streamBytes[i] >= '0' && streamBytes[i] <= '9') || streamBytes[i] == '.')) i++;
                    if (double.TryParse(Encoding.ASCII.GetString(streamBytes, ns, i - ns), NumberStyles.Float, CultureInfo.InvariantCulture, out double kern) && kern < -120.0 && pending.Length > 0 && pending[pending.Length - 1] != ' ')
                        pending.Append(' ');
                    continue;
                }
                if (b == '\'' || b == '"') { if (pending.Length > 0) { AppendCapped(sb, pending, maxChars); if (sb.Length < maxChars) sb.Append('\n'); pending.Clear(); } i++; continue; }
                if ((b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z') || b == '*')
                {
                    int ts = i;
                    while (i < streamBytes.Length && ((streamBytes[i] >= 'A' && streamBytes[i] <= 'Z') || (streamBytes[i] >= 'a' && streamBytes[i] <= 'z') || streamBytes[i] == '*')) i++;
                    string op = Encoding.ASCII.GetString(streamBytes, ts, i - ts);
                    if (op == "Tj" || op == "TJ") { if (pending.Length > 0) { AppendCapped(sb, pending, maxChars); pending.Clear(); } }
                    else if (op == "Td" || op == "TD" || op == "T*" || op == "ET") { pending.Clear(); if (sb.Length > 0 && sb.Length < maxChars && sb[sb.Length - 1] != '\n') sb.Append('\n'); }
                    else if (op == "Tm") { pending.Clear(); if (sb.Length > 0 && sb.Length < maxChars && sb[sb.Length - 1] != ' ' && sb[sb.Length - 1] != '\n') sb.Append(' '); }
                    continue;
                }
                i++;
            }
        }

        private static void AppendCapped(StringBuilder dest, StringBuilder src, int maxChars)
        {
            int remaining = maxChars - dest.Length;
            if (remaining <= 0 || src.Length == 0) return;
            if (src.Length <= remaining) dest.Append(src);
            else dest.Append(src.ToString(0, remaining));
        }

        private static string ReadLiteralString(byte[] data, ref int idx)
        {
            idx++;
            var sb = new StringBuilder(64);
            int depth = 1;
            while (idx < data.Length && depth > 0)
            {
                byte b = data[idx++];
                if (b == '\\' && idx < data.Length)
                {
                    byte esc = data[idx++];
                    if (esc == 'n') sb.Append('\n');
                    else if (esc == 'r') sb.Append('\r');
                    else if (esc == 't') sb.Append('\t');
                    else if (esc == 'b') sb.Append('\b');
                    else if (esc == 'f') sb.Append('\f');
                    else if (esc == '(' || esc == ')' || esc == '\\') sb.Append((char)esc);
                    else if (esc == '\r') { if (idx < data.Length && data[idx] == '\n') idx++; }
                    else if (esc >= '0' && esc <= '7')
                    {
                        int oct = esc - '0';
                        for (int k = 0; k < 2 && idx < data.Length && data[idx] >= '0' && data[idx] <= '7'; k++) oct = (oct << 3) + (data[idx++] - '0');
                        sb.Append((char)oct);
                    }
                    else if (esc != '\n') sb.Append((char)esc);
                }
                else if (b == '(') { depth++; sb.Append('('); }
                else if (b == ')') { depth--; if (depth > 0) sb.Append(')'); }
                else sb.Append((char)b);
            }
            return sb.ToString();
        }
        private static string ReadHexString(byte[] data, ref int idx)
        {
            idx++;
            var hex = new StringBuilder(64);
            while (idx < data.Length && data[idx] != '>') { char ch = (char)data[idx++]; if ((ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'F') || (ch >= 'a' && ch <= 'f')) hex.Append(ch); }
            if (idx < data.Length && data[idx] == '>') idx++;
            if (hex.Length == 0) return string.Empty;
            if ((hex.Length & 1) == 1) hex.Append('0');
            byte[] raw = new byte[hex.Length / 2];
            for (int i = 0; i < raw.Length; i++) raw[i] = Convert.ToByte(hex.ToString(i * 2, 2), 16);
            return raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF
                ? Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2)
                : Encoding.GetEncoding("ISO-8859-1").GetString(raw);
        }

        private static int IndexOfToken(byte[] haystack, byte[] needle, int start)
        {
            for (int i = start; i <= haystack.Length - needle.Length; i++) if (MatchAt(haystack, needle, i)) return i;
            return -1;
        }
        private static int LastIndexOfToken(byte[] haystack, byte[] needle, int minStart, int endExclusive)
        {
            for (int i = endExclusive - needle.Length; i >= minStart; i--) if (MatchAt(haystack, needle, i)) return i;
            return -1;
        }
        private static bool MatchAt(byte[] haystack, byte[] needle, int idx)
        {
            for (int j = 0; j < needle.Length; j++) if (haystack[idx + j] != needle[j]) return false;
            return true;
        }
        private static bool ContainsAnyToken(string text, string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++) if (text.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static string NormalizeWhitespace(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            bool lastNl = true, lastSp = false;
            for (int i = 0; i < raw.Length; i++) { char c = raw[i]; if (c == '\r') continue; if (c == '\n') { if (!lastNl) { sb.Append('\n'); lastNl = true; lastSp = false; } } else if (char.IsWhiteSpace(c)) { if (!lastNl && !lastSp) { sb.Append(' '); lastSp = true; } } else if (!char.IsControl(c)) { sb.Append(c); lastNl = false; lastSp = false; } }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// Round 3 (#10 / U11) strictly bounded PDF embedded diagram / math image extractor.
        /// Extracts up to 8 /Subtype /Image XObjects (/DCTDecode JPEG or /FlateDecode 8-bpc RGB/Gray)
        /// under hard per-image (4 MB, 4096x4096 px) and cumulative (16 MB) safety caps.
        /// </summary>
        public static bool TryExtractEmbeddedDiagramImages(
            string filePath,
            out List<ExtractedPdfDiagramImage> images,
            out string error)
        {
            images = new List<ExtractedPdfDiagramImage>();
            if (!TryReadBoundedFileBytes(filePath, MaxPdfBytes, out byte[] bytes, out error)) return false;
            return TryExtractEmbeddedDiagramImages(bytes, out images, out error);
        }

        public static bool TryExtractEmbeddedDiagramImages(
            byte[] pdfBytes,
            out List<ExtractedPdfDiagramImage> images,
            out string error)
        {
            images = new List<ExtractedPdfDiagramImage>();
            error = string.Empty;
            if (pdfBytes == null || pdfBytes.Length < 8 || pdfBytes.Length > MaxPdfBytes)
            {
                error = "PDF payload empty or exceeds 16 MB.";
                return false;
            }
            if (!HasPdfHeader(pdfBytes))
            {
                error = "Invalid PDF header (expected %PDF-).";
                return false;
            }

            int pos = 0;
            int streamCount = 0;
            long totalImageBytes = 0L;

            while (pos < pdfBytes.Length && images.Count < StudyVaultCaps.MaxExtractedImagesPerPdf)
            {
                int streamIdx = IndexOfToken(pdfBytes, StreamToken, pos);
                if (streamIdx < 0) break;
                if (!IsStreamBoundary(pdfBytes, streamIdx, out int payloadStart))
                {
                    pos = streamIdx + StreamToken.Length;
                    continue;
                }
                int endIdx = IndexOfToken(pdfBytes, EndStreamToken, payloadStart);
                if (endIdx < 0) break;

                streamCount++;
                if (streamCount > MaxStreamCount)
                {
                    error = $"PDF exceeded maximum stream count limit ({MaxStreamCount}).";
                    return false;
                }

                int payloadEnd = endIdx;
                if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\n') payloadEnd--;
                if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\r') payloadEnd--;

                int searchFrom = Math.Max(pos, streamIdx - 2048);
                int lastEndObj = LastIndexOfToken(pdfBytes, EndObjToken, searchFrom, streamIdx);
                int dictStart = lastEndObj >= 0 ? lastEndObj + EndObjToken.Length : searchFrom;
                string dictHeader = Encoding.ASCII.GetString(pdfBytes, dictStart, streamIdx - dictStart);

                bool isImage = dictHeader.IndexOf("/Subtype /Image", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               dictHeader.IndexOf("/Subtype/Image", StringComparison.OrdinalIgnoreCase) >= 0;

                if (isImage && payloadEnd > payloadStart)
                {
                    int rawLen = payloadEnd - payloadStart;
                    if (rawLen > StudyVaultCaps.MaxImageStreamBytes)
                    {
                        error = "Embedded PDF image stream exceeds 4 MB safety budget.";
                        return false;
                    }

                    int dictW = ParseDictInt(PdfIntWidthRegex, dictHeader);
                    int dictH = ParseDictInt(PdfIntHeightRegex, dictHeader);
                    if ((dictW > 0 && dictW > StudyVaultCaps.MaxImageDimensionPx) ||
                        (dictH > 0 && dictH > StudyVaultCaps.MaxImageDimensionPx) ||
                        (dictW > 0 && dictH > 0 && (long)dictW * dictH > StudyVaultCaps.MaxImagePixels))
                    {
                        error = "Embedded PDF image exceeds 4096x4096 pixel-bomb safety cap.";
                        return false;
                    }

                    if (dictHeader.IndexOf("/DCTDecode", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (totalImageBytes + rawLen > StudyVaultCaps.MaxTotalImageBytesPerPdf)
                        {
                            error = "Embedded PDF images exceeded 16 MB cumulative budget.";
                            return false;
                        }
                        byte[] jpegBytes = new byte[rawLen];
                        Buffer.BlockCopy(pdfBytes, payloadStart, jpegBytes, 0, rawLen);
                        if (!TryReadJpegDimensions(jpegBytes, out int jw, out int jh))
                        {
                            pos = endIdx + EndStreamToken.Length;
                            continue;
                        }
                        if (jw <= 0 || jh <= 0 ||
                            jw > StudyVaultCaps.MaxImageDimensionPx ||
                            jh > StudyVaultCaps.MaxImageDimensionPx ||
                            (long)jw * jh > StudyVaultCaps.MaxImagePixels)
                        {
                            error = "Embedded JPEG diagram exceeds 4096x4096 pixel-bomb safety cap.";
                            return false;
                        }
                        totalImageBytes += jpegBytes.Length;
                        images.Add(new ExtractedPdfDiagramImage
                        {
                            ImageIndex = images.Count,
                            Width = jw,
                            Height = jh,
                            MimeType = "image/jpeg",
                            FilterKind = "DCTDecode",
                            ImageBytes = jpegBytes
                        });
                    }
                    else if (dictHeader.IndexOf("/FlateDecode", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             dictW > 0 && dictH > 0)
                    {
                        int bpc = ParseDictInt(PdfIntBpcRegex, dictHeader);
                        bool hasUnsupportedColorOrPredictor =
                            dictHeader.IndexOf("/DeviceCMYK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dictHeader.IndexOf("/Indexed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dictHeader.IndexOf("/ICCBased", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dictHeader.IndexOf("/Separation", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dictHeader.IndexOf("/Predictor", StringComparison.OrdinalIgnoreCase) >= 0;
                        if ((bpc != 0 && bpc != 8) || hasUnsupportedColorOrPredictor)
                        {
                            pos = endIdx + EndStreamToken.Length;
                            continue;
                        }
                        bool isGray = dictHeader.IndexOf("/DeviceGray", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool isRgb = dictHeader.IndexOf("/DeviceRGB", StringComparison.OrdinalIgnoreCase) >= 0;
                        int channels = isGray ? 1 : (isRgb ? 3 : 0);
                        if (channels > 0)
                        {
                            long expectedBytes = (long)dictW * dictH * channels;
                            long remaining = StudyVaultCaps.MaxTotalImageBytesPerPdf - totalImageBytes;
                            if (expectedBytes > StudyVaultCaps.MaxImageStreamBytes || expectedBytes > remaining)
                            {
                                error = "Embedded PDF Flate image exceeds 4 MB/16 MB decompression-bomb budget.";
                                return false;
                            }
                            if (!TryDecompressFlate(pdfBytes, payloadStart, rawLen, (int)Math.Min(expectedBytes, StudyVaultCaps.MaxImageStreamBytes), out byte[] pixels, out string flateErr))
                            {
                                error = flateErr;
                                return false;
                            }
                            if (pixels != null && pixels.Length >= expectedBytes)
                            {
                                byte[] bmpBytes = channels == 1
                                    ? EncodeGrayPixelsToBmp8(pixels, dictW, dictH)
                                    : EncodeRawPixelsToBmp24(pixels, dictW, dictH, channels);
                                if (bmpBytes.Length > 0 && totalImageBytes + bmpBytes.Length <= StudyVaultCaps.MaxTotalImageBytesPerPdf)
                                {
                                    totalImageBytes += bmpBytes.Length;
                                    images.Add(new ExtractedPdfDiagramImage
                                    {
                                        ImageIndex = images.Count,
                                        Width = dictW,
                                        Height = dictH,
                                        MimeType = "image/bmp",
                                        FilterKind = "FlateDecode",
                                        ImageBytes = bmpBytes
                                    });
                                }
                            }
                        }
                    }
                }

                pos = endIdx + EndStreamToken.Length;
            }

            return true;
        }

        /// <summary>
        /// Validates a direct image file (PNG, JPEG, WebP) from binary header bytes without loading full pixels,
        /// rejecting decompression/pixel bombs exceeding 4096x4096 px or 16 MB.
        /// </summary>
        public static bool TryValidateDirectImageHeader(
            byte[] imageBytes,
            out int width,
            out int height,
            out string mimeType,
            out string error)
        {
            width = 0;
            height = 0;
            mimeType = string.Empty;
            error = string.Empty;

            if (imageBytes == null || imageBytes.Length < 12)
            {
                error = "Image file is empty or truncated.";
                return false;
            }
            if (imageBytes.Length > StudyVaultCaps.MaxDirectImageBytes)
            {
                error = "Image file exceeds 16 MB safety limit.";
                return false;
            }

            // PNG signature + IHDR
            if (imageBytes.Length >= 24 &&
                imageBytes[0] == 0x89 && imageBytes[1] == 0x50 && imageBytes[2] == 0x4E && imageBytes[3] == 0x47 &&
                imageBytes[4] == 0x0D && imageBytes[5] == 0x0A && imageBytes[6] == 0x1A && imageBytes[7] == 0x0A &&
                imageBytes[12] == (byte)'I' && imageBytes[13] == (byte)'H' && imageBytes[14] == (byte)'D' && imageBytes[15] == (byte)'R')
            {
                width = (imageBytes[16] << 24) | (imageBytes[17] << 16) | (imageBytes[18] << 8) | imageBytes[19];
                height = (imageBytes[20] << 24) | (imageBytes[21] << 16) | (imageBytes[22] << 8) | imageBytes[23];
                mimeType = "image/png";
            }
            // JPEG SOI + SOF
            else if (imageBytes[0] == 0xFF && imageBytes[1] == 0xD8)
            {
                if (!TryReadJpegDimensions(imageBytes, out width, out height))
                {
                    error = "Malformed JPEG header (missing SOF frame).";
                    return false;
                }
                mimeType = "image/jpeg";
            }
            // WebP RIFF....WEBP
            else if (imageBytes.Length >= 30 &&
                     imageBytes[0] == (byte)'R' && imageBytes[1] == (byte)'I' && imageBytes[2] == (byte)'F' && imageBytes[3] == (byte)'F' &&
                     imageBytes[8] == (byte)'W' && imageBytes[9] == (byte)'E' && imageBytes[10] == (byte)'B' && imageBytes[11] == (byte)'P')
            {
                if (!TryReadWebpDimensions(imageBytes, out width, out height))
                {
                    error = "Malformed WebP header.";
                    return false;
                }
                mimeType = "image/webp";
            }
            else
            {
                error = "Unsupported image format (expected PNG, JPEG, or WebP).";
                return false;
            }

            if (width <= 0 || height <= 0 ||
                width > StudyVaultCaps.MaxImageDimensionPx ||
                height > StudyVaultCaps.MaxImageDimensionPx ||
                (long)width * height > StudyVaultCaps.MaxImagePixels)
            {
                error = $"Image dimensions ({width}x{height}) exceed 4096x4096 pixel-bomb safety cap.";
                return false;
            }
            return true;
        }

        private static int ParseDictInt(Regex rx, string dictHeader)
        {
            Match m = rx.Match(dictHeader);
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
        }

        private static bool TryReadJpegDimensions(byte[] data, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (data == null || data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return false;
            int i = 2;
            while (i + 3 < data.Length)
            {
                if (data[i] != 0xFF) { i++; continue; }
                while (i < data.Length && data[i] == 0xFF) i++;
                if (i >= data.Length) break;
                byte marker = data[i++];
                if (marker == 0xD9 || marker == 0xDA) break; // EOI / SOS
                if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;
                if (i + 1 >= data.Length) break;
                int segLen = (data[i] << 8) | data[i + 1];
                if (segLen < 2 || i + segLen > data.Length) break;
                bool isSof = (marker >= 0xC0 && marker <= 0xC3) ||
                             (marker >= 0xC5 && marker <= 0xC7) ||
                             (marker >= 0xC9 && marker <= 0xCB) ||
                             (marker >= 0xCD && marker <= 0xCF);
                if (isSof && segLen >= 7)
                {
                    height = (data[i + 3] << 8) | data[i + 4];
                    width = (data[i + 5] << 8) | data[i + 6];
                    return width > 0 && height > 0;
                }
                i += segLen;
            }
            return false;
        }

        private static bool TryReadWebpDimensions(byte[] data, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (data == null || data.Length < 30) return false;
            string chunk = Encoding.ASCII.GetString(data, 12, 4);
            if (chunk == "VP8X")
            {
                width = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
                height = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
                return width > 0 && height > 0;
            }
            if (chunk == "VP8 " && data.Length >= 30 && data[23] == 0x9D && data[24] == 0x01 && data[25] == 0x2A)
            {
                width = (data[26] | (data[27] << 8)) & 0x3FFF;
                height = (data[28] | (data[29] << 8)) & 0x3FFF;
                return width > 0 && height > 0;
            }
            if (chunk == "VP8L" && data.Length >= 25 && data[20] == 0x2F)
            {
                uint bits = (uint)(data[21] | (data[22] << 8) | (data[23] << 16) | (data[24] << 24));
                width = (int)(bits & 0x3FFF) + 1;
                height = (int)((bits >> 14) & 0x3FFF) + 1;
                return width > 0 && height > 0;
            }
            return false;
        }

        private static byte[] EncodeGrayPixelsToBmp8(byte[] pixels, int width, int height)
        {
            if (width <= 0 || height <= 0) return Array.Empty<byte>();
            int rowStride = (width + 3) & ~3;
            long pixelDataLen = (long)rowStride * height;
            if (pixelDataLen > StudyVaultCaps.MaxImageStreamBytes) return Array.Empty<byte>();

            const int headerAndPalette = 54 + 1024;
            int fileSize = headerAndPalette + (int)pixelDataLen;
            byte[] bmp = new byte[fileSize];
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            WriteLeInt(bmp, 2, fileSize);
            WriteLeInt(bmp, 10, headerAndPalette);
            WriteLeInt(bmp, 14, 40);
            WriteLeInt(bmp, 18, width);
            WriteLeInt(bmp, 22, height);
            bmp[26] = 1;
            bmp[28] = 8;
            WriteLeInt(bmp, 34, (int)pixelDataLen);
            WriteLeInt(bmp, 46, 256);
            for (int c = 0; c < 256; c++)
            {
                int p = 54 + c * 4;
                bmp[p] = (byte)c; bmp[p + 1] = (byte)c; bmp[p + 2] = (byte)c; bmp[p + 3] = 0;
            }
            for (int y = 0; y < height; y++)
            {
                Buffer.BlockCopy(pixels, (height - 1 - y) * width, bmp, headerAndPalette + y * rowStride, width);
            }
            return bmp;
        }

        private static byte[] EncodeRawPixelsToBmp24(byte[] pixels, int width, int height, int channels)
        {
            if (width <= 0 || height <= 0 || (channels != 1 && channels != 3)) return Array.Empty<byte>();
            int rowStride = ((width * 3) + 3) & ~3;
            long pixelDataLen = (long)rowStride * height;
            if (pixelDataLen > StudyVaultCaps.MaxImageStreamBytes) return Array.Empty<byte>();

            int fileSize = 54 + (int)pixelDataLen;
            byte[] bmp = new byte[fileSize];
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            WriteLeInt(bmp, 2, fileSize);
            WriteLeInt(bmp, 10, 54);
            WriteLeInt(bmp, 14, 40);
            WriteLeInt(bmp, 18, width);
            WriteLeInt(bmp, 22, height);
            bmp[26] = 1; // planes
            bmp[28] = 24; // bpp
            WriteLeInt(bmp, 34, (int)pixelDataLen);

            for (int y = 0; y < height; y++)
            {
                int srcRow = (height - 1 - y) * width * channels;
                int dstRow = 54 + y * rowStride;
                for (int x = 0; x < width; x++)
                {
                    int si = srcRow + x * channels;
                    int di = dstRow + x * 3;
                    if (channels == 3)
                    {
                        bmp[di] = pixels[si + 2];     // B
                        bmp[di + 1] = pixels[si + 1]; // G
                        bmp[di + 2] = pixels[si];     // R
                    }
                    else
                    {
                        byte g = pixels[si];
                        bmp[di] = g; bmp[di + 1] = g; bmp[di + 2] = g;
                    }
                }
            }
            return bmp;
        }

        private static void WriteLeInt(byte[] dst, int offset, int value)
        {
            dst[offset] = (byte)(value & 0xFF);
            dst[offset + 1] = (byte)((value >> 8) & 0xFF);
            dst[offset + 2] = (byte)((value >> 16) & 0xFF);
            dst[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}
