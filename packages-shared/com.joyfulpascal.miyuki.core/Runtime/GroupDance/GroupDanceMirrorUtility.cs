using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public readonly struct MirroredBonePair
    {
        public HumanBodyBones Left { get; }
        public HumanBodyBones Right { get; }

        public MirroredBonePair(HumanBodyBones left, HumanBodyBones right)
        {
            Left = left;
            Right = right;
        }
    }

    /// <summary>
    /// Sagittal-plane (YZ plane, X -&gt; -X) symmetry mapping and character-space rotation/position
    /// reflection helpers for group dance mirror choreography.
    /// </summary>
    public static class GroupDanceMirrorUtility
    {
        private static readonly MirroredBonePair[] SymmetricPairs =
        {
            new MirroredBonePair(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg),
            new MirroredBonePair(HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg),
            new MirroredBonePair(HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot),
            new MirroredBonePair(HumanBodyBones.LeftToes, HumanBodyBones.RightToes),
            new MirroredBonePair(HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder),
            new MirroredBonePair(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm),
            new MirroredBonePair(HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm),
            new MirroredBonePair(HumanBodyBones.LeftHand, HumanBodyBones.RightHand),
            new MirroredBonePair(HumanBodyBones.LeftEye, HumanBodyBones.RightEye),
            new MirroredBonePair(HumanBodyBones.LeftThumbProximal, HumanBodyBones.RightThumbProximal),
            new MirroredBonePair(HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.RightThumbIntermediate),
            new MirroredBonePair(HumanBodyBones.LeftThumbDistal, HumanBodyBones.RightThumbDistal),
            new MirroredBonePair(HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal),
            new MirroredBonePair(HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.RightIndexIntermediate),
            new MirroredBonePair(HumanBodyBones.LeftIndexDistal, HumanBodyBones.RightIndexDistal),
            new MirroredBonePair(HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal),
            new MirroredBonePair(HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.RightMiddleIntermediate),
            new MirroredBonePair(HumanBodyBones.LeftMiddleDistal, HumanBodyBones.RightMiddleDistal),
            new MirroredBonePair(HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal),
            new MirroredBonePair(HumanBodyBones.LeftRingIntermediate, HumanBodyBones.RightRingIntermediate),
            new MirroredBonePair(HumanBodyBones.LeftRingDistal, HumanBodyBones.RightRingDistal),
            new MirroredBonePair(HumanBodyBones.LeftLittleProximal, HumanBodyBones.RightLittleProximal),
            new MirroredBonePair(HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.RightLittleIntermediate),
            new MirroredBonePair(HumanBodyBones.LeftLittleDistal, HumanBodyBones.RightLittleDistal),
        };

        private static readonly HumanBodyBones[] CenterBones =
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.UpperChest,
            HumanBodyBones.Neck,
            HumanBodyBones.Head,
            HumanBodyBones.Jaw
        };

        private static readonly Dictionary<HumanBodyBones, HumanBodyBones> MirrorMap = BuildMirrorMap();
        private static readonly HashSet<HumanBodyBones> CenterBoneSet = new HashSet<HumanBodyBones>(CenterBones);

        public static IReadOnlyList<MirroredBonePair> LeftRightPairs => SymmetricPairs;
        public static IReadOnlyList<HumanBodyBones> CenterlineBones => CenterBones;

        private static Dictionary<HumanBodyBones, HumanBodyBones> BuildMirrorMap()
        {
            var map = new Dictionary<HumanBodyBones, HumanBodyBones>(SymmetricPairs.Length * 2);
            for (int i = 0; i < SymmetricPairs.Length; i++)
            {
                MirroredBonePair p = SymmetricPairs[i];
                map[p.Left] = p.Right;
                map[p.Right] = p.Left;
            }
            return map;
        }

        public static bool TryGetMirroredBone(HumanBodyBones bone, out HumanBodyBones mirroredBone)
        {
            return MirrorMap.TryGetValue(bone, out mirroredBone);
        }

        public static bool IsCenterlineBone(HumanBodyBones bone)
        {
            return CenterBoneSet.Contains(bone);
        }

        /// <summary>
        /// Reflects a character-space delta rotation across the YZ sagittal plane (X -&gt; -X):
        /// pitch (X) stays unchanged while yaw (Y) and roll (Z) negate.
        /// </summary>
        public static Quaternion MirrorCharSpaceDelta(Quaternion q)
        {
            float sq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (sq < 1e-8f)
            {
                return Quaternion.identity;
            }
            return Quaternion.Normalize(new Quaternion(q.x, -q.y, -q.z, q.w));
        }

        /// <summary>
        /// Reflects a character-space translation offset across the YZ sagittal plane (X -&gt; -X).
        /// </summary>
        public static Vector3 MirrorCharSpaceOffset(Vector3 charDelta)
        {
            return new Vector3(-charDelta.x, charDelta.y, charDelta.z);
        }
    }
}
