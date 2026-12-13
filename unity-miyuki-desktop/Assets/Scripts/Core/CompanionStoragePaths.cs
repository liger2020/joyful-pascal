using System;
using System.IO;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Canonical default local storage root (%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\)
    /// shared across Core, Services, and Platform.Win32 without cross-layer dependencies.
    /// </summary>
    public static class CompanionStoragePaths
    {
        public static string GetDefaultStorageDirectory()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "JoyfulPascal", "MiyukiDesktop");
        }
    }
}
