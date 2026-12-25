using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum MiyukiActivityState
    {
        SeatedIdle = 0,
        WorkingFocus = 1,
        SippingTea = 2,
        BreakStretch = 3,
        GreetingWave = 4,
        ChatListening = 5,
        AsmrHeadRest = 6
    }

    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public class MiyukiActivityController : MonoBehaviour, IMiyukiDanceActivityHost
    {
        public const float SipTeaGrabNormalized = 0.22f;
        public const float SipTeaReleaseNormalized = 0.84f;

        [Header("References")]
        [SerializeField] private MonoBehaviour bridge;
        [SerializeField] private MiyukiCameraDirector cameraDirector;
        [SerializeField] private Transform teacupTransform;
        [SerializeField] private Transform saucerTransform;
        [SerializeField] private Transform rightHandBone;
        [SerializeField] private Transform leftHandBone;
        [SerializeField] private Transform rightLowerArmBone;
        [SerializeField] private Transform leftLowerArmBone;
        [SerializeField] private Transform deskChairTransform;
        [SerializeField] private Transform holoKeyboardTransform;
        [SerializeField] private Transform forearmShadowLeft;
        [SerializeField] private Transform forearmShadowRight;

        [Header("State")]
        [SerializeField] private MiyukiActivityState currentActivity = MiyukiActivityState.SeatedIdle;
        [SerializeField] private MiyukiActivityState fallbackSeatedActivity = MiyukiActivityState.SeatedIdle;

        private IMiyukiActivityBridgeHost _bridgeHost;
        private MiyukiWardrobeController _wardrobeController;
        private MiyukiAvatarContext _context;
        private GameObject _boundAvatarRoot;
        private bool _teacupRestCaptured;
        private Transform _teacupOriginalParent;
        private Vector3 _teacupRestLocalPos;
        private Quaternion _teacupRestLocalRot;
        private Vector3 _teacupRestWorldPos;
        private Quaternion _teacupRestWorldRot;
        private bool _chairRestCaptured;
        private Vector3 _chairRestLocalPos;
        private float _currentChairPushbackMeters;
        public float ChairPushbackMeters => _currentChairPushbackMeters;

        private bool _hasSipGripOffset;
        private Vector3 _sipGripLocalPos;
        private Quaternion _sipGripLocalRot;
        private float _teacupGripOffsetMeters;
        private bool _isHoldingTeacup;
        private bool _isInManualPreview;
        private bool _isDanceModeActive;
        private float _activityElapsed;
        private float _nextKeystrokeFoleyTime;

        private IMiyukiActivityBridgeHost BridgeHost => _bridgeHost ??= bridge as IMiyukiActivityBridgeHost;

        public event Action<MiyukiFoleyKind, float> OnFoleyRequested;

        public MiyukiActivityState CurrentActivity => currentActivity;
        public bool BlocksSeatedMusicGroove =>
            currentActivity == MiyukiActivityState.AsmrHeadRest ||
            currentActivity == MiyukiActivityState.SippingTea ||
            currentActivity == MiyukiActivityState.BreakStretch;
        public string CurrentClipName => ActivityToClipName(currentActivity);
        public bool IsHoldingTeacup => _isHoldingTeacup;
        public bool IsDanceModeActive => _isDanceModeActive;
        public Vector3 TeacupRestWorldPosition => _teacupRestWorldPos;
        public Transform TeacupTransform => teacupTransform;
        public Transform RightHandBone => rightHandBone;
        public Transform LeftHandBone => leftHandBone;
        public Transform RightLowerArmBone => rightLowerArmBone;
        public Transform LeftLowerArmBone => leftLowerArmBone;
        public bool HasSipGripOffset => _hasSipGripOffset;
        public float TeacupGripOffsetMeters => _teacupGripOffsetMeters;

        public void SetTeacupGripOffsetMeters(float offsetMeters)
        {
            float clamped = (!float.IsNaN(offsetMeters) && !float.IsInfinity(offsetMeters))
                ? Mathf.Clamp(offsetMeters, AvatarCalibrationProfile.MinTeacupGripOffsetMeters, AvatarCalibrationProfile.MaxTeacupGripOffsetMeters)
                : 0f;
            _teacupGripOffsetMeters = clamped;
        }

        private Vector3 GetEffectiveSipGripLocalPos()
        {
            if (Mathf.Abs(_teacupGripOffsetMeters) <= 1e-6f) return _sipGripLocalPos;
            return _sipGripLocalPos + new Vector3(0f, _teacupGripOffsetMeters, _teacupGripOffsetMeters * 0.35f);
        }

        private void Awake()
        {
            ResolveReferences();
        }

        private void Start()
        {
            ResolveReferences();
            CaptureTeacupRestTransform();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || _isInManualPreview || _isDanceModeActive) return;
            StepActivityEffects(Time.deltaTime);
        }

        public void SetDanceModeActive(bool active)
        {
            _isDanceModeActive = active;
            var host = BridgeHost;
            if (active)
            {
                ReleaseTeacupToSaucer();
                ResetChairToRest();
                host?.SetAsmrEyeGaze(0f, 0f);
            }
            else
            {
                UpdateHoloKeyboardVisibility(currentActivity);
                if (host != null)
                {
                    host.SetSeatedDrapeWeights(host.IsSeatedMode ? 1f : 0f,
                        currentActivity == MiyukiActivityState.AsmrHeadRest ? 0.65f : 0f);
                }
            }
        }

        public void SetActivity(string activityOrClipName, bool syncCamera = false)
        {
            SetActivity(ParseActivity(activityOrClipName), syncCamera);
        }

        public void SetActivity(MiyukiActivityState activity, bool syncCamera = false)
        {
            ResolveReferences();
            CaptureTeacupRestTransform();

            _isInManualPreview = false;
            MiyukiActivityState previousActivity = currentActivity;
            currentActivity = activity;
            _activityElapsed = 0f;
            _nextKeystrokeFoleyTime = 0.24f;

            if (Application.isPlaying && previousActivity != activity &&
                (activity == MiyukiActivityState.AsmrHeadRest ||
                 activity == MiyukiActivityState.SeatedIdle ||
                 activity == MiyukiActivityState.ChatListening))
            {
                OnFoleyRequested?.Invoke(MiyukiFoleyKind.SleeveRustle, 0.72f);
            }

            if (activity == MiyukiActivityState.SeatedIdle ||
                activity == MiyukiActivityState.WorkingFocus ||
                activity == MiyukiActivityState.ChatListening ||
                activity == MiyukiActivityState.AsmrHeadRest)
            {
                fallbackSeatedActivity = activity;
            }

            if (activity != MiyukiActivityState.SippingTea)
            {
                ReleaseTeacupToSaucer();
            }
            if (activity != MiyukiActivityState.GreetingWave)
            {
                ResetChairToRest();
            }
            UpdateHoloKeyboardVisibility(activity);

            string clipName = ActivityToClipName(activity);
            var host = BridgeHost;

            if (host != null)
            {
                bool isSeatedTarget =
                    activity == MiyukiActivityState.SeatedIdle ||
                    activity == MiyukiActivityState.WorkingFocus ||
                    activity == MiyukiActivityState.SippingTea ||
                    activity == MiyukiActivityState.ChatListening ||
                    activity == MiyukiActivityState.AsmrHeadRest;
                if (host.IsSeatedMode && isSeatedTarget && Application.isPlaying)
                {
                    host.NotifySeatedActivityWristTransition();
                }

                host.ClearMicroExpressions();
                host.SetViseme(null, 0f);
                host.SetBlinkWeight(0f);
                // MiyukiActivityController owns one-shot progression/return to avoid racing bridge._gestureTimer
                host.SetGesture(clipName, 0f);
                _wardrobeController?.NotifyActivityChanged(activity);
                if (activity == MiyukiActivityState.AsmrHeadRest)
                {
                    _context?.NotifyInteractivePlayBlocked(includeRhythmCheer: true);
                    ApplyAsmrWhisperProfile(0f, includeMicroBlink: false);
                }
                else if (activity == MiyukiActivityState.ChatListening)
                {
                    host.SetAsmrEyeGaze(0f, 0f);
                    host.SetSeatedDrapeWeights(1f, 0.22f);
                    host.SetMicroExpression("softCatSmile", 0.45f);
                    host.SetMicroExpression("cheekBlush", 0.25f);
                }
                else if (activity == MiyukiActivityState.WorkingFocus || activity == MiyukiActivityState.SeatedIdle)
                {
                    host.SetAsmrEyeGaze(0f, 0f);
                    host.SetSeatedDrapeWeights(host.IsSeatedMode ? 1f : 0f, 0f);
                    host.SetExpression("neutral");
                    host.SetMicroExpression("softCatSmile", 0.45f);
                    host.SetMicroExpression("cheekBlush", 0.28f);
                }
                else if (host.IsSeatedMode)
                {
                    host.SetAsmrEyeGaze(0f, 0f);
                    host.SetSeatedDrapeWeights(1f, 0f);
                }
                else
                {
                    host.SetAsmrEyeGaze(0f, 0f);
                    host.SetSeatedDrapeWeights(0f, 0f);
                }
            }

            if (syncCamera && cameraDirector != null)
            {
                switch (activity)
                {
                    case MiyukiActivityState.WorkingFocus:
                        cameraDirector.SetView(CameraViewAngle.ThreeQuarterWork, "upper");
                        break;
                    case MiyukiActivityState.AsmrHeadRest:
                        cameraDirector.SetView(CameraViewAngle.DeskHeadRestAsmr, "face");
                        break;
                    case MiyukiActivityState.GreetingWave:
                        cameraDirector.SetView(CameraViewAngle.Standing, "full");
                        break;
                    case MiyukiActivityState.SeatedIdle:
                    case MiyukiActivityState.SippingTea:
                    case MiyukiActivityState.BreakStretch:
                    case MiyukiActivityState.ChatListening:
                        cameraDirector.SetView(CameraViewAngle.FrontSeated, "upper");
                        break;
                }
            }
        }

        public void StepActivityEffects(float dt)
        {
            var host = BridgeHost;
            if (host == null) return;
            _activityElapsed += Mathf.Max(0f, dt);

            float duration = GetClipDurationSeconds(ActivityToClipName(currentActivity));
            float p = duration > 1e-4f ? Mathf.Clamp01(_activityElapsed / duration) : 0f;

            if (currentActivity == MiyukiActivityState.SippingTea)
            {
                UpdateSipTeaPropAttachment(p);
                UpdateSipTeaMicroExpressions(p);
                if (p >= 0.999f)
                {
                    SetActivity(fallbackSeatedActivity);
                }
            }
            else if (currentActivity == MiyukiActivityState.BreakStretch)
            {
                UpdateBreakStretchMicroExpressions(p);
                if (p >= 0.999f)
                {
                    SetActivity(fallbackSeatedActivity);
                }
            }
            else if (currentActivity == MiyukiActivityState.GreetingWave)
            {
                float standEnv = SmoothEnvelope(p, 0.02f, 0.28f, 0.72f, 0.98f);
                host.SetSeatedDrapeWeights(1f - standEnv, 0f);
                UpdateChairPushback(standEnv);
                if (p >= 0.999f)
                {
                    SetActivity(fallbackSeatedActivity);
                }
            }
            else if (currentActivity == MiyukiActivityState.AsmrHeadRest)
            {
                ApplyAsmrWhisperProfile(_activityElapsed, includeMicroBlink: true);
            }
            else
            {
                ReleaseTeacupToSaucer();
                if (currentActivity == MiyukiActivityState.WorkingFocus &&
                    Application.isPlaying &&
                    _activityElapsed >= _nextKeystrokeFoleyTime)
                {
                    OnFoleyRequested?.Invoke(MiyukiFoleyKind.Keystroke, 0.55f);
                    _nextKeystrokeFoleyTime = _activityElapsed + 0.17f + ((_activityElapsed * 13.7f) % 0.08f);
                }
            }
            UpdateForearmContactShadowDecals();
        }

        private void ApplyAsmrWhisperProfile(float elapsedSec, bool includeMicroBlink)
        {
            var host = BridgeHost;
            if (host == null) return;

            if (string.Equals(host.CurrentEmotion, "relaxed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(host.CurrentEmotion, "happy", StringComparison.OrdinalIgnoreCase))
            {
                host.SetExpression("neutral");
            }

            host.SetSeatedDrapeWeights(1f, 0.85f);
            host.SetMicroExpression("sleepyHalfLid", 0.34f);
            host.SetMicroExpression("cheekBlush", 0.48f);
            host.SetMicroExpression("softCatSmile", 0.40f);
            host.SetAsmrEyeGaze(0.38f, 1.6f);

            if (!host.IsSpeaking)
            {
                float breathLip = 0.055f * (0.5f + 0.5f * Mathf.Sin(elapsedSec * (Mathf.PI * 2f / 3.0f)));
                host.SetViseme("ou", breathLip);
            }

            if (includeMicroBlink)
            {
                // Gentle periodic ASMR micro-blinks (~every 3.4s)
                float blinkCycle = Mathf.Repeat(elapsedSec, 3.4f);
                float microBlink = blinkCycle < 0.20f ? Mathf.Sin((blinkCycle / 0.20f) * Mathf.PI) * 0.72f : 0f;
                host.SetBlinkWeight(microBlink);
            }
        }

        /// <summary>
        /// Deterministically evaluates an activity clip and prop attachment at an exact timestamp (for EditMode captures & tests).
        /// </summary>
        public void PreviewActivityAtTime(MiyukiActivityState activity, float timeSec)
        {
            ResolveReferences();
            CaptureTeacupRestTransform();

            _isInManualPreview = true;
            currentActivity = activity;
            _activityElapsed = Mathf.Max(0f, timeSec);

            string clipName = ActivityToClipName(activity);
            float duration = GetClipDurationSeconds(clipName);
            float p = duration > 1e-4f ? Mathf.Clamp01(_activityElapsed / duration) : 0f;
            var host = BridgeHost;

            if (host != null)
            {
                host.ClearMicroExpressions();
                host.SetViseme(null, 0f);
                host.SetBlinkWeight(0f);
                if (activity != MiyukiActivityState.AsmrHeadRest)
                {
                    host.SetAsmrEyeGaze(0f, 0f);
                }
                host.EvaluateClipPoseImmediate(clipName, _activityElapsed);

                if (activity == MiyukiActivityState.BreakStretch)
                {
                    UpdateBreakStretchMicroExpressions(p);
                }
                else if (activity == MiyukiActivityState.SippingTea)
                {
                    UpdateSipTeaMicroExpressions(p);
                }
                else if (activity == MiyukiActivityState.GreetingWave)
                {
                    float standEnv = SmoothEnvelope(p, 0.02f, 0.28f, 0.72f, 0.98f);
                    host.SetSeatedDrapeWeights(1f - standEnv, 0f);
                    UpdateChairPushback(standEnv);
                }
                else if (activity == MiyukiActivityState.AsmrHeadRest)
                {
                    _context?.NotifyInteractivePlayBlocked();
                    ApplyAsmrWhisperProfile(_activityElapsed, includeMicroBlink: false);
                }
                else if (activity == MiyukiActivityState.ChatListening)
                {
                    host.SetSeatedDrapeWeights(1f, 0.22f);
                }
                else
                {
                    host.SetSeatedDrapeWeights(1f, 0f);
                }
            }

            if (activity != MiyukiActivityState.GreetingWave)
            {
                ResetChairToRest();
            }
            UpdateHoloKeyboardVisibility(activity);
            _wardrobeController?.SetAsmrPreviewVisualState(activity == MiyukiActivityState.AsmrHeadRest);

            if (activity == MiyukiActivityState.SippingTea)
            {
                // Compute grab offset at exact contact moment so attachment has < 2mm drift
                if (!_hasSipGripOffset && teacupTransform != null && rightHandBone != null && host != null)
                {
                    ReleaseTeacupToSaucer();
                    host.EvaluateClipPoseImmediate("Seated_Sip_Tea", SipTeaGrabNormalized * duration);
                    CaptureSipGripOffsetFromCurrentPose();
                    host.EvaluateClipPoseImmediate("Seated_Sip_Tea", _activityElapsed);
                }
                UpdateSipTeaPropAttachment(p);
            }
            else
            {
                ReleaseTeacupToSaucer();
            }

            if (host != null && !Application.isPlaying)
            {
                host.SettleSpringBonesForPreviewPublic();
            }
            UpdateForearmContactShadowDecals();
        }

        public float MeasureTeacupGripDriftMeters()
        {
            if (teacupTransform == null || rightHandBone == null || !_hasSipGripOffset) return 0f;
            Vector3 expected = rightHandBone.TransformPoint(GetEffectiveSipGripLocalPos());
            return Vector3.Distance(teacupTransform.position, expected);
        }

        public float MeasureTeacupSaucerOffsetMeters()
        {
            if (teacupTransform == null || !_teacupRestCaptured) return 0f;
            return Vector3.Distance(teacupTransform.position, _teacupRestWorldPos);
        }

        private void UpdateSipTeaPropAttachment(float progress01)
        {
            if (teacupTransform == null || rightHandBone == null) return;

            if (progress01 >= SipTeaGrabNormalized && progress01 <= SipTeaReleaseNormalized)
            {
                if (!_hasSipGripOffset)
                {
                    CaptureSipGripOffsetFromCurrentPose();
                }

                bool wasHolding = _isHoldingTeacup;
                _isHoldingTeacup = true;
                if (!wasHolding && Application.isPlaying && !_isInManualPreview)
                {
                    OnFoleyRequested?.Invoke(MiyukiFoleyKind.TeacupClink, 0.78f);
                }
                teacupTransform.position = rightHandBone.TransformPoint(GetEffectiveSipGripLocalPos());
                teacupTransform.rotation = rightHandBone.rotation * _sipGripLocalRot;
            }
            else
            {
                ReleaseTeacupToSaucer();
            }
            UpdateForearmContactShadowDecals();
        }

        private void CaptureSipGripOffsetFromCurrentPose()
        {
            if (teacupTransform == null || rightHandBone == null) return;
            _sipGripLocalPos = rightHandBone.InverseTransformPoint(_teacupRestWorldPos);
            _sipGripLocalRot = Quaternion.Inverse(rightHandBone.rotation) * _teacupRestWorldRot;
            _hasSipGripOffset = true;
        }

        private void ReleaseTeacupToSaucer()
        {
            bool wasHolding = _isHoldingTeacup;
            _isHoldingTeacup = false;
            if (wasHolding && Application.isPlaying && !_isInManualPreview)
            {
                OnFoleyRequested?.Invoke(MiyukiFoleyKind.TeacupClink, 0.65f);
            }
            if (teacupTransform == null || !_teacupRestCaptured) return;
            if (_teacupOriginalParent != null && teacupTransform.parent != _teacupOriginalParent)
            {
                teacupTransform.SetParent(_teacupOriginalParent, false);
            }
            teacupTransform.localPosition = _teacupRestLocalPos;
            teacupTransform.localRotation = _teacupRestLocalRot;
        }

        private void UpdateSipTeaMicroExpressions(float progress01)
        {
            var host = BridgeHost;
            if (host == null) return;
            float sipEnv = SmoothEnvelope(progress01, 0.26f, 0.40f, 0.64f, 0.78f);
            host.SetMicroExpression("sleepyHalfLid", sipEnv * 0.65f);
            host.SetMicroExpression("softCatSmile", 0.25f + sipEnv * 0.22f);
            host.SetMicroExpression("cheekBlush", 0.22f + sipEnv * 0.16f);
            host.SetBlinkWeight(sipEnv * 0.35f);
        }

        private void UpdateBreakStretchMicroExpressions(float progress01)
        {
            var host = BridgeHost;
            if (host == null) return;
            float yawn = SmoothEnvelope(progress01, 0.24f, 0.42f, 0.62f, 0.80f);
            float sleepy = SmoothEnvelope(progress01, 0.20f, 0.38f, 0.66f, 0.86f);
            host.SetMicroExpression("yawnOpen", yawn * 0.94f);
            host.SetViseme(null, 0f);
            host.SetMicroExpression("sleepyHalfLid", sleepy * 0.68f);
            host.SetMicroExpression("cheekBlush", sleepy * 0.42f);
            host.SetBlinkWeight(yawn * 0.70f);
        }

        private void UpdateChairPushback(float standEnv01)
        {
            _currentChairPushbackMeters = 0.34f * Mathf.Clamp01(standEnv01);
            if (deskChairTransform == null) return;
            if (!_chairRestCaptured)
            {
                _chairRestLocalPos = deskChairTransform.localPosition;
                _chairRestCaptured = true;
            }
            if (deskChairTransform.parent != null)
            {
                Vector3 localBack = deskChairTransform.parent.InverseTransformVector(Vector3.back * _currentChairPushbackMeters);
                deskChairTransform.localPosition = _chairRestLocalPos + localBack;
            }
            else
            {
                deskChairTransform.localPosition = _chairRestLocalPos + Vector3.back * _currentChairPushbackMeters;
            }
        }

        private void ResetChairToRest()
        {
            _currentChairPushbackMeters = 0f;
            if (deskChairTransform != null && _chairRestCaptured)
            {
                deskChairTransform.localPosition = _chairRestLocalPos;
            }
        }

        private void UpdateHoloKeyboardVisibility(MiyukiActivityState activity)
        {
            if (holoKeyboardTransform != null)
            {
                holoKeyboardTransform.gameObject.SetActive(activity != MiyukiActivityState.AsmrHeadRest);
            }
        }

        private void CaptureTeacupRestTransform()
        {
            if (_teacupRestCaptured || teacupTransform == null) return;
            _teacupOriginalParent = teacupTransform.parent;
            _teacupRestLocalPos = teacupTransform.localPosition;
            _teacupRestLocalRot = teacupTransform.localRotation;
            _teacupRestWorldPos = teacupTransform.position;
            _teacupRestWorldRot = teacupTransform.rotation;
            _teacupRestCaptured = true;
        }

        public void BindContext(MiyukiAvatarContext context)
        {
            _context = context;
            if (context == null) return;

            if (context.BridgeBehaviour != null || context.ActivityBridgeHost != null)
            {
                bridge = context.BridgeBehaviour ?? (context.ActivityBridgeHost as MonoBehaviour);
                _bridgeHost = context.ActivityBridgeHost ?? (bridge as IMiyukiActivityBridgeHost);
            }
            if (context.CameraDirector != null || !context.IsPrimaryAvatar)
            {
                cameraDirector = context.CameraDirector;
            }
            if (context.WardrobeController != null) _wardrobeController = context.WardrobeController;
            else if (_wardrobeController != null && !IsInAvatarHierarchy(_wardrobeController.transform, context.AvatarRoot))
            {
                _wardrobeController = null;
            }

            if (context.AvatarRoot != null)
            {
                bool avatarRootChanged = !ReferenceEquals(_boundAvatarRoot, context.AvatarRoot);
                if (avatarRootChanged)
                {
                    if (_isHoldingTeacup)
                    {
                        ReleaseTeacupToSaucer();
                    }
                    _boundAvatarRoot = context.AvatarRoot;
                    rightHandBone = null;
                    leftHandBone = null;
                    rightLowerArmBone = null;
                    leftLowerArmBone = null;
                    _hasSipGripOffset = false;
                }
            }
            if (context.BackdropController != null)
            {
                ResolveBackdropProps(context.BackdropController);
            }
            else if (!context.IsPrimaryAvatar)
            {
                teacupTransform = null;
                saucerTransform = null;
                deskChairTransform = null;
                holoKeyboardTransform = null;
                forearmShadowLeft = null;
                forearmShadowRight = null;
                _teacupRestCaptured = false;
                _teacupOriginalParent = null;
                _hasSipGripOffset = false;
                _chairRestCaptured = false;
            }
            ResolveReferences();
        }

        private bool IsInAvatarHierarchy(Transform candidate, GameObject root)
        {
            if (candidate == null) return false;
            if (candidate == transform || candidate.IsChildOf(transform) || transform.IsChildOf(candidate)) return true;
            return root != null && (candidate == root.transform || candidate.IsChildOf(root.transform));
        }

        private void ResolveBackdropProps(MiyukiBackdropController backdrop)
        {
            if (backdrop == null) return;
            if (teacupTransform == null) teacupTransform = FindDescendant(backdrop.transform, "Prop_Teacup");
            if (saucerTransform == null) saucerTransform = FindDescendant(backdrop.transform, "Prop_Saucer");
            if (deskChairTransform == null) deskChairTransform = FindDescendant(backdrop.transform, "Desk_Chair");
            if (holoKeyboardTransform == null) holoKeyboardTransform = FindDescendant(backdrop.transform, "HoloKeyboard");
            if (forearmShadowLeft == null) forearmShadowLeft = FindDescendant(backdrop.transform, "ForearmShadow_L");
            if (forearmShadowRight == null) forearmShadowRight = FindDescendant(backdrop.transform, "ForearmShadow_R");
        }

        private MonoBehaviour FindBridgeHostComponent()
        {
            MonoBehaviour[] local = GetComponents<MonoBehaviour>();
            for (int i = 0; i < local.Length; i++)
            {
                if (local[i] is IMiyukiActivityBridgeHost) return local[i];
            }
            MonoBehaviour[] parents = GetComponentsInParent<MonoBehaviour>(true);
            for (int i = 0; i < parents.Length; i++)
            {
                if (parents[i] is IMiyukiActivityBridgeHost) return parents[i];
            }
            if (_context != null) return null;

            MonoBehaviour[] all = FindObjectsByType<MonoBehaviour>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] is IMiyukiActivityBridgeHost) return all[i];
            }
            return null;
        }

        private void ResolveReferences()
        {
            if (_context != null)
            {
                if (bridge == null)
                {
                    bridge = _context.BridgeBehaviour ?? (_context.ActivityBridgeHost as MonoBehaviour) ?? FindBridgeHostComponent();
                }
                _bridgeHost = _context.ActivityBridgeHost ?? (bridge as IMiyukiActivityBridgeHost);
                if (cameraDirector == null)
                {
                    cameraDirector = _context.CameraDirector ?? GetComponent<MiyukiCameraDirector>() ?? GetComponentInParent<MiyukiCameraDirector>();
                }
                if (_wardrobeController == null)
                {
                    _wardrobeController = _context.WardrobeController
                        ?? GetComponent<MiyukiWardrobeController>()
                        ?? GetComponentInParent<MiyukiWardrobeController>()
                        ?? (bridge != null ? bridge.GetComponent<MiyukiWardrobeController>() : null);
                }
            }
            else
            {
                if (bridge == null) bridge = FindBridgeHostComponent();
                _bridgeHost = bridge as IMiyukiActivityBridgeHost;

                if (cameraDirector == null) cameraDirector = GetComponent<MiyukiCameraDirector>() ?? FindAnyObjectByType<MiyukiCameraDirector>();
                if (_wardrobeController == null)
                {
                    _wardrobeController = GetComponent<MiyukiWardrobeController>()
                        ?? GetComponentInParent<MiyukiWardrobeController>()
                        ?? (bridge != null ? bridge.GetComponent<MiyukiWardrobeController>() : null)
                        ?? FindAnyObjectByType<MiyukiWardrobeController>();
                }
            }

            GameObject avatarGo = _context?.AvatarRoot ?? BridgeHost?.AvatarRootGameObject;
            if ((rightHandBone == null || leftHandBone == null || rightLowerArmBone == null || leftLowerArmBone == null) && avatarGo != null)
            {
                var anim = _context?.Animator ?? avatarGo.GetComponentInChildren<Animator>(true);
                if (anim != null && anim.isHuman)
                {
                    if (rightHandBone == null) rightHandBone = anim.GetBoneTransform(HumanBodyBones.RightHand);
                    if (leftHandBone == null) leftHandBone = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                    if (rightLowerArmBone == null) rightLowerArmBone = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                    if (leftLowerArmBone == null) leftLowerArmBone = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                }
                if (rightHandBone == null) rightHandBone = FindDescendant(avatarGo.transform, "J_Bip_R_Hand") ?? FindDescendant(avatarGo.transform, "RightHand") ?? FindDescendant(avatarGo.transform, "mixamorig:RightHand");
                if (leftHandBone == null) leftHandBone = FindDescendant(avatarGo.transform, "J_Bip_L_Hand") ?? FindDescendant(avatarGo.transform, "LeftHand") ?? FindDescendant(avatarGo.transform, "mixamorig:LeftHand");
                if (rightLowerArmBone == null) rightLowerArmBone = FindDescendant(avatarGo.transform, "J_Bip_R_LowerArm") ?? FindDescendant(avatarGo.transform, "RightLowerArm") ?? FindDescendant(avatarGo.transform, "mixamorig:RightForeArm");
                if (leftLowerArmBone == null) leftLowerArmBone = FindDescendant(avatarGo.transform, "J_Bip_L_LowerArm") ?? FindDescendant(avatarGo.transform, "LeftLowerArm") ?? FindDescendant(avatarGo.transform, "mixamorig:LeftForeArm");
            }

            if (teacupTransform == null || saucerTransform == null || deskChairTransform == null ||
                holoKeyboardTransform == null || forearmShadowLeft == null || forearmShadowRight == null)
            {
                MiyukiBackdropController backdrop = _context != null
                    ? _context.BackdropController
                    : FindAnyObjectByType<MiyukiBackdropController>();
                ResolveBackdropProps(backdrop);
            }
        }

        private void UpdateForearmContactShadowDecals()
        {
            UpdateSingleForearmShadow(forearmShadowLeft, leftLowerArmBone, leftHandBone);
            UpdateSingleForearmShadow(forearmShadowRight, rightLowerArmBone, rightHandBone);
        }

        private static readonly int ShaderIdBaseColor = Shader.PropertyToID("_BaseColor");
        private static MaterialPropertyBlock s_forearmShadowMpb;

        private static void UpdateSingleForearmShadow(Transform decal, Transform lowerArm, Transform hand)
        {
            if (decal == null) return;
            if (lowerArm == null || hand == null)
            {
                decal.gameObject.SetActive(false);
                return;
            }
            Vector3 mid = Vector3.Lerp(lowerArm.position, hand.position, 0.72f);
            float heightAboveMat = Mathf.Max(0f, Mathf.Min(hand.position.y, mid.y) - 0.715f);
            float weight = 1f - Mathf.SmoothStep(0.015f, 0.125f, heightAboveMat);
            if (weight <= 0.02f || Mathf.Abs(mid.x) > 0.42f || hand.position.z < 0.18f || mid.z > 0.62f)
            {
                decal.gameObject.SetActive(false);
                return;
            }
            decal.gameObject.SetActive(true);
            decal.position = new Vector3(Mathf.Clamp(mid.x, -0.36f, 0.36f), 0.7165f, Mathf.Clamp(mid.z, 0.27f, 0.56f));
            Vector3 dirXZ = new Vector3(hand.position.x - lowerArm.position.x, 0f, hand.position.z - lowerArm.position.z);
            float yaw = dirXZ.sqrMagnitude > 1e-5f ? Mathf.Atan2(dirXZ.x, dirXZ.z) * Mathf.Rad2Deg : 0f;
            decal.rotation = Quaternion.Euler(90f, yaw, 0f);
            decal.localScale = new Vector3(0.11f, 0.21f, 1f);
            var mr = decal.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                Material m = mr.sharedMaterial;
                if (m != null && m.HasProperty(ShaderIdBaseColor))
                {
                    Color c = m.GetColor(ShaderIdBaseColor);
                    c.a = 0.34f * weight;
                    s_forearmShadowMpb ??= new MaterialPropertyBlock();
                    mr.GetPropertyBlock(s_forearmShadowMpb);
                    s_forearmShadowMpb.SetColor(ShaderIdBaseColor, c);
                    mr.SetPropertyBlock(s_forearmShadowMpb);
                }
            }
        }

        private float GetClipDurationSeconds(string clipName)
        {
            if (BridgeHost != null && BridgeHost.TryGetGestureDuration(clipName, out float dur))
            {
                return dur;
            }
            return clipName switch
            {
                "Seated_Typing_CAD" => 4.0f,
                "Seated_Sip_Tea" => 4.5f,
                "Seated_Overhead_Stretch_Yawn" => 4.2f,
                "StandUp_Wave_And_Sit" => 5.0f,
                "Seated_Chat_Listen" => 5.0f,
                "Desk_HeadRest_ASMR_Loop" => 6.0f,
                _ => 6.0f
            };
        }

        public static string ActivityToClipName(MiyukiActivityState state) => state switch
        {
            MiyukiActivityState.WorkingFocus => "Seated_Typing_CAD",
            MiyukiActivityState.SippingTea => "Seated_Sip_Tea",
            MiyukiActivityState.BreakStretch => "Seated_Overhead_Stretch_Yawn",
            MiyukiActivityState.GreetingWave => "StandUp_Wave_And_Sit",
            MiyukiActivityState.ChatListening => "Seated_Chat_Listen",
            MiyukiActivityState.AsmrHeadRest => "Desk_HeadRest_ASMR_Loop",
            _ => "Seated_Idle_Breathe"
        };

        public static MiyukiActivityState ParseActivity(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return MiyukiActivityState.SeatedIdle;
            string n = raw.Trim().ToLowerInvariant().Replace("_", " ").Replace("-", " ");
            if (n.Contains("typing") || n.Contains("cad") || n.Contains("work") || n.Contains("focus")) return MiyukiActivityState.WorkingFocus;
            if (n.Contains("tea") || n.Contains("sip")) return MiyukiActivityState.SippingTea;
            if (n.Contains("stretch") || n.Contains("yawn") || n.Contains("break")) return MiyukiActivityState.BreakStretch;
            if (n.Contains("stand") || n.Contains("wave") || n.Contains("greet")) return MiyukiActivityState.GreetingWave;
            if (n.Contains("chat") || n.Contains("listen")) return MiyukiActivityState.ChatListening;
            if (n.Contains("asmr") || n.Contains("headrest") || n.Contains("head rest")) return MiyukiActivityState.AsmrHeadRest;
            return MiyukiActivityState.SeatedIdle;
        }

        private static float SmoothEnvelope(float p, float riseA, float riseB, float fallA, float fallB)
        {
            float rise = riseB > riseA ? Smoothstep01((p - riseA) / (riseB - riseA)) : (p >= riseB ? 1f : 0f);
            float fall = fallB > fallA ? (1f - Smoothstep01((p - fallA) / (fallB - fallA))) : (p >= fallB ? 0f : 1f);
            return rise * fall;
        }

        private static float Smoothstep01(float x)
        {
            float c = Mathf.Clamp01(x);
            return c * c * (3f - 2f * c);
        }

        private static Transform FindDescendant(Transform root, string targetName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, targetName, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform hit = FindDescendant(root.GetChild(i), targetName);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
