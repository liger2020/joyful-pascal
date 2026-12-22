using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Interactive procedural 3D cursor toys that Miyuki actively tracks and playfully catches.
    /// </summary>
    public enum CursorToyKind
    {
        None = 0,
        GlowingFirefly = 1,
        PaperPlane = 2,
        FloatingPen = 3
    }

    /// <summary>
    /// Spawns and manages 3 lightweight, zero-asset procedural URP cursor toys
    /// (<see cref="CursorToyKind.GlowingFirefly"/>, <see cref="CursorToyKind.PaperPlane"/>,
    /// <see cref="CursorToyKind.FloatingPen"/>), drags them smoothly in a camera-facing play plane
    /// in front of Miyuki, feeds live toy world position into <see cref="MiyukiIkController.SetLookAtPosition"/>,
    /// drives playful 2-bone arm IK reach-and-catch swipes with sparkle bursts, and auto-clears cleanly
    /// during Dance, GroupDance, or Option 1 Visible-Hands ASMR (<see cref="MiyukiActivityState.AsmrHeadRest"/>).
    /// </summary>
    public sealed class MiyukiCursorToyController : IDisposable
    {
        public const float ReachTriggerRadiusMeters = 0.64f;
        public const float CatchDistanceMeters = 0.095f;
        public const float CatchCooldownSeconds = 1.60f;
        public const float CatchReactionDurationSeconds = 0.72f;
        private const int TrailPoolCount = 5;
        private const int SparkleBurstCount = 8;

        private readonly List<UnityEngine.Object> _ownedObjects = new List<UnityEngine.Object>(32);
        private readonly Transform[] _trailNodes = new Transform[TrailPoolCount];
        private readonly Material[] _trailMaterials = new Material[TrailPoolCount];
        private readonly Vector3[] _trailPositions = new Vector3[TrailPoolCount];
        private readonly Transform[] _sparkleNodes = new Transform[SparkleBurstCount];
        private readonly Vector3[] _sparkleDirs = new Vector3[SparkleBurstCount];

        private GameObject _visualRoot;
        private GameObject _fireflyGroup;
        private Transform _fireflyWingLeft;
        private Transform _fireflyWingRight;
        private Transform _fireflyHaloBillboard;
        private Light _fireflyLight;
        private Texture2D _softGlowTexture;
        private Camera _lastCamera;
        private GameObject _paperPlaneGroup;
        private Mesh _paperPlaneMesh;
        private GameObject _floatingPenGroup;
        private GameObject _trailContainer;
        private GameObject _sparkleContainer;

        private static readonly int ShaderIdBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ShaderIdColor = Shader.PropertyToID("_Color");
        private static readonly int ShaderIdEmissionColor = Shader.PropertyToID("_EmissionColor");

        private CursorToyKind _activeToy = CursorToyKind.None;
        private CursorToyKind _syncedTrailColorToy = CursorToyKind.None;
        private bool _isPausedForActivity;
        private bool _wasDrivingLookAt;
        private Vector3 _goalWorldPos;
        private Vector3 _currentWorldPos;
        private Vector3 _velocityWorld;
        private float _toyElapsed;
        private float _trailRecordTimer;

        private bool _isReaching;
        private bool _useLeftArm;
        private float _reachWeight;
        private float _reachDwellInRange;
        private float _catchCooldownRemaining;
        private float _catchReactionRemaining;
        private float _sparkleBurstElapsed = -1f;
        private Vector3 _sparkleOriginWorld;
        private Vector3 _lastSolvedCatchHandWorld;
        private int _totalCatchCount;
        private TactileFacialOverlay _currentFacialOverlay;

        public event Action<CursorToyKind, Vector3, int> OnToyCaught;

        public CursorToyKind ActiveToy => _activeToy;
        public bool IsActive => _activeToy != CursorToyKind.None && !_isPausedForActivity;
        public bool IsPausedForActivity => _isPausedForActivity;
        public bool IsToyVisualVisible => _visualRoot != null && _visualRoot.activeSelf;
        public Vector3 GoalWorldPosition => _goalWorldPos;
        public Vector3 CurrentToyWorldPosition => _currentWorldPos;
        public bool IsReaching => _isReaching || _reachWeight > 0.01f;
        public bool IsUsingLeftArm => _useLeftArm;
        public float CurrentReachWeight => _reachWeight;
        public int TotalCatchCount => _totalCatchCount;
        public Vector3 LastSolvedCatchHandWorld => _lastSolvedCatchHandWorld;
        public bool IsSparkleBurstActive => _sparkleBurstElapsed >= 0f && _sparkleBurstElapsed < 0.48f;
        public TactileFacialOverlay CurrentFacialOverlay => _currentFacialOverlay;
        public Mesh PaperPlaneMesh => _paperPlaneMesh;

        public static CursorToyKind ParseToyKind(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return CursorToyKind.None;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            return n switch
            {
                "glowingfirefly" or "firefly" => CursorToyKind.GlowingFirefly,
                "paperplane" or "plane" => CursorToyKind.PaperPlane,
                "floatingpen" or "pen" => CursorToyKind.FloatingPen,
                _ => CursorToyKind.None
            };
        }

        public static string ToDisplayName(CursorToyKind kind) => kind switch
        {
            CursorToyKind.GlowingFirefly => "Firefly",
            CursorToyKind.PaperPlane => "Plane",
            CursorToyKind.FloatingPen => "Pen",
            _ => "Off"
        };

        /// <summary>
        /// Activates one of the 3 cursor toys or clears it when <see cref="CursorToyKind.None"/>.
        /// </summary>
        public void SetActiveToy(
            CursorToyKind kind,
            Transform rootTf,
            bool isSeatedMode,
            bool isBlockedByActivity = false,
            MiyukiIkController ikController = null)
        {
            if (isBlockedByActivity || kind == CursorToyKind.None)
            {
                _isPausedForActivity = isBlockedByActivity;
                ClearToy(ikController);
                return;
            }

            _isPausedForActivity = false;
            bool changed = _activeToy != kind;
            _activeToy = kind;

            EnsureVisualHierarchy(rootTf);

            if (changed || _currentWorldPos.sqrMagnitude < 1e-6f)
            {
                Vector3 defaultLocal = isSeatedMode
                    ? new Vector3(0.20f, 1.03f, 0.44f)
                    : new Vector3(0.24f, 1.32f, 0.50f);
                Vector3 startWorld = rootTf != null ? rootTf.TransformPoint(defaultLocal) : defaultLocal;
                _goalWorldPos = startWorld;
                _currentWorldPos = startWorld;
                _velocityWorld = Vector3.zero;
                ResetTrailTo(startWorld);
            }

            _isReaching = false;
            _reachWeight = 0f;
            _reachDwellInRange = 0f;
            _catchCooldownRemaining = 0.25f;
            _catchReactionRemaining = 0f;

            SyncActiveVisualGroup();
        }

        /// <summary>
        /// Immediately pauses and clears any active cursor toy when entering Dance, GroupDance, or AsmrHeadRest.
        /// </summary>
        public void NotifyBlockedByActivity(MiyukiIkController ikController = null)
        {
            _isPausedForActivity = true;
            ClearToy(ikController);
        }

        /// <summary>
        /// Clears the active toy, hides all procedural visuals, zeroes arm IK reach, and releases Look-At.
        /// </summary>
        public void ClearToy(MiyukiIkController ikController = null)
        {
            _activeToy = CursorToyKind.None;
            _isReaching = false;
            _reachWeight = 0f;
            _reachDwellInRange = 0f;
            _catchCooldownRemaining = 0f;
            _catchReactionRemaining = 0f;
            _sparkleBurstElapsed = -1f;
            _currentFacialOverlay = default;

            if (_visualRoot != null)
            {
                _visualRoot.SetActive(false);
            }
            if (_trailContainer != null)
            {
                _trailContainer.SetActive(false);
            }
            if (_sparkleContainer != null)
            {
                _sparkleContainer.SetActive(false);
            }
            if (_wasDrivingLookAt)
            {
                _wasDrivingLookAt = false;
                if (ikController != null)
                {
                    ikController.SetLookAtPosition(_currentWorldPos, false);
                }
            }
        }

        /// <summary>
        /// Projects normalized screen coordinates [0..1] onto a camera-facing play plane in front of Miyuki.
        /// </summary>
        public Vector3 UpdatePointerFromNormalizedScreen(
            Vector2 viewportNorm01,
            Camera cam,
            Transform rootTf,
            bool isSeatedMode)
        {
            if (_activeToy == CursorToyKind.None || _isPausedForActivity)
            {
                return _currentWorldPos;
            }

            float vx = (!float.IsNaN(viewportNorm01.x) && !float.IsInfinity(viewportNorm01.x)) ? Mathf.Clamp01(viewportNorm01.x) : 0.5f;
            float vy = (!float.IsNaN(viewportNorm01.y) && !float.IsInfinity(viewportNorm01.y)) ? Mathf.Clamp01(viewportNorm01.y) : 0.5f;

            if (cam != null) _lastCamera = cam;
            Vector3 candidateWorld;
            if (cam != null && rootTf != null)
            {
                Ray ray = cam.ViewportPointToRay(new Vector3(vx, vy, 0f));
                Vector3 planeCenter = rootTf.TransformPoint(new Vector3(0f, isSeatedMode ? 1.02f : 1.30f, 0.44f));
                Vector3 planeNormal = -cam.transform.forward;
                if (planeNormal.sqrMagnitude < 1e-5f) planeNormal = rootTf.forward;
                var playPlane = new Plane(planeNormal.normalized, planeCenter);

                if (playPlane.Raycast(ray, out float enter) && enter > 0.05f && enter < 10f)
                {
                    candidateWorld = ray.GetPoint(enter);
                }
                else
                {
                    candidateWorld = planeCenter;
                }
            }
            else if (rootTf != null)
            {
                float lx = (0.5f - vx) * 0.90f;
                float ly = Mathf.Lerp(isSeatedMode ? 0.80f : 0.90f, isSeatedMode ? 1.38f : 1.66f, vy);
                candidateWorld = rootTf.TransformPoint(new Vector3(lx, ly, 0.44f));
            }
            else
            {
                candidateWorld = new Vector3((0.5f - vx) * 0.90f, Mathf.Lerp(0.85f, 1.55f, vy), 0.44f);
            }

            UpdatePointerWorldPosition(candidateWorld, rootTf, isSeatedMode);
            return _goalWorldPos;
        }

        /// <summary>
        /// Sets a direct world-space drag target for the active toy (clamped into a safe play volume in front of Miyuki).
        /// </summary>
        public void UpdatePointerWorldPosition(Vector3 worldPos, Transform rootTf = null, bool isSeatedMode = false)
        {
            if (_activeToy == CursorToyKind.None || _isPausedForActivity) return;
            if (!IsFinite(worldPos)) return;

            if (rootTf != null)
            {
                Vector3 local = rootTf.InverseTransformPoint(worldPos);
                local.x = Mathf.Clamp(local.x, -0.68f, 0.68f);
                local.y = Mathf.Clamp(local.y, isSeatedMode ? 0.77f : 0.68f, isSeatedMode ? 1.48f : 1.82f);
                local.z = Mathf.Clamp(local.z, 0.22f, 0.95f);
                _goalWorldPos = rootTf.TransformPoint(local);
            }
            else
            {
                _goalWorldPos = worldPos;
            }
        }

        /// <summary>
        /// Advances toy flight, visual animations, and feeds active toy world position into
        /// <see cref="MiyukiIkController.SetLookAtPosition"/> (called before Look-At skeletal overlay).
        /// </summary>
        public void StepToyAndLookAt(
            float dt,
            Transform rootTf,
            MiyukiIkController ikController,
            bool isSeatedMode,
            bool isBlockedByActivity,
            Camera viewCamera = null)
        {
            if (viewCamera != null) _lastCamera = viewCamera;
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (isBlockedByActivity)
            {
                if (_activeToy != CursorToyKind.None || !_isPausedForActivity || _wasDrivingLookAt)
                {
                    NotifyBlockedByActivity(ikController);
                }
                return;
            }

            _isPausedForActivity = false;
            StepSparkleBurst(safeDt);

            if (_activeToy == CursorToyKind.None)
            {
                if (_wasDrivingLookAt && ikController != null)
                {
                    _wasDrivingLookAt = false;
                    ikController.SetLookAtPosition(_currentWorldPos, false);
                }
                _currentFacialOverlay = default;
                return;
            }

            _toyElapsed += safeDt;
            if (_catchCooldownRemaining > 0f)
            {
                _catchCooldownRemaining = Mathf.Max(0f, _catchCooldownRemaining - safeDt);
            }
            if (_catchReactionRemaining > 0f)
            {
                _catchReactionRemaining = Mathf.Max(0f, _catchReactionRemaining - safeDt);
            }

            EnsureVisualHierarchy(rootTf);
            SyncActiveVisualGroup();

            // Smooth flight with subtle toy-specific organic motion
            Vector3 hoverOffset = ComputeOrganicHoverOffset(_activeToy, _toyElapsed);
            Vector3 targetWithHover = _goalWorldPos + hoverOffset;
            float followSpeed = _activeToy == CursorToyKind.PaperPlane ? 10.5f : 13.5f;
            float alpha = 1f - Mathf.Exp(-followSpeed * safeDt);
            Vector3 prevPos = _currentWorldPos;
            _currentWorldPos = Vector3.Lerp(_currentWorldPos, targetWithHover, alpha);
            if (safeDt > 1e-4f)
            {
                _velocityWorld = (_currentWorldPos - prevPos) / safeDt;
            }

            UpdateToyVisualTransform(safeDt, rootTf);

            // Feed live toy world position directly into Miyuki's Look-At controller (eyes + head)
            if (ikController != null)
            {
                ikController.SetLookAtPosition(_currentWorldPos, true);
                _wasDrivingLookAt = true;
            }
        }

        /// <summary>
        /// Steps playful 2-bone arm IK reach and catch detection after Look-At and seated arm IK.
        /// </summary>
        public void StepToyArmIkAndCatch(
            float dt,
            Transform rootTf,
            MiyukiIkController ikController,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isSeatedMode,
            bool suppressArmReach)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (_activeToy == CursorToyKind.None || _isPausedForActivity || suppressArmReach)
            {
                _isReaching = false;
                _reachWeight = Mathf.Lerp(_reachWeight, 0f, 1f - Mathf.Exp(-12f * safeDt));
                if (_reachWeight < 0.005f) _reachWeight = 0f;
                UpdateFacialOverlay();
                return;
            }

            Transform lShoulder = ResolveBone(HumanBodyBones.LeftUpperArm, poseCompositor, animator, vrmInstance);
            Transform rShoulder = ResolveBone(HumanBodyBones.RightUpperArm, poseCompositor, animator, vrmInstance);
            Transform lLower = ResolveBone(HumanBodyBones.LeftLowerArm, poseCompositor, animator, vrmInstance);
            Transform rLower = ResolveBone(HumanBodyBones.RightLowerArm, poseCompositor, animator, vrmInstance);
            Transform lHand = ResolveBone(HumanBodyBones.LeftHand, poseCompositor, animator, vrmInstance);
            Transform rHand = ResolveBone(HumanBodyBones.RightHand, poseCompositor, animator, vrmInstance);

            float dLeft = lShoulder != null ? Vector3.Distance(_currentWorldPos, lShoulder.position) : float.MaxValue;
            float dRight = rShoulder != null ? Vector3.Distance(_currentWorldPos, rShoulder.position) : float.MaxValue;
            bool pickLeft = dLeft <= dRight;
            float nearestShoulderDist = Mathf.Min(dLeft, dRight);

            Transform upper = pickLeft ? lShoulder : rShoulder;
            Transform lower = pickLeft ? lLower : rLower;
            Transform hand = pickLeft ? lHand : rHand;

            bool withinReach = upper != null && lower != null && hand != null &&
                               nearestShoulderDist <= ReachTriggerRadiusMeters &&
                               _catchCooldownRemaining <= 0f;

            if (withinReach)
            {
                if (!_isReaching || _useLeftArm != pickLeft)
                {
                    _useLeftArm = pickLeft;
                    _reachDwellInRange = 0f;
                }
                _isReaching = true;
            }
            else if (_catchReactionRemaining <= 0f)
            {
                _isReaching = false;
                _reachDwellInRange = 0f;
            }

            bool holdCatchLift = _isReaching || _catchReactionRemaining > (CatchReactionDurationSeconds - 0.24f);
            float goalW = holdCatchLift ? 1f : 0f;
            float rate = holdCatchLift ? 12.5f : 7.5f;
            _reachWeight = Mathf.Lerp(_reachWeight, goalW, 1f - Mathf.Exp(-rate * safeDt));
            if (_reachWeight < 0.004f && !_isReaching) _reachWeight = 0f;

            if (_reachWeight > 0.004f && upper != null && lower != null && hand != null)
            {
                Vector3 shoulderPos = upper.position;
                float l1 = Vector3.Distance(shoulderPos, lower.position);
                float l2 = Vector3.Distance(lower.position, hand.position);
                float maxArmLen = Mathf.Max(0.18f, (l1 + l2) * 0.965f);
                float minArmLen = Mathf.Max(0.10f, Mathf.Abs(l1 - l2) + 0.04f);

                Vector3 toToy = _currentWorldPos - shoulderPos;
                float rawDist = toToy.magnitude;
                Vector3 clampedTarget = rawDist > 1e-4f
                    ? shoulderPos + (toToy / rawDist) * Mathf.Clamp(rawDist, minArmLen, maxArmLen)
                    : hand.position;

                float minWristY = isSeatedMode ? 0.728f : 0f;
                if (minWristY > 0.1f && clampedTarget.y < minWristY)
                {
                    clampedTarget.y = minWristY;
                }

                Vector3 rootRight = rootTf != null ? rootTf.right : Vector3.right;
                Vector3 rootUp = rootTf != null ? rootTf.up : Vector3.up;
                Vector3 rootForward = rootTf != null ? rootTf.forward : Vector3.forward;
                Vector3 outward = _useLeftArm ? -rootRight : rootRight;
                Vector3 elbowPole = 0.5f * (shoulderPos + clampedTarget) + outward * 0.28f - rootUp * 0.22f - rootForward * 0.12f;

                Quaternion desiredHandRot = ComputePlayfulCatchHandRot(rootTf, hand, poseCompositor, animator, vrmInstance, _useLeftArm);

                // Solve only the active reaching arm directly so the opposite resting arm's seated IK pin weight stays intact.
                MiyukiIkController.SolveTwoBoneArmIkWorld(
                    upper, lower, hand, clampedTarget, elbowPole, desiredHandRot, _reachWeight);

                MiyukiTactilePlayController.DistributeForearmTwist(lower, hand, poseCompositor, _reachWeight);

                _lastSolvedCatchHandWorld = hand.position;

                if (poseCompositor != null)
                {
                    MiyukiTactilePlayController.RelaxFingersForOpenPalm(poseCompositor, animator, vrmInstance, _useLeftArm, _reachWeight * 0.85f);
                }

                if (_isReaching && _catchCooldownRemaining <= 0f && _reachWeight >= 0.70f)
                {
                    float handToToy = Vector3.Distance(hand.position, _currentWorldPos);
                    if (handToToy <= CatchDistanceMeters)
                    {
                        _reachDwellInRange += safeDt;
                        if (_reachDwellInRange >= 0.08f)
                        {
                            EmitToyCatch(rootTf);
                        }
                    }
                    else
                    {
                        _reachDwellInRange = 0f;
                    }
                }
            }

            UpdateFacialOverlay();
        }

        private void EmitToyCatch(Transform rootTf)
        {
            _totalCatchCount++;
            _catchCooldownRemaining = CatchCooldownSeconds;
            _catchReactionRemaining = CatchReactionDurationSeconds;
            _reachDwellInRange = 0f;
            _isReaching = false;

            Vector3 catchPos = _currentWorldPos;
            TriggerSparkleBurst(catchPos);

            // Playful gentle flutter hop away after catching so she can track it again
            Vector3 up = rootTf != null ? rootTf.up : Vector3.up;
            Vector3 right = rootTf != null ? rootTf.right : Vector3.right;
            float hopSign = (_totalCatchCount % 2 == 0) ? 1f : -1f;
            _currentWorldPos += up * 0.055f + right * (0.045f * hopSign);

            OnToyCaught?.Invoke(_activeToy, catchPos, _totalCatchCount);
        }

        private void UpdateFacialOverlay()
        {
            if (_activeToy == CursorToyKind.None)
            {
                _currentFacialOverlay = default;
                return;
            }

            if (_catchReactionRemaining > 0f)
            {
                float u = Mathf.Clamp01(_catchReactionRemaining / CatchReactionDurationSeconds);
                _currentFacialOverlay = new TactileFacialOverlay(
                    cheekBlush: 0.52f * u,
                    curiousPout: 0f,
                    softCatSmile: 0.78f * u,
                    surprisedBoost: 0f,
                    happyBoost: 0.84f * u);
            }
            else if (_reachWeight > 0.15f)
            {
                _currentFacialOverlay = new TactileFacialOverlay(
                    cheekBlush: 0.24f * _reachWeight,
                    curiousPout: 0f,
                    softCatSmile: 0.48f * _reachWeight,
                    surprisedBoost: 0f,
                    happyBoost: 0.28f * _reachWeight);
            }
            else
            {
                _currentFacialOverlay = new TactileFacialOverlay(
                    cheekBlush: 0.14f,
                    curiousPout: 0f,
                    softCatSmile: 0.30f);
            }
        }

        private static Vector3 ComputeOrganicHoverOffset(CursorToyKind kind, float t)
        {
            return kind switch
            {
                CursorToyKind.GlowingFirefly => new Vector3(
                    Mathf.Sin(t * 2.7f) * 0.022f,
                    Mathf.Sin(t * 3.9f) * 0.018f,
                    Mathf.Cos(t * 2.1f) * 0.012f),
                CursorToyKind.PaperPlane => new Vector3(
                    Mathf.Sin(t * 1.9f) * 0.014f,
                    Mathf.Sin(t * 2.6f) * 0.012f,
                    0f),
                CursorToyKind.FloatingPen => new Vector3(
                    0f,
                    Mathf.Sin(t * 2.8f) * 0.016f,
                    0f),
                _ => Vector3.zero
            };
        }

        private void UpdateToyVisualTransform(float dt, Transform rootTf)
        {
            if (_visualRoot == null) return;
            _visualRoot.transform.position = _currentWorldPos;

            switch (_activeToy)
            {
                case CursorToyKind.GlowingFirefly:
                    if (_fireflyWingLeft != null && _fireflyWingRight != null)
                    {
                        float flap = Mathf.Sin(_toyElapsed * 44f) * 34f;
                        _fireflyWingLeft.localRotation = Quaternion.Euler(14f, -20f, 18f + flap);
                        _fireflyWingRight.localRotation = Quaternion.Euler(14f, 20f, -18f - flap);
                    }
                    if (_fireflyHaloBillboard != null)
                    {
                        if (_lastCamera != null)
                        {
                            _fireflyHaloBillboard.rotation = Quaternion.LookRotation(_fireflyHaloBillboard.position - _lastCamera.transform.position, _lastCamera.transform.up);
                        }
                        else if (rootTf != null)
                        {
                            _fireflyHaloBillboard.rotation = Quaternion.LookRotation(-rootTf.forward, rootTf.up);
                        }
                        float haloPulse = 0.088f + 0.014f * Mathf.Sin(_toyElapsed * 7.5f);
                        _fireflyHaloBillboard.localScale = new Vector3(haloPulse, haloPulse, 1f);
                    }
                    if (_fireflyLight != null)
                    {
                        _fireflyLight.intensity = 0.42f + 0.14f * Mathf.Sin(_toyElapsed * 7.5f);
                    }
                    StepTrailNodes(dt);
                    break;

                case CursorToyKind.PaperPlane:
                    if (_paperPlaneGroup != null)
                    {
                        Vector3 dir = _velocityWorld.sqrMagnitude > 0.0025f
                            ? _velocityWorld.normalized
                            : (rootTf != null ? -rootTf.right : Vector3.left);
                        Vector3 upRef = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.96f ? Vector3.forward : Vector3.up;
                        Quaternion look = Quaternion.LookRotation(dir, upRef);
                        float bankDeg = Mathf.Clamp(-_velocityWorld.x * 26f, -38f, 38f);
                        _paperPlaneGroup.transform.rotation = Quaternion.Slerp(
                            _paperPlaneGroup.transform.rotation,
                            look * Quaternion.Euler(0f, 0f, bankDeg),
                            1f - Mathf.Exp(-10f * dt));
                    }
                    StepTrailNodes(dt);
                    break;

                case CursorToyKind.FloatingPen:
                    if (_floatingPenGroup != null)
                    {
                        float tiltZ = Mathf.Clamp(-_velocityWorld.x * 18f, -24f, 24f);
                        float tiltX = Mathf.Clamp(_velocityWorld.y * 14f, -18f, 18f);
                        _floatingPenGroup.transform.localRotation = Quaternion.Euler(28f + tiltX, _toyElapsed * 55f, -18f + tiltZ);
                    }
                    StepTrailNodes(dt);
                    break;
            }
        }

        private void StepTrailNodes(float dt)
        {
            if (_trailContainer == null) return;
            _trailRecordTimer += dt;
            if (_trailRecordTimer >= 0.032f)
            {
                _trailRecordTimer = 0f;
                for (int i = TrailPoolCount - 1; i > 0; i--)
                {
                    _trailPositions[i] = _trailPositions[i - 1];
                }
                _trailPositions[0] = _currentWorldPos;
            }

            for (int i = 0; i < TrailPoolCount; i++)
            {
                Transform tn = _trailNodes[i];
                if (tn == null) continue;
                tn.position = Vector3.Lerp(tn.position, _trailPositions[i], 1f - Mathf.Exp(-18f * dt));
                float pulse = 0.78f + 0.22f * Mathf.Sin(_toyElapsed * 8f - i * 0.9f);
                float s = Mathf.Lerp(0.014f, 0.005f, i / (float)(TrailPoolCount - 1)) * pulse;
                tn.localScale = new Vector3(s, s, s);
            }
        }

        private void ResetTrailTo(Vector3 pos)
        {
            for (int i = 0; i < TrailPoolCount; i++)
            {
                _trailPositions[i] = pos;
                if (_trailNodes[i] != null)
                {
                    _trailNodes[i].position = pos;
                }
            }
        }

        private void TriggerSparkleBurst(Vector3 originWorld)
        {
            _sparkleOriginWorld = originWorld;
            _sparkleBurstElapsed = 0f;
            if (_sparkleContainer != null)
            {
                _sparkleContainer.SetActive(true);
                _sparkleContainer.transform.position = originWorld;
            }
        }

        private void StepSparkleBurst(float dt)
        {
            if (_sparkleBurstElapsed < 0f) return;
            _sparkleBurstElapsed += dt;
            const float dur = 0.48f;
            if (_sparkleBurstElapsed >= dur)
            {
                _sparkleBurstElapsed = -1f;
                if (_sparkleContainer != null) _sparkleContainer.SetActive(false);
                return;
            }

            float u = Mathf.Clamp01(_sparkleBurstElapsed / dur);
            float easeOut = 1f - (1f - u) * (1f - u);
            float scale = Mathf.Sin(u * Mathf.PI) * 0.022f;
            for (int i = 0; i < SparkleBurstCount; i++)
            {
                Transform sn = _sparkleNodes[i];
                if (sn == null) continue;
                sn.position = _sparkleOriginWorld + _sparkleDirs[i] * (0.14f * easeOut);
                sn.localScale = new Vector3(scale, scale, scale);
            }
        }

        private void SyncActiveVisualGroup()
        {
            if (_visualRoot == null) return;
            bool any = _activeToy != CursorToyKind.None && !_isPausedForActivity;
            if (_visualRoot.activeSelf != any) _visualRoot.SetActive(any);
            if (_fireflyGroup != null && _fireflyGroup.activeSelf != (_activeToy == CursorToyKind.GlowingFirefly))
                _fireflyGroup.SetActive(_activeToy == CursorToyKind.GlowingFirefly);
            if (_paperPlaneGroup != null && _paperPlaneGroup.activeSelf != (_activeToy == CursorToyKind.PaperPlane))
                _paperPlaneGroup.SetActive(_activeToy == CursorToyKind.PaperPlane);
            if (_floatingPenGroup != null && _floatingPenGroup.activeSelf != (_activeToy == CursorToyKind.FloatingPen))
                _floatingPenGroup.SetActive(_activeToy == CursorToyKind.FloatingPen);
            if (_trailContainer != null && _trailContainer.activeSelf != any) _trailContainer.SetActive(any);

            if (any && _syncedTrailColorToy != _activeToy)
            {
                _syncedTrailColorToy = _activeToy;
                (Color baseCol, Color emissCol) = _activeToy switch
                {
                    CursorToyKind.PaperPlane => (new Color(0.68f, 0.94f, 1.0f, 1f), new Color(0.55f, 1.45f, 2.0f, 1f)),
                    CursorToyKind.FloatingPen => (new Color(0.75f, 0.86f, 1.0f, 1f), new Color(0.70f, 1.15f, 2.1f, 1f)),
                    _ => (new Color(1.0f, 0.92f, 0.55f, 1f), new Color(1.8f, 1.45f, 0.45f, 1f))
                };
                for (int i = 0; i < TrailPoolCount; i++)
                {
                    Material m = _trailMaterials[i];
                    if (m == null) continue;
                    if (m.HasProperty(ShaderIdBaseColor)) m.SetColor(ShaderIdBaseColor, baseCol);
                    if (m.HasProperty(ShaderIdColor)) m.SetColor(ShaderIdColor, baseCol);
                    if (m.HasProperty(ShaderIdEmissionColor)) m.SetColor(ShaderIdEmissionColor, emissCol);
                }
            }
        }

        private void EnsureVisualHierarchy(Transform rootTf)
        {
            if (_visualRoot != null) return;

            _visualRoot = new GameObject("MiyukiCursorToyVisualRoot");
            _ownedObjects.Add(_visualRoot);

            BuildFireflyVisual(_visualRoot.transform);
            BuildPaperPlaneVisual(_visualRoot.transform);
            BuildFloatingPenVisual(_visualRoot.transform);
            BuildTrailAndSparklePools();
        }

        private void BuildFireflyVisual(Transform parent)
        {
            _fireflyGroup = new GameObject("Toy_GlowingFirefly");
            _fireflyGroup.transform.SetParent(parent, false);

            GameObject core = CreateProceduralPrimitive(PrimitiveType.Sphere, "FireflyCore", _fireflyGroup.transform, Vector3.zero, new Vector3(0.024f, 0.022f, 0.028f));
            ApplyEmissiveMaterial(core, new Color(1.0f, 0.97f, 0.78f, 1f), new Color(3.4f, 2.75f, 1.05f, 1f));

            GameObject halo = CreateProceduralPrimitive(PrimitiveType.Quad, "FireflyHalo", _fireflyGroup.transform, Vector3.zero, new Vector3(0.105f, 0.105f, 1f));
            ApplySoftRadialGlowMaterial(halo, new Color(1.0f, 0.88f, 0.38f, 0.68f));
            _fireflyHaloBillboard = halo.transform;

            GameObject wingL = CreateProceduralPrimitive(PrimitiveType.Quad, "FireflyWingL", _fireflyGroup.transform, new Vector3(-0.017f, 0.010f, 0f), new Vector3(0.032f, 0.016f, 1f));
            ApplySoftRadialGlowMaterial(wingL, new Color(0.84f, 0.97f, 1.0f, 0.62f));
            _fireflyWingLeft = wingL.transform;

            GameObject wingR = CreateProceduralPrimitive(PrimitiveType.Quad, "FireflyWingR", _fireflyGroup.transform, new Vector3(0.017f, 0.010f, 0f), new Vector3(0.032f, 0.016f, 1f));
            ApplySoftRadialGlowMaterial(wingR, new Color(0.84f, 0.97f, 1.0f, 0.62f));
            _fireflyWingRight = wingR.transform;

            // Delicate orbiting fairy-dust motes (crisp emissive spheres, zero alpha-bleed risk)
            CreateProceduralPrimitive(PrimitiveType.Sphere, "FireflyMoteA", _fireflyGroup.transform, new Vector3(0.028f, 0.018f, -0.012f), Vector3.one * 0.0065f);
            ApplyEmissiveMaterial(_fireflyGroup.transform.Find("FireflyMoteA").gameObject, new Color(1f, 0.95f, 0.68f, 1f), new Color(2.6f, 2.1f, 0.8f, 1f));
            CreateProceduralPrimitive(PrimitiveType.Sphere, "FireflyMoteB", _fireflyGroup.transform, new Vector3(-0.026f, -0.014f, 0.014f), Vector3.one * 0.0055f);
            ApplyEmissiveMaterial(_fireflyGroup.transform.Find("FireflyMoteB").gameObject, new Color(0.75f, 0.96f, 1f, 1f), new Color(1.6f, 2.3f, 2.6f, 1f));

            var lightGo = new GameObject("FireflyGlowLight");
            lightGo.transform.SetParent(_fireflyGroup.transform, false);
            _fireflyLight = lightGo.AddComponent<Light>();
            _fireflyLight.type = LightType.Point;
            _fireflyLight.color = new Color(1.0f, 0.90f, 0.56f, 1f);
            _fireflyLight.range = 0.55f;
            _fireflyLight.intensity = 0.46f;
            _fireflyLight.shadows = LightShadows.None;
        }

        private void BuildPaperPlaneVisual(Transform parent)
        {
            _paperPlaneGroup = new GameObject("Toy_PaperPlane");
            _paperPlaneGroup.transform.SetParent(parent, false);

            var mf = _paperPlaneGroup.AddComponent<MeshFilter>();
            _paperPlaneGroup.AddComponent<MeshRenderer>();
            _paperPlaneMesh = BuildOrigamiPaperPlaneMesh();
            mf.sharedMesh = _paperPlaneMesh;
            _ownedObjects.Add(_paperPlaneMesh);
            ApplyEmissiveMaterial(_paperPlaneGroup, new Color(0.95f, 0.98f, 1.0f, 1f), new Color(0.32f, 0.58f, 0.82f, 1f));

            GameObject stripe = CreateProceduralPrimitive(PrimitiveType.Cube, "PlaneAccentStripe", _paperPlaneGroup.transform, new Vector3(0f, 0.003f, -0.006f), new Vector3(0.007f, 0.004f, 0.115f));
            ApplyEmissiveMaterial(stripe, new Color(0.35f, 0.86f, 1.0f, 1f), new Color(0.45f, 1.35f, 1.80f, 1f));
        }

        private void BuildFloatingPenVisual(Transform parent)
        {
            _floatingPenGroup = new GameObject("Toy_FloatingPen");
            _floatingPenGroup.transform.SetParent(parent, false);

            GameObject barrel = CreateProceduralPrimitive(PrimitiveType.Cylinder, "PenBarrel", _floatingPenGroup.transform, Vector3.zero, new Vector3(0.017f, 0.078f, 0.017f));
            ApplyEmissiveMaterial(barrel, new Color(0.16f, 0.24f, 0.44f, 1f), new Color(0.14f, 0.26f, 0.55f, 1f));

            GameObject ring = CreateProceduralPrimitive(PrimitiveType.Cylinder, "PenGoldBand", _floatingPenGroup.transform, new Vector3(0f, -0.050f, 0f), new Vector3(0.019f, 0.008f, 0.019f));
            ApplyEmissiveMaterial(ring, new Color(0.96f, 0.80f, 0.36f, 1f), new Color(0.85f, 0.64f, 0.20f, 1f));

            GameObject nib = CreateProceduralPrimitive(PrimitiveType.Capsule, "PenNibGlow", _floatingPenGroup.transform, new Vector3(0f, -0.082f, 0f), new Vector3(0.012f, 0.020f, 0.012f));
            ApplyEmissiveMaterial(nib, new Color(0.55f, 0.95f, 1.0f, 1f), new Color(0.95f, 1.95f, 2.35f, 1f));

            GameObject clip = CreateProceduralPrimitive(PrimitiveType.Cube, "PenClip", _floatingPenGroup.transform, new Vector3(0.011f, 0.028f, 0f), new Vector3(0.0045f, 0.054f, 0.0055f));
            ApplyEmissiveMaterial(clip, new Color(0.96f, 0.82f, 0.40f, 1f), new Color(0.55f, 0.42f, 0.14f, 1f));
        }

        private void BuildTrailAndSparklePools()
        {
            _trailContainer = new GameObject("ToyTrailPool");
            _ownedObjects.Add(_trailContainer);

            for (int i = 0; i < TrailPoolCount; i++)
            {
                GameObject mote = CreateProceduralPrimitive(PrimitiveType.Sphere, $"TrailMote_{i}", _trailContainer.transform, Vector3.zero, Vector3.one * 0.010f);
                _trailMaterials[i] = ApplyEmissiveMaterial(mote, new Color(1.0f, 0.92f, 0.55f, 1f), new Color(1.8f, 1.45f, 0.45f, 1f));
                _trailNodes[i] = mote.transform;
            }

            _sparkleContainer = new GameObject("ToyCatchSparkles");
            _ownedObjects.Add(_sparkleContainer);

            for (int i = 0; i < SparkleBurstCount; i++)
            {
                float angle = (i / (float)SparkleBurstCount) * Mathf.PI * 2f;
                float elev = (i % 2 == 0) ? 0.35f : -0.20f;
                _sparkleDirs[i] = new Vector3(Mathf.Cos(angle), elev, Mathf.Sin(angle)).normalized;
                GameObject sp = CreateProceduralPrimitive(PrimitiveType.Sphere, $"Sparkle_{i}", _sparkleContainer.transform, Vector3.zero, Vector3.one * 0.014f);
                Color col = (i % 2 == 0) ? new Color(1.0f, 0.92f, 0.48f, 1f) : new Color(0.52f, 0.94f, 1.0f, 1f);
                ApplyEmissiveMaterial(sp, col, col * 2.2f);
                _sparkleNodes[i] = sp.transform;
            }
            _sparkleContainer.SetActive(false);
        }

        private static GameObject CreateProceduralPrimitive(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                else UnityEngine.Object.DestroyImmediate(col);
            }
            return go;
        }

        private Material ApplyEmissiveMaterial(GameObject go, Color baseColor, Color emissionColor)
        {
            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) return null;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Sprites/Default");
            if (sh == null) return null;
            var mat = new Material(sh);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionColor);
            }
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.72f);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _ownedObjects.Add(mat);
            return mat;
        }

        /// <summary>
        /// Builds a crisp flat-shaded double-sided origami paper plane mesh with unshared per-face
        /// vertices so every top/bottom wing and keel facet has exact unit-length outward normals.
        /// </summary>
        public static Mesh BuildOrigamiPaperPlaneMesh()
        {
            var mesh = new Mesh { name = "ProceduralOrigamiPaperPlane" };
            Vector3 nose = new Vector3(0f, 0f, 0.085f);
            Vector3 tailCenter = new Vector3(0f, 0f, -0.065f);
            Vector3 keelBottom = new Vector3(0f, -0.027f, -0.055f);
            Vector3 wingLeft = new Vector3(-0.072f, 0.010f, -0.065f);
            Vector3 wingRight = new Vector3(0.072f, 0.010f, -0.065f);
            Vector3 foldLeft = new Vector3(-0.014f, -0.002f, -0.060f);
            Vector3 foldRight = new Vector3(0.014f, -0.002f, -0.060f);

            var verts = new List<Vector3>(30);
            var uvs = new List<Vector2>(30);
            var tris = new List<int>(30);

            void AddDoubleSidedTri(Vector3 a, Vector3 b, Vector3 c)
            {
                int i0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                uvs.Add(new Vector2(0.5f, 1f)); uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f));
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);

                int i1 = verts.Count;
                verts.Add(a); verts.Add(c); verts.Add(b);
                uvs.Add(new Vector2(0.5f, 1f)); uvs.Add(new Vector2(1f, 0f)); uvs.Add(new Vector2(0f, 0f));
                tris.Add(i1); tris.Add(i1 + 1); tris.Add(i1 + 2);
            }

            AddDoubleSidedTri(nose, wingLeft, foldLeft);
            AddDoubleSidedTri(nose, foldRight, wingRight);
            AddDoubleSidedTri(nose, foldLeft, keelBottom);
            AddDoubleSidedTri(nose, keelBottom, foldRight);
            AddDoubleSidedTri(nose, tailCenter, keelBottom);

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private Texture2D EnsureSoftGlowTexture()
        {
            if (_softGlowTexture != null) return _softGlowTexture;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                name = "MiyukiCursorToySoftRadialGlow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[size * size];
            float invHalf = 2f / (size - 1);
            for (int y = 0; y < size; y++)
            {
                float ny = y * invHalf - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = x * invHalf - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float falloff = Mathf.Clamp01((0.94f - r) / 0.94f);
                    float a = falloff * falloff * falloff;
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, false);
            _softGlowTexture = tex;
            _ownedObjects.Add(tex);
            return tex;
        }

        private void ApplySoftRadialGlowMaterial(GameObject go, Color tint)
        {
            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) return;
            // Sprites/Default guarantees clean alpha-premultiplied soft transparency in URP without opaque-keyword fallback
            Shader sh = Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) return;
            var mat = new Material(sh);
            Texture2D glowTex = EnsureSoftGlowTexture();
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", glowTex);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", glowTex);
            mat.mainTexture = glowTex;
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _ownedObjects.Add(mat);
        }

        private static Quaternion ComputePlayfulCatchHandRot(
            Transform rootTf,
            Transform handBone,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft)
        {
            Quaternion rootRot = rootTf != null ? rootTf.rotation : Quaternion.identity;
            float sideSign = isLeft ? -1f : 1f;
            Vector3 desiredFingers = new Vector3(sideSign * 0.10f, 0.94f, 0.28f);
            Vector3 desiredPalm = new Vector3(-sideSign * 0.24f, 0.02f, 0.97f);
            MiyukiTactilePlayController.ResolveRestHandBasisCharSpace(
                isLeft, handBone, poseCompositor, animator, vrmInstance,
                out Vector3 restFingers, out Vector3 restPalm);
            Quaternion charDelta = MiyukiTactilePlayController.BuildHandCharSpaceRotation(
                isLeft, desiredFingers, desiredPalm, restFingers, restPalm);
            if (poseCompositor != null && poseCompositor.TryGetRestPose(handBone, out MiyukiBoneRestPose rest))
            {
                return Quaternion.Normalize(rootRot * charDelta * rest.initWorldRotation);
            }
            return Quaternion.Normalize(rootRot * charDelta);
        }

        private static Transform ResolveBone(
            HumanBodyBones boneId,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance)
        {
            if (poseCompositor != null)
            {
                Transform b = poseCompositor.GetHumanoidBoneTransform(boneId, animator, vrmInstance);
                if (b != null) return b;
            }
            if (animator != null && animator.isHuman)
            {
                Transform b = animator.GetBoneTransform(boneId);
                if (b != null) return b;
            }
            if (vrmInstance != null && vrmInstance.TryGetBoneTransform(boneId, out Transform vb))
            {
                return vb;
            }
            return null;
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        public void Dispose()
        {
            _activeToy = CursorToyKind.None;
            _syncedTrailColorToy = CursorToyKind.None;
            for (int i = _ownedObjects.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object obj = _ownedObjects[i];
                if (obj == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
                else UnityEngine.Object.DestroyImmediate(obj);
            }
            _ownedObjects.Clear();
            _visualRoot = null;
            _fireflyGroup = null;
            _fireflyWingLeft = null;
            _fireflyWingRight = null;
            _fireflyHaloBillboard = null;
            _fireflyLight = null;
            _softGlowTexture = null;
            _lastCamera = null;
            _paperPlaneGroup = null;
            _paperPlaneMesh = null;
            _floatingPenGroup = null;
            _trailContainer = null;
            _sparkleContainer = null;
            Array.Clear(_trailMaterials, 0, _trailMaterials.Length);
        }
    }
}
