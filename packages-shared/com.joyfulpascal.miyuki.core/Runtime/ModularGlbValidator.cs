using System;
using System.IO;
using System.Text;
using UniJSON;

namespace JoyfulPascal.Miyuki.Core
{
    public readonly struct ModularGlbValidationResult
    {
        public readonly bool IsValid;
        public readonly string ErrorMessage;
        public readonly long FileLengthBytes;
        public readonly string NormalizedPath;

        public ModularGlbValidationResult(bool isValid, string errorMessage, long fileLengthBytes, string normalizedPath = "")
        {
            IsValid = isValid;
            ErrorMessage = errorMessage ?? string.Empty;
            FileLengthBytes = fileLengthBytes;
            NormalizedPath = normalizedPath ?? string.Empty;
        }

        public static ModularGlbValidationResult Fail(string error, long length = 0L) =>
            new ModularGlbValidationResult(false, error, length, string.Empty);

        public static ModularGlbValidationResult Ok(long length, string normalizedPath = "") =>
            new ModularGlbValidationResult(true, string.Empty, length, normalizedPath);
    }

    /// <summary>
    /// Validates modular glTF 2.0 (.glb) accessory files and byte payloads before UniGLTF import.
    /// Rejects UNC/device/reparse/traversal paths, oversize payloads (&gt; 16 MB), malformed GLB chunks,
    /// malformed JSON, and external URI references (including RFC 8259 Unicode-escaped keys and
    /// uppercase DATA: prefixes that bypass UniGLTF's lowercase data: check).
    /// </summary>
    public static class ModularGlbValidator
    {
        public const int MaxGlbFileBytes = 16 * 1024 * 1024;
        public const uint GlbMagic = 0x46546C67u;        // "glTF" little-endian
        public const uint GlbVersion2 = 2u;
        public const uint ChunkTypeJson = 0x4E4F534Au;   // "JSON"
        public const uint ChunkTypeBin = 0x004E4942u;    // "BIN\0"
        public const int GlbHeaderBytes = 12;
        public const int ChunkHeaderBytes = 8;
        private const int MaxJsonTraversalDepth = 64;

        public static ModularGlbValidationResult ValidateFile(string rawPath)
        {
            return ValidateFileAndReadBytes(rawPath, out _);
        }

        /// <summary>
        /// Validates a modular .glb file path and reads its bytes once to eliminate TOCTOU and redundant allocations.
        /// </summary>
        public static ModularGlbValidationResult ValidateFileAndReadBytes(string rawPath, out byte[] bytes)
        {
            bytes = null;
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                return ModularGlbValidationResult.Fail("Modular accessory path is empty.");
            }

            string trimmed = rawPath.Trim();
            if (trimmed.Contains(".."))
            {
                return ModularGlbValidationResult.Fail("Path traversal ('..') is not allowed for modular accessories.");
            }

            if (PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                return ModularGlbValidationResult.Fail("UNC and device paths are blocked for modular accessories.");
            }

            string ext = Path.GetExtension(trimmed);
            if (!string.Equals(ext, ".glb", StringComparison.OrdinalIgnoreCase))
            {
                return ModularGlbValidationResult.Fail($"Unsupported modular accessory extension '{ext}'. Only .glb files are allowed.");
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                return ModularGlbValidationResult.Fail($"Invalid accessory path: {ex.Message}");
            }

            if (PathSecurityHelper.HasReparsePointInPath(fullPath))
            {
                return ModularGlbValidationResult.Fail("Symbolic links and NTFS junctions are blocked for modular accessories.");
            }

            if (!File.Exists(fullPath))
            {
                return ModularGlbValidationResult.Fail("Modular accessory .glb file does not exist.");
            }

            try
            {
                var info = new FileInfo(fullPath);
                if (info.Length < GlbHeaderBytes + ChunkHeaderBytes)
                {
                    return ModularGlbValidationResult.Fail("Modular .glb file is truncated.", info.Length);
                }

                if (info.Length > MaxGlbFileBytes)
                {
                    return ModularGlbValidationResult.Fail(
                        $"Modular .glb file ({info.Length} bytes) exceeds maximum allowed size ({MaxGlbFileBytes} bytes).",
                        info.Length);
                }

                byte[] loadedBytes = File.ReadAllBytes(fullPath);
                ModularGlbValidationResult payloadResult = ValidateBytes(loadedBytes);
                if (!payloadResult.IsValid)
                {
                    return payloadResult;
                }

                bytes = loadedBytes;
                return ModularGlbValidationResult.Ok(loadedBytes.Length, fullPath);
            }
            catch (Exception ex)
            {
                return ModularGlbValidationResult.Fail($"Failed to read modular .glb file: {ex.Message}");
            }
        }

        public static ModularGlbValidationResult ValidateBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < GlbHeaderBytes + ChunkHeaderBytes)
            {
                return ModularGlbValidationResult.Fail("GLB payload is empty or shorter than header.", bytes?.Length ?? 0);
            }

            if (bytes.Length > MaxGlbFileBytes)
            {
                return ModularGlbValidationResult.Fail(
                    $"GLB payload ({bytes.Length} bytes) exceeds 16 MB security cap.",
                    bytes.Length);
            }

            uint magic = ReadUInt32LE(bytes, 0);
            if (magic != GlbMagic)
            {
                return ModularGlbValidationResult.Fail($"Invalid GLB magic 0x{magic:X8} (expected 0x{GlbMagic:X8}).", bytes.Length);
            }

            uint version = ReadUInt32LE(bytes, 4);
            if (version != GlbVersion2)
            {
                return ModularGlbValidationResult.Fail($"Unsupported GLB version {version} (expected 2).", bytes.Length);
            }

            uint declaredLength = ReadUInt32LE(bytes, 8);
            if (declaredLength < GlbHeaderBytes + ChunkHeaderBytes || declaredLength > (uint)bytes.Length)
            {
                return ModularGlbValidationResult.Fail(
                    $"GLB declared length {declaredLength} is out of bounds for payload size {bytes.Length}.",
                    bytes.Length);
            }

            int offset = GlbHeaderBytes;
            bool sawJsonChunk = false;
            int chunkIndex = 0;

            while (offset < (int)declaredLength)
            {
                if (offset + ChunkHeaderBytes > (int)declaredLength)
                {
                    return ModularGlbValidationResult.Fail("GLB chunk header is truncated.", bytes.Length);
                }

                uint chunkLength = ReadUInt32LE(bytes, offset);
                uint chunkType = ReadUInt32LE(bytes, offset + 4);
                offset += ChunkHeaderBytes;

                if ((chunkLength & 3u) != 0u)
                {
                    return ModularGlbValidationResult.Fail("GLB chunk length is not 4-byte aligned.", bytes.Length);
                }

                if (chunkLength > (uint)(declaredLength - offset))
                {
                    return ModularGlbValidationResult.Fail("GLB chunk extends beyond declared file length.", bytes.Length);
                }

                if (chunkIndex == 0)
                {
                    if (chunkType != ChunkTypeJson)
                    {
                        return ModularGlbValidationResult.Fail("First GLB chunk must be JSON.", bytes.Length);
                    }
                    sawJsonChunk = true;

                    string jsonText = Encoding.UTF8.GetString(bytes, offset, (int)chunkLength).TrimEnd('\0', ' ', '\t', '\r', '\n');
                    if (!ValidateJsonChunkAst(jsonText, out string uriError))
                    {
                        return ModularGlbValidationResult.Fail(uriError, bytes.Length);
                    }
                }
                else if (chunkType == ChunkTypeJson)
                {
                    return ModularGlbValidationResult.Fail("Duplicate JSON chunk in GLB payload.", bytes.Length);
                }

                offset += (int)chunkLength;
                chunkIndex++;
            }

            if (!sawJsonChunk)
            {
                return ModularGlbValidationResult.Fail("GLB payload is missing its required JSON chunk.", bytes.Length);
            }

            return ModularGlbValidationResult.Ok(bytes.Length);
        }

        private static bool ValidateJsonChunkAst(string jsonText, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                error = "GLB JSON chunk is empty.";
                return false;
            }

            JsonNode root;
            try
            {
                root = JsonParser.Parse(jsonText);
            }
            catch (Exception ex)
            {
                error = $"GLB JSON chunk failed to parse: {ex.Message}";
                return false;
            }

            if (!root.IsMap())
            {
                error = "GLB JSON chunk root must be a JSON object.";
                return false;
            }

            return ValidateNodeRecursive(root, depth: 0, out error);
        }

        private static bool ValidateNodeRecursive(JsonNode node, int depth, out string error)
        {
            error = string.Empty;
            if (depth > MaxJsonTraversalDepth)
            {
                error = "GLB JSON nesting depth exceeds security limit.";
                return false;
            }

            if (node.IsMap())
            {
                foreach (var kv in node.ObjectItems())
                {
                    string key = kv.Key.IsString() ? (kv.Key.GetString() ?? string.Empty) : string.Empty;
                    if (string.Equals(key, "uri", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!kv.Value.IsString())
                        {
                            error = "Non-string glTF uri field is forbidden.";
                            return false;
                        }
                        string uri = (kv.Value.GetString() ?? string.Empty).Trim();
                        if (uri.Length > 0)
                        {
                            // Strictly match UniGLTF GltfData.GetBytesFromUri lowercase "data:" check + payload delimiter
                            if (!uri.StartsWith("data:", StringComparison.Ordinal) || uri.IndexOf(',') < 0)
                            {
                                error = $"External or non-lowercase-data glTF URI '{uri}' is forbidden; modular .glb accessories must be self-contained.";
                                return false;
                            }
                        }
                    }

                    if (!ValidateNodeRecursive(kv.Value, depth + 1, out error))
                    {
                        return false;
                    }
                }
            }
            else if (node.IsArray())
            {
                foreach (var item in node.ArrayItems())
                {
                    if (!ValidateNodeRecursive(item, depth + 1, out error))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static uint ReadUInt32LE(byte[] data, int offset)
        {
            return (uint)data[offset] |
                   ((uint)data[offset + 1] << 8) |
                   ((uint)data[offset + 2] << 16) |
                   ((uint)data[offset + 3] << 24);
        }
    }
}
