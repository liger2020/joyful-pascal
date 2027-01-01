using System;
using System.Collections.Generic;
using UniGLTF.SpringBoneJobs.Blittables;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Owns seated stage &amp; body SpringBone colliders, turn-safe hair damping, longevity tick
    /// throttling, touch SpringBone collider tracking, and EditMode SpringBone settling.
    /// </summary>
    public sealed class MiyukiStageSpringColliderManager
    {
        public readonly struct BodyBoneRefs
        {
            public readonly Transform Spine;
            public readonly Transform Chest;
            public readonly Transform UpperChest;
            public readonly Transform Neck;
            public readonly Transform Head;
            public readonly Transform LeftShoulder;
            public readonly Transform RightShoulder;
            public readonly Transform LeftUpperArm;
            public readonly Transform RightUpperArm;
            public readonly Transform LeftLowerArm;
            public readonly Transform RightLowerArm;
            public readonly Transform LeftHand;
            public readonly Transform RightHand;

            public BodyBoneRefs(
                Transform spine,
                Transform chest,
                Transform upperChest,
                Transform neck,
                Transform head,
                Transform leftShoulder,
                Transform rightShoulder,
                Transform leftUpperArm,
                Transform rightUpperArm,
                Transform leftLowerArm,
                Transform rightLowerArm,
                Transform leftHand,
                Transform rightHand)
            {
                Spine = spine;
                Chest = chest;
                UpperChest = upperChest;
                Neck = neck;
                Head = head;
                LeftShoulder = leftShoulder;
                RightShoulder = rightShoulder;
                LeftUpperArm = leftUpperArm;
                RightUpperArm = rightUpperArm;
                LeftLowerArm = leftLowerArm;
                RightLowerArm = rightLowerArm;
                LeftHand = leftHand;
                RightHand = rightHand;
            }
        }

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

        private readonly List<HairSpringJointCache> _hairSpringJoints = new List<HairSpringJointCache>(48);
        private int _turnSafeColliderGroupCount;
        private bool _hasPrevTurnQuats;
        private Quaternion _prevHeadCharRot = Quaternion.identity;
        private Quaternion _prevHipsCharRot = Quaternion.identity;
        private float _smoothedTurnSpeedDegPerSec;
        private float _currentHairTurnDamping01;
        private bool _appliedTurnDampingLastFrame;

        private readonly List<VRM10SpringBoneColliderGroup> _bodyHairGroupsScratch = new List<VRM10SpringBoneColliderGroup>(16);
        private readonly List<VRM10SpringBoneColliderGroup> _turnSafeGroupsScratch = new List<VRM10SpringBoneColliderGroup>(8);

        private int _springBoneTickInterval = 1;
        private int _springBoneTickCounter;
        private bool _wasSpringBoneTickThrottled;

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
        public int SpringBoneTickInterval => _springBoneTickInterval;

        public void SetSpringBoneTickInterval(int interval)
        {
            _springBoneTickInterval = Mathf.Clamp(interval, 1, 4);
        }

        public void ClearSpringBoneInitPoses()
        {
            _springBoneInitPoses.Clear();
            _springBoneInitRotByTransform.Clear();
        }

        public void RecordSpringBoneInitPose(Transform bone, Quaternion localRotation)
        {
            _springBoneInitPoses.Add((bone, localRotation));
            _springBoneInitRotByTransform[bone] = localRotation;
        }

        public bool TryGetSpringBoneInitRotation(Transform bone, out Quaternion localRotation)
        {
            return _springBoneInitRotByTransform.TryGetValue(bone, out localRotation);
        }

        public void ResetTurnDampingState()
        {
            _hasPrevTurnQuats = false;
            _smoothedTurnSpeedDegPerSec = 0f;
            _currentHairTurnDamping01 = 0f;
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
            BodyBoneRefs bones,
            Dictionary<Transform, MiyukiBoneRestPose> restPoseByTransform,
            float upperChestRadius = 0.076f,
            float shoulderRadius = 0.056f,
            float upperChestSphereRadius = -1f)
        {
            if (vrmInstance == null) return;

            Transform rootTf = vrmInstance.transform;
            Transform existingTf = MiyukiAvatarPoseCompositor.FindDescendantRecursive(
                rootTf,
                MiyukiAvatarPoseCompositor.TouchSpringColliderObjectName);
            GameObject colGo = existingTf != null ? existingTf.gameObject : null;
            if (colGo == null)
            {
                colGo = new GameObject(MiyukiAvatarPoseCompositor.TouchSpringColliderObjectName);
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
            EnsureSeatedStageSpringColliders(
                vrmInstance,
                rootTf,
                bones,
                restPoseByTransform,
                upperChestRadius,
                sphereRad,
                shoulderRadius);
            _touchColliderPendingReconstruct = true;
        }

        private void EnsureSeatedStageSpringColliders(
            Vrm10Instance vrmInstance,
            Transform rootTf,
            BodyBoneRefs bones,
            Dictionary<Transform, MiyukiBoneRestPose> restPoseByTransform,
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
                Transform existing = MiyukiAvatarPoseCompositor.FindDescendantRecursive(rootTf, objName);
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
                Transform existing = MiyukiAvatarPoseCompositor.FindDescendantRecursive(rootTf, objName);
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
                bones.Chest, "MiyukiChestSpringColliders", "CG_BodyChestChain",
                new[] { new Vector3(0f, 0.08f, -0.018f), new Vector3(-0.048f, 0.08f, -0.012f) },
                new[] { new Vector3(0f, -0.08f, -0.022f), new Vector3(0.048f, 0.08f, -0.012f) },
                new[] { 0.092f, 0.078f },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule }));

            AddBodyChain(CreateBoneColliderChain(
                bones.UpperChest, "MiyukiUpperChestSpringColliders", "CG_BodyUpperChestChain",
                new[] { new Vector3(-0.055f, 0.025f, -0.015f), new Vector3(0f, 0.01f, -0.024f) },
                new[] { new Vector3(0.055f, 0.025f, -0.015f), Vector3.zero },
                new[] { upperChestCapsuleRadius, upperChestSphereRadius },
                new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));

            AddBodyChain(CreateBoneColliderChain(
                bones.LeftShoulder, "MiyukiLeftShoulderSpringColliders", "CG_BodyLeftShoulder",
                new[] { new Vector3(0.015f, 0.005f, -0.005f) },
                new[] { Vector3.zero },
                new[] { shoulderRadius },
                new[] { VRM10SpringBoneColliderTypes.Sphere }));

            AddBodyChain(CreateBoneColliderChain(
                bones.RightShoulder, "MiyukiRightShoulderSpringColliders", "CG_BodyRightShoulder",
                new[] { new Vector3(-0.015f, 0.005f, -0.005f) },
                new[] { Vector3.zero },
                new[] { shoulderRadius },
                new[] { VRM10SpringBoneColliderTypes.Sphere }));

            if (bones.LeftUpperArm != null && bones.LeftLowerArm != null)
            {
                Vector3 tailL = bones.LeftUpperArm.InverseTransformPoint(bones.LeftLowerArm.position);
                AddBodyChain(CreateBoneColliderChain(
                    bones.LeftUpperArm, "MiyukiLeftUpperArmSpringColliders", "CG_BodyLeftUpperArm",
                    new[] { Vector3.zero, tailL * 0.5f },
                    new[] { tailL, Vector3.zero },
                    new[] { 0.060f, 0.062f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (bones.RightUpperArm != null && bones.RightLowerArm != null)
            {
                Vector3 tailR = bones.RightUpperArm.InverseTransformPoint(bones.RightLowerArm.position);
                AddBodyChain(CreateBoneColliderChain(
                    bones.RightUpperArm, "MiyukiRightUpperArmSpringColliders", "CG_BodyRightUpperArm",
                    new[] { Vector3.zero, tailR * 0.5f },
                    new[] { tailR, Vector3.zero },
                    new[] { 0.060f, 0.062f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (bones.LeftLowerArm != null && bones.LeftHand != null)
            {
                Vector3 tailLoL = bones.LeftLowerArm.InverseTransformPoint(bones.LeftHand.position);
                AddBodyChain(CreateBoneColliderChain(
                    bones.LeftLowerArm, "MiyukiLeftLowerArmSpringColliders", "CG_BodyLeftLowerArm",
                    new[] { Vector3.zero, tailLoL * 0.80f },
                    new[] { tailLoL, Vector3.zero },
                    new[] { 0.056f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (bones.RightLowerArm != null && bones.RightHand != null)
            {
                Vector3 tailLoR = bones.RightLowerArm.InverseTransformPoint(bones.RightHand.position);
                AddBodyChain(CreateBoneColliderChain(
                    bones.RightLowerArm, "MiyukiRightLowerArmSpringColliders", "CG_BodyRightLowerArm",
                    new[] { Vector3.zero, tailLoR * 0.80f },
                    new[] { tailLoR, Vector3.zero },
                    new[] { 0.056f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            AddBodyChain(CreateBoneColliderChain(
                bones.LeftHand, "MiyukiLeftHandSpringColliders", "CG_BodyLeftHand",
                new[] { new Vector3(0f, 0.045f, 0f) },
                new[] { new Vector3(0f, 0.09f, 0f) },
                new[] { 0.044f },
                new[] { VRM10SpringBoneColliderTypes.Capsule }));

            AddBodyChain(CreateBoneColliderChain(
                bones.RightHand, "MiyukiRightHandSpringColliders", "CG_BodyRightHand",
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
                if (bone != null && restPoseByTransform != null &&
                    restPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose bp))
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
                if (bone != null && targetBone != null && restPoseByTransform != null &&
                    restPoseByTransform.TryGetValue(bone, out MiyukiBoneRestPose bp) &&
                    restPoseByTransform.TryGetValue(targetBone, out MiyukiBoneRestPose tp))
                {
                    Vector3 charDelta = (tp.restCharPosition - bp.restCharPosition) * lerpT + charOffset;
                    return CharDeltaToBoneLocal(bone, charDelta);
                }
                Vector3 worldPt = targetBone != null
                    ? Vector3.Lerp(bone.position, targetBone.position, lerpT) + rootTf.TransformVector(charOffset)
                    : bone.position + rootTf.TransformVector(charOffset);
                return bone.InverseTransformPoint(worldPt);
            }

            if (bones.Neck != null)
            {
                Vector3 neckStart = CharDeltaToBoneLocal(bones.Neck, new Vector3(0f, -0.004f, 0.002f));
                Vector3 neckTop = bones.Head != null
                    ? LerpBonePointInLocal(bones.Neck, bones.Head, 1.0f, new Vector3(0f, 0.002f, -0.002f))
                    : CharDeltaToBoneLocal(bones.Neck, new Vector3(0f, 0.074f, -0.002f));
                Vector3 collarOrigin = CharDeltaToBoneLocal(bones.Neck, new Vector3(0f, -0.006f, -0.004f));
                Vector3 leftCollarTail = bones.LeftUpperArm != null
                    ? LerpBonePointInLocal(bones.Neck, bones.LeftUpperArm, 0.62f, new Vector3(0f, -0.008f, -0.010f))
                    : CharDeltaToBoneLocal(bones.Neck, new Vector3(-0.067f, -0.034f, -0.012f));
                Vector3 rightCollarTail = bones.RightUpperArm != null
                    ? LerpBonePointInLocal(bones.Neck, bones.RightUpperArm, 0.62f, new Vector3(0f, -0.008f, -0.010f))
                    : CharDeltaToBoneLocal(bones.Neck, new Vector3(0.067f, -0.034f, -0.012f));

                AddTurnSafe(CreateBoneColliderChain(
                    bones.Neck, "MiyukiTurnSafeNeckCollarColliders", "CG_TurnSafeNeckCollar",
                    new[] { neckStart, collarOrigin, collarOrigin },
                    new[] { neckTop, leftCollarTail, rightCollarTail },
                    new[] { 0.048f, 0.040f, 0.040f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule }));
            }

            if (bones.Head != null)
            {
                Vector3 jawCenter = CharDeltaToBoneLocal(bones.Head, new Vector3(0f, 0.050f, 0.004f));
                Vector3 cheekL = CharDeltaToBoneLocal(bones.Head, new Vector3(-0.036f, 0.082f, -0.002f));
                Vector3 cheekR = CharDeltaToBoneLocal(bones.Head, new Vector3(0.036f, 0.082f, -0.002f));

                AddTurnSafe(CreateBoneColliderChain(
                    bones.Head, "MiyukiTurnSafeHeadCheekColliders", "CG_TurnSafeHeadCheek",
                    new[] { jawCenter, cheekL },
                    new[] { Vector3.zero, cheekR },
                    new[] { 0.068f, 0.058f },
                    new[] { VRM10SpringBoneColliderTypes.Sphere, VRM10SpringBoneColliderTypes.Capsule }));
            }

            float capRad = Mathf.Clamp(shoulderRadius * 0.68f, 0.034f, 0.042f);
            float rearDeltoidRad = Mathf.Clamp(shoulderRadius * 0.70f, 0.036f, 0.042f);

            if (bones.LeftShoulder != null)
            {
                Vector3 capStartL = CharDeltaToBoneLocal(bones.LeftShoulder, new Vector3(0f, -0.008f, -0.008f));
                Vector3 tailDeltoidL = bones.LeftUpperArm != null
                    ? LerpBonePointInLocal(bones.LeftShoulder, bones.LeftUpperArm, 0.74f, new Vector3(0f, -0.014f, -0.018f))
                    : CharDeltaToBoneLocal(bones.LeftShoulder, new Vector3(-0.064f, -0.025f, -0.018f));
                Vector3 rearCapL = bones.LeftUpperArm != null
                    ? LerpBonePointInLocal(bones.LeftShoulder, bones.LeftUpperArm, 1.0f, new Vector3(0.018f, -0.018f, -0.024f))
                    : CharDeltaToBoneLocal(bones.LeftShoulder, new Vector3(-0.068f, -0.033f, -0.024f));

                AddTurnSafe(CreateBoneColliderChain(
                    bones.LeftShoulder, "MiyukiTurnSafeLeftShoulderCapColliders", "CG_TurnSafeLeftShoulderCap",
                    new[] { capStartL, rearCapL },
                    new[] { tailDeltoidL, Vector3.zero },
                    new[] { capRad, rearDeltoidRad },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (bones.RightShoulder != null)
            {
                Vector3 capStartR = CharDeltaToBoneLocal(bones.RightShoulder, new Vector3(0f, -0.008f, -0.008f));
                Vector3 tailDeltoidR = bones.RightUpperArm != null
                    ? LerpBonePointInLocal(bones.RightShoulder, bones.RightUpperArm, 0.74f, new Vector3(0f, -0.014f, -0.018f))
                    : CharDeltaToBoneLocal(bones.RightShoulder, new Vector3(0.064f, -0.025f, -0.018f));
                Vector3 rearCapR = bones.RightUpperArm != null
                    ? LerpBonePointInLocal(bones.RightShoulder, bones.RightUpperArm, 1.0f, new Vector3(-0.018f, -0.018f, -0.024f))
                    : CharDeltaToBoneLocal(bones.RightShoulder, new Vector3(0.068f, -0.033f, -0.024f));

                AddTurnSafe(CreateBoneColliderChain(
                    bones.RightShoulder, "MiyukiTurnSafeRightShoulderCapColliders", "CG_TurnSafeRightShoulderCap",
                    new[] { capStartR, rearCapR },
                    new[] { tailDeltoidR, Vector3.zero },
                    new[] { capRad, rearDeltoidRad },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Sphere }));
            }

            if (bones.UpperChest != null)
            {
                Vector3 scapL = CharDeltaToBoneLocal(bones.UpperChest, new Vector3(-0.058f, 0.038f, -0.020f));
                Vector3 scapR = CharDeltaToBoneLocal(bones.UpperChest, new Vector3(0.058f, 0.038f, -0.020f));
                Vector3 midBackL = CharDeltaToBoneLocal(bones.UpperChest, new Vector3(-0.062f, -0.022f, -0.020f));
                Vector3 midBackR = CharDeltaToBoneLocal(bones.UpperChest, new Vector3(0.062f, -0.022f, -0.020f));

                AddTurnSafe(CreateBoneColliderChain(
                    bones.UpperChest, "MiyukiTurnSafeUpperBackColliders", "CG_TurnSafeUpperBack",
                    new[] { scapL, midBackL },
                    new[] { scapR, midBackR },
                    new[] { 0.052f, 0.068f },
                    new[] { VRM10SpringBoneColliderTypes.Capsule, VRM10SpringBoneColliderTypes.Capsule }));
            }

            Transform spineOrChest = bones.Spine ?? bones.Chest;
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
        public void StepTurnSafeSpringBoneDamping(
            float dt,
            Transform rootTf,
            Transform headBone,
            Transform hipsBone,
            Vrm10Instance vrmInstance,
            bool isVrmRuntimeReady,
            bool isDancing,
            bool isAsmrHeadRestPoseActive,
            bool isPoseFrozen = false)
        {
            if (rootTf == null || dt <= 1e-5f || isPoseFrozen) return;

            // F8 Longevity SpringBone tick governor: throttles hair/cloth writeback on Eco/Survival/Hibernated tiers
            // while never degrading dance fidelity or Option 1 Visible-Hands ASMR stability.
            if (Application.isPlaying && isVrmRuntimeReady && vrmInstance?.Runtime?.SpringBone != null)
            {
                bool allowThrottle = _springBoneTickInterval > 1 && !isDancing && !isAsmrHeadRestPoseActive;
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
            Quaternion curHeadChar = headBone != null ? Quaternion.Normalize(invRoot * headBone.rotation) : Quaternion.identity;
            Quaternion curHipsChar = hipsBone != null ? Quaternion.Normalize(invRoot * hipsBone.rotation) : Quaternion.identity;

            float turnSpeedDeg = 0f;
            if (_hasPrevTurnQuats)
            {
                float safeDt = Mathf.Max(dt, 1e-4f);
                float headSpeed = headBone != null ? Quaternion.Angle(_prevHeadCharRot, curHeadChar) / safeDt : 0f;
                float hipsSpeed = hipsBone != null ? Quaternion.Angle(_prevHipsCharRot, curHipsChar) / safeDt : 0f;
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

        public void StepSeatedStageColliders(
            Transform rootTf,
            bool isSeatedMode,
            bool isAsmrHeadRestPoseActive,
            MiyukiAvatarContext context)
        {
            if (rootTf == null) return;
            bool collidersActive = isSeatedMode && _deskChairCollidersEnabled;
            bool isAsmrHeadRest = isSeatedMode && isAsmrHeadRestPoseActive;
            float chairPushbackZ = context?.ActivityController != null
                ? Mathf.Clamp(context.ActivityController.ChairPushbackMeters, 0f, 0.50f)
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
            bool isAsmrHeadRestPoseActive,
            MiyukiAvatarContext context,
            int steps = 48,
            float dt = 1f / 60f)
        {
            if (Application.isPlaying || vrmInstance == null || vrmInstance.SpringBone == null) return;

            for (int i = 0; i < _springBoneInitPoses.Count; i++)
            {
                var item = _springBoneInitPoses[i];
                if (item.bone != null) item.bone.localRotation = item.localRotation;
            }
            StepSeatedStageColliders(rootTf, isSeatedMode, isAsmrHeadRestPoseActive, context);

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
    }
}
