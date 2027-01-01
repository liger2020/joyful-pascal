using System;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion
{
    /// <summary>
    /// Concrete Studio Avatar Controller for Shiba Miyuki in Unity 6 URP.
    /// Preserves the Studio scene script GUID and Studio-specific startup polish,
    /// seated Cozy Study Desk initialization, and calibrated SpringBone touch collider sizing.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public class MiyukiUnityBridge : MiyukiUnityBridgeBase
    {
        public override bool IsDesktopOverlayMode => false;

        protected override void OnStartBeforeBackdropSync()
        {
            ApplyAnimeMToonPolish(gameObject);
            if (studioVolume != null && studioVolume.profile != null &&
                studioVolume.profile.TryGet<DepthOfField>(out var dof))
            {
                dof.active = false;
            }
            if (mainCamera != null)
            {
                mainCamera.fieldOfView = 28f;
                var urpCam = mainCamera.GetComponent<UniversalAdditionalCameraData>();
                if (urpCam != null)
                {
                    urpCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    urpCam.antialiasingQuality = AntialiasingQuality.High;
                }
            }
        }

        protected override void OnStartAfterEnvironmentPreset()
        {
            SyncSeatedStateToActivePreset();
            if (environmentDirector != null && !isArPassthrough &&
                string.Equals(CurrentBackdropPreset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase))
            {
                environmentDirector.SetWorkPeriod(currentWorkPeriod, immediate: true);
                environmentDirector.SetWeatherPreset(currentWeatherPreset, immediate: true);
            }
            ApplyCameraPreset(currentCameraPreset, immediate: !Application.isPlaying);
            string startClip = isSeatedMode && PoseCompositor.HasGestureClip("Seated_Idle_Breathe")
                ? "Seated_Idle_Breathe"
                : currentGesture;
            ActivateGestureClip(startClip, crossFade: false);
            if (activityController != null && isSeatedMode)
            {
                activityController.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            }
        }

        protected override void EnsureTouchSpringColliderForProject()
        {
            PoseCompositor.EnsureTouchSpringCollider(vrmInstance, 0.068f, 0.048f, 0.078f);
        }

        protected override void OnOverlayModeBeforeBackdropToggle(bool overlay)
        {
            if (cameraDirector != null)
            {
                cameraDirector.SetOverlayFraming(overlay);
            }
        }
    }
}
