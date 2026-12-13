using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Forwarding facade preserving all Studio UI builder entry points while delegating
    /// construction to focused builder modules under <c>UI/Builders/</c>.
    /// </summary>
    internal static class StudioUiBuilder
    {
        /// <summary>
        /// Builds the 16:9 Studio Frosted-Glass HUD, corner cards, pill docks, and Studio modals.
        /// </summary>
        public static void BuildStudioHud(Transform root, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioHudBuilder.BuildStudioHud(root, theme, view);

        /// <summary>
        /// Builds the Hybrid Wardrobe &amp; External .vrm Closet modal.
        /// </summary>
        internal static void BuildWardrobeModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioFeatureModalsBuilder.BuildWardrobeModal(parent, theme, view);

        /// <summary>
        /// Builds the Setup &amp; Health Wizard modal.
        /// </summary>
        internal static void BuildSetupWizardModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioFeatureModalsBuilder.BuildSetupWizardModal(parent, theme, view);

        /// <summary>
        /// Builds the Memory Mind Map modal.
        /// </summary>
        internal static void BuildMemoryMindMapModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioFeatureModalsBuilder.BuildMemoryMindMapModal(parent, theme, view);

        /// <summary>
        /// Builds the Local Tools (MCP) &amp; Briefings modal.
        /// </summary>
        internal static void BuildMcpBridgeModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioFeatureModalsBuilder.BuildMcpBridgeModal(parent, theme, view);

        /// <summary>
        /// Builds the Encrypted LAN QR Sync modal.
        /// </summary>
        internal static void BuildLanSyncModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioFeatureModalsBuilder.BuildLanSyncModal(parent, theme, view);

        /// <summary>
        /// Builds the Custom Dance Studio 16-beat sequencer modal.
        /// </summary>
        internal static void BuildDanceStudioModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioDanceAndCalibrationBuilder.BuildDanceStudioModal(parent, theme, view);

        /// <summary>
        /// Builds the Import Calibration Wizard modal.
        /// </summary>
        internal static void BuildImportCalibrationModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioDanceAndCalibrationBuilder.BuildImportCalibrationModal(parent, theme, view);

        internal static void BuildRosterAndGroupModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioRosterAndGroupBuilder.BuildRosterAndGroupModal(parent, theme, view);

        internal static void BuildWatchAlongAndRagModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioWatchAlongRagBuilder.BuildWatchAlongAndRagModal(parent, theme, view);

        internal static void BuildCreativeStudioModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view) =>
            StudioCreativeModeBuilder.BuildCreativeStudioModal(parent, theme, view);
    }
}
