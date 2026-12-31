using System;
using System.Collections.Generic;
using UniGLTF.SpringBoneJobs.Blittables;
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

        private readonly List<MiyukiBoneRestPose> _restPoses = new List<MiyukiBoneRestPose>();
        private readonly Dictionary<Transform, MiyukiBoneRestPose> _restPoseByTransform = new Dictionary<Transform, MiyukiBoneRestPose>();
        private Dictionary<Transform, MiyukiBoneRestPose> _vrmaTPoseByTransform;
        private bool _vrmaTPoseCacheBuilt;
        private readonly Dictionary<HumanBodyBones, Transform> _humanBoneCache = new Dictionary<HumanBodyBones, Transform>(64);
        private float _restFootMinLocalY = 0.1363f;
        private float _restToeMinLocalY = 0.035f;
        private float _restRootScaleY = 1.0f;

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

        private readonly List<(Transform bone, Quaternion localRotation)> _springBoneInitPoses = new List<(Transform, Quaternion)>();
        private readonly Dictionary<Transform, Quaternion> _springBoneInitRotByTransform = new Dictionary<Transform, Quaternion>();
        private Transform _deskSpringColliderTransform;
        private Transform _deskTopPlaneColliderTransform;
        private Transform _chairBackSpringColliderTransform;
        private Transform _chairSeatSpringColliderTransform;
        private Transform _chairArmrestsSpringColliderTransform;
        private Transform _asmrArmBolsterColliderTransform;
        private Transform _asmrWristCuffGuardTransform;
        private bool _deskChairCollidersEnabled = true;
        private int _stageColliderGroupCount;
        private Transform _touchSpringColliderTransform;
        private VRM10SpringBoneCollider _touchSpringCollider;
        private VRM10SpringBoneColliderGroup _touchSpringColliderGroup;
        private bool _touchColliderPendingReconstruct;
        private bool _touchColliderActive;
        private Vector3 _touchColliderGoalWorldPos = new Vector3(0f, 10f, 0f);
        private Vector3 _touchColliderCurrentWorldPos = new Vector3(0f, 10f, 0f);

        private bool _hasPrevLeftFootPos;
        private bool _hasPrevRightFootPos;
        private Vector3 _prevLeftFootWorldPos;
        private Vector3 _prevRightFootWorldPos;
        private bool _leftFootPlanted;
        private bool _rightFootPlanted;
        private Vector3 _leftFootPlantedWorldPos;
        private Vector3 _rightFootPlantedWorldPos;
        private float _leftFootLockWeight;
        private float _rightFootLockWeight;

        private bool _hasRestLeftAnkle;
        private bool _hasRestRightAnkle;
        private bool _hasRestLeftToe;
        private bool _hasRestRightToe;
        private Vector3 _restLeftAnkleCharPos;
        private Vector3 _restRightAnkleCharPos;
        private Vector3 _restLeftToeCharPos;
        private Vector3 _restRightToeCharPos;
        private float _restLeftLegLength = 0.77f;
        private float _restRightLegLength = 0.77f;

        private bool _lastVmdLeftFootIkActive;
        private bool _lastVmdRightFootIkActive;
        private bool _lastVmdLeftToeIkActive;
        private bool _lastVmdRightToeIkActive;

        private struct HairSpringJointCache
        {
            public Transform JointTransform;
            public float BaseStiffness;
            public float BaseGravityPower;
            public Unity.Mathematics.float3 BaseGravityDir;
            public float BaseDrag;
            public float BaseRadius;
            public float BaseAngleLimitType;
            public float BaseAngleLimit1;
            public float BaseAngleLimit2;
            public Unity.Mathematics.quaternion BaseAngleLimitOffset;
        }

        private readonly List<HairSpringJointCache> _hairSpringJoints = new List<HairSpringJointCache>(48);
        private int _turnSafeColliderGroupCount;
        private bool _hasPrevTurnQuats;
        private Quaternion _prevHeadCharRot = Quaternion.identity;
        private Quaternion _prevHipsCharRot = Quaternion.identity;
        private float _smoothedTurnSpeedDegPerSec;
        private float _currentHairTurnDamping01;
        private bool _appliedTurnDampingLastFrame;

        private readonly HashSet<Transform> _gestureTrackTransformsScratch = new HashSet<Transform>();
        private readonly Dictionary<string, Quaternion> _skelLocalRotScratch = new Dictionary<string, Quaternion>(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector3> _skelLocalPosScratch = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        private readonly List<VRM10SpringBoneColliderGroup> _bodyHairGroupsScratch = new List<VRM10SpringBoneColliderGroup>(16);
        private readonly List<VRM10SpringBoneColliderGroup> _turnSafeGroupsScratch = new List<VRM10SpringBoneColliderGroup>(8);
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
        public float RestFootMinLocalY => _restFootMinLocalY;
        public bool IsLeftFootPlanted => _leftFootPlanted;
        public bool IsRightFootPlanted => _rightFootPlanted;
        public float LeftFootLockWeight => _leftFootLockWeight;
        public float RightFootLockWeight => _rightFootLockWeight;
        public bool LastAppliedVmdLeftFootIkActive => _lastVmdLeftFootIkActive;
        public bool LastAppliedVmdRightFootIkActive => _lastVmdRightFootIkActive;
        public bool LastAppliedVmdLeftToeIkActive => _lastVmdLeftToeIkActive;
        public bool LastAppliedVmdRightToeIkActive => _lastVmdRightToeIkActive;
        public int TurnSafeColliderGroupCount => _turnSafeColliderGroupCount;
        public float CurrentHairTurnDamping01 => _currentHairTurnDamping01;
        public bool DeskChairCollidersEnabled
        {
            get => _deskChairCollidersEnabled;
            set => _deskChairCollidersEnabled = value;
        }
        public int StageColliderGroupCount => _stageColliderGroupCount;
        public Transform DeskSpringColliderTransform => _deskSpringColliderTransform;
        public Transform DeskTopPlaneColliderTransform => _deskTopPlaneColliderTransform;
        public Transform ChairBackSpringColliderTransform => _chairBackSpringColliderTransform;
        public Transform ChairSeatSpringColliderTransform => _chairSeatSpringColliderTransform;
        public Transform ChairArmrestsSpringColliderTransform => _chairArmrestsSpringColliderTransform;
        public float CurrentFootScaleRatio(Transform rootTf)
        {
            if (rootTf == null) return 1.0f;
            return Mathf.Max(0.1f, Mathf.Abs(rootTf.lossyScale.y)) / Mathf.Max(0.1f, _restRootScaleY);
        }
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
            _springBoneInitPoses.Clear();
            _springBoneInitRotByTransform.Clear();
            _restRootScaleY = rootTf != null ? Mathf.Max(0.1f, Mathf.Abs(rootTf.lossyScale.y)) : 1.0f;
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
                    _springBoneInitPoses.Add((tf, tf.localRotation));
                    _springBoneInitRotByTransform[tf] = tf.localRotation;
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
            if (footMinY < 1.0f && footMinY > 0.04f)
            {
                _restFootMinLocalY = footMinY;
            }
            if (toeMinY < 1.0f && toeMinY > 0.004f)
            {
                _restToeMinLocalY = toeMinY;
            }

            _hasRestLeftAnkle = _hasRestRightAnkle = _hasRestLeftToe = _hasRestRightToe = false;
            Transform lFoot = GetHumanoidBoneTransform(HumanBodyBones.LeftFoot, characterAnimator, vrmInstance);
            Transform rFoot = GetHumanoidBoneTransform(HumanBodyBones.RightFoot, characterAnimator, vrmInstance);
            Transform lToes = GetHumanoidBoneTransform(HumanBodyBones.LeftToes, characterAnimator, vrmInstance);
            Transform rToes = GetHumanoidBoneTransform(HumanBodyBones.RightToes, characterAnimator, vrmInstance);
            Transform lUpper = GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg, characterAnimator, vrmInstance);
            Transform lLower = GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg, characterAnimator, vrmInstance);
            Transform rUpper = GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg, characterAnimator, vrmInstance);
            Transform rLower = GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg, characterAnimator, vrmInstance);

            if (lFoot != null)
            {
                _restLeftAnkleCharPos = rootTf.InverseTransformPoint(lFoot.position);
                _hasRestLeftAnkle = true;
            }
            if (rFoot != null)
            {
                _restRightAnkleCharPos = rootTf.InverseTransformPoint(rFoot.position);
                _hasRestRightAnkle = true;
            }
            if (lToes != null)
            {
                _restLeftToeCharPos = rootTf.InverseTransformPoint(lToes.position);
                _hasRestLeftToe = true;
            }
            if (rToes != null)
            {
                _restRightToeCharPos = rootTf.InverseTransformPoint(rToes.position);
                _hasRestRightToe = true;
            }
            if (lUpper != null && lLower != null && lFoot != null)
            {
                float ll = Vector3.Distance(rootTf.InverseTransformPoint(lUpper.position), rootTf.InverseTransformPoint(lLower.position))
                         + Vector3.Distance(rootTf.InverseTransformPoint(lLower.position), rootTf.InverseTransformPoint(lFoot.position));
                if (ll > 0.25f) _restLeftLegLength = ll;
            }
            if (rUpper != null && rLower != null && rFoot != null)
            {
                float rl = Vector3.Distance(rootTf.InverseTransformPoint(rUpper.position), rootTf.InverseTransformPoint(rLower.position))
                         + Vector3.Distance(rootTf.InverseTransformPoint(rLower.position), rootTf.InverseTransformPoint(rFoot.position));
                if (rl > 0.25f) _restRightLegLength = rl;
            }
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
                _springBoneInitRotByTransform.TryGetValue(_ahogeBone, out Quaternion ahogeBase))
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
            _hasPrevLeftFootPos = false;
            _hasPrevRightFootPos = false;
            _leftFootPlanted = false;
            _rightFootPlanted = false;
            _leftFootLockWeight = 0f;
            _rightFootLockWeight = 0f;
            _hasPrevTurnQuats = false;
            _smoothedTurnSpeedDegPerSec = 0f;
            _currentHairTurnDamping01 = 0f;
        }

        /// <summary>
        /// Solves full MMD Foot IK (左足ＩＫ / 右足ＩＫ) + Toe IK (左つま先ＩＫ / 右つま先ＩＫ) on the
        /// posed skeleton with leg-height-normalized ankle targets, pelvis reach-drop compensation,
        /// spin-safe anatomical knee poles, and floor-contact sole clamping.
        /// </summary>
        public void ApplyVmdFootIk(
            Transform rootTf,
            in VmdEvaluatedPose vmdPose,
            Animator characterAnimator,
            Vrm10Instance vrmInstance)
        {
            _lastVmdLeftFootIkActive = false;
            _lastVmdRightFootIkActive = false;
            _lastVmdLeftToeIkActive = false;
            _lastVmdRightToeIkActive = false;

            if (rootTf == null || !vmdPose.HasAnyFootIk) return;

            Transform hips = _hipsBone ?? GetHumanoidBoneTransform(HumanBodyBones.Hips, characterAnimator, vrmInstance);
            Transform lUpper = _leftUpperLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg, characterAnimator, vrmInstance);
            Transform lLower = _leftLowerLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg, characterAnimator, vrmInstance);
            Transform lFoot = _leftFootBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftFoot, characterAnimator, vrmInstance);
            Transform lToes = _leftToesBone ?? GetHumanoidBoneTransform(HumanBodyBones.LeftToes, characterAnimator, vrmInstance);

            Transform rUpper = _rightUpperLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg, characterAnimator, vrmInstance);
            Transform rLower = _rightLowerLegBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg, characterAnimator, vrmInstance);
            Transform rFoot = _rightFootBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightFoot, characterAnimator, vrmInstance);
            Transform rToes = _rightToesBone ?? GetHumanoidBoneTransform(HumanBodyBones.RightToes, characterAnimator, vrmInstance);

            float scaleRatio = CurrentFootScaleRatio(rootTf);
            float rootY = rootTf.position.y;
            float minAnkleWorldY = rootY + (_restFootMinLocalY * scaleRatio) - 0.002f;
            float minToeWorldY = rootY + (_restToeMinLocalY * scaleRatio) - 0.002f;

            bool solveLeft = vmdPose.LeftFootIk.Active && lUpper != null && lLower != null && lFoot != null && _hasRestLeftAnkle;
            bool solveRight = vmdPose.RightFootIk.Active && rUpper != null && rLower != null && rFoot != null && _hasRestRightAnkle;
            if (!solveLeft && !solveRight) return;

            Vector3 leftTargetWorld = Vector3.zero;
            Quaternion leftDesiredFootWorldRot = Quaternion.identity;
            Quaternion leftFkAnkle = Quaternion.identity;
            MiyukiBoneRestPose leftFootRest = default;
            bool hasLeftFootRest = false;

            if (solveLeft)
            {
                Vector3 leftTargetChar = vmdPose.RootPositionCharSpace
                    + vmdPose.RootRotationCharSpace * (_restLeftAnkleCharPos + vmdPose.LeftFootIk.AnkleOffsetCharSpace);
                leftTargetWorld = rootTf.TransformPoint(leftTargetChar);
                leftTargetWorld.y = Mathf.Max(leftTargetWorld.y, minAnkleWorldY);

                hasLeftFootRest = _restPoseByTransform.TryGetValue(lFoot, out leftFootRest);
                if (vmdPose.BoneLocalRotationsCharSpace != null &&
                    vmdPose.BoneLocalRotationsCharSpace.TryGetValue(HumanBodyBones.LeftFoot, out Quaternion fkL))
                {
                    leftFkAnkle = fkL;
                }
                Quaternion charFootRot = Quaternion.Normalize(vmdPose.LeftFootIk.AnkleRotationCharSpace * leftFkAnkle);
                leftDesiredFootWorldRot = hasLeftFootRest
                    ? Quaternion.Normalize(rootTf.rotation * charFootRot * leftFootRest.initWorldRotation)
                    : Quaternion.Normalize(rootTf.rotation * charFootRot);
            }

            Vector3 rightTargetWorld = Vector3.zero;
            Quaternion rightDesiredFootWorldRot = Quaternion.identity;
            Quaternion rightFkAnkle = Quaternion.identity;
            MiyukiBoneRestPose rightFootRest = default;
            bool hasRightFootRest = false;

            if (solveRight)
            {
                Vector3 rightTargetChar = vmdPose.RootPositionCharSpace
                    + vmdPose.RootRotationCharSpace * (_restRightAnkleCharPos + vmdPose.RightFootIk.AnkleOffsetCharSpace);
                rightTargetWorld = rootTf.TransformPoint(rightTargetChar);
                rightTargetWorld.y = Mathf.Max(rightTargetWorld.y, minAnkleWorldY);

                hasRightFootRest = _restPoseByTransform.TryGetValue(rFoot, out rightFootRest);
                if (vmdPose.BoneLocalRotationsCharSpace != null &&
                    vmdPose.BoneLocalRotationsCharSpace.TryGetValue(HumanBodyBones.RightFoot, out Quaternion fkR))
                {
                    rightFkAnkle = fkR;
                }
                Quaternion charFootRot = Quaternion.Normalize(vmdPose.RightFootIk.AnkleRotationCharSpace * rightFkAnkle);
                rightDesiredFootWorldRot = hasRightFootRest
                    ? Quaternion.Normalize(rootTf.rotation * charFootRot * rightFootRest.initWorldRotation)
                    : Quaternion.Normalize(rootTf.rotation * charFootRot);
            }

            // Pelvis reach-drop compensation so grounded stance feet reach wide lunge / step IK targets cleanly
            if (hips != null)
            {
                float maxDrop = 0.085f * scaleRatio;
                float neededDrop = 0f;
                if (solveLeft && leftTargetWorld.y <= minAnkleWorldY + 0.06f * scaleRatio)
                {
                    neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(lUpper, lLower, lFoot, leftTargetWorld, maxDrop));
                }
                if (solveRight && rightTargetWorld.y <= minAnkleWorldY + 0.06f * scaleRatio)
                {
                    neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(rUpper, rLower, rFoot, rightTargetWorld, maxDrop));
                }
                if (neededDrop > 1e-4f)
                {
                    float maxSafeDrop = Mathf.Max(0f, (hips.localPosition.y - 0.25f) * scaleRatio);
                    float appliedDrop = Mathf.Min(neededDrop, maxSafeDrop);
                    if (appliedDrop > 1e-4f)
                    {
                        hips.position -= new Vector3(0f, appliedDrop, 0f);
                    }
                }
            }

            MiyukiBoneRestPose hipsRest = default;
            bool hasHipsRest = hips != null && _restPoseByTransform.TryGetValue(hips, out hipsRest);
            Quaternion restHipsInit = hasHipsRest ? hipsRest.initWorldRotation : Quaternion.identity;

            if (solveLeft)
            {
                Vector3 kneePoleL = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                    lUpper, lLower, lFoot, hips, rootTf,
                    leftTargetWorld, leftDesiredFootWorldRot,
                    restHipsInit, leftFootRest.initWorldRotation,
                    hasHipsRest, hasLeftFootRest);

                if (MiyukiIkController.SolveTwoBoneLegIkWorld(
                        lUpper, lLower, lFoot,
                        leftTargetWorld, kneePoleL,
                        leftDesiredFootWorldRot, 1.0f))
                {
                    _lastVmdLeftFootIkActive = true;
                }

                if (vmdPose.LeftFootIk.HasToeIk && lToes != null && _hasRestLeftToe)
                {
                    ApplyVmdToeIkSide(
                        rootTf, lFoot, lToes,
                        _restLeftAnkleCharPos, _restLeftToeCharPos,
                        vmdPose.LeftFootIk, leftFkAnkle, minToeWorldY);
                    _lastVmdLeftToeIkActive = true;
                }
                else if (lToes != null && lToes.position.y < minToeWorldY)
                {
                    Vector3 clampedToe = new Vector3(lToes.position.x, minToeWorldY, lToes.position.z);
                    MiyukiIkController.SolveOneBoneToeAimIkWorld(lFoot, lToes, clampedToe, maxAngleDeg: 35f, weight: 1f);
                }
            }

            if (solveRight)
            {
                Vector3 kneePoleR = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                    rUpper, rLower, rFoot, hips, rootTf,
                    rightTargetWorld, rightDesiredFootWorldRot,
                    restHipsInit, rightFootRest.initWorldRotation,
                    hasHipsRest, hasRightFootRest);

                if (MiyukiIkController.SolveTwoBoneLegIkWorld(
                        rUpper, rLower, rFoot,
                        rightTargetWorld, kneePoleR,
                        rightDesiredFootWorldRot, 1.0f))
                {
                    _lastVmdRightFootIkActive = true;
                }

                if (vmdPose.RightFootIk.HasToeIk && rToes != null && _hasRestRightToe)
                {
                    ApplyVmdToeIkSide(
                        rootTf, rFoot, rToes,
                        _restRightAnkleCharPos, _restRightToeCharPos,
                        vmdPose.RightFootIk, rightFkAnkle, minToeWorldY);
                    _lastVmdRightToeIkActive = true;
                }
                else if (rToes != null && rToes.position.y < minToeWorldY)
                {
                    Vector3 clampedToe = new Vector3(rToes.position.x, minToeWorldY, rToes.position.z);
                    MiyukiIkController.SolveOneBoneToeAimIkWorld(rFoot, rToes, clampedToe, maxAngleDeg: 35f, weight: 1f);
                }
            }
        }

        private static float ComputeLegReachDrop(Transform upperLeg, Transform lowerLeg, Transform foot, Vector3 targetWorld, float maxDrop)
        {
            float l1 = Vector3.Distance(upperLeg.position, lowerLeg.position);
            float l2 = Vector3.Distance(lowerLeg.position, foot.position);
            float maxReach = (l1 + l2) * 0.992f;
            if (maxReach < 0.1f) return 0f;

            Vector3 diff = targetWorld - upperLeg.position;
            float dist = diff.magnitude;
            if (dist <= maxReach) return 0f;

            float horizSq = diff.x * diff.x + diff.z * diff.z;
            float dy = upperLeg.position.y - targetWorld.y;
            if (dy <= 0.01f) return 0f;

            float reachSq = maxReach * maxReach;
            if (horizSq < reachSq)
            {
                float maxVert = Mathf.Sqrt(reachSq - horizSq);
                return Mathf.Clamp(dy - maxVert, 0f, maxDrop);
            }
            return Mathf.Clamp(dist - maxReach, 0f, maxDrop);
        }

        private void ApplyVmdToeIkSide(
            Transform rootTf,
            Transform foot,
            Transform toes,
            Vector3 restAnkleCharPos,
            Vector3 restToeCharPos,
            in VmdFootIkTarget footIk,
            Quaternion fkAnkleCharRot,
            float minToeWorldY)
        {
            Vector3 restToeFromAnkle = restToeCharPos - restAnkleCharPos;
            // Preserve FK ankle pitch/yaw when Toe IK offset is zero (dummy frame-0 keyframe in MMD exports),
            // and compose cleanly when Toe IK offset is actively animated.
            Vector3 baseToeVec = fkAnkleCharRot * restToeFromAnkle;
            Vector3 localToeOffsetChar = footIk.AnkleRotationCharSpace * (baseToeVec + footIk.ToeLocalOffsetCharSpace);
            Vector3 toeTargetWorld = foot.position + rootTf.TransformVector(localToeOffsetChar);
            toeTargetWorld.y = Mathf.Max(toeTargetWorld.y, minToeWorldY);

            MiyukiIkController.SolveOneBoneToeAimIkWorld(foot, toes, toeTargetWorld, maxAngleDeg: 65f, weight: 1.0f);

            if (Quaternion.Angle(Quaternion.identity, footIk.ToeRotationCharSpace) > 0.05f &&
                _restPoseByTransform.TryGetValue(toes, out MiyukiBoneRestPose toeRest))
            {
                Quaternion invWorld = Quaternion.Inverse(toeRest.initWorldRotation);
                Quaternion toeLocalDelta = invWorld * Quaternion.Normalize(footIk.ToeRotationCharSpace) * toeRest.initWorldRotation;
                toes.localRotation = Quaternion.Normalize(toes.localRotation * toeLocalDelta);
            }
        }

        public void ApplyOverlayFootPlanting(float dt, Transform rootTf)
        {
            ApplyDanceFootGrounding(dt, rootTf, isOverlayClamped: true, hasExplicitFootIk: false);
        }

        /// <summary>
        /// Full dance foot grounding &amp; anti-slide foot locking for both Studio and Overlay modes.
        /// Uses velocity-hysteresis contact detection, pelvis reach-drop compensation on planted stance
        /// legs, smooth release envelopes (zero pop), gentle floor sole alignment, and spin-safe knee poles.
        /// </summary>
        public void ApplyDanceFootGrounding(
            float dt,
            Transform rootTf,
            bool isOverlayClamped,
            bool hasExplicitFootIk = false)
        {
            if (dt <= 1e-5f || _hipsBone == null || rootTf == null) return;
            float rootY = rootTf.position.y;
            float scaleRatio = CurrentFootScaleRatio(rootTf);

            MiyukiBoneRestPose hipsRest = default;
            bool hasHipsRest = _restPoseByTransform.TryGetValue(_hipsBone, out hipsRest);
            Quaternion restHipsInit = hasHipsRest ? hipsRest.initWorldRotation : Quaternion.identity;

            // Phase 1: Update contact hysteresis and compute target ankle positions for both feet
            bool solveL = UpdateDanceFootContactState(
                _leftUpperLegBone, _leftLowerLegBone, _leftFootBone, _leftToesBone,
                rootY, scaleRatio, dt, isOverlayClamped, hasExplicitFootIk,
                ref _hasPrevLeftFootPos, ref _prevLeftFootWorldPos,
                ref _leftFootPlanted, ref _leftFootPlantedWorldPos, ref _leftFootLockWeight,
                out Vector3 targetAnkleL, out float ankleAboveL, out float toeAboveL);

            bool solveR = UpdateDanceFootContactState(
                _rightUpperLegBone, _rightLowerLegBone, _rightFootBone, _rightToesBone,
                rootY, scaleRatio, dt, isOverlayClamped, hasExplicitFootIk,
                ref _hasPrevRightFootPos, ref _prevRightFootWorldPos,
                ref _rightFootPlanted, ref _rightFootPlantedWorldPos, ref _rightFootLockWeight,
                out Vector3 targetAnkleR, out float ankleAboveR, out float toeAboveR);

            if (!solveL && !solveR) return;

            // Phase 2: Gentle pelvis reach-drop so lateral hip shifts over straight stance legs pin solidly
            float maxDrop = 0.035f * scaleRatio;
            float neededDrop = 0f;
            if (solveL && _leftFootLockWeight > 0.5f)
            {
                neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(_leftUpperLegBone, _leftLowerLegBone, _leftFootBone, targetAnkleL, maxDrop) * _leftFootLockWeight);
            }
            if (solveR && _rightFootLockWeight > 0.5f)
            {
                neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(_rightUpperLegBone, _rightLowerLegBone, _rightFootBone, targetAnkleR, maxDrop) * _rightFootLockWeight);
            }
            if (neededDrop > 1e-4f)
            {
                float maxSafeDrop = Mathf.Max(0f, (_hipsBone.localPosition.y - 0.25f) * scaleRatio);
                float appliedDrop = Mathf.Min(neededDrop, maxSafeDrop);
                if (appliedDrop > 1e-4f)
                {
                    _hipsBone.position -= new Vector3(0f, appliedDrop, 0f);
                }
            }

            // Phase 3: Solve 2-bone leg IK + gentle sole leveling + toe floor contact guard
            if (solveL)
            {
                SolveGroundedDanceLeg(
                    _leftUpperLegBone, _leftLowerLegBone, _leftFootBone, _leftToesBone,
                    rootTf, rootY, scaleRatio, hasExplicitFootIk,
                    restHipsInit, hasHipsRest,
                    targetAnkleL, ankleAboveL, toeAboveL, _leftFootLockWeight);
            }
            if (solveR)
            {
                SolveGroundedDanceLeg(
                    _rightUpperLegBone, _rightLowerLegBone, _rightFootBone, _rightToesBone,
                    rootTf, rootY, scaleRatio, hasExplicitFootIk,
                    restHipsInit, hasHipsRest,
                    targetAnkleR, ankleAboveR, toeAboveR, _rightFootLockWeight);
            }
        }

        private bool UpdateDanceFootContactState(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Transform toes,
            float rootY,
            float scaleRatio,
            float dt,
            bool isOverlayClamped,
            bool hasExplicitFootIk,
            ref bool hasPrevPos,
            ref Vector3 prevPos,
            ref bool isPlanted,
            ref Vector3 plantedWorldPos,
            ref float lockWeight,
            out Vector3 targetAnkle,
            out float ankleAbove,
            out float toeAbove)
        {
            targetAnkle = Vector3.zero;
            ankleAbove = 0f;
            toeAbove = 0f;
            if (upperLeg == null || lowerLeg == null || foot == null) return false;

            Vector3 curAnkle = foot.position;
            float invDt = 1f / Mathf.Max(dt, 1e-4f);
            float horizSpeed = float.MaxValue;
            float vertVel = 0f;
            if (hasPrevPos)
            {
                float dx = curAnkle.x - prevPos.x;
                float dz = curAnkle.z - prevPos.z;
                horizSpeed = Mathf.Sqrt(dx * dx + dz * dz) * invDt;
                vertVel = (curAnkle.y - prevPos.y) * invDt;
            }
            prevPos = curAnkle;
            hasPrevPos = true;

            float restAnkleWorldY = rootY + (_restFootMinLocalY * scaleRatio);
            float restToeWorldY = rootY + (_restToeMinLocalY * scaleRatio);
            ankleAbove = curAnkle.y - restAnkleWorldY;
            toeAbove = toes != null ? (toes.position.y - restToeWorldY) : ankleAbove;
            float soleAbove = Mathf.Min(ankleAbove, toeAbove);

            float enterBand = (hasExplicitFootIk ? 0.015f : 0.025f) * scaleRatio;
            float maintainBand = (hasExplicitFootIk ? 0.024f : 0.040f) * scaleRatio;
            float enterSpeed = hasExplicitFootIk ? 0.08f : (isOverlayClamped ? 0.25f : 0.22f);
            float maxDrift = hasExplicitFootIk ? 0.035f : (isOverlayClamped ? 0.18f : 0.14f);

            // While planted, maintain lock across sharp hip pops/isolations until the foot actually lifts
            // off the floor or the body steps past maxDrift (prevents premature lock break & sliding).
            bool rapidLiftoff = vertVel > 0.65f && soleAbove > 0.015f * scaleRatio;
            bool isHeelLiftReleve = (ankleAbove - toeAbove) > 0.015f * scaleRatio && ankleAbove > 0.018f * scaleRatio;
            bool contactNow = isPlanted
                ? (soleAbove < maintainBand && Vector3.Distance(curAnkle, plantedWorldPos) < maxDrift && !rapidLiftoff)
                : (soleAbove < enterBand && horizSpeed < enterSpeed && Mathf.Abs(vertVel) < 0.25f);

            if (contactNow)
            {
                if (!isPlanted)
                {
                    // Start seamlessly at curAnkle.y (clamped above floor) so landing never pops vertically,
                    // while stationary rest-pose plants lock immediately at restAnkleWorldY.
                    plantedWorldPos = curAnkle;
                    plantedWorldPos.y = Mathf.Max(curAnkle.y, restAnkleWorldY - 0.002f);
                    isPlanted = true;
                    lockWeight = 1.0f;
                }
                else
                {
                    float flatAlpha = isHeelLiftReleve
                        ? 0f
                        : 1f - Mathf.Clamp01((ankleAbove - 0.008f * scaleRatio) / Mathf.Max(1e-4f, 0.014f * scaleRatio));
                    float clampedCurY = Mathf.Max(curAnkle.y, restAnkleWorldY - 0.002f);
                    float desiredY = Mathf.Lerp(clampedCurY, restAnkleWorldY, flatAlpha);
                    if (isHeelLiftReleve && desiredY > plantedWorldPos.y)
                    {
                        plantedWorldPos.y = desiredY;
                    }
                    else
                    {
                        plantedWorldPos.y = Mathf.Lerp(plantedWorldPos.y, desiredY, 1f - Mathf.Exp(-dt * 18f));
                    }
                    lockWeight = Mathf.MoveTowards(lockWeight, 1.0f, dt / 0.04f);
                }
            }
            else
            {
                isPlanted = false;
                float releaseSec = (rapidLiftoff || soleAbove > 0.06f * scaleRatio) ? 0.042f : 0.075f;
                lockWeight = Mathf.MoveTowards(lockWeight, 0f, dt / releaseSec);
            }

            if (lockWeight <= 0.001f) return false;

            // Pass the full planted world target (floor-clamped) and let SolveTwoBoneLegIkWorld apply lockWeight once
            targetAnkle = plantedWorldPos;
            targetAnkle.y = Mathf.Max(targetAnkle.y, restAnkleWorldY - 0.002f);
            return true;
        }

        private void SolveGroundedDanceLeg(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Transform toes,
            Transform rootTf,
            float rootY,
            float scaleRatio,
            bool hasExplicitFootIk,
            Quaternion restHipsInit,
            bool hasHipsRest,
            Vector3 targetAnkle,
            float ankleAbove,
            float toeAbove,
            float lockWeight)
        {
            float restToeWorldY = rootY + (_restToeMinLocalY * scaleRatio);
            MiyukiBoneRestPose footRest = default;
            bool hasFootRest = _restPoseByTransform.TryGetValue(foot, out footRest);
            Quaternion desiredFootRot = foot.rotation;

            // Gently level flat-planted sole against horizontal floor while preserving yaw & intentional heel lift
            if (!hasExplicitFootIk && hasFootRest &&
                ankleAbove < 0.018f * scaleRatio &&
                Mathf.Abs(ankleAbove - toeAbove) < 0.016f * scaleRatio)
            {
                Quaternion footDeltaWorld = foot.rotation * Quaternion.Inverse(rootTf.rotation * footRest.initWorldRotation);
                Vector3 curUp = footDeltaWorld * Vector3.up;
                if (curUp.y > 0.70f)
                {
                    Quaternion levelDelta = Quaternion.FromToRotation(curUp, Vector3.up);
                    Quaternion leveledFootRot = Quaternion.Normalize(levelDelta * foot.rotation);
                    desiredFootRot = Quaternion.Slerp(foot.rotation, leveledFootRot, 0.65f * lockWeight);
                }
            }

            Vector3 kneePoleWorld = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                upperLeg, lowerLeg, foot, _hipsBone, rootTf,
                targetAnkle, desiredFootRot,
                restHipsInit, hasFootRest ? footRest.initWorldRotation : Quaternion.identity,
                hasHipsRest, hasFootRest);

            MiyukiIkController.SolveTwoBoneLegIkWorld(
                upperLeg,
                lowerLeg,
                foot,
                targetAnkle,
                kneePoleWorld,
                desiredFootRot,
                lockWeight);

            if (toes != null && toes.position.y < restToeWorldY - 0.002f)
            {
                Vector3 toeClamped = new Vector3(toes.position.x, restToeWorldY - 0.002f, toes.position.z);
                MiyukiIkController.SolveOneBoneToeAimIkWorld(foot, toes, toeClamped, maxAngleDeg: 35f, weight: lockWeight);
            }
        }

        public void EnsureDanceFeetAboveFloor(Transform rootTf, float clearanceMeters = 0.002f)
        {
            if (rootTf == null || _hipsBone == null || (_leftFootBone == null && _rightFootBone == null)) return;
            float rootY = rootTf.position.y;
            float scaleRatio = CurrentFootScaleRatio(rootTf);
            float lift = 0f;

            float floorMinAnkleY = rootY + ((_restFootMinLocalY * scaleRatio) - clearanceMeters);
            float lowestAnkleY = float.MaxValue;
            if (_leftFootBone != null) lowestAnkleY = Mathf.Min(lowestAnkleY, _leftFootBone.position.y);
            if (_rightFootBone != null) lowestAnkleY = Mathf.Min(lowestAnkleY, _rightFootBone.position.y);
            if (lowestAnkleY < floorMinAnkleY)
            {
                lift = Mathf.Max(lift, floorMinAnkleY - lowestAnkleY);
            }

            if (_leftToesBone != null || _rightToesBone != null)
            {
                float floorMinToeY = rootY + ((_restToeMinLocalY * scaleRatio) - clearanceMeters);
                float lowestToeY = float.MaxValue;
                if (_leftToesBone != null) lowestToeY = Mathf.Min(lowestToeY, _leftToesBone.position.y);
                if (_rightToesBone != null) lowestToeY = Mathf.Min(lowestToeY, _rightToesBone.position.y);
                if (lowestToeY < floorMinToeY)
                {
                    lift = Mathf.Max(lift, floorMinToeY - lowestToeY);
                }
            }

            if (lift > 1e-5f)
            {
                _hipsBone.position += new Vector3(0f, lift, 0f);
            }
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
        {
            _touchColliderActive = active;
            if (active &&
                !float.IsNaN(worldPos.x) && !float.IsNaN(worldPos.y) && !float.IsNaN(worldPos.z) &&
                !float.IsInfinity(worldPos.x) && !float.IsInfinity(worldPos.y) && !float.IsInfinity(worldPos.z))
            {
                _touchColliderGoalWorldPos = worldPos;
            }
            else if (!active && rootTf != null)
            {
                _touchColliderGoalWorldPos = rootTf.position + new Vector3(0f, 10f, 0f);
            }
        }

        public void EnsureTouchSpringCollider(
            Vrm10Instance vrmInstance,
            float upperChestRadius = 0.076f,
            float shoulderRadius = 0.056f,
            float upperChestSphereRadius = -1f)
        {
            if (vrmInstance == null) return;

            Transform rootTf = vrmInstance.transform;
            Transform existingTf = FindDescendantRecursive(rootTf, TouchSpringColliderObjectName);
            GameObject colGo = existingTf != null ? existingTf.gameObject : null;
            if (colGo == null)
            {
                colGo = new GameObject(TouchSpringColliderObjectName);
                colGo.transform.SetParent(rootTf, false);
                colGo.transform.position = rootTf.position + new Vector3(0f, 10f, 0f);
            }

            _touchSpringColliderTransform = colGo.transform;
            _touchColliderCurrentWorldPos = colGo.transform.position;
            _touchColliderGoalWorldPos = colGo.transform.position;

            _touchSpringCollider = colGo.GetComponent<VRM10SpringBoneCollider>()
                ?? colGo.AddComponent<VRM10SpringBoneCollider>();
            _touchSpringCollider.ColliderType = VRM10SpringBoneColliderTypes.Sphere;
            _touchSpringCollider.Radius = 0.068f;
            _touchSpringCollider.Offset = Vector3.zero;

            _touchSpringColliderGroup = colGo.GetComponent<VRM10SpringBoneColliderGroup>()
                ?? colGo.AddComponent<VRM10SpringBoneColliderGroup>();
            _touchSpringColliderGroup.Name = "CG_MiyukiTouchSpring";
            if (_touchSpringColliderGroup.Colliders == null)
            {
                _touchSpringColliderGroup.Colliders = new List<VRM10SpringBoneCollider>();
            }
            if (!_touchSpringColliderGroup.Colliders.Contains(_touchSpringCollider))
            {
                _touchSpringColliderGroup.Colliders.Add(_touchSpringCollider);
            }

            if (vrmInstance.SpringBone != null)
            {
                if (!vrmInstance.SpringBone.ColliderGroups.Contains(_touchSpringColliderGroup))
                {
                    vrmInstance.SpringBone.ColliderGroups.Add(_touchSpringColliderGroup);
                }

                foreach (Vrm10InstanceSpringBone.Spring spring in vrmInstance.SpringBone.Springs)
                {
                    if (spring?.ColliderGroups != null && !spring.ColliderGroups.Contains(_touchSpringColliderGroup))
                    {
                        spring.ColliderGroups.Add(_touchSpringColliderGroup);
                    }
                }
            }

            float sphereRad = upperChestSphereRadius > 0f ? upperChestSphereRadius : (upperChestRadius + 0.008f);
            EnsureSeatedStageSpringColliders(vrmInstance, rootTf, upperChestRadius, sphereRad, shoulderRadius);
            _touchColliderPendingReconstruct = true;
        }

        private void EnsureSeatedStageSpringColliders(
            Vrm10Instance vrmInstance,
            Transform rootTf,
            float upperChestCapsuleRadius,
            float upperChestSphereRadius,
            float shoulderRadius)
        {
            if (vrmInstance == null || vrmInstance.SpringBone == null || rootTf == null) return;

            VRM10SpringBoneColliderGroup CreateStageCollider(
                string objName,
                string groupName,
                VRM10SpringBoneColliderTypes colType,
                float radius,
                Vector3 initialLocalPos,
                Vector3 normalOrTail,
                out Transform tfOut)
            {
                Transform existing = FindDescendantRecursive(rootTf, objName);
                GameObject go = existing != null ? existing.gameObject : new GameObject(objName);
                if (existing == null)
                {
                    go.transform.SetParent(rootTf, false);
                    go.transform.localPosition = initialLocalPos;
                }
                tfOut = go.transform;
                var col = go.GetComponent<VRM10SpringBoneCollider>() ?? go.AddComponent<VRM10SpringBoneCollider>();
                col.ColliderType = colType;
                col.Radius = radius;
                col.Offset = Vector3.zero;
                if (colType == VRM10SpringBoneColliderTypes.Plane)
                {
                    col.Normal = normalOrTail.normalized;
                }
                else
                {
                    col.Tail = normalOrTail;
                }
                var grp = go.GetComponent<VRM10SpringBoneColliderGroup>() ?? go.AddComponent<VRM10SpringBoneColliderGroup>();
                grp.Name = groupName;
                grp.Colliders ??= new List<VRM10SpringBoneCollider>();
                if (!grp.Colliders.Contains(col)) grp.Colliders.Add(col);
                if (!vrmInstance.SpringBone.ColliderGroups.Contains(grp)) vrmInstance.SpringBone.ColliderGroups.Add(grp);
                return grp;
            }

            VRM10SpringBoneColliderGroup CreateBoneColliderChain(
                Transform bone,
                string objName,
                string groupName,
                Vector3[] offsets,
                Vector3[] tails,
                float[] radii,
                VRM10SpringBoneColliderTypes[] types)
            {
                if (bone == null) return null;
                Transform existing = bone.Find(objName);
                GameObject go = existing != null ? existing.gameObject : new GameObject(objName);
                if (existing == null)
                {
                    go.transform.SetParent(bone, false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                }

                var grp = go.GetComponent<VRM10SpringBoneColliderGroup>() ?? go.AddComponent<VRM10SpringBoneColliderGroup>();
                grp.Name = groupName;
                grp.Colliders ??= new List<VRM10SpringBoneCollider>();

                VRM10SpringBoneCollider[] existingCols = go.GetComponents<VRM10SpringBoneCollider>();
                for (int i = 0; i < offsets.Length; i++)
                {
                    VRM10SpringBoneCollider col = i < existingCols.Length
                        ? existingCols[i]
                        : go.AddComponent<VRM10SpringBoneCollider>();
                    col.ColliderType = types[i];
                    col.Offset = offsets[i];
                    col.Tail = tails[i];
                    col.Radius = radii[i];
                    if (!grp.Colliders.Contains(col)) grp.Colliders.Add(col);
                }

                if (!vrmInstance.SpringBone.ColliderGroups.Contains(grp)) vrmInstance.SpringBone.ColliderGroups.Add(grp);
                return grp;
            }

            // Analytical Cozy Study Desk & Chair SpringBone Colliders (Wardrobe 2.0 U1):
            // Preserves CG_StageDeskSurface, CG_StageDeskTopPlane (Y<=0.715m), CG_StageChairBack (Z<=-0.187m),
            // CG_StageAsmrArmBolster, and CG_StageAsmrWristCuffGuard while upgrading desk/backrest to multi-capsule
            // geometry and adding CG_StageChairSeat (Y<=0.450m) & CG_StageChairArmrests (X=+-0.265m).
            VRM10SpringBoneColliderGroup CreateStageColliderChain(
                string objName,
                string groupName,
                Vector3 initialLocalPos,
                Vector3[] offsets,
                Vector3[] tails,
                float[] radii,
                VRM10SpringBoneColliderTypes[] types,
                out Transform tfOut)
            {
                Transform existing = FindDescendantRecursive(rootTf, objName);
                GameObject go = existing != null ? existing.gameObject : new GameObject(objName);
                if (existing == null)
                {
                    go.transform.SetParent(rootTf, false);
                    go.transform.localPosition = initialLocalPos;
                }
                tfOut = go.transform;

                var grp = go.GetComponent<VRM10SpringBoneColliderGroup>() ?? go.AddComponent<VRM10SpringBoneColliderGroup>();
                grp.Name = groupName;
                grp.Colliders ??= new List<VRM10SpringBoneCollider>();

                VRM10SpringBoneCollider[] existingCols = go.GetComponents<VRM10SpringBoneCollider>();
                for (int i = 0; i < offsets.Length; i++)
                {
                    VRM10SpringBoneCollider col = i < existingCols.Length
                        ? existingCols[i]
                        : go.AddComponent<VRM10SpringBoneCollider>();
                    col.ColliderType = types[i];
                    col.Offset = offsets[i];
                    if (types[i] == VRM10SpringBoneColliderTypes.Plane)
                    {
                        col.Normal = tails[i].normalized;
                    }
                    else
                    {
                        col.Tail = tails[i];
                    }
                    col.Radius = radii[i];
                    if (!grp.Colliders.Contains(col)) grp.Colliders.Add(col);
                }

                if (!vrmInstance.SpringBone.ColliderGroups.Contains(grp)) vrmInstance.SpringBone.ColliderGroups.Add(grp);
                return grp;
            }

            // Desk front-edge capsule + tabletop slab capsule (top Y = 0.675 + 0.040 = 0.715m, never protrudes above 0.715m)
            VRM10SpringBoneColliderGroup deskGrp = CreateStageColliderChain(
                "MiyukiDeskSurfaceCollider", "CG_StageDeskSurface",
                new Vector3(0f, 12f, 0f),
                new[] { new Vector3(-0.72f, 0f, 0f), new Vector3(-0.72f, -0.025f, 0.14f) },
                new[] { new Vector3(0.72f, 0f, 0f), new Vector3(0.72f, -0.025f, 0.14f) },
                new[] { 0.040f, 0.040f },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule },
                out _deskSpringColliderTransform);

            VRM10SpringBoneColliderGroup deskPlaneGrp = CreateStageCollider(
                "MiyukiDeskTopPlaneCollider", "CG_StageDeskTopPlane",
                VRM10SpringBoneColliderTypes.Plane, 0.0f, new Vector3(0f, -10f, 0f), Vector3.up, out _deskTopPlaneColliderTransform);

            // Chair backrest dual capsules (lower Y=0.68 front=-0.187m; upper Y=0.90 recessed 2.5cm so back hair settles cleanly behind shoulders after ASMR)
            VRM10SpringBoneColliderGroup chairGrp = CreateStageColliderChain(
                "MiyukiChairBackCollider", "CG_StageChairBack",
                new Vector3(0f, 12f, 0f),
                new[] { new Vector3(-0.18f, -0.06f, 0f), new Vector3(-0.18f, 0.16f, -0.025f) },
                new[] { new Vector3(0.18f, -0.06f, 0f), new Vector3(0.18f, 0.16f, -0.025f) },
                new[] { 0.068f, 0.068f },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule },
                out _chairBackSpringColliderTransform);

            // Chair seat cushion capsule (top Y = 0.415 + 0.035 = 0.450m)
            VRM10SpringBoneColliderGroup chairSeatGrp = CreateStageColliderChain(
                "MiyukiChairSeatCollider", "CG_StageChairSeat",
                new Vector3(0f, 12f, 0f),
                new[] { new Vector3(-0.18f, 0f, 0f) },
                new[] { new Vector3(0.18f, 0f, 0f) },
                new[] { 0.035f },
                new[] { VRM10SpringBoneColliderTypes.Capsule },
                out _chairSeatSpringColliderTransform);

            // Chair left & right armrests (X = +-0.265m, Y = 0.640m, Z = [-0.24, +0.02], radius = 0.042m)
            VRM10SpringBoneColliderGroup chairArmrestsGrp = CreateStageColliderChain(
                "MiyukiChairArmrestsCollider", "CG_StageChairArmrests",
                new Vector3(0f, 12f, 0f),
                new[] { new Vector3(-0.265f, 0f, -0.13f), new Vector3(0.265f, 0f, -0.13f) },
                new[] { new Vector3(-0.265f, 0f, 0.13f), new Vector3(0.265f, 0f, 0.13f) },
                new[] { 0.042f, 0.042f },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule },
                out _chairArmrestsSpringColliderTransform);

            VRM10SpringBoneColliderGroup asmrArmBolsterGrp = CreateStageCollider(
                "MiyukiAsmrArmBolsterCollider", "CG_StageAsmrArmBolster",
                VRM10SpringBoneColliderTypes.Capsule, 0.072f, new Vector3(0f, 12f, 0f), new Vector3(0.28f, 0f, 0f), out _asmrArmBolsterColliderTransform);
            if (_asmrArmBolsterColliderTransform != null)
            {
                var bolsterCol = _asmrArmBolsterColliderTransform.GetComponent<VRM10SpringBoneCollider>();
                if (bolsterCol != null)
                {
                    bolsterCol.Offset = new Vector3(-0.28f, 0f, 0f);
                    bolsterCol.Tail = new Vector3(0.28f, 0f, 0f);
                }
            }
            VRM10SpringBoneColliderGroup asmrWristCuffGuardGrp = CreateStageCollider(
                "MiyukiAsmrWristCuffGuardCollider", "CG_StageAsmrWristCuffGuard",
                VRM10SpringBoneColliderTypes.Capsule, 0.098f, new Vector3(0f, 12f, 0f), new Vector3(0.08f, 0f, 0f), out _asmrWristCuffGuardTransform);
            if (_asmrWristCuffGuardTransform != null)
            {
                var cuffCol = _asmrWristCuffGuardTransform.GetComponent<VRM10SpringBoneCollider>();
                if (cuffCol != null)
                {
                    cuffCol.Offset = new Vector3(-0.22f, 0f, 0f);
                    cuffCol.Tail = new Vector3(0.08f, 0f, 0f);
                }
            }
            _stageColliderGroupCount = 7;

            _bodyHairGroupsScratch.Clear();
            void AddBodyChain(VRM10SpringBoneColliderGroup g) { if (g != null) _bodyHairGroupsScratch.Add(g); }

            AddBodyChain(CreateBoneColliderChain(
                _chestBone, "MiyukiChestSpringColliders", "CG_BodyChestChain",
                new[] { new Vector3(0f, 0.08f, -0.018f), new Vector3(-0.048f, 0.08f, -0.012f) },
                new[] { new Vector3(0f, -0.08f, -0.022f), new Vector3(0.048f, 0.08f, -0.012f) },
                new[] { 0.092f, 0.078f },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule }));

            AddBodyChain(CreateBoneColliderChain(
                _upperChestBone, "MiyukiUpperChestSpringColliders", "CG_BodyUpperChestChain",
                new[] { new Vector3(-0.055f, 0.025f, -0.015f), new Vector3(0f, 0.01f, -0.024f) },
                new[] { new Vector3(0.055f, 0.025f, -0.015f), Vector3.zero },
                new[] { upperChestCapsuleRadius, upperChestSphereRadius },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));

            AddBodyChain(CreateBoneColliderChain(
                _leftShoulderBone, "MiyukiLeftShoulderSpringColliders", "CG_BodyLeftShoulder",
                new[] { new Vector3(0.015f, 0.005f, -0.005f) },
                new[] { Vector3.zero },
                new[] { shoulderRadius },
                new[] { VRM10SpringBoneColliderTypes.Sphere }));

            AddBodyChain(CreateBoneColliderChain(
                _rightShoulderBone, "MiyukiRightShoulderSpringColliders", "CG_BodyRightShoulder",
                new[] { new Vector3(-0.015f, 0.005f, -0.005f) },
                new[] { Vector3.zero },
                new[] { shoulderRadius },
                new[] { VRM10SpringBoneColliderTypes.Sphere }));

            if (_leftUpperArmBone != null && _leftLowerArmBone != null)
            {
                Vector3 tailL = _leftUpperArmBone.InverseTransformPoint(_leftLowerArmBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _leftUpperArmBone, "MiyukiLeftUpperArmSpringColliders", "CG_BodyLeftUpperArm",
                    new[] { Vector3.zero, tailL * 0.5f },
                    new[] { tailL, Vector3.zero },
                    new[] { 0.060f, 0.062f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_rightUpperArmBone != null && _rightLowerArmBone != null)
            {
                Vector3 tailR = _rightUpperArmBone.InverseTransformPoint(_rightLowerArmBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _rightUpperArmBone, "MiyukiRightUpperArmSpringColliders", "CG_BodyRightUpperArm",
                    new[] { Vector3.zero, tailR * 0.5f },
                    new[] { tailR, Vector3.zero },
                    new[] { 0.060f, 0.062f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_leftLowerArmBone != null && _leftHandBone != null)
            {
                Vector3 tailLoL = _leftLowerArmBone.InverseTransformPoint(_leftHandBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _leftLowerArmBone, "MiyukiLeftLowerArmSpringColliders", "CG_BodyLeftLowerArm",
                    new[] { Vector3.zero, tailLoL * 0.80f },
                    new[] { tailLoL, Vector3.zero },
                    new[] { 0.056f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_rightLowerArmBone != null && _rightHandBone != null)
            {
                Vector3 tailLoR = _rightLowerArmBone.InverseTransformPoint(_rightHandBone.position);
                AddBodyChain(CreateBoneColliderChain(
                    _rightLowerArmBone, "MiyukiRightLowerArmSpringColliders", "CG_BodyRightLowerArm",
                    new[] { Vector3.zero, tailLoR * 0.80f },
                    new[] { tailLoR, Vector3.zero },
                    new[] { 0.056f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            AddBodyChain(CreateBoneColliderChain(
                _leftHandBone, "MiyukiLeftHandSpringColliders", "CG_BodyLeftHand",
                new[] { new Vector3(0f, 0.045f, 0f) },
                new[] { new Vector3(0f, 0.09f, 0f) },
                new[] { 0.044f },
                new[] { VRM10SpringBoneColliderTypes.Capsule }));

            AddBodyChain(CreateBoneColliderChain(
                _rightHandBone, "MiyukiRightHandSpringColliders", "CG_BodyRightHand",
                new[] { new Vector3(0f, 0.045f, 0f) },
                new[] { new Vector3(0f, 0.09f, 0f) },
                new[] { 0.044f },
                new[] { VRM10SpringBoneColliderTypes.Capsule }));

            // Turn-Safe Hair & Shoulder Collider Groups:
            // Pose-invariant (computed from cached rest poses when available) and precision-fitted to the
            // anatomical body shell with zero rest-pose hair/cord penetration while sealing cheeks, neck,
            // collarbone slope, rear deltoid caps, upper-back scapulae, and torso spine during 360-deg turns.
            _turnSafeGroupsScratch.Clear();
            void AddTurnSafe(VRM10SpringBoneColliderGroup g)
            {
                if (g != null)
                {
                    _turnSafeGroupsScratch.Add(g);
                    _bodyHairGroupsScratch.Add(g);
                }
            }

            Vector3 CharDeltaToBoneLocal(Transform bone, Vector3 charOffsetFromBone)
            {
                if (bone != null && _restPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose bp))
                {
                    Vector3 local = Quaternion.Inverse(bp.initWorldRotation) * charOffsetFromBone;
                    Vector3 bs = bone.lossyScale;
                    Vector3 rs = rootTf.lossyScale;
                    if (Mathf.Abs(bs.x) > 1e-4f && Mathf.Abs(bs.y) > 1e-4f && Mathf.Abs(bs.z) > 1e-4f)
                    {
                        local.x *= rs.x / bs.x;
                        local.y *= rs.y / bs.y;
                        local.z *= rs.z / bs.z;
                    }
                    return local;
                }
                return bone.InverseTransformPoint(bone.position + rootTf.TransformVector(charOffsetFromBone));
            }

            Vector3 LerpBonePointInLocal(Transform bone, Transform targetBone, float lerpT, Vector3 charOffset)
            {
                if (bone != null && targetBone != null &&
                    _restPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose bp) &&
                    _restPoseByTransform.TryGetValue(targetBone, out MiyukiBoneRestPose tp))
                {
                    Vector3 charDelta = (tp.restCharPosition - bp.restCharPosition) * lerpT + charOffset;
                    return CharDeltaToBoneLocal(bone, charDelta);
                }
                Vector3 worldPt = targetBone != null
                    ? Vector3.Lerp(bone.position, targetBone.position, lerpT) + rootTf.TransformVector(charOffset)
                    : bone.position + rootTf.TransformVector(charOffset);
                return bone.InverseTransformPoint(worldPt);
            }

            if (_neckBone != null)
            {
                Vector3 neckStart = CharDeltaToBoneLocal(_neckBone, new Vector3(0f, -0.004f, 0.002f));
                Vector3 neckTop = _headBone != null
                    ? LerpBonePointInLocal(_neckBone, _headBone, 1.0f, new Vector3(0f, 0.002f, -0.002f))
                    : CharDeltaToBoneLocal(_neckBone, new Vector3(0f, 0.074f, -0.002f));
                Vector3 collarOrigin = CharDeltaToBoneLocal(_neckBone, new Vector3(0f, -0.006f, -0.004f));
                Vector3 leftCollarTail = _leftUpperArmBone != null
                    ? LerpBonePointInLocal(_neckBone, _leftUpperArmBone, 0.62f, new Vector3(0f, -0.008f, -0.010f))
                    : CharDeltaToBoneLocal(_neckBone, new Vector3(-0.067f, -0.034f, -0.012f));
                Vector3 rightCollarTail = _rightUpperArmBone != null
                    ? LerpBonePointInLocal(_neckBone, _rightUpperArmBone, 0.62f, new Vector3(0f, -0.008f, -0.010f))
                    : CharDeltaToBoneLocal(_neckBone, new Vector3(0.067f, -0.034f, -0.012f));

                AddTurnSafe(CreateBoneColliderChain(
                    _neckBone, "MiyukiTurnSafeNeckCollarColliders", "CG_TurnSafeNeckCollar",
                    new[] { neckStart, collarOrigin, collarOrigin },
                    new[] { neckTop, leftCollarTail, rightCollarTail },
                    new[] { 0.048f, 0.040f, 0.040f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule }));
            }

            if (_headBone != null)
            {
                Vector3 jawCenter = CharDeltaToBoneLocal(_headBone, new Vector3(0f, 0.050f, 0.004f));
                Vector3 cheekL = CharDeltaToBoneLocal(_headBone, new Vector3(-0.036f, 0.082f, -0.002f));
                Vector3 cheekR = CharDeltaToBoneLocal(_headBone, new Vector3(0.036f, 0.082f, -0.002f));

                AddTurnSafe(CreateBoneColliderChain(
                    _headBone, "MiyukiTurnSafeHeadCheekColliders", "CG_TurnSafeHeadCheek",
                    new[] { jawCenter, cheekL },
                    new[] { Vector3.zero, cheekR },
                    new[] { 0.068f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Sphere, VRM10SpringBoneColliderTypes.Capsule }));
            }

            float capRad = Mathf.Clamp(shoulderRadius * 0.68f, 0.034f, 0.042f);
            float rearDeltoidRad = Mathf.Clamp(shoulderRadius * 0.70f, 0.036f, 0.042f);

            if (_leftShoulderBone != null)
            {
                Vector3 capStartL = CharDeltaToBoneLocal(_leftShoulderBone, new Vector3(0f, -0.008f, -0.008f));
                Vector3 tailDeltoidL = _leftUpperArmBone != null
                    ? LerpBonePointInLocal(_leftShoulderBone, _leftUpperArmBone, 0.74f, new Vector3(0f, -0.014f, -0.018f))
                    : CharDeltaToBoneLocal(_leftShoulderBone, new Vector3(-0.064f, -0.025f, -0.018f));
                Vector3 rearCapL = _leftUpperArmBone != null
                    ? LerpBonePointInLocal(_leftShoulderBone, _leftUpperArmBone, 1.0f, new Vector3(0.018f, -0.018f, -0.024f))
                    : CharDeltaToBoneLocal(_leftShoulderBone, new Vector3(-0.068f, -0.033f, -0.024f));

                AddTurnSafe(CreateBoneColliderChain(
                    _leftShoulderBone, "MiyukiTurnSafeLeftShoulderCapColliders", "CG_TurnSafeLeftShoulderCap",
                    new[] { capStartL, rearCapL },
                    new[] { tailDeltoidL, Vector3.zero },
                    new[] { capRad, rearDeltoidRad },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_rightShoulderBone != null)
            {
                Vector3 capStartR = CharDeltaToBoneLocal(_rightShoulderBone, new Vector3(0f, -0.008f, -0.008f));
                Vector3 tailDeltoidR = _rightUpperArmBone != null
                    ? LerpBonePointInLocal(_rightShoulderBone, _rightUpperArmBone, 0.74f, new Vector3(0f, -0.014f, -0.018f))
                    : CharDeltaToBoneLocal(_rightShoulderBone, new Vector3(0.064f, -0.025f, -0.018f));
                Vector3 rearCapR = _rightUpperArmBone != null
                    ? LerpBonePointInLocal(_rightShoulderBone, _rightUpperArmBone, 1.0f, new Vector3(-0.018f, -0.018f, -0.024f))
                    : CharDeltaToBoneLocal(_rightShoulderBone, new Vector3(0.068f, -0.033f, -0.024f));

                AddTurnSafe(CreateBoneColliderChain(
                    _rightShoulderBone, "MiyukiTurnSafeRightShoulderCapColliders", "CG_TurnSafeRightShoulderCap",
                    new[] { capStartR, rearCapR },
                    new[] { tailDeltoidR, Vector3.zero },
                    new[] { capRad, rearDeltoidRad },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (_upperChestBone != null)
            {
                Vector3 scapL = CharDeltaToBoneLocal(_upperChestBone, new Vector3(-0.058f, 0.038f, -0.020f));
                Vector3 scapR = CharDeltaToBoneLocal(_upperChestBone, new Vector3(0.058f, 0.038f, -0.020f));
                Vector3 midBackL = CharDeltaToBoneLocal(_upperChestBone, new Vector3(-0.062f, -0.022f, -0.020f));
                Vector3 midBackR = CharDeltaToBoneLocal(_upperChestBone, new Vector3(0.062f, -0.022f, -0.020f));

                AddTurnSafe(CreateBoneColliderChain(
                    _upperChestBone, "MiyukiTurnSafeUpperBackColliders", "CG_TurnSafeUpperBack",
                    new[] { scapL, midBackL },
                    new[] { scapR, midBackR },
                    new[] { 0.052f, 0.068f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule }));
            }

            Transform spineOrChest = _spineBone ?? _chestBone;
            if (spineOrChest != null)
            {
                Vector3 lumbarBot = CharDeltaToBoneLocal(spineOrChest, new Vector3(0f, -0.012f, -0.014f));
                Vector3 lumbarTop = CharDeltaToBoneLocal(spineOrChest, new Vector3(0f, 0.125f, -0.014f));

                AddTurnSafe(CreateBoneColliderChain(
                    spineOrChest, "MiyukiTurnSafeTorsoSpineColliders", "CG_TurnSafeTorsoSpine",
                    new[] { lumbarBot },
                    new[] { lumbarTop },
                    new[] { 0.074f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule }));
            }

            _turnSafeColliderGroupCount = _turnSafeGroupsScratch.Count;
            _hairSpringJoints.Clear();

            foreach (Vrm10InstanceSpringBone.Spring spring in vrmInstance.SpringBone.Springs)
            {
                if (spring?.ColliderGroups == null) continue;
                string sName = spring.Name ?? string.Empty;
                bool hasCordJoint = false;
                if (spring.Joints != null)
                {
                    for (int j = 0; j < spring.Joints.Count; j++)
                    {
                        var jnt = spring.Joints[j];
                        if (jnt != null && jnt.name.IndexOf("J_Sec_Cord", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            hasCordJoint = true;
                            break;
                        }
                    }
                }

                bool isHairOrCord =
                    hasCordJoint ||
                    sName.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairWisp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairBang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairAhoge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("Cord", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("IdolRibbon", StringComparison.OrdinalIgnoreCase) >= 0;

                if (isHairOrCord)
                {
                    for (int g = 0; g < _bodyHairGroupsScratch.Count; g++)
                    {
                        if (!spring.ColliderGroups.Contains(_bodyHairGroupsScratch[g]))
                        {
                            spring.ColliderGroups.Add(_bodyHairGroupsScratch[g]);
                        }
                    }
                    if (!spring.ColliderGroups.Contains(deskPlaneGrp)) spring.ColliderGroups.Add(deskPlaneGrp);
                    if (asmrArmBolsterGrp != null && !spring.ColliderGroups.Contains(asmrArmBolsterGrp)) spring.ColliderGroups.Add(asmrArmBolsterGrp);
                    if (asmrWristCuffGuardGrp != null &&
                        sName.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) < 0 &&
                        !spring.ColliderGroups.Contains(asmrWristCuffGuardGrp))
                    {
                        spring.ColliderGroups.Add(asmrWristCuffGuardGrp);
                    }

                    if (spring.Joints != null)
                    {
                        for (int j = 0; j < spring.Joints.Count; j++)
                        {
                            VRM10SpringBoneJoint jnt = spring.Joints[j];
                            if (jnt == null) continue;
                            Vector3 gDir = jnt.m_gravityDir;
                            Quaternion limOff = jnt.m_limitSpaceOffset;
                            if (limOff.x == 0f && limOff.y == 0f && limOff.z == 0f && limOff.w == 0f)
                            {
                                limOff = Quaternion.identity;
                            }
                            _hairSpringJoints.Add(new HairSpringJointCache
                            {
                                JointTransform = jnt.transform,
                                BaseStiffness = jnt.m_stiffnessForce,
                                BaseGravityPower = jnt.m_gravityPower,
                                BaseGravityDir = new Unity.Mathematics.float3(gDir.x, gDir.y, gDir.z),
                                BaseDrag = jnt.m_dragForce,
                                BaseRadius = jnt.m_jointRadius,
                                BaseAngleLimitType = (float)jnt.m_anglelimitType,
                                BaseAngleLimit1 = jnt.m_pitch,
                                BaseAngleLimit2 = jnt.m_yaw,
                                BaseAngleLimitOffset = new Unity.Mathematics.quaternion(limOff.x, limOff.y, limOff.z, limOff.w)
                            });
                        }
                    }
                }

                bool isSkirtOrRibbon =
                    sName.IndexOf("Skirt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("IdolRibbon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("Tie", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isRearOrSideHair =
                    sName.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isBangOrAhoge =
                    sName.IndexOf("HairBang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sName.IndexOf("HairAhoge", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!isBangOrAhoge && (isSkirtOrRibbon || isRearOrSideHair || hasCordJoint))
                {
                    if (!spring.ColliderGroups.Contains(deskGrp)) spring.ColliderGroups.Add(deskGrp);
                    if (!spring.ColliderGroups.Contains(chairGrp)) spring.ColliderGroups.Add(chairGrp);
                    if (chairSeatGrp != null && !spring.ColliderGroups.Contains(chairSeatGrp)) spring.ColliderGroups.Add(chairSeatGrp);
                    if (chairArmrestsGrp != null && !spring.ColliderGroups.Contains(chairArmrestsGrp)) spring.ColliderGroups.Add(chairArmrestsGrp);
                }
            }
        }

        /// <summary>
        /// Zero-GC angular-velocity-aware SpringBone spin stabilizer: smoothly raises hair drag,
        /// stiffness, and collider hit-radius during rapid 180/360-degree K-pop turns (&gt; 120 deg/s)
        /// so Verlet hair chains cannot tunnel across neck/shoulder colliders, then relaxes cleanly.
        /// </summary>
        private int _springBoneTickInterval = 1;
        private int _springBoneTickCounter;
        private bool _wasSpringBoneTickThrottled;

        public int SpringBoneTickInterval => _springBoneTickInterval;

        public void SetSpringBoneTickInterval(int interval)
        {
            _springBoneTickInterval = Mathf.Clamp(interval, 1, 4);
        }

        public void StepTurnSafeSpringBoneDamping(
            float dt,
            Transform rootTf,
            Vrm10Instance vrmInstance,
            bool isVrmRuntimeReady,
            bool isDancing,
            bool isPoseFrozen = false)
        {
            if (rootTf == null || dt <= 1e-5f || isPoseFrozen) return;

            // F8 Longevity SpringBone tick governor: throttles hair/cloth writeback on Eco/Survival/Hibernated tiers
            // while never degrading dance fidelity or Option 1 Visible-Hands ASMR stability.
            if (Application.isPlaying && isVrmRuntimeReady && vrmInstance?.Runtime?.SpringBone != null)
            {
                bool allowThrottle = _springBoneTickInterval > 1 && !isDancing && !IsAsmrHeadRestPoseActive;
                if (allowThrottle)
                {
                    _springBoneTickCounter = (_springBoneTickCounter + 1) % _springBoneTickInterval;
                    bool skipWriteback = _springBoneTickCounter != 0;
                    vrmInstance.Runtime.SpringBone.SetModelLevel(
                        vrmInstance.transform,
                        new BlittableModelLevel(stopSpringBoneWriteback: skipWriteback));
                    _wasSpringBoneTickThrottled = true;
                }
                else if (_wasSpringBoneTickThrottled)
                {
                    vrmInstance.Runtime.SpringBone.SetModelLevel(
                        vrmInstance.transform,
                        new BlittableModelLevel(stopSpringBoneWriteback: false));
                    _wasSpringBoneTickThrottled = false;
                    _springBoneTickCounter = 0;
                }
            }

            Quaternion invRoot = Quaternion.Inverse(rootTf.rotation);
            Quaternion curHeadChar = _headBone != null ? Quaternion.Normalize(invRoot * _headBone.rotation) : Quaternion.identity;
            Quaternion curHipsChar = _hipsBone != null ? Quaternion.Normalize(invRoot * _hipsBone.rotation) : Quaternion.identity;

            float turnSpeedDeg = 0f;
            if (_hasPrevTurnQuats)
            {
                float safeDt = Mathf.Max(dt, 1e-4f);
                float headSpeed = _headBone != null ? Quaternion.Angle(_prevHeadCharRot, curHeadChar) / safeDt : 0f;
                float hipsSpeed = _hipsBone != null ? Quaternion.Angle(_prevHipsCharRot, curHipsChar) / safeDt : 0f;
                turnSpeedDeg = Mathf.Min(1080f, Mathf.Max(headSpeed, hipsSpeed));
            }
            _prevHeadCharRot = curHeadChar;
            _prevHipsCharRot = curHipsChar;
            _hasPrevTurnQuats = true;

            float speedAlpha = 1f - Mathf.Exp(-dt * 14f);
            _smoothedTurnSpeedDegPerSec = Mathf.Lerp(_smoothedTurnSpeedDegPerSec, turnSpeedDeg, speedAlpha);

            float rawFactor = isDancing
                ? Mathf.Clamp01((_smoothedTurnSpeedDegPerSec - 120f) / 260f)
                : Mathf.Clamp01((_smoothedTurnSpeedDegPerSec - 180f) / 300f);

            float dampRate = rawFactor >= _currentHairTurnDamping01 ? 18f : 7.5f;
            _currentHairTurnDamping01 = Mathf.Lerp(_currentHairTurnDamping01, rawFactor, 1f - Mathf.Exp(-dt * dampRate));
            if (_currentHairTurnDamping01 < 0.003f && rawFactor <= 0.001f)
            {
                _currentHairTurnDamping01 = 0f;
            }

            if (!Application.isPlaying || !isVrmRuntimeReady || vrmInstance?.Runtime?.SpringBone == null || _hairSpringJoints.Count == 0)
            {
                return;
            }

            bool shouldWrite = _currentHairTurnDamping01 > 0.001f || _appliedTurnDampingLastFrame;
            if (!shouldWrite) return;

            IVrm10SpringBoneRuntime sbRuntime = vrmInstance.Runtime.SpringBone;
            float f = _currentHairTurnDamping01;
            for (int i = 0; i < _hairSpringJoints.Count; i++)
            {
                HairSpringJointCache jc = _hairSpringJoints[i];
                if (jc.JointTransform == null) continue;

                float targetDrag = Mathf.Lerp(jc.BaseDrag, Mathf.Clamp(Mathf.Max(jc.BaseDrag, 0.72f), 0.35f, 0.84f), f);
                float targetStiff = jc.BaseStiffness * (1f + 0.45f * f);
                float targetRadius = jc.BaseRadius + 0.004f * f;

                sbRuntime.SetJointLevel(
                    jc.JointTransform,
                    new BlittableJointMutable(
                        stiffnessForce: targetStiff,
                        gravityPower: jc.BaseGravityPower,
                        gravityDir: jc.BaseGravityDir,
                        dragForce: targetDrag,
                        radius: targetRadius,
                        angleLimitType: jc.BaseAngleLimitType,
                        angleLimit1: jc.BaseAngleLimit1,
                        angleLimit2: jc.BaseAngleLimit2,
                        angleLimitOffset: jc.BaseAngleLimitOffset));
            }
            _appliedTurnDampingLastFrame = f > 0.001f;
        }

        public void EnsureTouchSpringColliderReconstructedIfReady(Vrm10Instance vrmInstance, bool isVrmRuntimeReady)
        {
            if (!_touchColliderPendingReconstruct || !isVrmRuntimeReady || vrmInstance == null) return;
            _touchColliderPendingReconstruct = false;
            try
            {
                vrmInstance.Runtime?.SpringBone?.ReconstructSpringBone();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiAvatarPoseCompositor] SpringBone touch collider reconstruct warning: {ex.Message}");
            }
        }

        public void StepTouchSpringColliderPosition(float dt)
        {
            if (_touchSpringColliderTransform == null) return;
            if (!_touchColliderActive && !_touchSpringColliderTransform.gameObject.activeInHierarchy) return;

            float speedAlpha = _touchColliderActive ? 1f - Mathf.Exp(-24f * Mathf.Clamp(dt, 0f, 0.1f)) : 1f;
            _touchColliderCurrentWorldPos = Vector3.Lerp(_touchColliderCurrentWorldPos, _touchColliderGoalWorldPos, speedAlpha);
            _touchSpringColliderTransform.position = _touchColliderCurrentWorldPos;
        }

        public void StepSeatedStageColliders(Transform rootTf, bool isSeatedMode)
        {
            if (rootTf == null) return;
            bool collidersActive = isSeatedMode && _deskChairCollidersEnabled;
            bool isAsmrHeadRest = isSeatedMode && IsAsmrHeadRestPoseActive;
            float chairPushbackZ = _context?.ActivityController != null
                ? Mathf.Clamp(_context.ActivityController.ChairPushbackMeters, 0f, 0.50f)
                : 0f;

            if (_deskSpringColliderTransform != null)
            {
                _deskSpringColliderTransform.position = collidersActive
                    ? rootTf.TransformPoint(new Vector3(0f, 0.675f, 0.258f))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
                _deskSpringColliderTransform.rotation = rootTf.rotation;
            }
            if (_deskTopPlaneColliderTransform != null)
            {
                // Keep desk-top plane at true desk surface (0.715m) so back hair drapes naturally behind chair/shoulders.
                _deskTopPlaneColliderTransform.position = collidersActive
                    ? rootTf.TransformPoint(new Vector3(0f, 0.715f, 0.36f))
                    : rootTf.position + new Vector3(0f, -10f, 0f);
                _deskTopPlaneColliderTransform.rotation = Quaternion.identity;
            }
            if (_asmrArmBolsterColliderTransform != null)
            {
                _asmrArmBolsterColliderTransform.position = isAsmrHeadRest
                    ? rootTf.TransformPoint(new Vector3(0f, 0.745f, 0.30f))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
                _asmrArmBolsterColliderTransform.rotation = rootTf.rotation;
            }
            if (_asmrWristCuffGuardTransform != null)
            {
                _asmrWristCuffGuardTransform.position = isAsmrHeadRest
                    ? rootTf.TransformPoint(new Vector3(0f, 0.780f, 0.39f))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
                _asmrWristCuffGuardTransform.rotation = rootTf.rotation;
            }
            if (_chairBackSpringColliderTransform != null)
            {
                _chairBackSpringColliderTransform.position = collidersActive
                    ? rootTf.TransformPoint(new Vector3(0f, 0.74f, -0.255f - chairPushbackZ))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
                _chairBackSpringColliderTransform.rotation = rootTf.rotation;
            }
            if (_chairSeatSpringColliderTransform != null)
            {
                _chairSeatSpringColliderTransform.position = collidersActive
                    ? rootTf.TransformPoint(new Vector3(0f, 0.415f, -0.10f - chairPushbackZ))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
                _chairSeatSpringColliderTransform.rotation = rootTf.rotation;
            }
            if (_chairArmrestsSpringColliderTransform != null)
            {
                _chairArmrestsSpringColliderTransform.position = collidersActive
                    ? rootTf.TransformPoint(new Vector3(0f, 0.640f, -0.11f - chairPushbackZ))
                    : rootTf.position + new Vector3(0f, 12f, 0f);
                _chairArmrestsSpringColliderTransform.rotation = rootTf.rotation;
            }
        }

        public void SettleSpringBonesForEditModePreview(
            Transform rootTf,
            Vrm10Instance vrmInstance,
            bool isSeatedMode,
            int steps = 48,
            float dt = 1f / 60f)
        {
            if (Application.isPlaying || vrmInstance == null || vrmInstance.SpringBone == null) return;

            for (int i = 0; i < _springBoneInitPoses.Count; i++)
            {
                var item = _springBoneInitPoses[i];
                if (item.bone != null) item.bone.localRotation = item.localRotation;
            }
            StepSeatedStageColliders(rootTf, isSeatedMode);

            var springs = vrmInstance.SpringBone.Springs;
            if (springs == null || springs.Count == 0) return;

            int chainCount = springs.Count;
            var prevTips = new List<Vector3[]>(chainCount);
            var curTips = new List<Vector3[]>(chainCount);
            var boneLens = new List<float[]>(chainCount);
            var initLocalDirs = new List<Vector3[]>(chainCount);

            for (int s = 0; s < chainCount; s++)
            {
                var sp = springs[s];
                int n = sp?.Joints != null ? sp.Joints.Count : 0;
                if (n < 2)
                {
                    prevTips.Add(null);
                    curTips.Add(null);
                    boneLens.Add(null);
                    initLocalDirs.Add(null);
                    continue;
                }

                var pt = new Vector3[n - 1];
                var ct = new Vector3[n - 1];
                var bl = new float[n - 1];
                var ld = new Vector3[n - 1];
                for (int j = 0; j < n - 1; j++)
                {
                    Transform cur = sp.Joints[j]?.transform;
                    Transform nxt = sp.Joints[j + 1]?.transform;
                    if (cur != null && nxt != null)
                    {
                        pt[j] = nxt.position;
                        ct[j] = nxt.position;
                        bl[j] = Mathf.Max(0.01f, Vector3.Distance(cur.position, nxt.position));
                        ld[j] = cur.InverseTransformPoint(nxt.position).normalized;
                    }
                }
                prevTips.Add(pt);
                curTips.Add(ct);
                boneLens.Add(bl);
                initLocalDirs.Add(ld);
            }

            for (int step = 0; step < steps; step++)
            {
                for (int s = 0; s < chainCount; s++)
                {
                    var sp = springs[s];
                    if (sp?.Joints == null || prevTips[s] == null) continue;
                    int n = sp.Joints.Count;
                    for (int j = 0; j < n - 1; j++)
                    {
                        var joint = sp.Joints[j];
                        Transform cur = joint?.transform;
                        Transform nxt = sp.Joints[j + 1]?.transform;
                        if (cur == null || nxt == null) continue;

                        float len = boneLens[s][j];
                        Vector3 head = cur.position;
                        Vector3 oldTip = curTips[s][j];
                        Vector3 vel = Vector3.ClampMagnitude((oldTip - prevTips[s][j]) * (1f - Mathf.Clamp01(joint.m_dragForce)), 0.008f);

                        Quaternion parentWorld = cur.parent != null ? cur.parent.rotation : Quaternion.identity;
                        Quaternion initLocal = _springBoneInitRotByTransform.TryGetValue(cur, out Quaternion ir) ? ir : cur.localRotation;
                        Vector3 restDir = (parentWorld * initLocal) * initLocalDirs[s][j];
                        Vector3 stiffnessForce = restDir * (joint.m_stiffnessForce * dt);
                        Vector3 gravity = joint.m_gravityDir.normalized * (joint.m_gravityPower * dt);

                        Vector3 nextTip = oldTip + vel + (stiffnessForce + gravity);
                        nextTip = head + (nextTip - head).normalized * len;

                        if (sp.ColliderGroups != null)
                        {
                            float jRad = joint.m_jointRadius;
                            for (int g = 0; g < sp.ColliderGroups.Count; g++)
                            {
                                var grp = sp.ColliderGroups[g];
                                if (grp?.Colliders == null) continue;
                                for (int c = 0; c < grp.Colliders.Count; c++)
                                {
                                    var col = grp.Colliders[c];
                                    if (col == null) continue;
                                    nextTip = ResolveColliderConstraint(col, nextTip, jRad);
                                }
                            }
                        }

                        nextTip = head + (nextTip - head).normalized * len;
                        prevTips[s][j] = oldTip;
                        curTips[s][j] = nextTip;

                        Vector3 curAim = (nxt.position - head).normalized;
                        Vector3 wantAim = (nextTip - head).normalized;
                        if (curAim.sqrMagnitude > 1e-6f && wantAim.sqrMagnitude > 1e-6f)
                        {
                            cur.rotation = Quaternion.FromToRotation(curAim, wantAim) * cur.rotation;
                        }
                    }
                }
            }
        }

        private static Vector3 ResolveColliderConstraint(VRM10SpringBoneCollider col, Vector3 pos, float jointRadius)
        {
            Transform tf = col.transform;
            if (col.ColliderType == VRM10SpringBoneColliderTypes.Sphere)
            {
                Vector3 center = tf.TransformPoint(col.Offset);
                float minDist = col.Radius + jointRadius;
                Vector3 diff = pos - center;
                float d = diff.magnitude;
                if (d < minDist)
                {
                    Vector3 n = d > 1e-5f ? (diff / d) : Vector3.up;
                    pos = center + n * minDist;
                }
            }
            else if (col.ColliderType == VRM10SpringBoneColliderTypes.Capsule)
            {
                Vector3 a = tf.TransformPoint(col.Offset);
                Vector3 b = tf.TransformPoint(col.Tail);
                Vector3 ab = b - a;
                float abLenSq = ab.sqrMagnitude;
                float t = abLenSq > 1e-6f ? Mathf.Clamp01(Vector3.Dot(pos - a, ab) / abLenSq) : 0f;
                Vector3 closest = a + ab * t;
                float minDist = col.Radius + jointRadius;
                Vector3 diff = pos - closest;
                float d = diff.magnitude;
                if (d < minDist)
                {
                    Vector3 n = d > 1e-5f ? (diff / d) : Vector3.up;
                    pos = closest + n * minDist;
                }
            }
            else if (col.ColliderType == VRM10SpringBoneColliderTypes.Plane)
            {
                Vector3 origin = tf.TransformPoint(col.Offset);
                Vector3 normal = tf.TransformDirection(col.Normal).normalized;
                float signedDist = Vector3.Dot(pos - origin, normal);
                if (signedDist < jointRadius)
                {
                    pos += normal * (jointRadius - signedDist);
                }
            }
            return pos;
        }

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
