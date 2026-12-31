namespace JoyfulPascal.Desktop.Core
{
    public readonly struct Win32DisplayStereoInfo
    {
        public readonly string DisplayName;
        public readonly bool IsLightField;
        public readonly bool IsSideBySide3D;

        public Win32DisplayStereoInfo(string displayName, bool isLightField, bool isSideBySide3D)
        {
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Standard 2D Monitor" : displayName;
            IsLightField = isLightField;
            IsSideBySide3D = isSideBySide3D;
        }

        public static Win32DisplayStereoInfo Standard2D() =>
            new Win32DisplayStereoInfo("Standard 2D Monitor", isLightField: false, isSideBySide3D: false);
    }

    /// <summary>
    /// Platform display capability probe for Roadmap #21 (F1) Head-Tracked 3D Desk Window
    /// &amp; Optional Light-Field Parallax. Implemented directly on <c>Win32WindowNativeAdapter</c>
    /// to preserve the strict 8-file Win32 P/Invoke boundary and asmdef isolation.
    /// </summary>
    public interface IWin32StereoDisplayProbe
    {
        Win32DisplayStereoInfo ProbeActiveDisplayStereoInfo();
    }
}
