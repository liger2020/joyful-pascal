using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Desktop.Avatar
{
    /// <summary>
    /// Concrete Desktop Avatar Controller for Shiba Miyuki in Unity 6 URP.
    /// Preserves the Desktop scene script GUID and adds Desktop-specific runtime VRM hot-swap
    /// (<see cref="RebindAvatarRoot"/>), overlay framing/lighting transitions, and window-drag inertia.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public class MiyukiUnityBridge : MiyukiUnityBridgeBase
    {
        [Header("Desktop Avatar Root")]
        [SerializeField] private GameObject avatarRoot;

        private List<GestureClipData> _templateGestureClips;
        private Vector2 _windowDragVelocityPxPerSec;
        private bool _studioPoseActivated;

        public override GameObject AvatarRoot => avatarRoot != null ? avatarRoot : gameObject;

        public IReadOnlyList<GestureClipData> GestureClipTemplates =>
            (_templateGestureClips != null ? _templateGestureClips : gestureClips);

        protected override Vector2 CurrentWindowDragVelocityPxPerSec => _windowDragVelocityPxPerSec;

        protected override void OnBeforeResolveInAwake()
        {
            CacheTemplateClipsIfNeeded();
        }

        protected override void OnStartAfterEnvironmentPreset()
        {
            ApplyCameraPreset(currentCameraPreset, immediate: true);
            ActivateGestureClip(currentGesture, crossFade: false);
            if (_isOverlayMode)
            {
                SetDesktopOverlayMode(true);
            }
        }

        protected override void OnEndOfLateUpdate(float dt)
        {
            // Decay transient drag velocity so release settles smoothly
            _windowDragVelocityPxPerSec = Vector2.Lerp(_windowDragVelocityPxPerSec, Vector2.zero, 1f - Mathf.Exp(-10f * dt));
        }

        protected override void OnBindContextAvatarRoot(GameObject contextAvatarRoot)
        {
            if (contextAvatarRoot != null) avatarRoot = contextAvatarRoot;
        }

        protected override void OnSetBackdropPresetEntered()
        {
            _studioPoseActivated = true;
        }

        protected override bool ShouldSitForActivePreset()
        {
            return _studioPoseActivated && !_isOverlayMode && !isArPassthrough &&
                string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase);
        }

        protected override void OnBeforeSetDesktopOverlayMode(bool overlay)
        {
            if (!overlay) _studioPoseActivated = true;
        }

        protected override void OnOverlayModeAfterSeatedSync(bool overlay)
        {
            if (cameraDirector != null)
            {
                cameraDirector.SetOverlayFraming(overlay);
                bool isDancing = danceController != null && danceController.IsDanceActive;
                if (!isDancing)
                {
                    if (!overlay && isSeatedMode && cameraDirector.CurrentView == CameraViewAngle.Standing)
                    {
                        cameraDirector.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
                    }
                    else if (overlay && cameraDirector.CurrentView != CameraViewAngle.Standing)
                    {
                        cameraDirector.SetView(CameraViewAngle.Standing, "upper", immediate: true);
                    }
                }
            }
        }

        protected override void OnOverlayModeAfterCharKeyDirReset(bool overlay)
        {
            if (Application.isPlaying && LightRig.HasLightsInitialized)
            {
                ApplyEnvironmentPreset(currentEnvironmentPreset, immediate: true);
                if (environmentDirector != null && !overlay && !isArPassthrough &&
                    string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
                {
                    environmentDirector.ApplyImmediate();
                }
            }
        }

        /// <summary>
        /// Rebinds the bridge onto a newly loaded or fallback avatar hierarchy (for runtime VRM hot-swap).
        /// </summary>
        public void RebindAvatarRoot(GameObject newAvatarRoot, Vrm10Instance newVrm, List<GestureClipData> rebuiltClips)
        {
            CacheTemplateClipsIfNeeded();
            ExpressionController.InvalidateCaches();

            avatarRoot = newAvatarRoot != null ? newAvatarRoot : gameObject;
            vrmInstance = newVrm != null ? newVrm : avatarRoot.GetComponentInChildren<Vrm10Instance>(true);
            characterAnimator = avatarRoot.GetComponentInChildren<Animator>(true);
            characterMeshes = avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            characterMesh = MiyukiBridgeSharedHelpers.SelectPrimaryFaceMesh(characterMeshes);

            gestureClips = rebuiltClips ?? new List<GestureClipData>();

            _hipsBone = null;
            PoseCompositor.HipsBone = null;
            PoseCompositor.InvalidateTPoseCache();

            RebindHumanoidBoneReferences();
            SyncAvatarContextAndBindings(avatarRoot);
            ApplyAnimeMToonPolish(avatarRoot);
            ExpressionController.EnsureVrmExpressionCache(vrmInstance);
            wardrobeController?.RebindAvatarRoot(avatarRoot);
            PoseCompositor.EnsureTouchSpringCollider(vrmInstance);
            CaptureRestPoses();
            BuildGestureLookup();

            PoseCompositor.ResetDynamics();
            ikController?.RebindCharacter(avatarRoot.transform, characterAnimator, PoseCompositor.HeadBone);
            PoseCompositor.ResetActiveClipState();

            ActivateGestureClip(currentGesture, crossFade: false);
            SetExpression(currentEmotion);
            SetBodyProportions(ExpressionController.CurrentBust, ExpressionController.CurrentWaist, ExpressionController.CurrentHip, ExpressionController.CurrentThigh);
            SetBlinkWeight(ExpressionController.CurrentBlinkWeight);
        }

        public void SetWindowDragVelocity(Vector2 screenPxPerSec)
        {
            if (float.IsNaN(screenPxPerSec.x) || float.IsInfinity(screenPxPerSec.x) ||
                float.IsNaN(screenPxPerSec.y) || float.IsInfinity(screenPxPerSec.y))
            {
                return;
            }
            _windowDragVelocityPxPerSec = Vector2.ClampMagnitude(screenPxPerSec, 3500f);
        }

        private void CacheTemplateClipsIfNeeded()
        {
            if (_templateGestureClips != null || gestureClips == null || gestureClips.Count == 0) return;

            _templateGestureClips = new List<GestureClipData>(gestureClips.Count);
            for (int i = 0; i < gestureClips.Count; i++)
            {
                GestureClipData src = gestureClips[i];
                if (src == null) continue;

                var clone = new GestureClipData
                {
                    name = src.name,
                    duration = src.duration,
                    loop = src.loop,
                    includesLowerBodyPose = src.includesLowerBodyPose,
                    tracks = new List<BonePoseTrack>(src.tracks != null ? src.tracks.Count : 0)
                };

                if (src.tracks != null)
                {
                    for (int t = 0; t < src.tracks.Count; t++)
                    {
                        BonePoseTrack tr = src.tracks[t];
                        if (tr == null) continue;

                        clone.tracks.Add(new BonePoseTrack
                        {
                            humanoidBone = tr.humanoidBone,
                            boneTransform = tr.boneTransform,
                            times = tr.times != null ? (float[])tr.times.Clone() : Array.Empty<float>(),
                            rotations = tr.rotations != null ? (Quaternion[])tr.rotations.Clone() : Array.Empty<Quaternion>(),
                            characterRotations = tr.characterRotations != null ? (Quaternion[])tr.characterRotations.Clone() : Array.Empty<Quaternion>(),
                            localPositions = tr.localPositions != null ? (Vector3[])tr.localPositions.Clone() : null
                        });
                    }
                }

                _templateGestureClips.Add(clone);
            }
        }
    }
}
