using System;
using System.Collections.Generic;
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
        public const float MinChairForwardOffsetMeters = 0.0f;
        public const float MaxChairForwardOffsetMeters = 0.12f;

        public const float ReferenceHipsHeightMeters = 0.86f;
        public const float ReferenceEyeHeightMeters = 1.48f;
        public const float ReferenceArmSpanMeters = 0.56f;

        public float seatHeightOffsetMeters;
        public float eyeLevelOffsetMeters;
        public float teacupGripOffsetMeters;
        public float chairForwardOffsetMeters;
        public float detectedHeightMeters;
        public int detectedArkit52Count;
        public string recommendedRenderStyle = "Auto";
        public bool detectedV7FaceSdf;
        public bool detectedV7Ilm;
        public bool detectedV7Color0;
        public bool detectedFullFaceUv;

        public string FormatV7CraftBadge()
        {
            return new V7CraftDetectionReport(
                detectedV7FaceSdf,
                detectedV7Ilm,
                detectedV7Color0,
                detectedFullFaceUv).FormatBadge();
        }

        public AvatarCalibrationProfile Clone()
        {
            return new AvatarCalibrationProfile
            {
                seatHeightOffsetMeters = seatHeightOffsetMeters,
                eyeLevelOffsetMeters = eyeLevelOffsetMeters,
                teacupGripOffsetMeters = teacupGripOffsetMeters,
                chairForwardOffsetMeters = chairForwardOffsetMeters,
                detectedHeightMeters = detectedHeightMeters,
                detectedArkit52Count = detectedArkit52Count,
                recommendedRenderStyle = recommendedRenderStyle ?? "Auto",
                detectedV7FaceSdf = detectedV7FaceSdf,
                detectedV7Ilm = detectedV7Ilm,
                detectedV7Color0 = detectedV7Color0,
                detectedFullFaceUv = detectedFullFaceUv
            }.Clamp();
        }

        public AvatarCalibrationProfile Clamp()
        {
            seatHeightOffsetMeters = SanitizeAndClamp(seatHeightOffsetMeters, MinSeatHeightOffsetMeters, MaxSeatHeightOffsetMeters, 0f);
            eyeLevelOffsetMeters = SanitizeAndClamp(eyeLevelOffsetMeters, MinEyeLevelOffsetMeters, MaxEyeLevelOffsetMeters, 0f);
            teacupGripOffsetMeters = SanitizeAndClamp(teacupGripOffsetMeters, MinTeacupGripOffsetMeters, MaxTeacupGripOffsetMeters, 0f);
            chairForwardOffsetMeters = SanitizeAndClamp(chairForwardOffsetMeters, MinChairForwardOffsetMeters, MaxChairForwardOffsetMeters, 0f);
            detectedHeightMeters = SanitizeAndClamp(detectedHeightMeters, 0f, 4.0f, 0f);
            detectedArkit52Count = Mathf.Clamp(detectedArkit52Count, 0, 52);
            recommendedRenderStyle = AvatarStyleProfileHelper.NormalizeMode(recommendedRenderStyle);
            return this;
        }

        /// <summary>
        /// Automatically estimates seat height, eye level, teacup grip, and chair-clearance offsets by comparing
        /// an avatar's rest bone heights &amp; arm span against Shiba Miyuki's reference rig metrics.
        /// </summary>
        public static AvatarCalibrationProfile AutoCalibrateFromAvatar(GameObject avatarRoot, Animator animator)
        {
            return AutoCalibrateFromAvatar(avatarRoot, animator, null);
        }

        /// <summary>
        /// Standing rest-pose-aware auto-calibration: when <paramref name="poseCompositor"/> has captured
        /// standing rest poses, temporarily restores the standing rest pose during measurement so invoking
        /// Auto-Detect while seated or mid-activity produces true standing proportions.
        /// </summary>
        public static AvatarCalibrationProfile AutoCalibrateFromAvatar(
            GameObject avatarRoot,
            Animator animator,
            MiyukiAvatarPoseCompositor poseCompositor)
        {
            var profile = new AvatarCalibrationProfile();
            if (avatarRoot == null)
            {
                return profile.Clamp();
            }

            List<(Transform tf, Vector3 pos, Quaternion rot)> savedLivePose = null;
            if (poseCompositor != null && poseCompositor.RestPoseCount > 0)
            {
                IReadOnlyList<MiyukiBoneRestPose> restPoses = poseCompositor.RestPoses;
                savedLivePose = new List<(Transform, Vector3, Quaternion)>(restPoses.Count);
                for (int i = 0; i < restPoses.Count; i++)
                {
                    Transform tf = restPoses[i].bone;
                    if (tf != null)
                    {
                        savedLivePose.Add((tf, tf.localPosition, tf.localRotation));
                    }
                }
                poseCompositor.RestoreRestPoses();
            }

            try
            {
                if (animator == null)
                {
                    animator = avatarRoot.GetComponentInChildren<Animator>(true);
                }

                Transform rootTf = avatarRoot.transform;
                float rootY = rootTf.position.y;

                Transform hips = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.Hips, "Hips", "J_Bip_C_Hips", "mixamorig:Hips");
                Transform upperChest = ResolveHumanoidOrNamedBone(rootTf, animator, HumanBodyBones.UpperChest, "UpperChest", "J_Bip_C_UpperChest", "Chest", "J_Bip_C_Chest");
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

                // Prefer wing-safe skeletal height when eye/head bones are known and renderer bounds protrude excessively (wings/halos/fins)
                float skeletalHeight = measuredEyeHeight > 0.25f ? measuredEyeHeight + 0.165f : 0f;
                float boundsHeight = MeasureRendererBoundsHeight(avatarRoot, rootY);
                if (skeletalHeight > 0.30f)
                {
                    profile.detectedHeightMeters = (boundsHeight > 0.30f && boundsHeight <= skeletalHeight + 0.22f)
                        ? boundsHeight
                        : skeletalHeight;
                }
                else if (boundsHeight > 0.30f)
                {
                    profile.detectedHeightMeters = boundsHeight;
                }
                else if (hips != null)
                {
                    profile.detectedHeightMeters = Mathf.Max(0.4f, (hips.position.y - rootY) * 1.90f);
                }

                profile.chairForwardOffsetMeters = EstimateBackAccessoryChairClearance(avatarRoot, rootTf, upperChest ?? hips);
                profile.detectedArkit52Count = Arkit52BlendShapeRemapper.DetectArkit52Count(avatarRoot);
                V7CraftDetectionReport v7Craft = MiyukiMToonPolishUtility.DetectV7Craft(avatarRoot);
                profile.detectedV7FaceSdf = v7Craft.HasEmbeddedFaceSdf;
                profile.detectedV7Ilm = v7Craft.HasEmbeddedIlm;
                profile.detectedV7Color0 = v7Craft.HasPreAuthoredColor0;
                profile.detectedFullFaceUv = v7Craft.UsesFullFaceUv;
                AvatarStyleDetectionReport styleReport = AvatarStyleDetector.DetectRenderProfile(avatarRoot, AvatarRenderStyleMode.Auto);
                profile.recommendedRenderStyle = styleReport.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr
                    ? AvatarStyleProfileHelper.ModeSemiRealisticPbr
                    : AvatarStyleProfileHelper.ModeAnimeToon;

                return profile.Clamp();
            }
            finally
            {
                if (savedLivePose != null)
                {
                    for (int i = 0; i < savedLivePose.Count; i++)
                    {
                        var entry = savedLivePose[i];
                        if (entry.tf != null)
                        {
                            entry.tf.localPosition = entry.pos;
                            entry.tf.localRotation = entry.rot;
                        }
                    }
                }
            }
        }

        private static float EstimateBackAccessoryChairClearance(GameObject avatarRoot, Transform rootTf, Transform torsoAnchor)
        {
            if (avatarRoot == null || rootTf == null) return 0f;

            float torsoLocalZ = torsoAnchor != null ? rootTf.InverseTransformPoint(torsoAnchor.position).z : 0f;
            float maxBackProtrusion = 0f;

            // Check explicitly named wing/fin/jetpack/backpack bones or renderers extending behind the torso
            Transform[] allTransforms = avatarRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform tf = allTransforms[i];
                if (tf == null || tf == rootTf) continue;
                if (!HasBackAccessoryKeyword(tf.name)) continue;

                float backMeters = torsoLocalZ - rootTf.InverseTransformPoint(tf.position).z;
                if (backMeters > maxBackProtrusion) maxBackProtrusion = backMeters;
            }

            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled) continue;
                if (!HasBackAccessoryKeyword(r.gameObject.name)) continue;

                Bounds b = r.bounds;
                if (b.size.sqrMagnitude <= 1e-6f) continue;
                Vector3 localMin = rootTf.InverseTransformPoint(b.min);
                Vector3 localMax = rootTf.InverseTransformPoint(b.max);
                float minLocalZ = Mathf.Min(localMin.z, localMax.z);
                float backMeters = torsoLocalZ - minLocalZ;
                if (backMeters > maxBackProtrusion) maxBackProtrusion = backMeters;
            }

            if (maxBackProtrusion <= 0.16f) return 0f;
            return Mathf.Clamp((maxBackProtrusion - 0.14f) * 0.24f, 0.03f, 0.09f);
        }

        private static bool HasBackAccessoryKeyword(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("wing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("holo_fin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("jetpack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("backpack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("thruster", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("booster", StringComparison.OrdinalIgnoreCase) >= 0;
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
