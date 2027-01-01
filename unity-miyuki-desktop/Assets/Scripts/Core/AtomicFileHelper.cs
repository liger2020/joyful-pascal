using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Shared crash-safe atomic file I/O, temp-file cleanup, and SHA-256 hex digest helpers
    /// for Desktop runtime storage and services.
    /// </summary>
    public static class AtomicFileHelper
    {
        public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        /// <summary>
        /// Writes <paramref name="bytes"/> to a unique sibling temp file and atomically swaps it
        /// into <paramref name="targetPath"/> via <see cref="File.Replace(string, string, string, bool)"/>
        /// or <see cref="File.Move(string, string)"/> with transient Windows AV/lock retry.
        /// </summary>
        public static void WriteAllBytesAtomic(
            string targetPath,
            byte[] bytes,
            bool writeThrough = true,
            int maxReplaceAttempts = 5,
            int retryBaseDelayMs = 10,
            string tempSuffix = ".tmp.",
            Action<string> preSwapGuard = null)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("Target path cannot be null or empty.", nameof(targetPath));
            }

            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            byte[] payload = bytes ?? Array.Empty<byte>();
            string suffix = string.IsNullOrEmpty(tempSuffix) ? ".tmp." : tempSuffix;
            string tempPath = targetPath + suffix + Guid.NewGuid().ToString("N");
            try
            {
                if (writeThrough)
                {
                    using (var fs = new FileStream(
                        tempPath,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        4096,
                        FileOptions.WriteThrough))
                    {
                        if (payload.Length > 0)
                        {
                            fs.Write(payload, 0, payload.Length);
                        }
                        fs.Flush(flushToDisk: true);
                    }
                }
                else
                {
                    File.WriteAllBytes(tempPath, payload);
                }

                ReplaceOrMoveAtomic(
                    tempPath,
                    targetPath,
                    backupPath: null,
                    maxAttempts: maxReplaceAttempts,
                    retryBaseDelayMs: retryBaseDelayMs,
                    preSwapGuard: preSwapGuard);
            }
            finally
            {
                TryDeleteTempFile(tempPath, nameof(AtomicFileHelper));
            }
        }

        /// <summary>
        /// Encodes <paramref name="text"/> (defaulting to UTF-8 without BOM) and writes it atomically
        /// to <paramref name="targetPath"/>.
        /// </summary>
        public static void WriteAllTextAtomic(
            string targetPath,
            string text,
            Encoding encoding = null,
            bool writeThrough = false,
            int maxReplaceAttempts = 5,
            int retryBaseDelayMs = 10,
            string tempSuffix = ".tmp.",
            Action<string> preSwapGuard = null)
        {
            Encoding enc = encoding ?? Utf8NoBom;
            byte[] bytes = enc.GetBytes(text ?? string.Empty);
            WriteAllBytesAtomic(
                targetPath,
                bytes,
                writeThrough: writeThrough,
                maxReplaceAttempts: maxReplaceAttempts,
                retryBaseDelayMs: retryBaseDelayMs,
                tempSuffix: tempSuffix,
                preSwapGuard: preSwapGuard);
        }

        /// <summary>
        /// Atomically replaces <paramref name="targetPath"/> with <paramref name="tempPath"/> when
        /// the target already exists, or moves <paramref name="tempPath"/> into place otherwise,
        /// retrying transient <see cref="IOException"/> / <see cref="UnauthorizedAccessException"/> locks.
        /// </summary>
        public static void ReplaceOrMoveAtomic(
            string tempPath,
            string targetPath,
            string backupPath = null,
            int maxAttempts = 5,
            int retryBaseDelayMs = 10,
            Action<string> preSwapGuard = null)
        {
            if (string.IsNullOrWhiteSpace(tempPath))
            {
                throw new ArgumentException("Temp path cannot be null or empty.", nameof(tempPath));
            }
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("Target path cannot be null or empty.", nameof(targetPath));
            }

            int attempts = Math.Max(1, maxAttempts);
            int delayBase = Math.Max(0, retryBaseDelayMs);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    preSwapGuard?.Invoke(targetPath);
                    if (File.Exists(targetPath))
                    {
                        File.Replace(tempPath, targetPath, destinationBackupFileName: backupPath, ignoreMetadataErrors: true);
                    }
                    else
                    {
                        File.Move(tempPath, targetPath);
                    }
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < attempts)
                {
                    if (delayBase > 0)
                    {
                        Thread.Sleep(delayBase * attempt);
                    }
                }
            }
        }

        /// <summary>
        /// Best-effort deletion of a temporary or orphaned file, logging a structured warning if locked.
        /// </summary>
        public static void TryDeleteTempFile(string path, string logTag = null)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                string tag = string.IsNullOrWhiteSpace(logTag) ? nameof(AtomicFileHelper) : logTag;
                Debug.LogWarning($"[{tag}] Cleanup skipped for '{Path.GetFileName(path)}': {ex.Message}");
            }
        }

        /// <summary>
        /// Computes the lowercase 64-character SHA-256 hex digest of <paramref name="data"/>.
        /// </summary>
        public static string ComputeSha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return ToLowerHex(sha.ComputeHash(data ?? Array.Empty<byte>()));
            }
        }

        /// <summary>
        /// Computes the lowercase 64-character SHA-256 hex digest of UTF-8 encoded <paramref name="text"/>.
        /// </summary>
        public static string ComputeSha256Hex(string text)
        {
            return ComputeSha256Hex(Encoding.UTF8.GetBytes(text ?? string.Empty));
        }

        /// <summary>
        /// Streams a file and computes its lowercase 64-character SHA-256 hex digest.
        /// </summary>
        public static string ComputeFileSha256Hex(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return ToLowerHex(sha.ComputeHash(fs));
            }
        }

        /// <summary>
        /// Encodes bytes as lowercase hexadecimal using invariant culture.
        /// </summary>
        public static string ToLowerHex(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return string.Empty;
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}
