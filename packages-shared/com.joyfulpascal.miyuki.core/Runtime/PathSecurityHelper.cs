using System;
using System.IO;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Shared filesystem path-safety helpers for rejecting UNC SMB paths, Windows device paths,
    /// and symbolic links / NTFS junctions across Desktop and Studio shared parsers.
    /// </summary>
    public static class PathSecurityHelper
    {
        public static bool IsUncOrDevicePath(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) return false;
            string trimmed = rawPath.Trim();
            if (trimmed.IndexOf('\0') >= 0) return true;
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
                trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.StartsWith(@"\?", StringComparison.Ordinal) ||
                trimmed.StartsWith(@"\/", StringComparison.Ordinal) ||
                trimmed.StartsWith(@"/\", StringComparison.Ordinal))
            {
                return true;
            }
            return false;
        }

        public static bool HasReparsePointInPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (IsUncOrDevicePath(path)) return true;

            try
            {
                string full = Path.GetFullPath(path.Trim());
                if (IsUncOrDevicePath(full)) return true;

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
            catch
            {
                return true;
            }
        }
    }
}
