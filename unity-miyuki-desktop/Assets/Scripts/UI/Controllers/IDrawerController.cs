using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Identifies the single mutually exclusive drawer or modal currently open in the UI.
    /// </summary>
    internal enum ActiveDrawer
    {
        None = 0,
        Chat = 1,
        Tasks = 2,
        Settings = 3,
        Clipboard = 4,
        Schedule = 5,
        Environment = 6,
        Playlist = 7,
        Wardrobe = 8,
        SetupWizard = 9,
        MemoryMindMap = 10,
        McpBridge = 11,
        LanSync = 12,
        DanceStudio = 13,
        ImportCalibration = 14,
        RosterAndGroup = 15,
        WatchAlongAndRag = 16,
        CreativeStudio = 17
    }

    /// <summary>
    /// Lifecycle contract for modular UI drawer/HUD controllers owned by <see cref="DesktopCompanionUi"/>.
    /// </summary>
    internal interface IDrawerController : IDisposable
    {
        /// <summary>
        /// Primary drawer or modal managed by this controller (<see cref="ActiveDrawer.None"/> for HUD-only controllers).
        /// </summary>
        ActiveDrawer DrawerKind { get; }

        /// <summary>
        /// Root GameObject of the primary drawer/panel managed by this controller.
        /// </summary>
        GameObject RootObject { get; }

        /// <summary>
        /// Binds widget listeners and event hooks against <paramref name="context"/>.
        /// </summary>
        void Bind(DesktopUiControllerContext context);

        /// <summary>
        /// Refreshes content and plays open choreography when the controller's drawer becomes active.
        /// </summary>
        void OnActivated();

        /// <summary>
        /// Synchronizes controls from current DTO/service state.
        /// </summary>
        void SyncFromState();

        /// <summary>
        /// Per-frame tick invoked by <see cref="DesktopCompanionUi.Tick"/>.
        /// </summary>
        void Tick(float dt);
    }

    /// <summary>
    /// Standardized lifecycle contract for modular UI section collaborators owned and disposed by
    /// <see cref="IDrawerController"/> implementations (or parent sections), keeping
    /// <see cref="DesktopCompanionUi"/>'s top-level drawer controller registry fixed at 15.
    /// </summary>
    internal interface IUiSectionController : IDisposable
    {
    }

    /// <summary>
    /// Helper notifying <see cref="Behavior.IdleAutonomyController"/> while the user focuses or types in a UI input.
    /// </summary>
    internal sealed class TypingFocusRelay : MonoBehaviour, ISelectHandler, IDeselectHandler
    {
        public Action<bool> OnTypingFocusChanged;

        public void OnSelect(BaseEventData eventData) => OnTypingFocusChanged?.Invoke(true);
        public void OnDeselect(BaseEventData eventData) => OnTypingFocusChanged?.Invoke(false);
    }
}
