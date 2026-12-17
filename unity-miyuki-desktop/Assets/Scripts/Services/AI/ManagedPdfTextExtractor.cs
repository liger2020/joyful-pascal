using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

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

        public static bool TryExtractText(string filePath, out string extractedText, out string error)
        {
            extractedText = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) { error = "PDF file does not exist."; return false; }
            if (HasReparsePointInPath(filePath)) { error = "Refused reparse point PDF."; return false; }
            var info = new FileInfo(filePath);
            if (info.Length <= 0) { error = "PDF file is empty."; return false; }
            if (info.Length > MaxPdfBytes) { error = $"PDF size ({info.Length} bytes) exceeds 16 MB limit."; return false; }
            return TryExtractText(File.ReadAllBytes(filePath), out extractedText, out error);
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
    }
}
