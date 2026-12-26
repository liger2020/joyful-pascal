using System;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Standard hand sign presets for Rock-Paper-Scissors and cozy interactive poses.
    /// </summary>
    public enum MiyukiHandSignKind
    {
        Neutral = 0,
        Rock = 1,
        Paper = 2,
        Scissors = 3,
        Point = 4
    }

    /// <summary>
    /// Per-finger curl and palm-plane splay specification (degrees) for a single digit.
    /// </summary>
    public readonly struct DigitPoseAngles
    {
        public readonly float ProximalCurlDeg;
        public readonly float IntermediateCurlDeg;
        public readonly float DistalCurlDeg;
        public readonly float SplayDeg;

        public DigitPoseAngles(float proximalCurlDeg, float intermediateCurlDeg, float distalCurlDeg, float splayDeg = 0f)
        {
            ProximalCurlDeg = proximalCurlDeg;
            IntermediateCurlDeg = intermediateCurlDeg;
            DistalCurlDeg = distalCurlDeg;
            SplayDeg = splayDeg;
        }
    }

    /// <summary>
    /// Complete 5-digit (15-bone per hand / 30-bone bilateral) VRM humanoid hand pose definition.
    /// Positive curl bends fingers inward toward the palm; positive splay spreads toward the pinky,
    /// negative splay spreads toward the thumb/index side.
    /// </summary>
    public readonly struct HandSignPoseProfile
    {
        public readonly MiyukiHandSignKind Sign;
        public readonly DigitPoseAngles Thumb;
        public readonly DigitPoseAngles Index;
        public readonly DigitPoseAngles Middle;
        public readonly DigitPoseAngles Ring;
        public readonly DigitPoseAngles Little;

        public HandSignPoseProfile(
            MiyukiHandSignKind sign,
            DigitPoseAngles thumb,
            DigitPoseAngles index,
            DigitPoseAngles middle,
            DigitPoseAngles ring,
            DigitPoseAngles little)
        {
            Sign = sign;
            Thumb = thumb;
            Index = index;
            Middle = middle;
            Ring = ring;
            Little = little;
        }
    }

    /// <summary>
    /// Anatomically calibrated 30-finger VRM humanoid hand pose library for Rock, Paper, and Scissors.
    /// Reuses Phase 1A/1B bone-derived <see cref="MiyukiTactilePlayController.ResolveRestHandBasisCharSpace"/>,
    /// <see cref="MiyukiTactilePlayController.DistributeForearmTwist"/>, and the verified thumb curl axis
    /// (<c>isLeft ? -0.72f : 0.72f</c>) so presented hands face the camera cleanly with zero candy-wrapper
    /// wrist twist, zero backwards fingers, and zero hitchhiker thumb artifacts.
    /// </summary>
    public static class MiyukiHandPoseLibrary
    {
        public static readonly HumanBodyBones[] LeftHandFingerBones =
        {
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal
        };

        public static readonly HumanBodyBones[] RightHandFingerBones =
        {
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
        };

        private static readonly HandSignPoseProfile NeutralProfile = new HandSignPoseProfile(
            MiyukiHandSignKind.Neutral,
            new DigitPoseAngles(0f, 0f, 0f, 0f),
            new DigitPoseAngles(0f, 0f, 0f, 0f),
            new DigitPoseAngles(0f, 0f, 0f, 0f),
            new DigitPoseAngles(0f, 0f, 0f, 0f),
            new DigitPoseAngles(0f, 0f, 0f, 0f));

        // Closed fist with thumb wrapped cleanly horizontally across the curled index/middle phalanges (zero cuff droop).
        private static readonly HandSignPoseProfile RockProfile = new HandSignPoseProfile(
            MiyukiHandSignKind.Rock,
            new DigitPoseAngles(50f, 38f, 24f, -44f),
            new DigitPoseAngles(86f, 94f, 70f, 0f),
            new DigitPoseAngles(88f, 96f, 72f, 0f),
            new DigitPoseAngles(90f, 96f, 72f, -2f),
            new DigitPoseAngles(90f, 94f, 70f, -4f));

        // Crisp open spread palm facing the camera.
        private static readonly HandSignPoseProfile PaperProfile = new HandSignPoseProfile(
            MiyukiHandSignKind.Paper,
            new DigitPoseAngles(4f, 3f, 2f, -8f),
            new DigitPoseAngles(2f, 3f, 2f, -11f),
            new DigitPoseAngles(2f, 2f, 2f, -2f),
            new DigitPoseAngles(3f, 3f, 2f, 6f),
            new DigitPoseAngles(4f, 4f, 3f, 14f));

        // Crisp V-sign: index + middle straight and clearly separated; ring + little curled into palm;
        // thumb neatly tucked upward across the curled ring finger (zero cuff droop).
        private static readonly HandSignPoseProfile ScissorsProfile = new HandSignPoseProfile(
            MiyukiHandSignKind.Scissors,
            new DigitPoseAngles(38f, 32f, 20f, -32f),
            new DigitPoseAngles(2f, 2f, 2f, -15f),
            new DigitPoseAngles(2f, 2f, 2f, 13f),
            new DigitPoseAngles(88f, 96f, 72f, -4f),
            new DigitPoseAngles(90f, 96f, 74f, -6f));

        // Crisp Socratic chalkboard pointing pose: index extended straight, middle/ring/little curled cleanly,
        // thumb tucked softly across the curled middle digit.
        private static readonly HandSignPoseProfile PointProfile = new HandSignPoseProfile(
            MiyukiHandSignKind.Point,
            new DigitPoseAngles(40f, 30f, 20f, -34f),
            new DigitPoseAngles(2f, 2f, 2f, -4f),
            new DigitPoseAngles(86f, 94f, 70f, 0f),
            new DigitPoseAngles(88f, 96f, 72f, -2f),
            new DigitPoseAngles(90f, 96f, 72f, -4f));

        public static HandSignPoseProfile GetPoseProfile(MiyukiHandSignKind sign)
        {
            return sign switch
            {
                MiyukiHandSignKind.Rock => RockProfile,
                MiyukiHandSignKind.Paper => PaperProfile,
                MiyukiHandSignKind.Scissors => ScissorsProfile,
                MiyukiHandSignKind.Point => PointProfile,
                _ => NeutralProfile
            };
        }

        public static MiyukiHandSignKind ParseHandSign(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return MiyukiHandSignKind.Neutral;
            string n = raw.Trim().ToLowerInvariant();
            return n switch
            {
                "rock" or "guu" or "fist" => MiyukiHandSignKind.Rock,
                "paper" or "paa" or "palm" => MiyukiHandSignKind.Paper,
                "scissors" or "choki" or "peace" or "v" => MiyukiHandSignKind.Scissors,
                "point" or "pointing" or "chalk" or "board" => MiyukiHandSignKind.Point,
                _ => MiyukiHandSignKind.Neutral
            };
        }

        public static string ToDisplayName(MiyukiHandSignKind sign) => sign switch
        {
            MiyukiHandSignKind.Rock => "Rock",
            MiyukiHandSignKind.Paper => "Paper",
            MiyukiHandSignKind.Scissors => "Scissors",
            MiyukiHandSignKind.Point => "Point",
            _ => "Neutral"
        };

        /// <summary>
        /// Computes an ergonomic world-space hand rotation that aims the extended index finger
        /// directly along <paramref name="pointDirWorld"/> while keeping forearm supination natural.
        /// </summary>
        public static Quaternion ComputePointingHandWorldRotation(
            Transform rootTf,
            Transform handBone,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft,
            Vector3 pointDirWorld)
        {
            Quaternion rootRot = rootTf != null ? rootTf.rotation : Quaternion.identity;
            Quaternion invRoot = Quaternion.Inverse(rootRot);
            Vector3 dirWorld = pointDirWorld.sqrMagnitude > 1e-6f ? pointDirWorld.normalized : (rootTf != null ? rootTf.forward : Vector3.forward);
            Vector3 desiredFingers = (invRoot * dirWorld).normalized;

            float sideSign = isLeft ? -1f : 1f;
            Vector3 rawPalm = new Vector3(-sideSign * 0.72f, -0.58f, 0.36f);
            Vector3 projPalm = rawPalm - Vector3.Dot(rawPalm, desiredFingers) * desiredFingers;
            if (projPalm.sqrMagnitude < 1e-5f)
            {
                projPalm = Vector3.Cross(desiredFingers, Vector3.up);
                if (projPalm.sqrMagnitude < 1e-5f) projPalm = Vector3.Cross(desiredFingers, Vector3.right);
            }
            Vector3 desiredPalm = projPalm.normalized;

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

        /// <summary>
        /// Computes the anatomical world-space hand rotation that presents Miyuki's palm toward the camera
        /// with fingers pointing gracefully upward, derived directly from the VRM rest hand basis so
        /// arbitrary A-pose / T-pose models align identically without wrist inversion.
        /// </summary>
        public static Quaternion ComputePresentedHandWorldRotation(
            Transform rootTf,
            Transform handBone,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft,
            MiyukiHandSignKind sign)
        {
            Quaternion rootRot = rootTf != null ? rootTf.rotation : Quaternion.identity;
            float sideSign = isLeft ? -1f : 1f;

            // Gentle ergonomic inward roll (~14 deg) keeps forearm supination natural while showing palm/V-sign clearly to camera.
            Vector3 desiredFingers = sign == MiyukiHandSignKind.Rock
                ? new Vector3(sideSign * 0.14f, 0.96f, 0.24f)
                : new Vector3(sideSign * 0.12f, 0.985f, 0.10f);
            Vector3 desiredPalm = sign == MiyukiHandSignKind.Rock
                ? new Vector3(-sideSign * 0.26f, 0.18f, 0.95f)
                : new Vector3(-sideSign * 0.18f, 0.10f, 0.98f);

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

        /// <summary>
        /// Applies the exact 15-bone VRM humanoid finger pose for <paramref name="sign"/> to either the
        /// left or right hand (call for both hands to pose all 30 VRM finger bones), blended by <paramref name="weight01"/>.
        /// Returns the number of humanoid finger bones updated.
        /// </summary>
        public static int ApplyHandSignPose(
            MiyukiHandSignKind sign,
            bool isLeft,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            float weight01 = 1f)
        {
            if (poseCompositor == null) return 0;
            float w = Mathf.Clamp01(weight01);
            if (w <= 0.001f) return 0;

            Transform handBone = ResolveBone(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, poseCompositor, animator, vrmInstance);
            MiyukiTactilePlayController.ResolveRestHandBasisCharSpace(
                isLeft, handBone, poseCompositor, animator, vrmInstance,
                out Vector3 restFingers, out Vector3 restPalm);

            Vector3 bendAxis = Vector3.Cross(restFingers, restPalm);
            if (bendAxis.sqrMagnitude < 1e-6f) return 0;
            bendAxis.Normalize();

            // Palm-plane splay axis: +splayDeg spreads finger toward pinky, -splayDeg toward index/thumb.
            Vector3 splayAxis = (isLeft ? 1f : -1f) * restPalm.normalized;
            // Verified Phase 1B thumb curl axis: curls thumb cleanly across the palm with zero hitchhiker hyperextension.
            Vector3 thumbCurlAxis = (restFingers * (isLeft ? -0.72f : 0.72f) + bendAxis * 0.69f).normalized;

            HandSignPoseProfile profile = GetPoseProfile(sign);
            int applied = 0;

            applied += ApplyDigit(
                isLeft ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal,
                isLeft ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate,
                isLeft ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal,
                profile.Thumb,
                thumbCurlAxis,
                splayAxis,
                poseCompositor,
                animator,
                vrmInstance,
                w);

            applied += ApplyDigit(
                isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal,
                isLeft ? HumanBodyBones.LeftIndexIntermediate : HumanBodyBones.RightIndexIntermediate,
                isLeft ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal,
                profile.Index,
                bendAxis,
                splayAxis,
                poseCompositor,
                animator,
                vrmInstance,
                w);

            applied += ApplyDigit(
                isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal,
                isLeft ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate,
                isLeft ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal,
                profile.Middle,
                bendAxis,
                splayAxis,
                poseCompositor,
                animator,
                vrmInstance,
                w);

            applied += ApplyDigit(
                isLeft ? HumanBodyBones.LeftRingProximal : HumanBodyBones.RightRingProximal,
                isLeft ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate,
                isLeft ? HumanBodyBones.LeftRingDistal : HumanBodyBones.RightRingDistal,
                profile.Ring,
                bendAxis,
                splayAxis,
                poseCompositor,
                animator,
                vrmInstance,
                w);

            applied += ApplyDigit(
                isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal,
                isLeft ? HumanBodyBones.LeftLittleIntermediate : HumanBodyBones.RightLittleIntermediate,
                isLeft ? HumanBodyBones.LeftLittleDistal : HumanBodyBones.RightLittleDistal,
                profile.Little,
                bendAxis,
                splayAxis,
                poseCompositor,
                animator,
                vrmInstance,
                w);

            return applied;
        }

        /// <summary>
        /// Convenience overload applying the specified hand sign across all 30 bilateral VRM finger bones.
        /// </summary>
        public static int ApplyBilateralHandSignPose(
            MiyukiHandSignKind leftSign,
            MiyukiHandSignKind rightSign,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            float weight01 = 1f)
        {
            int count = ApplyHandSignPose(leftSign, isLeft: true, poseCompositor, animator, vrmInstance, weight01);
            count += ApplyHandSignPose(rightSign, isLeft: false, poseCompositor, animator, vrmInstance, weight01);
            return count;
        }

        private static int ApplyDigit(
            HumanBodyBones proxId,
            HumanBodyBones interId,
            HumanBodyBones distId,
            in DigitPoseAngles angles,
            Vector3 curlAxisChar,
            Vector3 splayAxisChar,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            float weight01)
        {
            int count = 0;

            Quaternion qProxChar = Quaternion.AngleAxis(angles.SplayDeg, splayAxisChar) *
                                   Quaternion.AngleAxis(angles.ProximalCurlDeg, curlAxisChar);
            Quaternion qInterChar = Quaternion.AngleAxis(angles.IntermediateCurlDeg, curlAxisChar);
            Quaternion qDistChar = Quaternion.AngleAxis(angles.DistalCurlDeg, curlAxisChar);

            if (ApplyFingerBoneCharDelta(ResolveBone(proxId, poseCompositor, animator, vrmInstance), poseCompositor, qProxChar, weight01)) count++;
            if (ApplyFingerBoneCharDelta(ResolveBone(interId, poseCompositor, animator, vrmInstance), poseCompositor, qInterChar, weight01)) count++;
            if (ApplyFingerBoneCharDelta(ResolveBone(distId, poseCompositor, animator, vrmInstance), poseCompositor, qDistChar, weight01)) count++;
            return count;
        }

        private static bool ApplyFingerBoneCharDelta(
            Transform bone,
            MiyukiAvatarPoseCompositor poseCompositor,
            Quaternion qChar,
            float weight01)
        {
            if (bone == null || !poseCompositor.TryGetRestPose(bone, out MiyukiBoneRestPose rest))
            {
                return false;
            }
            Quaternion invInit = Quaternion.Inverse(rest.initWorldRotation);
            Quaternion localDelta = invInit * qChar * rest.initWorldRotation;
            Quaternion targetLocal = Quaternion.Normalize(rest.localRotation * localDelta);
            bone.localRotation = Quaternion.Slerp(rest.localRotation, targetLocal, weight01);
            return true;
        }

        internal static Transform ResolveBone(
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
            if (poseCompositor != null && poseCompositor.RestPoses != null && TryGetStandardBoneNameAlias(boneId, out string vroidName, out string enumName))
            {
                var restList = poseCompositor.RestPoses;
                for (int i = 0; i < restList.Count; i++)
                {
                    Transform candidate = restList[i].bone;
                    if (candidate == null) continue;
                    if (string.Equals(candidate.name, vroidName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(candidate.name, enumName, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }
                }
            }
            return null;
        }

        private static bool TryGetStandardBoneNameAlias(HumanBodyBones boneId, out string vroidName, out string enumName)
        {
            (vroidName, enumName) = boneId switch
            {
                HumanBodyBones.LeftThumbProximal => ("J_Bip_L_Thumb1", nameof(HumanBodyBones.LeftThumbProximal)),
                HumanBodyBones.LeftThumbIntermediate => ("J_Bip_L_Thumb2", nameof(HumanBodyBones.LeftThumbIntermediate)),
                HumanBodyBones.LeftThumbDistal => ("J_Bip_L_Thumb3", nameof(HumanBodyBones.LeftThumbDistal)),
                HumanBodyBones.LeftIndexProximal => ("J_Bip_L_Index1", nameof(HumanBodyBones.LeftIndexProximal)),
                HumanBodyBones.LeftIndexIntermediate => ("J_Bip_L_Index2", nameof(HumanBodyBones.LeftIndexIntermediate)),
                HumanBodyBones.LeftIndexDistal => ("J_Bip_L_Index3", nameof(HumanBodyBones.LeftIndexDistal)),
                HumanBodyBones.LeftMiddleProximal => ("J_Bip_L_Middle1", nameof(HumanBodyBones.LeftMiddleProximal)),
                HumanBodyBones.LeftMiddleIntermediate => ("J_Bip_L_Middle2", nameof(HumanBodyBones.LeftMiddleIntermediate)),
                HumanBodyBones.LeftMiddleDistal => ("J_Bip_L_Middle3", nameof(HumanBodyBones.LeftMiddleDistal)),
                HumanBodyBones.LeftRingProximal => ("J_Bip_L_Ring1", nameof(HumanBodyBones.LeftRingProximal)),
                HumanBodyBones.LeftRingIntermediate => ("J_Bip_L_Ring2", nameof(HumanBodyBones.LeftRingIntermediate)),
                HumanBodyBones.LeftRingDistal => ("J_Bip_L_Ring3", nameof(HumanBodyBones.LeftRingDistal)),
                HumanBodyBones.LeftLittleProximal => ("J_Bip_L_Little1", nameof(HumanBodyBones.LeftLittleProximal)),
                HumanBodyBones.LeftLittleIntermediate => ("J_Bip_L_Little2", nameof(HumanBodyBones.LeftLittleIntermediate)),
                HumanBodyBones.LeftLittleDistal => ("J_Bip_L_Little3", nameof(HumanBodyBones.LeftLittleDistal)),
                HumanBodyBones.RightThumbProximal => ("J_Bip_R_Thumb1", nameof(HumanBodyBones.RightThumbProximal)),
                HumanBodyBones.RightThumbIntermediate => ("J_Bip_R_Thumb2", nameof(HumanBodyBones.RightThumbIntermediate)),
                HumanBodyBones.RightThumbDistal => ("J_Bip_R_Thumb3", nameof(HumanBodyBones.RightThumbDistal)),
                HumanBodyBones.RightIndexProximal => ("J_Bip_R_Index1", nameof(HumanBodyBones.RightIndexProximal)),
                HumanBodyBones.RightIndexIntermediate => ("J_Bip_R_Index2", nameof(HumanBodyBones.RightIndexIntermediate)),
                HumanBodyBones.RightIndexDistal => ("J_Bip_R_Index3", nameof(HumanBodyBones.RightIndexDistal)),
                HumanBodyBones.RightMiddleProximal => ("J_Bip_R_Middle1", nameof(HumanBodyBones.RightMiddleProximal)),
                HumanBodyBones.RightMiddleIntermediate => ("J_Bip_R_Middle2", nameof(HumanBodyBones.RightMiddleIntermediate)),
                HumanBodyBones.RightMiddleDistal => ("J_Bip_R_Middle3", nameof(HumanBodyBones.RightMiddleDistal)),
                HumanBodyBones.RightRingProximal => ("J_Bip_R_Ring1", nameof(HumanBodyBones.RightRingProximal)),
                HumanBodyBones.RightRingIntermediate => ("J_Bip_R_Ring2", nameof(HumanBodyBones.RightRingIntermediate)),
                HumanBodyBones.RightRingDistal => ("J_Bip_R_Ring3", nameof(HumanBodyBones.RightRingDistal)),
                HumanBodyBones.RightLittleProximal => ("J_Bip_R_Little1", nameof(HumanBodyBones.RightLittleProximal)),
                HumanBodyBones.RightLittleIntermediate => ("J_Bip_R_Little2", nameof(HumanBodyBones.RightLittleIntermediate)),
                HumanBodyBones.RightLittleDistal => ("J_Bip_R_Little3", nameof(HumanBodyBones.RightLittleDistal)),
                _ => (null, null)
            };
            return vroidName != null;
        }
    }

    /// <summary>
    /// Runtime presentation controller owned by MiyukiUnityBridge that smoothly raises Miyuki's arm
    /// toward the camera via 2-bone arm IK (<see cref="MiyukiIkController.SolveTwoBoneArmIkWorld"/>),
    /// distributes forearm twist (<see cref="MiyukiTactilePlayController.DistributeForearmTwist"/>),
    /// and poses all 15 fingers via <see cref="MiyukiHandPoseLibrary"/> for Rock-Paper-Scissors reveals.
    /// Automatically yields to Option 1 Visible-Hands ASMR, Dance, GroupDance, and LivePoseOverride.
    /// </summary>
    public sealed class MiyukiHandPosePresentationController
    {
        private MiyukiHandSignKind _activeSign = MiyukiHandSignKind.Neutral;
        private bool _isPresenting;
        private bool _useLeftHand;
        private float _blendWeight;
        private float _holdRemainingSec;
        private float _bouncePhase01;
        private TactileFacialOverlay _facialOverlay;
        private Vector3 _lastPresentedHandWorldPos;
        private Vector3 _lastPresentedPalmForwardWorld;
        private bool _hasCustomWorldTarget;
        private bool _autoSelectArmForTarget;
        private Vector3 _customWorldTarget;

        public MiyukiHandSignKind ActiveSign => _activeSign;
        public bool IsActive => _isPresenting || _blendWeight > 0.01f;
        public bool IsUsingLeftHand => _useLeftHand;
        public bool HasCustomWorldTarget => _hasCustomWorldTarget;
        public Vector3 CustomWorldTarget => _customWorldTarget;
        public float CurrentBlendWeight => _blendWeight;
        public Vector3 LastPresentedHandWorldPosition => _lastPresentedHandWorldPos;
        public Vector3 LastPresentedPalmForwardWorld => _lastPresentedPalmForwardWorld;
        public TactileFacialOverlay CurrentFacialOverlay => _facialOverlay;

        public void SetPresentedHandSign(
            MiyukiHandSignKind sign,
            bool useLeftHand = false,
            float bouncePhase01 = 0f,
            float holdSeconds = 0f,
            TactileFacialOverlay? facialOverlay = null,
            bool immediate = false)
        {
            if (sign == MiyukiHandSignKind.Neutral)
            {
                Clear(immediate);
                return;
            }

            _hasCustomWorldTarget = false;
            _autoSelectArmForTarget = false;
            _activeSign = sign;
            _useLeftHand = useLeftHand;
            _bouncePhase01 = float.IsFinite(bouncePhase01) ? Mathf.Repeat(bouncePhase01, 1f) : 0f;
            _holdRemainingSec = holdSeconds > 0f && float.IsFinite(holdSeconds) ? holdSeconds : 0f;
            _isPresenting = true;
            if (immediate) _blendWeight = 1f;
            if (facialOverlay.HasValue) _facialOverlay = facialOverlay.Value;
        }

        /// <summary>
        /// Points Miyuki's index finger toward a 3D world point (such as a highlighted Socratic Holo-Chalk
        /// bullet), automatically choosing the anatomically closest arm when <paramref name="useLeftHand"/> is null.
        /// </summary>
        public void SetPointAtWorldTarget(
            Vector3 targetWorld,
            bool? useLeftHand = null,
            float holdSeconds = 3.2f,
            TactileFacialOverlay? facialOverlay = null,
            bool immediate = false)
        {
            if (!float.IsFinite(targetWorld.x) || !float.IsFinite(targetWorld.y) || !float.IsFinite(targetWorld.z))
            {
                return;
            }

            _activeSign = MiyukiHandSignKind.Point;
            _hasCustomWorldTarget = true;
            _customWorldTarget = targetWorld;
            _autoSelectArmForTarget = !useLeftHand.HasValue;
            if (useLeftHand.HasValue) _useLeftHand = useLeftHand.Value;
            _bouncePhase01 = 0f;
            _holdRemainingSec = holdSeconds > 0f && float.IsFinite(holdSeconds) ? holdSeconds : 0f;
            _isPresenting = true;
            if (immediate) _blendWeight = 1f;
            if (facialOverlay.HasValue) _facialOverlay = facialOverlay.Value;
        }

        public void SetFacialOverlay(TactileFacialOverlay overlay)
        {
            _facialOverlay = overlay;
        }

        public void Clear(bool immediate = false)
        {
            _isPresenting = false;
            _holdRemainingSec = 0f;
            _bouncePhase01 = 0f;
            _facialOverlay = default;
            _hasCustomWorldTarget = false;
            _autoSelectArmForTarget = false;
            if (immediate)
            {
                _activeSign = MiyukiHandSignKind.Neutral;
                _blendWeight = 0f;
            }
        }

        public void NotifyBlockedByActivity()
        {
            Clear(immediate: true);
        }

        public void StepPresentationPose(
            float dt,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isSeatedMode,
            bool isBlockedByActivity)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (isBlockedByActivity)
            {
                if (_isPresenting || _blendWeight > 0f)
                {
                    NotifyBlockedByActivity();
                }
                return;
            }

            if (_isPresenting && _holdRemainingSec > 0f)
            {
                _holdRemainingSec -= safeDt;
                if (_holdRemainingSec <= 0f)
                {
                    _isPresenting = false;
                    _holdRemainingSec = 0f;
                    _facialOverlay = default;
                }
            }

            float targetW = _isPresenting ? 1f : 0f;
            float rate = _isPresenting ? 16f : 11f;
            _blendWeight = Mathf.Lerp(_blendWeight, targetW, 1f - Mathf.Exp(-rate * safeDt));
            if (_isPresenting && _blendWeight > 0.97f) _blendWeight = 1f;
            if (!_isPresenting && _blendWeight < 0.008f)
            {
                _blendWeight = 0f;
                _activeSign = MiyukiHandSignKind.Neutral;
                _facialOverlay = default;
                return;
            }

            Transform lUpper = MiyukiHandPoseLibrary.ResolveBone(HumanBodyBones.LeftUpperArm, poseCompositor, animator, vrmInstance);
            Transform rUpper = MiyukiHandPoseLibrary.ResolveBone(HumanBodyBones.RightUpperArm, poseCompositor, animator, vrmInstance);
            if (_hasCustomWorldTarget && _autoSelectArmForTarget && lUpper != null && rUpper != null)
            {
                _useLeftHand = Vector3.SqrMagnitude(lUpper.position - _customWorldTarget) <
                               Vector3.SqrMagnitude(rUpper.position - _customWorldTarget);
            }

            HumanBodyBones upperId = _useLeftHand ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
            HumanBodyBones lowerId = _useLeftHand ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
            HumanBodyBones handId = _useLeftHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;

            Transform upper = MiyukiHandPoseLibrary.ResolveBone(upperId, poseCompositor, animator, vrmInstance);
            Transform lower = MiyukiHandPoseLibrary.ResolveBone(lowerId, poseCompositor, animator, vrmInstance);
            Transform hand = MiyukiHandPoseLibrary.ResolveBone(handId, poseCompositor, animator, vrmInstance);
            Transform head = poseCompositor?.HeadBone ?? MiyukiHandPoseLibrary.ResolveBone(HumanBodyBones.Head, poseCompositor, animator, vrmInstance);

            if (upper == null || lower == null || hand == null) return;

            Vector3 charForward = rootTf != null ? rootTf.forward : Vector3.forward;
            Vector3 charUp = rootTf != null ? rootTf.up : Vector3.up;
            Vector3 charRight = (lUpper != null && rUpper != null && (rUpper.position - lUpper.position).sqrMagnitude > 1e-5f)
                ? (rUpper.position - lUpper.position).normalized
                : (rootTf != null ? rootTf.right : Vector3.right);

            float sideSign = _useLeftHand ? -1f : 1f;
            Vector3 headAnchor = head != null
                ? head.position
                : (rootTf != null ? rootTf.TransformPoint(new Vector3(0f, isSeatedMode ? 1.15f : 1.42f, 0.02f)) : new Vector3(0f, 1.18f, 0.02f));

            Vector3 shoulderPos = upper.position;
            float l1 = Vector3.Distance(shoulderPos, lower.position);
            float l2 = Vector3.Distance(lower.position, hand.position);
            float maxReach = Mathf.Max(0.18f, (l1 + l2) * 0.955f);
            float minReach = Mathf.Max(0.10f, Mathf.Abs(l1 - l2) + 0.04f);

            Vector3 desiredWristWorld;
            Vector3 effectivePointDirWorld = charForward;
            if (_hasCustomWorldTarget && _activeSign == MiyukiHandSignKind.Point)
            {
                Vector3 toTarget = _customWorldTarget - shoulderPos;
                float forwardProj = Vector3.Dot(toTarget, charForward);
                if (forwardProj < 0.05f)
                {
                    // Target sits behind the shoulder plane (e.g. elevated Duo Holo-Chalk Board behind Miyuki):
                    // keep wrist naturally forward & sideways of the torso and gesture upward toward the column.
                    float lateralProj = Vector3.Dot(toTarget, charRight);
                    float sideDir = Mathf.Abs(lateralProj) > 0.02f ? Mathf.Sign(lateralProj) : sideSign;
                    desiredWristWorld = shoulderPos
                        + charRight * (sideDir * 0.24f)
                        + charUp * 0.09f
                        + charForward * 0.16f;
                    effectivePointDirWorld = (charRight * (sideDir * 0.72f) + charUp * 0.62f + charForward * 0.30f).normalized;
                }
                else
                {
                    // Place wrist cleanly IN FRONT of the holographic chalkboard plane and beside Miyuki's
                    // torso edge so both her sleeve/forearm and pointing hand stay 100% clear of the slate!
                    Vector3 boardFrontOffset = charForward * 0.15f;
                    Vector3 towardShoulder = shoulderPos - _customWorldTarget;
                    Vector3 retractedGoal = _customWorldTarget + towardShoulder * 0.52f + boardFrontOffset;
                    float minForwardZ = Vector3.Dot(_customWorldTarget - shoulderPos, charForward) + 0.12f;
                    float curForwardZ = Vector3.Dot(retractedGoal - shoulderPos, charForward);
                    if (curForwardZ < minForwardZ)
                    {
                        retractedGoal += charForward * (minForwardZ - curForwardZ);
                    }
                    desiredWristWorld = retractedGoal;
                    effectivePointDirWorld = (_customWorldTarget - desiredWristWorld).normalized;
                }
            }
            else
            {
                float bounceY = _bouncePhase01 > 0.001f ? Mathf.Sin(_bouncePhase01 * Mathf.PI * 2f) * 0.042f : 0f;
                // Frame presented hand cleanly beside Miyuki's cheek/shoulder on the open camera side (zero face/hair/drawer/cuff overlap).
                desiredWristWorld = headAnchor
                    + charRight * (sideSign * 0.172f)
                    - charUp * (0.096f - bounceY)
                    + charForward * 0.296f;
            }

            Vector3 toGoal = desiredWristWorld - shoulderPos;
            float dist = toGoal.magnitude;
            Vector3 clampedWrist = dist > 1e-4f
                ? shoulderPos + (toGoal / dist) * Mathf.Clamp(dist, minReach, maxReach)
                : hand.position;
            if (isSeatedMode && clampedWrist.y < 0.76f) clampedWrist.y = 0.76f;

            Vector3 elbowPole = (_hasCustomWorldTarget && _activeSign == MiyukiHandSignKind.Point)
                ? 0.5f * (shoulderPos + clampedWrist)
                    - charRight * (sideSign * 0.06f)
                    - charUp * 0.34f
                    + charForward * 0.18f
                : 0.5f * (shoulderPos + clampedWrist)
                    + charRight * (sideSign * 0.28f)
                    - charUp * 0.30f
                    - charForward * 0.10f;

            Quaternion desiredHandRot = (_hasCustomWorldTarget && _activeSign == MiyukiHandSignKind.Point)
                ? MiyukiHandPoseLibrary.ComputePointingHandWorldRotation(
                    rootTf, hand, poseCompositor, animator, vrmInstance, _useLeftHand, effectivePointDirWorld)
                : MiyukiHandPoseLibrary.ComputePresentedHandWorldRotation(
                    rootTf, hand, poseCompositor, animator, vrmInstance, _useLeftHand, _activeSign);

            MiyukiIkController.SolveTwoBoneArmIkWorld(upper, lower, hand, clampedWrist, elbowPole, desiredHandRot, _blendWeight);
            MiyukiTactilePlayController.DistributeForearmTwist(lower, hand, poseCompositor, _blendWeight);
            MiyukiHandPoseLibrary.ApplyHandSignPose(_activeSign, _useLeftHand, poseCompositor, animator, vrmInstance, _blendWeight);

            _lastPresentedHandWorldPos = hand.position;
            MiyukiTactilePlayController.ResolveRestHandBasisCharSpace(
                _useLeftHand, hand, poseCompositor, animator, vrmInstance,
                out _, out Vector3 restPalm);
            if (poseCompositor != null && poseCompositor.TryGetRestPose(hand, out MiyukiBoneRestPose handRest))
            {
                Quaternion handWorldDelta = hand.rotation * Quaternion.Inverse(handRest.initWorldRotation);
                _lastPresentedPalmForwardWorld = (handWorldDelta * restPalm).normalized;
            }
            else
            {
                _lastPresentedPalmForwardWorld = charForward;
            }
        }
    }
}
