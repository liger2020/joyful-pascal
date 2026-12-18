using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UniGLTF;
using UniVRM10;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioGroupDanceTests
    {
        private const string StudioScenePath = "Assets/Scenes/SampleScene.unity";
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        private sealed class FakeUrpRig : IMiyukiUrpRig
        {
            public ResolvedAvatarRenderProfile LastProfile { get; private set; } = ResolvedAvatarRenderProfile.AnimeToon;
            public int CallCount { get; private set; }
            public void SetRenderStyleTonemappingOverride(ResolvedAvatarRenderProfile renderProfile)
            {
                LastProfile = renderProfile;
                CallCount++;
            }
        }

        private sealed class FakeRig
        {
            public GameObject Root;
            public Animator Animator;
            public Transform ArmatureParent;
            public Transform Hips;
            public Transform Spine;
            public Transform Head;
            public Transform LeftUpperArm;
            public Transform RightUpperArm;
            public Transform LeftFoot;
            public Transform RightFoot;
            public Material SharedMaterial;
            public MiyukiAvatarPoseCompositor Compositor;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void GroupFormationLibrary_AllPresetsCountsAndStages_SatisfySeparationBoundsAndFraming()
        {
            GroupFormationPreset[] presets = (GroupFormationPreset[])Enum.GetValues(typeof(GroupFormationPreset));
            GroupStageBoundsPreset[] stages = (GroupStageBoundsPreset[])Enum.GetValues(typeof(GroupStageBoundsPreset));
            float[] scales = { 0.85f, 1.0f, 1.25f, 1.45f };

            foreach (GroupStageBoundsPreset stage in stages)
            {
                GroupStageBounds bounds = GroupFormationLibrary.GetStageBounds(stage);
                foreach (GroupFormationPreset preset in presets)
                {
                    for (int count = 2; count <= 5; count++)
                    {
                        foreach (float scale in scales)
                        {
                            GroupFormationPlacement[] placements = GroupFormationLibrary.SolveFormation(preset, count, stage, scale);
                            Assert.That(placements.Length, Is.EqualTo(count));

                            var positions = new List<Vector3>(count);
                            for (int i = 0; i < placements.Length; i++)
                            {
                                Vector3 pos = placements[i].Offset;
                                positions.Add(pos);
                                Assert.That(pos.x, Is.InRange(bounds.MinX - 1e-4f, bounds.MaxX + 1e-4f),
                                    $"{stage} {preset} n={count} s={scale} slot={i} X out of bounds");
                                Assert.That(pos.z, Is.InRange(bounds.MinZ - 1e-4f, bounds.MaxZ + 1e-4f),
                                    $"{stage} {preset} n={count} s={scale} slot={i} Z out of bounds");
                            }

                            for (int i = 0; i < placements.Length; i++)
                            {
                                for (int j = i + 1; j < placements.Length; j++)
                                {
                                    float dist = Vector3.Distance(placements[i].Offset, placements[j].Offset);
                                    Assert.That(dist, Is.GreaterThanOrEqualTo(GroupFormationLibrary.MinPairwiseSeparationMeters),
                                        $"{stage} {preset} n={count} s={scale} pair ({i},{j}) dist={dist:F3} < 0.78m");
                                }
                            }

                            var framing = GroupFormationLibrary.ComputeRecommendedCameraFraming(positions, 32f, scale);
                            Assert.That(framing.distanceMeters, Is.GreaterThanOrEqualTo(4.35f));
                            Assert.That(framing.fovDeg, Is.InRange(22f, 55f));
                        }
                    }
                }
            }

            // CozyRoomOpenFloor verified obstacle-free bounds clear Prop_FloorPlant
            GroupStageBounds cozy = GroupFormationLibrary.GetStageBounds(DanceStageMode.CozyRoomOpenFloor);
            Assert.That(cozy.MinX, Is.EqualTo(-1.85f).Within(1e-4f));
            Assert.That(cozy.MaxX, Is.EqualTo(1.85f).Within(1e-4f));
            Assert.That(cozy.MinZ, Is.EqualTo(-1.20f).Within(1e-4f));
            Assert.That(cozy.MaxZ, Is.EqualTo(1.00f).Within(1e-4f));

            // Line5 spreads wider and increases recommended camera distance vs Duo
            var duoPos = new List<Vector3>();
            foreach (var p in GroupFormationLibrary.SolveFormation(GroupFormationPreset.Duo, 2, DanceStageMode.CrystalHoloStage, 1.0f))
                duoPos.Add(p.Offset);
            var line5Pos = new List<Vector3>();
            foreach (var p in GroupFormationLibrary.SolveFormation(GroupFormationPreset.Line5, 5, DanceStageMode.CrystalHoloStage, 1.0f))
                line5Pos.Add(p.Offset);

            var duoFraming = GroupFormationLibrary.ComputeRecommendedCameraFraming(duoPos, 32f, 1.0f);
            var line5Framing = GroupFormationLibrary.ComputeRecommendedCameraFraming(line5Pos, 32f, 1.0f);
            Assert.That(line5Framing.distanceMeters, Is.GreaterThan(duoFraming.distanceMeters));
        }

        [Test]
        public void GroupDanceMirrorUtility_AndCompositorMirror_SymmetryReadBeforeWriteAndHipsParentReflection()
        {
            foreach (MirroredBonePair pair in GroupDanceMirrorUtility.LeftRightPairs)
            {
                Assert.That(GroupDanceMirrorUtility.TryGetMirroredBone(pair.Left, out HumanBodyBones r), Is.True);
                Assert.That(r, Is.EqualTo(pair.Right));
                Assert.That(GroupDanceMirrorUtility.TryGetMirroredBone(pair.Right, out HumanBodyBones l), Is.True);
                Assert.That(l, Is.EqualTo(pair.Left));
            }
            Assert.That(GroupDanceMirrorUtility.TryGetMirroredBone(HumanBodyBones.Head, out _), Is.False);
            Assert.That(GroupDanceMirrorUtility.IsCenterlineBone(HumanBodyBones.Hips), Is.True);

            Quaternion qPitchYawRoll = Quaternion.Euler(25f, 40f, -15f);
            Quaternion qMirrored = GroupDanceMirrorUtility.MirrorCharSpaceDelta(qPitchYawRoll);
            Quaternion qExpected = Quaternion.Euler(25f, -40f, 15f);
            Assert.That(Mathf.Abs(Quaternion.Dot(qMirrored, qExpected)), Is.GreaterThan(0.9999f));

            // Build synthetic rig with rotated Armature parent so Hips parent != rootTf
            FakeRig rig = CreateSyntheticHumanoidRig("MirrorTestAvatar", rotateArmatureParent90: true);
            MiyukiAvatarPoseCompositor comp = rig.Compositor;

            // Pose LeftUpperArm forward (+35 deg yaw), RightUpperArm up (-50 deg roll), Head yaw +20 deg, Hips char-space +X (+0.18m)
            Quaternion leftOrig = rig.LeftUpperArm.localRotation;
            Quaternion rightOrig = rig.RightUpperArm.localRotation;
            comp.ApplyDanceBoneNormalizedRotation(HumanBodyBones.LeftUpperArm, Quaternion.Euler(0f, 35f, 0f), rig.Animator, null);
            comp.ApplyDanceBoneNormalizedRotation(HumanBodyBones.RightUpperArm, Quaternion.Euler(0f, 0f, -50f), rig.Animator, null);
            comp.ApplyDanceBoneNormalizedRotation(HumanBodyBones.Head, Quaternion.Euler(10f, 20f, -12f), rig.Animator, null);
            comp.ApplyDanceHipsOffset(rig.Root.transform, new Vector3(0.18f, 0.04f, -0.06f), rig.Animator, null);

            Vector3 hipsWorldBefore = rig.Hips.position;
            Quaternion leftAfterPose = rig.LeftUpperArm.localRotation;
            Quaternion rightAfterPose = rig.RightUpperArm.localRotation;
            Quaternion headAfterPose = rig.Head.localRotation;

            comp.MirrorCurrentPoseAcrossSagittalPlane(rig.Root.transform, rig.Animator, null, useVrmaTPoseBasis: false);

            // Hips world X relative to rootTf must reflect +0.18 -> -0.18 while preserving Y and Z
            Vector3 hipsCharAfter = rig.Root.transform.InverseTransformPoint(rig.Hips.position);
            Vector3 hipsCharBefore = rig.Root.transform.InverseTransformPoint(hipsWorldBefore);
            Assert.That(hipsCharAfter.x, Is.EqualTo(-hipsCharBefore.x).Within(1e-4f));
            Assert.That(hipsCharAfter.y, Is.EqualTo(hipsCharBefore.y).Within(1e-4f));
            Assert.That(hipsCharAfter.z, Is.EqualTo(hipsCharBefore.z).Within(1e-4f));

            // L/R arms must both reflect (read-before-write prevents overwriting R with already-mutated L)
            Assert.That(Mathf.Abs(Quaternion.Dot(rig.LeftUpperArm.localRotation, leftOrig)), Is.LessThan(0.99f));
            Assert.That(Mathf.Abs(Quaternion.Dot(rig.RightUpperArm.localRotation, rightOrig)), Is.LessThan(0.99f));
            Assert.That(comp.TryGetRestPose(rig.LeftUpperArm, out MiyukiBoneRestPose leftRest), Is.True);
            Assert.That(comp.TryGetRestPose(rig.RightUpperArm, out MiyukiBoneRestPose rightRest), Is.True);
            Quaternion expectedLeftLocal = leftRest.localRotation *
                (Quaternion.Inverse(leftRest.initWorldRotation) * Quaternion.Euler(0f, 0f, 50f) * leftRest.initWorldRotation);
            Quaternion expectedRightLocal = rightRest.localRotation *
                (Quaternion.Inverse(rightRest.initWorldRotation) * Quaternion.Euler(0f, -35f, 0f) * rightRest.initWorldRotation);
            Assert.That(Mathf.Abs(Quaternion.Dot(rig.LeftUpperArm.localRotation, expectedLeftLocal)), Is.GreaterThan(0.9999f));
            Assert.That(Mathf.Abs(Quaternion.Dot(rig.RightUpperArm.localRotation, expectedRightLocal)), Is.GreaterThan(0.9999f));

            // Mirroring twice must be an exact involution restoring the posed rotations & hips position
            comp.MirrorCurrentPoseAcrossSagittalPlane(rig.Root.transform, rig.Animator, null, useVrmaTPoseBasis: false);
            Assert.That(Mathf.Abs(Quaternion.Dot(rig.LeftUpperArm.localRotation, leftAfterPose)), Is.GreaterThan(0.9999f));
            Assert.That(Mathf.Abs(Quaternion.Dot(rig.RightUpperArm.localRotation, rightAfterPose)), Is.GreaterThan(0.9999f));
            Assert.That(Mathf.Abs(Quaternion.Dot(rig.Head.localRotation, headAfterPose)), Is.GreaterThan(0.9999f));
            Assert.That(Vector3.Distance(rig.Hips.position, hipsWorldBefore), Is.LessThan(1e-4f));
        }

        [Test]
        public void GroupDanceDirector_CanonWaveMixedPbrArbitrationMaterialIsolationAndCleanup_WorkCleanly()
        {
            // 1. Verify Canon Wave math: beatLag * (60 / bpm) per rank
            Assert.That(GroupDanceDirector.ComputeDancerTimeSeconds(2.0f, GroupSyncPattern.CanonWave, 0, 0.5f, 120f), Is.EqualTo(2.00f).Within(1e-5f));
            Assert.That(GroupDanceDirector.ComputeDancerTimeSeconds(2.0f, GroupSyncPattern.CanonWave, 1, 0.5f, 120f), Is.EqualTo(1.75f).Within(1e-5f));
            Assert.That(GroupDanceDirector.ComputeDancerTimeSeconds(2.0f, GroupSyncPattern.CanonWave, 2, 0.5f, 120f), Is.EqualTo(1.50f).Within(1e-5f));
            Assert.That(GroupDanceDirector.ComputeDancerTimeSeconds(0.1f, GroupSyncPattern.CanonWave, 2, 0.5f, 120f), Is.EqualTo(0.00f).Within(1e-5f));

            // 2. Setup primary rig + camera director + fake URP rig
            FakeRig primaryRig = CreateSyntheticHumanoidRig("PrimarySquadAvatar", rotateArmatureParent90: false);
            var camGo = new GameObject("GroupTestCamera");
            _created.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            var camDir = camGo.AddComponent<MiyukiCameraDirector>();
            camDir.ConfigureReferences(cam, null);
            var fakeUrp = new FakeUrpRig();

            var directorGo = new GameObject("GroupDanceDirectorHost");
            _created.Add(directorGo);
            var director = directorGo.AddComponent<GroupDanceDirector>();

            var primaryCtx = new MiyukiAvatarContext
            {
                AvatarId = "Miyuki_Primary",
                IsPrimaryAvatar = true,
                AvatarRoot = primaryRig.Root,
                Animator = primaryRig.Animator,
                PoseCompositor = primaryRig.Compositor,
                CameraDirector = camDir,
                UrpSetup = fakeUrp
            };
            director.ConfigureReferences(primaryCtx, urpRig: fakeUrp);

            // 3. Mixed style: Slot 0 AnimeToon, Slot 1 SemiRealisticPBR, Slot 2 AnimeToon
            var mixedSlots = new List<GroupDancerSlot>
            {
                new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.AnimeToon },
                new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.SemiRealisticPbr, OutfitId = MiyukiOutfitId.CrystalIdol },
                new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.AnimeToon, HeightScale = 1.15f }
            };
            var opts = new GroupDanceLaunchOptions
            {
                SquadCount = 3,
                Formation = GroupFormationPreset.Triangle,
                SyncPattern = GroupSyncPattern.CanonWave,
                CanonBeatLag = 0.5f,
                CameraMode = GroupCameraMode.AutoSoloistCuts,
                StageMode = DanceStageMode.CrystalHoloStage,
                BpmOverride = 120f
            };

            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            bool started = director.StartGroupDance(opts, mixedSlots);
            Assert.That(started, Is.True);
            Assert.That(director.IsGroupDanceActive, Is.True);
            Assert.That(director.ActiveDancerCount, Is.EqualTo(3));

            // Mixed AnimeToon + PBR keeps outlines enabled & Neutral tonemapping
            Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
            Assert.That(fakeUrp.LastProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));

            // Verify backup material isolation: Slot 1 PBR conversion must NOT mutate Primary's SharedMaterial
            Assert.That(primaryRig.SharedMaterial.shader.name, Does.Not.Contain("SemiRealistic"));
            Assert.That(primaryRig.SharedMaterial.shader.name, Does.Not.Contain("Universal Render Pipeline/Lit"));
            GroupDancerActor backup1 = director.Slots[1].Actor;
            Assert.That(backup1, Is.Not.Null);
            Assert.That(backup1.OwnedMaterials.Count, Is.GreaterThan(0));
            Assert.That(backup1.OwnedMaterials[0], Is.Not.SameAs(primaryRig.SharedMaterial));

            // All-PBR arbitration flips SuppressOutlines = true and ACES tonemapping
            director.Slots[0].ResolvedProfile = ResolvedAvatarRenderProfile.SemiRealisticPbr;
            director.Slots[2].ResolvedProfile = ResolvedAvatarRenderProfile.SemiRealisticPbr;
            director.ApplyMixedStyleUrpArbitration();
            Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
            Assert.That(fakeUrp.LastProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));

            // Restore mixed state
            director.Slots[0].ResolvedProfile = ResolvedAvatarRenderProfile.AnimeToon;
            director.ApplyMixedStyleUrpArbitration();
            Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);

            // AutoSoloistCuts rotates soloist every 8 beats (at 120 BPM = 4.0s per 8 beats)
            // Verify CanonWave 0.5-beat lag produces distinct, non-rest animated pose between Rank 0 (0.50s) and Rank 1 (0.25s)
            director.StepGroupDanceAtTime(0.5f, 0.016f);
            Assert.That(director.CurrentSoloistSlotIndex, Is.EqualTo(0));
            Transform backup2Arm = backup1.PoseCompositor.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperArm, null, null);
            Assert.That(Quaternion.Angle(Quaternion.identity, backup2Arm.localRotation), Is.GreaterThan(4.0f), "Backup actor must animate its arm.");
            Assert.That(Quaternion.Angle(primaryRig.LeftUpperArm.localRotation, backup2Arm.localRotation), Is.GreaterThan(4.0f));
            director.StepGroupDanceAtTime(4.2f, 0.016f);
            Assert.That(director.CurrentSoloistSlotIndex, Is.EqualTo(1));
            Assert.That(camDir.HasGroupDanceOverride, Is.True);
            Assert.That(camDir.GroupSoloistPelvisWorld.HasValue, Is.True);

            // HeightScale < 1.0 on Slot 0 must NOT float Primary upward due to unscaled RestFootMinLocalY
            director.StopGroupDance();
            var shortPrimarySlots = new List<GroupDancerSlot>
            {
                new GroupDancerSlot { HeightScale = 0.80f },
                new GroupDancerSlot { HeightScale = 1.00f }
            };
            Assert.That(director.StartGroupDance(new GroupDanceLaunchOptions { SquadCount = 2, Formation = GroupFormationPreset.Duo }, shortPrimarySlots), Is.True);
            director.StepGroupDanceAtTime(0f, 0f);
            Assert.That(primaryRig.LeftFoot.position.y, Is.InRange(0.14f * 0.80f - 0.005f, 0.14f * 0.80f + 0.005f));

            // Clean StopGroupDance destroys backups, clears camera group override, restores Slot 0 root & SuppressOutlines
            director.StopGroupDance();
            Assert.That(director.IsGroupDanceActive, Is.False);
            Assert.That(director.ActiveDancerCount, Is.EqualTo(0));
            Assert.That(backup1 == null, Is.True, "Backup dancer GameObject must be destroyed on StopGroupDance.");
            Assert.That(primaryRig.Root.transform.position, Is.EqualTo(Vector3.zero));
            Assert.That(camDir.HasGroupDanceOverride, Is.False);
        }

        [Test]
        public async Task GroupDanceDirector_ExternalVrmLoaderAndSampleSceneBridgeClone_PruneSpringBonesAndPreserveGlobals()
        {
            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);

            bridge.ResolveReferences();
            bridge.EvaluateClipPoseImmediate("Idle", 0f);

            var directorGo = new GameObject("SceneGroupDanceDirector");
            _created.Add(directorGo);
            var director = directorGo.AddComponent<GroupDanceDirector>();
            director.ConfigureReferences(bridge.AvatarContext, urpRig: urpSetup);

            // Start 2-dancer cloned squad on real SampleScene Miyuki (verifies bridge stripping + SpringBone null pruning)
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            var slots = new List<GroupDancerSlot>
            {
                new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.AnimeToon },
                new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.SemiRealisticPbr, OutfitId = MiyukiOutfitId.CrystalIdol }
            };
            bool ok = director.StartGroupDance(new GroupDanceLaunchOptions
            {
                SquadCount = 2,
                Formation = GroupFormationPreset.Duo,
                SyncPattern = GroupSyncPattern.Mirror,
                StageMode = DanceStageMode.CrystalHoloStage,
                RoutineId = MiyukiDanceController.CrystalIdolStepId
            }, slots);

            try
            {
                Assert.That(ok, Is.True);
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(director.Slots[1].Actor, Is.Not.Null);

                // Backup clone must have zero MiyukiUnityBridge / CameraDirector / RuntimeGltfInstance and zero null SpringBone colliders
                GameObject backupGo = director.Slots[1].Actor.gameObject;
                Assert.That(backupGo.GetComponentInChildren<MiyukiUnityBridge>(true), Is.Null);
                Assert.That(backupGo.GetComponentInChildren<MiyukiCameraDirector>(true), Is.Null);
                Assert.That(backupGo.GetComponentInChildren<AudioListener>(true), Is.Null);

                Vrm10Instance backupVrm = backupGo.GetComponentInChildren<Vrm10Instance>(true);
                if (backupVrm != null && backupVrm.SpringBone != null)
                {
                    foreach (var grp in backupVrm.SpringBone.ColliderGroups)
                    {
                        Assert.That(grp, Is.Not.Null);
                        if (grp.Colliders != null)
                        {
                            foreach (var col in grp.Colliders) Assert.That(col, Is.Not.Null);
                        }
                    }
                    foreach (var sp in backupVrm.SpringBone.Springs)
                    {
                        if (sp?.ColliderGroups == null) continue;
                        foreach (var grp in sp.ColliderGroups) Assert.That(grp, Is.Not.Null);
                    }
                }

                director.PreviewGroupDanceAtTime(1.25f, GroupCameraMode.WideFormation, mvShotIndex: 0);
                Assert.That(camDir.HasGroupDanceOverride, Is.True);
            }
            finally
            {
                director.StopGroupDance();
            }

            // Verify async external VRM loader path + RuntimeGltfInstance ownership preservation
            FakeRig extRig = CreateSyntheticHumanoidRig("ExternalLoadedVrm", rotateArmatureParent90: true);
            var ownedMesh = new Mesh { name = "ExternalOwnedMesh" };
            var ownedTex = new Texture2D(4, 4) { name = "ExternalOwnedTex" };
            var gltfInst = extRig.Root.AddComponent<RuntimeGltfInstance>();
            gltfInst.AddResource(ownedMesh);
            gltfInst.AddResource(ownedTex);
            bool loaderCalled = false;
            director.SetVrmLoader((path, ct) =>
            {
                loaderCalled = true;
                return Task.FromResult(extRig.Root);
            });

            bool asyncOk = await director.StartGroupDanceAsync(
                new GroupDanceLaunchOptions { SquadCount = 2, Formation = GroupFormationPreset.Duo },
                new[]
                {
                    new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.AnimeToon },
                    new GroupDancerSlot { VrmPath = "mock://sister.vrm", RenderStyleMode = AvatarRenderStyleMode.AnimeToon, HeightScale = 0.92f }
                });
            try
            {
                Assert.That(asyncOk, Is.True);
                Assert.That(loaderCalled, Is.True);
                Assert.That(director.Slots[1].RootTransform.gameObject, Is.SameAs(extRig.Root));
                Assert.That(extRig.Root.GetComponent<RuntimeGltfInstance>(), Is.Null);
                Assert.That(ownedMesh != null && ownedTex != null, Is.True, "External VRM mesh/texture must survive RuntimeGltfInstance stripping.");
                Assert.That(extRig.Root.transform.localScale.y, Is.EqualTo(0.92f).Within(1e-4f));
                director.StepGroupDanceAtTime(0.8f, 0.016f);
                Assert.That(Quaternion.Angle(Quaternion.identity, extRig.LeftUpperArm.localRotation), Is.GreaterThan(4.0f));
            }
            finally
            {
                director.StopGroupDance();
                Assert.That(ownedMesh == null && ownedTex == null, Is.True, "Transferred GLTF resources must be disposed on StopGroupDance.");
            }
        }

        [Test]
        public async Task GroupDanceDirector_ExternalVrmaMirrorBasis_CustomChoreography_ExternalVmd_AndRoutineSwitching_WorkCleanly()
        {
            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            Assert.That(File.Exists(smokeVrmaPath), Is.True, $"Missing VRMA fixture at {smokeVrmaPath}");

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            Assert.That(bridge, Is.Not.Null);
            bridge.ResolveReferences();
            bridge.EvaluateClipPoseImmediate("Idle", 0f);

            var directorGo = new GameObject("RoutineVarietyGroupDirector");
            _created.Add(directorGo);
            var director = directorGo.AddComponent<GroupDanceDirector>();
            director.ConfigureReferences(bridge.AvatarContext, urpRig: urpSetup);

            bool vrmaOk = await director.StartGroupDanceAsync(new GroupDanceLaunchOptions
            {
                SquadCount = 2,
                Formation = GroupFormationPreset.Duo,
                SyncPattern = GroupSyncPattern.Mirror,
                RoutineId = smokeVrmaPath
            });
            try
            {
                Assert.That(vrmaOk, Is.True);
                Assert.That(director.ActiveKind, Is.EqualTo(DanceRoutineKind.ExternalVrma));
                director.StepGroupDanceAtTime(0.6f, 0.016f);

                // Verify real Animator.avatar VRMA T-pose mirror basis involution on SampleScene Miyuki
                MiyukiAvatarPoseCompositor comp = bridge.AvatarContext.PoseCompositor;
                Transform pLeftArm = comp.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperArm, bridge.AvatarContext.Animator, bridge.AvatarContext.Vrm10Instance);
                Transform pRightArm = comp.GetHumanoidBoneTransform(HumanBodyBones.RightUpperArm, bridge.AvatarContext.Animator, bridge.AvatarContext.Vrm10Instance);
                Quaternion beforeL = pLeftArm.localRotation;
                Quaternion beforeR = pRightArm.localRotation;
                comp.MirrorCurrentPoseAcrossSagittalPlane(bridge.AvatarRoot.transform, bridge.AvatarContext.Animator, bridge.AvatarContext.Vrm10Instance, useVrmaTPoseBasis: true);
                comp.MirrorCurrentPoseAcrossSagittalPlane(bridge.AvatarRoot.transform, bridge.AvatarContext.Animator, bridge.AvatarContext.Vrm10Instance, useVrmaTPoseBasis: true);
                Assert.That(Mathf.Abs(Quaternion.Dot(beforeL, pLeftArm.localRotation)), Is.GreaterThan(0.9999f));
                Assert.That(Mathf.Abs(Quaternion.Dot(beforeR, pRightArm.localRotation)), Is.GreaterThan(0.9999f));

                // Re-starting BuiltIn WITHOUT StopGroupDance must clear ExternalVrma and switch cleanly to BuiltIn
                bool builtInOk = director.StartGroupDance(new GroupDanceLaunchOptions
                {
                    SquadCount = 2,
                    Formation = GroupFormationPreset.Duo,
                    RoutineId = MiyukiDanceController.CrystalIdolStepId
                });
                Assert.That(builtInOk, Is.True);
                Assert.That(director.ActiveKind, Is.EqualTo(DanceRoutineKind.BuiltIn));

                // CustomChoreography path
                var choreo = ChoreographySequenceSerializer.Sanitize(new ChoreographySequenceDto
                {
                    title = "Group Test Choreo",
                    bpm = 120f,
                    slots = new List<ChoreographyBeatSlot>
                    {
                        new ChoreographyBeatSlot { beatIndex = 0, moveId = ChoreographyMoveCatalog.Moves[0].Id, expression = "happy", energyScale = 1.0f },
                        new ChoreographyBeatSlot { beatIndex = 1, moveId = ChoreographyMoveCatalog.Moves[1].Id, expression = "excited", energyScale = 1.1f }
                    }
                });
                director.SetCustomChoreography(choreo);
                Assert.That(director.StartGroupDance(new GroupDanceLaunchOptions { SquadCount = 2 }), Is.True);
                Assert.That(director.ActiveKind, Is.EqualTo(DanceRoutineKind.CustomChoreography));
                director.StepGroupDanceAtTime(0.6f, 0.016f);

                // ExternalVmd path
                byte[] vmdBytes = BuildMinimalTestVmdBytes();
                director.SetExternalRoutineData(VmdMotionParser.Parse(vmdBytes));
                Assert.That(director.StartGroupDance(new GroupDanceLaunchOptions { SquadCount = 2 }), Is.True);
                Assert.That(director.ActiveKind, Is.EqualTo(DanceRoutineKind.ExternalVmd));
                director.StepGroupDanceAtTime(0.5f, 0.016f);
            }
            finally
            {
                director.StopGroupDance();
            }
        }

        private static byte[] BuildMinimalTestVmdBytes()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            byte[] header = new byte[30];
            System.Text.Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002").CopyTo(header, 0);
            bw.Write(header);
            bw.Write(new byte[20]); // model name
            bw.Write(2); // 2 bone frames
            void WriteBoneFrame(string shiftJisBone, int frame, Vector3 pos, Quaternion rot)
            {
                byte[] nameBytes = new byte[15];
                byte[] raw = System.Text.Encoding.ASCII.GetBytes(shiftJisBone);
                Array.Copy(raw, nameBytes, Math.Min(raw.Length, 15));
                bw.Write(nameBytes);
                bw.Write(frame);
                bw.Write(pos.x); bw.Write(pos.y); bw.Write(pos.z);
                bw.Write(rot.x); bw.Write(rot.y); bw.Write(rot.z); bw.Write(rot.w);
                bw.Write(new byte[64]);
            }
            WriteBoneFrame("center", 0, Vector3.zero, Quaternion.identity);
            WriteBoneFrame("center", 30, new Vector3(0.05f, 0.02f, 0f), Quaternion.Euler(0f, 15f, 0f));
            bw.Write(0); // morph count
            bw.Write(0); // camera count
            bw.Write(0); // light count
            bw.Write(0); // self shadow count
            bw.Write(0); // ik count
            return ms.ToArray();
        }

        [Test]
        public void GroupDanceFiles_StrictlyUnder650Lines_NoAsyncVoid_NoBareCatch_NoFindInUpdate()
        {
            string groupDanceDir = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Runtime", "GroupDance"));
            Assert.That(Directory.Exists(groupDanceDir), Is.True);

            string[] csFiles = Directory.GetFiles(groupDanceDir, "*.cs", SearchOption.AllDirectories);
            Assert.That(csFiles.Length, Is.EqualTo(5));

            var asyncVoidRegex = new Regex(@"\basync\s+void\b", RegexOptions.Compiled);
            var bareCatchRegex = new Regex(@"\bcatch\s*\{", RegexOptions.Compiled);
            foreach (string file in csFiles)
            {
                int lineCount = File.ReadAllLines(file).Length;
                Assert.That(lineCount, Is.LessThan(650), $"{Path.GetFileName(file)} has {lineCount} lines (must be < 650).");
                string text = File.ReadAllText(file);
                Assert.That(asyncVoidRegex.IsMatch(text), Is.False, $"Forbidden async void in {file}");
                Assert.That(bareCatchRegex.IsMatch(text), Is.False, $"Forbidden bare catch in {file}");
                Assert.That(text, Does.Not.Contain("MiyukiUnityBridge"), $"Core GroupDance must not reference MiyukiUnityBridge ({file})");
                Assert.That(text, Does.Not.Contain("FindAnyObjectByType"));
                Assert.That(text, Does.Not.Contain("FindObjectsByType"));
                Assert.That(text, Does.Not.Contain("GameObject.Find"));
            }
        }

        [Test]
        public void GroupDanceModels_AdvanceMasterClock_IsContinuousAcrossPauseAndResume()
        {
            double dspOrigin = 100.0;
            bool wasDsp = false;
            float fallback = 0f;

            // Playing with DSP from t=100.0 to 105.0 -> master reaches 5.0s
            float t1 = GroupDanceLaunchOptions.AdvanceMasterClock(0.016f, true, true, true, 100.0, ref dspOrigin, ref wasDsp, ref fallback);
            float t2 = GroupDanceLaunchOptions.AdvanceMasterClock(0.016f, true, true, true, 105.0, ref dspOrigin, ref wasDsp, ref fallback);
            Assert.That(t1, Is.EqualTo(0f).Within(0.001f));
            Assert.That(t2, Is.EqualTo(5.0f).Within(0.001f));
            Assert.That(wasDsp, Is.True);

            // Pause music for 10 real DSP seconds (fallback advances only by small dt 0.05s, NEVER snaps back to 0!)
            float tPaused = GroupDanceLaunchOptions.AdvanceMasterClock(0.05f, true, true, false, 115.0, ref dspOrigin, ref wasDsp, ref fallback);
            Assert.That(tPaused, Is.EqualTo(5.05f).Within(0.001f));
            Assert.That(wasDsp, Is.False);

            // Resume music at DSP 120.0 -> must re-anchor smoothly at 5.05s with ZERO forward jump!
            float tResume0 = GroupDanceLaunchOptions.AdvanceMasterClock(0.016f, true, true, true, 120.0, ref dspOrigin, ref wasDsp, ref fallback);
            float tResume1 = GroupDanceLaunchOptions.AdvanceMasterClock(0.016f, true, true, true, 121.25, ref dspOrigin, ref wasDsp, ref fallback);
            Assert.That(tResume0, Is.EqualTo(5.05f).Within(0.001f));
            Assert.That(tResume1, Is.EqualTo(6.30f).Within(0.001f));
        }

        private FakeRig CreateSyntheticHumanoidRig(string name, bool rotateArmatureParent90)
        {
            var root = new GameObject(name);
            _created.Add(root);

            var armParent = new GameObject("Armature").transform;
            armParent.SetParent(root.transform, false);
            if (rotateArmatureParent90) armParent.localRotation = Quaternion.Euler(0f, 90f, 0f);

            Transform hips = MakeBone("J_Bip_C_Hips", armParent, new Vector3(0f, 0.94f, 0f));
            Transform spine = MakeBone("J_Bip_C_Spine", hips, new Vector3(0f, 0.12f, 0f));
            Transform chest = MakeBone("J_Bip_C_Chest", spine, new Vector3(0f, 0.14f, 0f));
            Transform upperChest = MakeBone("J_Bip_C_UpperChest", chest, new Vector3(0f, 0.14f, 0f));
            Transform neck = MakeBone("J_Bip_C_Neck", upperChest, new Vector3(0f, 0.12f, 0f));
            Transform head = MakeBone("J_Bip_C_Head", neck, new Vector3(0f, 0.10f, 0f));

            Transform lShoulder = MakeBone("J_Bip_L_Shoulder", upperChest, new Vector3(-0.08f, 0.10f, 0f));
            Transform lUpperArm = MakeBone("J_Bip_L_UpperArm", lShoulder, new Vector3(-0.10f, 0f, 0f));
            Transform lLowerArm = MakeBone("J_Bip_L_LowerArm", lUpperArm, new Vector3(-0.22f, 0f, 0f));
            MakeBone("J_Bip_L_Hand", lLowerArm, new Vector3(-0.20f, 0f, 0f));

            Transform rShoulder = MakeBone("J_Bip_R_Shoulder", upperChest, new Vector3(0.08f, 0.10f, 0f));
            Transform rUpperArm = MakeBone("J_Bip_R_UpperArm", rShoulder, new Vector3(0.10f, 0f, 0f));
            Transform rLowerArm = MakeBone("J_Bip_R_LowerArm", rUpperArm, new Vector3(0.22f, 0f, 0f));
            MakeBone("J_Bip_R_Hand", rLowerArm, new Vector3(0.20f, 0f, 0f));

            Transform lUpLeg = MakeBone("J_Bip_L_UpperLeg", hips, new Vector3(-0.09f, -0.04f, 0f));
            Transform lLoLeg = MakeBone("J_Bip_L_LowerLeg", lUpLeg, new Vector3(0f, -0.38f, 0f));
            Transform lFoot = MakeBone("J_Bip_L_Foot", lLoLeg, new Vector3(0f, -0.38f, 0f));
            MakeBone("J_Bip_L_Toes", lFoot, new Vector3(0f, -0.10f, 0.10f));

            Transform rUpLeg = MakeBone("J_Bip_R_UpperLeg", hips, new Vector3(0.09f, -0.04f, 0f));
            Transform rLoLeg = MakeBone("J_Bip_R_LowerLeg", rUpLeg, new Vector3(0f, -0.38f, 0f));
            Transform rFoot = MakeBone("J_Bip_R_Foot", rLoLeg, new Vector3(0f, -0.38f, 0f));
            MakeBone("J_Bip_R_Toes", rFoot, new Vector3(0f, -0.10f, 0.10f));

            Shader mtoon = Shader.Find("JoyfulPascal/AAAAnimeToon") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var sharedMat = new Material(mtoon) { name = "Body_Outfit_Mat" };
            _created.Add(sharedMat);

            var bodyGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bodyGo.name = "Body";
            bodyGo.transform.SetParent(root.transform, false);
            UnityEngine.Object.DestroyImmediate(bodyGo.GetComponent<Collider>());
            bodyGo.GetComponent<MeshRenderer>().sharedMaterial = sharedMat;

            var comp = new MiyukiAvatarPoseCompositor();
            comp.RebindHumanoidBoneReferences(root.transform, null, null, null);
            comp.CaptureRestPoses(root.transform, null, null);

            // Populate a simple built-in clip so GroupDanceDirector & backup retargeting execute
            var clip = new MiyukiRuntimeGestureClip
            {
                name = MiyukiDanceController.CrystalIdolStepId,
                duration = 2.0f,
                loop = true,
                includesLowerBodyPose = true
            };
            clip.tracks.Add(new MiyukiRuntimeBoneTrack
            {
                humanoidBone = "LeftUpperArm",
                boneTransform = lUpperArm,
                times = new[] { 0f, 1.0f, 2.0f },
                rotations = new[] { lUpperArm.localRotation, lUpperArm.localRotation * Quaternion.Euler(0f, 35f, 0f), lUpperArm.localRotation }
            });
            comp.BuildGestureLookup(new[] { clip });

            return new FakeRig
            {
                Root = root,
                ArmatureParent = armParent,
                Hips = hips,
                Spine = spine,
                Head = head,
                LeftUpperArm = lUpperArm,
                RightUpperArm = rUpperArm,
                LeftFoot = lFoot,
                RightFoot = rFoot,
                SharedMaterial = sharedMat,
                Compositor = comp
            };
        }

        private static Transform MakeBone(string boneName, Transform parent, Vector3 localPos)
        {
            var go = new GameObject(boneName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return go.transform;
        }
    }
}
