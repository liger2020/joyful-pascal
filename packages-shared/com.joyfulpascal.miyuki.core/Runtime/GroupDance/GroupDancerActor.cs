using System;
using System.Collections.Generic;
using UniGLTF;
using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Isolated per-backup-dancer runtime wrapper used by <see cref="GroupDanceDirector"/>.
    /// Zero dependency on host bridge classes; owns per-dancer material instances,
    /// wardrobe visibility, foot contact shadows, pose retargeting, and facial/lip overlay.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GroupDancerActor : MonoBehaviour
    {
        private sealed class RetargetedTrack
        {
            public MiyukiRuntimeBoneTrack SrcTrack;
            public Transform SrcParent;
            public Transform DstBone;
            public bool HasRestMapping;
            public MiyukiBoneRestPose SrcRest;
            public MiyukiBoneRestPose DstRest;
        }

        private sealed class RetargetedClip
        {
            public float Duration;
            public bool Loop;
            public readonly List<RetargetedTrack> Tracks = new List<RetargetedTrack>();
        }

        private GroupDancerSlot _slot;
        private MiyukiAvatarContext _context;
        private MiyukiAvatarPoseCompositor _poseCompositor;
        private MiyukiFacialExpressionController _expressionController;
        private MiyukiWardrobeController _wardrobeController;
        private MiyukiContactShadow _contactShadow;

        private Animator _animator;
        private Vrm10Instance _vrmInstance;
        private SkinnedMeshRenderer _characterMesh;
        private SkinnedMeshRenderer[] _characterMeshes;

        private MiyukiAvatarPoseCompositor _primaryCompositor;
        private Transform _primaryRootTf;
        private Animator _primaryAnimator;
        private Vrm10Instance _primaryVrm;

        private readonly List<Material> _ownedMaterials = new List<Material>();
        private readonly List<UnityEngine.Object> _ownedGltfResources = new List<UnityEngine.Object>();
        private readonly Dictionary<string, RetargetedClip> _retargetedClipCache =
            new Dictionary<string, RetargetedClip>(StringComparer.OrdinalIgnoreCase);

        private VmdEvaluatedPose _vmdPoseScratch = new VmdEvaluatedPose(true);
        private readonly Dictionary<HumanBodyBones, Quaternion> _vrmaRotScratch = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<string, float> _exprScratch = new Dictionary<string, float>(32, StringComparer.OrdinalIgnoreCase);

        private float _winkEnvelope;
        private int _lastWinkBeat = -1;
        private float _nextAutoBlinkTime = 2.4f;
        private float _autoBlinkElapsed = -1f;
        private float _currentVocalMouth;
        private bool _materialsIsolated;
        private bool _initialized;
        private string _chatEmotion = "neutral";
        private string _chatViseme = string.Empty;
        private float _chatSpeakingWeight01;
        private Vector2 _chatLookAtTarget;
        private Vector2 _chatLookAtCurrent;
        private bool _isPoseFrozen;
        private readonly Dictionary<Transform, Quaternion> _frozenBoneLocalRots = new Dictionary<Transform, Quaternion>(64);
        private Vector3 _frozenHipsLocalPos;
        public Vector2 CurrentChatLookAt => _chatLookAtCurrent;
        public bool IsPoseFrozen => _isPoseFrozen;

        public GroupDancerSlot Slot => _slot;
        public MiyukiAvatarContext AvatarContext => _context;
        public MiyukiAvatarPoseCompositor PoseCompositor => _poseCompositor;
        public MiyukiWardrobeController WardrobeController => _wardrobeController;
        public MiyukiContactShadow ContactShadow => _contactShadow;
        public IReadOnlyList<Material> OwnedMaterials => _ownedMaterials;

        public static GroupDancerActor CreateFromPrimaryClone(
            GameObject primaryAvatarRoot, Transform liveParent, GroupDancerSlot slot,
            MiyukiAvatarPoseCompositor primaryCompositor, Transform primaryRootTf,
            Animator primaryAnimator = null, Vrm10Instance primaryVrm = null)
        {
            if (primaryAvatarRoot == null || slot == null) return null;
            var stagingGo = new GameObject("__GroupDancerCloneStaging");
            stagingGo.SetActive(false);
            try
            {
                GameObject cloneGo = Instantiate(primaryAvatarRoot, stagingGo.transform);
                cloneGo.name = string.IsNullOrWhiteSpace(slot.DisplayName) ? $"GroupDancer_{slot.SlotIndex}" : slot.DisplayName;
                cloneGo.SetActive(false);
                GroupDancerActor actor = InitActorRoot(cloneGo, liveParent, slot, primaryCompositor, primaryRootTf, primaryAnimator, primaryVrm);
                return actor;
            }
            finally
            {
                if (stagingGo != null) { if (Application.isPlaying) Destroy(stagingGo); else DestroyImmediate(stagingGo); }
            }
        }

        public static GroupDancerActor CreateFromExternalRoot(
            GameObject externalRoot, Transform liveParent, GroupDancerSlot slot,
            MiyukiAvatarPoseCompositor primaryCompositor, Transform primaryRootTf,
            Animator primaryAnimator = null, Vrm10Instance primaryVrm = null)
        {
            if (externalRoot == null || slot == null) return null;
            if (externalRoot.activeSelf) externalRoot.SetActive(false);
            return InitActorRoot(externalRoot, liveParent, slot, primaryCompositor, primaryRootTf, primaryAnimator, primaryVrm);
        }

        private static GroupDancerActor InitActorRoot(
            GameObject rootGo, Transform liveParent, GroupDancerSlot slot,
            MiyukiAvatarPoseCompositor primaryCompositor, Transform primaryRootTf,
            Animator primaryAnimator, Vrm10Instance primaryVrm)
        {
            GroupDancerActor actor = rootGo.GetComponent<GroupDancerActor>() ?? rootGo.AddComponent<GroupDancerActor>();
            StripNonActorComponentsAndColliders(rootGo, actor._ownedGltfResources);
            PruneSpringBoneNulls(rootGo);
            actor.IsolateRendererMaterials();
            actor.Initialize(slot, primaryCompositor, primaryRootTf, primaryAnimator, primaryVrm);
            if (liveParent != null) rootGo.transform.SetParent(liveParent, false);
            rootGo.SetActive(true);
            return actor;
        }

        public void Initialize(
            GroupDancerSlot slot, MiyukiAvatarPoseCompositor primaryCompositor, Transform primaryRootTf,
            Animator primaryAnimator = null, Vrm10Instance primaryVrm = null)
        {
            _slot = slot ?? new GroupDancerSlot();
            _primaryCompositor = primaryCompositor;
            _primaryRootTf = primaryRootTf;
            _primaryAnimator = primaryAnimator;
            _primaryVrm = primaryVrm;

            float heightScale = Mathf.Clamp(_slot.HeightScale > 0.01f ? _slot.HeightScale : 1.0f, 0.65f, 1.45f);
            _slot.HeightScale = heightScale;
            transform.localScale = Vector3.one * heightScale;

            _animator = GetComponentInChildren<Animator>(true);
            if (_animator != null) _animator.applyRootMotion = false;
            _vrmInstance = GetComponentInChildren<Vrm10Instance>(true);
            if (_vrmInstance != null)
            {
                _vrmInstance.enabled = true;
                _vrmInstance.UpdateType = Vrm10Instance.UpdateTypes.LateUpdate;
            }
            _characterMeshes = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (_characterMeshes != null)
            {
                for (int i = 0; i < _characterMeshes.Length; i++)
                {
                    if (_characterMeshes[i] != null) _characterMeshes[i].updateWhenOffscreen = true;
                }
            }
            _characterMesh = MiyukiBridgeSharedHelpers.SelectPrimaryFaceMesh(_characterMeshes);

            _poseCompositor ??= new MiyukiAvatarPoseCompositor();
            _expressionController ??= new MiyukiFacialExpressionController();
            _expressionController.InitializeEmotionWeights("neutral");

            _poseCompositor.RebindHumanoidBoneReferences(transform, _animator, _vrmInstance, null);
            _poseCompositor.CaptureRestPoses(transform, _animator, _vrmInstance);
            _expressionController.EnsureVrmExpressionCache(_vrmInstance);

            _wardrobeController = GetComponent<MiyukiWardrobeController>() ?? gameObject.AddComponent<MiyukiWardrobeController>();
            _contactShadow = GetComponent<MiyukiContactShadow>() ?? gameObject.AddComponent<MiyukiContactShadow>();

            _context = new MiyukiAvatarContext
            {
                AvatarId = string.IsNullOrWhiteSpace(_slot.AvatarId) ? gameObject.name : _slot.AvatarId,
                IsPrimaryAvatar = false,
                AvatarRoot = gameObject,
                Animator = _animator,
                Vrm10Instance = _vrmInstance,
                PoseCompositor = _poseCompositor,
                ExpressionController = _expressionController,
                WardrobeController = _wardrobeController,
                ContactShadow = _contactShadow
            };

            _poseCompositor.BindContext(_context);
            _expressionController.BindContext(_context);
            _wardrobeController.BindContext(_context);
            _wardrobeController.ApplySettingsState(
                MiyukiWardrobeController.ToOutfitKey(_slot.OutfitId),
                _slot.GlassesEnabled,
                _slot.HeadphonesEnabled,
                smartAutoAttire: false);

            IsolateRendererMaterials();
            ApplyRenderStyle(_slot.RenderStyleMode);

            _slot.Context = _context;
            _slot.RootTransform = transform;
            _slot.Actor = this;
            _nextAutoBlinkTime = 1.6f + (_slot.SlotIndex * 0.7f);
            _retargetedClipCache.Clear();
            _initialized = true;
        }

        public void IsolateRendererMaterials()
        {
            if (_materialsIsolated) return;
            _materialsIsolated = true;

            var cloneMap = new Dictionary<Material, Material>(16);
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null || !(rend is MeshRenderer || rend is SkinnedMeshRenderer)) continue;
                Material[] srcMats = rend.sharedMaterials;
                if (srcMats == null || srcMats.Length == 0) continue;

                var dstMats = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    Material src = srcMats[i];
                    if (src == null) continue;
                    if (!cloneMap.TryGetValue(src, out Material cloned))
                    {
                        cloned = new Material(src) { name = src.name + $"_Slot{_slot?.SlotIndex ?? 1}", hideFlags = HideFlags.DontSave };
                        cloneMap[src] = cloned;
                        _ownedMaterials.Add(cloned);
                    }
                    dstMats[i] = cloned;
                }
                rend.sharedMaterials = dstMats;
            }
        }

        public ResolvedAvatarRenderProfile ApplyRenderStyle(AvatarRenderStyleMode mode)
        {
            IsolateRendererMaterials();
            if (_slot != null) _slot.RenderStyleMode = mode;

            AvatarStyleDetectionReport report = AvatarStyleDetector.DetectRenderProfile(gameObject, mode);
            if (_slot != null) _slot.ResolvedProfile = report.ResolvedProfile;

            if (report.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(gameObject, useSharedMaterials: true);
            }
            else
            {
                MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(gameObject, useSharedMaterials: true);
            }
            return report.ResolvedProfile;
        }

        public void ResetToRestPose()
        {
            if (_initialized) _poseCompositor?.RestoreRestPoses();
        }

        public void SetPoseFrozen(bool frozen)
        {
            if (frozen)
            {
                if (!_isPoseFrozen && _poseCompositor != null)
                    _poseCompositor.CaptureCurrentDancePoseSnapshot(_frozenBoneLocalRots, out _frozenHipsLocalPos, _animator, _vrmInstance);
                _isPoseFrozen = true;
                GroupDanceLaunchOptions.SetVrmSpringBoneWritebackStop(_vrmInstance, true);
                return;
            }
            _isPoseFrozen = false;
            _frozenBoneLocalRots.Clear();
            GroupDanceLaunchOptions.SetVrmSpringBoneWritebackStop(_vrmInstance, false);
        }

        public void RestoreFrozenPoseIfNeeded()
        {
            if (_isPoseFrozen) GroupDanceLaunchOptions.RestoreFrozenBoneSnapshot(_frozenBoneLocalRots, _poseCompositor?.HipsBone, _frozenHipsLocalPos);
        }

        public Vector3 GetHipsWorldPosition()
        {
            return _poseCompositor != null
                ? _poseCompositor.GetHipsWorldPosition(transform)
                : transform.position + Vector3.up * 0.94f;
        }

        public void EvaluatePoseAtTime(
            DanceRoutineKind routineKind,
            string routineId,
            float dancerTimeSec,
            float dt,
            VmdMotionData vmdData,
            VrmaMotionClip vrmaClip,
            ChoreographySequenceDto choreography,
            float tempoScale,
            bool mirrorPose,
            float beatPulse01,
            float vocalEnergy01,
            int beatCount,
            bool isOverlayOrAr = false)
        {
            if (!_initialized || _poseCompositor == null) return;
            if (_isPoseFrozen) { RestoreFrozenPoseIfNeeded(); return; }

            _poseCompositor.RestoreRestPoses();
            LookAtInput? clipLookAt = null;
            string choreoExpr = null;

            if (routineKind == DanceRoutineKind.ExternalVmd && vmdData != null)
            {
                VmdMotionParser.EvaluateAtTime(vmdData, dancerTimeSec, _poseCompositor.RestHipsHeightMeters, ref _vmdPoseScratch);
                _poseCompositor.ApplyDanceHipsOffset(transform, _vmdPoseScratch.HipsOffsetUnity, _animator, _vrmInstance);
                foreach (var kvp in _vmdPoseScratch.BoneLocalRotationsCharSpace)
                    _poseCompositor.ApplyDanceBoneNormalizedRotation(kvp.Key, kvp.Value, _animator, _vrmInstance);
            }
            else if (routineKind == DanceRoutineKind.ExternalVrma && vrmaClip != null)
            {
                vrmaClip.EvaluateAtTime(dancerTimeSec, _poseCompositor.RestHipsHeightMeters, out Vector3 hipsOffset, _vrmaRotScratch, _exprScratch, out clipLookAt);
                _poseCompositor.ResetHumanoidNonFingerBonesToVrmaTPose(transform, _animator, _vrmInstance);
                _poseCompositor.ApplyVrmaHipsOffset(transform, hipsOffset, _animator, _vrmInstance);
                foreach (var kvp in _vrmaRotScratch)
                    _poseCompositor.ApplyVrmaBoneNormalizedRotation(transform, kvp.Key, kvp.Value, _animator, _vrmInstance);
            }
            else if (routineKind == DanceRoutineKind.CustomChoreography &&
                     choreography?.slots != null && choreography.slots.Count > 0)
            {
                ChoreographyMoveDefinition moveDef = GroupDanceLaunchOptions.EvaluateChoreographyAtTime(
                    choreography, dancerTimeSec, tempoScale, out float clipTime, out choreoExpr);
                EvaluateRetargetedBuiltInClip(moveDef.ClipName, clipTime);
            }
            else
            {
                EvaluateRetargetedBuiltInClip(routineId, dancerTimeSec);
            }

            if (mirrorPose)
            {
                _poseCompositor.MirrorCurrentPoseAcrossSagittalPlane(
                    transform, _animator, _vrmInstance, useVrmaTPoseBasis: routineKind == DanceRoutineKind.ExternalVrma);
            }

            _poseCompositor.EnsureDanceFeetAboveFloor(transform, 0.002f);
            _contactShadow?.UpdateContactShadows(
                transform, _poseCompositor.LeftFootBone, _poseCompositor.RightFootBone,
                _poseCompositor.LeftToesBone, _poseCompositor.RightToesBone,
                isOverlayOrAr, isSeated: false, _poseCompositor.RestFootMinLocalY * _poseCompositor.CurrentFootScaleRatio(transform));

            StepFacialAndMusicLipSync(routineKind, vmdData, vrmaClip, choreoExpr, clipLookAt, dancerTimeSec, dt, beatPulse01, beatCount, vocalEnergy01);
        }

        public void SettleSpringBonesForPreview(int steps = 48, float dt = 1f / 60f)
        {
            _poseCompositor?.SettleSpringBonesForEditModePreview(transform, _vrmInstance, isSeatedMode: false, steps, dt);
        }

        public void SetChatState(string emotion, string viseme, float speakingWeight01, Vector2 lookAtTarget)
        {
            _chatEmotion = MiyukiFacialExpressionController.NormalizeEmotionName(emotion);
            _chatViseme = MiyukiFacialExpressionController.NormalizeVisemeName(viseme) ?? string.Empty;
            _chatSpeakingWeight01 = float.IsNaN(speakingWeight01) || float.IsInfinity(speakingWeight01) ? 0f : Mathf.Clamp01(speakingWeight01);
            _chatLookAtTarget = new Vector2(
                float.IsNaN(lookAtTarget.x) || float.IsInfinity(lookAtTarget.x) ? 0f : Mathf.Clamp(lookAtTarget.x, -1f, 1f),
                float.IsNaN(lookAtTarget.y) || float.IsInfinity(lookAtTarget.y) ? 0f : Mathf.Clamp(lookAtTarget.y, -1f, 1f));
            if (_slot != null)
            {
                _slot.ChatEmotion = _chatEmotion;
                _slot.ChatViseme = _chatViseme;
                _slot.SpeakingWeight01 = _chatSpeakingWeight01;
                _slot.LookAtTarget = _chatLookAtTarget;
            }
        }

        public void EvaluateHangoutPose(float elapsedSec, float dt, bool isOverlayOrAr = false)
        {
            if (!_initialized || _poseCompositor == null) return;
            if (_isPoseFrozen) { RestoreFrozenPoseIfNeeded(); return; }
            _poseCompositor.RestoreRestPoses();
            EvaluateRetargetedBuiltInClip("Idle", elapsedSec + ((_slot?.SlotIndex ?? 1) * 0.75f));

            float alpha = dt > 0f && Application.isPlaying ? (1f - Mathf.Exp(-dt / 0.14f)) : 1f;
            _chatLookAtCurrent = Vector2.Lerp(_chatLookAtCurrent, _chatLookAtTarget, alpha);
            GroupDanceLaunchOptions.ApplyHangoutLookAtToPose(_poseCompositor, _chatLookAtCurrent);
            _poseCompositor.EnsureDanceFeetAboveFloor(transform, 0.002f);
            _contactShadow?.UpdateContactShadows(transform, _poseCompositor.LeftFootBone, _poseCompositor.RightFootBone,
                _poseCompositor.LeftToesBone, _poseCompositor.RightToesBone, isOverlayOrAr, isSeated: false, _poseCompositor.RestFootMinLocalY * _poseCompositor.CurrentFootScaleRatio(transform));

            float blinkW = StepAutoBlink(elapsedSec, dt);
            GroupDanceLaunchOptions.PopulateHangoutFacialWeights(_chatEmotion, _chatViseme, _chatSpeakingWeight01, elapsedSec, blinkW, _exprScratch);
            _expressionController.ApplyDanceFacialWeights(_exprScratch, _vrmInstance, _characterMesh, _characterMeshes);
            GroupDanceLaunchOptions.ApplyHangoutEyeGaze(_vrmInstance, _poseCompositor, _chatLookAtCurrent);
        }

        private float StepAutoBlink(float timeSec, float dt)
        {
            if (dt <= 0f) return 0f;
            if (_autoBlinkElapsed >= 0f)
            {
                _autoBlinkElapsed += dt;
                if (_autoBlinkElapsed >= 0.14f) { _autoBlinkElapsed = -1f; _nextAutoBlinkTime = timeSec + 3.1f + ((_slot?.SlotIndex ?? 0) * 0.35f); return 0f; }
                return Mathf.Sin((_autoBlinkElapsed / 0.14f) * Mathf.PI);
            }
            if (timeSec >= _nextAutoBlinkTime) _autoBlinkElapsed = 0f;
            return 0f;
        }

        private void StepFacialAndMusicLipSync(
            DanceRoutineKind kind, VmdMotionData vmdData, VrmaMotionClip vrmaClip, string choreoExpr,
            LookAtInput? clipLookAt, float dancerTimeSec, float dt, float beatPulse, int beatCount, float vocalEnergy)
        {
            GroupDanceLaunchOptions.PopulateBaseDanceFacialWeights(
                kind, vmdData, in _vmdPoseScratch, vrmaClip, choreoExpr, beatPulse, 0.40f, 0.34f,
                _exprScratch, out bool clipHasBlink, out bool clipHasViseme);

            if (!clipHasBlink && dt > 0f)
            {
                int staggeredBeat = beatCount + (_slot != null ? _slot.SlotIndex : 0);
                if (staggeredBeat > 0 && staggeredBeat != _lastWinkBeat && (staggeredBeat % 4) == 0)
                {
                    _lastWinkBeat = staggeredBeat;
                    _winkEnvelope = 1.0f;
                }
                else
                {
                    _winkEnvelope = Mathf.MoveTowards(_winkEnvelope, 0f, dt * 4.2f);
                }

                float blinkWeight = 0f;
                if (_winkEnvelope <= 0.05f)
                {
                    if (_autoBlinkElapsed >= 0f)
                    {
                        _autoBlinkElapsed += dt;
                        const float dur = 0.14f;
                        if (_autoBlinkElapsed >= dur)
                        {
                            _autoBlinkElapsed = -1f;
                            _nextAutoBlinkTime = dancerTimeSec + 3.1f + ((_slot?.SlotIndex ?? 0) * 0.35f);
                        }
                        else blinkWeight = Mathf.Sin((_autoBlinkElapsed / dur) * Mathf.PI);
                    }
                    else if (dancerTimeSec >= _nextAutoBlinkTime) _autoBlinkElapsed = 0f;
                }

                if (_winkEnvelope > 0.01f) _exprScratch["blinkLeft"] = Mathf.Clamp01(_winkEnvelope * 0.92f);
                else if (blinkWeight > 0.01f) _exprScratch["blink"] = blinkWeight;
            }

            if (!clipHasViseme)
            {
                float alpha = dt > 0f ? (1f - Mathf.Exp(-dt * 18f)) : 1f;
                _currentVocalMouth = Mathf.Lerp(_currentVocalMouth, vocalEnergy, alpha);
                float aa = Mathf.Clamp01(_currentVocalMouth * 0.85f);
                float oh = Mathf.Clamp01(_currentVocalMouth * 0.32f * (0.5f + 0.5f * Mathf.Sin(dancerTimeSec * 7.5f)));
                if (aa > 0.01f) _exprScratch["aa"] = aa;
                if (oh > 0.01f) _exprScratch["oh"] = oh;
            }

            _expressionController.ApplyDanceFacialWeights(_exprScratch, _vrmInstance, _characterMesh, _characterMeshes);
            _expressionController.ApplyDanceVrmaLookAt(clipLookAt, _vrmInstance, _poseCompositor);
        }

        private void EvaluateRetargetedBuiltInClip(string clipName, float timeSec)
        {
            if (_primaryCompositor == null) return;
            string key = string.IsNullOrWhiteSpace(clipName) ? MiyukiDanceController.CrystalIdolStepId : clipName.Trim();
            if (!_retargetedClipCache.TryGetValue(key, out RetargetedClip retargeted))
            {
                retargeted = BuildRetargetedClip(key);
                _retargetedClipCache[key] = retargeted;
            }
            if (retargeted == null || retargeted.Tracks.Count == 0) return;

            float t = retargeted.Loop && retargeted.Duration > 1e-4f
                ? Mathf.Repeat(timeSec, retargeted.Duration)
                : Mathf.Clamp(timeSec, 0f, Mathf.Max(0f, retargeted.Duration));

            float hipsScale = _poseCompositor.RestHipsHeightMeters / Mathf.Max(0.45f, _primaryCompositor.RestHipsHeightMeters);

            for (int i = 0; i < retargeted.Tracks.Count; i++)
            {
                RetargetedTrack rt = retargeted.Tracks[i];
                if (rt.DstBone == null || rt.SrcTrack == null) continue;

                Quaternion srcLocalRot = MiyukiAvatarPoseCompositor.SampleTrackRotation(rt.SrcTrack, t);
                if (rt.HasRestMapping)
                {
                    Quaternion qCharDelta = rt.SrcRest.initWorldRotation *
                        (Quaternion.Inverse(rt.SrcRest.localRotation) * srcLocalRot) *
                        Quaternion.Inverse(rt.SrcRest.initWorldRotation);
                    rt.DstBone.localRotation = Quaternion.Normalize(
                        rt.DstRest.localRotation *
                        (Quaternion.Inverse(rt.DstRest.initWorldRotation) * qCharDelta * rt.DstRest.initWorldRotation));
                }
                else
                {
                    rt.DstBone.localRotation = srcLocalRot;
                }

                if (rt.SrcTrack.localPositions != null && rt.SrcTrack.localPositions.Length > 0)
                {
                    Vector3 srcLocalPos = MiyukiAvatarPoseCompositor.SampleTrackPosition(rt.SrcTrack, t);
                    if (rt.HasRestMapping)
                    {
                        Vector3 srcDelta = srcLocalPos - rt.SrcRest.localPosition;
                        Vector3 charDelta = (rt.SrcParent != null && _primaryRootTf != null && rt.SrcParent != _primaryRootTf)
                            ? _primaryRootTf.InverseTransformVector(rt.SrcParent.TransformVector(srcDelta))
                            : srcDelta;
                        Vector3 dstCharDelta = charDelta * hipsScale;
                        Vector3 dstParentDelta = (rt.DstBone.parent != null && rt.DstBone.parent != transform)
                            ? rt.DstBone.parent.InverseTransformVector(transform.TransformVector(dstCharDelta))
                            : dstCharDelta;
                        rt.DstBone.localPosition = rt.DstRest.localPosition + dstParentDelta;
                    }
                    else
                    {
                        rt.DstBone.localPosition = srcLocalPos;
                    }
                }
            }
        }

        private RetargetedClip BuildRetargetedClip(string clipName)
        {
            if (!_primaryCompositor.TryGetGestureClip(clipName, out MiyukiRuntimeGestureClip srcClip) &&
                !_primaryCompositor.TryGetGestureClip("Idle", out srcClip))
            {
                return null;
            }

            var retargeted = new RetargetedClip { Duration = srcClip.duration, Loop = srcClip.loop };
            for (int i = 0; i < srcClip.tracks.Count; i++)
            {
                MiyukiRuntimeBoneTrack srcTr = srcClip.tracks[i];
                if (srcTr == null || string.IsNullOrEmpty(srcTr.humanoidBone)) continue;
                Transform dstBone = _poseCompositor.ResolveBoneByHumanoidName(transform, _animator, _vrmInstance, srcTr.humanoidBone);
                if (dstBone == null) continue;

                Transform srcBone = srcTr.boneTransform ??
                    _primaryCompositor.ResolveBoneByHumanoidName(_primaryRootTf, _primaryAnimator, _primaryVrm, srcTr.humanoidBone);
                MiyukiBoneRestPose srcRest = default;
                MiyukiBoneRestPose dstRest = default;
                bool hasRest = srcBone != null &&
                               _primaryCompositor.TryGetRestPose(srcBone, out srcRest) &&
                               _poseCompositor.TryGetRestPose(dstBone, out dstRest);

                retargeted.Tracks.Add(new RetargetedTrack
                {
                    SrcTrack = srcTr,
                    SrcParent = srcBone != null ? srcBone.parent : null,
                    DstBone = dstBone,
                    HasRestMapping = hasRest,
                    SrcRest = srcRest,
                    DstRest = dstRest
                });
            }
            return retargeted;
        }

        private static void StripNonActorComponentsAndColliders(GameObject rootGo, List<UnityEngine.Object> ownedGltfResources)
        {
            if (rootGo == null) return;

            var childObjectsToDestroy = new List<GameObject>();
            Transform[] allTransforms = rootGo.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform tf = allTransforms[i];
                if (tf == null || tf == rootGo.transform) continue;
                string n = tf.name ?? string.Empty;
                if (string.Equals(n, MiyukiAvatarPoseCompositor.TouchSpringColliderObjectName, StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("MiyukiDesk", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("MiyukiChair", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "_look_at_origin_", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "MiyukiContactShadowContainer", StringComparison.OrdinalIgnoreCase))
                {
                    childObjectsToDestroy.Add(tf.gameObject);
                }
            }
            for (int i = 0; i < childObjectsToDestroy.Count; i++)
            {
                if (childObjectsToDestroy[i] != null) DestroyImmediate(childObjectsToDestroy[i]);
            }

            Component[] allComps = rootGo.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < allComps.Length; i++)
            {
                Component c = allComps[i];
                if (c == null || c is Transform) continue;
                if (c is RuntimeGltfInstance gltf && ownedGltfResources != null)
                {
                    gltf.TransferOwnership((_, obj) => { if (obj != null) ownedGltfResources.Add(obj); });
                }
                if (c is IMiyukiBridgeCommandTarget || c is IMiyukiActivityBridgeHost || c is IMiyukiWardrobeBridgeHost ||
                    c is IMiyukiAvatarPoseHost || c is IMiyukiUrpRig || c is MiyukiCameraDirector ||
                    c is MiyukiBackdropController || c is MiyukiEnvironmentDirector || c is MiyukiActivityController ||
                    c is MiyukiDanceController || c is MiyukiIblProbeController || c is MiyukiIkController ||
                    c is MiyukiWardrobeController || c is MiyukiContactShadow || c is MiyukiAvatarStyleSnapshot ||
                    c is GroupDanceDirector || c is RuntimeGltfInstance || c is AudioListener ||
                    c is AudioSource || c is Camera || c is Light || c is Volume || c is Collider || c is Rigidbody)
                {
                    DestroyImmediate(c);
                }
            }
        }

        private static void PruneSpringBoneNulls(GameObject rootGo)
        {
            if (rootGo == null) return;
            Vrm10Instance vrm = rootGo.GetComponentInChildren<Vrm10Instance>(true);
            if (vrm == null) return;

            if (vrm.LookAtTarget != null && !vrm.LookAtTarget.IsChildOf(rootGo.transform)) vrm.LookAtTarget = null;
            if (vrm.LookAtTarget == null && vrm.LookAtTargetType == VRM10ObjectLookAt.LookAtTargetTypes.SpecifiedTransform)
                vrm.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;

            if (vrm.SpringBone == null) return;
            PruneColliderGroupList(vrm.SpringBone.ColliderGroups, rootGo.transform);
            if (vrm.SpringBone.Springs != null)
                for (int s = 0; s < vrm.SpringBone.Springs.Count; s++) PruneColliderGroupList(vrm.SpringBone.Springs[s]?.ColliderGroups, rootGo.transform);
        }

        private static void PruneColliderGroupList(List<VRM10SpringBoneColliderGroup> groups, Transform rootTf)
        {
            if (groups == null) return;
            for (int g = 0; g < groups.Count; g++)
                if (groups[g] != null && groups[g].Colliders != null) groups[g].Colliders.RemoveAll(col => col == null);
            groups.RemoveAll(grp => grp == null || !grp.transform.IsChildOf(rootTf));
        }

        public void DisposeOwnedResources()
        {
            for (int i = 0; i < _ownedMaterials.Count; i++)
                if (_ownedMaterials[i] != null) { if (Application.isPlaying) Destroy(_ownedMaterials[i]); else DestroyImmediate(_ownedMaterials[i]); }
            _ownedMaterials.Clear();
            for (int i = 0; i < _ownedGltfResources.Count; i++)
                if (_ownedGltfResources[i] != null) { if (Application.isPlaying) Destroy(_ownedGltfResources[i]); else DestroyImmediate(_ownedGltfResources[i]); }
            _ownedGltfResources.Clear();
        }

        private void OnDestroy() => DisposeOwnedResources();
    }
}
