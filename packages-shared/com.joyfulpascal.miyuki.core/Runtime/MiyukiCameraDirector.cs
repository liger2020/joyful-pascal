using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    public enum CameraViewAngle
    {
        FrontSeated = 0,
        ThreeQuarterWork = 1,
        DeskHeadRestAsmr = 2,
        Standing = 3
    }

    public enum DanceMvCameraStyle
    {
        KpopChoreoBroadcast = 0,
        StudioChoomOneTake = 1,
        FixedFullStage = 2
    }

    [DisallowMultipleComponent]
    public class MiyukiCameraDirector : MonoBehaviour
    {
        public const int BuiltInMvShotCount = 6;
        [Header("Scene References")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Volume studioVolume;
        [SerializeField] private MonoBehaviour urpSetup;

        [Header("Damping")]
        [SerializeField] private float positionSmoothTime = 0.24f;
        [SerializeField] private float targetSmoothTime = 0.22f;
        [SerializeField] private float fovSmoothTime = 0.22f;

        [Header("Current View")]
        [SerializeField] private CameraViewAngle currentView = CameraViewAngle.FrontSeated;
        [SerializeField] private string standingSubPreset = "full";
        [SerializeField] private bool dynamicMvCameraEnabled = true;
        [SerializeField] private DanceMvCameraStyle mvCameraStyle = DanceMvCameraStyle.KpopChoreoBroadcast;

        public const float DefaultModalHorizontalOffsetMeters = 0.16f;

        private bool _initialized;
        private Vector3 _goalPos = new Vector3(0f, 1.12f, 1.88f);
        private Vector3 _goalTarget = new Vector3(0f, 0.90f, 0.06f);
        private float _goalFov = 28f;
        private Vector3 _currentTarget = new Vector3(0f, 0.90f, 0.06f);
        private Vector3 _posVelocity;
        private Vector3 _targetVelocity;
        private float _fovVelocity;
        private bool _goalBokehEnabled;
        private bool _isOverlayFraming;
        private float _screenHorizontalOffset;
        private float _eyeLevelOffsetMeters;

        private bool _isDanceMode;
        private bool _hasPreDanceView;
        private CameraViewAngle _preDanceView = CameraViewAngle.FrontSeated;
        private string _preDanceSubPreset = "upper";
        private int _mvBeatCounter;
        private int _mvShotIndex;
        private float _mvShotElapsed;
        private bool _prevBeatHigh;
        private int _lastVmdCutFrame = -1;
        private float _danceGoalRollDeg;
        private bool _hasSmoothedDancePelvis;
        private Vector3 _smoothedDancePelvis;
        private bool _hasOneTakeClock;
        private float _oneTakeClockSec;

        private bool _hasGroupDanceOverride;
        private Vector3 _groupLookCenter = new Vector3(0f, 0.78f, 0f);
        private float _groupDistanceMeters = 4.78f;
        private float _groupFovDeg = 32f;
        private Vector3? _groupSoloistPelvisWorld;

        private bool _hasExternalCameraOverride;
        private Vector3 _extCamPos;
        private Vector3 _extCamTarget;
        private float _extCamFov = 28f;
        private float _extCamRollDeg;
        private float _currentRollDeg;
        private float _rollVelocity;
        private bool _extHasDofOverride;
        private bool _hasSavedDofState;
        private bool _savedDofActive;
        private DepthOfFieldMode _savedDofMode;
        private bool _savedDofModeOverride;
        private float _savedDofStart;
        private bool _savedDofStartOverride;
        private float _savedDofEnd;
        private bool _savedDofEndOverride;
        private float _savedDofMaxRadius;
        private bool _savedDofMaxRadiusOverride;
        private bool _savedDofHighQuality;
        private bool _savedDofHighQualityOverride;
        private float _savedDofFocusDistance;
        private bool _savedDofFocusDistanceOverride;
        private float _savedDofAperture;
        private bool _savedDofApertureOverride;
        private float _savedDofFocalLength;
        private bool _savedDofFocalLengthOverride;
        private int _savedDofBladeCount;
        private bool _savedDofBladeCountOverride;
        private float _savedDofBladeCurvature;
        private bool _savedDofBladeCurvatureOverride;
        private float _savedDofBladeRotation;
        private bool _savedDofBladeRotationOverride;

        // Round 4 V3-B: Optical Bokeh DoF with critically-damped eye-bone autofocus
        private bool _bokehOverrideActive;
        private bool _bokehOwnedByExternalOverride;
        private bool _bokehAutoFocusEye = true;
        private float _bokehTargetFocusDistance = 2.0f;
        private float _bokehCurrentFocusDistance = 2.0f;
        private float _bokehFocusVelocity;
        private float _bokehAperture = 2.8f;
        private float _bokehFocalLength = 50f;
        private int _bokehBladeCount = 7;
        private float _bokehBladeCurvature = 0.9f;
        private float _bokehFocusSmoothTime = 0.045f;

        public event Action<bool> OnDynamicMvCameraChanged;
        public event Action<DanceMvCameraStyle> OnMvCameraStyleChanged;

        public CameraViewAngle CurrentView => currentView;
        public string CurrentViewName => ToViewName(currentView);
        public float GoalFov => _goalFov;
        public Vector3 GoalPosition => _goalPos;
        public Vector3 GoalTarget => _goalTarget;
        public float CurrentRollDeg => _currentRollDeg;
        public float GoalRollDeg => _hasExternalCameraOverride
            ? _extCamRollDeg
            : (_isDanceMode && dynamicMvCameraEnabled && !_isOverlayFraming ? _danceGoalRollDeg : 0f);
        public bool IsBackgroundBokehEnabled => _goalBokehEnabled;
        public bool IsOverlayFraming => _isOverlayFraming;
        public float ScreenHorizontalOffset => _screenHorizontalOffset;
        public float EyeLevelOffsetMeters => _eyeLevelOffsetMeters;
        public bool IsDanceMode => _isDanceMode;
        public bool DynamicMvCameraEnabled => dynamicMvCameraEnabled;
        public DanceMvCameraStyle MvCameraStyle => mvCameraStyle;
        public int CurrentMvShotIndex => _mvShotIndex;
        public bool HasGroupDanceOverride => _hasGroupDanceOverride;
        public Vector3 GroupLookCenter => _groupLookCenter;
        public float GroupDistanceMeters => _groupDistanceMeters;
        public float GroupFovDeg => _groupFovDeg;
        public Vector3? GroupSoloistPelvisWorld => _groupSoloistPelvisWorld;
        public bool HasExternalCameraOverride => _hasExternalCameraOverride;
        public bool IsOpticalBokehActive => _bokehOverrideActive;
        public bool IsBokehAutoFocusEnabled => _bokehAutoFocusEye;
        public float CurrentBokehFocusDistance => _bokehCurrentFocusDistance;
        public float CurrentBokehAperture => _bokehAperture;
        public float CurrentBokehFocalLength => _bokehFocalLength;

        private void Awake()
        {
            ResolveReferences();
        }

        public void SetOverlayFraming(bool isOverlay)
        {
            if (_isOverlayFraming == isOverlay) return;
            _isOverlayFraming = isOverlay;
            if (isOverlay) _screenHorizontalOffset = 0f;
            SetView(currentView, standingSubPreset, immediate: !Application.isPlaying || !_initialized);
        }

        public void SetScreenHorizontalOffset(float meters, bool immediate = false)
        {
            float clamped = Mathf.Clamp(meters, -0.5f, 0.5f);
            if (Mathf.Approximately(_screenHorizontalOffset, clamped)) return;
            _screenHorizontalOffset = clamped;
            SetView(currentView, standingSubPreset, immediate: immediate || !Application.isPlaying || !_initialized);
        }

        public void SetEyeLevelOffsetMeters(float offsetMeters, bool immediate = false)
        {
            float clamped = (!float.IsNaN(offsetMeters) && !float.IsInfinity(offsetMeters))
                ? Mathf.Clamp(offsetMeters, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters)
                : 0f;
            if (Mathf.Approximately(_eyeLevelOffsetMeters, clamped)) return;
            _eyeLevelOffsetMeters = clamped;
            SetView(currentView, standingSubPreset, immediate: immediate || !Application.isPlaying || !_initialized);
        }

        public void ConfigureReferences(Camera cam, Volume vol, MonoBehaviour urp = null)
        {
            targetCamera = cam;
            studioVolume = vol;
            urpSetup = urp;
        }

        public void SetView(string viewOrPresetName, bool isSeatedMode, bool immediate = false)
        {
            CameraViewAngle angle = ParseViewAngle(viewOrPresetName, isSeatedMode, out string subPreset);
            SetView(angle, subPreset, immediate);
        }

        public void SetView(CameraViewAngle angle, string standingSub = "full", bool immediate = false)
        {
            ResolveReferences();
            currentView = angle;
            if (!string.IsNullOrWhiteSpace(standingSub))
            {
                standingSubPreset = standingSub.Trim().ToLowerInvariant();
            }

            ComputeCameraPose(angle, standingSubPreset, _isOverlayFraming, _isOverlayFraming ? 0f : _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov, out _goalBokehEnabled, _isDanceMode, _eyeLevelOffsetMeters);
            ApplyBackgroundBokeh(_goalBokehEnabled);

            if (targetCamera == null) return;

            if (immediate || !Application.isPlaying || !_initialized)
            {
                _initialized = true;
                _currentTarget = _goalTarget;
                _danceGoalRollDeg = 0f;
                _currentRollDeg = 0f;
                _posVelocity = Vector3.zero;
                _targetVelocity = Vector3.zero;
                _fovVelocity = 0f;
                _rollVelocity = 0f;
                targetCamera.fieldOfView = _goalFov;
                targetCamera.transform.position = _goalPos;
                targetCamera.transform.LookAt(_goalTarget);
            }
        }

        public void SetGroupDanceFraming(Vector3 lookCenter, float distanceMeters, float fovDeg, bool immediate = false)
        {
            if (float.IsNaN(lookCenter.x) || float.IsNaN(lookCenter.y) || float.IsNaN(lookCenter.z) ||
                float.IsInfinity(lookCenter.x) || float.IsInfinity(lookCenter.y) || float.IsInfinity(lookCenter.z))
            {
                lookCenter = new Vector3(0f, 0.78f, 0f);
            }

            _hasGroupDanceOverride = true;
            _groupLookCenter = lookCenter;
            _groupDistanceMeters = (!float.IsNaN(distanceMeters) && !float.IsInfinity(distanceMeters))
                ? Mathf.Clamp(distanceMeters, 2.0f, 18.0f)
                : 4.78f;
            _groupFovDeg = (!float.IsNaN(fovDeg) && !float.IsInfinity(fovDeg))
                ? Mathf.Clamp(fovDeg, 18f, 65f)
                : 32f;

            if (_isDanceMode && !_isOverlayFraming)
            {
                ComputeGroupWidePose(_groupLookCenter, _groupDistanceMeters, _groupFovDeg, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov);
                ApplyBackgroundBokeh(false);
                if ((immediate || !Application.isPlaying || !_initialized) && targetCamera != null)
                {
                    SnapCameraImmediate(_goalPos, _goalTarget, _goalFov);
                }
            }
        }

        public void SetGroupSoloistTarget(Vector3? soloistPelvisWorld)
        {
            if (soloistPelvisWorld.HasValue)
            {
                Vector3 p = soloistPelvisWorld.Value;
                if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) ||
                    float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z))
                {
                    _groupSoloistPelvisWorld = null;
                    return;
                }
            }
            _groupSoloistPelvisWorld = soloistPelvisWorld;
        }

        public void ClearGroupDanceFraming()
        {
            _hasGroupDanceOverride = false;
            _groupSoloistPelvisWorld = null;
            if (_isDanceMode)
            {
                SetView(CameraViewAngle.Standing, "full", immediate: !Application.isPlaying);
            }
        }

        public void SetExternalCameraOverride(
            Vector3 pos,
            Vector3 target,
            float fov,
            float rollDeg,
            bool immediate,
            float? dofStart = null,
            float? dofEnd = null,
            float? dofMaxRadius = null)
        {
            ResolveReferences();

            if (float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z) ||
                float.IsInfinity(pos.x) || float.IsInfinity(pos.y) || float.IsInfinity(pos.z))
            {
                pos = _goalPos;
            }
            if (float.IsNaN(target.x) || float.IsNaN(target.y) || float.IsNaN(target.z) ||
                float.IsInfinity(target.x) || float.IsInfinity(target.y) || float.IsInfinity(target.z))
            {
                target = _goalTarget;
            }
            float safeFov = (!float.IsNaN(fov) && !float.IsInfinity(fov)) ? Mathf.Clamp(fov, 10f, 110f) : 28f;
            float safeRoll = (!float.IsNaN(rollDeg) && !float.IsInfinity(rollDeg)) ? Mathf.Clamp(rollDeg, -180f, 180f) : 0f;

            _hasExternalCameraOverride = true;
            _extCamPos = pos;
            _extCamTarget = target;
            _extCamFov = safeFov;
            _extCamRollDeg = safeRoll;
            _goalPos = pos;
            _goalTarget = target;
            _goalFov = safeFov;

            if (dofStart.HasValue || dofEnd.HasValue || dofMaxRadius.HasValue)
            {
                _bokehOverrideActive = false;
                _bokehOwnedByExternalOverride = false;
                ApplyExternalDofOverride(dofStart, dofEnd, dofMaxRadius);
            }
            else if (_extHasDofOverride && !_bokehOverrideActive)
            {
                RestoreSavedDofState();
            }

            if (targetCamera != null && (immediate || !Application.isPlaying || !_initialized))
            {
                SnapExternalCameraImmediate(_extCamPos, _extCamTarget, _extCamFov, _extCamRollDeg);
            }
        }

        /// <summary>
        /// Activates physically-based URP 17.6 Bokeh Depth of Field with optional critically-damped
        /// eye-bone autofocus (via GetAvatarEyeWorldPosition). Preserves DeskHeadRestAsmr Gaussian DoF
        /// and Overlay transparency, and snapshots prior DoF state for lossless restoration.
        /// </summary>
        public void SetBokehDofOverride(
            bool autoFocusEye,
            float manualFocusDistanceMeters,
            float apertureFStop,
            float focalLengthMm,
            bool immediate = false,
            bool ownedByExternalOverride = false,
            int bladeCount = 7,
            float bladeCurvature = 0.9f)
        {
            ResolveReferences();

            // Protect Option 1 Visible-Hands ASMR (Gaussian DoF) and Overlay framing (no post-processing)
            if (_isOverlayFraming || (!_isDanceMode && currentView == CameraViewAngle.DeskHeadRestAsmr))
            {
                return;
            }

            VolumeProfile prof = ResolveVolumeProfile();
            if (prof == null || !prof.TryGet<DepthOfField>(out var dof) || dof == null) return;

            EnsureSavedDofState(dof);

            float safeAperture = (!float.IsNaN(apertureFStop) && !float.IsInfinity(apertureFStop))
                ? Mathf.Clamp(apertureFStop, 1.8f, 8.0f)
                : 2.8f;
            float safeFocal = (!float.IsNaN(focalLengthMm) && !float.IsInfinity(focalLengthMm))
                ? Mathf.Clamp(focalLengthMm, 35f, 85f)
                : 50f;
            float safeManualDist = (!float.IsNaN(manualFocusDistanceMeters) && !float.IsInfinity(manualFocusDistanceMeters))
                ? Mathf.Clamp(manualFocusDistanceMeters, 0.35f, 12.0f)
                : 2.0f;

            bool wasActive = _bokehOverrideActive;
            _bokehOverrideActive = true;
            _bokehOwnedByExternalOverride = ownedByExternalOverride;
            _bokehAutoFocusEye = autoFocusEye;
            _bokehTargetFocusDistance = safeManualDist;
            _bokehAperture = safeAperture;
            _bokehFocalLength = safeFocal;
            _bokehBladeCount = Mathf.Clamp(bladeCount, 3, 9);
            _bokehBladeCurvature = Mathf.Clamp01(bladeCurvature);

            float desiredDist = ComputeDesiredBokehFocusDistance();
            if (immediate || !wasActive)
            {
                _bokehCurrentFocusDistance = desiredDist;
                _bokehFocusVelocity = 0f;
            }

            dof.active = true;
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(_bokehCurrentFocusDistance);
            dof.aperture.Override(_bokehAperture);
            dof.focalLength.Override(_bokehFocalLength);
            dof.bladeCount.Override(_bokehBladeCount);
            dof.bladeCurvature.Override(_bokehBladeCurvature);
            dof.bladeRotation.Override(0f);
            _extHasDofOverride = ownedByExternalOverride;
        }

        public void ClearBokehDofOverride(bool onlyIfOwnedByExternal = false)
        {
            if (!_bokehOverrideActive) return;
            if (onlyIfOwnedByExternal && !_bokehOwnedByExternalOverride) return;

            _bokehOverrideActive = false;
            _bokehOwnedByExternalOverride = false;
            _bokehFocusVelocity = 0f;

            bool restored = RestoreSavedDofState();
            if (!restored || _goalBokehEnabled)
            {
                ApplyBackgroundBokeh(_goalBokehEnabled);
            }
        }

        public void ClearExternalCameraOverride()
        {
            if (!_hasExternalCameraOverride && !_extHasDofOverride && !(_bokehOverrideActive && _bokehOwnedByExternalOverride)) return;
            _hasExternalCameraOverride = false;
            _extCamRollDeg = 0f;

            bool restoreDof = _extHasDofOverride || (_bokehOverrideActive && _bokehOwnedByExternalOverride);
            if (_bokehOverrideActive && _bokehOwnedByExternalOverride)
            {
                _bokehOverrideActive = false;
                _bokehOwnedByExternalOverride = false;
                _bokehFocusVelocity = 0f;
            }

            bool restoredSavedDof = restoreDof && RestoreSavedDofState();

            if (_isDanceMode)
            {
                if (_hasGroupDanceOverride && !_isOverlayFraming)
                {
                    ComputeGroupWidePose(_groupLookCenter, _groupDistanceMeters, _groupFovDeg, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov);
                }
                else
                {
                    ComputeCameraPose(CameraViewAngle.Standing, "full", _isOverlayFraming, _isOverlayFraming ? 0f : _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov, out _goalBokehEnabled, isDanceMode: true, _eyeLevelOffsetMeters);
                }
                if (restoreDof && !restoredSavedDof && !_bokehOverrideActive) ApplyBackgroundBokeh(false);
                if (!Application.isPlaying && targetCamera != null)
                {
                    SnapCameraImmediate(_goalPos, _goalTarget, _goalFov);
                }
            }
            else
            {
                ComputeCameraPose(currentView, standingSubPreset, _isOverlayFraming, _isOverlayFraming ? 0f : _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov, out _goalBokehEnabled, _isDanceMode, _eyeLevelOffsetMeters);
                if (restoreDof && (!_bokehOverrideActive) && (!restoredSavedDof || _goalBokehEnabled))
                {
                    ApplyBackgroundBokeh(_goalBokehEnabled);
                }
                if (!Application.isPlaying && targetCamera != null)
                {
                    SnapCameraImmediate(_goalPos, _goalTarget, _goalFov);
                }
            }
        }

        public void SetDanceMode(bool active, bool immediate = false)
        {
            if (active && !_isDanceMode)
            {
                _preDanceView = currentView;
                _preDanceSubPreset = standingSubPreset;
                _hasPreDanceView = true;
            }

            _isDanceMode = active;
            _mvBeatCounter = 0;
            _mvShotIndex = 0;
            _mvShotElapsed = 0f;
            _prevBeatHigh = false;
            _lastVmdCutFrame = -1;
            _danceGoalRollDeg = 0f;
            _hasSmoothedDancePelvis = false;
            _smoothedDancePelvis = Vector3.zero;
            _hasOneTakeClock = false;
            _oneTakeClockSec = 0f;

            if (active)
            {
                if (_hasGroupDanceOverride && !_isOverlayFraming)
                {
                    ResolveReferences();
                    currentView = CameraViewAngle.Standing;
                    standingSubPreset = "full";
                    ComputeGroupWidePose(_groupLookCenter, _groupDistanceMeters, _groupFovDeg, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov);
                    _goalBokehEnabled = false;
                    ApplyBackgroundBokeh(false);
                    if ((immediate || !Application.isPlaying || !_initialized) && targetCamera != null)
                    {
                        SnapCameraImmediate(_goalPos, _goalTarget, _goalFov);
                    }
                }
                else
                {
                    SetView(CameraViewAngle.Standing, "full", immediate);
                }
            }
            else
            {
                _hasGroupDanceOverride = false;
                _groupSoloistPelvisWorld = null;
                CameraViewAngle restoreView = _hasPreDanceView ? _preDanceView : currentView;
                string restoreSub = _hasPreDanceView ? _preDanceSubPreset : standingSubPreset;
                _hasPreDanceView = false;
                SetView(restoreView, restoreSub, immediate);
            }
        }

        public void SetDynamicMvCamera(bool enabled)
        {
            if (dynamicMvCameraEnabled == enabled) return;
            dynamicMvCameraEnabled = enabled;
            if (!dynamicMvCameraEnabled) _danceGoalRollDeg = 0f;
            OnDynamicMvCameraChanged?.Invoke(dynamicMvCameraEnabled);
            if (_isDanceMode && !dynamicMvCameraEnabled)
            {
                if (_hasGroupDanceOverride && !_isOverlayFraming)
                {
                    ComputeGroupWidePose(_groupLookCenter, _groupDistanceMeters, _groupFovDeg, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov);
                }
                else
                {
                    SetView(CameraViewAngle.Standing, "full", immediate: false);
                }
            }
        }

        public void ToggleDynamicMvCamera()
        {
            SetDynamicMvCamera(!dynamicMvCameraEnabled);
        }

        public void SetMvCameraStyle(DanceMvCameraStyle style)
        {
            if (mvCameraStyle == style) return;
            mvCameraStyle = style;
            _mvShotElapsed = 0f;
            _mvBeatCounter = 0;
            _hasOneTakeClock = false;
            _oneTakeClockSec = 0f;
            if (mvCameraStyle == DanceMvCameraStyle.FixedFullStage)
            {
                _danceGoalRollDeg = 0f;
            }
            OnMvCameraStyleChanged?.Invoke(mvCameraStyle);
        }

        public DanceMvCameraStyle CycleMvCameraStyle()
        {
            DanceMvCameraStyle next = mvCameraStyle switch
            {
                DanceMvCameraStyle.KpopChoreoBroadcast => DanceMvCameraStyle.StudioChoomOneTake,
                DanceMvCameraStyle.StudioChoomOneTake => DanceMvCameraStyle.FixedFullStage,
                _ => DanceMvCameraStyle.KpopChoreoBroadcast
            };
            SetMvCameraStyle(next);
            return next;
        }

        public bool TryGetAvatarEyeWorldPosition(out Vector3 eyeWorld)
        {
            MiyukiAvatarPoseCompositor comp = _context?.PoseCompositor;
            if (comp != null)
            {
                if (comp.LeftEyeBone != null && comp.RightEyeBone != null)
                {
                    eyeWorld = (comp.LeftEyeBone.position + comp.RightEyeBone.position) * 0.5f;
                    return true;
                }
                if (comp.LeftEyeBone != null)
                {
                    eyeWorld = comp.LeftEyeBone.position;
                    return true;
                }
                if (comp.RightEyeBone != null)
                {
                    eyeWorld = comp.RightEyeBone.position;
                    return true;
                }
                if (comp.HeadBone != null)
                {
                    eyeWorld = comp.HeadBone.position + Vector3.up * 0.06f;
                    return true;
                }
            }

            Animator anim = _context?.Animator;
            if (anim != null && anim.isHuman)
            {
                Transform lEye = anim.GetBoneTransform(HumanBodyBones.LeftEye);
                Transform rEye = anim.GetBoneTransform(HumanBodyBones.RightEye);
                if (lEye != null && rEye != null)
                {
                    eyeWorld = (lEye.position + rEye.position) * 0.5f;
                    return true;
                }
                if (lEye != null)
                {
                    eyeWorld = lEye.position;
                    return true;
                }
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                if (head != null)
                {
                    eyeWorld = head.position + Vector3.up * 0.06f;
                    return true;
                }
            }

            if (_context?.AvatarRoot != null)
            {
                eyeWorld = _context.AvatarRoot.transform.position +
                           Vector3.up * (AvatarCalibrationProfile.ReferenceEyeHeightMeters + _eyeLevelOffsetMeters);
                return true;
            }

            eyeWorld = new Vector3(0f, AvatarCalibrationProfile.ReferenceEyeHeightMeters + _eyeLevelOffsetMeters, 0f);
            return false;
        }

        public Vector3 GetAvatarEyeWorldPosition()
        {
            TryGetAvatarEyeWorldPosition(out Vector3 eyeWorld);
            return eyeWorld;
        }

        public void PreviewMvShot(int shotIndex, float phase01 = 0.5f, Vector3? focusPelvisWorld = null)
        {
            _mvShotIndex = Mathf.Abs(shotIndex) % BuiltInMvShotCount;
            float horiz = _isOverlayFraming ? 0f : _screenHorizontalOffset;
            float rollDeg = 0f;
            if (_hasGroupDanceOverride && !_isOverlayFraming)
            {
                ComputeGroupMvShot(_mvShotIndex, Mathf.Clamp01(phase01), _groupLookCenter, _groupDistanceMeters, _groupFovDeg, _groupSoloistPelvisWorld, horiz, out _goalPos, out _goalTarget, out _goalFov);
            }
            else
            {
                ComputeBuiltInMvShot(_mvShotIndex, Mathf.Clamp01(phase01), focusPelvisWorld ?? Vector3.zero, horiz, out _goalPos, out _goalTarget, out _goalFov, _eyeLevelOffsetMeters, out rollDeg, beatPulse01: 0f);
            }
            _danceGoalRollDeg = rollDeg;
            if (targetCamera != null)
            {
                SnapCameraImmediateWithRoll(_goalPos, _goalTarget, _goalFov, rollDeg);
            }
        }

        public void StepDanceCamera(float dt, float danceElapsedSec, float beatPulse01, Vector3? focusPelvisWorld, VmdMotionData activeVmdCam)
        {
            StepDanceCamera(dt, danceElapsedSec, beatPulse01, focusPelvisWorld, activeVmdCam, null);
        }

        public void StepDanceCamera(float dt, float danceElapsedSec, float beatPulse01, Vector3? focusPelvisWorld, VmdMotionData activeVmdCam, Vector3? focusForwardWorld)
        {
            if (_hasExternalCameraOverride)
            {
                if (targetCamera == null) return;
                if (!_initialized) _initialized = true;
                _goalPos = _extCamPos;
                _goalTarget = _extCamTarget;
                _goalFov = _extCamFov;
                Step(dt);
                return;
            }
            if (!_isDanceMode || targetCamera == null) return;
            if (!_initialized) _initialized = true;

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            Vector3 rawPelvis = focusPelvisWorld ?? Vector3.zero;
            Vector3 pelvis = SmoothDancePelvis(rawPelvis, safeDt);

            if (_isOverlayFraming)
            {
                float eyeShift = Mathf.Clamp(_eyeLevelOffsetMeters, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters) * 0.5f;
                float trackX = Mathf.Clamp(pelvis.x * 0.55f, -0.05f, 0.05f);
                _goalPos = new Vector3(trackX, 0.90f + eyeShift, 4.18f);
                _goalTarget = new Vector3(trackX, 0.86f + eyeShift, 0f);
                _goalFov = 29f;
                _danceGoalRollDeg = 0f;
                Step(safeDt);
                return;
            }

            if (dynamicMvCameraEnabled)
            {
                if (activeVmdCam != null && activeVmdCam.HasCameraTrack && VmdMotionParser.TryEvaluateCamera(activeVmdCam, danceElapsedSec, out VmdEvaluatedCamera cam))
                {
                    Vector3 offsetRight = Vector3.zero;
                    if (Mathf.Abs(_screenHorizontalOffset) > 1e-5f)
                    {
                        Vector3 fwd = (cam.Target - cam.Position);
                        if (fwd.sqrMagnitude > 1e-5f)
                        {
                            Vector3 right = Vector3.Cross(Vector3.up, fwd.normalized);
                            if (right.sqrMagnitude > 1e-5f) offsetRight = right.normalized * _screenHorizontalOffset;
                        }
                    }

                    _goalPos = cam.Position + offsetRight;
                    _goalTarget = cam.Target + offsetRight;
                    _goalFov = Mathf.Clamp(cam.Fov, 14f, 65f);
                    _danceGoalRollDeg = 0f;

                    if (cam.IsCut && cam.KeyframeIndex != _lastVmdCutFrame)
                    {
                        _lastVmdCutFrame = cam.KeyframeIndex;
                        SnapCameraImmediate(_goalPos, _goalTarget, _goalFov);
                        return;
                    }

                    Step(safeDt);
                    return;
                }

                if (mvCameraStyle == DanceMvCameraStyle.FixedFullStage)
                {
                    _danceGoalRollDeg = 0f;
                    if (_hasGroupDanceOverride)
                    {
                        ComputeGroupWidePose(_groupLookCenter, _groupDistanceMeters, _groupFovDeg, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov);
                    }
                    else
                    {
                        ComputeBuiltInMvShot(0, 0.5f, pelvis, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov, _eyeLevelOffsetMeters, out _, beatPulse01: 0f);
                    }
                    Step(safeDt);
                    return;
                }

                if (mvCameraStyle == DanceMvCameraStyle.StudioChoomOneTake)
                {
                    if (!_hasOneTakeClock)
                    {
                        _oneTakeClockSec = Mathf.Max(0f, danceElapsedSec);
                        _hasOneTakeClock = true;
                    }
                    else
                    {
                        _oneTakeClockSec += safeDt;
                    }
                    ComputeOneTakeSteadicamPose(
                        _oneTakeClockSec,
                        pelvis,
                        _hasGroupDanceOverride,
                        _groupLookCenter,
                        _groupDistanceMeters,
                        _groupFovDeg,
                        _screenHorizontalOffset,
                        _eyeLevelOffsetMeters,
                        beatPulse01,
                        out _goalPos,
                        out _goalTarget,
                        out _goalFov,
                        out _danceGoalRollDeg);
                    Step(safeDt);
                    return;
                }

                // K-Pop Choreography Broadcast: 6 curved spline shots with crisp beat-synced hard cuts & spin-safe close-up guard
                _mvShotElapsed += safeDt;
                bool beatHigh = beatPulse01 >= 0.60f;
                if (beatHigh && !_prevBeatHigh)
                {
                    _mvBeatCounter++;
                }
                _prevBeatHigh = beatHigh;

                bool didCut = false;
                if (_mvBeatCounter >= 8 || _mvShotElapsed >= 4.0f)
                {
                    int nextShot = (_mvShotIndex + 1) % BuiltInMvShotCount;
                    // Spin-safe close-up guard: never hard-cut to upper close-up while dancer faces away from front camera
                    if (nextShot == 3 && focusForwardWorld.HasValue && focusForwardWorld.Value.z < -0.25f)
                    {
                        nextShot = 4;
                    }
                    _mvShotIndex = nextShot;
                    _mvBeatCounter = 0;
                    _mvShotElapsed = 0f;
                    didCut = true;
                }

                float shotPhase = Mathf.Clamp01(_mvShotElapsed / 4.0f);
                if (_hasGroupDanceOverride)
                {
                    ComputeGroupMvShot(_mvShotIndex, shotPhase, _groupLookCenter, _groupDistanceMeters, _groupFovDeg, _groupSoloistPelvisWorld, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov);
                    _danceGoalRollDeg = 0f;
                }
                else
                {
                    ComputeBuiltInMvShot(_mvShotIndex, shotPhase, pelvis, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov, _eyeLevelOffsetMeters, out _danceGoalRollDeg, beatPulse01);
                }

                if (didCut)
                {
                    SnapCameraImmediateWithRoll(_goalPos, _goalTarget, _goalFov, _danceGoalRollDeg);
                    StepBokehAutoFocus(safeDt);
                    return;
                }

                Step(safeDt);
                return;
            }

            _danceGoalRollDeg = 0f;
            if (_hasGroupDanceOverride)
            {
                ComputeGroupWidePose(_groupLookCenter, _groupDistanceMeters, _groupFovDeg, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov);
            }
            else
            {
                ComputeCameraPose(CameraViewAngle.Standing, "full", false, _screenHorizontalOffset, out _goalPos, out _goalTarget, out _goalFov, out _, isDanceMode: true, eyeLevelOffsetMeters: _eyeLevelOffsetMeters);
            }
            Step(safeDt);
        }

        private Vector3 SmoothDancePelvis(Vector3 rawPelvis, float safeDt)
        {
            if (!_hasSmoothedDancePelvis || safeDt <= 1e-5f)
            {
                _smoothedDancePelvis = rawPelvis;
                _hasSmoothedDancePelvis = true;
                return _smoothedDancePelvis;
            }

            float xzAlpha = 1f - Mathf.Exp(-safeDt * 4.5f);
            float x = Mathf.Lerp(_smoothedDancePelvis.x, rawPelvis.x, xzAlpha);
            float z = Mathf.Lerp(_smoothedDancePelvis.z, rawPelvis.z, xzAlpha);

            // Soft +/-0.08m vertical deadzone around reference pelvis height so hip pops do not bob the horizon
            float y = _smoothedDancePelvis.y;
            float dy = rawPelvis.y - y;
            if (Mathf.Abs(dy) > 0.08f)
            {
                float excess = dy - Mathf.Sign(dy) * 0.08f;
                y += excess * (1f - Mathf.Exp(-safeDt * 3.0f));
            }

            _smoothedDancePelvis = new Vector3(x, y, z);
            return _smoothedDancePelvis;
        }

        private void SnapCameraImmediate(Vector3 pos, Vector3 target, float fov)
        {
            SnapCameraImmediateWithRoll(pos, target, fov, 0f);
        }

        private void SnapCameraImmediateWithRoll(Vector3 pos, Vector3 target, float fov, float rollDeg)
        {
            _initialized = true;
            _currentTarget = target;
            _currentRollDeg = rollDeg;
            _posVelocity = Vector3.zero;
            _targetVelocity = Vector3.zero;
            _fovVelocity = 0f;
            _rollVelocity = 0f;
            if (targetCamera != null)
            {
                targetCamera.fieldOfView = fov;
                targetCamera.transform.position = pos;
                targetCamera.transform.LookAt(_currentTarget);
                if (Mathf.Abs(rollDeg) > 1e-4f)
                {
                    targetCamera.transform.Rotate(0f, 0f, rollDeg, Space.Self);
                }
            }
        }

        private static void ComputeGroupWidePose(
            Vector3 lookCenter,
            float distanceMeters,
            float fovDeg,
            float screenHorizontalOffset,
            out Vector3 pos,
            out Vector3 target,
            out float fov)
        {
            target = lookCenter;
            pos = lookCenter + new Vector3(0f, 0.28f, distanceMeters);
            fov = fovDeg;
            ApplyHorizontalOffset(ref pos, ref target, screenHorizontalOffset);
        }

        public static void ComputeGroupMvShot(
            int shotIndex,
            float phase01,
            Vector3 lookCenter,
            float groupDistanceMeters,
            float groupFovDeg,
            Vector3? soloistPelvisWorld,
            float screenHorizontalOffset,
            out Vector3 pos,
            out Vector3 target,
            out float fov)
        {
            float scale = Mathf.Max(1.0f, groupDistanceMeters / 4.78f);
            int idx = Mathf.Abs(shotIndex) % BuiltInMvShotCount;
            if (soloistPelvisWorld.HasValue && (idx == 1 || idx == 3))
            {
                Vector3 solo = soloistPelvisWorld.Value;
                if (idx == 1)
                {
                    target = new Vector3(solo.x, solo.y + 0.05f, solo.z);
                    pos = solo + new Vector3(Mathf.Lerp(0.52f, 0.22f, phase01), -0.22f, 2.85f);
                    fov = 28f;
                }
                else
                {
                    target = new Vector3(solo.x, solo.y + 0.34f, solo.z);
                    pos = solo + new Vector3(Mathf.Lerp(-0.32f, 0.26f, phase01), 0.38f, 1.85f);
                    fov = 26f;
                }
            }
            else
            {
                switch (idx)
                {
                    case 1:
                        target = lookCenter + new Vector3(0f, 0.14f, 0f);
                        pos = lookCenter + new Vector3(Mathf.Lerp(0.75f, 0.30f, phase01) * scale, -0.06f, groupDistanceMeters * 0.94f);
                        fov = groupFovDeg;
                        break;
                    case 2:
                        target = lookCenter;
                        pos = lookCenter + new Vector3(Mathf.Lerp(-1.35f, 1.35f, phase01) * scale, 0.34f, groupDistanceMeters * 0.96f);
                        fov = groupFovDeg;
                        break;
                    case 3:
                        target = lookCenter;
                        pos = lookCenter + new Vector3(Mathf.Lerp(-0.65f, 0.65f, phase01) * scale, 0.56f, groupDistanceMeters * 1.02f);
                        fov = groupFovDeg;
                        break;
                    case 4:
                        // High-angle diagonal formation crane
                        target = lookCenter + new Vector3(0f, 0.08f, 0f);
                        pos = lookCenter + new Vector3(Mathf.Lerp(-1.60f, -0.45f, phase01) * scale, 0.92f, groupDistanceMeters * 0.95f);
                        fov = groupFovDeg;
                        break;
                    case 5:
                        // Low sweeping footwork glide across group line
                        target = lookCenter + new Vector3(0f, -0.08f, 0f);
                        pos = lookCenter + new Vector3(Mathf.Lerp(-1.10f, 1.10f, phase01) * scale, -0.26f, groupDistanceMeters * 0.92f);
                        fov = groupFovDeg;
                        break;
                    default:
                        target = lookCenter;
                        pos = lookCenter + new Vector3(Mathf.Sin(phase01 * Mathf.PI * 2f) * 0.26f * scale, 0.28f, groupDistanceMeters);
                        fov = groupFovDeg;
                        break;
                }
            }

            ApplyHorizontalOffset(ref pos, ref target, screenHorizontalOffset);
        }

        private static void ApplyHorizontalOffset(ref Vector3 pos, ref Vector3 target, float screenHorizontalOffset)
        {
            if (Mathf.Abs(screenHorizontalOffset) <= 1e-5f) return;
            Vector3 fwd = target - pos;
            if (fwd.sqrMagnitude <= 1e-6f) return;
            Vector3 screenRight = Vector3.Cross(Vector3.up, fwd.normalized);
            if (screenRight.sqrMagnitude <= 1e-6f) return;
            screenRight.Normalize();
            pos += screenRight * screenHorizontalOffset;
            target += screenRight * screenHorizontalOffset;
        }

        public static void ComputeBuiltInMvShot(
            int shotIndex,
            float phase01,
            Vector3 pelvisWorld,
            float screenHorizontalOffset,
            out Vector3 pos,
            out Vector3 target,
            out float fov)
        {
            ComputeBuiltInMvShot(shotIndex, phase01, pelvisWorld, screenHorizontalOffset, out pos, out target, out fov, 0f, out _, 0f);
        }

        public static void ComputeBuiltInMvShot(
            int shotIndex,
            float phase01,
            Vector3 pelvisWorld,
            float screenHorizontalOffset,
            out Vector3 pos,
            out Vector3 target,
            out float fov,
            float eyeLevelOffsetMeters)
        {
            ComputeBuiltInMvShot(shotIndex, phase01, pelvisWorld, screenHorizontalOffset, out pos, out target, out fov, eyeLevelOffsetMeters, out _, 0f);
        }

        public static void ComputeBuiltInMvShot(
            int shotIndex,
            float phase01,
            Vector3 pelvisWorld,
            float screenHorizontalOffset,
            out Vector3 pos,
            out Vector3 target,
            out float fov,
            float eyeLevelOffsetMeters,
            out float rollDeg,
            float beatPulse01 = 0f)
        {
            float p = Mathf.Clamp01(phase01);
            float easedP = Mathf.SmoothStep(0f, 1f, p);
            float px = Mathf.Clamp(pelvisWorld.x * 0.45f, -0.38f, 0.38f);
            float pz = Mathf.Clamp(pelvisWorld.z * 0.30f, -0.30f, 0.30f);
            float clampedEye = Mathf.Clamp(eyeLevelOffsetMeters, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters);
            int normalizedShot = Math.Abs(shotIndex) % BuiltInMvShotCount;
            rollDeg = 0f;

            switch (normalizedShot)
            {
                case 1:
                {
                    // Curved low-angle hero push-in arc (zero-alloc Centripetal Catmull-Rom)
                    float yBase = 0.64f + clampedEye * 0.60f;
                    Vector3 w0 = new Vector3(px + 0.68f, yBase, pz + 3.48f);
                    Vector3 w1 = new Vector3(px + 0.52f, yBase + 0.03f, pz + 3.31f);
                    Vector3 w2 = new Vector3(px + 0.36f, yBase + 0.06f, pz + 3.14f);
                    Vector3 w3 = new Vector3(px + 0.22f, yBase + 0.08f, pz + 2.98f);
                    pos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    target = new Vector3(px, 0.92f + clampedEye * 0.60f, pz);
                    fov = 28.5f;
                    rollDeg = Mathf.Lerp(-2.6f, -1.2f, easedP);
                    break;
                }
                case 2:
                {
                    // Constant-radius sweeping idol orbit arc
                    const float radius = 3.45f;
                    float y0 = 1.00f + clampedEye * 0.60f;
                    Vector3 w0 = new Vector3(px + Mathf.Sin(-0.48f) * radius, y0, pz + Mathf.Cos(-0.48f) * radius);
                    Vector3 w1 = new Vector3(px + Mathf.Sin(-0.16f) * radius, y0 + 0.05f, pz + Mathf.Cos(-0.16f) * radius);
                    Vector3 w2 = new Vector3(px + Mathf.Sin(0.16f) * radius, y0 + 0.10f, pz + Mathf.Cos(0.16f) * radius);
                    Vector3 w3 = new Vector3(px + Mathf.Sin(0.48f) * radius, y0 + 0.14f, pz + Mathf.Cos(0.48f) * radius);
                    pos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    target = new Vector3(px, 0.88f + clampedEye * 0.60f, pz);
                    fov = 28f;
                    rollDeg = Mathf.Lerp(2.2f, -2.2f, easedP);
                    break;
                }
                case 3:
                {
                    // Expressive upper idol close-up with safe Z lens clearance and exact eye-level tracking
                    float zSafe = Mathf.Max(1.98f, pelvisWorld.z + 1.85f);
                    float yClose = 1.32f + clampedEye;
                    Vector3 w0 = new Vector3(px - 0.34f, yClose, zSafe + 0.04f);
                    Vector3 w1 = new Vector3(px - 0.12f, yClose, zSafe);
                    Vector3 w2 = new Vector3(px + 0.10f, yClose, zSafe);
                    Vector3 w3 = new Vector3(px + 0.28f, yClose, zSafe + 0.04f);
                    pos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    target = new Vector3(px, 1.24f + clampedEye, pz);
                    fov = 26f;
                    rollDeg = 1.6f;
                    break;
                }
                case 4:
                {
                    // High-angle diagonal choreography crane (K-pop broadcast formation sweep with full head-to-boot HUD clearance)
                    float yTop = 1.62f + clampedEye * 0.45f;
                    Vector3 w0 = new Vector3(px - 1.48f, yTop, pz + 4.18f);
                    Vector3 w1 = new Vector3(px - 1.14f, yTop - 0.04f, pz + 4.06f);
                    Vector3 w2 = new Vector3(px - 0.82f, yTop - 0.09f, pz + 3.96f);
                    Vector3 w3 = new Vector3(px - 0.52f, yTop - 0.14f, pz + 3.88f);
                    pos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    target = new Vector3(px, 0.70f + clampedEye * 0.45f, pz);
                    fov = 29f;
                    rollDeg = Mathf.Lerp(-1.8f, 1.4f, easedP);
                    break;
                }
                case 5:
                {
                    // Low footwork choreography glide showcasing grounded steps and stage reflections with full head-to-boot clearance
                    float yFoot = 0.50f + clampedEye * 0.30f;
                    Vector3 w0 = new Vector3(px - 0.96f, yFoot, pz + 4.40f);
                    Vector3 w1 = new Vector3(px - 0.32f, yFoot + 0.03f, pz + 4.26f);
                    Vector3 w2 = new Vector3(px + 0.32f, yFoot + 0.06f, pz + 4.24f);
                    Vector3 w3 = new Vector3(px + 0.96f, yFoot + 0.08f, pz + 4.34f);
                    pos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    target = new Vector3(px, 0.62f + clampedEye * 0.35f, pz);
                    fov = 29.5f;
                    rollDeg = Mathf.Lerp(2.0f, -2.0f, easedP);
                    break;
                }
                default:
                    // Wide stage full-body center (frames boots + magic circle >= 24px above bottom dance HUD at 1280x720)
                    pos = new Vector3(Mathf.Sin(p * Mathf.PI * 2f) * 0.22f, 0.88f + clampedEye * 0.45f, 4.78f);
                    target = new Vector3(px, 0.60f + clampedEye * 0.45f, pz);
                    fov = 29f;
                    rollDeg = 0f;
                    break;
            }

            if (beatPulse01 > 1e-4f)
            {
                fov = Mathf.Clamp(fov - Mathf.Clamp01(beatPulse01) * 1.15f, 18f, 45f);
            }

            ApplyHorizontalOffset(ref pos, ref target, screenHorizontalOffset);
        }

        public static void ComputeOneTakeSteadicamPose(
            float elapsedSec,
            Vector3 pelvisWorld,
            bool isGroup,
            Vector3 groupLookCenter,
            float groupDistanceMeters,
            float groupFovDeg,
            float screenHorizontalOffset,
            float eyeLevelOffsetMeters,
            float beatPulse01,
            out Vector3 pos,
            out Vector3 target,
            out float fov,
            out float rollDeg)
        {
            float t = Mathf.Max(0f, elapsedSec);
            float clampedEye = Mathf.Clamp(eyeLevelOffsetMeters, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters);
            float yaw = 0.42f * Mathf.Sin(t * (Mathf.PI * 2f / 16f));
            float baseDist = isGroup ? Mathf.Max(3.6f, groupDistanceMeters * 0.96f) : 3.95f;
            float dist = baseDist + (isGroup ? 0.35f : 0.55f) * Mathf.Cos(t * (Mathf.PI * 2f / 12f));
            float baseY = isGroup ? groupLookCenter.y + 0.22f : 0.92f + clampedEye * 0.5f;
            float camY = baseY + 0.22f * Mathf.Sin(t * (Mathf.PI * 2f / 10f));

            Vector3 center = isGroup
                ? groupLookCenter
                : new Vector3(Mathf.Clamp(pelvisWorld.x * 0.50f, -0.40f, 0.40f), 0.82f + clampedEye * 0.5f, Mathf.Clamp(pelvisWorld.z * 0.30f, -0.30f, 0.30f));

            pos = new Vector3(center.x + Mathf.Sin(yaw) * dist, camY, center.z + Mathf.Cos(yaw) * dist);
            target = center;
            float baseFov = isGroup ? groupFovDeg : 28.5f;
            fov = Mathf.Clamp(baseFov - Mathf.Clamp01(beatPulse01) * 0.85f, 18f, 50f);
            rollDeg = 1.8f * Mathf.Sin(t * (Mathf.PI * 2f / 16f));

            ApplyHorizontalOffset(ref pos, ref target, screenHorizontalOffset);
        }

        public void Step(float dt)
        {
            if (targetCamera == null || !_initialized) return;
            if (_hasExternalCameraOverride)
            {
                _goalPos = _extCamPos;
                _goalTarget = _extCamTarget;
                _goalFov = _extCamFov;
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (safeDt <= 1e-6f) return;

            float goalRoll = _hasExternalCameraOverride
                ? _extCamRollDeg
                : (_isDanceMode && dynamicMvCameraEnabled && !_isOverlayFraming ? _danceGoalRollDeg : 0f);
            bool posDone = (targetCamera.transform.position - _goalPos).sqrMagnitude < 1e-7f;
            bool tgtDone = (_currentTarget - _goalTarget).sqrMagnitude < 1e-7f;
            bool fovDone = Mathf.Abs(targetCamera.fieldOfView - _goalFov) < 0.01f;
            bool rollDone = Mathf.Abs(_currentRollDeg - goalRoll) < 0.01f;
            if (posDone && tgtDone && fovDone && rollDone)
            {
                StepBokehAutoFocus(safeDt);
                return;
            }

            targetCamera.transform.position = Vector3.SmoothDamp(
                targetCamera.transform.position,
                _goalPos,
                ref _posVelocity,
                Mathf.Max(0.04f, positionSmoothTime),
                Mathf.Infinity,
                safeDt);

            _currentTarget = Vector3.SmoothDamp(
                _currentTarget,
                _goalTarget,
                ref _targetVelocity,
                Mathf.Max(0.04f, targetSmoothTime),
                Mathf.Infinity,
                safeDt);

            targetCamera.fieldOfView = Mathf.SmoothDamp(
                targetCamera.fieldOfView,
                _goalFov,
                ref _fovVelocity,
                Mathf.Max(0.04f, fovSmoothTime),
                Mathf.Infinity,
                safeDt);

            _currentRollDeg = Mathf.SmoothDampAngle(
                _currentRollDeg,
                goalRoll,
                ref _rollVelocity,
                Mathf.Max(0.04f, targetSmoothTime),
                Mathf.Infinity,
                safeDt);

            targetCamera.transform.LookAt(_currentTarget);
            if (Mathf.Abs(_currentRollDeg) > 1e-4f)
            {
                targetCamera.transform.Rotate(0f, 0f, _currentRollDeg, Space.Self);
            }

            // Update critically-damped Bokeh eye autofocus AFTER camera pose advances so focus plane matches exact view depth
            StepBokehAutoFocus(safeDt);
        }

        public static CameraViewAngle ParseViewAngle(string raw, bool isSeatedMode, out string subPreset)
        {
            subPreset = "upper";
            if (string.IsNullOrWhiteSpace(raw))
            {
                return isSeatedMode ? CameraViewAngle.FrontSeated : CameraViewAngle.Standing;
            }

            string n = raw.Trim().ToLowerInvariant().Replace("_", " ").Replace("-", " ");
            if (n.Contains("asmr") || n.Contains("headrest") || n.Contains("head rest") || n.Contains("closeup") || n == "face")
            {
                subPreset = "face";
                if (n.Contains("asmr") || n.Contains("headrest") || n.Contains("head rest"))
                {
                    return CameraViewAngle.DeskHeadRestAsmr;
                }
                return isSeatedMode ? CameraViewAngle.DeskHeadRestAsmr : CameraViewAngle.Standing;
            }
            if (n.Contains("3/4") || n.Contains("three") || n.Contains("quarter") || n.Contains("side") || n.Contains("work"))
            {
                return CameraViewAngle.ThreeQuarterWork;
            }
            if (n.Contains("standing") || n == "full")
            {
                subPreset = "full";
                return isSeatedMode && n == "full" ? CameraViewAngle.FrontSeated : CameraViewAngle.Standing;
            }
            if (n.Contains("front") || n == "upper")
            {
                subPreset = "upper";
                return isSeatedMode ? CameraViewAngle.FrontSeated : CameraViewAngle.Standing;
            }
            return isSeatedMode ? CameraViewAngle.FrontSeated : CameraViewAngle.Standing;
        }

        public static string ToViewName(CameraViewAngle angle) => angle switch
        {
            CameraViewAngle.FrontSeated => "Front Seated",
            CameraViewAngle.ThreeQuarterWork => "3/4 Side Work",
            CameraViewAngle.DeskHeadRestAsmr => "Desk Head-Rest ASMR Close-Up",
            _ => "Standing"
        };

        public static void ComputeCameraPose(
            CameraViewAngle angle,
            string subPreset,
            out Vector3 pos,
            out Vector3 target,
            out float fov,
            out bool backgroundBokeh)
        {
            ComputeCameraPose(angle, subPreset, false, out pos, out target, out fov, out backgroundBokeh);
        }

        public static void ComputeCameraPose(
            CameraViewAngle angle,
            string subPreset,
            bool isOverlayFraming,
            out Vector3 pos,
            out Vector3 target,
            out float fov,
            out bool backgroundBokeh)
        {
            ComputeCameraPose(angle, subPreset, isOverlayFraming, 0f, out pos, out target, out fov, out backgroundBokeh);
        }

        public static void ComputeCameraPose(
            CameraViewAngle angle,
            string subPreset,
            bool isOverlayFraming,
            float screenHorizontalOffset,
            out Vector3 pos,
            out Vector3 target,
            out float fov,
            out bool backgroundBokeh,
            bool isDanceMode = false,
            float eyeLevelOffsetMeters = 0f)
        {
            backgroundBokeh = false;
            switch (angle)
            {
                case CameraViewAngle.ThreeQuarterWork:
                    fov = 28f;
                    pos = new Vector3(-0.88f, 1.12f, 1.62f);
                    target = new Vector3(0.05f, 0.88f, 0.14f);
                    break;

                case CameraViewAngle.DeskHeadRestAsmr:
                    fov = 26f;
                    pos = new Vector3(0.04f, 0.945f, 1.24f);
                    target = new Vector3(0.00f, 0.840f, 0.26f);
                    backgroundBokeh = true;
                    break;

                case CameraViewAngle.Standing:
                    fov = 28f;
                    if (string.Equals(subPreset, "face", StringComparison.OrdinalIgnoreCase))
                    {
                        pos = isOverlayFraming ? new Vector3(0f, 1.48f, 1.02f) : new Vector3(0f, 1.44f, 0.88f);
                        target = isOverlayFraming ? new Vector3(0f, 1.47f, 0f) : new Vector3(0f, 1.42f, 0f);
                    }
                    else if (string.Equals(subPreset, "upper", StringComparison.OrdinalIgnoreCase))
                    {
                        pos = isOverlayFraming ? new Vector3(0f, 1.28f, 2.48f) : new Vector3(0f, 1.24f, 1.92f);
                        target = isOverlayFraming ? new Vector3(0f, 1.27f, 0f) : new Vector3(0f, 1.18f, 0f);
                    }
                    else if (!isOverlayFraming && isDanceMode)
                    {
                        fov = 29f;
                        pos = new Vector3(0f, 0.88f, 4.78f);
                        target = new Vector3(0f, 0.60f, 0f);
                    }
                    else
                    {
                        pos = isOverlayFraming ? new Vector3(0f, 0.90f, 4.18f) : new Vector3(0f, 0.86f, 3.92f);
                        target = isOverlayFraming ? new Vector3(0f, 0.86f, 0f) : new Vector3(0f, 0.82f, 0f);
                    }
                    break;

                case CameraViewAngle.FrontSeated:
                default:
                    fov = 28f;
                    if (string.Equals(subPreset, "full", StringComparison.OrdinalIgnoreCase))
                    {
                        pos = new Vector3(0.42f, 1.14f, 2.74f);
                        target = new Vector3(0f, 0.76f, 0.05f);
                    }
                    else
                    {
                        pos = new Vector3(0f, 1.12f, 1.88f);
                        target = new Vector3(0f, 0.92f, 0.06f);
                    }
                    break;
            }

            if (Mathf.Abs(eyeLevelOffsetMeters) > 1e-5f)
            {
                float clampedEye = Mathf.Clamp(eyeLevelOffsetMeters, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters);
                bool isPortraitOrSeated = angle != CameraViewAngle.Standing ||
                    string.Equals(subPreset, "face", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(subPreset, "upper", StringComparison.OrdinalIgnoreCase);
                float weight = isPortraitOrSeated ? 1.0f : 0.50f;
                pos.y += clampedEye * weight;
                target.y += clampedEye * weight;
            }

            if (!isOverlayFraming && Mathf.Abs(screenHorizontalOffset) > 1e-5f)
            {
                Vector3 fwd = target - pos;
                if (fwd.sqrMagnitude > 1e-6f)
                {
                    Vector3 screenRight = Vector3.Cross(Vector3.up, fwd.normalized);
                    if (screenRight.sqrMagnitude > 1e-6f)
                    {
                        screenRight.Normalize();
                        pos += screenRight * screenHorizontalOffset;
                        target += screenRight * screenHorizontalOffset;
                    }
                }
            }
        }

        private void SnapExternalCameraImmediate(Vector3 pos, Vector3 target, float fov, float rollDeg)
        {
            _initialized = true;
            _currentTarget = target;
            _currentRollDeg = rollDeg;
            _posVelocity = Vector3.zero;
            _targetVelocity = Vector3.zero;
            _fovVelocity = 0f;
            _rollVelocity = 0f;
            if (targetCamera != null)
            {
                targetCamera.fieldOfView = fov;
                targetCamera.transform.position = pos;
                targetCamera.transform.LookAt(_currentTarget);
                if (Mathf.Abs(rollDeg) > 1e-4f)
                {
                    targetCamera.transform.Rotate(0f, 0f, rollDeg, Space.Self);
                }
            }
        }

        private VolumeProfile ResolveVolumeProfile()
        {
            VolumeProfile prof = studioVolume != null
                ? (studioVolume.sharedProfile != null ? studioVolume.sharedProfile : studioVolume.profile)
                : null;
            if (prof == null && urpSetup != null)
            {
                var v = urpSetup.GetComponent<Volume>();
                if (v != null) prof = v.sharedProfile != null ? v.sharedProfile : v.profile;
            }
            return prof;
        }

        private float ComputeDesiredBokehFocusDistance()
        {
            if (_bokehAutoFocusEye && targetCamera != null)
            {
                Vector3 eyeWorld = GetAvatarEyeWorldPosition();
                // URP BokehDepthOfField compares LinearEyeDepth (camera view-plane Z) against focusDistance
                Vector3 delta = eyeWorld - targetCamera.transform.position;
                float viewPlaneDepth = Vector3.Dot(delta, targetCamera.transform.forward);
                float dist = viewPlaneDepth > 0.25f ? viewPlaneDepth : delta.magnitude;
                return Mathf.Clamp(dist, 0.35f, 12.0f);
            }
            return Mathf.Clamp(_bokehTargetFocusDistance, 0.35f, 12.0f);
        }

        private void StepBokehAutoFocus(float safeDt)
        {
            if (!_bokehOverrideActive || _isOverlayFraming || (!_isDanceMode && currentView == CameraViewAngle.DeskHeadRestAsmr))
            {
                return;
            }
            VolumeProfile prof = ResolveVolumeProfile();
            if (prof == null || !prof.TryGet<DepthOfField>(out var dof) || dof == null) return;

            float desired = ComputeDesiredBokehFocusDistance();
            _bokehCurrentFocusDistance = Mathf.SmoothDamp(
                _bokehCurrentFocusDistance,
                desired,
                ref _bokehFocusVelocity,
                Mathf.Max(0.03f, _bokehFocusSmoothTime),
                Mathf.Infinity,
                safeDt);

            dof.active = true;
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(_bokehCurrentFocusDistance);
        }

        private void EnsureSavedDofState(DepthOfField dof)
        {
            if (_hasSavedDofState || dof == null) return;
            _savedDofActive = dof.active;
            _savedDofMode = dof.mode.value;
            _savedDofModeOverride = dof.mode.overrideState;
            _savedDofStart = dof.gaussianStart.value;
            _savedDofStartOverride = dof.gaussianStart.overrideState;
            _savedDofEnd = dof.gaussianEnd.value;
            _savedDofEndOverride = dof.gaussianEnd.overrideState;
            _savedDofMaxRadius = dof.gaussianMaxRadius.value;
            _savedDofMaxRadiusOverride = dof.gaussianMaxRadius.overrideState;
            _savedDofHighQuality = dof.highQualitySampling.value;
            _savedDofHighQualityOverride = dof.highQualitySampling.overrideState;
            _savedDofFocusDistance = dof.focusDistance.value;
            _savedDofFocusDistanceOverride = dof.focusDistance.overrideState;
            _savedDofAperture = dof.aperture.value;
            _savedDofApertureOverride = dof.aperture.overrideState;
            _savedDofFocalLength = dof.focalLength.value;
            _savedDofFocalLengthOverride = dof.focalLength.overrideState;
            _savedDofBladeCount = dof.bladeCount.value;
            _savedDofBladeCountOverride = dof.bladeCount.overrideState;
            _savedDofBladeCurvature = dof.bladeCurvature.value;
            _savedDofBladeCurvatureOverride = dof.bladeCurvature.overrideState;
            _savedDofBladeRotation = dof.bladeRotation.value;
            _savedDofBladeRotationOverride = dof.bladeRotation.overrideState;
            _hasSavedDofState = true;
        }

        private void ApplyExternalDofOverride(float? dofStart, float? dofEnd, float? dofMaxRadius)
        {
            VolumeProfile prof = ResolveVolumeProfile();
            if (prof == null || !prof.TryGet<DepthOfField>(out var dof) || dof == null) return;

            EnsureSavedDofState(dof);

            float gStart = dofStart.HasValue && !float.IsNaN(dofStart.Value) && !float.IsInfinity(dofStart.Value)
                ? Mathf.Max(0.1f, dofStart.Value)
                : 2.0f;
            float gEnd = dofEnd.HasValue && !float.IsNaN(dofEnd.Value) && !float.IsInfinity(dofEnd.Value)
                ? Mathf.Max(gStart + 0.1f, dofEnd.Value)
                : Mathf.Max(gStart + 1.5f, 4.5f);
            float gRadius = dofMaxRadius.HasValue && !float.IsNaN(dofMaxRadius.Value) && !float.IsInfinity(dofMaxRadius.Value)
                ? Mathf.Clamp(dofMaxRadius.Value, 0.1f, 1.5f)
                : 0.65f;

            dof.active = true;
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(gStart);
            dof.gaussianEnd.Override(gEnd);
            dof.gaussianMaxRadius.Override(gRadius);
            dof.highQualitySampling.Override(true);
            _extHasDofOverride = true;
        }

        private bool RestoreSavedDofState()
        {
            if (!_hasSavedDofState)
            {
                _extHasDofOverride = false;
                return false;
            }
            VolumeProfile prof = ResolveVolumeProfile();
            if (prof != null && prof.TryGet<DepthOfField>(out var dof) && dof != null)
            {
                dof.active = _savedDofActive;
                dof.mode.value = _savedDofMode;
                dof.mode.overrideState = _savedDofModeOverride;
                dof.gaussianStart.value = _savedDofStart;
                dof.gaussianStart.overrideState = _savedDofStartOverride;
                dof.gaussianEnd.value = _savedDofEnd;
                dof.gaussianEnd.overrideState = _savedDofEndOverride;
                dof.gaussianMaxRadius.value = _savedDofMaxRadius;
                dof.gaussianMaxRadius.overrideState = _savedDofMaxRadiusOverride;
                dof.highQualitySampling.value = _savedDofHighQuality;
                dof.highQualitySampling.overrideState = _savedDofHighQualityOverride;
                dof.focusDistance.value = _savedDofFocusDistance;
                dof.focusDistance.overrideState = _savedDofFocusDistanceOverride;
                dof.aperture.value = _savedDofAperture;
                dof.aperture.overrideState = _savedDofApertureOverride;
                dof.focalLength.value = _savedDofFocalLength;
                dof.focalLength.overrideState = _savedDofFocalLengthOverride;
                dof.bladeCount.value = _savedDofBladeCount;
                dof.bladeCount.overrideState = _savedDofBladeCountOverride;
                dof.bladeCurvature.value = _savedDofBladeCurvature;
                dof.bladeCurvature.overrideState = _savedDofBladeCurvatureOverride;
                dof.bladeRotation.value = _savedDofBladeRotation;
                dof.bladeRotation.overrideState = _savedDofBladeRotationOverride;
            }
            _hasSavedDofState = false;
            _extHasDofOverride = false;
            return true;
        }

        private void ApplyBackgroundBokeh(bool enable)
        {
            VolumeProfile prof = ResolveVolumeProfile();
            if (prof == null) return;

            if (!prof.TryGet<DepthOfField>(out var dof) || dof == null) return;

            if (enable)
            {
                // Background-only bokeh behind z < -0.7m while keeping Miyuki (~0.80m) tack-sharp
                dof.active = true;
                dof.mode.Override(DepthOfFieldMode.Gaussian);
                dof.gaussianStart.Override(1.94f);
                dof.gaussianEnd.Override(3.25f);
                dof.gaussianMaxRadius.Override(0.50f);
                dof.highQualitySampling.Override(true);
            }
            else
            {
                dof.active = false;
                dof.mode.Override(DepthOfFieldMode.Off);
            }
        }

        private MiyukiAvatarContext _context;

        public MiyukiAvatarContext AvatarContext => _context;

        public void BindContext(MiyukiAvatarContext context)
        {
            _context = context;
            if (context == null) return;
            if (context.MainCamera != null) targetCamera = context.MainCamera;
            if (context.StudioVolume != null) studioVolume = context.StudioVolume;
            if (context.UrpSetup != null) urpSetup = context.UrpSetup as MonoBehaviour;
        }

        private void ResolveReferences()
        {
            if (targetCamera == null) targetCamera = _context?.MainCamera ?? Camera.main;
            if (studioVolume == null)
            {
                studioVolume = _context != null
                    ? _context.StudioVolume
                    : (GetComponent<Volume>() ?? FindAnyObjectByType<Volume>());
            }
        }
    }
}
