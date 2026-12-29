using System;
using System.Diagnostics;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Zero-GC Unity physics raycast surface contact provider for Desktop &amp; Studio stages.
    /// Uses preallocated <see cref="RaycastHit"/> buffers (zero heap allocation, zero Find* calls).
    /// </summary>
    public sealed class PhysicsSurfaceContactProvider : ISurfaceContactProvider
    {
        private readonly RaycastHit[] _hitBuffer = new RaycastHit[8];
        private readonly int _layerMask;
        private readonly float _maxRayHeight;
        private readonly float _maxRayDistance;
        private readonly Transform _ignoredRoot;

        public PhysicsSurfaceContactProvider(
            Transform ignoredAvatarRoot = null,
            int layerMask = Physics.DefaultRaycastLayers,
            float maxRayHeight = 0.55f,
            float maxRayDistance = 1.20f)
        {
            _ignoredRoot = ignoredAvatarRoot;
            _layerMask = layerMask;
            _maxRayHeight = Mathf.Max(0.15f, maxRayHeight);
            _maxRayDistance = Mathf.Max(0.4f, maxRayDistance);
        }

        public SurfaceContactSample SampleSurfaceAt(Vector3 worldPos, float fallbackFloorY)
        {
            Vector3 origin = new Vector3(worldPos.x, Mathf.Max(worldPos.y, fallbackFloorY) + _maxRayHeight, worldPos.z);
            int hits = Physics.RaycastNonAlloc(origin, Vector3.down, _hitBuffer, _maxRayDistance, _layerMask, QueryTriggerInteraction.Ignore);
            float bestDist = float.PositiveInfinity;
            int bestIdx = -1;
            for (int i = 0; i < hits; i++)
            {
                Collider col = _hitBuffer[i].collider;
                if (col == null) continue;
                if (_ignoredRoot != null && col.transform.IsChildOf(_ignoredRoot)) continue;
                // Ignore steep walls/furniture sides (> 38 deg from vertical)
                if (_hitBuffer[i].normal.y < 0.78f) continue;
                float hitY = _hitBuffer[i].point.y;
                if (Mathf.Abs(hitY - fallbackFloorY) > 0.35f) continue;
                if (_hitBuffer[i].distance < bestDist)
                {
                    bestDist = _hitBuffer[i].distance;
                    bestIdx = i;
                }
            }

            if (bestIdx >= 0)
            {
                return new SurfaceContactSample(
                    _hitBuffer[bestIdx].point.y,
                    _hitBuffer[bestIdx].normal,
                    confidence01: 1.0f,
                    isValid: true);
            }

            return SurfaceContactSample.FlatAt(fallbackFloorY, confidence01: 1.0f);
        }
    }

    /// <summary>
    /// End-to-end CPU Motion Matching + SO(3) Inertializer + Surface Contact IK runtime driver (#40 / U7).
    /// Shared identically by Desktop/Studio (<see cref="MiyukiRoomNavigationController"/>) and Mobile Vulkan
    /// (<see cref="JoyfulPascal.Mobile.MiyukiMobileBootstrap"/>). Runs strictly on CPU (0 MB GPU VRAM).
    /// </summary>
    public sealed class CpuMotionMatcher
    {
        private readonly LocomotionPoseDatabase _database;
        private readonly PoseInertializer _inertializer;
        private readonly SurfaceContactIkSolver _surfaceIk;
        private readonly float[] _queryBuffer = new float[MotionMatchingConstants.FeatureDim];
        private readonly Quaternion[] _evaluatedBoneRotations = new Quaternion[MotionMatchingConstants.BoneCount];
        private readonly MotionPoseFrame _interpolatedTargetFrame = new MotionPoseFrame();
        private readonly Stopwatch _queryTimer = new Stopwatch();

        private int _activeFrameIndex;
        private float _frameAccumulatorSec;
        private float _timeSinceLastSearchSec;
        private float _lastBestCost;
        private int _lastNodesVisited;
        private float _lastQueryMs;
        private int _transitionCount;
        private float _lastLeftContact01 = 1f;
        private float _lastRightContact01 = 1f;
        private Vector3 _lastHipsOffset;
        private bool _hasStarted;

        public LocomotionPoseDatabase Database => _database;
        public PoseInertializer Inertializer => _inertializer;
        public SurfaceContactIkSolver SurfaceIk => _surfaceIk;
        public int ActiveFrameIndex => _activeFrameIndex;
        public float LastLeftContact01 => _lastLeftContact01;
        public float LastRightContact01 => _lastRightContact01;

        public MotionMatchingDiagnostics Diagnostics
        {
            get
            {
                MotionPoseFrame f = _database.GetFrame(_activeFrameIndex);
                return new MotionMatchingDiagnostics(
                    databaseFrameCount: _database.FrameCount,
                    databaseClipCount: _database.ClipCount,
                    activeFrameIndex: _activeFrameIndex,
                    activeTag: f != null ? f.Tag : LocomotionActionTag.Idle,
                    bestFeatureCost: _lastBestCost,
                    nodesVisited: _lastNodesVisited,
                    lastQueryMs: _lastQueryMs,
                    transitionCount: _transitionCount,
                    inertializeResidualDeg: _inertializer.LastResidualMaxDeg,
                    leftFootContactWeight: _lastLeftContact01,
                    rightFootContactWeight: _lastRightContact01,
                    pelvisDropMeters: _surfaceIk.LastPelvisDropMeters,
                    leftSlopeDeg: _surfaceIk.LastLeftSlopeDeg,
                    rightSlopeDeg: _surfaceIk.LastRightSlopeDeg,
                    estimatedCpuBytes: _database.EstimatedCpuBytes);
            }
        }

        public CpuMotionMatcher(LocomotionPoseDatabase database = null)
        {
            _database = database ?? LocomotionPoseDatabase.BuildDefaultMiyukiBank();
            _inertializer = new PoseInertializer(MotionMatchingConstants.BoneCount);
            _surfaceIk = new SurfaceContactIkSolver();
            for (int i = 0; i < _evaluatedBoneRotations.Length; i++)
            {
                _evaluatedBoneRotations[i] = Quaternion.identity;
            }
        }

        public void Reset()
        {
            _activeFrameIndex = 0;
            _frameAccumulatorSec = 0f;
            _timeSinceLastSearchSec = MotionMatchingConstants.MinTransitionCooldownSec;
            _lastBestCost = 0f;
            _lastNodesVisited = 0;
            _lastQueryMs = 0f;
            _transitionCount = 0;
            _lastLeftContact01 = 1f;
            _lastRightContact01 = 1f;
            _lastHipsOffset = Vector3.zero;
            _hasStarted = false;
            _inertializer.Reset();
            _surfaceIk.Reset();
        }

        public int IngestVrmaLocomotionClip(
            VrmaMotionClip clip,
            LocomotionActionTag tag = LocomotionActionTag.CustomVrma,
            float nominalSpeedMps = 0.85f,
            float nominalYawRateDegPerSec = 0f,
            bool loop = true)
        {
            return _database.IngestVrmaClip(clip, tag, nominalSpeedMps, nominalYawRateDegPerSec, loop);
        }

        /// <summary>
        /// Steps 30 Hz pose progression, queries the static 24D KD-tree with continuation bias,
        /// triggers C1-smooth SO(3) inertialization on clip jumps, and evaluates smooth bone deltas.
        /// </summary>
        public bool Step(
            float dt,
            Vector2 desiredLocalVelocityXZ,
            float desiredYawRateRadPerSec,
            float continuationBias = MotionMatchingConstants.DefaultContinuationBias,
            bool forceQuery = false)
        {
            if (_database.FrameCount <= 0) return false;
            float safeDt = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(dt, 0f), 0f, 0.1f);
            Vector2 velXZ = new Vector2(
                MotionMatchingConstants.SanitizeFinite(desiredLocalVelocityXZ.x, 0f),
                MotionMatchingConstants.SanitizeFinite(desiredLocalVelocityXZ.y, 0f));
            float yawRate = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(desiredYawRateRadPerSec, 0f), -6.5f, 6.5f);
            float speed = velXZ.magnitude;

            // Advance active database frame at canonical 30 Hz
            MotionPoseFrame curFrame = _database.GetFrame(_activeFrameIndex);
            int expectedNextIdx = _activeFrameIndex;
            if (_hasStarted && curFrame != null)
            {
                _frameAccumulatorSec += safeDt;
                float stepSec = 1f / MotionMatchingConstants.SampleRateHz;
                while (_frameAccumulatorSec >= stepSec)
                {
                    _frameAccumulatorSec -= stepSec;
                    expectedNextIdx = curFrame.NextFrameIndex;
                    curFrame = _database.GetFrame(expectedNextIdx);
                }
            }
            _activeFrameIndex = expectedNextIdx;

            _timeSinceLastSearchSec += safeDt;
            bool shouldSearch = !_hasStarted || forceQuery || _timeSinceLastSearchSec >= MotionMatchingConstants.MinTransitionCooldownSec;
            if (shouldSearch)
            {
                _timeSinceLastSearchSec = 0f;
                MotionPoseFrame refFrame = _database.GetFrame(_activeFrameIndex);
                Vector2 p0 = LocomotionPoseDatabase.PredictLocalTrajectoryPos(speed, yawRate, 0.20f);
                Vector2 p1 = LocomotionPoseDatabase.PredictLocalTrajectoryPos(speed, yawRate, 0.40f);
                Vector2 p2 = LocomotionPoseDatabase.PredictLocalTrajectoryPos(speed, yawRate, 0.60f);
                Vector2 d0 = LocomotionPoseDatabase.PredictLocalFacingDir(yawRate, 0.20f);
                Vector2 d1 = LocomotionPoseDatabase.PredictLocalFacingDir(yawRate, 0.40f);
                Vector2 d2 = LocomotionPoseDatabase.PredictLocalFacingDir(yawRate, 0.60f);

                LocomotionPoseDatabase.BuildQueryFeature(
                    _queryBuffer,
                    p0, p1, p2,
                    d0, d1, d2,
                    velXZ,
                    refFrame != null ? refFrame.LeftFootLocalPos : new Vector3(-0.088f, 0f, 0f),
                    refFrame != null ? refFrame.RightFootLocalPos : new Vector3(0.088f, 0f, 0f),
                    refFrame != null ? refFrame.LeftFootZVelocity : 0f,
                    refFrame != null ? refFrame.RightFootZVelocity : 0f,
                    refFrame != null ? refFrame.LeftFootContact01 : 1f,
                    refFrame != null ? refFrame.RightFootContact01 : 1f);

                _queryTimer.Restart();
                int matchedIdx = _database.KdTree.QueryNearest(
                    _queryBuffer,
                    _hasStarted ? _activeFrameIndex : -1,
                    continuationBias,
                    out float cost,
                    out int nodesVisited);
                _queryTimer.Stop();

                _lastBestCost = cost;
                _lastNodesVisited = nodesVisited;
                _lastQueryMs = (float)_queryTimer.Elapsed.TotalMilliseconds;

                if (matchedIdx >= 0 && matchedIdx != _activeFrameIndex)
                {
                    MotionPoseFrame nextFrame = _database.GetFrame(matchedIdx);
                    if (_hasStarted && nextFrame != null)
                    {
                        MotionPoseFrame followUp = _database.GetFrame(nextFrame.NextFrameIndex);
                        _inertializer.NotifyTransition(nextFrame, -1f, followUp);
                        _transitionCount++;
                    }
                    _activeFrameIndex = matchedIdx;
                    _frameAccumulatorSec = 0f;
                }
                _hasStarted = true;
            }

            MotionPoseFrame active = _database.GetFrame(_activeFrameIndex);
            if (active == null) return false;

            // Smooth sub-frame Slerp/Lerp between active 30 Hz keyframe and NextFrameIndex for silky 60-120 Hz playback
            MotionPoseFrame nextInClip = _database.GetFrame(active.NextFrameIndex);
            float subAlpha = Mathf.Clamp01(_frameAccumulatorSec * MotionMatchingConstants.SampleRateHz);
            MotionPoseFrame targetPose = active;
            if (nextInClip != null && nextInClip != active && subAlpha > 1e-4f)
            {
                _interpolatedTargetFrame.Tag = active.Tag;
                _interpolatedTargetFrame.IsAbsoluteTPoseBasis = active.IsAbsoluteTPoseBasis;
                _interpolatedTargetFrame.HipsOffset = Vector3.Lerp(active.HipsOffset, nextInClip.HipsOffset, subAlpha);
                _interpolatedTargetFrame.LeftFootContact01 = Mathf.Lerp(active.LeftFootContact01, nextInClip.LeftFootContact01, subAlpha);
                _interpolatedTargetFrame.RightFootContact01 = Mathf.Lerp(active.RightFootContact01, nextInClip.RightFootContact01, subAlpha);
                for (int b = 0; b < MotionMatchingConstants.BoneCount; b++)
                {
                    _interpolatedTargetFrame.BoneDeltaRotations[b] = Quaternion.Slerp(
                        active.BoneDeltaRotations[b],
                        nextInClip.BoneDeltaRotations[b],
                        subAlpha);
                }
                targetPose = _interpolatedTargetFrame;
            }

            _inertializer.Evaluate(safeDt, targetPose, _evaluatedBoneRotations, out _lastHipsOffset);
            _lastLeftContact01 = targetPose.LeftFootContact01;
            _lastRightContact01 = targetPose.RightFootContact01;
            return true;
        }

        public Vector3 CurrentHipsOffset => _lastHipsOffset;
        public Quaternion[] CurrentBoneDeltaRotations => _evaluatedBoneRotations;

        /// <summary>
        /// Applies the inertialized 14-bone locomotion pose and per-foot Surface Contact IK
        /// onto Miyuki's rig via <see cref="MiyukiAvatarPoseCompositor"/> with zero-sink clearance.
        /// Uses direct quaternion composition (zero Euler gimbal lock) and respects VRMA T-pose basis.
        /// </summary>
        public void ApplyPoseAndSurfaceContact(
            float dt,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            ISurfaceContactProvider surfaceProvider,
            float fallbackFloorY,
            float poseBlendWeight = 1f)
        {
            if (rootTf == null || poseCompositor == null) return;
            float w = Mathf.Clamp01(MotionMatchingConstants.SanitizeFinite(poseBlendWeight, 1f));
            if (w <= 0.001f) return;

            poseCompositor.ApplyDanceHipsOffset(rootTf, _lastHipsOffset * w, animator, vrmInstance);
            MotionPoseFrame activeFrame = _database.GetFrame(_activeFrameIndex);
            bool isAbsoluteVrma = activeFrame != null && activeFrame.IsAbsoluteTPoseBasis;

            for (int i = 0; i < MotionMatchingConstants.BoneCount; i++)
            {
                HumanBodyBones bid = MotionMatchingConstants.LocomotionBones[i];
                Transform bone = poseCompositor.GetHumanoidBoneTransform(bid, animator, vrmInstance);
                if (bone == null) continue;
                Quaternion qDelta = w >= 0.999f
                    ? _evaluatedBoneRotations[i]
                    : Quaternion.Slerp(Quaternion.identity, _evaluatedBoneRotations[i], w);
                if (isAbsoluteVrma)
                {
                    poseCompositor.ApplyDanceBoneNormalizedRotation(bid, qDelta, animator, vrmInstance);
                }
                else if (poseCompositor.TryGetRestPose(bone, out MiyukiBoneRestPose rest))
                {
                    // Direct quaternion conjugation in character space (zero Euler round-trip gimbal lock)
                    Quaternion localDelta = Quaternion.Inverse(rest.initWorldRotation) * Quaternion.Normalize(qDelta) * rest.initWorldRotation;
                    bone.localRotation = Quaternion.Normalize(bone.localRotation * localDelta);
                }
                else
                {
                    bone.localRotation = Quaternion.Normalize(bone.localRotation * qDelta);
                }
            }

            Transform lFoot = poseCompositor.LeftFootBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot, animator, vrmInstance);
            Transform rFoot = poseCompositor.RightFootBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.RightFoot, animator, vrmInstance);
            Vector3 lProbePos = lFoot != null ? lFoot.position : rootTf.position + rootTf.TransformDirection(new Vector3(-0.088f, 0f, 0f));
            Vector3 rProbePos = rFoot != null ? rFoot.position : rootTf.position + rootTf.TransformDirection(new Vector3(0.088f, 0f, 0f));

            SurfaceContactSample leftSample = surfaceProvider != null
                ? surfaceProvider.SampleSurfaceAt(lProbePos, fallbackFloorY)
                : SurfaceContactSample.FlatAt(fallbackFloorY);
            SurfaceContactSample rightSample = surfaceProvider != null
                ? surfaceProvider.SampleSurfaceAt(rProbePos, fallbackFloorY)
                : SurfaceContactSample.FlatAt(fallbackFloorY);

            _surfaceIk.ApplySurfaceContactIk(
                dt,
                rootTf,
                poseCompositor,
                animator,
                vrmInstance,
                in leftSample,
                in rightSample,
                _lastLeftContact01,
                _lastRightContact01,
                blendWeight: w);

            // Guarantee >= 0 mm zero-sink clearance on flat floors & uphill steps
            // (downhill ramps below rootY are guarded directly by SolveSingleFoot minAnkleY = surfY + restOffset + 2mm)
            float minSurfaceY = Mathf.Min(
                leftSample.IsValid ? leftSample.HeightY : fallbackFloorY,
                rightSample.IsValid ? rightSample.HeightY : fallbackFloorY);
            if (minSurfaceY >= rootTf.position.y - 0.002f)
            {
                poseCompositor.EnsureDanceFeetAboveFloor(rootTf, MotionMatchingConstants.MinFloorClearanceMeters);
            }
        }

        private static Vector3 NormalizeSignedEuler(Vector3 euler)
        {
            return new Vector3(
                euler.x > 180f ? euler.x - 360f : euler.x,
                euler.y > 180f ? euler.y - 360f : euler.y,
                euler.z > 180f ? euler.z - 360f : euler.z);
        }
    }
}
