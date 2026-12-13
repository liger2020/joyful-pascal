using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Per-avatar calibration profile adjusting seated hip height, camera eye-level framing,
    /// and teacup hand-grip attachment offset for third-party VRM/glTF avatars of varying proportions.
    /// </summary>
    [Serializable]
    public sealed class AvatarCalibrationProfile
    {
        public const float MinSeatHeightOffsetMeters = -0.25f;
        public const float MaxSeatHeightOffsetMeters = 0.25f;
        public const float MinEyeLevelOffsetMeters = -0.25f;
        public const float MaxEyeLevelOffsetMeters = 0.25f;
        public const float MinTeacupGripOffsetMeters = -0.12f;
        public const float MaxTeacupGripOffsetMeters = 0.12f;

        public const float ReferenceHipsHeightMeters = 0.86f;
        public const float ReferenceEyeHeightMeters = 1.48f;
        public const float ReferenceArmSpanMeters = 0.56f;

        public float seatHeightOffsetMeters;
        public float eyeLevelOffsetMeters;
        public float teacupGripOffsetMeters;
        public float detectedHeightMeters;
        public int detectedArkit52Count;
        public string recommendedRenderStyle = "Auto";

        public AvatarCalibrationProfile Clone()
        {
            return new AvatarCalibrationProfile
            {
                seatHeightOffsetMeters = seatHeightOffsetMeters,
                eyeLevelOffsetMeters = eyeLevelOffsetMeters,
                teacupGripOffsetMeters = teacupGripOffsetMeters,
                detectedHeightMeters = detectedHeightMeters,
                detectedArkit52Count = detectedArkit52Count,
                recommendedRenderStyle = recommendedRenderStyle ?? "Auto"
            }.Clamp();
        }

        public AvatarCalibrationProfile Clamp()
        {
            seatHeightOffsetMeters = SanitizeAndClamp(seatHeightOffsetMeters, MinSeatHeightOffsetMeters, MaxSeatHeightOffsetMeters, 0f);
            eyeLevelOffsetMeters = SanitizeAndClamp(eyeLevelOffsetMeters, MinEyeLevelOffsetMeters, MaxEyeLevelOffsetMeters, 0f);
            teacupGripOffsetMeters = SanitizeAndClamp(teacupGripOffsetMeters, MinTeacupGripOffsetMeters, MaxTeacupGripOffsetMeters, 0f);
            detectedHeightMeters = SanitizeAndClamp(detectedHeightMeters, 0f, 4.0f, 0f);
            detectedArkit52Count = Mathf.Clamp(detectedArkit52Count, 0, 52);
            recommendedRenderStyle = AvatarStyleProfileHelper.NormalizeMode(recommendedRenderStyle);
            return this;
        }

        /// <summary>
        /// Automatically estimates seat height, eye level, and teacup grip offsets by comparing
        /// an avatar's rest bone heights &amp; arm span against Shiba Miyuki's reference rig metrics.
        /// </summary>
        public static AvatarCalibrationProfile AutoCalibrateFromAvatar(GameObject avatarRoot, Animator animator)
        {
            var profile = new AvatarCalibrationProfile();
            if (avatarRoot == null)
            {
                return profile.Clamp();
            }

            if (animator == null)
            {
                animator = avatarRoot.GetComponentInChildren<Animator>(true);
            }

            Transform rootTf = avatarRoot.transform;
            float rootY = rootTf.position.y;

            Transform hips = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.Hips, "Hips", "J_Bip_C_Hips", "mixamorig:Hips");
            Transform head = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.Head, "Head", "J_Bip_C_Head", "mixamorig:Head");
            Transform leftEye = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.LeftEye, "LeftEye", "J_Adj_L_FaceEye", "eye_L");
            Transform rightEye = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.RightEye, "RightEye", "J_Adj_R_FaceEye", "eye_R");
            Transform upperArmR = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.RightUpperArm, "RightUpperArm", "J_Bip_R_UpperArm", "mixamorig:RightArm");
            Transform handR = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.RightHand, "RightHand", "J_Bip_R_Hand", "mixamorig:RightHand");
            Transform upperArmL = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.LeftUpperArm, "LeftUpperArm", "J_Bip_L_UpperArm", "mixamorig:LeftArm");
            Transform handL = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.LeftHand, "LeftHand", "J_Bip_L_Hand", "mixamorig:LeftHand");

            if (hips != null)
            {
                float hipsHeight = hips.position.y - rootY;
                if (hipsHeight > 0.10f)
                {
                    profile.seatHeightOffsetMeters = Mathf.Clamp(ReferenceHipsHeightMeters - hipsHeight, MinSeatHeightOffsetMeters, MaxSeatHeightOffsetMeters);
                }
            }

            float measuredEyeHeight = 0f;
            if (leftEye != null && rightEye != null)
            {
                measuredEyeHeight = ((leftEye.position.y + rightEye.position.y) * 0.5f) - rootY;
            }
            else if (leftEye != null)
            {
                measuredEyeHeight = leftEye.position.y - rootY;
            }
            else if (head != null)
            {
                measuredEyeHeight = (head.position.y - rootY) + 0.06f;
            }

            if (measuredEyeHeight > 0.25f)
            {
                profile.eyeLevelOffsetMeters = Mathf.Clamp(measuredEyeHeight - ReferenceEyeHeightMeters, MinEyeLevelOffsetMeters, MaxEyeLevelOffsetMeters);
            }

            float armSpan = 0f;
            if (upperArmR != null && handR != null)
            {
                armSpan = Vector3.Distance(upperArmR.position, handR.position);
            }
            else if (upperArmL != null && handL != null)
            {
                armSpan = Vector3.Distance(upperArmL.position, handL.position);
            }

            if (armSpan > 0.10f)
            {
                float delta = (armSpan - ReferenceArmSpanMeters) * 0.35f;
                profile.teacupGripOffsetMeters = Mathf.Clamp(delta, MinTeacupGripOffsetMeters, MaxTeacupGripOffsetMeters);
            }

            // Measure overall height from renderer bounds if available, else extrapolate from eye/head height
            float boundsHeight = MeasureRendererBoundsHeight(avatarRoot, rootY);
            if (boundsHeight > 0.30f)
            {
                profile.detectedHeightMeters = boundsHeight;
            }
            else if (measuredEyeHeight > 0.25f)
            {
                profile.detectedHeightMeters = measuredEyeHeight + 0.165f;
            }
            else if (hips != null)
            {
                profile.detectedHeightMeters = Mathf.Max(0.4f, (hips.position.y - rootY) * 1.90f);
            }

            profile.detectedArkit52Count = Arkit52BlendShapeRemapper.DetectArkit52Count(avatarRoot);
            AvatarStyleDetectionReport styleReport = AvatarStyleDetector.DetectRenderProfile(avatarRoot, AvatarRenderStyleMode.Auto);
            profile.recommendedRenderStyle = styleReport.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr
                ? AvatarStyleProfileHelper.ModeSemiRealisticPbr
                : AvatarStyleProfileHelper.ModeAnimeToon;

            return profile.Clamp();
        }

        private static Transform ResolveHumanoidOrNamedBone(
            Transform root,
            Animator animator,
            HumanBodyBones bone,
            params string[] candidateNames)
        {
            if (animator != null && animator.isHuman)
            {
                Transform mapped = animator.GetBoneTransform(bone);
                if (mapped != null) return mapped;
            }

            if (root == null || candidateNames == null) return null;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                Transform found = FindChildRecursiveIgnoreCase(root, candidateNames[i]);
                if (found != null) return found;
            }
            return null;
        }

        private static Transform FindChildRecursiveIgnoreCase(Transform parent, string name)
        {
            if (parent == null || string.IsNullOrEmpty(name)) return null;
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform match = FindChildRecursiveIgnoreCase(parent.GetChild(i), name);
                if (match != null) return match;
            }
            return null;
        }

        private static float MeasureRendererBoundsHeight(GameObject root, float rootY)
        {
            if (root == null) return 0f;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            float maxY = float.MinValue;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled) continue;
                Bounds b = r.bounds;
                if (b.size.sqrMagnitude <= 1e-6f) continue;
                if (!hasBounds || b.max.y > maxY)
                {
                    maxY = b.max.y;
                    hasBounds = true;
                }
            }
            return hasBounds ? Mathf.Max(0f, maxY - rootY) : 0f;
        }

        private static float SanitizeAndClamp(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Mathf.Clamp(value, min, max);
        }
    }
}
