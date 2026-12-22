using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Per-avatar runtime dependency context enabling multiple independent avatars to coexist
    /// without hot-path singleton lookups or cross-avatar global shader/lighting interference.
    /// </summary>
    public sealed class MiyukiAvatarContext
    {
        public string AvatarId { get; set; }
        public bool IsPrimaryAvatar { get; set; } = true;

        public GameObject AvatarRoot { get; set; }
        public Animator Animator { get; set; }
        public Vrm10Instance Vrm10Instance { get; set; }
        public MonoBehaviour BridgeBehaviour { get; set; }

        public IMiyukiAvatarPoseHost PoseHost { get; set; }
        public IMiyukiActivityBridgeHost ActivityBridgeHost { get; set; }
        public IMiyukiWardrobeBridgeHost WardrobeBridgeHost { get; set; }

        public MiyukiAvatarPoseCompositor PoseCompositor { get; set; }
        public MiyukiFacialExpressionController ExpressionController { get; set; }
        public MiyukiTactilePlayController TactilePlayController { get; set; }
        public MiyukiCursorToyController CursorToyController { get; set; }
        public MiyukiInteractivePropController InteractivePropController { get; set; }
        public MiyukiClickableRoomObjectController ClickableRoomObjectController { get; set; }
        public MiyukiRoomNavigationController RoomNavigationController { get; set; }
        public MiyukiRhythmCheerController RhythmCheerController { get; set; }
        public MiyukiHandPosePresentationController HandPoseController { get; set; }
        public MiyukiIkController IkController { get; set; }
        public MiyukiActivityController ActivityController { get; set; }
        public MiyukiDanceController DanceController { get; set; }
        public GroupDanceDirector GroupDanceDirector { get; set; }
        public MiyukiWardrobeController WardrobeController { get; set; }
        public MiyukiContactShadow ContactShadow { get; set; }

        public Camera MainCamera { get; set; }
        public MiyukiBackdropController BackdropController { get; set; }
        public MiyukiEnvironmentDirector EnvironmentDirector { get; set; }
        public MiyukiCameraDirector CameraDirector { get; set; }
        public MiyukiIblProbeController IblProbeController { get; set; }
        public IMiyukiUrpRig UrpSetup { get; set; }
        public Volume StudioVolume { get; set; }

        public static bool CanWriteGlobals(MiyukiAvatarContext context) => context == null || context.IsPrimaryAvatar;

        public void NotifyInteractivePlayBlocked(bool includeRhythmCheer = false, bool stopSoloDance = false)
        {
            Transform rootTf = AvatarRoot != null ? AvatarRoot.transform : null;
            CursorToyController?.NotifyBlockedByActivity(IkController);
            TactilePlayController?.NotifyBlockedByActivity(PoseCompositor, rootTf);
            InteractivePropController?.NotifyBlockedByActivity(IkController);
            ClickableRoomObjectController?.NotifyBlockedByActivity(IkController);
            HandPoseController?.NotifyBlockedByActivity();
            RoomNavigationController?.NotifyBlockedByActivity(rootTf, CameraDirector, snapToHome: true);
            if (includeRhythmCheer)
            {
                RhythmCheerController?.NotifyBlockedByActivity();
            }
            if (stopSoloDance && DanceController != null && DanceController.IsDanceActive)
            {
                DanceController.ExitDanceMode();
            }
        }
    }
}
