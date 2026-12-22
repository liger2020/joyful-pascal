using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Interactive anatomical touch zones on Shiba Miyuki.
    /// </summary>
    public enum TouchZoneKind
    {
        None = 0,
        Headpat = 1,
        CheekLeft = 2,
        CheekRight = 3,
        NoseBoop = 4,
        HandLeft = 5,
        HandRight = 6,
        HairRibbon = 7,
        BodyTap = 8
    }

    /// <summary>
    /// Additive transient facial weights produced by tactile play and cursor-toy reactions.
    /// Blended non-destructively over base micro-expressions and emotions.
    /// </summary>
    public readonly struct TactileFacialOverlay
    {
        public readonly float CheekBlush;
        public readonly float CuriousPout;
        public readonly float SoftCatSmile;
        public readonly float SurprisedBoost;
        public readonly float HappyBoost;

        public TactileFacialOverlay(
            float cheekBlush,
            float curiousPout,
            float softCatSmile,
            float surprisedBoost = 0f,
            float happyBoost = 0f)
        {
            CheekBlush = Mathf.Clamp01(cheekBlush);
            CuriousPout = Mathf.Clamp01(curiousPout);
            SoftCatSmile = Mathf.Clamp01(softCatSmile);
            SurprisedBoost = Mathf.Clamp01(surprisedBoost);
            HappyBoost = Mathf.Clamp01(happyBoost);
        }

        public bool HasAny =>
            CheekBlush > 0.002f ||
            CuriousPout > 0.002f ||
            SoftCatSmile > 0.002f ||
            SurprisedBoost > 0.002f ||
            HappyBoost > 0.002f;

        public static TactileFacialOverlay Combine(in TactileFacialOverlay a, in TactileFacialOverlay b)
        {
            return new TactileFacialOverlay(
                Mathf.Max(a.CheekBlush, b.CheekBlush),
                Mathf.Max(a.CuriousPout, b.CuriousPout),
                Mathf.Max(a.SoftCatSmile, b.SoftCatSmile),
                Mathf.Max(a.SurprisedBoost, b.SurprisedBoost),
                Mathf.Max(a.HappyBoost, b.HappyBoost));
        }
    }

    /// <summary>
    /// Multi-zone tactile play controller for Shiba Miyuki:
    /// classifies pointer hits and bone-proximity rays into Headpat, CheekLeft/CheekRight,
    /// NoseBoop, HandLeft/HandRight, HairRibbon, and BodyTap without regressing existing
    /// Headpat/BodyTap or Option 1 Visible-Hands ASMR behavior.
    /// Drives cheek blush + shy lean-away, nose-boop surprised-to-laugh recoil, 2-bone IK
    /// hand high-five / hold-hand reach via <see cref="MiyukiIkController"/>, and SpringBone
    /// hair/ribbon brushing while preserving CG_TurnSafe rest-pose clearance.
    /// </summary>
    public sealed class MiyukiTactilePlayController
    {
        public const float HandProximityRadiusMeters = 0.125f;
        public const float HairProximityRadiusMeters = 0.085f;
        public const float HoldHandProximityRadiusMeters = 0.13f;
        public const float HoldHandDwellSeconds = 0.65f;
        public const float CheekReactionDurationSeconds = 1.40f;
        public const float NoseBoopDurationSeconds = 1.55f;
        public const float HairBrushReleaseSeconds = 0.45f;
        public const float HandTapReachDurationSeconds = 1.15f;

        private readonly List<Transform> _cachedHairSpringRoots = new List<Transform>(24);
        private Vrm10Instance _cachedHairVrmOwner;

        private TouchZoneKind _activeZone = TouchZoneKind.None;
        private TouchZoneKind _lastTriggeredZone = TouchZoneKind.None;
        private float _zoneElapsed;
        private float _zoneDuration;
        private float _activeIntensity01;

        private bool _handReachActive;
        private bool _handReachExplicitHold;
        private bool _isHoldingHand;
        private bool _useLeftHandReach;
        private float _handReachWeight;
        private float _handReachAutoReleaseRemaining;
        private float _handHoldProximityElapsed;
        private Vector3 _handReachGoalWorld;
        private Vector3 _handReachCurrentWorld;
        private Vector3 _lastSolvedReachHandWorld;
        private float _lastHandReachErrorMeters;

        private bool _hairBrushActive;
        private float _hairBrushElapsed;
        private float _hairBrushSideSign; // -1 = left, +1 = right
        private Vector3 _hairBrushWorldPos;
        private Vector2 _hairBrushDragDelta;
        private float _hairBrushWeight;

        private Vector3 _activeHeadAdditiveEulerDeg;
        private TactileFacialOverlay _currentFacialOverlay;

        public event Action<TouchZoneKind, Vector3> OnTouchZoneTriggered;

        public TouchZoneKind ActiveTouchZone => _activeZone;
        public TouchZoneKind LastTriggeredZone => _lastTriggeredZone;
        public float ActiveReactionIntensity01 => _activeIntensity01;
        public bool IsHandReachActive => _handReachActive || _handReachWeight > 0.01f;
        public bool IsHoldingHand => _isHoldingHand;
        public bool IsUsingLeftHandReach => _useLeftHandReach;
        public float CurrentHandReachWeight => _handReachWeight;
        public Vector3 CurrentHandReachTargetWorld => _handReachGoalWorld;
        public Vector3 LastSolvedReachHandWorld => _lastSolvedReachHandWorld;
        public float LastHandReachErrorMeters => _lastHandReachErrorMeters;
        public bool IsHairBrushingActive => _hairBrushActive || _hairBrushWeight > 0.01f;
        public Vector3 ActiveHeadAdditiveEulerDeg => _activeHeadAdditiveEulerDeg;
        public TactileFacialOverlay CurrentFacialOverlay => _currentFacialOverlay;

        public float ActiveCheekBlushWeight => _currentFacialOverlay.CheekBlush;
        public float ActiveCuriousPoutWeight => _currentFacialOverlay.CuriousPout;
        public float ActiveSoftCatSmileWeight => _currentFacialOverlay.SoftCatSmile;
        public float ActiveSurprisedBoost => _currentFacialOverlay.SurprisedBoost;
        public float ActiveHappyBoost => _currentFacialOverlay.HappyBoost;

        public void InvalidateCaches()
        {
            _cachedHairVrmOwner = null;
            _cachedHairSpringRoots.Clear();
        }

        public void NotifyBlockedByActivity(MiyukiAvatarPoseCompositor poseCompositor = null, Transform rootTf = null)
        {
            _handReachActive = false;
            _handReachExplicitHold = false;
            _isHoldingHand = false;
            _handReachWeight = 0f;
            _handReachAutoReleaseRemaining = 0f;
            _handHoldProximityElapsed = 0f;
            _hairBrushActive = false;
            _hairBrushWeight = 0f;
            _activeZone = TouchZoneKind.None;
            _activeIntensity01 = 0f;
            _activeHeadAdditiveEulerDeg = Vector3.zero;
            _currentFacialOverlay = default;
            if (poseCompositor != null && rootTf != null)
            {
                poseCompositor.SetTouchSpringWorldPoint(rootTf, Vector3.zero, false);
            }
        }

        /// <summary>
        /// Classifies a hit world point and optional collider name into one of Miyuki's tactile zones.
        /// Explicitly preserves center hits on HeadHitCollider as Headpat and center hits on
        /// BodyHitCollider as BodyTap for 100% backward compatibility.
        /// </summary>
        public TouchZoneKind ClassifyTouchZone(
            Transform rootTf,
            Vector3 worldPoint,
            string hitColliderName,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance)
        {
            if (!IsFinite(worldPoint))
            {
                return TouchZoneKind.None;
            }

            if (!string.IsNullOrWhiteSpace(hitColliderName))
            {
                if (hitColliderName.IndexOf("CheekLeft", StringComparison.OrdinalIgnoreCase) >= 0) return TouchZoneKind.CheekLeft;
                if (hitColliderName.IndexOf("CheekRight", StringComparison.OrdinalIgnoreCase) >= 0) return TouchZoneKind.CheekRight;
                if (hitColliderName.IndexOf("Nose", StringComparison.OrdinalIgnoreCase) >= 0) return TouchZoneKind.NoseBoop;
                if (hitColliderName.IndexOf("HandLeft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hitColliderName.IndexOf("LeftHand", StringComparison.OrdinalIgnoreCase) >= 0) return TouchZoneKind.HandLeft;
                if (hitColliderName.IndexOf("HandRight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hitColliderName.IndexOf("RightHand", StringComparison.OrdinalIgnoreCase) >= 0) return TouchZoneKind.HandRight;
                if (hitColliderName.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hitColliderName.IndexOf("Ribbon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    hitColliderName.IndexOf("Cord", StringComparison.OrdinalIgnoreCase) >= 0) return TouchZoneKind.HairRibbon;
            }

            bool isHeadHit = string.Equals(hitColliderName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase);
            bool isBodyHit = string.Equals(hitColliderName, "BodyHitCollider", StringComparison.OrdinalIgnoreCase);

            // 1. Hand bone proximity check (unless explicitly hitting head collider)
            if (!isHeadHit)
            {
                Transform lHand = ResolveBone(HumanBodyBones.LeftHand, poseCompositor, animator, vrmInstance);
                Transform rHand = ResolveBone(HumanBodyBones.RightHand, poseCompositor, animator, vrmInstance);
                float dL = lHand != null ? Vector3.Distance(worldPoint, lHand.position) : float.MaxValue;
                float dR = rHand != null ? Vector3.Distance(worldPoint, rHand.position) : float.MaxValue;
                float minHand = Mathf.Min(dL, dR);
                if (minHand <= HandProximityRadiusMeters)
                {
                    return dL <= dR ? TouchZoneKind.HandLeft : TouchZoneKind.HandRight;
                }
            }

            // 2. Head / Face landmarks (Headpat, NoseBoop, CheekLeft/Right, HairRibbon)
            Transform headBone = poseCompositor?.HeadBone ?? ResolveBone(HumanBodyBones.Head, poseCompositor, animator, vrmInstance);
            Vector3 headOrigin = headBone != null
                ? headBone.position
                : (rootTf != null ? rootTf.TransformPoint(new Vector3(0f, 1.422f, 0.02f)) : new Vector3(0f, 1.422f, 0.02f));
            Quaternion headFrameRot = ComputeHeadAlignedWorldFrame(rootTf, headBone, poseCompositor);
            Vector3 dHead = Quaternion.Inverse(headFrameRot) * (worldPoint - headOrigin);
            float distFromHeadCenter = Vector3.Distance(dHead, new Vector3(0f, 0.08f, 0f));

            if (isHeadHit || distFromHeadCenter <= 0.23f)
            {
                // Crown / upper forehead (includes HeadHitCollider.bounds.center at dy ~ +0.078)
                if (dHead.y >= 0.068f && Mathf.Abs(dHead.x) < 0.095f && dHead.z > -0.035f)
                {
                    return TouchZoneKind.Headpat;
                }

                // Nose center on front of face (below brow line, centered X, covering VRM nose dy=[0.005..0.068))
                if (dHead.z > 0.020f && Mathf.Abs(dHead.x) <= 0.030f && dHead.y >= 0.005f && dHead.y < 0.068f)
                {
                    return TouchZoneKind.NoseBoop;
                }

                // Left & right cheeks on front-lateral face (centered on Miyuki_CheekBlush at |dx|~0.04, dy~+0.002..+0.045)
                if (dHead.z > 0.005f && dHead.y >= -0.022f && dHead.y < 0.068f &&
                    Mathf.Abs(dHead.x) >= 0.030f && Mathf.Abs(dHead.x) < 0.115f)
                {
                    return dHead.x < 0f ? TouchZoneKind.CheekLeft : TouchZoneKind.CheekRight;
                }

                // Side hair locks, ribbons, gold cords, or rear hair
                if (Mathf.Abs(dHead.x) >= 0.095f || dHead.z <= -0.015f)
                {
                    return TouchZoneKind.HairRibbon;
                }

                return TouchZoneKind.Headpat;
            }

            // 3. Hair / Ribbon SpringBone proximity outside HeadHitCollider (long side hair, cords, idol ribbons)
            EnsureHairSpringRootCache(vrmInstance);
            if (_cachedHairSpringRoots.Count > 0)
            {
                Vector3 charLocal = rootTf != null ? rootTf.InverseTransformPoint(worldPoint) : worldPoint;
                bool isBodyFrontCenter = isBodyHit && Mathf.Abs(charLocal.x) < 0.095f && charLocal.z > 0.02f;
                if (!isBodyFrontCenter)
                {
                    float bestHairDist = float.MaxValue;
                    for (int i = 0; i < _cachedHairSpringRoots.Count; i++)
                    {
                        Transform jr = _cachedHairSpringRoots[i];
                        if (jr == null) continue;
                        float d = Vector3.Distance(worldPoint, jr.position);
                        if (d < bestHairDist) bestHairDist = d;
                    }
                    if (bestHairDist <= HairProximityRadiusMeters)
                    {
                        return TouchZoneKind.HairRibbon;
                    }
                }
            }

            return TouchZoneKind.BodyTap;
        }

        /// <summary>
        /// Fallback ray-to-bone proximity probe for interactive zones (hands and hair/ribbon spring roots)
        /// that may lie outside the primary HeadHitCollider / BodyHitCollider physics colliders.
        /// </summary>
        public bool TryResolveBoneProximityTouch(
            Ray ray,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            out TouchZoneKind zone,
            out Vector3 worldPoint)
        {
            zone = TouchZoneKind.None;
            worldPoint = Vector3.zero;
            if (rootTf == null) return false;

            float bestDist = float.MaxValue;
            Transform lHand = ResolveBone(HumanBodyBones.LeftHand, poseCompositor, animator, vrmInstance);
            Transform rHand = ResolveBone(HumanBodyBones.RightHand, poseCompositor, animator, vrmInstance);

            if (lHand != null)
            {
                float d = DistanceRayToPoint(ray, lHand.position, out Vector3 pt);
                if (d <= HandProximityRadiusMeters && d < bestDist)
                {
                    bestDist = d;
                    zone = TouchZoneKind.HandLeft;
                    worldPoint = pt;
                }
            }

            if (rHand != null)
            {
                float d = DistanceRayToPoint(ray, rHand.position, out Vector3 pt);
                if (d <= HandProximityRadiusMeters && d < bestDist)
                {
                    bestDist = d;
                    zone = TouchZoneKind.HandRight;
                    worldPoint = pt;
                }
            }

            if (zone != TouchZoneKind.None)
            {
                return true;
            }

            EnsureHairSpringRootCache(vrmInstance);
            for (int i = 0; i < _cachedHairSpringRoots.Count; i++)
            {
                Transform jr = _cachedHairSpringRoots[i];
                if (jr == null) continue;
                float d = DistanceRayToPoint(ray, jr.position, out Vector3 pt);
                if (d <= HairProximityRadiusMeters && d < bestDist)
                {
                    bestDist = d;
                    zone = TouchZoneKind.HairRibbon;
                    worldPoint = pt;
                }
            }

            return zone != TouchZoneKind.None;
        }

        /// <summary>
        /// Triggers a tactile zone micro-reaction at <paramref name="worldPoint"/>.
        /// </summary>
        public TouchZoneKind TriggerTouchZone(
            TouchZoneKind zone,
            Vector3 worldPoint,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            Vector2 dragDelta = default,
            bool isDragging = false,
            bool isAsmrHeadRest = false,
            bool isDanceBlocked = false)
        {
            if (zone == TouchZoneKind.None || isDanceBlocked)
            {
                return TouchZoneKind.None;
            }

            Vector3 safePoint = IsFinite(worldPoint) ? worldPoint : (rootTf != null ? rootTf.position : Vector3.zero);
            _lastTriggeredZone = zone;

            switch (zone)
            {
                case TouchZoneKind.CheekLeft:
                case TouchZoneKind.CheekRight:
                    _activeZone = zone;
                    _zoneElapsed = 0f;
                    _zoneDuration = CheekReactionDurationSeconds;
                    _activeIntensity01 = 1f;
                    break;

                case TouchZoneKind.NoseBoop:
                    _activeZone = zone;
                    _zoneElapsed = 0f;
                    _zoneDuration = NoseBoopDurationSeconds;
                    _activeIntensity01 = 1f;
                    break;

                case TouchZoneKind.HandLeft:
                case TouchZoneKind.HandRight:
                    if (!isAsmrHeadRest)
                    {
                        _activeZone = zone;
                        _zoneElapsed = 0f;
                        _zoneDuration = HandTapReachDurationSeconds;
                        _activeIntensity01 = 1f;
                        SetHandReachTarget(
                            safePoint,
                            active: true,
                            holdHand: isDragging,
                            preferredHand: zone,
                            rootTf: rootTf,
                            poseCompositor: poseCompositor,
                            animator: animator,
                            vrmInstance: vrmInstance,
                            autoReleaseSec: isDragging ? 0f : HandTapReachDurationSeconds);
                    }
                    break;

                case TouchZoneKind.HairRibbon:
                    _activeZone = zone;
                    _zoneElapsed = 0f;
                    _zoneDuration = HairBrushReleaseSeconds;
                    _hairBrushActive = true;
                    _hairBrushElapsed = 0f;
                    _hairBrushWorldPos = safePoint;
                    _hairBrushDragDelta = SanitizeVector2(dragDelta);
                    if (rootTf != null)
                    {
                        Vector3 local = rootTf.InverseTransformPoint(safePoint);
                        _hairBrushSideSign = local.x < 0f ? -1f : 1f;
                    }
                    else
                    {
                        _hairBrushSideSign = 1f;
                    }
                    if (poseCompositor != null)
                    {
                        Vector3 nudged = ComputeBrushColliderWorldPoint(rootTf, safePoint, _hairBrushDragDelta);
                        poseCompositor.SetTouchSpringWorldPoint(rootTf, nudged, true);
                    }
                    break;

                case TouchZoneKind.Headpat:
                case TouchZoneKind.BodyTap:
                    _activeZone = zone;
                    _zoneElapsed = 0f;
                    _zoneDuration = 0.85f;
                    _activeIntensity01 = 1f;
                    break;
            }

            OnTouchZoneTriggered?.Invoke(zone, safePoint);
            return zone;
        }

        /// <summary>
        /// Sets or releases Miyuki's 2-bone arm IK hand reach target (for high-five or gentle hold-hand).
        /// </summary>
        public void SetHandReachTarget(
            Vector3 worldTarget,
            bool active,
            bool holdHand,
            TouchZoneKind preferredHand,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            float autoReleaseSec = 0f)
        {
            if (!active || !IsFinite(worldTarget))
            {
                _handReachActive = false;
                _handReachExplicitHold = false;
                _isHoldingHand = false;
                _handReachAutoReleaseRemaining = 0f;
                _handHoldProximityElapsed = 0f;
                return;
            }

            bool pickLeft;
            if (preferredHand == TouchZoneKind.HandLeft)
            {
                pickLeft = true;
            }
            else if (preferredHand == TouchZoneKind.HandRight)
            {
                pickLeft = false;
            }
            else
            {
                Transform lShoulder = ResolveBone(HumanBodyBones.LeftUpperArm, poseCompositor, animator, vrmInstance);
                Transform rShoulder = ResolveBone(HumanBodyBones.RightUpperArm, poseCompositor, animator, vrmInstance);
                if (lShoulder != null && rShoulder != null)
                {
                    pickLeft = Vector3.SqrMagnitude(worldTarget - lShoulder.position) <=
                               Vector3.SqrMagnitude(worldTarget - rShoulder.position);
                }
                else if (rootTf != null)
                {
                    pickLeft = rootTf.InverseTransformPoint(worldTarget).x < 0f;
                }
                else
                {
                    pickLeft = false;
                }
            }

            bool switchedArm = !_handReachActive || (_useLeftHandReach != pickLeft);
            _useLeftHandReach = pickLeft;
            _handReachActive = true;
            _handReachExplicitHold = holdHand;
            _handReachAutoReleaseRemaining = Mathf.Max(0f, autoReleaseSec);
            _handReachGoalWorld = worldTarget;

            if (switchedArm)
            {
                Transform handBone = ResolveBone(
                    pickLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand,
                    poseCompositor, animator, vrmInstance);
                _handReachCurrentWorld = handBone != null ? handBone.position : worldTarget;
                _handHoldProximityElapsed = 0f;
                _isHoldingHand = holdHand;
            }
            else if (holdHand)
            {
                _isHoldingHand = true;
            }
            else if (autoReleaseSec > 0f)
            {
                _isHoldingHand = false;
                _handHoldProximityElapsed = 0f;
            }
        }

        /// <summary>
        /// Steps tactile facial overlays, head/neck expressive leans, hair-brush SpringBone impulse,
        /// and 2-bone IK hand high-five / hold-hand reach.
        /// Strictly respects Option 1 Visible-Hands ASMR (never lifts resting hands off the desk pillow
        /// and never adds limb/head sway during live ASMR speech) and Dance/GroupDance suppression.
        /// </summary>
        public void StepPoseAndArmIk(
            float dt,
            Transform rootTf,
            MiyukiIkController ikController,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isSeatedMode,
            bool isAsmrHeadRest,
            bool isSpeaking,
            bool isDanceBlocked)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (isDanceBlocked)
            {
                NotifyBlockedByActivity(poseCompositor, rootTf);
                return;
            }

            if (isAsmrHeadRest)
            {
                // Preserve Option 1 Visible-Hands ASMR: never disturb resting arms/hands on desk pillow.
                _handReachActive = false;
                _handReachExplicitHold = false;
                _isHoldingHand = false;
                _handReachWeight = 0f;
                _handReachAutoReleaseRemaining = 0f;
            }

            // 1. Advance active zone timer
            float blush = 0f;
            float pout = 0f;
            float catSmile = 0f;
            float surprisedBoost = 0f;
            float happyBoost = 0f;
            Vector3 headEuler = Vector3.zero;
            Vector3 neckEuler = Vector3.zero;
            Vector3 chestEuler = Vector3.zero;

            if (_activeZone != TouchZoneKind.None && _zoneDuration > 1e-4f)
            {
                _zoneElapsed += safeDt;
                float u = Mathf.Clamp01(_zoneElapsed / _zoneDuration);
                float env = SmoothEnvelope(u, 0.0f, 0.12f, 0.65f, 1.0f);
                _activeIntensity01 = env;

                switch (_activeZone)
                {
                    case TouchZoneKind.CheekLeft:
                    case TouchZoneKind.CheekRight:
                        {
                            // Lean shyly away from the poked cheek with a smooth onset so front bangs stay seamless
                            float cheekEnv = SmoothEnvelope(u, 0.0f, 0.22f, 0.68f, 1.0f);
                            _activeIntensity01 = cheekEnv;
                            float awaySign = _activeZone == TouchZoneKind.CheekLeft ? 1f : -1f;
                            float leanScale = (isAsmrHeadRest && isSpeaking) ? 0f : (isAsmrHeadRest ? 0.35f : 1f);
                            headEuler = new Vector3(3.0f * cheekEnv * leanScale, 8.6f * awaySign * cheekEnv * leanScale, -4.4f * awaySign * cheekEnv * leanScale);
                            neckEuler = headEuler * 0.40f;
                            chestEuler = new Vector3(0f, 2.2f * awaySign * cheekEnv * leanScale, -1.0f * awaySign * cheekEnv * leanScale);

                            blush = 0.98f * cheekEnv;
                            // Playful pout glare peaks early, softens into a warm shy smile
                            float poutPhase = SmoothEnvelope(u, 0.0f, 0.16f, 0.48f, 0.85f);
                            float smilePhase = SmoothEnvelope(u, 0.25f, 0.52f, 0.80f, 1.0f);
                            pout = 0.64f * poutPhase;
                            catSmile = 0.56f * smilePhase;
                            break;
                        }

                    case TouchZoneKind.NoseBoop:
                        {
                            // Stage 1 (0..0.38): cute surprised recoil; Stage 2 (0.35..1.0): amused laugh
                            float recoilScale = (isAsmrHeadRest && isSpeaking) ? 0f : (isAsmrHeadRest ? 0.30f : 1f);
                            float stage1 = SmoothEnvelope(u, 0.0f, 0.09f, 0.24f, 0.42f);
                            float stage2 = SmoothEnvelope(u, 0.30f, 0.48f, 0.78f, 1.0f);
                            float laughBob = Mathf.Sin(_zoneElapsed * 15f) * 3.4f * stage2 * recoilScale;

                            headEuler = new Vector3((-12.0f * stage1 + laughBob) * recoilScale, 3.5f * stage1 * recoilScale, 4.5f * stage1 * recoilScale);
                            neckEuler = headEuler * 0.32f;

                            surprisedBoost = 0.90f * stage1;
                            happyBoost = 0.86f * stage2;
                            blush = 0.58f * Mathf.Max(stage1 * 0.6f, stage2);
                            catSmile = 0.68f * stage2;
                            break;
                        }
                }

                if (_zoneElapsed >= _zoneDuration)
                {
                    _activeZone = TouchZoneKind.None;
                    _activeIntensity01 = 0f;
                }
            }
            else
            {
                _activeIntensity01 = 0f;
            }

            // 2. Step Hair / Ribbon brushing spring & gentle brush-follow tilt
            if (_hairBrushActive)
            {
                _hairBrushElapsed += safeDt;
                if (_hairBrushElapsed >= HairBrushReleaseSeconds)
                {
                    _hairBrushActive = false;
                    poseCompositor?.SetTouchSpringWorldPoint(rootTf, Vector3.zero, false);
                }
            }
            float brushGoal = _hairBrushActive ? 1f : 0f;
            float brushRate = _hairBrushActive ? 14f : 6f;
            _hairBrushWeight = Mathf.Lerp(_hairBrushWeight, brushGoal, 1f - Mathf.Exp(-brushRate * safeDt));
            if (_hairBrushWeight < 0.003f && !_hairBrushActive) _hairBrushWeight = 0f;

            if (_hairBrushWeight > 0.003f)
            {
                float tiltScale = (isAsmrHeadRest && isSpeaking) ? 0f : (isAsmrHeadRest ? 0.35f : 1f);
                float dragTilt = Mathf.Clamp(_hairBrushDragDelta.x * 5.5f, -6f, 6f);
                headEuler += new Vector3(3.0f * _hairBrushWeight * tiltScale, 5.5f * _hairBrushSideSign * _hairBrushWeight * tiltScale, (7.0f * _hairBrushSideSign + dragTilt) * _hairBrushWeight * tiltScale);
                neckEuler += new Vector3(1.0f * _hairBrushWeight * tiltScale, 2.0f * _hairBrushSideSign * _hairBrushWeight * tiltScale, 2.5f * _hairBrushSideSign * _hairBrushWeight * tiltScale);
                blush = Mathf.Max(blush, 0.38f * _hairBrushWeight);
                catSmile = Mathf.Max(catSmile, 0.52f * _hairBrushWeight);
            }

            // 3. Step 2-Bone Arm IK for Hand High-Five / Hold-Hand
            if (_handReachActive && _handReachAutoReleaseRemaining > 0f)
            {
                _handReachAutoReleaseRemaining -= safeDt;
                if (_handReachAutoReleaseRemaining <= 0f)
                {
                    _handReachActive = false;
                    _handReachExplicitHold = false;
                    _isHoldingHand = false;
                }
            }

            float reachGoal = _handReachActive ? 1f : 0f;
            float reachRate = _handReachActive ? 13.5f : 12.5f;
            _handReachWeight = Mathf.Lerp(_handReachWeight, reachGoal, 1f - Mathf.Exp(-reachRate * safeDt));
            if (_handReachWeight < 0.01f && !_handReachActive)
            {
                _handReachWeight = 0f;
                _isHoldingHand = false;
            }

            if (_handReachWeight > 0.003f && !isAsmrHeadRest)
            {
                StepTwoBoneHandReach(safeDt, rootTf, ikController, poseCompositor, animator, vrmInstance, isSeatedMode);
                blush = Mathf.Max(blush, (_isHoldingHand ? 0.54f : 0.36f) * _handReachWeight);
                catSmile = Mathf.Max(catSmile, 0.62f * _handReachWeight);
                happyBoost = Mathf.Max(happyBoost, (_isHoldingHand ? 0.45f : 0.72f) * _handReachWeight);
            }

            // 4. Apply character-space additive head/neck/chest posture deltas
            _activeHeadAdditiveEulerDeg = headEuler;
            if (rootTf != null && poseCompositor != null)
            {
                if (chestEuler.sqrMagnitude > 1e-4f && poseCompositor.UpperChestBone != null)
                {
                    poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.UpperChestBone, chestEuler.x, chestEuler.y, chestEuler.z);
                }
                if (neckEuler.sqrMagnitude > 1e-4f && poseCompositor.NeckBone != null)
                {
                    poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.NeckBone, neckEuler.x, neckEuler.y, neckEuler.z);
                }
                if (headEuler.sqrMagnitude > 1e-4f && poseCompositor.HeadBone != null)
                {
                    poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.HeadBone, headEuler.x, headEuler.y, headEuler.z);
                }
            }

            _currentFacialOverlay = new TactileFacialOverlay(blush, pout, catSmile, surprisedBoost, happyBoost);
        }

        private void StepTwoBoneHandReach(
            float dt,
            Transform rootTf,
            MiyukiIkController ikController,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isSeatedMode)
        {
            HumanBodyBones upperId = _useLeftHandReach ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
            HumanBodyBones lowerId = _useLeftHandReach ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
            HumanBodyBones handId = _useLeftHandReach ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;

            Transform upper = ResolveBone(upperId, poseCompositor, animator, vrmInstance);
            Transform lower = ResolveBone(lowerId, poseCompositor, animator, vrmInstance);
            Transform hand = ResolveBone(handId, poseCompositor, animator, vrmInstance);
            if (upper == null || lower == null || hand == null) return;

            Vector3 shoulderPos = upper.position;
            float l1 = Vector3.Distance(shoulderPos, lower.position);
            float l2 = Vector3.Distance(lower.position, hand.position);
            float maxReach = Mathf.Max(0.18f, (l1 + l2) * 0.965f);
            float minReach = Mathf.Max(0.10f, Mathf.Abs(l1 - l2) + 0.04f);

            Vector3 toGoal = _handReachGoalWorld - shoulderPos;
            float rawDist = toGoal.magnitude;
            Vector3 clampedGoal = rawDist > 1e-4f
                ? shoulderPos + (toGoal / rawDist) * Mathf.Clamp(rawDist, minReach, maxReach)
                : hand.position;

            float minWristY = isSeatedMode ? 0.728f : 0.0f;
            if (minWristY > 0.1f && clampedGoal.y < minWristY)
            {
                clampedGoal.y = minWristY;
            }

            float posAlpha = 1f - Mathf.Exp(-20f * dt);
            _handReachCurrentWorld = Vector3.Lerp(_handReachCurrentWorld, clampedGoal, posAlpha);

            Vector3 rootRight = rootTf != null ? rootTf.right : Vector3.right;
            Vector3 rootUp = rootTf != null ? rootTf.up : Vector3.up;
            Vector3 rootForward = rootTf != null ? rootTf.forward : Vector3.forward;
            Vector3 outward = _useLeftHandReach ? -rootRight : rootRight;
            Vector3 elbowPole = 0.5f * (shoulderPos + _handReachCurrentWorld) + outward * 0.30f - rootUp * 0.24f - rootForward * 0.14f;

            Quaternion desiredHandRot = ComputePalmOpenWorldRotation(
                rootTf, hand, poseCompositor, animator, vrmInstance, _useLeftHandReach, _isHoldingHand);

            // Solve only the active reaching arm directly so the opposite resting arm's seated IK pin weight stays intact.
            MiyukiIkController.SolveTwoBoneArmIkWorld(
                upper,
                lower,
                hand,
                _handReachCurrentWorld,
                elbowPole,
                desiredHandRot,
                _handReachWeight);

            DistributeForearmTwist(lower, hand, poseCompositor, _handReachWeight);

            _lastSolvedReachHandWorld = hand.position;
            _lastHandReachErrorMeters = Vector3.Distance(hand.position, clampedGoal);

            // Gently lock hold-hand when pointer lingers near Miyuki's palm
            float pointerDist = Vector3.Distance(hand.position, _handReachGoalWorld);
            if (_handReachActive && (_handReachExplicitHold || pointerDist <= HoldHandProximityRadiusMeters))
            {
                _handHoldProximityElapsed += dt;
                if (_handReachExplicitHold || _handHoldProximityElapsed >= HoldHandDwellSeconds)
                {
                    _isHoldingHand = true;
                }
            }
            else if (pointerDist > 0.24f)
            {
                _handHoldProximityElapsed = 0f;
                _isHoldingHand = false;
            }

            // Relax finger curl into a friendly open palm during high-five
            RelaxFingersForOpenPalm(poseCompositor, animator, vrmInstance, _useLeftHandReach, _handReachWeight * (_isHoldingHand ? 0.55f : 0.85f));
        }

        internal static Quaternion ComputePalmOpenWorldRotation(
            Transform rootTf,
            Transform handBone,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft,
            bool isHolding)
        {
            Quaternion rootRot = rootTf != null ? rootTf.rotation : Quaternion.identity;
            float sideSign = isLeft ? -1f : 1f;
            Vector3 desiredFingers = isHolding
                ? new Vector3(-sideSign * 0.06f, 0.28f, 0.96f)
                : new Vector3(sideSign * 0.06f, 0.99f, 0.04f);
            Vector3 desiredPalm = isHolding
                ? new Vector3(-sideSign * 0.10f, 0.95f, -0.28f)
                : new Vector3(-sideSign * 0.06f, 0.12f, 0.99f);

            ResolveRestHandBasisCharSpace(
                isLeft, handBone, poseCompositor, animator, vrmInstance,
                out Vector3 restFingers, out Vector3 restPalm);
            Quaternion charDelta = BuildHandCharSpaceRotation(isLeft, desiredFingers, desiredPalm, restFingers, restPalm);

            if (poseCompositor != null && poseCompositor.TryGetRestPose(handBone, out MiyukiBoneRestPose rest))
            {
                return Quaternion.Normalize(rootRot * charDelta * rest.initWorldRotation);
            }
            return Quaternion.Normalize(rootRot * charDelta);
        }

        /// <summary>
        /// Derives the exact character-space rest-pose fingers and palm-normal directions directly
        /// from captured humanoid finger bones (supporting A-pose, T-pose, and arbitrary third-party VRMs),
        /// falling back to standard A-pose (fingers = -Y, palm inward = +X left / -X right) on synthetic rigs.
        /// </summary>
        internal static bool ResolveRestHandBasisCharSpace(
            bool isLeft,
            Transform handBone,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            out Vector3 restFingersDir,
            out Vector3 restPalmNormalDir)
        {
            restFingersDir = Vector3.down;
            restPalmNormalDir = isLeft ? Vector3.right : Vector3.left;

            if (poseCompositor == null || handBone == null ||
                !poseCompositor.TryGetRestPose(handBone, out MiyukiBoneRestPose handRest))
            {
                return false;
            }

            Transform mid = ResolveBone(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal, poseCompositor, animator, vrmInstance)
                         ?? ResolveBone(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal, poseCompositor, animator, vrmInstance);
            Transform idx = ResolveBone(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal, poseCompositor, animator, vrmInstance);
            Transform lit = ResolveBone(isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal, poseCompositor, animator, vrmInstance);

            if (mid == null || idx == null || lit == null ||
                !poseCompositor.TryGetRestPose(mid, out MiyukiBoneRestPose midRest) ||
                !poseCompositor.TryGetRestPose(idx, out MiyukiBoneRestPose idxRest) ||
                !poseCompositor.TryGetRestPose(lit, out MiyukiBoneRestPose litRest))
            {
                return false;
            }

            Vector3 fVec = midRest.restCharPosition - handRest.restCharPosition;
            Vector3 pVec = litRest.restCharPosition - idxRest.restCharPosition;
            if (fVec.sqrMagnitude < 1e-6f || pVec.sqrMagnitude < 1e-6f)
            {
                return false;
            }

            Vector3 fDir = fVec.normalized;
            Vector3 pinkyOrtho = pVec - Vector3.Dot(pVec, fDir) * fDir;
            if (pinkyOrtho.sqrMagnitude < 1e-6f)
            {
                return false;
            }

            pinkyOrtho.Normalize();
            // Unity left-handed character space (+Z fwd, +Y up, +X right, -X left):
            // Left hand: +Cross(fingers, index->little) points out of palm.
            // Right hand: -Cross(fingers, index->little) points out of palm.
            Vector3 palm = (isLeft ? 1f : -1f) * Vector3.Cross(fDir, pinkyOrtho);
            if (palm.sqrMagnitude < 1e-6f)
            {
                return false;
            }

            restFingersDir = fDir;
            restPalmNormalDir = palm.normalized;
            return true;
        }

        /// <summary>
        /// Computes the exact SO(3) character-space delta rotation mapping a rest-pose hand frame
        /// (restFingersDir, restPalmNormalDir) onto (desiredFingersDir, desiredPalmNormalDir).
        /// </summary>
        public static Quaternion BuildHandCharSpaceRotation(
            bool isLeft,
            Vector3 desiredFingersDir,
            Vector3 desiredPalmNormalDir,
            Vector3? restFingersDir = null,
            Vector3? restPalmNormalDir = null)
        {
            Vector3 srcF = restFingersDir.HasValue && restFingersDir.Value.sqrMagnitude > 1e-6f
                ? restFingersDir.Value.normalized
                : Vector3.down;
            Vector3 srcPRaw = restPalmNormalDir.HasValue && restPalmNormalDir.Value.sqrMagnitude > 1e-6f
                ? restPalmNormalDir.Value.normalized
                : (isLeft ? Vector3.right : Vector3.left);
            Vector3 srcP = srcPRaw - Vector3.Dot(srcPRaw, srcF) * srcF;
            if (srcP.sqrMagnitude < 1e-6f)
            {
                srcP = isLeft ? Vector3.right : Vector3.left;
                srcP = srcP - Vector3.Dot(srcP, srcF) * srcF;
                if (srcP.sqrMagnitude < 1e-6f) srcP = Vector3.forward;
            }
            srcP.Normalize();
            Vector3 srcW = Vector3.Cross(srcF, srcP);
            if (srcW.sqrMagnitude < 1e-6f) return Quaternion.identity;
            srcW.Normalize();

            Vector3 dstF = desiredFingersDir.sqrMagnitude > 1e-6f ? desiredFingersDir.normalized : Vector3.up;
            Vector3 dstPRaw = desiredPalmNormalDir.sqrMagnitude > 1e-6f ? desiredPalmNormalDir.normalized : Vector3.forward;
            Vector3 dstP = dstPRaw - Vector3.Dot(dstPRaw, dstF) * dstF;
            if (dstP.sqrMagnitude < 1e-6f)
            {
                dstP = Vector3.forward - Vector3.Dot(Vector3.forward, dstF) * dstF;
                if (dstP.sqrMagnitude < 1e-6f) dstP = Vector3.right;
            }
            dstP.Normalize();
            Vector3 dstW = Vector3.Cross(dstF, dstP);
            if (dstW.sqrMagnitude < 1e-6f) return Quaternion.identity;
            dstW.Normalize();

            Quaternion qSrc = Quaternion.LookRotation(srcW, srcF);
            Quaternion qDst = Quaternion.LookRotation(dstW, dstF);
            return Quaternion.Normalize(qDst * Quaternion.Inverse(qSrc));
        }

        /// <summary>
        /// Distributes axial pronation/supination twist between lowerArm and hand around the
        /// forearm bone axis without altering solved hand world position (0 mm IK drift),
        /// eliminating wrist candy-wrapper skin pinching during large hand turns.
        /// </summary>
        internal static void DistributeForearmTwist(
            Transform lowerArm,
            Transform hand,
            MiyukiAvatarPoseCompositor poseCompositor,
            float weight)
        {
            if (lowerArm == null || hand == null || poseCompositor == null || weight <= 0.01f) return;
            if (!poseCompositor.TryGetRestPose(lowerArm, out MiyukiBoneRestPose restLower) ||
                !poseCompositor.TryGetRestPose(hand, out MiyukiBoneRestPose restHand))
            {
                return;
            }

            Vector3 forearmVec = hand.position - lowerArm.position;
            if (forearmVec.sqrMagnitude < 1e-6f) return;
            Vector3 uAxis = forearmVec.normalized;

            Quaternion restRel = Quaternion.Inverse(restLower.initWorldRotation) * restHand.initWorldRotation;
            Quaternion expectedHandNoTwist = lowerArm.rotation * restRel;
            Quaternion wristDelta = hand.rotation * Quaternion.Inverse(expectedHandNoTwist);
            if (wristDelta.w < 0f)
            {
                wristDelta = new Quaternion(-wristDelta.x, -wristDelta.y, -wristDelta.z, -wristDelta.w);
            }

            Vector3 imag = new Vector3(wristDelta.x, wristDelta.y, wristDelta.z);
            Vector3 proj = uAxis * Vector3.Dot(imag, uAxis);
            Quaternion qTwist = new Quaternion(proj.x, proj.y, proj.z, wristDelta.w);
            float magSq = qTwist.x * qTwist.x + qTwist.y * qTwist.y + qTwist.z * qTwist.z + qTwist.w * qTwist.w;
            if (magSq < 1e-6f) return;
            float invMag = 1f / Mathf.Sqrt(magSq);
            qTwist = new Quaternion(qTwist.x * invMag, qTwist.y * invMag, qTwist.z * invMag, qTwist.w * invMag);

            Quaternion savedHandRot = hand.rotation;
            Quaternion forearmShare = Quaternion.Slerp(Quaternion.identity, qTwist, Mathf.Clamp01(0.55f * weight));
            lowerArm.rotation = Quaternion.Normalize(forearmShare * lowerArm.rotation);
            hand.rotation = savedHandRot;
        }

        internal static void RelaxFingersForOpenPalm(
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft,
            float openWeight)
        {
            if (poseCompositor == null || openWeight <= 0.01f) return;
            HumanBodyBones[] fingers = isLeft ? LeftOpenPalmFingers : RightOpenPalmFingers;
            for (int i = 0; i < fingers.Length; i++)
            {
                Transform fb = poseCompositor.GetHumanoidBoneTransform(fingers[i], animator, vrmInstance);
                if (fb != null && poseCompositor.TryGetRestPose(fb, out MiyukiBoneRestPose rest))
                {
                    fb.localRotation = Quaternion.Slerp(fb.localRotation, rest.localRotation, openWeight);
                }
            }
        }

        private static readonly HumanBodyBones[] LeftOpenPalmFingers =
        {
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate
        };

        private static readonly HumanBodyBones[] RightOpenPalmFingers =
        {
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate
        };

        private void EnsureHairSpringRootCache(Vrm10Instance vrmInstance)
        {
            if (ReferenceEquals(_cachedHairVrmOwner, vrmInstance)) return;
            _cachedHairVrmOwner = vrmInstance;
            _cachedHairSpringRoots.Clear();

            if (vrmInstance?.SpringBone?.Springs == null) return;
            var springs = vrmInstance.SpringBone.Springs;
            for (int i = 0; i < springs.Count; i++)
            {
                var sp = springs[i];
                if (sp?.Joints == null || sp.Joints.Count == 0) continue;
                string sName = sp.Name ?? string.Empty;
                bool isHairOrRibbon =
                    sName.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("Cord", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("Ribbon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("Wisp", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isHairOrRibbon) continue;

                for (int j = 0; j < sp.Joints.Count && j < 3; j++)
                {
                    Transform jt = sp.Joints[j]?.transform;
                    if (jt != null) _cachedHairSpringRoots.Add(jt);
                }
            }
        }

        private static Vector3 ComputeBrushColliderWorldPoint(Transform rootTf, Vector3 worldPos, Vector2 dragDelta)
        {
            if (dragDelta.sqrMagnitude <= 1e-6f) return worldPos;
            Vector3 right = rootTf != null ? rootTf.right : Vector3.right;
            Vector3 up = rootTf != null ? rootTf.up : Vector3.up;
            Vector3 offset = (-right * dragDelta.x - up * dragDelta.y) * 0.032f;
            return worldPos + Vector3.ClampMagnitude(offset, 0.05f);
        }

        private static Quaternion ComputeHeadAlignedWorldFrame(
            Transform rootTf,
            Transform headBone,
            MiyukiAvatarPoseCompositor poseCompositor)
        {
            if (headBone != null && poseCompositor != null && poseCompositor.TryGetRestPose(headBone, out MiyukiBoneRestPose rest))
            {
                return Quaternion.Normalize(headBone.rotation * Quaternion.Inverse(rest.initWorldRotation));
            }
            if (rootTf != null) return rootTf.rotation;
            return headBone != null ? headBone.rotation : Quaternion.identity;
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

        private static float DistanceRayToPoint(Ray ray, Vector3 point, out Vector3 closestOnRay)
        {
            Vector3 dir = ray.direction.sqrMagnitude > 1e-6f ? ray.direction.normalized : Vector3.forward;
            float t = Mathf.Max(0f, Vector3.Dot(point - ray.origin, dir));
            closestOnRay = ray.origin + dir * t;
            return Vector3.Distance(closestOnRay, point);
        }

        private static float SmoothEnvelope(float t, float inStart, float inEnd, float outStart, float outEnd)
        {
            if (t <= inStart || t >= outEnd) return 0f;
            if (t < inEnd) return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - inStart) / Mathf.Max(1e-4f, inEnd - inStart)));
            if (t > outStart) return 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - outStart) / Mathf.Max(1e-4f, outEnd - outStart)));
            return 1f;
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        private static Vector2 SanitizeVector2(Vector2 v) => new Vector2(
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) ? Mathf.Clamp(v.x, -2f, 2f) : 0f,
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) ? Mathf.Clamp(v.y, -2f, 2f) : 0f);
    }
}
