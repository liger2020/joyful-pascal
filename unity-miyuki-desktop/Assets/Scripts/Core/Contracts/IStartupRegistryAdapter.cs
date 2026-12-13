namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Shared Windows HKCU Run registry constants accessible to both Core/Platform.Win32 and Services.
    /// </summary>
    public static class StartupRegistryConstants
    {
        public const string RegistryRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RegistryRunValueName = "MiyukiDesktopCompanion";
    }

    /// <summary>
    /// Abstracts Windows HKCU Run-key access so Editor and automated tests never touch the OS registry.
    /// </summary>
    public interface IStartupRegistryAdapter
    {
        bool TryGetRunValue(string valueName, out string value);
        bool SetRunValue(string valueName, string value);
        bool DeleteRunValue(string valueName);
    }

    /// <summary>
    /// Safe no-op startup registry adapter used in the Unity Editor and headless tests.
    /// </summary>
    public sealed class NullStartupRegistryAdapter : IStartupRegistryAdapter
    {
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
    }
}
