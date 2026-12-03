using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public interface IMiyukiAvatarPoseHost
    {
        bool IsSeatedMode { get; }
        bool IsDesktopOverlayMode { get; }
        float RestHipsHeightMeters { get; }
        void EvaluateClipPoseImmediate(string clipName, float timeSec);
        void ResetOverlayFootPlantState();
        void SetSeatedMode(bool seated);
        void SetAsmrEyeGaze(float upWeight01, float convergenceDeg = 1.6f);
        void SetSeatedDrapeWeights(float sitChairWeight01, float leanDeskWeight01 = 0f);
        void ClearDanceFacialOverrides();
        void SyncSeatedStateToActivePresetPublic();
        Vector3 GetHipsWorldPosition();
        void ApplyCharacterSpaceAdditiveDelta(HumanBodyBones boneId, float pitchDeg, float yawDeg, float rollDeg);
        void RestoreRestPosesPublic();
        void SettleSpringBonesForPreviewPublic();
        bool CaptureCurrentDancePoseSnapshot(Dictionary<Transform, Quaternion> outBoneLocalRotations, out Vector3 outHipsLocalPosition);
        void BlendCurrentDancePoseFromSnapshot(
            Dictionary<Transform, Quaternion> fromBoneLocalRotations,
            Vector3 fromHipsLocalPosition,
            float normalizedWeight,
            bool clampOverlayRoot,
            float maxOverlayRootMeters);
        void ApplyOverlayFootPlanting(float dt);
        void EnsureDanceFeetAboveFloor(float clearanceMeters = 0.002f);
        void ApplyDanceHipsOffset(Vector3 hipsOffsetCharSpace);
        void ApplyDanceBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation);
        void ResetHumanoidNonFingerBonesToVrmaTPose();
        void ApplyVrmaHipsOffset(Vector3 hipsOffsetCharSpace);
        void ApplyVrmaBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation);
        void EvaluateBuiltInDanceClipAtTime(
            string routineId,
            float timeSeconds,
            bool clampOverlayRoot,
            float maxOverlayRootMeters);
        bool SampleActiveSpeechVisemesForDance(float dt, Dictionary<string, float> outWeights);
        void ApplyDanceFacialWeights(Dictionary<string, float> weights);
        void ApplyDanceVrmaLookAt(LookAtInput? lookAt);
    }

    public interface IMiyukiDanceWardrobeHost
    {
        void NotifyDanceModeChanged(bool active, bool isCrystalHoloStage);
    }

    public interface IMiyukiDanceActivityHost
    {
        void SetDanceModeActive(bool active);
        bool BlocksSeatedMusicGroove { get; }
    }
}
