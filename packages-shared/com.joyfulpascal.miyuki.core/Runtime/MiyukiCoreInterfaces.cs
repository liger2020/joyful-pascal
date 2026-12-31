using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public interface IMiyukiClock
    {
        DateTime LocalNow { get; }
    }

    public interface IMiyukiUrpRig
    {
        void SetRenderStyleTonemappingOverride(ResolvedAvatarRenderProfile renderProfile);
    }

    public enum MiyukiFoleyKind
    {
        SleeveRustle = 0,
        Keystroke = 1,
        TeacupClink = 2,
        WardrobeShimmer = 3,
        RoomSwitchClick = 4
    }

    public enum CleanCaptureBackgroundMode
    {
        Studio = 0,
        ChromaGreen = 1,
        ChromaBlue = 2,
        TransparentAlpha = 3
    }

    public interface IMiyukiAvatarPoseHost
    {
        GameObject AvatarRootGameObject { get; }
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
        void ApplyDanceFootGrounding(float dt, bool isOverlayClamped, bool hasExplicitFootIk = false);
        void EnsureDanceFeetAboveFloor(float clearanceMeters = 0.002f);
        void ApplyDanceHipsOffset(Vector3 hipsOffsetCharSpace);
        void ApplyDanceBoneNormalizedRotation(HumanBodyBones boneId, Quaternion normalizedCharRotation);
        void ApplyVmdFootIk(in VmdEvaluatedPose vmdPose);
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

    public interface IMiyukiActivityBridgeHost : IMiyukiAvatarPoseHost
    {
        string CurrentEmotion { get; }
        bool IsSpeaking { get; }
        bool TryGetGestureDuration(string clipName, out float duration);
        void NotifySeatedActivityWristTransition();
        void ClearMicroExpressions();
        void SetMicroExpression(string expressionName, float weight01);
        void SetViseme(string vowel, float weight = 0.85f);
        void SetBlinkWeight(float weight01);
        void SetGesture(string gesture, float durationSec = 0f);
        void SetExpression(string emotion);
    }

    public interface IMiyukiWardrobeBridgeHost
    {
        GameObject AvatarRootGameObject { get; }
        MiyukiEnvironmentDirector EnvironmentDirector { get; }
        void TriggerWardrobeShimmerPulse(float durationSec);
        void RefreshDrapeAndBodyMorphs();
    }

    public sealed class LivePoseFrame
    {
        public Dictionary<HumanBodyBones, Quaternion> BoneLocalRotations = new Dictionary<HumanBodyBones, Quaternion>(56);
        public Vector3 HipsOffset;
        public float BlinkLeft;
        public float BlinkRight;
        public float Aa;
        public float Ih;
        public float Ou;
        public float Ee;
        public float Oh;
        public float Happy;
        public float Surprised;
        public float Relaxed;
        public long TimestampMs;
        public int SchemaVersion = 1;
        public bool LeftFootStance;
        public bool RightFootStance;
        public bool HasViewerHeadPose;
        public Vector3 ViewerHeadPosMeters;
        public Vector3 ViewerHeadEulerDeg;
        public float ViewerHeadConfidence;
        public Dictionary<string, float> ExpressionWeights;
        public Dictionary<string, float> Arkit52Weights;

        public static bool IsFingerBone(HumanBodyBones bone)
        {
            return bone >= HumanBodyBones.LeftThumbProximal && bone <= HumanBodyBones.RightLittleDistal;
        }

        public int FingerBoneCount
        {
            get
            {
                if (BoneLocalRotations == null || BoneLocalRotations.Count == 0) return 0;
                int count = 0;
                foreach (var kvp in BoneLocalRotations)
                {
                    if (IsFingerBone(kvp.Key)) count++;
                }
                return count;
            }
        }

        public bool HasFingerBones => FingerBoneCount > 0;
        public bool HasArkit52Weights => Arkit52Weights != null && Arkit52Weights.Count > 0;

        public void CopyExpressionsTo(Dictionary<string, float> target)
        {
            if (target == null) return;
            target.Clear();
            if (BlinkLeft > 0.001f) target["blinkLeft"] = Mathf.Clamp01(BlinkLeft);
            if (BlinkRight > 0.001f) target["blinkRight"] = Mathf.Clamp01(BlinkRight);
            if (Aa > 0.001f) target["aa"] = Mathf.Clamp01(Aa);
            if (Ih > 0.001f) target["ih"] = Mathf.Clamp01(Ih);
            if (Ou > 0.001f) target["ou"] = Mathf.Clamp01(Ou);
            if (Ee > 0.001f) target["ee"] = Mathf.Clamp01(Ee);
            if (Oh > 0.001f) target["oh"] = Mathf.Clamp01(Oh);
            if (Happy > 0.001f) target["happy"] = Mathf.Clamp01(Happy);
            if (Surprised > 0.001f) target["surprised"] = Mathf.Clamp01(Surprised);
            if (Relaxed > 0.001f) target["relaxed"] = Mathf.Clamp01(Relaxed);
            if (ExpressionWeights != null)
            {
                foreach (var kvp in ExpressionWeights)
                {
                    if (!string.IsNullOrEmpty(kvp.Key) && !float.IsNaN(kvp.Value) && !float.IsInfinity(kvp.Value))
                    {
                        target[kvp.Key] = Mathf.Clamp01(kvp.Value);
                    }
                }
            }
        }

        public void CopyArkit52WeightsTo(Dictionary<string, float> target)
        {
            if (target == null) return;
            target.Clear();
            if (Arkit52Weights == null || Arkit52Weights.Count == 0) return;
            foreach (var kvp in Arkit52Weights)
            {
                if (!string.IsNullOrEmpty(kvp.Key) && !float.IsNaN(kvp.Value) && !float.IsInfinity(kvp.Value))
                {
                    target[kvp.Key] = Mathf.Clamp01(kvp.Value);
                }
            }
        }
    }

    public interface ILivePoseOverrideProvider
    {
        bool IsLivePoseOverrideActive { get; }
        bool TrySampleLivePose(out LivePoseFrame frame);
    }

    /// <summary>
    /// Optional read-only normalized upper-body pose sampler implemented by <c>MiyukiUnityBridge</c>
    /// for Roadmap #18 (C7) Live Webcam Choreography Coach without modifying <see cref="IMiyukiAvatarPoseHost"/>.
    /// </summary>
    public interface IMiyukiReferencePoseSampler
    {
        bool TryCopyReferenceUpperBodyRotations(Dictionary<HumanBodyBones, Quaternion> dst);
    }
}
