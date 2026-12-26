using System;
using System.IO;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Result of validating a candidate .vrm file prior to atomic copy and runtime import.
    /// </summary>
    public readonly struct VrmValidationResult
    {
        public readonly bool IsValid;
        public readonly string ErrorMessage;

        public VrmValidationResult(bool isValid, string errorMessage = null)
        {
            IsValid = isValid;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public static VrmValidationResult Valid() => new VrmValidationResult(true);
        public static VrmValidationResult Invalid(string message) => new VrmValidationResult(false, message);
    }

    /// <summary>
    /// Pure C# validator for VRM 0.x/1.0 binary files before UniVRM loading.
    /// Enforces UNC/device/reparse/traversal rejection before File.Exists, 100 MB size bounds,
    /// and single-read GLB chunk + JSON AST external-URI validation via ModularGlbValidator.
    /// </summary>
    public static class VrmModelValidator
    {
        public const long MaxVrmFileSizeBytes = 100L * 1024L * 1024L;
        public const uint GltfBinaryMagic = 0x46546C67u; // "glTF" little-endian

        /// <summary>
        /// Validates that <paramref name="filePath"/> points to a safe, size-bounded .vrm GLB file
        /// free of UNC/device/reparse paths and external glTF URI references.
        /// </summary>
        public static VrmValidationResult ValidateFile(string filePath)
        {
            return ValidateFileAndReadBytes(filePath, out _);
        }

        /// <summary>
        /// Validates a .vrm path and reads its bytes once so callers can parse or stage directly
        /// from the validated byte[] without a check-to-use TOCTOU window.
        /// </summary>
        public static VrmValidationResult ValidateFileAndReadBytes(string filePath, out byte[] validatedBytes)
        {
            validatedBytes = null;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return VrmValidationResult.Invalid("VRM file path is empty.");
            }

            string trimmed = filePath.Trim();
            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                return VrmValidationResult.Invalid("Path traversal ('..') is blocked for VRM files.");
            }

            if (PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                return VrmValidationResult.Invalid("UNC and Windows device paths are blocked for VRM files.");
            }

            string ext = Path.GetExtension(trimmed);
            if (!string.Equals(ext, ".vrm", StringComparison.OrdinalIgnoreCase))
            {
                return VrmValidationResult.Invalid($"Unsupported extension '{ext}'. Only .vrm files are supported.");
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                return VrmValidationResult.Invalid($"Invalid VRM file path: {ex.Message}");
            }

            if (PathSecurityHelper.HasReparsePointInPath(fullPath))
            {
                return VrmValidationResult.Invalid("Symbolic links and NTFS junctions are blocked for VRM files.");
            }

            if (!File.Exists(fullPath))
            {
                return VrmValidationResult.Invalid($"VRM file does not exist: {fullPath}");
            }

            try
            {
                var info = new FileInfo(fullPath);
                VrmValidationResult sizeCheck = ValidateSize(info.Length);
                if (!sizeCheck.IsValid)
                {
                    return sizeCheck;
                }

                byte[] bytes = File.ReadAllBytes(fullPath);
                VrmValidationResult byteSizeCheck = ValidateSize(bytes.Length);
                if (!byteSizeCheck.IsValid)
                {
                    return byteSizeCheck;
                }

                VrmValidationResult payloadCheck = ValidateBytes(bytes);
                if (!payloadCheck.IsValid)
                {
                    return payloadCheck;
                }

                validatedBytes = bytes;
                return VrmValidationResult.Valid();
            }
            catch (Exception ex)
            {
                return VrmValidationResult.Invalid($"Failed to inspect VRM file: {ex.Message}");
            }
        }

        /// <summary>
        /// Validates VRM binary GLB chunks and JSON AST (blocking external glTF URIs and malformed headers).
        /// </summary>
        public static VrmValidationResult ValidateBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length <= 4)
            {
                return VrmValidationResult.Invalid($"VRM file is too small ({bytes?.Length ?? 0} bytes).");
            }

            uint magic = (uint)(bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24));
            if (magic != GltfBinaryMagic)
            {
                return VrmValidationResult.Invalid($"Invalid VRM magic header 0x{magic:X8}; expected glTF binary 0x{GltfBinaryMagic:X8}.");
            }

            if (bytes.Length < ModularGlbValidator.GlbHeaderBytes + ModularGlbValidator.ChunkHeaderBytes)
            {
                return VrmValidationResult.Invalid($"VRM file is too small / truncated ({bytes.Length} bytes).");
            }

            ModularGlbValidationResult glb = ModularGlbValidator.ValidateBytes(bytes, (int)MaxVrmFileSizeBytes, "VRM");
            if (!glb.IsValid)
            {
                return VrmValidationResult.Invalid(glb.ErrorMessage);
            }

            return VrmValidationResult.Valid();
        }

        /// <summary>
        /// Validates file size bounds (> 4 bytes and <= 100 MB).
        /// </summary>
        public static VrmValidationResult ValidateSize(long byteLength)
        {
            if (byteLength <= 4L)
            {
                return VrmValidationResult.Invalid($"VRM file is too small ({byteLength} bytes).");
            }

            if (byteLength > MaxVrmFileSizeBytes)
            {
                return VrmValidationResult.Invalid($"VRM file exceeds maximum allowed size of {MaxVrmFileSizeBytes} bytes.");
            }

            return VrmValidationResult.Valid();
        }
    }
}
