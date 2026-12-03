using System;
using System.IO;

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
    /// </summary>
    public static class VrmModelValidator
    {
        public const long MaxVrmFileSizeBytes = 100L * 1024L * 1024L;
        public const uint GltfBinaryMagic = 0x46546C67u; // "glTF" little-endian

        /// <summary>
        /// Validates that <paramref name="filePath"/> points to a readable, size-bounded .vrm file
        /// beginning with the binary glTF magic header.
        /// </summary>
        public static VrmValidationResult ValidateFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return VrmValidationResult.Invalid("VRM file path is empty.");
            }

            string ext = Path.GetExtension(filePath);
            if (!string.Equals(ext, ".vrm", StringComparison.OrdinalIgnoreCase))
            {
                return VrmValidationResult.Invalid($"Unsupported extension '{ext}'. Only .vrm files are supported.");
            }

            if (!File.Exists(filePath))
            {
                return VrmValidationResult.Invalid($"VRM file does not exist: {filePath}");
            }

            try
            {
                var info = new FileInfo(filePath);
                VrmValidationResult sizeCheck = ValidateSize(info.Length);
                if (!sizeCheck.IsValid)
                {
                    return sizeCheck;
                }

                byte[] header = new byte[4];
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int read = fs.Read(header, 0, 4);
                    if (read < 4)
                    {
                        return VrmValidationResult.Invalid("VRM file is truncated (fewer than 4 bytes).");
                    }
                }

                uint magic = (uint)(header[0] | (header[1] << 8) | (header[2] << 16) | (header[3] << 24));
                if (magic != GltfBinaryMagic)
                {
                    return VrmValidationResult.Invalid($"Invalid VRM magic header 0x{magic:X8}; expected glTF binary 0x{GltfBinaryMagic:X8}.");
                }

                return VrmValidationResult.Valid();
            }
            catch (Exception ex)
            {
                return VrmValidationResult.Invalid($"Failed to inspect VRM file: {ex.Message}");
            }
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
