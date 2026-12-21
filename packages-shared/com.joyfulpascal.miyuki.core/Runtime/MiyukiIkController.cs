using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Humanoid Look-At and Touch Inverse Kinematics (IK) Controller for Shiba Miyuki.
    /// Operates via OnAnimatorIK (when Animator is present on the same GameObject) and
    /// supplies damped gaze targets for MiyukiUnityBridge's LateUpdate skeletal overlay.
    /// </summary>
    public class MiyukiIkController : MonoBehaviour
    {
        [Header("IK Weights")]
        [Range(0f, 1f)]
        public float lookAtWeight = 1.0f;

        [Range(0f, 1f)]
        [Tooltip("Body/UpperChest IK weight (10% per anatomical distribution)")]
        public float bodyWeight = 0.10f;

        [Range(0f, 1f)]
        [Tooltip("Head IK weight (45% per anatomical distribution)")]
        public float headWeight = 0.45f;

        [Range(0f, 1f)]
        [Tooltip("Eyes IK weight (30% per anatomical distribution)")]
        public float eyesWeight = 0.30f;

        [Range(0f, 1f)]
        [Tooltip("Clamp weight preventing unnatural hyper-extension")]
        public float clampWeight = 0.65f;

        [Header("Anatomical Angle Limits (Degrees)")]
        public float minYawDeg = -45.0f;
        public float maxYawDeg = 45.0f;
        public float minPitchDeg = -25.0f;
        public float maxPitchDeg = 30.0f;

        [Header("Look-At Target Tracking")]
        public Transform targetTransform;
        public Vector3 targetPosition;
        public bool ikActive = false;

        [Header("Damping & Smoothing")]
        public float smoothTime = 0.15f;
        public float eyeSmoothTime = 0.045f;
        public float headSmoothTime = 0.17f;
        public float chestSmoothTime = 0.30f;
        public float weightFadeTime = 0.20f;

        [Header("Micro-Saccades & Attention")]
        public float saccadeScale = 1.0f;
        public bool isThinking = false;
        public float gazeShiftMicroBlinkThresholdDeg = 8.0f;

        [Header("Two-Bone Arm IK & Transition Arcs")]
        public float wristClearanceArcHeightMeters = 0.05f;
        public float wristClearanceArcDurationSeconds = 0.34f;

        private Animator _animator;
        private Transform _characterTransform;
        private Transform _headTransform;
        private Transform _leftUpperArm;
        private Transform _leftLowerArm;
        private Transform _leftHand;
        private Transform _rightUpperArm;
        private Transform _rightLowerArm;
        private Transform _rightHand;
        private Vector3 _currentVelocity;
        private Vector3 _dampedTargetPosition;
        private float _currentWeight;
        private float _weightVelocity;

        private readonly System.Random _saccadeRng = new System.Random(1337);
        private float _saccadeCountdown = 1.1f;
        private Vector2 _saccadeGoalDeg;
        private Vector2 _saccadeCurrentDeg;

        private bool _hasLastGazeShiftAngles;
        private Vector2 _lastGazeShiftAnglesDeg;
        private float _saccadeBlinkElapsed = -1f;
        private float _saccadeBlinkDuration = 0.14f;
        private float _saccadeBlinkPeak = 0.68f;
        private float _saccadeBlinkCooldown;
        private int _saccadeBlinkCount;

        private bool _transitionArcActive;
        private float _transitionArcElapsed;
        private float _transitionArcDuration = 0.34f;
        private float _transitionArcHeight = 0.05f;
        private Vector3 _arcStartLeftWorld;
        private Vector3 _arcStartRightWorld;
        private bool _arcLeftEnabled;
        private bool _arcRightEnabled;
        private float _currentArcClearanceMeters;
        private float _leftArmPinWeight;
        private float _rightArmPinWeight;
        private Vector3 _lastSolvedLeftWristWorld;
        private Vector3 _lastSolvedRightWristWorld;

        public Vector2 CurrentSaccadeOffsetDeg => _saccadeCurrentDeg;
        public float CurrentSaccadeMicroBlinkWeight { get; private set; }
        public int SaccadeBlinkCount => _saccadeBlinkCount;
        public bool IsTransitionArcActive => _transitionArcActive;
        public float TransitionArcProgress => _transitionArcActive && _transitionArcDuration > 1e-4f
            ? Mathf.Clamp01(_transitionArcElapsed / _transitionArcDuration)
            : 1f;
        public float CurrentTransitionArcClearanceMeters => _currentArcClearanceMeters;
        public float LeftArmPinWeight => _leftArmPinWeight;
        public float RightArmPinWeight => _rightArmPinWeight;
        public Vector3 LastSolvedLeftWristWorld => _lastSolvedLeftWristWorld;
        public Vector3 LastSolvedRightWristWorld => _lastSolvedRightWristWorld;

        private void Awake()
        {
            _characterTransform = transform;
            _animator = GetComponent<Animator>();
        }

        private void Start()
        {
            if (_animator != null && _animator.isHuman)
            {
                _headTransform = _animator.GetBoneTransform(HumanBodyBones.Head);
            }
            ResolveArmBones();

            Transform root = _characterTransform != null ? _characterTransform : transform;
            Vector3 defaultForward = root.position + root.forward * 2.0f + Vector3.up * 1.4f;
            targetPosition = defaultForward;
            _dampedTargetPosition = defaultForward;
            _currentWeight = 0f;
        }

        /// <summary>
        /// Updates character root and head bone references when the active avatar is rebound.
        /// </summary>
        public void RebindCharacter(Transform characterRoot, Animator animator, Transform headBone = null)
        {
            _characterTransform = characterRoot != null ? characterRoot : transform;
            _animator = animator ?? (characterRoot != null ? characterRoot.GetComponentInChildren<Animator>(true) : GetComponent<Animator>());
            if (headBone != null)
            {
                _headTransform = headBone;
            }
            else if (_animator != null && _animator.isHuman)
            {
                _headTransform = _animator.GetBoneTransform(HumanBodyBones.Head);
            }
            else
            {
                _headTransform = null;
            }

            ResolveArmBones();
        }

        public void ConfigureArmIk(
            Transform leftUpperArm, Transform leftLowerArm, Transform leftHand,
            Transform rightUpperArm, Transform rightLowerArm, Transform rightHand)
        {
            _leftUpperArm = leftUpperArm;
            _leftLowerArm = leftLowerArm;
            _leftHand = leftHand;
            _rightUpperArm = rightUpperArm;
            _rightLowerArm = rightLowerArm;
            _rightHand = rightHand;
        }

        private void ResolveArmBones()
        {
            if (_animator != null && _animator.isHuman)
            {
                _leftUpperArm ??= _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                _leftLowerArm ??= _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                _leftHand ??= _animator.GetBoneTransform(HumanBodyBones.LeftHand);
                _rightUpperArm ??= _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                _rightLowerArm ??= _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                _rightHand ??= _animator.GetBoneTransform(HumanBodyBones.RightHand);
            }
        }

        /// <summary>
        /// Sets Look-At target from normalized viewport screen coordinates [-1, 1].
        /// </summary>
        public void SetLookAtTarget(float normX, float normY, bool active)
        {
            float clampedX = (!float.IsNaN(normX) && !float.IsInfinity(normX)) ? Mathf.Clamp(normX, -1.0f, 1.0f) : 0f;
            float clampedY = (!float.IsNaN(normY) && !float.IsInfinity(normY)) ? Mathf.Clamp(normY, -1.0f, 1.0f) : 0f;

            ikActive = active;

            Transform root = _characterTransform != null ? _characterTransform : transform;
            Vector3 headPos = _headTransform != null
                ? _headTransform.position
                : root.position + Vector3.up * 1.45f;

            if (active)
            {
                float targetYaw = clampedX * maxYawDeg;
                float targetPitch = clampedY > 0 ? clampedY * maxPitchDeg : clampedY * Mathf.Abs(minPitchDeg);

                CheckGazeShiftMicroBlink(new Vector2(targetYaw, targetPitch));

                Quaternion rot = Quaternion.Euler(-targetPitch, targetYaw, 0f);
                Vector3 gazeDir = root.rotation * rot * Vector3.forward;
                targetPosition = headPos + gazeDir * 2.0f;
            }
            else
            {
                CheckGazeShiftMicroBlink(Vector2.zero);
                targetPosition = headPos + root.forward * 2.0f;
            }
        }

        /// <summary>
        /// Sets direct world-space target position.
        /// </summary>
        public void SetLookAtPosition(Vector3 worldPos, bool active)
        {
            targetPosition = worldPos;
            ikActive = active;

            Transform root = _characterTransform != null ? _characterTransform : transform;
            Vector3 headPos = _headTransform != null
                ? _headTransform.position
                : root.position + Vector3.up * 1.45f;
            Vector3 localDir = Quaternion.Inverse(root.rotation) * (worldPos - headPos);
            if (active && localDir.sqrMagnitude > 1e-6f && localDir.z > 0.01f)
            {
                Vector3 dirNorm = localDir.normalized;
                float yaw = Mathf.Clamp(Mathf.Atan2(dirNorm.x, dirNorm.z) * Mathf.Rad2Deg, minYawDeg, maxYawDeg);
                float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(dirNorm.y, -1f, 1f)) * Mathf.Rad2Deg, minPitchDeg, maxPitchDeg);
                CheckGazeShiftMicroBlink(new Vector2(yaw, pitch));
            }
            else if (!active)
            {
                CheckGazeShiftMicroBlink(Vector2.zero);
            }
        }

        private void CheckGazeShiftMicroBlink(Vector2 newAnglesDeg)
        {
            if (!_hasLastGazeShiftAngles)
            {
                _lastGazeShiftAnglesDeg = newAnglesDeg;
                _hasLastGazeShiftAngles = true;
                return;
            }

            float deltaDeg = Vector2.Distance(newAnglesDeg, _lastGazeShiftAnglesDeg);
            if (deltaDeg >= Mathf.Max(1f, gazeShiftMicroBlinkThresholdDeg))
            {
                _lastGazeShiftAnglesDeg = newAnglesDeg;
                if (_saccadeBlinkCooldown <= 0f)
                {
                    _saccadeBlinkElapsed = 0f;
                    _saccadeBlinkDuration = 0.14f;
                    _saccadeBlinkPeak = 0.68f;
                    _saccadeBlinkCooldown = 0.28f;
                    _saccadeBlinkCount++;
                    CurrentSaccadeMicroBlinkWeight = 0.15f;
                }
            }
        }

        /// <summary>
        /// Advances autonomous eye micro-saccades (rapid ~50ms eye darts every 0.9-2.4s, or
        /// upward-side cognitive gaze when thinking) and gaze-shift coupled micro-blinks.
        /// </summary>
        public void StepSaccades(float dt)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float scale = Mathf.Clamp(saccadeScale, 0.25f, 1.8f);

            if (_saccadeBlinkCooldown > 0f)
            {
                _saccadeBlinkCooldown = Mathf.Max(0f, _saccadeBlinkCooldown - safeDt);
            }

            if (_saccadeBlinkElapsed >= 0f)
            {
                _saccadeBlinkElapsed += safeDt;
                if (_saccadeBlinkElapsed >= _saccadeBlinkDuration)
                {
                    _saccadeBlinkElapsed = -1f;
                    CurrentSaccadeMicroBlinkWeight = 0f;
                }
                else
                {
                    float u = Mathf.Clamp01(_saccadeBlinkElapsed / _saccadeBlinkDuration);
                    CurrentSaccadeMicroBlinkWeight = Mathf.Sin(u * Mathf.PI) * _saccadeBlinkPeak;
                }
            }
            else
            {
                CurrentSaccadeMicroBlinkWeight = 0f;
            }

            if (isThinking)
            {
                _saccadeGoalDeg = new Vector2(8.5f * scale, 6.0f * scale);
            }
            else
            {
                _saccadeCountdown -= safeDt;
                if (_saccadeCountdown <= 0f)
                {
                    _saccadeCountdown = 0.9f + (float)_saccadeRng.NextDouble() * 1.5f;
                    float yaw = ((float)_saccadeRng.NextDouble() * 2f - 1f) * 1.25f * scale;
                    float pitch = ((float)_saccadeRng.NextDouble() * 2f - 1f) * 0.85f * scale;
                    _saccadeGoalDeg = new Vector2(yaw, pitch);
                }
            }

            float saccadeAlpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.02f, eyeSmoothTime));
            _saccadeCurrentDeg = Vector2.Lerp(_saccadeCurrentDeg, _saccadeGoalDeg, saccadeAlpha);
        }

        /// <summary>
        /// Triggers a smooth quadratic Bezier upward wrist-clearance arc (+5cm default) across seated state transitions.
        /// </summary>
        public void TriggerWristClearanceTransition(
            Vector3 fromLeftWristWorld,
            Vector3 fromRightWristWorld,
            bool leftEnabled,
            bool rightEnabled,
            float durationSec = -1f,
            float arcHeightMeters = -1f)
        {
            _arcStartLeftWorld = fromLeftWristWorld;
            _arcStartRightWorld = fromRightWristWorld;
            _arcLeftEnabled = leftEnabled;
            _arcRightEnabled = rightEnabled;
            _transitionArcDuration = durationSec > 0.01f ? durationSec : Mathf.Max(0.10f, wristClearanceArcDurationSeconds);
            _transitionArcHeight = arcHeightMeters >= 0f ? arcHeightMeters : Mathf.Max(0f, wristClearanceArcHeightMeters);
            _transitionArcElapsed = 0f;
            _transitionArcActive = leftEnabled || rightEnabled;
            _currentArcClearanceMeters = 0f;
        }

        /// <summary>
        /// Evaluates runtime analytic two-bone arm/wrist IK pinning and active Bezier transition arcs
        /// after OrganicLayerEvaluator spine/chest breathing deltas.
        /// </summary>
        public void StepArmIk(
            float dt,
            Vector3 leftWristGoalWorld,
            Vector3 rightWristGoalWorld,
            Vector3 leftElbowPoleWorld,
            Vector3 rightElbowPoleWorld,
            Quaternion leftHandGoalRot,
            Quaternion rightHandGoalRot,
            float leftPinWeight,
            float rightPinWeight,
            float minDeskWristY = 0.728f)
        {
            ResolveArmBones();
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            _leftArmPinWeight = Mathf.Clamp01(leftPinWeight);
            _rightArmPinWeight = Mathf.Clamp01(rightPinWeight);

            Vector3 leftTarget = leftWristGoalWorld;
            Vector3 rightTarget = rightWristGoalWorld;
            _currentArcClearanceMeters = 0f;

            if (_transitionArcActive)
            {
                _transitionArcElapsed += safeDt;
                float rawT = Mathf.Clamp01(_transitionArcElapsed / Mathf.Max(0.01f, _transitionArcDuration));
                float u = rawT * rawT * (3f - 2f * rawT);

                if (_arcLeftEnabled)
                {
                    Vector3 midL = 0.5f * (_arcStartLeftWorld + leftWristGoalWorld) + Vector3.up * (_transitionArcHeight * 2f);
                    leftTarget = EvaluateQuadraticBezier(_arcStartLeftWorld, midL, leftWristGoalWorld, u);
                    leftTarget.y = Mathf.Max(leftTarget.y, minDeskWristY);
                    _leftArmPinWeight = Mathf.Max(_leftArmPinWeight, 1f);
                }

                if (_arcRightEnabled)
                {
                    Vector3 midR = 0.5f * (_arcStartRightWorld + rightWristGoalWorld) + Vector3.up * (_transitionArcHeight * 2f);
                    rightTarget = EvaluateQuadraticBezier(_arcStartRightWorld, midR, rightWristGoalWorld, u);
                    rightTarget.y = Mathf.Max(rightTarget.y, minDeskWristY);
                    _rightArmPinWeight = Mathf.Max(_rightArmPinWeight, 1f);
                }

                _currentArcClearanceMeters = 4f * (1f - u) * u * _transitionArcHeight;

                if (rawT >= 1f)
                {
                    _transitionArcActive = false;
                    _currentArcClearanceMeters = 0f;
                }
            }

            if (_leftArmPinWeight > 0.001f && _leftUpperArm != null && _leftLowerArm != null && _leftHand != null)
            {
                if (leftTarget.y < minDeskWristY && minDeskWristY > 0.1f)
                {
                    leftTarget.y = minDeskWristY;
                }
                SolveTwoBoneArmIkWorld(_leftUpperArm, _leftLowerArm, _leftHand, leftTarget, leftElbowPoleWorld, leftHandGoalRot, _leftArmPinWeight);
                _lastSolvedLeftWristWorld = _leftHand.position;
            }
            else if (_leftHand != null)
            {
                _lastSolvedLeftWristWorld = _leftHand.position;
            }

            if (_rightArmPinWeight > 0.001f && _rightUpperArm != null && _rightLowerArm != null && _rightHand != null)
            {
                if (rightTarget.y < minDeskWristY && minDeskWristY > 0.1f)
                {
                    rightTarget.y = minDeskWristY;
                }
                SolveTwoBoneArmIkWorld(_rightUpperArm, _rightLowerArm, _rightHand, rightTarget, rightElbowPoleWorld, rightHandGoalRot, _rightArmPinWeight);
                _lastSolvedRightWristWorld = _rightHand.position;
            }
            else if (_rightHand != null)
            {
                _lastSolvedRightWristWorld = _rightHand.position;
            }
        }

        public static Vector3 EvaluateQuadraticBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float u = Mathf.Clamp01(t);
            float omt = 1f - u;
            return (omt * omt) * p0 + (2f * omt * u) * p1 + (u * u) * p2;
        }

        /// <summary>
        /// Analytic world-space two-bone arm IK solver preserving natural forearm twist and hand orientation.
        /// </summary>
        public static bool SolveTwoBoneArmIkWorld(
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Vector3 wristTargetWorld,
            Vector3 elbowPoleWorld,
            Quaternion? desiredHandWorldRot = null,
            float weight = 1f)
        {
            return SolveTwoBoneChainIkWorld(
                upperArm,
                lowerArm,
                hand,
                wristTargetWorld,
                elbowPoleWorld,
                desiredHandWorldRot,
                weight);
        }

        public static bool SolveTwoBoneLegIkWorld(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Vector3 ankleTargetWorld,
            Vector3 kneePoleWorld,
            Quaternion? desiredFootWorldRot = null,
            float weight = 1f)
        {
            return SolveTwoBoneChainIkWorld(
                upperLeg,
                lowerLeg,
                foot,
                ankleTargetWorld,
                kneePoleWorld,
                desiredFootWorldRot,
                weight);
        }

        /// <summary>
        /// Computes an anatomical, spin-safe world-space knee pole aligned with the posed pelvis
        /// and foot facing directions (plus valid forward FK knee-plane hints), preventing backward
        /// knee flips during 180/360-degree K-pop turns.
        /// </summary>
        public static Vector3 ComputeAnatomicalKneePoleWorld(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Transform hips,
            Transform rootTf,
            Vector3 ankleTargetWorld,
            Quaternion desiredFootWorldRot,
            Quaternion restHipsInitWorldRot,
            Quaternion restFootInitWorldRot,
            bool hasRestHips,
            bool hasRestFoot)
        {
            Vector3 rootFwd = rootTf != null ? rootTf.forward : Vector3.forward;
            Vector3 rootUp = rootTf != null ? rootTf.up : Vector3.up;
            Quaternion rootRot = rootTf != null ? rootTf.rotation : Quaternion.identity;

            Quaternion hipsDeltaWorld = Quaternion.identity;
            Vector3 pelvisFwd = rootFwd;
            Vector3 pelvisUp = rootUp;
            if (hips != null && hasRestHips)
            {
                hipsDeltaWorld = hips.rotation * Quaternion.Inverse(rootRot * restHipsInitWorldRot);
                Vector3 pf = hipsDeltaWorld * rootFwd;
                if (pf.sqrMagnitude > 1e-6f) pelvisFwd = pf.normalized;
                Vector3 pu = hipsDeltaWorld * rootUp;
                if (pu.sqrMagnitude > 1e-6f) pelvisUp = pu.normalized;
            }

            // Project pelvis & foot facing onto the pelvis horizontal plane (orthogonal to pelvisUp)
            // so ankle plantarflexion / pointed toes NEVER pull the knee pole downward or invert kicks.
            Vector3 pelvisHoriz = pelvisFwd - pelvisUp * Vector3.Dot(pelvisFwd, pelvisUp);
            pelvisHoriz = pelvisHoriz.sqrMagnitude > 1e-6f ? pelvisHoriz.normalized : pelvisFwd;

            Vector3 footHoriz = pelvisHoriz;
            float footTurnWeight = 0f;
            if (hasRestFoot)
            {
                Quaternion footDeltaWorld = desiredFootWorldRot * Quaternion.Inverse(rootRot * restFootInitWorldRot);
                Vector3 ff = footDeltaWorld * rootFwd;
                Vector3 fh = ff - pelvisUp * Vector3.Dot(ff, pelvisUp);
                float fhMag = fh.magnitude;
                if (fhMag > 1e-4f)
                {
                    footHoriz = fh / fhMag;
                    // Smoothly fade foot yaw influence if toe points nearly straight along +/-pelvisUp
                    footTurnWeight = 0.40f * Mathf.Clamp01(fhMag / 0.35f);
                }
            }

            Vector3 facingHoriz = pelvisHoriz * (1f - footTurnWeight) + footHoriz * footTurnWeight;
            facingHoriz = facingHoriz.sqrMagnitude > 1e-5f ? facingHoriz.normalized : pelvisHoriz;

            Vector3 hipPos = upperLeg != null ? upperLeg.position : ankleTargetWorld + Vector3.up * 0.8f;
            Vector3 legVec = ankleTargetWorld - hipPos;
            Vector3 legDir = legVec.sqrMagnitude > 1e-6f ? legVec.normalized : Vector3.down;

            // Anatomical anterior knee normal: Cross(legDir, sagittalRight) continuously rotates
            // from +facingHoriz (standing) -> +pelvisUp (horizontal forward kick) -> turned facing on 180/360 spins.
            Vector3 sagittalRight = Vector3.Cross(pelvisUp, facingHoriz);
            Vector3 crossPole = sagittalRight.sqrMagnitude > 1e-6f
                ? Vector3.Cross(legDir, sagittalRight.normalized)
                : Vector3.zero;
            Vector3 horizProj = facingHoriz - legDir * Vector3.Dot(facingHoriz, legDir);

            float crossMag = crossPole.magnitude;
            Vector3 poleDir;
            if (crossMag > 0.35f)
            {
                poleDir = crossPole / crossMag;
            }
            else
            {
                // Side-split / lateral-kick transition: blend smoothly to projected facingHoriz
                Vector3 fallbackDir = horizProj.sqrMagnitude > 1e-6f ? horizProj.normalized : pelvisUp;
                float tCross = Mathf.Clamp01(crossMag / 0.35f);
                Vector3 crossUnit = crossMag > 1e-5f ? (crossPole / crossMag) : fallbackDir;
                poleDir = Vector3.Lerp(fallbackDir, crossUnit, tCross);
            }

            if (poleDir.sqrMagnitude < 1e-6f)
            {
                poleDir = pelvisUp - legDir * Vector3.Dot(pelvisUp, legDir);
                if (poleDir.sqrMagnitude < 1e-6f)
                {
                    poleDir = Vector3.Cross(legDir, Vector3.right);
                    if (poleDir.sqrMagnitude < 1e-6f) poleDir = rootFwd;
                }
            }
            poleDir.Normalize();

            if (upperLeg != null && lowerLeg != null && foot != null)
            {
                Vector3 curUpper = lowerLeg.position - upperLeg.position;
                Vector3 curLower = foot.position - lowerLeg.position;
                if (curUpper.sqrMagnitude > 1e-6f && curLower.sqrMagnitude > 1e-6f)
                {
                    float curBendDeg = Vector3.Angle(curUpper, curLower);
                    if (curBendDeg > 4.0f)
                    {
                        Vector3 fkBend = curUpper - legDir * Vector3.Dot(curUpper, legDir);
                        if (fkBend.sqrMagnitude > 1e-6f)
                        {
                            fkBend.Normalize();
                            // Reject backward/inverted FK bends against the true anatomical anterior knee normal
                            if (Vector3.Dot(fkBend, poleDir) > 0.15f)
                            {
                                float fkWeight = Mathf.Clamp01((curBendDeg - 4.0f) / 30.0f) * 0.50f;
                                poleDir = Vector3.Lerp(poleDir, fkBend, fkWeight).normalized;
                            }
                        }
                    }
                }
            }

            return 0.5f * (hipPos + ankleTargetWorld) + poleDir * 0.45f;
        }

        /// <summary>
        /// Angle-clamped 1-bone Toe IK solver (MMD 左つま先ＩＫ / 右つま先ＩＫ): aims the foot-to-toe axis
        /// toward <paramref name="toeTargetWorld"/> without exceeding natural ankle pitch/roll limits.
        /// </summary>
        public static bool SolveOneBoneToeAimIkWorld(
            Transform foot,
            Transform toes,
            Vector3 toeTargetWorld,
            float maxAngleDeg = 65f,
            float weight = 1f)
        {
            if (foot == null || toes == null) return false;
            float w = Mathf.Clamp01(weight);
            if (w <= 1e-4f) return false;

            Vector3 curVec = toes.position - foot.position;
            Vector3 wantVec = toeTargetWorld - foot.position;
            if (curVec.sqrMagnitude < 1e-6f || wantVec.sqrMagnitude < 1e-6f) return false;

            Quaternion rawDelta = Quaternion.FromToRotation(curVec.normalized, wantVec.normalized);
            rawDelta.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (!float.IsFinite(angleDeg) || axis.sqrMagnitude < 1e-6f) return false;
            if (angleDeg > 180f) angleDeg -= 360f;

            float limit = Mathf.Clamp(maxAngleDeg, 5f, 85f);
            float clampedAngle = Mathf.Clamp(angleDeg, -limit, limit) * w;
            if (Mathf.Abs(clampedAngle) < 1e-4f) return true;

            Quaternion applied = Quaternion.AngleAxis(clampedAngle, axis.normalized);
            foot.rotation = Quaternion.Normalize(applied * foot.rotation);
            return true;
        }

        private static bool SolveTwoBoneChainIkWorld(
            Transform upperBone,
            Transform lowerBone,
            Transform endBone,
            Vector3 endTargetWorld,
            Vector3 midPoleWorld,
            Quaternion? desiredEndWorldRot = null,
            float weight = 1f)
        {
            if (upperBone == null || lowerBone == null || endBone == null) return false;
            float w = Mathf.Clamp01(weight);
            if (w <= 1e-4f) return false;

            Vector3 sPos = upperBone.position;
            Vector3 eCur = lowerBone.position;
            Vector3 hCur = endBone.position;

            float l1 = Vector3.Distance(sPos, eCur);
            float l2 = Vector3.Distance(eCur, hCur);
            if (l1 < 1e-4f || l2 < 1e-4f) return false;

            Vector3 targetPos = Vector3.Lerp(hCur, endTargetWorld, w);
            Vector3 st = targetPos - sPos;
            float rawDist = st.magnitude;
            float minReach = Mathf.Abs(l1 - l2) + 0.015f;
            float maxReach = l1 + l2 - 0.004f;
            float dist = Mathf.Clamp(rawDist, minReach, maxReach);
            Vector3 uSt = rawDist > 1e-5f ? (st / rawDist) : (eCur - sPos).normalized;

            Vector3 poleVec = midPoleWorld - sPos;
            Vector3 poleProj = poleVec - uSt * Vector3.Dot(poleVec, uSt);
            if (poleProj.sqrMagnitude < 1e-6f)
            {
                Vector3 curBend = eCur - sPos;
                poleProj = curBend - uSt * Vector3.Dot(curBend, uSt);
                if (poleProj.sqrMagnitude < 1e-6f)
                {
                    poleProj = Vector3.Cross(uSt, Vector3.up);
                    if (poleProj.sqrMagnitude < 1e-6f) poleProj = Vector3.right;
                }
            }
            Vector3 uPole = poleProj.normalized;

            float cosA = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 desiredMid = sPos + uSt * (l1 * cosA) + uPole * (l1 * sinA);

            Quaternion preservedEndRot = desiredEndWorldRot.HasValue
                ? Quaternion.Slerp(endBone.rotation, desiredEndWorldRot.Value, w)
                : endBone.rotation;

            Vector3 curUpperDir = (lowerBone.position - upperBone.position).normalized;
            Vector3 wantUpperDir = (desiredMid - upperBone.position).normalized;
            if (curUpperDir.sqrMagnitude > 1e-6f && wantUpperDir.sqrMagnitude > 1e-6f)
            {
                Quaternion qUpperDelta = Vector3.Dot(curUpperDir, wantUpperDir) < -0.999f
                    ? Quaternion.AngleAxis(180f, uPole)
                    : Quaternion.FromToRotation(curUpperDir, wantUpperDir);
                upperBone.rotation = qUpperDelta * upperBone.rotation;
            }

            Vector3 curLowerDir = (endBone.position - lowerBone.position).normalized;
            Vector3 wantLowerDir = (targetPos - lowerBone.position).normalized;
            if (curLowerDir.sqrMagnitude > 1e-6f && wantLowerDir.sqrMagnitude > 1e-6f)
            {
                Quaternion qLowerDelta = Vector3.Dot(curLowerDir, wantLowerDir) < -0.999f
                    ? Quaternion.AngleAxis(180f, uPole)
                    : Quaternion.FromToRotation(curLowerDir, wantLowerDir);
                lowerBone.rotation = qLowerDelta * lowerBone.rotation;
            }

            endBone.rotation = preservedEndRot;
            return true;
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (_animator == null) return;

            float targetW = ikActive ? lookAtWeight : 0.0f;
            _currentWeight = Mathf.SmoothDamp(_currentWeight, targetW, ref _weightVelocity, weightFadeTime);

            if (_currentWeight < 0.001f)
            {
                _animator.SetLookAtWeight(0f);
                return;
            }

            Transform root = _characterTransform != null ? _characterTransform : transform;
            Vector3 desiredPos = targetTransform != null ? targetTransform.position : targetPosition;
            Vector3 headPos = _headTransform != null ? _headTransform.position : root.position + Vector3.up * 1.45f;
            Vector3 offset = desiredPos - headPos;
            Vector3 localDir = offset.sqrMagnitude > 1e-6f
                ? Quaternion.Inverse(root.rotation) * offset.normalized
                : Vector3.forward;

            if (localDir.z > 0.01f)
            {
                float yaw = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, minYawDeg, maxYawDeg);
                float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, minPitchDeg, maxPitchDeg);

                Quaternion clampedRot = Quaternion.Euler(-pitch, yaw, 0f);
                desiredPos = headPos + (root.rotation * clampedRot * Vector3.forward) * offset.magnitude;
            }

            _dampedTargetPosition = Vector3.SmoothDamp(_dampedTargetPosition, desiredPos, ref _currentVelocity, smoothTime);

            _animator.SetLookAtWeight(_currentWeight, bodyWeight, headWeight, eyesWeight, clampWeight);
            _animator.SetLookAtPosition(_dampedTargetPosition);
        }
    }
}
