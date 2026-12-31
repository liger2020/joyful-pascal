using System;
using System.Collections.Generic;
using UniGLTF.SpringBoneJobs.Blittables;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum GroupFormationPreset
    {
        Duo = 0,
        Triangle = 1,
        VShape = 2,
        Diamond = 3,
        Line5 = 4
    }

    public enum GroupSyncPattern
    {
        Unison = 0,
        Mirror = 1,
        CanonWave = 2
    }

    public enum GroupDancerRole
    {
        Center = 0,
        BackupLeft = 1,
        BackupRight = 2,
        WingLeft = 3,
        WingRight = 4
    }

    public enum GroupCameraMode
    {
        WideFormation = 0,
        AutoSoloistCuts = 1
    }

    public enum GroupStageBoundsPreset
    {
        CozyRoomOpenFloor = 0,
        CrystalHoloStage = 1,
        StudioStage = 2,
        ModernLoft = 3,
        CafeWindow = 4,
        NightBalcony = 5,
        GaussianSplatRoom = 6
    }

    [Serializable]
    public sealed class GroupDancerSlot
    {
        public int SlotIndex;
        public string AvatarId = string.Empty;
        public string DisplayName = string.Empty;
        public GroupDancerRole Role = GroupDancerRole.Center;
        public AvatarRenderStyleMode RenderStyleMode = AvatarRenderStyleMode.Auto;
        public ResolvedAvatarRenderProfile ResolvedProfile = ResolvedAvatarRenderProfile.AnimeToon;
        public MiyukiOutfitId OutfitId = MiyukiOutfitId.HonorUniform;
        public bool GlassesEnabled;
        public bool HeadphonesEnabled;
        public float HeightScale = 1.0f;
        public MiyukiAvatarContext Context;
        public Transform RootTransform;
        public GroupDancerActor Actor;
        public bool MirrorPose;
        public int RankFromCenter;
        public string VrmPath = string.Empty;
        public string ChatEmotion = "neutral";
        public string ChatViseme = string.Empty;
        public float SpeakingWeight01;
        public Vector2 LookAtTarget;

        public GroupDancerSlot CloneConfig()
        {
            return new GroupDancerSlot
            {
                SlotIndex = SlotIndex,
                AvatarId = AvatarId,
                DisplayName = DisplayName,
                Role = Role,
                RenderStyleMode = RenderStyleMode,
                ResolvedProfile = ResolvedProfile,
                OutfitId = OutfitId,
                GlassesEnabled = GlassesEnabled,
                HeadphonesEnabled = HeadphonesEnabled,
                HeightScale = Mathf.Clamp(HeightScale > 0.01f ? HeightScale : 1.0f, 0.65f, 1.45f),
                MirrorPose = MirrorPose,
                RankFromCenter = RankFromCenter,
                VrmPath = VrmPath
            };
        }
    }

    [Serializable]
    public sealed class GroupDanceConfig
    {
        public int SquadCount = 2;
        public GroupFormationPreset Formation = GroupFormationPreset.Duo;
        public DanceStageMode StageMode = DanceStageMode.CozyRoomOpenFloor;
        public GroupCameraMode CameraMode = GroupCameraMode.WideFormation;
        public List<GroupDancerSlot> Slots = new List<GroupDancerSlot>();

        public GroupDanceLaunchOptions ToHangoutLaunchOptions()
        {
            int count = Mathf.Clamp(SquadCount, 2, 3);
            GroupFormationPreset form = Formation == GroupFormationPreset.Triangle && count >= 3
                ? GroupFormationPreset.Triangle
                : (count >= 3 ? GroupFormationPreset.Triangle : GroupFormationPreset.Duo);
            return new GroupDanceLaunchOptions
            {
                SquadCount = count,
                Formation = form,
                SyncPattern = GroupSyncPattern.Unison,
                CanonBeatLag = 0f,
                CameraMode = CameraMode,
                StageMode = StageMode,
                RoutineId = "Idle"
            };
        }
    }

    [Serializable]
    public sealed class GroupDanceLaunchOptions
    {
        public int SquadCount = 3;
        public GroupFormationPreset Formation = GroupFormationPreset.Triangle;
        public GroupSyncPattern SyncPattern = GroupSyncPattern.Unison;
        public float CanonBeatLag = 0.5f;
        public GroupCameraMode CameraMode = GroupCameraMode.WideFormation;
        public DanceStageMode StageMode = DanceStageMode.CrystalHoloStage;
        public string RoutineId = MiyukiDanceController.CrystalIdolStepId;
        public string PartnerVrmaPath;
        public float BpmOverride;

        public GroupDanceLaunchOptions Sanitize()
        {
            float safeLag = (float.IsNaN(CanonBeatLag) || float.IsInfinity(CanonBeatLag))
                ? 0.5f
                : Mathf.Clamp(CanonBeatLag, 0f, 4.0f);
            float safeBpm = (float.IsNaN(BpmOverride) || float.IsInfinity(BpmOverride) || BpmOverride <= 0f)
                ? 0f
                : Mathf.Clamp(BpmOverride, 60f, 180f);

            return new GroupDanceLaunchOptions
            {
                SquadCount = Mathf.Clamp(SquadCount, 2, 5),
                Formation = Formation,
                SyncPattern = SyncPattern,
                CanonBeatLag = safeLag,
                CameraMode = CameraMode,
                StageMode = StageMode,
                RoutineId = string.IsNullOrWhiteSpace(RoutineId)
                    ? MiyukiDanceController.CrystalIdolStepId
                    : RoutineId.Trim(),
                PartnerVrmaPath = string.IsNullOrWhiteSpace(PartnerVrmaPath)
                    ? null
                    : PartnerVrmaPath.Trim(),
                BpmOverride = safeBpm
            };
        }

        internal static ChoreographyMoveDefinition EvaluateChoreographyAtTime(
            ChoreographySequenceDto choreography,
            float dancerTimeSec,
            float tempoScale,
            out float clipTime,
            out string expression)
        {
            float bpm = Mathf.Clamp(choreography.bpm, ChoreographySequenceSerializer.MinBpm, ChoreographySequenceSerializer.MaxBpm);
            float beatSec = 60f / bpm;
            float beatFloat = Mathf.Max(0f, dancerTimeSec * (bpm / 60f) * tempoScale);
            int totalBeats = Math.Max(1, choreography.slots.Count);
            int beatIdx = Mathf.FloorToInt(beatFloat) % totalBeats;
            float beatFrac = beatFloat - Mathf.Floor(beatFloat);

            ChoreographyBeatSlot beatSlot = choreography.slots[beatIdx] ?? new ChoreographyBeatSlot();
            ChoreographyMoveDefinition moveDef = ChoreographyMoveCatalog.GetByIdOrDefault(beatSlot.moveId);
            int runStart = beatIdx;
            while (runStart > 0)
            {
                ChoreographyBeatSlot prevSlot = choreography.slots[runStart - 1];
                if (prevSlot == null || !string.Equals(prevSlot.moveId, moveDef.Id, StringComparison.OrdinalIgnoreCase)) break;
                runStart--;
            }
            float energy = Mathf.Clamp(beatSlot.energyScale > 0f ? beatSlot.energyScale : moveDef.DefaultEnergyScale, 0.4f, 1.8f);
            clipTime = moveDef.ClipStartOffsetSec + ((beatIdx - runStart) + beatFrac) * beatSec * energy;
            expression = ChoreographySequenceSerializer.NormalizeExpression(beatSlot.expression, moveDef.DefaultExpression);
            return moveDef;
        }

        internal static void PopulateBaseDanceFacialWeights(
            DanceRoutineKind kind,
            VmdMotionData vmdData,
            in VmdEvaluatedPose vmdPose,
            VrmaMotionClip vrmaClip,
            string choreoExpr,
            float beatPulse,
            float fallbackSmileBase,
            float fallbackBlush,
            Dictionary<string, float> exprOut,
            out bool clipHasBlink,
            out bool clipHasViseme)
        {
            bool clipHasEmotion = false;
            clipHasBlink = false;
            clipHasViseme = false;

            if (kind == DanceRoutineKind.ExternalVmd && vmdData != null && vmdData.HasMorphTrack)
            {
                exprOut.Clear();
                foreach (var kvp in vmdPose.VrmExpressionWeights) exprOut[kvp.Key] = kvp.Value;
                clipHasEmotion = clipHasBlink = clipHasViseme = true;
            }
            else if (kind == DanceRoutineKind.ExternalVrma && vrmaClip != null)
            {
                clipHasEmotion = vrmaClip.HasEmotionExpressions;
                clipHasBlink = vrmaClip.HasBlinkExpressions;
                clipHasViseme = vrmaClip.HasVisemeExpressions;
            }
            else if (kind == DanceRoutineKind.CustomChoreography && !string.IsNullOrEmpty(choreoExpr))
            {
                exprOut.Clear();
                exprOut[choreoExpr] = Mathf.Clamp(0.45f + beatPulse * 0.25f, 0.35f, 0.78f);
                if (string.Equals(choreoExpr, "happy", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(choreoExpr, "neutral", StringComparison.OrdinalIgnoreCase))
                {
                    exprOut["softCatSmile"] = 0.38f;
                    exprOut["cheekBlush"] = 0.32f;
                }
                clipHasEmotion = true;
            }
            else
            {
                exprOut.Clear();
            }

            if (!clipHasEmotion)
            {
                exprOut["happy"] = Mathf.Clamp(0.18f + beatPulse * 0.14f, 0.14f, 0.34f);
                exprOut["softCatSmile"] = fallbackSmileBase;
                exprOut["cheekBlush"] = fallbackBlush;
            }
        }

        internal static void ApplyEvaluatedVmdToRig(
            MiyukiAvatarPoseCompositor comp, IMiyukiAvatarPoseHost poseHost, Transform rootTf,
            Animator anim, Vrm10Instance vrm, in VmdEvaluatedPose vmdPose)
        {
            if (poseHost != null)
            {
                poseHost.ApplyDanceHipsOffset(vmdPose.HipsOffsetUnity);
                foreach (var kvp in vmdPose.BoneLocalRotationsCharSpace)
                    poseHost.ApplyDanceBoneNormalizedRotation(kvp.Key, kvp.Value);
                if (vmdPose.HasAnyFootIk)
                    poseHost.ApplyVmdFootIk(in vmdPose);
            }
            else if (comp != null)
            {
                comp.ApplyDanceHipsOffset(rootTf, vmdPose.HipsOffsetUnity, anim, vrm);
                foreach (var kvp in vmdPose.BoneLocalRotationsCharSpace)
                    comp.ApplyDanceBoneNormalizedRotation(kvp.Key, kvp.Value, anim, vrm);
                if (vmdPose.HasAnyFootIk)
                    comp.ApplyVmdFootIk(rootTf, in vmdPose, anim, vrm);
            }
        }

        internal static void ApplyDanceFootGroundingAndFloorGuard(
            MiyukiAvatarPoseCompositor comp, IMiyukiAvatarPoseHost poseHost, Transform rootTf,
            Vrm10Instance vrm, float dt, bool hasExplicitFootIk, bool stepTurnDamping)
        {
            if (dt > 1e-5f)
            {
                if (poseHost != null) poseHost.ApplyDanceFootGrounding(dt, poseHost.IsDesktopOverlayMode, hasExplicitFootIk);
                else if (comp != null && rootTf != null) comp.ApplyDanceFootGrounding(dt, rootTf, isOverlayClamped: false, hasExplicitFootIk: hasExplicitFootIk);
            }
            if (poseHost != null) poseHost.EnsureDanceFeetAboveFloor(0.002f);
            else if (comp != null && rootTf != null) comp.EnsureDanceFeetAboveFloor(rootTf, 0.002f);
            if (stepTurnDamping && comp != null && rootTf != null)
            {
                bool vrmReady = MiyukiFacialExpressionController.IsVrmRuntimeReady(vrm);
                comp.EnsureTouchSpringColliderReconstructedIfReady(vrm, vrmReady);
                comp.StepTurnSafeSpringBoneDamping(dt, rootTf, vrm, vrmReady, isDancing: true);
            }
        }

        internal static void ApplyEvaluatedVrmaToRig(
            MiyukiAvatarPoseCompositor comp, IMiyukiAvatarPoseHost poseHost, Transform rootTf,
            Animator anim, Vrm10Instance vrm, Vector3 hipsOffset, Dictionary<HumanBodyBones, Quaternion> rots)
        {
            if (poseHost != null)
            {
                poseHost.ResetHumanoidNonFingerBonesToVrmaTPose();
                poseHost.ApplyVrmaHipsOffset(hipsOffset);
                foreach (var kvp in rots) poseHost.ApplyVrmaBoneNormalizedRotation(kvp.Key, kvp.Value);
            }
            else if (comp != null)
            {
                comp.ResetHumanoidNonFingerBonesToVrmaTPose(rootTf, anim, vrm);
                comp.ApplyVrmaHipsOffset(rootTf, hipsOffset, anim, vrm);
                foreach (var kvp in rots) comp.ApplyVrmaBoneNormalizedRotation(rootTf, kvp.Key, kvp.Value, anim, vrm);
            }
        }

        internal static void PopulateHangoutFacialWeights(
            string emotion, string viseme, float speakingWeight01, float elapsedSec, float blinkWeight,
            Dictionary<string, float> exprOut)
        {
            exprOut.Clear();
            string cleanEmotion = MiyukiFacialExpressionController.NormalizeEmotionName(emotion);
            bool isWarmSmile = string.Equals(cleanEmotion, "happy", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(cleanEmotion, "relaxed", StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(cleanEmotion, "neutral", StringComparison.OrdinalIgnoreCase))
                exprOut[cleanEmotion] = isWarmSmile ? 0.36f : 1.0f;
            if (isWarmSmile)
            {
                exprOut["softCatSmile"] = 0.24f;
                exprOut["cheekBlush"] = 0.18f;
            }
            if (blinkWeight > 0.01f) exprOut["blink"] = Mathf.Clamp01(blinkWeight);

            float speakW = Mathf.Clamp01(speakingWeight01);
            if (speakW > 0.01f)
            {
                string cleanViseme = MiyukiFacialExpressionController.NormalizeVisemeName(viseme);
                if (!string.IsNullOrEmpty(cleanViseme)) exprOut[cleanViseme] = speakW;
                else
                {
                    exprOut["aa"] = Mathf.Clamp01(speakW * (0.55f + 0.35f * Mathf.Sin(elapsedSec * 9.5f)));
                    exprOut["oh"] = Mathf.Clamp01(speakW * 0.28f * (0.5f + 0.5f * Mathf.Cos(elapsedSec * 7.2f)));
                }
            }
        }

        internal static void ApplyHangoutEyeGaze(Vrm10Instance vrm, MiyukiAvatarPoseCompositor comp, Vector2 lookAtCurrent)
        {
            float eyeYaw = lookAtCurrent.x * 11f, eyePitch = lookAtCurrent.y * 7f;
            if (MiyukiFacialExpressionController.IsVrmRuntimeReady(vrm) && vrm.Runtime.LookAt != null)
            {
                vrm.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;
                vrm.Runtime.LookAt.SetYawPitchManually(eyeYaw, eyePitch);
            }
            else if (comp != null)
            {
                if (comp.LeftEyeBone != null) comp.ApplyWorldAlignedDeltaRotation(comp.LeftEyeBone, -eyePitch, eyeYaw);
                if (comp.RightEyeBone != null) comp.ApplyWorldAlignedDeltaRotation(comp.RightEyeBone, -eyePitch, eyeYaw);
            }
        }

        internal static void ApplyHangoutLookAtToPose(MiyukiAvatarPoseCompositor comp, Vector2 lookAtTarget)
        {
            if (comp == null) return;
            float yawDeg = Mathf.Clamp(lookAtTarget.x, -1f, 1f) * 32f;
            float pitchDeg = Mathf.Clamp(lookAtTarget.y, -1f, 1f) * 18f;
            if (Mathf.Abs(yawDeg) <= 0.05f && Mathf.Abs(pitchDeg) <= 0.05f) return;
            if (comp.UpperChestBone != null) comp.ApplyWorldAlignedDeltaRotation(comp.UpperChestBone, -pitchDeg * 0.14f, yawDeg * 0.14f);
            if (comp.NeckBone != null) comp.ApplyWorldAlignedDeltaRotation(comp.NeckBone, -pitchDeg * 0.36f, yawDeg * 0.36f);
            if (comp.HeadBone != null) comp.ApplyWorldAlignedDeltaRotation(comp.HeadBone, -pitchDeg * 0.50f, yawDeg * 0.50f);
        }

        internal static void StepPrimaryHangoutSlot(
            MiyukiAvatarContext primaryCtx, GroupDancerSlot slot0, float elapsedSec, float safeDt,
            ref Vector2 lookAtCurrent, Dictionary<string, float> exprScratch, Dictionary<string, float> speechVisemeScratch)
        {
            if (primaryCtx == null || slot0 == null) return;
            float alpha = safeDt > 0f && Application.isPlaying ? (1f - Mathf.Exp(-safeDt / 0.14f)) : 1f;
            lookAtCurrent = Vector2.Lerp(lookAtCurrent, slot0.LookAtTarget, alpha);
            IMiyukiAvatarPoseHost poseHost = primaryCtx.PoseHost;
            MiyukiAvatarPoseCompositor comp = primaryCtx.PoseCompositor;
            if (poseHost != null && !Application.isPlaying) { poseHost.RestoreRestPosesPublic(); poseHost.EvaluateBuiltInDanceClipAtTime("Idle", elapsedSec, false, 0f); }
            else if (poseHost == null && comp != null) { comp.RestoreRestPoses(); comp.EvaluateBuiltInDanceClipAtTime("Idle", elapsedSec, false, 0f); }
            if (Application.isPlaying && poseHost != null && primaryCtx.IkController != null) primaryCtx.IkController.ikActive = false;
            ApplyHangoutLookAtToPose(comp, lookAtCurrent);
            if (poseHost != null) poseHost.EnsureDanceFeetAboveFloor(0.002f);
            else if (comp != null && slot0.RootTransform != null) comp.EnsureDanceFeetAboveFloor(slot0.RootTransform, 0.002f);
            if (comp != null && slot0.RootTransform != null)
            {
                primaryCtx.ContactShadow?.UpdateContactShadows(
                    slot0.RootTransform, comp.LeftFootBone, comp.RightFootBone, comp.LeftToesBone, comp.RightToesBone,
                    poseHost != null && poseHost.IsDesktopOverlayMode, isSeated: false,
                    comp.RestFootMinLocalY * comp.CurrentFootScaleRatio(slot0.RootTransform));
            }
            PopulateHangoutFacialWeights(slot0.ChatEmotion, slot0.ChatViseme, slot0.SpeakingWeight01, elapsedSec, 0f, exprScratch);
            if (slot0.SpeakingWeight01 > 0.01f && poseHost != null && poseHost.SampleActiveSpeechVisemesForDance(safeDt, speechVisemeScratch))
                foreach (var kvp in speechVisemeScratch) exprScratch[kvp.Key] = kvp.Value;
            if (poseHost != null) poseHost.ApplyDanceFacialWeights(exprScratch);
            else primaryCtx.ExpressionController?.ApplyDanceFacialWeights(exprScratch, primaryCtx.Vrm10Instance, null, null);
            ApplyHangoutEyeGaze(primaryCtx.Vrm10Instance, comp, lookAtCurrent);
        }

        internal static void ApplyMixedStyleArbitration(
            IReadOnlyList<GroupDancerSlot> slots, MiyukiAvatarContext primaryCtx, IMiyukiUrpRig urpRig)
        {
            bool anyAnimeToon = false;
            bool anyPbr = false;
            bool allPbr = slots != null && slots.Count > 0;
            if (slots != null)
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i] == null) continue;
                    if (slots[i].ResolvedProfile == ResolvedAvatarRenderProfile.AnimeToon) { anyAnimeToon = true; allPbr = false; }
                    else anyPbr = true;
                }
            }
            MiyukiOutlineRenderFeature.SuppressOutlines = !anyAnimeToon;
            urpRig?.SetRenderStyleTonemappingOverride(allPbr ? ResolvedAvatarRenderProfile.SemiRealisticPbr : ResolvedAvatarRenderProfile.AnimeToon);
            WorkPeriod period = primaryCtx?.EnvironmentDirector != null ? primaryCtx.EnvironmentDirector.ResolvedWorkPeriod : WorkPeriod.Night;
            float mixedTonemapComp = (anyPbr && !allPbr) ? 0.96f : 1.0f;
            // Light Layer 2 isolates MiyukiPbrFrontFillLight strictly to PBR dancers so mixed squads stay balanced
            primaryCtx?.IblProbeController?.SetPbrIblActive(anyPbr, period, enableFrontFill: anyPbr, tonemapComp: mixedTonemapComp);
        }

        internal static void RestorePrimaryStyleArbitration(
            MiyukiAvatarContext primaryCtx, IMiyukiUrpRig urpRig, bool savedSuppressOutlines)
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = savedSuppressOutlines;
            if (primaryCtx == null) return;
            ResolvedAvatarRenderProfile primaryProfile = AvatarStyleDetector.DetectRenderProfile(primaryCtx.AvatarRoot, AvatarRenderStyleMode.Auto).ResolvedProfile;
            urpRig?.SetRenderStyleTonemappingOverride(primaryProfile);
            WorkPeriod period = primaryCtx.EnvironmentDirector != null ? primaryCtx.EnvironmentDirector.ResolvedWorkPeriod : WorkPeriod.Night;
            primaryCtx.IblProbeController?.SetPbrIblActive(primaryProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr, period);
        }

        internal static void SetVrmSpringBoneWritebackStop(Vrm10Instance vrm, bool stopWriteback)
        {
            if (MiyukiFacialExpressionController.IsVrmRuntimeReady(vrm) && vrm.Runtime?.SpringBone != null)
                vrm.Runtime.SpringBone.SetModelLevel(vrm.transform, new BlittableModelLevel(stopSpringBoneWriteback: stopWriteback));
        }

        internal static void RestoreFrozenBoneSnapshot(Dictionary<Transform, Quaternion> rots, Transform hipsBone, Vector3 hipsLocalPos)
        {
            if (rots == null || rots.Count == 0) return;
            foreach (var kvp in rots) if (kvp.Key != null) kvp.Key.localRotation = kvp.Value;
            if (hipsBone != null) hipsBone.localPosition = hipsLocalPos;
        }

        public static float AdvanceMasterClock(
            float dt,
            bool isPlaying,
            bool hasDspOrigin,
            bool isMusicPlaying,
            double currentDspTime,
            ref double dspOriginSec,
            ref bool wasUsingDspClock,
            ref float fallbackElapsedSec)
        {
            if (isPlaying && hasDspOrigin && isMusicPlaying)
            {
                if (!wasUsingDspClock)
                {
                    dspOriginSec = currentDspTime - fallbackElapsedSec;
                    wasUsingDspClock = true;
                }
                float dspElapsed = (float)Math.Max(0.0, currentDspTime - dspOriginSec);
                fallbackElapsedSec = dspElapsed;
                return dspElapsed;
            }

            wasUsingDspClock = false;
            fallbackElapsedSec = Mathf.Max(0f, fallbackElapsedSec + Mathf.Max(0f, dt));
            return fallbackElapsedSec;
        }

        internal static void ApplyLiveFormationTransition(
            IReadOnlyList<GroupDancerSlot> slots,
            GroupDanceLaunchOptions activeOptions,
            MiyukiAvatarContext primaryContext,
            Vector3 savedPrimaryPos,
            Quaternion savedPrimaryRot,
            List<Vector3> slotPositionsScratch,
            Vector3? soloistHipsPos)
        {
            int count = slots.Count;
            float maxHeightScale = 1.0f;
            for (int i = 0; i < count; i++)
            {
                if (slots[i] != null && slots[i].HeightScale > 0.01f)
                    maxHeightScale = Mathf.Max(maxHeightScale, Mathf.Clamp(slots[i].HeightScale, 0.65f, 1.45f));
            }
            GroupFormationPlacement[] placements = GroupFormationLibrary.SolveFormation(
                activeOptions.Formation, count, activeOptions.StageMode, maxHeightScale);
            slotPositionsScratch.Clear();
            for (int i = 0; i < count && i < placements.Length; i++)
            {
                GroupDancerSlot slot = slots[i];
                if (slot == null) continue;
                GroupFormationPlacement p = placements[i];
                slot.Role = p.Role;
                slot.RankFromCenter = p.RankFromCenter;
                slot.MirrorPose = activeOptions.SyncPattern == GroupSyncPattern.Mirror &&
                                  (p.Role == GroupDancerRole.BackupRight || p.Role == GroupDancerRole.WingRight);
                Vector3 worldPos = savedPrimaryPos + p.Offset;
                Quaternion worldRot = savedPrimaryRot * Quaternion.Euler(0f, p.FacingYawDeg, 0f);
                slotPositionsScratch.Add(worldPos);
                if (i == 0 && primaryContext.AvatarRoot != null)
                {
                    Transform primaryTf = primaryContext.AvatarRoot.transform;
                    primaryTf.position = worldPos;
                    primaryTf.rotation = worldRot;
                }
                else if (slot.Actor != null)
                {
                    slot.Actor.transform.position = worldPos;
                    slot.Actor.transform.rotation = worldRot;
                }
            }
            MiyukiCameraDirector camDir = primaryContext.CameraDirector;
            if (camDir != null && slotPositionsScratch.Count > 0)
            {
                var framing = GroupFormationLibrary.ComputeRecommendedCameraFraming(slotPositionsScratch, 32f, maxHeightScale);
                camDir.SetGroupDanceFraming(framing.lookCenter, framing.distanceMeters, framing.fovDeg, immediate: !Application.isPlaying);
                camDir.SetGroupSoloistTarget(activeOptions.CameraMode == GroupCameraMode.AutoSoloistCuts ? soloistHipsPos : (Vector3?)null);
            }
        }

        internal static Vector3 ResolveSlotHipsWorldPosition(IReadOnlyList<GroupDancerSlot> slots, MiyukiAvatarContext primaryContext, int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= slots.Count) return Vector3.up * 0.94f;
            if (slotIndex == 0)
            {
                if (primaryContext?.PoseHost != null) return primaryContext.PoseHost.GetHipsWorldPosition();
                if (primaryContext?.PoseCompositor != null && primaryContext.AvatarRoot != null)
                    return primaryContext.PoseCompositor.GetHipsWorldPosition(primaryContext.AvatarRoot.transform);
            }
            GroupDancerActor actor = slots[slotIndex].Actor;
            if (actor != null) return actor.GetHipsWorldPosition();
            Transform rt = slots[slotIndex].RootTransform;
            return rt != null ? rt.position + Vector3.up * 0.94f : Vector3.up * 0.94f;
        }

        internal static void CleanupBackupSlots(IReadOnlyList<GroupDancerSlot> slots, MiyukiAvatarContext primaryContext, Transform backupContainer, Action<GameObject> destroySafe)
        {
            for (int i = 1; i < slots.Count; i++)
            {
                GroupDancerSlot s = slots[i];
                if (s?.Actor != null) { s.Actor.DisposeOwnedResources(); destroySafe(s.Actor.gameObject); s.Actor = null; }
                else if (s?.RootTransform != null && s.RootTransform.gameObject != primaryContext?.AvatarRoot) { destroySafe(s.RootTransform.gameObject); s.RootTransform = null; }
            }
            if (backupContainer != null) for (int c = backupContainer.childCount - 1; c >= 0; c--) destroySafe(backupContainer.GetChild(c).gameObject);
        }
    }
}
