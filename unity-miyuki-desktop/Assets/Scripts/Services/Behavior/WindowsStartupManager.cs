using System;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Manages opt-in Windows auto-start registration strictly under
    /// HKCU\Software\Microsoft\Windows\CurrentVersion\Run for "MiyukiDesktopCompanion".
    /// Off by default; never touches the Windows Registry in the Editor or tests.
    /// </summary>
    public sealed class WindowsStartupManager
    {
        public const string RegistryRunSubKey = StartupRegistryConstants.RegistryRunSubKey;
        public const string RegistryRunValueName = StartupRegistryConstants.RegistryRunValueName;

        private readonly IStartupRegistryAdapter _adapter;

        public WindowsStartupManager(IStartupRegistryAdapter adapter = null)
        {
            _adapter = adapter ?? new NullStartupRegistryAdapter();
        }

        /// <summary>
        /// Returns true only when the HKCU Run entry for MiyukiDesktopCompanion is registered and non-empty.
        /// </summary>
        public bool IsStartupEnabled()
        {
            return _adapter.TryGetRunValue(RegistryRunValueName, out string value) &&
                   !string.IsNullOrWhiteSpace(value);
        }

        /// <summary>
        /// Registers a quoted executable path in HKCU Run when <paramref name="enabled"/> is true,
        /// or deletes the entry when false. Rejects blank or malformed paths.
        /// </summary>
        public bool SetStartupEnabled(bool enabled, string executablePath)
        {
            if (!enabled)
            {
                return _adapter.DeleteRunValue(RegistryRunValueName);
            }

            if (!TryFormatQuotedExecutablePath(executablePath, out string quotedPath))
            {
                return false;
            }

            return _adapter.SetRunValue(RegistryRunValueName, quotedPath);
        }

        private static bool TryFormatQuotedExecutablePath(string rawPath, out string quotedPath)
        {
            quotedPath = null;
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                return false;
            }

            string trimmed = rawPath.Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"')
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2).Trim();
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                return false;
            }

            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if (ch < 0x20 || ch == 0x7F || ch == '"')
                {
                    return false;
                }
            }

            quotedPath = $"\"{trimmed}\"";
            return true;
        }
    }
}
