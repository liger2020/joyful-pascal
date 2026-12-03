using System;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Manages opt-in Windows auto-start registration strictly under
    /// HKCU\Software\Microsoft\Windows\CurrentVersion\Run for "MiyukiDesktopCompanion".
    /// Off by default; never touches the Windows Registry in the Editor or tests.
    /// </summary>
    public sealed class WindowsStartupManager
    {
        public const string RegistryRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RegistryRunValueName = "MiyukiDesktopCompanion";

        private readonly IStartupRegistryAdapter _adapter;

        public WindowsStartupManager(IStartupRegistryAdapter adapter = null)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            _adapter = adapter ?? new Win32StartupRegistryAdapter();
#else
            _adapter = adapter ?? new NullStartupRegistryAdapter();
#endif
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

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private sealed class Win32StartupRegistryAdapter : IStartupRegistryAdapter
        {
            private static readonly IntPtr HkeyCurrentUser = new IntPtr(unchecked((int)0x80000001));
            private const uint KeyQueryValue = 0x0001u;
            private const uint KeySetValue = 0x0002u;
            private const uint RegSz = 1u;
            private const int ErrorSuccess = 0;
            private const int ErrorFileNotFound = 2;

            [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
            private static extern int RegOpenKeyExW(
                IntPtr hKey,
                string lpSubKey,
                uint ulOptions,
                uint samDesired,
                out IntPtr phkResult);

            [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
            private static extern int RegCreateKeyExW(
                IntPtr hKey,
                string lpSubKey,
                uint reserved,
                string lpClass,
                uint dwOptions,
                uint samDesired,
                IntPtr lpSecurityAttributes,
                out IntPtr phkResult,
                out uint lpdwDisposition);

            [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
            private static extern int RegQueryValueExW(
                IntPtr hKey,
                string lpValueName,
                IntPtr lpReserved,
                out uint lpType,
                byte[] lpData,
                ref uint lpcbData);

            [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
            private static extern int RegSetValueExW(
                IntPtr hKey,
                string lpValueName,
                uint reserved,
                uint dwType,
                byte[] lpData,
                uint cbData);

            [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
            private static extern int RegDeleteValueW(IntPtr hKey, string lpValueName);

            [DllImport("advapi32.dll")]
            private static extern int RegCloseKey(IntPtr hKey);

            public bool TryGetRunValue(string valueName, out string value)
            {
                value = null;
                IntPtr hKey = IntPtr.Zero;
                try
                {
                    if (RegOpenKeyExW(HkeyCurrentUser, RegistryRunSubKey, 0u, KeyQueryValue, out hKey) != ErrorSuccess)
                    {
                        return false;
                    }

                    uint cbData = 0u;
                    if (RegQueryValueExW(hKey, valueName, IntPtr.Zero, out uint type, null, ref cbData) != ErrorSuccess ||
                        type != RegSz || cbData < 2u || cbData > 16384u)
                    {
                        return false;
                    }

                    byte[] buffer = new byte[cbData];
                    if (RegQueryValueExW(hKey, valueName, IntPtr.Zero, out type, buffer, ref cbData) != ErrorSuccess ||
                        type != RegSz)
                    {
                        return false;
                    }

                    value = Encoding.Unicode.GetString(buffer, 0, (int)cbData).TrimEnd('\0');
                    return !string.IsNullOrWhiteSpace(value);
                }
                finally
                {
                    if (hKey != IntPtr.Zero) RegCloseKey(hKey);
                }
            }

            public bool SetRunValue(string valueName, string value)
            {
                if (string.IsNullOrEmpty(value)) return false;

                IntPtr hKey = IntPtr.Zero;
                try
                {
                    if (RegCreateKeyExW(
                            HkeyCurrentUser,
                            RegistryRunSubKey,
                            0u,
                            null,
                            0u,
                            KeySetValue,
                            IntPtr.Zero,
                            out hKey,
                            out _) != ErrorSuccess)
                    {
                        return false;
                    }

                    byte[] data = Encoding.Unicode.GetBytes(value + "\0");
                    return RegSetValueExW(hKey, valueName, 0u, RegSz, data, (uint)data.Length) == ErrorSuccess;
                }
                finally
                {
                    if (hKey != IntPtr.Zero) RegCloseKey(hKey);
                }
            }

            public bool DeleteRunValue(string valueName)
            {
                IntPtr hKey = IntPtr.Zero;
                try
                {
                    int openRc = RegOpenKeyExW(HkeyCurrentUser, RegistryRunSubKey, 0u, KeySetValue, out hKey);
                    if (openRc == ErrorFileNotFound)
                    {
                        return true;
                    }
                    if (openRc != ErrorSuccess)
                    {
                        return false;
                    }

                    int delRc = RegDeleteValueW(hKey, valueName);
                    return delRc == ErrorSuccess || delRc == ErrorFileNotFound;
                }
                finally
                {
                    if (hKey != IntPtr.Zero) RegCloseKey(hKey);
                }
            }
        }
#endif
    }
}
