using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Archetype tag for each 30 Hz locomotion frame stored in <see cref="LocomotionPoseDatabase"/>.
    /// </summary>
    public enum LocomotionActionTag
    {
        Idle = 0,
        WalkStart = 1,
        WalkSlow = 2,
        WalkNormal = 3,
        WalkBrisk = 4,
        TurnLeft = 5,
        TurnRight = 6,
        Pivot90 = 7,
        Pivot180 = 8,
        StopLeft = 9,
        StopRight = 10,
        StandUp = 11,
        SitDown = 12,
        CustomVrma = 13
    }

    /// <summary>
    /// Canonical constants and bone layout shared by CPU Motion Matching, SO(3) Inertializer,
    /// Surface Contact IK, and cross-language golden tests (tests/golden/u7_motion_matching_depth_ik_vectors.json).
    /// </summary>
    public static class MotionMatchingConstants
    {
        public const int FeatureDim = 24;
        public const float SampleRateHz = 30.0f;
        public const float DefaultContinuationBias = 0.08f;
        public const float DefaultInertializeHalfLifeSec = 0.22f;
        public const float MinInertializeHalfLifeSec = 0.12f;
        public const float MaxInertializeHalfLifeSec = 0.35f;
        public const float MaxAnkleSlopeDeg = 22.0f;
        public const float MaxPelvisDropMeters = 0.18f;
        public const float MinFloorClearanceMeters = 0.002f;
        public const float MinTransitionCooldownSec = 0.10f;

        /// <summary>
        /// 24-dim canonical feature weights matching u7_motion_matching_depth_ik_vectors.json:
        /// [0..5] future trajectory XZ (+0.20/+0.40/+0.60s),
        /// [6..11] future facing XZ (+0.20/+0.40/+0.60s),
        /// [12..13] current root local XZ velocity,
        /// [14..19] left &amp; right foot local XYZ positions,
        /// [20..21] left &amp; right foot local Z stride velocities,
        /// [22..23] left &amp; right foot stance contact flags [0..1].
        /// </summary>
        public static readonly float[] FeatureWeights =
        {
            1.4f, 1.4f, 1.8f, 1.8f, 1.5f, 1.5f,
            1.2f, 1.2f, 1.5f, 1.5f, 1.3f, 1.3f,
            1.6f, 1.6f,
            1.0f, 1.0f, 1.2f, 1.0f, 1.0f, 1.2f,
            0.9f, 0.9f,
            1.8f, 1.8f
        };

        /// <summary>
        /// Compact 14-bone locomotion rig driven by <see cref="LocomotionPoseDatabase"/> and <see cref="PoseInertializer"/>.
        /// Keeps total pose-bank RAM well under 1 MB (budget &lt; 6 MB, 0 MB GPU VRAM).
        /// </summary>
        public static readonly HumanBodyBones[] LocomotionBones =
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.UpperChest,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg,
            HumanBodyBones.RightFoot,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.Head
        };

        public static int BoneCount => LocomotionBones.Length;

        public static float SanitizeFinite(float value, float fallback = 0f) =>
            (float.IsNaN(value) || float.IsInfinity(value)) ? fallback : value;

        public static Vector3 SanitizeVector(Vector3 v, Vector3 fallback) =>
            new Vector3(
                SanitizeFinite(v.x, fallback.x),
                SanitizeFinite(v.y, fallback.y),
                SanitizeFinite(v.z, fallback.z));
    }

    /// <summary>
    /// Single 30 Hz pose record stored in CPU RAM inside <see cref="LocomotionPoseDatabase"/>.
    /// Rotations are stored as character-space delta quaternions matching MiyukiAvatarPoseCompositor conventions.
    /// </summary>
    public sealed class MotionPoseFrame
    {
        public int ClipId;
        public int FrameInClip;
        public int NextFrameIndex;
        public LocomotionActionTag Tag;
        public bool IsAbsoluteTPoseBasis;
        public Vector3 HipsOffset;
        public Vector3 LocalRootVelocity;
        public float LocalYawRateRadPerSec;
        public Vector3 LeftFootLocalPos;
        public Vector3 RightFootLocalPos;
        public float LeftFootZVelocity;
        public float RightFootZVelocity;
        public float LeftFootContact01;
        public float RightFootContact01;
        public Quaternion[] BoneDeltaRotations;

        public MotionPoseFrame()
        {
            BoneDeltaRotations = new Quaternion[MotionMatchingConstants.BoneCount];
            for (int i = 0; i < BoneDeltaRotations.Length; i++)
            {
                BoneDeltaRotations[i] = Quaternion.identity;
            }
        }
    }

    /// <summary>
    /// Per-foot world-space surface height and normal sample (from desktop floor/ramp raycast
    /// or ARCore Depth tabletop estimator).
    /// </summary>
    public readonly struct SurfaceContactSample
    {
        public readonly float HeightY;
        public readonly Vector3 Normal;
        public readonly float Confidence01;
        public readonly bool IsValid;

        public SurfaceContactSample(float heightY, Vector3 normal, float confidence01, bool isValid)
        {
            HeightY = MotionMatchingConstants.SanitizeFinite(heightY, 0f);
            Vector3 sanitized = MotionMatchingConstants.SanitizeVector(normal, Vector3.up);
            if (sanitized.sqrMagnitude < 1e-6f)
            {
                sanitized = Vector3.up;
            }
            else
            {
                sanitized.Normalize();
                if (sanitized.y < 0f) sanitized = -sanitized;
            }
            Normal = sanitized;
            Confidence01 = Mathf.Clamp01(MotionMatchingConstants.SanitizeFinite(confidence01, 0f));
            IsValid = isValid && Confidence01 > 0.01f;
        }

        public static SurfaceContactSample FlatAt(float heightY, float confidence01 = 1f) =>
            new SurfaceContactSample(heightY, Vector3.up, confidence01, isValid: true);
    }

    /// <summary>
    /// Delegate interface allowing external stage raycasters or ARCore Depth grids to supply
    /// world-space floor/tabletop height &amp; surface normal at any XZ foot coordinate.
    /// </summary>
    public interface ISurfaceContactProvider
    {
        SurfaceContactSample SampleSurfaceAt(Vector3 worldPos, float fallbackFloorY);
    }

    /// <summary>
    /// Read-only diagnostics snapshot exposed by <see cref="MiyukiRoomNavigationController"/>
    /// and mirrored across Desktop, Studio, and Mobile bridges.
    /// </summary>
    public readonly struct MotionMatchingDiagnostics
    {
        public readonly int DatabaseFrameCount;
        public readonly int DatabaseClipCount;
        public readonly int ActiveFrameIndex;
        public readonly LocomotionActionTag ActiveTag;
        public readonly float BestFeatureCost;
        public readonly int NodesVisited;
        public readonly float LastQueryMs;
        public readonly int TransitionCount;
        public readonly float InertializeResidualDeg;
        public readonly float LeftFootContactWeight;
        public readonly float RightFootContactWeight;
        public readonly float PelvisDropMeters;
        public readonly float LeftSlopeDeg;
        public readonly float RightSlopeDeg;
        public readonly int EstimatedCpuBytes;

        public MotionMatchingDiagnostics(
            int databaseFrameCount,
            int databaseClipCount,
            int activeFrameIndex,
            LocomotionActionTag activeTag,
            float bestFeatureCost,
            int nodesVisited,
            float lastQueryMs,
            int transitionCount,
            float inertializeResidualDeg,
            float leftFootContactWeight,
            float rightFootContactWeight,
            float pelvisDropMeters,
            float leftSlopeDeg,
            float rightSlopeDeg,
            int estimatedCpuBytes)
        {
            DatabaseFrameCount = databaseFrameCount;
            DatabaseClipCount = databaseClipCount;
            ActiveFrameIndex = activeFrameIndex;
            ActiveTag = activeTag;
            BestFeatureCost = bestFeatureCost;
            NodesVisited = nodesVisited;
            LastQueryMs = lastQueryMs;
            TransitionCount = transitionCount;
            InertializeResidualDeg = inertializeResidualDeg;
            LeftFootContactWeight = leftFootContactWeight;
            RightFootContactWeight = rightFootContactWeight;
            PelvisDropMeters = pelvisDropMeters;
            LeftSlopeDeg = leftSlopeDeg;
            RightSlopeDeg = rightSlopeDeg;
            EstimatedCpuBytes = estimatedCpuBytes;
        }
    }
}
