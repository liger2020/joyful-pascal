using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Named 3D room navigation anchors mapped per active <see cref="StudioBackdropPreset"/>.
    /// </summary>
    public enum RoomAnchorKind
    {
        Desk = 0,
        Sofa = 1,
        Window = 2,
        Balcony = 3,
        CloseUp = 4
    }

    /// <summary>
    /// Movement state of Miyuki's smooth anchor-to-anchor room navigation controller.
    /// </summary>
    public enum RoomNavigationState
    {
        IdleAtAnchor = 0,
        StandingUp = 1,
        Turning = 2,
        Walking = 3,
        Settling = 4
    }

    /// <summary>
    /// Calibrated world pose, seated/standing mode, and camera framing for a single room anchor.
    /// </summary>
    public readonly struct RoomAnchorPose
    {
        public readonly RoomAnchorKind Kind;
        public readonly Vector3 Position;
        public readonly float YawDeg;
        public readonly bool IsSeatedAnchor;
        public readonly bool UseDefaultDeskCamera;
        public readonly Vector3 CameraPosition;
        public readonly Vector3 CameraTarget;
        public readonly float CameraFov;

        public RoomAnchorPose(
            RoomAnchorKind kind,
            Vector3 position,
            float yawDeg,
            bool isSeatedAnchor,
            bool useDefaultDeskCamera,
            Vector3 cameraPosition,
            Vector3 cameraTarget,
            float cameraFov)
        {
            Kind = kind;
            Position = position;
            YawDeg = yawDeg;
            IsSeatedAnchor = isSeatedAnchor;
            UseDefaultDeskCamera = useDefaultDeskCamera;
            CameraPosition = cameraPosition;
            CameraTarget = cameraTarget;
            CameraFov = cameraFov;
        }
    }

    /// <summary>
    /// Smooth anchor-to-anchor room navigation controller for Shiba Miyuki:
    /// maps all 5 anchors (<see cref="RoomAnchorKind"/>: Desk, Sofa, Window, Balcony, CloseUp) per
    /// <see cref="StudioBackdropPreset"/>, stands up cleanly from Desk without clipping desk geometry,
    /// walks along floor-clamped waypoints using a bipedal stride cycle with floor-guarded foot planting
    /// (<see cref="MiyukiAvatarPoseCompositor.ApplyDanceFootGrounding"/> +
    /// <see cref="MiyukiAvatarPoseCompositor.EnsureDanceFeetAboveFloor"/>), syncs
    /// <see cref="MiyukiCameraDirector"/> framing, and gracefully disables walking in Transparent Overlay mode.
    /// </summary>
    public sealed class MiyukiRoomNavigationController
    {
        public const float DefaultFloorClearanceMeters = 0.002f;
        public const float WalkSpeedMetersPerSec = 0.88f;
        public const float StrideLengthMeters = 0.62f;
        public const float StandUpDurationSeconds = 0.28f;
        public const float SettleDurationSeconds = 0.26f;

        private readonly List<Vector3> _waypoints = new List<Vector3>(4);
        private readonly CpuMotionMatcher _motionMatcher = new CpuMotionMatcher();
        private ISurfaceContactProvider _surfaceContactProvider;
        private int _waypointIndex;

        private StudioBackdropPreset _activePreset = StudioBackdropPreset.CozyStudyDesk;
        private RoomAnchorKind _currentAnchor = RoomAnchorKind.Desk;
        private RoomAnchorKind _targetAnchor = RoomAnchorKind.Desk;
        private RoomNavigationState _state = RoomNavigationState.IdleAtAnchor;

        private bool _isDisabledForOverlay;
        private bool _hasCapturedHome;
        private Vector3 _homeRootPos = Vector3.zero;
        private Quaternion _homeRootRot = Quaternion.identity;
        private bool _ownsCameraOverride;

        private float _stateElapsed;
        private float _walkCyclePhase;
        private float _walkBlendWeight;
        private float _currentSpeed;
        private float _currentYawRateRad;
        private float _lastMinFootY;
        private float _floorY;
        private float _idleBreathElapsed;
        private TactileFacialOverlay _currentFacialOverlay;

        public event Action<RoomAnchorKind> OnAnchorArrived;
        public event Action<RoomAnchorKind, RoomNavigationState> OnNavigationStateChanged;

        public RoomAnchorKind CurrentAnchor => _currentAnchor;
        public RoomAnchorKind TargetAnchor => _targetAnchor;
        public RoomNavigationState State => _state;
        public bool IsNavigating => _state != RoomNavigationState.IdleAtAnchor;
        public bool IsAwayFromDesk => _currentAnchor != RoomAnchorKind.Desk || IsNavigating;
        public bool IsDisabledForOverlay => _isDisabledForOverlay;
        public bool OwnsCameraOverride => _ownsCameraOverride;
        public float LastMinFootY => _lastMinFootY;
        public float FloorY => _floorY;
        public float CurrentWalkCyclePhase => _walkCyclePhase;
        public TactileFacialOverlay CurrentFacialOverlay => _currentFacialOverlay;
        public CpuMotionMatcher MotionMatcher => _motionMatcher;
        public MotionMatchingDiagnostics MotionDiagnostics => _motionMatcher.Diagnostics;

        /// <summary>
        /// Sets an optional surface-contact provider (cached stage raycaster or ARCore Depth estimator)
        /// for U7 per-foot surface height and slope-normal contact IK. Zero allocations per frame.
        /// </summary>
        public void SetSurfaceContactProvider(ISurfaceContactProvider provider)
        {
            _surfaceContactProvider = provider;
        }

        /// <summary>
        /// Ingests an arbitrary runtime VRMA clip into the CPU Motion Matching pose database.
        /// </summary>
        public int RegisterLocomotionVrmaClip(
            VrmaMotionClip clip,
            LocomotionActionTag tag = LocomotionActionTag.CustomVrma,
            float nominalSpeedMps = 0.85f,
            float nominalYawRateDegPerSec = 0f,
            bool loop = true)
        {
            return _motionMatcher.IngestVrmaLocomotionClip(clip, tag, nominalSpeedMps, nominalYawRateDegPerSec, loop);
        }

        public static RoomAnchorKind ParseAnchorKind(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return RoomAnchorKind.Desk;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            return n switch
            {
                "sofa" or "lounge" or "couch" => RoomAnchorKind.Sofa,
                "window" or "vista" => RoomAnchorKind.Window,
                "balcony" or "rail" => RoomAnchorKind.Balcony,
                "closeup" or "close" or "portrait" => RoomAnchorKind.CloseUp,
                _ => RoomAnchorKind.Desk
            };
        }

        public static string ToDisplayName(RoomAnchorKind anchor) => anchor switch
        {
            RoomAnchorKind.Desk => "Desk",
            RoomAnchorKind.Sofa => "Sofa",
            RoomAnchorKind.Window => "Window",
            RoomAnchorKind.Balcony => "Balcony",
            RoomAnchorKind.CloseUp => "Close",
            _ => "Desk"
        };

        /// <summary>
        /// Returns calibrated, obstacle-free world coordinates, yaw, seated mode, and camera framing
        /// for each of the 5 room anchors across all supported <see cref="StudioBackdropPreset"/> values.
        /// </summary>
        public static RoomAnchorPose GetAnchorPose(StudioBackdropPreset preset, RoomAnchorKind anchor)
        {
            if (preset == StudioBackdropPreset.CozyStudyDesk)
            {
                // Desk_Body occupies x=[-0.95..0.95], z=[0.22..0.84]; Desk_Chair occupies x=[-0.31..0.31], z=[-0.35..0.20].
                // All non-Desk anchors stand in the open floor zone (z in [-1.36..-0.85]); cameraTarget.y=0.69 keeps full
                // head+ahoge headroom AND complete boots + grounded contact shadows cleanly ABOVE the bottom pill dock!
                return anchor switch
                {
                    RoomAnchorKind.Sofa => new RoomAnchorPose(
                        RoomAnchorKind.Sofa,
                        new Vector3(1.12f, 0f, -1.16f),
                        yawDeg: -34f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(-1.08f, 1.00f, -0.34f),
                        cameraTarget: new Vector3(1.12f, 0.69f, -1.16f),
                        cameraFov: 47f),
                    RoomAnchorKind.Window => new RoomAnchorPose(
                        RoomAnchorKind.Window,
                        new Vector3(-0.36f, 0f, -1.28f),
                        yawDeg: 30f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(1.62f, 1.00f, 0.08f),
                        cameraTarget: new Vector3(-0.36f, 0.69f, -1.28f),
                        cameraFov: 47f),
                    RoomAnchorKind.Balcony => new RoomAnchorPose(
                        RoomAnchorKind.Balcony,
                        new Vector3(0.74f, 0f, -1.36f),
                        yawDeg: -28f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(-1.32f, 1.02f, -0.30f),
                        cameraTarget: new Vector3(0.74f, 0.73f, -1.36f),
                        cameraFov: 48f),
                    RoomAnchorKind.CloseUp => new RoomAnchorPose(
                        RoomAnchorKind.CloseUp,
                        new Vector3(-0.42f, 0f, -0.92f),
                        yawDeg: 28f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0.48f, 1.38f, -0.18f),
                        cameraTarget: new Vector3(-0.42f, 1.36f, -0.92f),
                        cameraFov: 33f),
                    _ => new RoomAnchorPose(
                        RoomAnchorKind.Desk,
                        Vector3.zero,
                        yawDeg: 0f,
                        isSeatedAnchor: true,
                        useDefaultDeskCamera: true,
                        cameraPosition: new Vector3(0f, 1.12f, 1.88f),
                        cameraTarget: new Vector3(0f, 0.92f, 0.06f),
                        cameraFov: 28f)
                };
            }

            if (preset == StudioBackdropPreset.ModernLoft)
            {
                // Grounded to miyuki_modern_loft.glb: Sofa X=[-1.92..-0.32] Z=[-1.88..-1.02], Credenza X=[+0.62..+1.98] Z=[-2.05..-1.09].
                // All standing anchors clear sofa & credenza completely with full boots + contact shadows above bottom dock.
                return anchor switch
                {
                    RoomAnchorKind.Sofa => new RoomAnchorPose(
                        RoomAnchorKind.Sofa,
                        new Vector3(-1.05f, 0f, -0.52f),
                        yawDeg: 22f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0.18f, 1.00f, 1.95f),
                        cameraTarget: new Vector3(-1.05f, 0.69f, -0.52f),
                        cameraFov: 44f),
                    RoomAnchorKind.Window => new RoomAnchorPose(
                        RoomAnchorKind.Window,
                        new Vector3(0.08f, 0f, -1.28f),
                        yawDeg: -16f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(-0.76f, 1.00f, 1.32f),
                        cameraTarget: new Vector3(0.08f, 0.69f, -1.28f),
                        cameraFov: 44f),
                    RoomAnchorKind.Balcony => new RoomAnchorPose(
                        RoomAnchorKind.Balcony,
                        new Vector3(0.88f, 0f, -0.54f),
                        yawDeg: -22f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(-0.28f, 1.00f, 1.95f),
                        cameraTarget: new Vector3(0.88f, 0.69f, -0.54f),
                        cameraFov: 44f),
                    RoomAnchorKind.CloseUp => new RoomAnchorPose(
                        RoomAnchorKind.CloseUp,
                        new Vector3(0f, 0f, 0.16f),
                        yawDeg: 0f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0f, 1.38f, 1.34f),
                        cameraTarget: new Vector3(0f, 1.32f, 0.16f),
                        cameraFov: 26f),
                    _ => new RoomAnchorPose(
                        RoomAnchorKind.Desk,
                        Vector3.zero,
                        yawDeg: 0f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: true,
                        cameraPosition: new Vector3(0f, 1.24f, 1.92f),
                        cameraTarget: new Vector3(0f, 1.18f, 0f),
                        cameraFov: 28f)
                };
            }

            if (preset == StudioBackdropPreset.CafeWindow)
            {
                // Grounded to miyuki_cafe_window.glb: Bistro tables/chairs occupy X=[-1.93..-0.70] and X=[+0.70..+1.93], Z=[-1.64..-0.88].
                // Center aisle X=[-0.52..+0.52] and foreground Z >= -0.45 are 100% obstacle-free!
                return anchor switch
                {
                    RoomAnchorKind.Sofa => new RoomAnchorPose(
                        RoomAnchorKind.Sofa,
                        new Vector3(-0.48f, 0f, -0.34f),
                        yawDeg: 20f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0.52f, 1.00f, 2.08f),
                        cameraTarget: new Vector3(-0.48f, 0.69f, -0.34f),
                        cameraFov: 44f),
                    RoomAnchorKind.Window => new RoomAnchorPose(
                        RoomAnchorKind.Window,
                        new Vector3(0f, 0f, -1.28f),
                        yawDeg: -14f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(-0.52f, 1.00f, 1.38f),
                        cameraTarget: new Vector3(0f, 0.69f, -1.28f),
                        cameraFov: 44f),
                    RoomAnchorKind.Balcony => new RoomAnchorPose(
                        RoomAnchorKind.Balcony,
                        new Vector3(0.48f, 0f, -0.34f),
                        yawDeg: -20f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(-0.52f, 1.00f, 2.08f),
                        cameraTarget: new Vector3(0.48f, 0.69f, -0.34f),
                        cameraFov: 44f),
                    RoomAnchorKind.CloseUp => new RoomAnchorPose(
                        RoomAnchorKind.CloseUp,
                        new Vector3(0f, 0f, 0.16f),
                        yawDeg: 0f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0f, 1.38f, 1.34f),
                        cameraTarget: new Vector3(0f, 1.32f, 0.16f),
                        cameraFov: 26f),
                    _ => new RoomAnchorPose(
                        RoomAnchorKind.Desk,
                        Vector3.zero,
                        yawDeg: 0f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: true,
                        cameraPosition: new Vector3(0f, 1.24f, 1.92f),
                        cameraTarget: new Vector3(0f, 1.18f, 0f),
                        cameraFov: 28f)
                };
            }

            if (preset == StudioBackdropPreset.NightBalcony)
            {
                // Grounded to miyuki_night_balcony.glb: Bench X=[-2.50..-2.06] Z=[-1.20..0.30], Lantern X=[+2.09..+2.35] Z=[-1.01..-0.75], GlassRail Z=-2.36.
                return anchor switch
                {
                    RoomAnchorKind.Sofa => new RoomAnchorPose(
                        RoomAnchorKind.Sofa,
                        new Vector3(-1.32f, 0f, -0.45f),
                        yawDeg: 28f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0.14f, 1.00f, 1.92f),
                        cameraTarget: new Vector3(-1.32f, 0.69f, -0.45f),
                        cameraFov: 44f),
                    RoomAnchorKind.Window => new RoomAnchorPose(
                        RoomAnchorKind.Window,
                        new Vector3(0.92f, 0f, -0.95f),
                        yawDeg: -24f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(-0.30f, 1.00f, 1.65f),
                        cameraTarget: new Vector3(0.92f, 0.69f, -0.95f),
                        cameraFov: 44f),
                    RoomAnchorKind.Balcony => new RoomAnchorPose(
                        RoomAnchorKind.Balcony,
                        new Vector3(0f, 0f, -1.50f),
                        yawDeg: 16f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0.92f, 1.00f, 1.08f),
                        cameraTarget: new Vector3(0f, 0.69f, -1.50f),
                        cameraFov: 44f),
                    RoomAnchorKind.CloseUp => new RoomAnchorPose(
                        RoomAnchorKind.CloseUp,
                        new Vector3(0f, 0f, 0.15f),
                        yawDeg: 0f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: false,
                        cameraPosition: new Vector3(0f, 1.38f, 1.38f),
                        cameraTarget: new Vector3(0f, 1.32f, 0.15f),
                        cameraFov: 26f),
                    _ => new RoomAnchorPose(
                        RoomAnchorKind.Desk,
                        Vector3.zero,
                        yawDeg: 0f,
                        isSeatedAnchor: false,
                        useDefaultDeskCamera: true,
                        cameraPosition: new Vector3(0f, 1.24f, 1.92f),
                        cameraTarget: new Vector3(0f, 1.18f, 0f),
                        cameraFov: 28f)
                };
            }

            // AnimeRoom, StudioStage, GaussianSplatRoom
            return anchor switch
            {
                RoomAnchorKind.Sofa => new RoomAnchorPose(
                    RoomAnchorKind.Sofa,
                    new Vector3(-1.02f, 0f, -0.68f),
                    yawDeg: 24f,
                    isSeatedAnchor: false,
                    useDefaultDeskCamera: false,
                    cameraPosition: new Vector3(0.10f, 1.00f, 1.88f),
                    cameraTarget: new Vector3(-1.02f, 0.69f, -0.68f),
                    cameraFov: 44f),
                RoomAnchorKind.Window => new RoomAnchorPose(
                    RoomAnchorKind.Window,
                    new Vector3(0.28f, 0f, -1.24f),
                    yawDeg: -18f,
                    isSeatedAnchor: false,
                    useDefaultDeskCamera: false,
                    cameraPosition: new Vector3(-0.68f, 1.00f, 1.32f),
                    cameraTarget: new Vector3(0.28f, 0.69f, -1.24f),
                    cameraFov: 44f),
                RoomAnchorKind.Balcony => new RoomAnchorPose(
                    RoomAnchorKind.Balcony,
                    new Vector3(0.95f, 0f, -0.78f),
                    yawDeg: -24f,
                    isSeatedAnchor: false,
                    useDefaultDeskCamera: false,
                    cameraPosition: new Vector3(-0.14f, 1.00f, 1.72f),
                    cameraTarget: new Vector3(0.95f, 0.69f, -0.78f),
                    cameraFov: 44f),
                RoomAnchorKind.CloseUp => new RoomAnchorPose(
                    RoomAnchorKind.CloseUp,
                    new Vector3(0f, 0f, 0.16f),
                    yawDeg: 0f,
                    isSeatedAnchor: false,
                    useDefaultDeskCamera: false,
                    cameraPosition: new Vector3(0f, 1.38f, 1.34f),
                    cameraTarget: new Vector3(0f, 1.32f, 0.16f),
                    cameraFov: 26f),
                _ => new RoomAnchorPose(
                    RoomAnchorKind.Desk,
                    Vector3.zero,
                    yawDeg: 0f,
                    isSeatedAnchor: false,
                    useDefaultDeskCamera: true,
                    cameraPosition: new Vector3(0f, 1.24f, 1.92f),
                    cameraTarget: new Vector3(0f, 1.18f, 0f),
                    cameraFov: 28f)
            };
        }

        /// <summary>
        /// Initiates smooth anchor-to-anchor walking (or immediate arrival when <paramref name="immediate"/> is true).
        /// Strictly rejects navigation requests when <paramref name="isOverlayMode"/> is true.
        /// </summary>
        public bool TryWalkToAnchor(
            RoomAnchorKind targetAnchor,
            StudioBackdropPreset preset,
            Transform rootTf,
            bool isOverlayMode,
            bool isBlockedByActivity,
            bool immediate = false,
            MiyukiCameraDirector cameraDirector = null,
            Action<bool> setSeatedModeCallback = null)
        {
            _activePreset = preset;
            if (isOverlayMode)
            {
                _isDisabledForOverlay = true;
                return false;
            }
            _isDisabledForOverlay = false;
            if (isBlockedByActivity || rootTf == null)
            {
                return false;
            }

            CaptureHomeTransformIfNeeded(rootTf);
            RoomAnchorPose destPose = GetAnchorPose(preset, targetAnchor);

            if (immediate)
            {
                _waypoints.Clear();
                _waypointIndex = 0;
                _currentAnchor = targetAnchor;
                _targetAnchor = targetAnchor;
                _walkBlendWeight = 0f;
                _currentSpeed = 0f;
                _currentYawRateRad = 0f;
                _motionMatcher.Reset();
                rootTf.position = new Vector3(destPose.Position.x, _homeRootPos.y, destPose.Position.z);
                rootTf.rotation = Quaternion.Euler(0f, destPose.YawDeg, 0f);
                setSeatedModeCallback?.Invoke(destPose.IsSeatedAnchor);
                SyncCameraForAnchor(destPose, cameraDirector, immediate: true);
                SetState(RoomNavigationState.IdleAtAnchor);
                OnAnchorArrived?.Invoke(_currentAnchor);
                return true;
            }

            if (_state == RoomNavigationState.IdleAtAnchor && _currentAnchor == targetAnchor &&
                Vector2.Distance(new Vector2(rootTf.position.x, rootTf.position.z), new Vector2(destPose.Position.x, destPose.Position.z)) < 0.04f)
            {
                SyncCameraForAnchor(destPose, cameraDirector, immediate: false);
                return true;
            }

            bool leavingSeatedDesk = preset == StudioBackdropPreset.CozyStudyDesk &&
                                     _currentAnchor == RoomAnchorKind.Desk &&
                                     _state == RoomNavigationState.IdleAtAnchor;

            _targetAnchor = targetAnchor;
            BuildDeskSafeWaypoints(preset, rootTf.position, destPose.Position, targetAnchor);
            _waypointIndex = 0;
            _stateElapsed = 0f;

            // Stand up cleanly before walking so Miyuki never slides while seated
            setSeatedModeCallback?.Invoke(false);
            SyncCameraForAnchor(destPose, cameraDirector, immediate: false);

            SetState(leavingSeatedDesk ? RoomNavigationState.StandingUp : RoomNavigationState.Turning);
            return true;
        }

        /// <summary>
        /// Called when Transparent Overlay mode toggles; disables walking and snaps Miyuki cleanly
        /// back to her overlay home transform so she never walks out of overlay bounds.
        /// </summary>
        public void NotifyOverlayModeChanged(
            bool isOverlayMode,
            Transform rootTf,
            MiyukiCameraDirector cameraDirector = null)
        {
            _isDisabledForOverlay = isOverlayMode;
            if (isOverlayMode)
            {
                CancelNavigation(rootTf, snapToHome: true, cameraDirector: cameraDirector);
            }
        }

        /// <summary>
        /// Resets avatar cleanly to the new preset's Desk/Home anchor whenever the backdrop stage changes.
        /// </summary>
        public void NotifyBackdropPresetChanged(
            StudioBackdropPreset newPreset,
            Transform rootTf,
            MiyukiCameraDirector cameraDirector = null)
        {
            _activePreset = newPreset;
            CancelNavigation(rootTf, snapToHome: true, cameraDirector: cameraDirector);
        }

        /// <summary>
        /// Auto-yields cleanly when entering Dance, GroupDance, Story ASMR (<see cref="MiyukiActivityState.AsmrHeadRest"/>),
        /// or LivePoseOverride, returning the root transform cleanly to home so Dance &amp; ASMR stay calibrated.
        /// </summary>
        public void NotifyBlockedByActivity(
            Transform rootTf,
            MiyukiCameraDirector cameraDirector = null,
            bool snapToHome = true)
        {
            CancelNavigation(rootTf, snapToHome, cameraDirector);
        }

        public void CancelNavigation(
            Transform rootTf,
            bool snapToHome = false,
            MiyukiCameraDirector cameraDirector = null)
        {
            _waypoints.Clear();
            _waypointIndex = 0;
            _walkBlendWeight = 0f;
            _currentSpeed = 0f;
            _currentYawRateRad = 0f;
            _currentFacialOverlay = default;
            _motionMatcher.Reset();

            if (snapToHome)
            {
                if (rootTf != null && _hasCapturedHome)
                {
                    rootTf.position = _homeRootPos;
                    rootTf.rotation = _homeRootRot;
                }
                _currentAnchor = RoomAnchorKind.Desk;
                _targetAnchor = RoomAnchorKind.Desk;
                ReleaseOwnedCameraOverride(cameraDirector);
            }
            else
            {
                _targetAnchor = _currentAnchor;
            }

            SetState(RoomNavigationState.IdleAtAnchor);
        }

        /// <summary>
        /// Steps smooth anchor-to-anchor movement, bipedal stride animation, standing/perched anchor
        /// posture, and floor-guarded foot planting (<see cref="MiyukiAvatarPoseCompositor.ApplyDanceFootGrounding"/>
        /// + <see cref="MiyukiAvatarPoseCompositor.EnsureDanceFeetAboveFloor"/>).
        /// </summary>
        public void StepNavigationAndPose(
            float dt,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            MiyukiCameraDirector cameraDirector,
            bool isOverlayMode,
            bool isBlockedByActivity,
            Action<bool> setSeatedModeCallback)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (isOverlayMode)
            {
                if (!_isDisabledForOverlay || IsAwayFromDesk)
                {
                    NotifyOverlayModeChanged(true, rootTf, cameraDirector);
                }
                return;
            }
            _isDisabledForOverlay = false;

            if (isBlockedByActivity)
            {
                if (IsAwayFromDesk || _ownsCameraOverride)
                {
                    NotifyBlockedByActivity(rootTf, cameraDirector, snapToHome: true);
                }
                return;
            }

            if (rootTf == null) return;
            CaptureHomeTransformIfNeeded(rootTf);
            _floorY = _homeRootPos.y;
            _idleBreathElapsed += safeDt;

            RoomAnchorPose targetPose = GetAnchorPose(_activePreset, _targetAnchor);
            _currentYawRateRad = 0f;

            if (_state == RoomNavigationState.StandingUp)
            {
                _stateElapsed += safeDt;
                float u = Mathf.Clamp01(_stateElapsed / StandUpDurationSeconds);
                _walkBlendWeight = Mathf.Lerp(_walkBlendWeight, 0.35f, 1f - Mathf.Exp(-10f * safeDt));
                _currentSpeed = 0.18f;
                // Step smoothly backward off the seat cushion toward clearance without touching Desk_Body
                if (_waypoints.Count > 0)
                {
                    Vector3 firstWp = _waypoints[0];
                    Vector3 stepBack = Vector3.Lerp(_homeRootPos, new Vector3(firstWp.x, _homeRootPos.y, firstWp.z), u * 0.35f);
                    rootTf.position = new Vector3(stepBack.x, _homeRootPos.y, stepBack.z);
                }
                if (_stateElapsed >= StandUpDurationSeconds)
                {
                    SetState(RoomNavigationState.Turning);
                }
            }
            else if (_state == RoomNavigationState.Turning)
            {
                _stateElapsed += safeDt;
                Vector3 wp = _waypointIndex < _waypoints.Count ? _waypoints[_waypointIndex] : targetPose.Position;
                Vector3 toWp = new Vector3(wp.x - rootTf.position.x, 0f, wp.z - rootTf.position.z);
                if (toWp.sqrMagnitude < 0.0016f)
                {
                    SetState(RoomNavigationState.Walking);
                }
                else
                {
                    float wantYaw = Mathf.Atan2(toWp.x, toWp.z) * Mathf.Rad2Deg;
                    float curYaw = rootTf.eulerAngles.y;
                    float nextYaw = Mathf.MoveTowardsAngle(curYaw, wantYaw, 320f * safeDt);
                    float yawStepDeg = Mathf.DeltaAngle(curYaw, nextYaw);
                    _currentYawRateRad = safeDt > 1e-4f ? (yawStepDeg * Mathf.Deg2Rad / safeDt) : 0f;
                    _walkBlendWeight = Mathf.Lerp(_walkBlendWeight, 0.85f, 1f - Mathf.Exp(-12f * safeDt));
                    rootTf.rotation = Quaternion.Euler(0f, nextYaw, 0f);
                    if (Mathf.Abs(Mathf.DeltaAngle(nextYaw, wantYaw)) < 14f || _stateElapsed >= 0.35f)
                    {
                        SetState(RoomNavigationState.Walking);
                    }
                }
            }
            else if (_state == RoomNavigationState.Walking)
            {
                _stateElapsed += safeDt;
                if (_waypointIndex >= _waypoints.Count)
                {
                    SetState(RoomNavigationState.Settling);
                }
                else
                {
                    Vector3 wp = _waypoints[_waypointIndex];
                    Vector3 cur = rootTf.position;
                    Vector3 delta = new Vector3(wp.x - cur.x, 0f, wp.z - cur.z);
                    float dist = delta.magnitude;

                    if (dist <= 0.035f)
                    {
                        rootTf.position = new Vector3(wp.x, _homeRootPos.y, wp.z);
                        _waypointIndex++;
                        if (_waypointIndex >= _waypoints.Count)
                        {
                            SetState(RoomNavigationState.Settling);
                        }
                    }
                    else
                    {
                        Vector3 dir = delta / dist;
                        float wantYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                        float curYaw = rootTf.eulerAngles.y;
                        float nextYaw = Mathf.MoveTowardsAngle(curYaw, wantYaw, 360f * safeDt);
                        float yawStepDeg = Mathf.DeltaAngle(curYaw, nextYaw);
                        _currentYawRateRad = safeDt > 1e-4f ? (yawStepDeg * Mathf.Deg2Rad / safeDt) : 0f;
                        rootTf.rotation = Quaternion.Euler(0f, nextYaw, 0f);

                        float remainingTotal = dist;
                        for (int i = _waypointIndex + 1; i < _waypoints.Count; i++)
                        {
                            remainingTotal += Vector2.Distance(
                                new Vector2(_waypoints[i - 1].x, _waypoints[i - 1].z),
                                new Vector2(_waypoints[i].x, _waypoints[i].z));
                        }
                        float speedGoal = remainingTotal < 0.32f
                            ? Mathf.Lerp(0.32f, WalkSpeedMetersPerSec, remainingTotal / 0.32f)
                            : WalkSpeedMetersPerSec;
                        _currentSpeed = Mathf.Lerp(_currentSpeed, speedGoal, 1f - Mathf.Exp(-10f * safeDt));
                        float stepDist = Mathf.Min(dist, _currentSpeed * safeDt);
                        Vector3 nextPos = cur + dir * stepDist;
                        nextPos.y = _homeRootPos.y;
                        rootTf.position = nextPos;

                        _walkCyclePhase += (stepDist / StrideLengthMeters) * Mathf.PI * 2f;
                        _walkBlendWeight = Mathf.Lerp(_walkBlendWeight, 1f, 1f - Mathf.Exp(-14f * safeDt));
                    }
                }
            }
            else if (_state == RoomNavigationState.Settling)
            {
                _stateElapsed += safeDt;
                _currentSpeed = Mathf.Lerp(_currentSpeed, 0f, 1f - Mathf.Exp(-14f * safeDt));
                _walkBlendWeight = Mathf.Lerp(_walkBlendWeight, 0f, 1f - Mathf.Exp(-12f * safeDt));

                float curYaw = rootTf.eulerAngles.y;
                float nextYaw = Mathf.MoveTowardsAngle(curYaw, targetPose.YawDeg, 340f * safeDt);
                float yawStepDeg = Mathf.DeltaAngle(curYaw, nextYaw);
                _currentYawRateRad = safeDt > 1e-4f ? (yawStepDeg * Mathf.Deg2Rad / safeDt) : 0f;
                rootTf.rotation = Quaternion.Euler(0f, nextYaw, 0f);
                rootTf.position = Vector3.Lerp(
                    rootTf.position,
                    new Vector3(targetPose.Position.x, _homeRootPos.y, targetPose.Position.z),
                    1f - Mathf.Exp(-14f * safeDt));

                bool yawDone = Mathf.Abs(Mathf.DeltaAngle(nextYaw, targetPose.YawDeg)) < 1.5f;
                if ((yawDone && _stateElapsed >= SettleDurationSeconds) || _stateElapsed >= 0.65f)
                {
                    rootTf.position = new Vector3(targetPose.Position.x, _homeRootPos.y, targetPose.Position.z);
                    rootTf.rotation = Quaternion.Euler(0f, targetPose.YawDeg, 0f);
                    _walkBlendWeight = 0f;
                    _currentSpeed = 0f;
                    _currentYawRateRad = 0f;
                    _motionMatcher.Reset();
                    _currentAnchor = _targetAnchor;
                    setSeatedModeCallback?.Invoke(targetPose.IsSeatedAnchor);
                    SyncCameraForAnchor(targetPose, cameraDirector, immediate: false);
                    SetState(RoomNavigationState.IdleAtAnchor);
                    OnAnchorArrived?.Invoke(_currentAnchor);
                }
            }
            else
            {
                _walkBlendWeight = 0f;
                _currentSpeed = 0f;
                _currentYawRateRad = 0f;
            }

            // Apply U7 CPU Motion Matching + SO(3) Inertialization + Surface Contact IK (or relaxed settled posture)
            bool standingOrWalkingPose = IsNavigating || !targetPose.IsSeatedAnchor;
            if (standingOrWalkingPose && poseCompositor != null)
            {
                if (_walkBlendWeight > 0.01f)
                {
                    _motionMatcher.Step(safeDt, new Vector2(0f, _currentSpeed), _currentYawRateRad);
                    _motionMatcher.ApplyPoseAndSurfaceContact(
                        safeDt,
                        rootTf,
                        poseCompositor,
                        animator,
                        vrmInstance,
                        _surfaceContactProvider,
                        _floorY,
                        poseBlendWeight: _walkBlendWeight);
                }
                else if (IsAwayFromDesk && !targetPose.IsSeatedAnchor)
                {
                    ApplySettledAnchorPosture(rootTf, poseCompositor, animator, vrmInstance, _currentAnchor, _idleBreathElapsed);
                    if (_surfaceContactProvider != null)
                    {
                        Transform lFoot = poseCompositor.LeftFootBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot, animator, vrmInstance);
                        Transform rFoot = poseCompositor.RightFootBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.RightFoot, animator, vrmInstance);
                        Vector3 lPos = lFoot != null ? lFoot.position : rootTf.position + rootTf.TransformDirection(new Vector3(-0.088f, 0f, 0f));
                        Vector3 rPos = rFoot != null ? rFoot.position : rootTf.position + rootTf.TransformDirection(new Vector3(0.088f, 0f, 0f));
                        SurfaceContactSample lSample = _surfaceContactProvider.SampleSurfaceAt(lPos, _floorY);
                        SurfaceContactSample rSample = _surfaceContactProvider.SampleSurfaceAt(rPos, _floorY);
                        _motionMatcher.SurfaceIk.ApplySurfaceContactIk(safeDt, rootTf, poseCompositor, animator, vrmInstance, in lSample, in rSample, 1f, 1f, 1f);
                        float minSurfY = Mathf.Min(lSample.IsValid ? lSample.HeightY : _floorY, rSample.IsValid ? rSample.HeightY : _floorY);
                        if (minSurfY >= rootTf.position.y - 0.002f)
                        {
                            poseCompositor.EnsureDanceFeetAboveFloor(rootTf, DefaultFloorClearanceMeters);
                        }
                    }
                    else
                    {
                        poseCompositor.ApplyDanceFootGrounding(safeDt, rootTf, isOverlayClamped: false, hasExplicitFootIk: false);
                        poseCompositor.EnsureDanceFeetAboveFloor(rootTf, DefaultFloorClearanceMeters);
                    }
                }
                else
                {
                    poseCompositor.ApplyDanceFootGrounding(safeDt, rootTf, isOverlayClamped: false, hasExplicitFootIk: false);
                    poseCompositor.EnsureDanceFeetAboveFloor(rootTf, DefaultFloorClearanceMeters);
                }

                _lastMinFootY = MeasureLowestFootY(poseCompositor, rootTf);
            }
            else if (poseCompositor != null)
            {
                _lastMinFootY = MeasureLowestFootY(poseCompositor, rootTf);
            }

            UpdateFacialOverlay();
        }

        public static float MeasureLowestFootY(MiyukiAvatarPoseCompositor poseCompositor, Transform rootTf)
        {
            if (poseCompositor == null) return rootTf != null ? rootTf.position.y : 0f;
            float lowest = float.MaxValue;
            if (poseCompositor.LeftFootBone != null) lowest = Mathf.Min(lowest, poseCompositor.LeftFootBone.position.y);
            if (poseCompositor.RightFootBone != null) lowest = Mathf.Min(lowest, poseCompositor.RightFootBone.position.y);
            if (poseCompositor.LeftToesBone != null) lowest = Mathf.Min(lowest, poseCompositor.LeftToesBone.position.y);
            if (poseCompositor.RightToesBone != null) lowest = Mathf.Min(lowest, poseCompositor.RightToesBone.position.y);
            return lowest < float.MaxValue ? lowest : (rootTf != null ? rootTf.position.y : 0f);
        }

        private void BuildDeskSafeWaypoints(
            StudioBackdropPreset preset,
            Vector3 fromWorld,
            Vector3 toWorld,
            RoomAnchorKind targetAnchor)
        {
            _waypoints.Clear();
            float floorY = _homeRootPos.y;
            Vector3 dst = new Vector3(toWorld.x, floorY, toWorld.z);

            if (preset == StudioBackdropPreset.CozyStudyDesk)
            {
                // Route cleanly behind Desk_Chair (z <= -0.58) so Miyuki NEVER clips through Desk_Body (z in [0.22..0.84])
                bool nearDeskOrigin = Mathf.Abs(fromWorld.x) < 0.45f && fromWorld.z > -0.45f;
                bool goingToDesk = targetAnchor == RoomAnchorKind.Desk;

                if (nearDeskOrigin && !goingToDesk)
                {
                    float sideX = dst.x >= 0f ? 0.56f : -0.56f;
                    _waypoints.Add(new Vector3(sideX, floorY, -0.56f));
                }
                else if (goingToDesk && (Mathf.Abs(fromWorld.x) > 0.35f || fromWorld.z < -0.55f))
                {
                    float sideX = fromWorld.x >= 0f ? 0.56f : -0.56f;
                    _waypoints.Add(new Vector3(sideX, floorY, -0.56f));
                }
            }

            _waypoints.Add(dst);
        }

        private void SyncCameraForAnchor(RoomAnchorPose pose, MiyukiCameraDirector cameraDirector, bool immediate)
        {
            if (cameraDirector == null) return;
            if (pose.UseDefaultDeskCamera)
            {
                ReleaseOwnedCameraOverride(cameraDirector);
                return;
            }
            // Do not hijack PhotoMode / MV Director external camera overrides that we don't own
            if (cameraDirector.HasExternalCameraOverride && !_ownsCameraOverride)
            {
                return;
            }

            _ownsCameraOverride = true;
            cameraDirector.SetExternalCameraOverride(
                pose.CameraPosition,
                pose.CameraTarget,
                pose.CameraFov,
                rollDeg: 0f,
                immediate: immediate);
        }

        private void ReleaseOwnedCameraOverride(MiyukiCameraDirector cameraDirector)
        {
            if (!_ownsCameraOverride) return;
            _ownsCameraOverride = false;
            cameraDirector?.ClearExternalCameraOverride();
        }

        private void ApplySettledAnchorPosture(
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            RoomAnchorKind anchor,
            float t)
        {
            float sway = Mathf.Sin(t * 1.15f);
            switch (anchor)
            {
                case RoomAnchorKind.Sofa:
                    // Relaxed cozy lounge perch: gentle knee soften + subtle warm lean
                    poseCompositor.ApplyDanceHipsOffset(rootTf, new Vector3(0.012f * sway, -0.028f, 0f), animator, vrmInstance);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.Spine, 3.5f, 2.5f, -2.0f);
                    if (poseCompositor.HeadBone != null)
                        poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.HeadBone, 1.5f, -3.5f, 4.0f + sway * 1.5f);
                    break;

                case RoomAnchorKind.Window:
                    // Gazing gently toward window vista with serene, relaxed standing posture
                    if (poseCompositor.UpperChestBone != null)
                        poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.UpperChestBone, -1.5f, -6.0f, sway * 1.2f);
                    if (poseCompositor.HeadBone != null)
                        poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.HeadBone, -2.5f, -10.5f + sway * 2.5f, 3.0f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.LeftUpperArm, 4f, 0f, -5f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.RightUpperArm, 4f, 0f, 5f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.LeftLowerArm, -12f, 0f, 0f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.RightLowerArm, -12f, 0f, 0f);
                    break;

                case RoomAnchorKind.Balcony:
                    // Relaxed standing by the balcony rail enjoying the night breeze
                    if (poseCompositor.UpperChestBone != null)
                        poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.UpperChestBone, -2.0f, 4.0f, sway * 1.5f);
                    if (poseCompositor.HeadBone != null)
                        poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.HeadBone, -3.5f, 6.5f + sway * 2.0f, -2.5f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.LeftUpperArm, 4f, 0f, -5f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.RightUpperArm, 4f, 0f, 5f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.LeftLowerArm, -12f, 0f, 0f);
                    ApplyBoneDelta(rootTf, poseCompositor, animator, vrmInstance, HumanBodyBones.RightLowerArm, -12f, 0f, 0f);
                    break;

                case RoomAnchorKind.CloseUp:
                    // Warm portrait stance facing the camera
                    if (poseCompositor.HeadBone != null)
                        poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.HeadBone, 1.0f, sway * 2.0f, -3.5f);
                    break;
            }
        }

        private void UpdateFacialOverlay()
        {
            if (IsNavigating)
            {
                _currentFacialOverlay = new TactileFacialOverlay(0.18f, 0f, 0.44f, 0f, 0.16f);
            }
            else if (_currentAnchor == RoomAnchorKind.Window || _currentAnchor == RoomAnchorKind.Balcony)
            {
                _currentFacialOverlay = new TactileFacialOverlay(0.24f, 0f, 0.56f, 0f, 0.22f);
            }
            else if (_currentAnchor == RoomAnchorKind.CloseUp || _currentAnchor == RoomAnchorKind.Sofa)
            {
                _currentFacialOverlay = new TactileFacialOverlay(0.30f, 0f, 0.60f, 0f, 0.26f);
            }
            else
            {
                _currentFacialOverlay = default;
            }
        }

        private static void ApplyBoneDelta(
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            HumanBodyBones boneId,
            float pitchDeg,
            float yawDeg,
            float rollDeg)
        {
            Transform tf = poseCompositor.GetHumanoidBoneTransform(boneId, animator, vrmInstance);
            if (tf != null)
            {
                poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, tf, pitchDeg, yawDeg, rollDeg);
            }
        }

        private void CaptureHomeTransformIfNeeded(Transform rootTf)
        {
            if (_hasCapturedHome || rootTf == null) return;
            _homeRootPos = rootTf.position;
            _homeRootRot = rootTf.rotation;
            _hasCapturedHome = true;
        }

        private void SetState(RoomNavigationState next)
        {
            if (_state == next) return;
            _state = next;
            _stateElapsed = 0f;
            OnNavigationStateChanged?.Invoke(_targetAnchor, _state);
        }
    }
}
