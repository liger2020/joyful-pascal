using System;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Windows HKCU\Software\Microsoft\Windows\CurrentVersion\Run registry adapter using advapi32.dll P/Invoke
    /// in standalone Windows builds and a safe no-op stub in the Unity Editor and tests.
    /// </summary>
    public sealed class Win32StartupRegistryAdapter : IStartupRegistryAdapter
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private static readonly IntPtr HkeyCurrentUser = new IntPtr(unchecked((int)0x80000001));
        private const uint KeyQueryValue = 0x0001u;
        private const uint KeySetValue = 0x0002u;
        private const uint RegSz = 1u;
        private const int ErrorSuccess = 0;
        private const int ErrorFileNotFound = 2;

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegOpenKeyExW(
            IntPtr hKey,
            string lpSubKey,
            uint ulOptions,
            uint samDesired,
            out IntPtr phkResult);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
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

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegQueryValueExW(
            IntPtr hKey,
            string lpValueName,
            IntPtr lpReserved,
            out uint lpType,
            byte[] lpData,
            ref uint lpcbData);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegSetValueExW(
            IntPtr hKey,
            string lpValueName,
            uint reserved,
            uint dwType,
            byte[] lpData,
            uint cbData);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegDeleteValueW(IntPtr hKey, string lpValueName);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("advapi32.dll")]
        private static extern int RegCloseKey(IntPtr hKey);

        public bool TryGetRunValue(string valueName, out string value)
        {
            value = null;
            IntPtr hKey = IntPtr.Zero;
            try
            {
                if (RegOpenKeyExW(HkeyCurrentUser, StartupRegistryConstants.RegistryRunSubKey, 0u, KeyQueryValue, out hKey) != ErrorSuccess)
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
                        StartupRegistryConstants.RegistryRunSubKey,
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
                int openRc = RegOpenKeyExW(HkeyCurrentUser, StartupRegistryConstants.RegistryRunSubKey, 0u, KeySetValue, out hKey);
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
#else
        public bool TryGetRunValue(string valueName, out string value)
        {
            value = null;
            return false;
        }

        public bool SetRunValue(string valueName, string value)
        {
            return false;
        }

        public bool DeleteRunValue(string valueName)
        {
            return true;
        }
#endif
    }
}
