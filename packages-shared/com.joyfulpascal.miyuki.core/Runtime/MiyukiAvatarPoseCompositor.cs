using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public struct MiyukiBoneRestPose
    {
        public Transform bone;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Quaternion initWorldRotation;
        public Vector3 restCharPosition;
    }

    public sealed class MiyukiRuntimeBoneTrack
    {
        public string humanoidBone;
        public Transform boneTransform;
        public float[] times;
        public Quaternion[] rotations;
        public Quaternion[] characterRotations;
        public Vector3[] localPositions;
        public bool isFingerBone;
        public bool isLimbBone;
    }

    public sealed class MiyukiRuntimeGestureClip
    {
        public string name;
        public float duration;
        public bool loop;
        public bool includesLowerBodyPose;
        public readonly List<MiyukiRuntimeBoneTrack> tracks = new List<MiyukiRuntimeBoneTrack>();
    }

    /// <summary>
    /// Owns rest-pose capture/restore, skeletal gesture cross-fade &amp; dynamics composition,
    /// seated desk arm IK, Option 1 Visible-Hands ASMR locking, dance/VRMA pose &amp; snapshot
    /// blending, overlay 2-bone foot planting, floor guard, and SpringBone colliders.
    /// </summary>
    public sealed class MiyukiAvatarPoseCompositor
    {
        public const float GestureCrossFadeSeconds = 0.28f;
        public const string TouchSpringColliderObjectName = "MiyukiTouchSpringCollider";

        private static readonly HumanBodyBones[] VrmaCoreHumanoidBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };

        private static readonly HumanBodyBones[] VrmaFingerHumanoidBones =
        {
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
        };

        private static readonly HumanBodyBones[] AllHumanBodyBones = (HumanBodyBones[])Enum.GetValues(typeof(HumanBodyBones));

        private readonly QuaternionSpringDamper _boneSpringDamper = new QuaternionSpringDamper();
        private readonly OrganicLayerEvaluator _organicEvaluator = new OrganicLayerEvaluator();
        private readonly MiyukiStageSpringColliderManager _springColliderManager = new MiyukiStageSpringColliderManager();
        private readonly MiyukiDanceFootGroundingSolver _footGroundingSolver = new MiyukiDanceFootGroundingSolver();

        private readonly List<MiyukiBoneRestPose> _restPoses = new List<MiyukiBoneRestPose>();
        private readonly Dictionary<Transform, MiyukiBoneRestPose> _restPoseByTransform = new Dictionary<Transform, MiyukiBoneRestPose>();
        private Dictionary<Transform, MiyukiBoneRestPose> _vrmaTPoseByTransform;
        private bool _vrmaTPoseCacheBuilt;
        private readonly Dictionary<HumanBodyBones, Transform> _humanBoneCache = new Dictionary<HumanBodyBones, Transform>(64);

        private readonly Dictionary<string, MiyukiRuntimeGestureClip> _gestureLookup =
            new Dictionary<string, MiyukiRuntimeGestureClip>(StringComparer.OrdinalIgnoreCase);
        private MiyukiRuntimeGestureClip _activeGestureClip;
        private MiyukiRuntimeGestureClip _previousGestureClip;
        private string _lastImmediateEvaluatedClipName;
        private float _gesturePlaybackTime;
        private float _previousPlaybackTime;
        private float _gestureBlendWeight = 1f;
        private float _elapsedDynamicsTime;

        private float _eyeYawDeg;
        private float _eyePitchDeg;
        private float _headYawDeg;
        private float _headPitchDeg;
        private float _chestYawDeg;
        private float _chestPitchDeg;

        private Transform _hipsBone;
        private Transform _spineBone;
        private Transform _chestBone;
        private Transform _leftUpperLegBone;
        private Transform _rightUpperLegBone;
        private Transform _leftLowerLegBone;
        private Transform _rightLowerLegBone;
        private Transform _leftFootBone;
        private Transform _rightFootBone;
        private Transform _leftToesBone;
        private Transform _rightToesBone;
        private Transform _leftShoulderBone;
        private Transform _rightShoulderBone;
        private Transform _leftUpperArmBone;
        private Transform _rightUpperArmBone;
        private Transform _leftLowerArmBone;
        private Transform _rightLowerArmBone;
        private Transform _leftHandBone;
        private Transform _rightHandBone;
        private Transform _upperChestBone;
        private Transform _neckBone;
        private Transform _headBone;
        private Transform _jawBone;
        private Transform _leftEyeBone;
        private Transform _rightEyeBone;
        private Transform _ahogeBone;

        private float _headpatDynamicsWeight;
        private float _postureEnergyMultiplier = 1.0f;
        private float _sleepyLeanBias01;
        private float _heartBowElapsed;
        private float _heartBowDuration;
        private bool _isHeartBowProceduralActive;
        private float _seatHeightOffsetMeters;
        private float _chairForwardOffsetMeters;
        private bool _hasCapturedClipArmTargets;
        private Vector3 _clipLeftWristTargetWorld;
        private Vector3 _clipRightWristTargetWorld;
        private Vector3 _clipLeftElbowPoleWorld;
        private Vector3 _clipRightElbowPoleWorld;
        private Quaternion _clipLeftHandRotWorld = Quaternion.identity;
        private Quaternion _clipRightHandRotWorld = Quaternion.identity;

        private readonly HashSet<Transform> _gestureTrackTransformsScratch = new HashSet<Transform>();
        private readonly Dictionary<string, Quaternion> _skelLocalRotScratch = new Dictionary<string, Quaternion>(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector3> _skelLocalPosScratch = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        private readonly MirroredPairScratch[] _mirrorPairScratch = new MirroredPairScratch[32];
        private readonly MirroredCenterScratch[] _mirrorCenterScratch = new MirroredCenterScratch[12];
        private MiyukiAvatarContext _context;

        private struct MirroredPairScratch
        {
            public Transform leftTf;
            public Transform rightTf;
            public MiyukiBoneRestPose leftBase;
            public MiyukiBoneRestPose rightBase;
            public Quaternion leftCharDelta;
            public Quaternion rightCharDelta;
        }

        private struct MirroredCenterScratch
        {
            public Transform tf;
            public MiyukiBoneRestPose basePose;
            public Quaternion charDelta;
        }

        public MiyukiAvatarContext AvatarContext => _context;
        public void BindContext(MiyukiAvatarContext context) => _context = context;

        public Transform HipsBone { get => _hipsBone; set => _hipsBone = value; }
        public Transform HeadBone => _headBone;
        public Transform NeckBone => _neckBone;
        public Transform UpperChestBone => _upperChestBone;
        public Transform JawBone => _jawBone;
        public Transform LeftEyeBone { get => _leftEyeBone; set => _leftEyeBone = value; }
        public Transform RightEyeBone { get => _rightEyeBone; set => _rightEyeBone = value; }
        public Transform LeftFootBone => _leftFootBone;
        public Transform RightFootBone => _rightFootBone;
        public Transform LeftToesBone => _leftToesBone;
        public Transform RightToesBone => _rightToesBone;
        public float RestFootMinLocalY => _footGroundingSolver.RestFootMinLocalY;
        public bool IsLeftFootPlanted => _footGroundingSolver.IsLeftFootPlanted;
        public bool IsRightFootPlanted => _footGroundingSolver.IsRightFootPlanted;
        public float LeftFootLockWeight => _footGroundingSolver.LeftFootLockWeight;
        public float RightFootLockWeight => _footGroundingSolver.RightFootLockWeight;
        public bool LastAppliedVmdLeftFootIkActive => _footGroundingSolver.LastAppliedVmdLeftFootIkActive;
        public bool LastAppliedVmdRightFootIkActive => _footGroundingSolver.LastAppliedVmdRightFootIkActive;
        public bool LastAppliedVmdLeftToeIkActive => _footGroundingSolver.LastAppliedVmdLeftToeIkActive;
        public bool LastAppliedVmdRightToeIkActive => _footGroundingSolver.LastAppliedVmdRightToeIkActive;
        public int TurnSafeColliderGroupCount => _springColliderManager.TurnSafeColliderGroupCount;
        public float CurrentHairTurnDamping01 => _springColliderManager.CurrentHairTurnDamping01;
        public bool DeskChairCollidersEnabled
        {
            get => _springColliderManager.DeskChairCollidersEnabled;
            set => _springColliderManager.DeskChairCollidersEnabled = value;
        }
        public int StageColliderGroupCount => _springColliderManager.StageColliderGroupCount;
        public Transform DeskSpringColliderTransform => _springColliderManager.DeskSpringColliderTransform;
        public Transform DeskTopPlaneColliderTransform => _springColliderManager.DeskTopPlaneColliderTransform;
        public Transform ChairBackSpringColliderTransform => _springColliderManager.ChairBackSpringColliderTransform;
        public Transform ChairSeatSpringColliderTransform => _springColliderManager.ChairSeatSpringColliderTransform;
        public Transform ChairArmrestsSpringColliderTransform => _springColliderManager.ChairArmrestsSpringColliderTransform;
        public float CurrentFootScaleRatio(Transform rootTf) => _footGroundingSolver.CurrentFootScaleRatio(rootTf);
        public float SeatHeightOffsetMeters => _seatHeightOffsetMeters;
        public float ChairForwardOffsetMeters => _chairForwardOffsetMeters;

        public void SetSeatHeightOffsetMeters(float offsetMeters)
        {
            float clamped = (!float.IsNaN(offsetMeters) && !float.IsInfinity(offsetMeters))
                ? Mathf.Clamp(offsetMeters, AvatarCalibrationProfile.MinSeatHeightOffsetMeters, AvatarCalibrationProfile.MaxSeatHeightOffsetMeters)
                : 0f;
            _seatHeightOffsetMeters = clamped;
        }

        public void SetChairForwardOffsetMeters(float offsetMeters)
        {
            float clamped = (!float.IsNaN(offsetMeters) && !float.IsInfinity(offsetMeters))
                ? Mathf.Clamp(offsetMeters, AvatarCalibrationProfile.MinChairForwardOffsetMeters, AvatarCalibrationProfile.MaxChairForwardOffsetMeters)
                : 0f;
            _chairForwardOffsetMeters = clamped;
        }

        private Vector3 ApplySeatedCalibrationToHipsPosition(Vector3 targetPos, bool isSeatedMode, string clipName)
        {
            if (!isSeatedMode) return targetPos;
            if (Mathf.Abs(_seatHeightOffsetMeters) <= 1e-5f && Mathf.Abs(_chairForwardOffsetMeters) <= 1e-5f) return targetPos;
            if (!string.IsNullOrEmpty(clipName) &&
                string.Equals(clipName, "StandUp_Wave_And_Sit", StringComparison.OrdinalIgnoreCase))
            {
                return targetPos;
            }

            float targetY = targetPos.y + _seatHeightOffsetMeters;
            if (targetPos.y > 0.25f)
            {
                targetY = Mathf.Max(0.20f, targetY);
            }
            return new Vector3(targetPos.x, targetY, targetPos.z + _chairForwardOffsetMeters);
        }

        public float RestHipsHeightMeters =>
            (_hipsBone != null && _restPoseByTransform.TryGetValue(_hipsBone, out MiyukiBoneRestPose hp))
                ? Mathf.Max(0.45f, hp.localPosition.y)
                : 0.944f;
        public IReadOnlyList<MiyukiBoneRestPose> RestPoses => _restPoses;
        public int RestPoseCount => _restPoses.Count;
        public float ElapsedDynamicsTime => _elapsedDynamicsTime;
        public float HeadpatDynamicsWeight => _headpatDynamicsWeight;
        public float GestureBlendProgress => _gestureBlendWeight;
        public float GestureBlendWeightEased => EvaluateQuinticEase01(_gestureBlendWeight);
        public bool HasCapturedClipArmTargets => _hasCapturedClipArmTargets;
        public bool IsVrmaTPoseCacheBuilt => _vrmaTPoseCacheBuilt;
        public int GestureLookupCount => _gestureLookup.Count;
        public string ActiveGestureClipName => _activeGestureClip?.name;
        public bool IsAsmrHeadRestPoseActive =>
            string.Equals(_activeGestureClip?.name, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(_lastImmediateEvaluatedClipName, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
        public bool ActiveClipIncludesLowerBodyPose => _activeGestureClip != null && _activeGestureClip.includesLowerBodyPose;

        /// <summary>
        /// Feature #17 (C6): Optional chest breathing entrainment rate override (Hz).
        /// Values &lt;= 0 restore legacy 1.76 rad/s breathing; resting ASMR limbs stay 100% locked.
        /// </summary>
        public float SleepBreathRateHzOverride
        {
            get => _organicEvaluator.BreathRateHzOverride;
            set => _organicEvaluator.BreathRateHzOverride = value;
        }

        public void SetSleepBreathRateHz(float hz)
        {
            _organicEvaluator.BreathRateHzOverride = hz;
        }

        public bool TryGetRestPose(Transform tf, out MiyukiBoneRestPose pose)
        {
            if (tf != null && _restPoseByTransform.TryGetValue(tf, out pose))
            {
                return true;
            }
            pose = default;
            return false;
        }

        public bool TryGetBasePose(Transform tf, bool useVrmaTPoseBasis, out MiyukiBoneRestPose pose)
        {
            if (useVrmaTPoseBasis && _vrmaTPoseByTransform != null && tf != null && _vrmaTPoseByTransform.TryGetValue(tf, out pose))
            {
                return true;
            }
            if (tf != null && _restPoseByTransform.TryGetValue(tf, out pose))
            {
                return true;
            }
            pose = default;
            return false;
        }

        public void InvalidateTPoseCache()
        {
            _vrmaTPoseByTransform?.Clear();
            _vrmaTPoseCacheBuilt = false;
        }

        public void ResetDynamics()
        {
            _boneSpringDamper.Reset();
            _organicEvaluator.Reset();
        }

        public void ResetActiveClipState()
        {
            _activeGestureClip = null;
            _previousGestureClip = null;
            _lastImmediateEvaluatedClipName = null;
            _gesturePlaybackTime = 0f;
            _previousPlaybackTime = 0f;
            _gestureBlendWeight = 1f;
        }

        public static float EvaluateQuinticEase01(float u)
        {
            float c = Mathf.Clamp01(u);
            return c * c * c * (c * (c * 6f - 15f) + 10f);
        }

        public static bool IsFingerBoneName(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            return boneName.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsLimbBoneName(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            return boneName.IndexOf("Shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   boneName.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool TryMapVrmBoneToUnity(string vrmBoneName, out HumanBodyBones unityBone)
        {
            if (string.Equals(vrmBoneName, "leftThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.LeftThumbProximal;
                return true;
            }
            if (string.Equals(vrmBoneName, "leftThumbProximal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.LeftThumbIntermediate;
                return true;
            }
            if (string.Equals(vrmBoneName, "rightThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.RightThumbProximal;
                return true;
            }
            if (string.Equals(vrmBoneName, "rightThumbProximal", StringComparison.OrdinalIgnoreCase))
            {
                unityBone = HumanBodyBones.RightThumbIntermediate;
                return true;
            }
            return Enum.TryParse(vrmBoneName, true, out unityBone);
        }

        public static Transform FindDescendantRecursive(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName)) return null;
            if (string.Equals(parent.name, targetName, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindDescendantRecursive(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        public Transform ResolveBoneByHumanoidName(
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance,
            string humanoidBone)
        {
            if (string.IsNullOrEmpty(humanoidBone)) return null;

            if (!TryMapVrmBoneToUnity(humanoidBone, out HumanBodyBones unityBone))
            {
                return FindDescendantRecursive(rootTf, humanoidBone);
            }

            if (characterAnimator != null && characterAnimator.isHuman)
            {
                Transform t = characterAnimator.GetBoneTransform(unityBone);
                if (t != null) return t;
            }

            if (vrmInstance != null && vrmInstance.TryGetBoneTransform(unityBone, out Transform vrmBone))
            {
                return vrmBone;
            }

            Transform fallback = GetBoundFallbackBone(unityBone);
            if (fallback != null)
            {
                return fallback;
            }

            return FindDescendantRecursive(rootTf, humanoidBone);
        }

        public void RebindHumanoidBoneReferences(
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance,
            MiyukiIkController ikController)
        {
            if (rootTf == null) return;

            Transform FindBone(string vrmBoneName, string jbipFallback)
            {
                if (Enum.TryParse<HumanBodyBones>(vrmBoneName, true, out HumanBodyBones unityBone))
                {
                    if (characterAnimator != null && characterAnimator.isHuman)
                    {
                        Transform animBone = characterAnimator.GetBoneTransform(unityBone);
                        if (animBone != null) return animBone;
                    }

                    if (vrmInstance != null && vrmInstance.TryGetBoneTransform(unityBone, out Transform vrmBone))
                    {
                        return vrmBone;
                    }
                }

                return FindDescendantRecursive(rootTf, jbipFallback) ?? FindDescendantRecursive(rootTf, vrmBoneName);
            }

            Transform resolvedHips = FindBone("Hips", "J_Bip_C_Hips");
            if (resolvedHips != null) _hipsBone = resolvedHips;
            _spineBone = FindBone("Spine", "J_Bip_C_Spine");
            _chestBone = FindBone("Chest", "J_Bip_C_Chest");
            _leftUpperLegBone = FindBone("LeftUpperLeg", "J_Bip_L_UpperLeg");
            _rightUpperLegBone = FindBone("RightUpperLeg", "J_Bip_R_UpperLeg");
            _leftLowerLegBone = FindBone("LeftLowerLeg", "J_Bip_L_LowerLeg");
            _rightLowerLegBone = FindBone("RightLowerLeg", "J_Bip_R_LowerLeg");
            _leftFootBone = FindBone("LeftFoot", "J_Bip_L_Foot");
            _rightFootBone = FindBone("RightFoot", "J_Bip_R_Foot");
            _leftToesBone = FindBone("LeftToes", "J_Bip_L_Toes");
            _rightToesBone = FindBone("RightToes", "J_Bip_R_Toes");
            _leftShoulderBone = FindBone("LeftShoulder", "J_Bip_L_Shoulder");
            _rightShoulderBone = FindBone("RightShoulder", "J_Bip_R_Shoulder");
            _leftUpperArmBone = FindBone("LeftUpperArm", "J_Bip_L_UpperArm");
            _rightUpperArmBone = FindBone("RightUpperArm", "J_Bip_R_UpperArm");
            _leftLowerArmBone = FindBone("LeftLowerArm", "J_Bip_L_LowerArm");
            _rightLowerArmBone = FindBone("RightLowerArm", "J_Bip_R_LowerArm");
            _leftHandBone = FindBone("LeftHand", "J_Bip_L_Hand");
            _rightHandBone = FindBone("RightHand", "J_Bip_R_Hand");
            _upperChestBone = FindBone("UpperChest", "J_Bip_C_UpperChest");
            _neckBone = FindBone("Neck", "J_Bip_C_Neck");
            _headBone = FindBone("Head", "J_Bip_C_Head");
            _jawBone = FindBone("Jaw", "J_Bip_C_Jaw");
            _leftEyeBone = FindBone("LeftEye", "J_Adj_L_FaceEye");
            _rightEyeBone = FindBone("RightEye", "J_Adj_R_FaceEye");
            _ahogeBone = FindDescendantRecursive(rootTf, "J_Sec_Ahoge1");
            ikController?.ConfigureArmIk(_leftUpperArmBone, _leftLowerArmBone, _leftHandBone, _rightUpperArmBone, _rightLowerArmBone, _rightHandBone);
        }

        public void BuildGestureLookup(IReadOnlyList<MiyukiRuntimeGestureClip> runtimeClips)
        {
            _gestureLookup.Clear();
            if (runtimeClips == null) return;
            for (int i = 0; i < runtimeClips.Count; i++)
            {
                MiyukiRuntimeGestureClip clip = runtimeClips[i];
                if (clip != null && !string.IsNullOrWhiteSpace(clip.name) && !_gestureLookup.ContainsKey(clip.name))
                {
                    _gestureLookup[clip.name] = clip;
                }
            }
        }

        public bool HasGestureClip(string clipName)
        {
            return !string.IsNullOrWhiteSpace(clipName) && _gestureLookup.ContainsKey(clipName.Trim());
        }

        public bool TryGetGestureClip(string clipName, out MiyukiRuntimeGestureClip clip)
        {
            if (!string.IsNullOrWhiteSpace(clipName) &&
                _gestureLookup.TryGetValue(clipName.Trim(), out MiyukiRuntimeGestureClip found) &&
                found != null)
            {
                clip = found;
                return true;
            }
            clip = null;
            return false;
        }

        public bool TryGetGestureDuration(string clipName, out float duration)
        {
            if (!string.IsNullOrWhiteSpace(clipName) &&
                _gestureLookup.TryGetValue(clipName.Trim(), out MiyukiRuntimeGestureClip clip) &&
                clip != null)
            {
                duration = clip.duration;
                return true;
            }
            duration = 0f;
            return false;
        }

        public void CaptureRestPoses(
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance,
            IReadOnlyList<Transform> extraGestureTrackTransforms = null)
        {
            _restPoses.Clear();
            _restPoseByTransform.Clear();
            _vrmaTPoseByTransform?.Clear();
            _vrmaTPoseCacheBuilt = false;
            _springColliderManager.ClearSpringBoneInitPoses();
            _footGroundingSolver.SetRestRootScaleY(rootTf);
            if (rootTf == null) return;

            _gestureTrackTransformsScratch.Clear();
            if (extraGestureTrackTransforms != null)
            {
                for (int i = 0; i < extraGestureTrackTransforms.Count; i++)
                {
                    Transform tf = extraGestureTrackTransforms[i];
                    if (tf != null) _gestureTrackTransformsScratch.Add(tf);
                }
            }
            foreach (var kvp in _gestureLookup)
            {
                MiyukiRuntimeGestureClip clip = kvp.Value;
                if (clip?.tracks == null) continue;
                for (int t = 0; t < clip.tracks.Count; t++)
                {
                    Transform tf = clip.tracks[t]?.boneTransform;
                    if (tf != null) _gestureTrackTransformsScratch.Add(tf);
                }
            }

            Quaternion invRootRot = Quaternion.Inverse(rootTf.rotation);
            Transform[] allTransforms = rootTf.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform tf = allTransforms[i];
                if (tf == null || tf == rootTf) continue;
                if (tf.name.StartsWith("J_Sec_", StringComparison.OrdinalIgnoreCase))
                {
                    _springColliderManager.RecordSpringBoneInitPose(tf, tf.localRotation);
                    continue;
                }
                if (string.Equals(tf.name, TouchSpringColliderObjectName, StringComparison.OrdinalIgnoreCase)) continue;
                if (ModularWardrobeLayerManager.IsInsideModularLayerSubtree(tf, rootTf)) continue;
                if (tf.GetComponent<SkinnedMeshRenderer>() != null) continue;

                // Restrict rest-pose capture/restore to the _hipsBone skeletal subtree plus any explicit
                // gesture clip targets (and facial eye/jaw/head extras if outside hips).
                bool inCaptureScope =
                    (_hipsBone != null && IsTransformInSubtree(tf, _hipsBone, rootTf)) ||
                    _gestureTrackTransformsScratch.Contains(tf) ||
                    tf == _headBone || tf == _neckBone || tf == _jawBone ||
                    tf == _leftEyeBone || tf == _rightEyeBone || tf == _ahogeBone;
                if (!inCaptureScope) continue;

                var pose = new MiyukiBoneRestPose
                {
                    bone = tf,
                    localPosition = tf.localPosition,
                    localRotation = tf.localRotation,
                    initWorldRotation = invRootRot * tf.rotation,
                    restCharPosition = rootTf.InverseTransformPoint(tf.position)
                };
                _restPoses.Add(pose);
                _restPoseByTransform[tf] = pose;
            }

            _humanBoneCache.Clear();
            float footMinY = float.MaxValue;
            float toeMinY = float.MaxValue;
            for (int i = 0; i < AllHumanBodyBones.Length; i++)
            {
                HumanBodyBones hb = AllHumanBodyBones[i];
                if (hb == HumanBodyBones.LastBone) continue;
                Transform bt = null;
                if (characterAnimator != null && characterAnimator.isHuman)
                {
                    bt = characterAnimator.GetBoneTransform(hb);
                }
                if (bt == null && vrmInstance != null)
                {
                    vrmInstance.TryGetBoneTransform(hb, out bt);
                }
                if (bt == null && (characterAnimator == null || !characterAnimator.isHuman) && vrmInstance == null)
                {
                    bt = GetBoundFallbackBone(hb);
                }
                if (bt != null)
                {
                    _humanBoneCache[hb] = bt;
                    if (hb == HumanBodyBones.LeftFoot || hb == HumanBodyBones.RightFoot)
                    {
                        float relY = bt.position.y - rootTf.position.y;
                        if (relY < footMinY) footMinY = relY;
                    }
                    else if (hb == HumanBodyBones.LeftToes || hb == HumanBodyBones.RightToes)
                    {
                        float relY = bt.position.y - rootTf.position.y;
                        if (relY < toeMinY) toeMinY = relY;
                    }
                }
            }
            _footGroundingSolver.CaptureRestFootGeometry(
                rootTf,
                footMinY,
                toeMinY,
                GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg, characterAnimator, vrmInstance),
                GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg, characterAnimator, vrmInstance),
                GetHumanoidBoneTransform(HumanBodyBones.LeftFoot, characterAnimator, vrmInstance),
                GetHumanoidBoneTransform(HumanBodyBones.LeftToes, characterAnimator, vrmInstance),
                GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg, characterAnimator, vrmInstance),
                GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg, characterAnimator, vrmInstance),
                GetHumanoidBoneTransform(HumanBodyBones.RightFoot, characterAnimator, vrmInstance),
                GetHumanoidBoneTransform(HumanBodyBones.RightToes, characterAnimator, vrmInstance));
        }

        private static bool IsTransformInSubtree(Transform candidate, Transform subtreeRoot, Transform stopAt)
        {
            Transform cur = candidate;
            while (cur != null)
            {
                if (cur == subtreeRoot) return true;
                if (cur == stopAt) break;
                cur = cur.parent;
            }
            return false;
        }

        public void RestoreRestPoses()
        {
            for (int i = 0; i < _restPoses.Count; i++)
            {
                MiyukiBoneRestPose p = _restPoses[i];
                if (p.bone != null)
                {
                    p.bone.localPosition = p.localPosition;
                    p.bone.localRotation = p.localRotation;
                }
            }
        }

        public Transform GetHumanoidBoneTransform(
            HumanBodyBones boneId,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            if (boneId == HumanBodyBones.LastBone) return null;
            if (_humanBoneCache.TryGetValue(boneId, out Transform cached) && cached != null)
            {
                return cached;
            }
            Transform found = null;
            if (characterAnimator != null && characterAnimator.isHuman)
            {
                found = characterAnimator.GetBoneTransform(boneId);
            }
            if (found == null && vrmInstance != null)
            {
                vrmInstance.TryGetBoneTransform(boneId, out found);
            }
            if (found == null)
            {
                found = GetBoundFallbackBone(boneId);
            }
            if (found != null)
            {
                _humanBoneCache[boneId] = found;
            }
            return found;
        }

        private Transform GetBoundFallbackBone(HumanBodyBones boneId)
        {
            return boneId switch
            {
                HumanBodyBones.Hips => _hipsBone,
                HumanBodyBones.Spine => _spineBone,
                HumanBodyBones.Chest => _chestBone,
                HumanBodyBones.UpperChest => _upperChestBone,
                HumanBodyBones.Neck => _neckBone,
                HumanBodyBones.Head => _headBone,
                HumanBodyBones.Jaw => _jawBone,
                HumanBodyBones.LeftEye => _leftEyeBone,
                HumanBodyBones.RightEye => _rightEyeBone,
                HumanBodyBones.LeftUpperLeg => _leftUpperLegBone,
                HumanBodyBones.RightUpperLeg => _rightUpperLegBone,
                HumanBodyBones.LeftLowerLeg => _leftLowerLegBone,
                HumanBodyBones.RightLowerLeg => _rightLowerLegBone,
                HumanBodyBones.LeftFoot => _leftFootBone,
                HumanBodyBones.RightFoot => _rightFootBone,
                HumanBodyBones.LeftToes => _leftToesBone,
                HumanBodyBones.RightToes => _rightToesBone,
                HumanBodyBones.LeftShoulder => _leftShoulderBone,
                HumanBodyBones.RightShoulder => _rightShoulderBone,
                HumanBodyBones.LeftUpperArm => _leftUpperArmBone,
                HumanBodyBones.RightUpperArm => _rightUpperArmBone,
                HumanBodyBones.LeftLowerArm => _leftLowerArmBone,
                HumanBodyBones.RightLowerArm => _rightLowerArmBone,
                HumanBodyBones.LeftHand => _leftHandBone,
                HumanBodyBones.RightHand => _rightHandBone,
                _ => null
            };
        }

        public float PostureEnergyMultiplier => _postureEnergyMultiplier;
        public float SleepyLeanBias01 => _sleepyLeanBias01;
        public bool IsHeartBowProceduralActive => _isHeartBowProceduralActive;

        public void SetMoodAndRoutinePostureBias(float postureEnergyMultiplier, float sleepyLean01)
        {
            float safeEnergy = (!float.IsNaN(postureEnergyMultiplier) && !float.IsInfinity(postureEnergyMultiplier))
                ? Mathf.Clamp(postureEnergyMultiplier, CircadianRoutineSchedule.MinPostureEnergyMultiplier, CircadianRoutineSchedule.MaxPostureEnergyMultiplier)
                : 1.0f;
            float safeLean = (!float.IsNaN(sleepyLean01) && !float.IsInfinity(sleepyLean01))
                ? Mathf.Clamp01(sleepyLean01)
                : 0f;
            _postureEnergyMultiplier = safeEnergy;
            _sleepyLeanBias01 = safeLean;
        }

        public void TriggerHeartBowProcedural(float durationSec = 2.8f)
        {
            _heartBowDuration = Mathf.Clamp(durationSec, 1.2f, 5.0f);
            _heartBowElapsed = 0f;
            _isHeartBowProceduralActive = true;
        }

        public void ClearHeartBowProcedural()
        {
            _isHeartBowProceduralActive = false;
            _heartBowElapsed = 0f;
            _heartBowDuration = 0f;
        }

        public void ActivateGestureClip(string gestureName, bool isSeatedMode, bool crossFade)
        {
            string targetName = gestureName;
            if (string.Equals(targetName, "HeartBow", StringComparison.OrdinalIgnoreCase) &&
                !_gestureLookup.ContainsKey("HeartBow"))
            {
                TriggerHeartBowProcedural(2.8f);
                targetName = isSeatedMode ? "Seated_Idle_Breathe" : (_gestureLookup.ContainsKey("Bow") ? "Bow" : "Idle");
            }
            else if (!string.Equals(targetName, "HeartBow", StringComparison.OrdinalIgnoreCase))
            {
                ClearHeartBowProcedural();
            }
            if (isSeatedMode && string.Equals(targetName, "Idle", StringComparison.OrdinalIgnoreCase) &&
                _gestureLookup.ContainsKey("Seated_Idle_Breathe"))
            {
                targetName = "Seated_Idle_Breathe";
            }

            if (string.IsNullOrEmpty(targetName) || !_gestureLookup.TryGetValue(targetName, out MiyukiRuntimeGestureClip nextClip))
            {
                if (isSeatedMode && _gestureLookup.TryGetValue("Seated_Idle_Breathe", out MiyukiRuntimeGestureClip seatedIdle))
                {
                    nextClip = seatedIdle;
                }
                else
                {
                    _gestureLookup.TryGetValue("Idle", out nextClip);
                }
            }

            if (nextClip == null) return;
            if (_activeGestureClip == nextClip && _gestureBlendWeight >= 0.99f) return;

            if (crossFade && _activeGestureClip != null)
            {
                _previousGestureClip = _activeGestureClip;
                _previousPlaybackTime = _gesturePlaybackTime;
                _gestureBlendWeight = 0f;
            }
            else
            {
                _previousGestureClip = null;
                _gestureBlendWeight = 1f;
            }

            _activeGestureClip = nextClip;
            _lastImmediateEvaluatedClipName = null;
            _gesturePlaybackTime = 0f;
        }

        public void EvaluateGesturePose(
            float dt,
            Transform rootTf,
            string currentLiveliness,
            bool isSeatedMode,
            bool isSpeaking,
            bool isListening,
            float listeningIntensity,
            bool isThinking,
            bool isHeadpatStroking,
            Vector2 headpatStrokeDelta,
            Vector2 windowDragVelocityPxPerSec)
        {
            _elapsedDynamicsTime += dt;

            if (_activeGestureClip == null || _activeGestureClip.tracks == null || _activeGestureClip.tracks.Count == 0)
            {
                _hasCapturedClipArmTargets = false;
                return;
            }

            InteractionLivelinessProfile liveliness = InteractionLivelinessProfile.ForPreset(currentLiveliness);
            _organicEvaluator.StepInputs(
                dt,
                isSpeaking,
                isListening,
                listeningIntensity,
                isThinking,
                isHeadpatStroking,
                headpatStrokeDelta,
                windowDragVelocityPxPerSec);

            _gesturePlaybackTime = AdvanceClipTime(_activeGestureClip, _gesturePlaybackTime, dt);
            if (_previousGestureClip != null && _gestureBlendWeight < 1f)
            {
                _previousPlaybackTime = AdvanceClipTime(_previousGestureClip, _previousPlaybackTime, dt);
                _gestureBlendWeight = Mathf.MoveTowards(_gestureBlendWeight, 1f, dt / GestureCrossFadeSeconds);
            }
            else
            {
                _gestureBlendWeight = 1f;
            }

            bool isNeutralGesture = string.Equals(_activeGestureClip.name, "Idle", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(_activeGestureClip.name, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase);
            bool isAsmrHeadRest = string.Equals(_activeGestureClip.name, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
            bool isSeatedDeskClip =
                isAsmrHeadRest ||
                string.Equals(_activeGestureClip.name, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activeGestureClip.name, "Seated_Typing_CAD", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activeGestureClip.name, "Seated_Chat_Listen", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_activeGestureClip.name, "Seated_Sip_Tea", StringComparison.OrdinalIgnoreCase);
            float idleScale = isAsmrHeadRest
                ? liveliness.IdleAmplitude * 0.25f
                : liveliness.IdleAmplitude * _postureEnergyMultiplier;
            float speechScale = isAsmrHeadRest
                ? liveliness.SpeechBeatScale * 0.15f
                : liveliness.SpeechBeatScale * Mathf.Lerp(0.88f, 1.08f, Mathf.InverseLerp(0.75f, 1.15f, _postureEnergyMultiplier));
            if (isAsmrHeadRest && _isHeartBowProceduralActive)
            {
                ClearHeartBowProcedural();
            }
            float heartBowWeight = 0f;
            if (_isHeartBowProceduralActive && !isAsmrHeadRest)
            {
                _heartBowElapsed += Mathf.Max(0f, dt);
                if (_heartBowElapsed >= _heartBowDuration)
                {
                    ClearHeartBowProcedural();
                }
                else
                {
                    float u = Mathf.Clamp01(_heartBowElapsed / Mathf.Max(0.1f, _heartBowDuration));
                    heartBowWeight = Mathf.Sin(u * Mathf.PI);
                }
            }
            bool blending = _previousGestureClip != null && _gestureBlendWeight < 1f;
            float easedBlend = blending ? EvaluateQuinticEase01(_gestureBlendWeight) : 1f;
            float baseSpringTime = 0.065f / Mathf.Max(0.5f, liveliness.SpringOmegaScale);

            List<MiyukiRuntimeBoneTrack> tracks = _activeGestureClip.tracks;

            // Pass 1: Evaluate pure blended clip pose first so world-space wrist pin targets exclude OrganicLayerEvaluator spine breathing deltas
            for (int i = 0; i < tracks.Count; i++)
            {
                MiyukiRuntimeBoneTrack activeTrack = tracks[i];
                if (activeTrack == null || activeTrack.boneTransform == null) continue;

                Quaternion targetRot = SampleTrackRotation(activeTrack, _gesturePlaybackTime);
                if (blending)
                {
                    MiyukiRuntimeBoneTrack prevTrack = FindTrack(_previousGestureClip, activeTrack.humanoidBone, i);
                    if (prevTrack != null)
                    {
                        Quaternion prevRot = SampleTrackRotation(prevTrack, _previousPlaybackTime);
                        targetRot = Quaternion.Slerp(prevRot, targetRot, easedBlend);
                    }
                }

                if (activeTrack.localPositions != null && activeTrack.localPositions.Length > 0)
                {
                    Vector3 targetPos = SampleTrackPosition(activeTrack, _gesturePlaybackTime);
                    if (blending)
                    {
                        MiyukiRuntimeBoneTrack prevTrack = FindTrack(_previousGestureClip, activeTrack.humanoidBone, i);
                        if (prevTrack != null && prevTrack.localPositions != null && prevTrack.localPositions.Length > 0)
                        {
                            Vector3 prevPos = SampleTrackPosition(prevTrack, _previousPlaybackTime);
                            targetPos = Vector3.Lerp(prevPos, targetPos, easedBlend);
                        }
                    }
                    if (activeTrack.boneTransform == _hipsBone)
                    {
                        targetPos = ApplySeatedCalibrationToHipsPosition(targetPos, isSeatedMode, _activeGestureClip?.name);
                    }
                    activeTrack.boneTransform.localPosition = targetPos;
                }

                activeTrack.boneTransform.localRotation = targetRot;
            }

            if (isSeatedMode && isSeatedDeskClip && _leftHandBone != null && _rightHandBone != null && rootTf != null)
            {
                _hasCapturedClipArmTargets = true;
                _clipLeftWristTargetWorld = _leftHandBone.position;
                _clipRightWristTargetWorld = _rightHandBone.position;
                _clipLeftHandRotWorld = _leftHandBone.rotation;
                _clipRightHandRotWorld = _rightHandBone.rotation;
                _clipLeftElbowPoleWorld = _leftLowerArmBone != null ? _leftLowerArmBone.position : rootTf.TransformPoint(new Vector3(-0.30f, 0.74f, 0.04f));
                _clipRightElbowPoleWorld = _rightLowerArmBone != null ? _rightLowerArmBone.position : rootTf.TransformPoint(new Vector3(0.30f, 0.74f, 0.04f));
            }
            else
            {
                _hasCapturedClipArmTargets = false;
            }

            // Pass 2: Layer OrganicLayerEvaluator deltas & QuaternionSpringDamper
            for (int i = 0; i < tracks.Count; i++)
            {
                MiyukiRuntimeBoneTrack activeTrack = tracks[i];
                if (activeTrack == null || activeTrack.boneTransform == null) continue;

                Quaternion targetRot = activeTrack.boneTransform.localRotation;

                // Option 1 Visible-Hands ASMR & seated desk clips: lock resting arms/hands against additive sway
                bool lockRestingLimb = (isAsmrHeadRest || isSeatedDeskClip) && activeTrack.isLimbBone;
                Vector3 additiveRad = lockRestingLimb
                    ? Vector3.zero
                    : _organicEvaluator.EvaluateAdditiveEulerRad(
                        activeTrack.humanoidBone,
                        _elapsedDynamicsTime,
                        idleScale,
                        speechScale,
                        isNeutralGesture);

                if (!isAsmrHeadRest && isNeutralGesture && _sleepyLeanBias01 > 0.002f)
                {
                    if (string.Equals(activeTrack.humanoidBone, "Spine", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeTrack.humanoidBone, "Chest", StringComparison.OrdinalIgnoreCase))
                    {
                        additiveRad.x += (2.4f * _sleepyLeanBias01) * Mathf.Deg2Rad;
                    }
                    else if (string.Equals(activeTrack.humanoidBone, "Head", StringComparison.OrdinalIgnoreCase))
                    {
                        additiveRad.x += (3.0f * _sleepyLeanBias01) * Mathf.Deg2Rad;
                        additiveRad.z += (1.8f * _sleepyLeanBias01) * Mathf.Deg2Rad;
                    }
                }

                if (heartBowWeight > 0.002f && !isAsmrHeadRest)
                {
                    if (string.Equals(activeTrack.humanoidBone, "Spine", StringComparison.OrdinalIgnoreCase))
                    {
                        additiveRad.x += 9.5f * heartBowWeight * Mathf.Deg2Rad;
                    }
                    else if (string.Equals(activeTrack.humanoidBone, "Chest", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(activeTrack.humanoidBone, "UpperChest", StringComparison.OrdinalIgnoreCase))
                    {
                        additiveRad.x += 8.0f * heartBowWeight * Mathf.Deg2Rad;
                    }
                    else if (string.Equals(activeTrack.humanoidBone, "Head", StringComparison.OrdinalIgnoreCase))
                    {
                        additiveRad.x += 6.5f * heartBowWeight * Mathf.Deg2Rad;
                        additiveRad.z += 4.5f * heartBowWeight * Mathf.Deg2Rad;
                    }
                    else if (!isSeatedDeskClip && string.Equals(activeTrack.humanoidBone, "RightUpperArm", StringComparison.OrdinalIgnoreCase))
                    {
                        additiveRad.x -= 28f * heartBowWeight * Mathf.Deg2Rad;
                        additiveRad.y -= 26f * heartBowWeight * Mathf.Deg2Rad;
                    }
                    else if (!isSeatedDeskClip && string.Equals(activeTrack.humanoidBone, "RightLowerArm", StringComparison.OrdinalIgnoreCase))
                    {
                        additiveRad.y -= 42f * heartBowWeight * Mathf.Deg2Rad;
                    }
                }

                if (additiveRad.sqrMagnitude > 1e-8f &&
                    _restPoseByTransform.TryGetValue(activeTrack.boneTransform, out MiyukiBoneRestPose restPose))
                {
                    Quaternion qCharAdd = Quaternion.Normalize(Quaternion.Euler(
                        additiveRad.x * Mathf.Rad2Deg,
                        -additiveRad.y * Mathf.Rad2Deg,
                        -additiveRad.z * Mathf.Rad2Deg));
                    Quaternion invInitWorld = Quaternion.Inverse(restPose.initWorldRotation);
                    Quaternion qAddLocal = invInitWorld * qCharAdd * restPose.initWorldRotation;
                    targetRot = Quaternion.Normalize(targetRot * qAddLocal);
                }

                float smoothTime = activeTrack.isFingerBone ? baseSpringTime * 0.65f : baseSpringTime;
                activeTrack.boneTransform.localRotation = _boneSpringDamper.Step(
                    activeTrack.humanoidBone,
                    targetRot,
                    smoothTime,
                    dt);
            }
        }

        public void NotifySeatedActivityWristTransition(Transform rootTf, MiyukiIkController ikController)
        {
            if (ikController == null || rootTf == null) return;
            Vector3 curL = _leftHandBone != null ? _leftHandBone.position : rootTf.TransformPoint(new Vector3(-0.128f, 0.753f, 0.244f));
            Vector3 curR = _rightHandBone != null ? _rightHandBone.position : rootTf.TransformPoint(new Vector3(0.136f, 0.751f, 0.258f));
            ikController.TriggerWristClearanceTransition(curL, curR, true, true, 0.34f, 0.05f);
        }

        public void EvaluateRuntimeSeatedArmIk(float dt, MiyukiIkController ikController, bool isSeatedMode, string currentGesture)
        {
            if (ikController == null || !isSeatedMode || !_hasCapturedClipArmTargets) return;

            string clipName = _activeGestureClip != null ? _activeGestureClip.name : currentGesture;
            bool isSipTea = string.Equals(clipName, "Seated_Sip_Tea", StringComparison.OrdinalIgnoreCase);
            bool isStretch = string.Equals(clipName, "Seated_Overhead_Stretch_Yawn", StringComparison.OrdinalIgnoreCase);
            bool isStandWave = string.Equals(clipName, "StandUp_Wave_And_Sit", StringComparison.OrdinalIgnoreCase);
            if (isStretch || isStandWave) return;

            float leftPin = 1.0f;
            float rightPin = 1.0f;
            if (isSipTea && _activeGestureClip != null && _activeGestureClip.duration > 1e-4f)
            {
                float p = Mathf.Clamp01(_gesturePlaybackTime / _activeGestureClip.duration);
                if (p < 0.15f)
                {
                    rightPin = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p - 0.06f) / 0.09f));
                }
                else if (p > 0.85f)
                {
                    rightPin = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p - 0.85f) / 0.10f));
                }
                else
                {
                    rightPin = 0f;
                }
            }
            const float minWristY = 0.728f;

            ikController.StepArmIk(
                dt,
                _clipLeftWristTargetWorld,
                _clipRightWristTargetWorld,
                _clipLeftElbowPoleWorld,
                _clipRightElbowPoleWorld,
                _clipLeftHandRotWorld,
                _clipRightHandRotWorld,
                leftPin,
                rightPin,
                minWristY);
        }

        public void StepHeadpatDynamics(float dt, string currentGesture, bool isHeadpatStroking, Vector2 headpatStrokeDelta)
        {
            bool patting = isHeadpatStroking || string.Equals(currentGesture, "Headpat_React", StringComparison.OrdinalIgnoreCase);
            float goal = patting ? 1f : 0f;
            float rate = patting ? 9f : 3.2f;
            _headpatDynamicsWeight = Mathf.Lerp(_headpatDynamicsWeight, goal, 1f - Mathf.Exp(-rate * Mathf.Max(0f, dt)));
            if (_headpatDynamicsWeight < 0.002f) _headpatDynamicsWeight = 0f;

            if (_headpatDynamicsWeight > 0.002f && _ahogeBone != null &&
                _springColliderManager.TryGetSpringBoneInitRotation(_ahogeBone, out Quaternion ahogeBase))
            {
                float perk = Mathf.Sin(_elapsedDynamicsTime * 7.2f) * 8.5f * _headpatDynamicsWeight;
                float tilt = (isHeadpatStroking ? Mathf.Clamp(headpatStrokeDelta.x * 16f, -14f, 14f) : 6f) * _headpatDynamicsWeight;
                _ahogeBone.localRotation = ahogeBase * Quaternion.Euler(perk, 0f, tilt);
            }
        }

        public void ApplyLookAtOverlay(
            float dt,
            Transform rootTf,
            MiyukiIkController ikController,
            string currentLiveliness,
            bool isThinking)
        {
            if (ikController == null || rootTf == null) return;

            InteractionLivelinessProfile liveliness = InteractionLivelinessProfile.ForPreset(currentLiveliness);
            ikController.saccadeScale = liveliness.SaccadeScale;
            ikController.isThinking = isThinking;
            ikController.StepSaccades(dt);

            float goalYaw = 0f;
            float goalPitch = 0f;

            if (ikController.ikActive)
            {
                Vector3 desiredPos = ikController.targetTransform != null
                    ? ikController.targetTransform.position
                    : ikController.targetPosition;
                Vector3 headOrigin = _headBone != null
                    ? _headBone.position
                    : rootTf.position + Vector3.up * 1.45f;

                Vector3 worldDir = desiredPos - headOrigin;
                if (worldDir.sqrMagnitude > 1e-4f)
                {
                    Vector3 localDir = Quaternion.Inverse(rootTf.rotation) * worldDir.normalized;
                    if (localDir.z > 0.01f)
                    {
                        goalYaw = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, ikController.minYawDeg, ikController.maxYawDeg);
                        goalPitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, ikController.minPitchDeg, ikController.maxPitchDeg);
                    }
                }
            }

            float safeDt = Mathf.Max(dt, 0.001f);
            float eyeAlpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.02f, ikController.eyeSmoothTime));
            float headAlpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.04f, ikController.headSmoothTime));
            float chestAlpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.08f, ikController.chestSmoothTime));

            _eyeYawDeg = Mathf.Lerp(_eyeYawDeg, goalYaw, eyeAlpha);
            _eyePitchDeg = Mathf.Lerp(_eyePitchDeg, goalPitch, eyeAlpha);
            _headYawDeg = Mathf.Lerp(_headYawDeg, goalYaw, headAlpha);
            _headPitchDeg = Mathf.Lerp(_headPitchDeg, goalPitch, headAlpha);
            _chestYawDeg = Mathf.Lerp(_chestYawDeg, goalYaw, chestAlpha);
            _chestPitchDeg = Mathf.Lerp(_chestPitchDeg, goalPitch, chestAlpha);

            Vector2 saccade = ikController.CurrentSaccadeOffsetDeg;
            float totalEyeYaw = Mathf.Clamp(_eyeYawDeg * ikController.eyesWeight + saccade.x, -16f, 16f);
            float totalEyePitch = Mathf.Clamp(_eyePitchDeg * ikController.eyesWeight + saccade.y, -12f, 12f);

            if (Mathf.Abs(_chestYawDeg) > 0.04f || Mathf.Abs(_chestPitchDeg) > 0.04f)
            {
                if (_upperChestBone != null && ikController.bodyWeight > 0.001f)
                {
                    float w = ikController.bodyWeight;
                    ApplyWorldAlignedDeltaRotation(_upperChestBone, -_chestPitchDeg * w, _chestYawDeg * w);
                }
            }

            if (Mathf.Abs(_headYawDeg) > 0.04f || Mathf.Abs(_headPitchDeg) > 0.04f)
            {
                if (_neckBone != null && ikController.headWeight > 0.001f)
                {
                    float w = ikController.headWeight * 0.4f;
                    ApplyWorldAlignedDeltaRotation(_neckBone, -_headPitchDeg * w, _headYawDeg * w);
                }
                if (_headBone != null && ikController.headWeight > 0.001f)
                {
                    float w = ikController.headWeight * 0.6f;
                    ApplyWorldAlignedDeltaRotation(_headBone, -_headPitchDeg * w, _headYawDeg * w);
                }
            }

            if (Mathf.Abs(totalEyeYaw) > 0.03f || Mathf.Abs(totalEyePitch) > 0.03f)
            {
                if (_leftEyeBone != null)
                {
                    ApplyWorldAlignedDeltaRotation(_leftEyeBone, -totalEyePitch, totalEyeYaw);
                }
                if (_rightEyeBone != null)
                {
                    ApplyWorldAlignedDeltaRotation(_rightEyeBone, -totalEyePitch, totalEyeYaw);
                }
            }
        }

        public void ApplyWorldAlignedDeltaRotation(Transform bone, float pitchDeg, float yawDeg)
        {
            if (bone == null) return;
            Quaternion qChar = Quaternion.Euler(pitchDeg, yawDeg, 0f);
            if (_restPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose rest))
            {
                Quaternion invWorld = Quaternion.Inverse(rest.initWorldRotation);
                bone.localRotation = Quaternion.Normalize(bone.localRotation * (invWorld * qChar * rest.initWorldRotation));
            }
            else
            {
                bone.localRotation = Quaternion.Normalize(bone.localRotation * qChar);
            }
        }

        public void ApplyCharacterSpaceDeltaOnCurrentPose(Transform rootTf, Transform bone, float pitchDeg, float yawDeg, float rollDeg)
        {
            if (bone == null || rootTf == null) return;
            Quaternion invRoot = Quaternion.Inverse(rootTf.rotation);
            Quaternion curCharRot = invRoot * bone.rotation;
            Quaternion parentCharRot = bone.parent != null
                ? invRoot * bone.parent.rotation
                : Quaternion.identity;
            Quaternion qChar = Quaternion.Euler(pitchDeg, yawDeg, rollDeg);
            bone.localRotation = Quaternion.Normalize(Quaternion.Inverse(parentCharRot) * qChar * curCharRot);
        }

        public void ApplyCharacterSpaceAdditiveDelta(
            Transform rootTf,
            HumanBodyBones boneId,
            Animator characterAnimator,
            Vrm10Instance vrmInstance,
            float pitchDeg,
            float yawDeg,
            float rollDeg)
        {
            Transform bone = GetHumanoidBoneTransform(boneId, characterAnimator, vrmInstance);
            if (bone == null) return;
            ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, bone, pitchDeg, yawDeg, rollDeg);
        }

        public void EvaluateClipPoseImmediate(
            Transform rootTf,
            Animator characterAnimator,
            string clipName,
            float timeSec,
            bool isSeatedMode,
            string currentGesture)
        {
            RestoreRestPoses();
            _lastImmediateEvaluatedClipName = clipName;

            if (string.IsNullOrWhiteSpace(clipName) ||
                !_gestureLookup.TryGetValue(clipName.Trim(), out MiyukiRuntimeGestureClip clip) ||
                clip == null)
            {
                return;
            }

            float t = clip.loop && clip.duration > 1e-4f
                ? Mathf.Repeat(timeSec, clip.duration)
                : Mathf.Clamp(timeSec, 0f, Mathf.Max(0f, clip.duration));

            for (int i = 0; i < clip.tracks.Count; i++)
            {
                MiyukiRuntimeBoneTrack tr = clip.tracks[i];
                if (tr?.boneTransform == null) continue;
                tr.boneTransform.localRotation = SampleTrackRotation(tr, t);
                if (tr.localPositions != null && tr.localPositions.Length > 0)
                {
                    Vector3 sampledPos = SampleTrackPosition(tr, t);
                    if (tr.boneTransform == _hipsBone)
                    {
                        sampledPos = ApplySeatedCalibrationToHipsPosition(sampledPos, isSeatedMode, clip.name);
                    }
                    tr.boneTransform.localPosition = sampledPos;
                }
            }

            if (isSeatedMode && !clip.includesLowerBodyPose)
            {
                ApplySeatedLowerBodyPoseIfActive(rootTf, characterAnimator, isSeatedMode, currentGesture);
            }
        }

        public bool ApplyEditorPreviewClipFirstFrame(bool isSeatedMode)
        {
            MiyukiRuntimeGestureClip targetClip = null;
            if (isSeatedMode)
            {
                _gestureLookup.TryGetValue("Seated_Idle_Breathe", out targetClip);
            }
            if (targetClip == null)
            {
                _gestureLookup.TryGetValue("Idle", out targetClip);
            }
            if (targetClip == null)
            {
                foreach (var kvp in _gestureLookup)
                {
                    if (kvp.Value != null)
                    {
                        targetClip = kvp.Value;
                        break;
                    }
                }
            }

            if (targetClip?.tracks == null) return false;
            bool appliedLowerBodyClip = targetClip.includesLowerBodyPose;
            for (int i = 0; i < targetClip.tracks.Count; i++)
            {
                MiyukiRuntimeBoneTrack tr = targetClip.tracks[i];
                if (tr?.boneTransform != null && tr.rotations != null && tr.rotations.Length > 0)
                {
                    tr.boneTransform.localRotation = tr.rotations[0];
                }
                if (tr?.boneTransform != null && tr.localPositions != null && tr.localPositions.Length > 0)
                {
                    tr.boneTransform.localPosition = tr.localPositions[0];
                }
            }
            return appliedLowerBodyClip;
        }

        public void ApplySeatedLowerBodyPoseIfActive(
            Transform rootTf,
            Animator characterAnimator,
            bool isSeatedMode,
            string currentGesture)
        {
            if (!isSeatedMode || _hipsBone == null || rootTf == null) return;
            if (_activeGestureClip != null && _activeGestureClip.includesLowerBodyPose) return;

            EnsureVrmaTPoseCache(rootTf, characterAnimator);

            if (TryGetBasePose(_hipsBone, out MiyukiBoneRestPose hipsBase))
            {
                // Seat cushion top is at y=0.45m, centered around z=-0.10m; boots rest cleanly on rug (y=0.006m)
                float rawOffsetY = -0.370f + _seatHeightOffsetMeters;
                float targetY = hipsBase.localPosition.y + rawOffsetY;
                if (hipsBase.localPosition.y > 0.25f)
                {
                    targetY = Mathf.Max(0.20f, targetY);
                }
                _hipsBone.localPosition = new Vector3(hipsBase.localPosition.x, targetY, hipsBase.localPosition.z - 0.10f + _chairForwardOffsetMeters);
                if (string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase))
                {
                    _hipsBone.localRotation = hipsBase.localRotation;
                }
            }

            ApplySeatedBoneFromTPose(_leftUpperLegBone, -87f, 3f);
            ApplySeatedBoneFromTPose(_rightUpperLegBone, -87f, -3f);
            ApplySeatedBoneFromTPose(_leftLowerLegBone, 87f, 0f);
            ApplySeatedBoneFromTPose(_rightLowerLegBone, 87f, 0f);
            if (_leftFootBone != null && TryGetBasePose(_leftFootBone, out MiyukiBoneRestPose lfBase))
                _leftFootBone.localRotation = lfBase.localRotation;
            if (_rightFootBone != null && TryGetBasePose(_rightFootBone, out MiyukiBoneRestPose rfBase))
                _rightFootBone.localRotation = rfBase.localRotation;

            // In default seated Idle, pitch upper arms slightly forward and bend forearms cleanly above the desk mat
            if (string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase))
            {
                ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, _leftUpperArmBone, -24f, 0f, -4f);
                ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, _rightUpperArmBone, -24f, 0f, 4f);
                ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, _leftLowerArmBone, -76f, 6f, 0f);
                ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, _rightLowerArmBone, -76f, -6f, 0f);
            }
        }

        private bool TryGetBasePose(Transform tf, out MiyukiBoneRestPose pose)
        {
            if (_vrmaTPoseByTransform != null && tf != null && _vrmaTPoseByTransform.TryGetValue(tf, out pose)) return true;
            if (tf != null && _restPoseByTransform.TryGetValue(tf, out pose)) return true;
            pose = default;
            return false;
        }

        private void ApplySeatedBoneFromTPose(Transform bone, float pitchDeg, float yawDeg)
        {
            if (bone == null) return;
            Quaternion qChar = Quaternion.Euler(pitchDeg, yawDeg, 0f);
            if (TryGetBasePose(bone, out MiyukiBoneRestPose basePose))
            {
                Quaternion invWorld = Quaternion.Inverse(basePose.initWorldRotation);
                bone.localRotation = Quaternion.Normalize(basePose.localRotation * (invWorld * qChar * basePose.initWorldRotation));
            }
            else
            {
                bone.localRotation = Quaternion.Normalize(bone.localRotation * qChar);
            }
        }

        public Vector3 GetHipsWorldPosition(Transform rootTf)
        {
            if (_hipsBone != null) return _hipsBone.position;
            return (rootTf != null ? rootTf.position : Vector3.zero) + Vector3.up * 0.94f;
        }

        private Vector3 ConvertCharacterOffsetToHipsParentSpace(Transform rootTf, Vector3 hipsOffsetCharSpace)
        {
            if (_hipsBone == null || rootTf == null || _hipsBone.parent == null || _hipsBone.parent == rootTf)
            {
                return hipsOffsetCharSpace;
            }
            Vector3 worldOffset = rootTf.TransformVector(hipsOffsetCharSpace);
            return _hipsBone.parent.InverseTransformVector(worldOffset);
        }

        public void ApplyDanceHipsOffset(
            Transform rootTf,
            Vector3 hipsOffsetCharSpace,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            if (_hipsBone == null)
            {
                _hipsBone = GetHumanoidBoneTransform(HumanBodyBones.Hips, characterAnimator, vrmInstance);
            }
            if (_hipsBone == null) return;
            if (_restPoseByTransform.TryGetValue(_hipsBone, out MiyukiBoneRestPose hipsRest))
            {
                Vector3 pos = hipsRest.localPosition + ConvertCharacterOffsetToHipsParentSpace(rootTf, hipsOffsetCharSpace);
                pos.y = Mathf.Max(0.25f, pos.y);
                _hipsBone.localPosition = pos;
            }
        }

        public void ApplyDanceBoneNormalizedRotation(
            HumanBodyBones boneId,
            Quaternion normalizedCharRotation,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            Transform bone = GetHumanoidBoneTransform(boneId, characterAnimator, vrmInstance);
            if (bone == null) return;
            if (_restPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose rest))
            {
                Quaternion invWorld = Quaternion.Inverse(rest.initWorldRotation);
                Quaternion localDelta = invWorld * Quaternion.Normalize(normalizedCharRotation) * rest.initWorldRotation;
                bone.localRotation = Quaternion.Normalize(rest.localRotation * localDelta);
            }
            else
            {
                bone.localRotation = Quaternion.Normalize(normalizedCharRotation);
            }
        }

        /// <summary>
        /// Exact inverse of <see cref="ApplyVrmaBoneNormalizedRotation"/> / <see cref="ApplyDanceBoneNormalizedRotation"/>
        /// in the canonical VRMA T-pose coordinate basis (falling back to rest pose when no skeleton T-pose exists)
        /// for the 9 upper-body bones evaluated by <see cref="ChoreographyCoachEvaluator"/>. Zero per-call allocations.
        /// </summary>
        public bool TryCopyUpperBodyNormalizedRotations(
            Dictionary<HumanBodyBones, Quaternion> dst,
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            if (dst == null) return false;
            dst.Clear();
            EnsureVrmaTPoseCache(rootTf, characterAnimator);
            int copied = 0;
            for (int i = 0; i < ChoreographyCoachEvaluator.UpperBodyBones.Length; i++)
            {
                HumanBodyBones boneId = ChoreographyCoachEvaluator.UpperBodyBones[i].Bone;
                Transform bone = GetHumanoidBoneTransform(boneId, characterAnimator, vrmInstance);
                if (bone == null) continue;

                Quaternion normalized;
                if ((_vrmaTPoseByTransform != null && _vrmaTPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose basis)) ||
                    _restPoseByTransform.TryGetValue(bone, out basis))
                {
                    Quaternion localDelta = Quaternion.Inverse(basis.localRotation) * bone.localRotation;
                    normalized = ChoreographyCoachEvaluator.SanitizeQuaternion(
                        basis.initWorldRotation * localDelta * Quaternion.Inverse(basis.initWorldRotation));
                }
                else
                {
                    normalized = ChoreographyCoachEvaluator.SanitizeQuaternion(bone.localRotation);
                }

                dst[boneId] = normalized;
                copied++;
            }
            return copied > 0;
        }

        private void EnsureVrmaTPoseCache(Transform rootTf, Animator characterAnimator)
        {
            if (_vrmaTPoseCacheBuilt) return;
            _vrmaTPoseCacheBuilt = true;
            _vrmaTPoseByTransform ??= new Dictionary<Transform, MiyukiBoneRestPose>(64);
            _vrmaTPoseByTransform.Clear();
            if (rootTf == null) return;

            _skelLocalRotScratch.Clear();
            _skelLocalPosScratch.Clear();
            if (characterAnimator != null && characterAnimator.avatar != null)
            {
                SkeletonBone[] skel = characterAnimator.avatar.humanDescription.skeleton;
                if (skel != null)
                {
                    for (int i = 0; i < skel.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(skel[i].name) && !_skelLocalRotScratch.ContainsKey(skel[i].name))
                        {
                            _skelLocalRotScratch[skel[i].name] = Quaternion.Normalize(skel[i].rotation);
                            _skelLocalPosScratch[skel[i].name] = skel[i].position;
                        }
                    }
                }
            }

            if (_skelLocalRotScratch.Count == 0)
            {
                foreach (var kvp in _restPoseByTransform)
                {
                    _vrmaTPoseByTransform[kvp.Key] = kvp.Value;
                }
                return;
            }

            WalkTPoseHierarchy(rootTf, Quaternion.identity);
        }

        private void WalkTPoseHierarchy(Transform node, Quaternion parentWorldRot)
        {
            for (int i = 0; i < node.childCount; i++)
            {
                Transform child = node.GetChild(i);
                if (child == null) continue;
                Quaternion localRot = _skelLocalRotScratch.TryGetValue(child.name, out Quaternion sr)
                    ? sr
                    : (_restPoseByTransform.TryGetValue(child, out MiyukiBoneRestPose rp) ? rp.localRotation : child.localRotation);
                Vector3 localPos = _skelLocalPosScratch.TryGetValue(child.name, out Vector3 sp)
                    ? sp
                    : (_restPoseByTransform.TryGetValue(child, out MiyukiBoneRestPose rp2) ? rp2.localPosition : child.localPosition);
                Quaternion worldRot = Quaternion.Normalize(parentWorldRot * localRot);
                _vrmaTPoseByTransform[child] = new MiyukiBoneRestPose
                {
                    bone = child,
                    localPosition = localPos,
                    localRotation = localRot,
                    initWorldRotation = worldRot
                };
                WalkTPoseHierarchy(child, worldRot);
            }
        }

        public void ResetHumanoidNonFingerBonesToVrmaTPose(
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            EnsureVrmaTPoseCache(rootTf, characterAnimator);
            if (_vrmaTPoseByTransform == null || _vrmaTPoseByTransform.Count == 0) return;

            for (int i = 0; i < VrmaCoreHumanoidBones.Length; i++)
            {
                Transform tf = GetHumanoidBoneTransform(VrmaCoreHumanoidBones[i], characterAnimator, vrmInstance);
                if (tf != null && _vrmaTPoseByTransform.TryGetValue(tf, out MiyukiBoneRestPose tPose))
                {
                    tf.localRotation = tPose.localRotation;
                }
            }
        }

        /// <summary>
        /// Resets all 52 VRMA humanoid bones (22 core body + 30 finger bones) to their captured T-pose
        /// local rotation so omitted finger channels or webcam mirror exit never leave curled fingers stuck.
        /// </summary>
        public void ResetAllHumanoidBonesToVrmaTPose(
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            ResetHumanoidNonFingerBonesToVrmaTPose(rootTf, characterAnimator, vrmInstance);
            if (_vrmaTPoseByTransform == null || _vrmaTPoseByTransform.Count == 0) return;

            for (int i = 0; i < VrmaFingerHumanoidBones.Length; i++)
            {
                Transform tf = GetHumanoidBoneTransform(VrmaFingerHumanoidBones[i], characterAnimator, vrmInstance);
                if (tf != null && _vrmaTPoseByTransform.TryGetValue(tf, out MiyukiBoneRestPose tPose))
                {
                    tf.localRotation = tPose.localRotation;
                }
            }
        }

        public void ApplyVrmaHipsOffset(
            Transform rootTf,
            Vector3 hipsOffsetCharSpace,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            if (_hipsBone == null)
            {
                _hipsBone = GetHumanoidBoneTransform(HumanBodyBones.Hips, characterAnimator, vrmInstance);
            }
            if (_hipsBone == null) return;
            EnsureVrmaTPoseCache(rootTf, characterAnimator);
            if (_vrmaTPoseByTransform != null && _vrmaTPoseByTransform.TryGetValue(_hipsBone, out MiyukiBoneRestPose tPose))
            {
                Vector3 pos = tPose.localPosition + ConvertCharacterOffsetToHipsParentSpace(rootTf, hipsOffsetCharSpace);
                pos.y = Mathf.Max(0.25f, pos.y);
                _hipsBone.localPosition = pos;
                return;
            }
            ApplyDanceHipsOffset(rootTf, hipsOffsetCharSpace, characterAnimator, vrmInstance);
        }

        public void ApplyVrmaBoneNormalizedRotation(
            Transform rootTf,
            HumanBodyBones boneId,
            Quaternion normalizedCharRotation,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            Transform bone = GetHumanoidBoneTransform(boneId, characterAnimator, vrmInstance);
            if (bone == null) return;
            EnsureVrmaTPoseCache(rootTf, characterAnimator);
            if (_vrmaTPoseByTransform != null && _vrmaTPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose tPose))
            {
                Quaternion invWorld = Quaternion.Inverse(tPose.initWorldRotation);
                Quaternion localDelta = invWorld * Quaternion.Normalize(normalizedCharRotation) * tPose.initWorldRotation;
                bone.localRotation = Quaternion.Normalize(tPose.localRotation * localDelta);
            }
            else
            {
                ApplyDanceBoneNormalizedRotation(boneId, normalizedCharRotation, characterAnimator, vrmInstance);
            }
        }

        public bool CaptureCurrentDancePoseSnapshot(
            Dictionary<Transform, Quaternion> outBoneLocalRots,
            out Vector3 outHipsLocalPos,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            outHipsLocalPos = Vector3.zero;
            if (outBoneLocalRots == null) return false;
            outBoneLocalRots.Clear();

            if (_hipsBone == null) _hipsBone = GetHumanoidBoneTransform(HumanBodyBones.Hips, characterAnimator, vrmInstance);

            for (int i = 0; i < _restPoses.Count; i++)
            {
                Transform tf = _restPoses[i].bone;
                if (tf != null)
                {
                    outBoneLocalRots[tf] = tf.localRotation;
                }
            }
            if (_hipsBone != null)
            {
                outHipsLocalPos = _hipsBone.localPosition;
            }
            return outBoneLocalRots.Count > 0;
        }

        public void BlendCurrentDancePoseFromSnapshot(
            Dictionary<Transform, Quaternion> fromBoneLocalRots,
            Vector3 fromHipsLocalPos,
            float linearProgress01,
            bool clampOverlayXZ = false,
            float maxOverlayXZ = 0.06f)
        {
            if (fromBoneLocalRots == null || fromBoneLocalRots.Count == 0) return;
            float w = Mathf.Lerp(Mathf.Clamp01(linearProgress01), EvaluateQuinticEase01(linearProgress01), 0.35f);
            foreach (var kvp in fromBoneLocalRots)
            {
                if (kvp.Key != null)
                {
                    kvp.Key.localRotation = Quaternion.Slerp(kvp.Value, kvp.Key.localRotation, w);
                }
            }
            if (_hipsBone != null)
            {
                Vector3 targetPos = _hipsBone.localPosition;
                Vector3 blendedPos = Vector3.Lerp(fromHipsLocalPos, targetPos, w);
                // When rising from seated desk posture into standing dance, lift hips Y slightly ahead so knees never fold into floor clamp
                if (fromHipsLocalPos.y < targetPos.y - 0.12f)
                {
                    float wLiftY = EvaluateQuinticEase01(Mathf.Clamp01(linearProgress01 * 1.25f));
                    blendedPos.y = Mathf.Lerp(fromHipsLocalPos.y, targetPos.y, wLiftY);
                }
                if (clampOverlayXZ && _restPoseByTransform.TryGetValue(_hipsBone, out MiyukiBoneRestPose hipsRest))
                {
                    blendedPos.x = hipsRest.localPosition.x + Mathf.Clamp(blendedPos.x - hipsRest.localPosition.x, -maxOverlayXZ, maxOverlayXZ);
                    blendedPos.z = hipsRest.localPosition.z + Mathf.Clamp(blendedPos.z - hipsRest.localPosition.z, -maxOverlayXZ, maxOverlayXZ);
                }
                _hipsBone.localPosition = blendedPos;
            }
        }

        public void EvaluateBuiltInDanceClipAtTime(
            string clipName,
            float timeSec,
            bool clampOverlayXZ,
            float maxOverlayXZ)
        {
            string target = string.IsNullOrWhiteSpace(clipName) ? "Dance_Crystal_Idol_Step" : clipName.Trim();
            if (!_gestureLookup.TryGetValue(target, out MiyukiRuntimeGestureClip clip) || clip == null)
            {
                _gestureLookup.TryGetValue("Idle", out clip);
            }
            if (clip == null || clip.tracks == null) return;

            float t = clip.loop && clip.duration > 1e-4f
                ? Mathf.Repeat(timeSec, clip.duration)
                : Mathf.Clamp(timeSec, 0f, Mathf.Max(0f, clip.duration));

            List<MiyukiRuntimeBoneTrack> tracks = clip.tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                MiyukiRuntimeBoneTrack tr = tracks[i];
                if (tr?.boneTransform == null) continue;
                tr.boneTransform.localRotation = SampleTrackRotation(tr, t);
                if (tr.localPositions != null && tr.localPositions.Length > 0)
                {
                    Vector3 pos = SampleTrackPosition(tr, t);
                    if (clampOverlayXZ &&
                        string.Equals(tr.humanoidBone, "Hips", StringComparison.OrdinalIgnoreCase) &&
                        _restPoseByTransform.TryGetValue(tr.boneTransform, out MiyukiBoneRestPose hipsRest))
                    {
                        pos.x = hipsRest.localPosition.x + Mathf.Clamp(pos.x - hipsRest.localPosition.x, -maxOverlayXZ, maxOverlayXZ);
                        pos.z = hipsRest.localPosition.z + Mathf.Clamp(pos.z - hipsRest.localPosition.z, -maxOverlayXZ, maxOverlayXZ);
                    }
                    tr.boneTransform.localPosition = pos;
                }
            }
        }

        public void ResetOverlayFootPlantState()
        {
            _footGroundingSolver.ResetFootPlantState();
            _springColliderManager.ResetTurnDampingState();
        }

        public void ApplyVmdFootIk(
            Transform rootTf,
            in VmdEvaluatedPose vmdPose,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            if (rootTf == null || !vmdPose.HasAnyFootIk)
            {
                _footGroundingSolver.ClearLastVmdFootIkFlags();
                return;
            }

            var bones = new MiyukiDanceFootGroundingSolver.LegBoneRefs(
                _hipsBone ?? GetHumanoidBoneTransform(HumanBodyBones.Hips, characterAnimator, vrmInstance),
                _leftUpperLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg, characterAnimator, vrmInstance),
                _leftLowerLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg, characterAnimator, vrmInstance),
                _leftFootBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftFoot, characterAnimator, vrmInstance),
                _leftToesBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftToes, characterAnimator, vrmInstance),
                _rightUpperLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg, characterAnimator, vrmInstance),
                _rightLowerLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg, characterAnimator, vrmInstance),
                _rightFootBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightFoot, characterAnimator, vrmInstance),
                _rightToesBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightToes, characterAnimator, vrmInstance));
            _footGroundingSolver.ApplyVmdFootIk(rootTf, in vmdPose, bones, _restPoseByTransform);
        }

        public void ApplyOverlayFootPlanting(float dt, Transform rootTf)
        {
            ApplyDanceFootGrounding(dt, rootTf, isOverlayClamped: true, hasExplicitFootIk: false);
        }

        public void ApplyDanceFootGrounding(
            float dt,
            Transform rootTf,
            bool isOverlayClamped,
            bool hasExplicitFootIk = false)
        {
            var bones = new MiyukiDanceFootGroundingSolver.LegBoneRefs(
                _hipsBone,
                _leftUpperLegBone,
                _leftLowerLegBone,
                _leftFootBone,
                _leftToesBone,
                _rightUpperLegBone,
                _rightLowerLegBone,
                _rightFootBone,
                _rightToesBone);
            _footGroundingSolver.ApplyDanceFootGrounding(dt, rootTf, bones, _restPoseByTransform, isOverlayClamped, hasExplicitFootIk);
        }

        public void EnsureDanceFeetAboveFloor(Transform rootTf, float clearanceMeters = 0.002f)
        {
            _footGroundingSolver.EnsureDanceFeetAboveFloor(
                rootTf,
                _hipsBone,
                _leftFootBone,
                _rightFootBone,
                _leftToesBone,
                _rightToesBone,
                clearanceMeters);
        }

        /// <summary>
        /// Mirrors the current posed skeleton across the character's sagittal (YZ) plane in-place.
        /// Reads all L/R pairs, centerline bones, and hips offset into scratch arrays before writing.
        /// </summary>
        public void MirrorCurrentPoseAcrossSagittalPlane(
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance,
            bool useVrmaTPoseBasis = false)
        {
            if (rootTf == null) return;
            if (useVrmaTPoseBasis)
            {
                EnsureVrmaTPoseCache(rootTf, characterAnimator);
            }

            IReadOnlyList<MirroredBonePair> pairs = GroupDanceMirrorUtility.LeftRightPairs;
            int pairCount = 0;
            for (int i = 0; i < pairs.Count && pairCount < _mirrorPairScratch.Length; i++)
            {
                MirroredBonePair p = pairs[i];
                Transform leftTf = GetHumanoidBoneTransform(p.Left, characterAnimator, vrmInstance);
                Transform rightTf = GetHumanoidBoneTransform(p.Right, characterAnimator, vrmInstance);
                if (leftTf == null || rightTf == null || ReferenceEquals(leftTf, rightTf)) continue;
                if (!TryGetBasePose(leftTf, useVrmaTPoseBasis, out MiyukiBoneRestPose leftBase)) continue;
                if (!TryGetBasePose(rightTf, useVrmaTPoseBasis, out MiyukiBoneRestPose rightBase)) continue;

                Quaternion leftCharDelta = leftBase.initWorldRotation *
                    (Quaternion.Inverse(leftBase.localRotation) * leftTf.localRotation) *
                    Quaternion.Inverse(leftBase.initWorldRotation);
                Quaternion rightCharDelta = rightBase.initWorldRotation *
                    (Quaternion.Inverse(rightBase.localRotation) * rightTf.localRotation) *
                    Quaternion.Inverse(rightBase.initWorldRotation);

                _mirrorPairScratch[pairCount++] = new MirroredPairScratch
                {
                    leftTf = leftTf,
                    rightTf = rightTf,
                    leftBase = leftBase,
                    rightBase = rightBase,
                    leftCharDelta = leftCharDelta,
                    rightCharDelta = rightCharDelta
                };
            }

            IReadOnlyList<HumanBodyBones> centerBones = GroupDanceMirrorUtility.CenterlineBones;
            int centerCount = 0;
            for (int i = 0; i < centerBones.Count && centerCount < _mirrorCenterScratch.Length; i++)
            {
                Transform tf = GetHumanoidBoneTransform(centerBones[i], characterAnimator, vrmInstance);
                if (tf == null) continue;
                if (!TryGetBasePose(tf, useVrmaTPoseBasis, out MiyukiBoneRestPose basePose)) continue;

                Quaternion charDelta = basePose.initWorldRotation *
                    (Quaternion.Inverse(basePose.localRotation) * tf.localRotation) *
                    Quaternion.Inverse(basePose.initWorldRotation);

                _mirrorCenterScratch[centerCount++] = new MirroredCenterScratch
                {
                    tf = tf,
                    basePose = basePose,
                    charDelta = charDelta
                };
            }

            if (_hipsBone == null)
            {
                _hipsBone = GetHumanoidBoneTransform(HumanBodyBones.Hips, characterAnimator, vrmInstance);
            }
            bool writeHipsPos = false;
            Vector3 mirroredHipsLocalPos = Vector3.zero;
            if (_hipsBone != null && TryGetBasePose(_hipsBone, useVrmaTPoseBasis, out MiyukiBoneRestPose hipsBase))
            {
                Vector3 localDelta = _hipsBone.localPosition - hipsBase.localPosition;
                Vector3 charDelta = (_hipsBone.parent != null && _hipsBone.parent != rootTf)
                    ? rootTf.InverseTransformVector(_hipsBone.parent.TransformVector(localDelta))
                    : localDelta;
                Vector3 mirroredCharDelta = GroupDanceMirrorUtility.MirrorCharSpaceOffset(charDelta);
                mirroredHipsLocalPos = hipsBase.localPosition + ConvertCharacterOffsetToHipsParentSpace(rootTf, mirroredCharDelta);
                writeHipsPos = true;
            }

            if (writeHipsPos)
            {
                _hipsBone.localPosition = mirroredHipsLocalPos;
            }

            for (int i = 0; i < pairCount; i++)
            {
                MirroredPairScratch s = _mirrorPairScratch[i];
                Quaternion mirroredFromRight = GroupDanceMirrorUtility.MirrorCharSpaceDelta(s.rightCharDelta);
                s.leftTf.localRotation = Quaternion.Normalize(
                    s.leftBase.localRotation *
                    (Quaternion.Inverse(s.leftBase.initWorldRotation) * mirroredFromRight * s.leftBase.initWorldRotation));

                Quaternion mirroredFromLeft = GroupDanceMirrorUtility.MirrorCharSpaceDelta(s.leftCharDelta);
                s.rightTf.localRotation = Quaternion.Normalize(
                    s.rightBase.localRotation *
                    (Quaternion.Inverse(s.rightBase.initWorldRotation) * mirroredFromLeft * s.rightBase.initWorldRotation));
            }

            for (int i = 0; i < centerCount; i++)
            {
                MirroredCenterScratch c = _mirrorCenterScratch[i];
                Quaternion mirroredCenter = GroupDanceMirrorUtility.MirrorCharSpaceDelta(c.charDelta);
                c.tf.localRotation = Quaternion.Normalize(
                    c.basePose.localRotation *
                    (Quaternion.Inverse(c.basePose.initWorldRotation) * mirroredCenter * c.basePose.initWorldRotation));
            }
        }

        public void SetTouchSpringWorldPoint(Transform rootTf, Vector3 worldPos, bool active)
            => _springColliderManager.SetTouchSpringWorldPoint(rootTf, worldPos, active);

        public void EnsureTouchSpringCollider(
            Vrm10Instance vrmInstance,
            float upperChestRadius = 0.076f,
            float shoulderRadius = 0.056f,
            float upperChestSphereRadius = -1f)
        {
            var bodyBones = new MiyukiStageSpringColliderManager.BodyBoneRefs(
                _spineBone,
                _chestBone,
                _upperChestBone,
                _neckBone,
                _headBone,
                _leftShoulderBone,
                _rightShoulderBone,
                _leftUpperArmBone,
                _rightUpperArmBone,
                _leftLowerArmBone,
                _rightLowerArmBone,
                _leftHandBone,
                _rightHandBone);
            _springColliderManager.EnsureTouchSpringCollider(
                vrmInstance,
                bodyBones,
                _restPoseByTransform,
                upperChestRadius,
                shoulderRadius,
                upperChestSphereRadius);
        }

        public int SpringBoneTickInterval => _springColliderManager.SpringBoneTickInterval;

        public void SetSpringBoneTickInterval(int interval)
            => _springColliderManager.SetSpringBoneTickInterval(interval);

        public void StepTurnSafeSpringBoneDamping(
            float dt,
            Transform rootTf,
            Vrm10Instance vrmInstance,
            bool isVrmRuntimeReady,
            bool isDancing,
            bool isPoseFrozen = false)
            => _springColliderManager.StepTurnSafeSpringBoneDamping(
                dt,
                rootTf,
                _headBone,
                _hipsBone,
                vrmInstance,
                isVrmRuntimeReady,
                isDancing,
                IsAsmrHeadRestPoseActive,
                isPoseFrozen);

        public void EnsureTouchSpringColliderReconstructedIfReady(Vrm10Instance vrmInstance, bool isVrmRuntimeReady)
            => _springColliderManager.EnsureTouchSpringColliderReconstructedIfReady(vrmInstance, isVrmRuntimeReady);

        public void StepTouchSpringColliderPosition(float dt)
            => _springColliderManager.StepTouchSpringColliderPosition(dt);

        public void StepSeatedStageColliders(Transform rootTf, bool isSeatedMode)
            => _springColliderManager.StepSeatedStageColliders(rootTf, isSeatedMode, IsAsmrHeadRestPoseActive, _context);

        public void SettleSpringBonesForEditModePreview(
            Transform rootTf,
            Vrm10Instance vrmInstance,
            bool isSeatedMode,
            int steps = 48,
            float dt = 1f / 60f)
            => _springColliderManager.SettleSpringBonesForEditModePreview(
                rootTf,
                vrmInstance,
                isSeatedMode,
                IsAsmrHeadRestPoseActive,
                _context,
                steps,
                dt);

        private static float AdvanceClipTime(MiyukiRuntimeGestureClip clip, float currentTime, float dt)
        {
            if (clip == null || clip.duration <= 0.0001f) return 0f;
            float nextTime = currentTime + dt;
            if (clip.loop)
            {
                return nextTime % clip.duration;
            }
            return Mathf.Min(nextTime, clip.duration);
        }

        private static MiyukiRuntimeBoneTrack FindTrack(MiyukiRuntimeGestureClip clip, string humanoidBone, int hintIndex)
        {
            if (clip?.tracks == null) return null;
            if (hintIndex >= 0 && hintIndex < clip.tracks.Count &&
                string.Equals(clip.tracks[hintIndex].humanoidBone, humanoidBone, StringComparison.OrdinalIgnoreCase))
            {
                return clip.tracks[hintIndex];
            }

            for (int i = 0; i < clip.tracks.Count; i++)
            {
                if (string.Equals(clip.tracks[i].humanoidBone, humanoidBone, StringComparison.OrdinalIgnoreCase))
                {
                    return clip.tracks[i];
                }
            }

            return null;
        }

        public static Quaternion SampleTrackRotation(MiyukiRuntimeBoneTrack track, float time)
        {
            if (track.rotations == null || track.rotations.Length == 0) return Quaternion.identity;
            if (track.rotations.Length == 1 || track.times == null || track.times.Length < 2)
            {
                return track.rotations[0];
            }

            int last = Math.Min(track.times.Length, track.rotations.Length) - 1;
            if (time <= track.times[0]) return track.rotations[0];
            if (time >= track.times[last]) return track.rotations[last];

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (track.times[mid] <= time) lo = mid;
                else hi = mid;
            }

            float span = track.times[hi] - track.times[lo];
            float t = span > 1e-5f ? (time - track.times[lo]) / span : 0f;
            if (last >= 2 && span > 1e-5f)
            {
                int i0 = lo > 0 ? lo - 1 : lo;
                int i3 = hi < last ? hi + 1 : hi;
                return MotionSplineMath.EvaluateCubicSquad(
                    track.rotations[i0], track.rotations[lo], track.rotations[hi], track.rotations[i3],
                    track.times[i0], track.times[lo], track.times[hi], track.times[i3],
                    t);
            }
            return Quaternion.Slerp(track.rotations[lo], track.rotations[hi], t);
        }

        public static Vector3 SampleTrackPosition(MiyukiRuntimeBoneTrack track, float time)
        {
            if (track.localPositions == null || track.localPositions.Length == 0) return Vector3.zero;
            if (track.localPositions.Length == 1 || track.times == null || track.times.Length < 2)
            {
                return track.localPositions[0];
            }

            int last = Math.Min(track.times.Length, track.localPositions.Length) - 1;
            if (time <= track.times[0]) return track.localPositions[0];
            if (time >= track.times[last]) return track.localPositions[last];

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (track.times[mid] <= time) lo = mid;
                else hi = mid;
            }

            float span = track.times[hi] - track.times[lo];
            float t = span > 1e-5f ? (time - track.times[lo]) / span : 0f;
            if (last >= 2 && span > 1e-5f)
            {
                int i0 = lo > 0 ? lo - 1 : lo;
                int i3 = hi < last ? hi + 1 : hi;
                return MotionSplineMath.EvaluateMonotoneHermiteVec3(
                    track.localPositions[i0], track.localPositions[lo], track.localPositions[hi], track.localPositions[i3],
                    track.times[i0], track.times[lo], track.times[hi], track.times[i3],
                    t);
            }
            return Vector3.Lerp(track.localPositions[lo], track.localPositions[hi], t);
        }
    }
}
