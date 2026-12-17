using System.Collections.Generic;
using UniGLTF.SpringBoneJobs.Blittables;
using UnityEngine;
using UniVRM10;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Shared pose-freeze snapshot, SpringBone writeback toggle, and frozen-pose eye-gaze helper
    /// extracted from Desktop and Studio MiyukiUnityBridge.
    /// </summary>
    public static class BridgePoseFreezeHelper
    {
        public static void SetSpringBoneWritebackFrozen(Vrm10Instance vrmInstance, bool isVrmReady, bool frozen)
        {
            if (!isVrmReady || vrmInstance == null || vrmInstance.Runtime?.SpringBone == null) return;
            if (frozen)
            {
                vrmInstance.UpdateType = Vrm10Instance.UpdateTypes.LateUpdate;
            }
            vrmInstance.Runtime.SpringBone.SetModelLevel(
                vrmInstance.transform,
                new BlittableModelLevel(stopSpringBoneWriteback: frozen));
        }

        public static void RestoreFrozenBoneSnapshot(
            Dictionary<Transform, Quaternion> frozenRotations,
            Transform hipsBone,
            Vector3 frozenHipsLocalPosition)
        {
            if (frozenRotations != null)
            {
                foreach (var kvp in frozenRotations)
                {
                    if (kvp.Key != null) kvp.Key.localRotation = kvp.Value;
                }
            }
            if (hipsBone != null)
            {
                hipsBone.localPosition = frozenHipsLocalPosition;
            }
        }

        public static void ApplyFrozenEyeGazeOverlay(
            Transform rootTf,
            MiyukiIkController ikController,
            MiyukiAvatarPoseCompositor poseCompositor,
            Vrm10Instance vrmInstance,
            bool isVrmReady)
        {
            if (ikController == null || !ikController.ikActive || rootTf == null || poseCompositor == null) return;
            Vector3 desiredPos = ikController.targetTransform != null
                ? ikController.targetTransform.position
                : ikController.targetPosition;
            Vector3 headOrigin = poseCompositor.HeadBone != null
                ? poseCompositor.HeadBone.position
                : rootTf.position + Vector3.up * 1.45f;
            Vector3 worldDir = desiredPos - headOrigin;
            if (worldDir.sqrMagnitude <= 1e-4f) return;
            Vector3 localDir = Quaternion.Inverse(rootTf.rotation) * worldDir.normalized;
            if (localDir.z <= 0.01f) return;

            float yawDeg = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, -18f, 18f);
            float pitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, -14f, 14f);
            if (isVrmReady && vrmInstance != null && vrmInstance.Runtime?.LookAt != null)
            {
                vrmInstance.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;
                vrmInstance.Runtime.LookAt.SetYawPitchManually(yawDeg, pitchDeg);
            }
            else
            {
                if (poseCompositor.LeftEyeBone != null) poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.LeftEyeBone, -pitchDeg, yawDeg);
                if (poseCompositor.RightEyeBone != null) poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.RightEyeBone, -pitchDeg, yawDeg);
            }
        }
    }
}
