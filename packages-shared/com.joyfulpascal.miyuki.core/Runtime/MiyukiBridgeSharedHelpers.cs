using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    public interface IMiyukiBridgeCommandTarget
    {
        void SetExpression(string emotion);
        void SetGesture(string gesture, float durationSec = 0f);
        void SetViseme(string vowel, float weight = 0.85f);
        void SetSpeaking(bool speaking);
        void SetBodyProportions(float bust, float waist, float hip, float thigh);
        void SetCameraPreset(string preset);
        void SetEnvironmentPreset(string preset);
        void SetBackdropPreset(string preset);
        void SetWorkPeriod(string period, bool immediate = false);
        void SetWeatherPreset(string preset, bool immediate = false);
        void SetActivity(string activity, bool syncCamera = false);
        void SetAvatarRenderStyle(string mode);
        void SetLookAtTarget(float normX, float normY, bool active);
        void SetArPassthrough(bool enabled);
        void SetLiveliness(string preset);
        void SetListening(bool listening, float intensity01 = 0.5f);
        void SetThinking(bool thinking);
    }

    /// <summary>
    /// Shared validation sets, mesh/bone binding, 2x SSAA overlay pipeline, JSON command dispatch,
    /// dual-style render profile switching, and calibration helpers for MiyukiUnityBridge.
    /// </summary>
    public static class MiyukiBridgeSharedHelpers
    {
        public static readonly HashSet<string> ValidEmotions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "neutral", "happy", "angry", "sad", "relaxed", "surprised"
        };

        public static readonly HashSet<string> ValidGestures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "Wave", "Peace", "Nod", "Think", "Bow", "HeartBow", "Headpat_React",
            "Seated_Idle_Breathe", "Seated_Typing_CAD", "Seated_Sip_Tea",
            "Seated_Overhead_Stretch_Yawn", "StandUp_Wave_And_Sit",
            "Seated_Chat_Listen", "Desk_HeadRest_ASMR_Loop",
            "Dance_Cozy_Pop_Groove", "Dance_Crystal_Idol_Step", "Dance_Mellow_Sway"
        };

        public static readonly HashSet<string> ValidVisemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "aa", "ih", "ou", "ee", "oh"
        };

        public static readonly HashSet<string> ValidCameraPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "face", "upper", "full",
            "Front Seated", "FrontSeated", "3/4 Side Work", "ThreeQuarterWork",
            "Desk Head-Rest ASMR Close-Up", "DeskHeadRestAsmr", "Standing"
        };

        public static readonly HashSet<string> ValidEnvironmentPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Studio Dark", "Daylight Sun", "Sunset Warmth", "Midnight Neon", "AR Desk Mode"
        };

        public static readonly HashSet<string> ValidBackdropPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Cozy Study Desk", "Anime Room", "Studio Stage"
        };

        public static readonly HashSet<string> ValidMicroExpressions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cheekBlush", "softCatSmile", "sleepyHalfLid", "curiousPout", "yawnOpen"
        };

        public static readonly HashSet<string> ValidLivelinessPresets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "calm", "natural", "expressive"
        };

        public static SkinnedMeshRenderer SelectPrimaryFaceMesh(SkinnedMeshRenderer[] meshes)
        {
            if (meshes == null || meshes.Length == 0) return null;
            for (int i = 0; i < meshes.Length; i++)
            {
                if (meshes[i] != null && meshes[i].name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return meshes[i];
                }
            }
            return meshes[0];
        }

        public static void RebindHumanoidBoneReferences(
            Transform rootTf,
            Animator characterAnimator,
            Vrm10Instance vrmInstance,
            MiyukiIkController ikController,
            MiyukiAvatarPoseCompositor poseCompositor,
            ref Transform hipsBone)
        {
            if (rootTf == null || poseCompositor == null) return;
            if (hipsBone != null)
            {
                poseCompositor.HipsBone = hipsBone;
            }
            poseCompositor.RebindHumanoidBoneReferences(rootTf, characterAnimator, vrmInstance, ikController);
            hipsBone = poseCompositor.HipsBone;
        }

        public static bool IsEnvironmentDirectorBackdrop(string preset)
        {
            return string.Equals(preset, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(preset, "Modern Loft", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(preset, "Cafe Window", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(preset, "Night Balcony", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(preset, "Gaussian Splat Room", StringComparison.OrdinalIgnoreCase);
        }

        public static void EnsureOverlaySsaaResources(
            Camera mainCamera,
            bool hasSavedMainCamCullingMask,
            int savedMainCamCullingMask,
            ref RenderTexture overlaySsaaHdrRt,
            ref Camera overlaySsaaCamera)
        {
            if (mainCamera == null || !Application.isPlaying) return;

            if (overlaySsaaHdrRt == null || overlaySsaaHdrRt.width != 920 || overlaySsaaHdrRt.height != 1280)
            {
                if (overlaySsaaHdrRt != null)
                {
                    overlaySsaaHdrRt.Release();
                    UnityEngine.Object.Destroy(overlaySsaaHdrRt);
                }
                var desc = new RenderTextureDescriptor(920, 1280)
                {
                    graphicsFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat,
                    depthBufferBits = 24,
                    msaaSamples = 4,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                overlaySsaaHdrRt = new RenderTexture(desc)
                {
                    name = "MiyukiOverlaySsaa920x1280_HDR",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                overlaySsaaHdrRt.Create();
            }

            if (overlaySsaaCamera == null)
            {
                Transform existing = mainCamera.transform.Find("MiyukiOverlaySsaaCamera");
                GameObject camGo = existing != null ? existing.gameObject : new GameObject("MiyukiOverlaySsaaCamera");
                if (existing == null)
                {
                    camGo.transform.SetParent(mainCamera.transform, false);
                }
                camGo.transform.localPosition = Vector3.zero;
                camGo.transform.localRotation = Quaternion.identity;

                overlaySsaaCamera = camGo.GetComponent<Camera>();
                if (overlaySsaaCamera == null)
                {
                    overlaySsaaCamera = camGo.AddComponent<Camera>();
                }
                overlaySsaaCamera.enabled = false;
            }

            overlaySsaaCamera.clearFlags = CameraClearFlags.SolidColor;
            overlaySsaaCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            overlaySsaaCamera.allowHDR = true;
            overlaySsaaCamera.allowMSAA = true;
            overlaySsaaCamera.fieldOfView = mainCamera.fieldOfView;
            overlaySsaaCamera.nearClipPlane = mainCamera.nearClipPlane;
            overlaySsaaCamera.farClipPlane = mainCamera.farClipPlane;
            int baseMask = hasSavedMainCamCullingMask ? savedMainCamCullingMask : mainCamera.cullingMask;
            overlaySsaaCamera.cullingMask = baseMask & ~(1 << 5);

            var urpSsaa = overlaySsaaCamera.GetComponent<UniversalAdditionalCameraData>();
            if (urpSsaa == null)
            {
                urpSsaa = overlaySsaaCamera.gameObject.AddComponent<UniversalAdditionalCameraData>();
            }
            urpSsaa.renderType = CameraRenderType.Base;
            urpSsaa.renderPostProcessing = false;
            urpSsaa.antialiasing = AntialiasingMode.None;
            urpSsaa.requiresColorOption = CameraOverrideOption.Off;
            urpSsaa.requiresDepthOption = CameraOverrideOption.UsePipelineSettings;
        }

        public static void RenderOverlaySsaa(
            Camera mainCamera,
            Camera renderingCam,
            bool isOverlayMode,
            bool hasSavedMainCamCullingMask,
            int savedMainCamCullingMask,
            ref bool isRenderingOverlaySsaa,
            ref RenderTexture overlaySsaaHdrRt,
            ref Camera overlaySsaaCamera,
            bool allowGlobalShaderWrites = true)
        {
            if (!isOverlayMode || !Application.isPlaying || isRenderingOverlaySsaa) return;
            if (mainCamera == null || renderingCam != mainCamera) return;

            EnsureOverlaySsaaResources(mainCamera, hasSavedMainCamCullingMask, savedMainCamCullingMask, ref overlaySsaaHdrRt, ref overlaySsaaCamera);
            if (overlaySsaaCamera == null || overlaySsaaHdrRt == null) return;

            isRenderingOverlaySsaa = true;
            try
            {
                overlaySsaaCamera.fieldOfView = mainCamera.fieldOfView;
                overlaySsaaCamera.nearClipPlane = mainCamera.nearClipPlane;
                overlaySsaaCamera.farClipPlane = mainCamera.farClipPlane;
                int baseMask = hasSavedMainCamCullingMask ? savedMainCamCullingMask : ~0;
                overlaySsaaCamera.cullingMask = baseMask & ~(1 << 5);
                overlaySsaaCamera.targetTexture = overlaySsaaHdrRt;
                overlaySsaaCamera.Render();
                overlaySsaaCamera.targetTexture = null;

                if (allowGlobalShaderWrites)
                {
                    Shader.SetGlobalTexture(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaTex, overlaySsaaHdrRt);
                    Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaTexelSize, new Vector4(1f / 920f, 1f / 1280f, 920f, 1280f));
                    Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 1f);
                }
            }
            finally
            {
                isRenderingOverlaySsaa = false;
            }
        }

        public static void ReleaseOverlaySsaaResources(
            ref Camera overlaySsaaCamera,
            ref RenderTexture overlaySsaaHdrRt,
            bool allowGlobalShaderWrites = true)
        {
            if (allowGlobalShaderWrites)
            {
                Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaActive, 0f);
                Shader.SetGlobalTexture(MiyukiCharacterShaderGlobals.ShaderIdOverlaySsaaTex, Texture2D.blackTexture);
            }
            if (overlaySsaaCamera != null)
            {
                overlaySsaaCamera.targetTexture = null;
                UnityEngine.Object.Destroy(overlaySsaaCamera.gameObject);
                overlaySsaaCamera = null;
            }
            if (overlaySsaaHdrRt != null)
            {
                overlaySsaaHdrRt.Release();
                UnityEngine.Object.Destroy(overlaySsaaHdrRt);
                overlaySsaaHdrRt = null;
            }
        }

        public static void ApplyAvatarRenderStyleCore(
            GameObject avatarRoot,
            string mode,
            string currentEnvironmentPreset,
            string currentBackdropPreset,
            bool isOverlayMode,
            bool isArPassthrough,
            MiyukiEnvironmentDirector environmentDirector,
            MiyukiIblProbeController iblProbeController,
            IMiyukiUrpRig urpRig,
            string currentWorkPeriod,
            bool allowGlobalWrites,
            out string normalizedRenderStyle,
            out AvatarRenderStyleMode activeMode,
            out ResolvedAvatarRenderProfile resolvedProfile,
            out AvatarStyleDetectionReport report)
        {
            activeMode = AvatarStyleProfileHelper.ParseMode(mode);
            normalizedRenderStyle = AvatarStyleProfileHelper.ToConfigString(activeMode);

            report = AvatarStyleDetector.DetectRenderProfile(avatarRoot, activeMode);
            resolvedProfile = report.ResolvedProfile;

            bool isPbr = report.ResolvedProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr;
            if (isPbr)
            {
                MiyukiPbrMaterialUtility.ApplySemiRealisticPbrProfile(avatarRoot);
            }
            else
            {
                MiyukiPbrMaterialUtility.RestoreAnimeToonProfile(avatarRoot);
                MiyukiMToonPolishUtility.SanitizeTransparentUrpPbrMaterials(avatarRoot);
            }

            if (allowGlobalWrites)
            {
                MiyukiOutlineRenderFeature.SuppressOutlines = isPbr;
            }
            iblProbeController?.SetPbrIblActive(isPbr, ResolveActiveWorkPeriodForIbl(environmentDirector, currentWorkPeriod), currentEnvironmentPreset);
            if (allowGlobalWrites)
            {
                urpRig?.SetRenderStyleTonemappingOverride(report.ResolvedProfile);
            }

            if (!isPbr && environmentDirector != null && !isOverlayMode && !isArPassthrough &&
                IsEnvironmentDirectorBackdrop(currentBackdropPreset))
            {
                environmentDirector.ApplyImmediate();
            }
        }

        public static void ApplyAvatarCalibrationCore(
            AvatarCalibrationProfile profile,
            MiyukiAvatarPoseCompositor poseCompositor,
            MiyukiCameraDirector cameraDirector,
            MiyukiActivityController activityController,
            out AvatarCalibrationProfile activeCalibration)
        {
            AvatarCalibrationProfile safe = profile != null ? profile.Clone() : new AvatarCalibrationProfile();
            activeCalibration = safe;
            poseCompositor?.SetSeatHeightOffsetMeters(safe.seatHeightOffsetMeters);
            poseCompositor?.SetChairForwardOffsetMeters(safe.chairForwardOffsetMeters);
            cameraDirector?.SetEyeLevelOffsetMeters(safe.eyeLevelOffsetMeters);
            activityController?.SetTeacupGripOffsetMeters(safe.teacupGripOffsetMeters);
        }

        public static AvatarCalibrationProfile AutoCalibrateAvatarCore(
            GameObject avatarRoot,
            Animator characterAnimator,
            MiyukiAvatarPoseCompositor poseCompositor,
            MiyukiCameraDirector cameraDirector,
            MiyukiActivityController activityController,
            out AvatarCalibrationProfile activeCalibration)
        {
            AvatarCalibrationProfile detected = AvatarCalibrationProfile.AutoCalibrateFromAvatar(avatarRoot, characterAnimator, poseCompositor);
            ApplyAvatarCalibrationCore(detected, poseCompositor, cameraDirector, activityController, out activeCalibration);
            return detected.Clone();
        }

        public static WorkPeriod ResolveActiveWorkPeriodForIbl(MiyukiEnvironmentDirector environmentDirector, string currentWorkPeriod)
        {
            if (environmentDirector != null)
            {
                return environmentDirector.ResolvedWorkPeriod;
            }
            WorkPeriod parsed = MiyukiEnvironmentDirector.ParseWorkPeriod(currentWorkPeriod);
            if (parsed == WorkPeriod.Auto)
            {
                DateTime now = DateTime.Now;
                return MiyukiEnvironmentDirector.ResolveWorkPeriodForHour(now.Hour + now.Minute / 60f);
            }
            return parsed;
        }

        public static bool ParseBodyProportionsJson(string json, out float bust, out float waist, out float hip, out float thigh)
        {
            bust = waist = hip = thigh = 0f;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var envelope = JsonUtility.FromJson<BodyPropsPayloadDto>(json);
                if (envelope == null) return false;
                bust = envelope.bust;
                waist = envelope.waist;
                hip = envelope.hip;
                thigh = envelope.thigh;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiUnityBridge] SetBodyProportionsJson parsing failed: {ex.Message}");
                return false;
            }
        }

        public static bool ParseLookAtJson(string json, out float normX, out float normY, out bool active)
        {
            normX = normY = 0f;
            active = false;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var envelope = JsonUtility.FromJson<LookAtPayloadDto>(json);
                if (envelope == null) return false;
                normX = envelope.normX;
                normY = envelope.normY;
                active = envelope.active;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiUnityBridge] SetLookAtTargetJson parsing failed: {ex.Message}");
                return false;
            }
        }

        public static void DispatchBridgeCommand(string jsonEnvelope, IMiyukiBridgeCommandTarget target)
        {
            if (string.IsNullOrWhiteSpace(jsonEnvelope) || target == null) return;

            try
            {
                var header = JsonUtility.FromJson<CommandHeader>(jsonEnvelope);
                if (header == null || string.IsNullOrWhiteSpace(header.method)) return;

                string method = header.method.Trim().ToLowerInvariant();
                switch (method)
                {
                    case "setexpression":
                        var exprArgs = JsonUtility.FromJson<ExpressionArgsEnvelope>(jsonEnvelope);
                        target.SetExpression(exprArgs?.args?.emotion ?? exprArgs?.args?.value);
                        break;

                    case "setgesture":
                        var gestureArgs = JsonUtility.FromJson<GestureArgsEnvelope>(jsonEnvelope);
                        target.SetGesture(gestureArgs?.args?.gesture ?? "Idle", gestureArgs?.args?.durationSec ?? 0f);
                        break;

                    case "setviseme":
                        var visemeArgs = JsonUtility.FromJson<VisemeArgsEnvelope>(jsonEnvelope);
                        target.SetViseme(visemeArgs?.args?.vowel, visemeArgs?.args?.weight ?? 0.85f);
                        break;

                    case "setspeaking":
                        var speakArgs = JsonUtility.FromJson<SpeakingArgsEnvelope>(jsonEnvelope);
                        target.SetSpeaking(speakArgs?.args?.speaking ?? false);
                        break;

                    case "setbodyproportions":
                        var propArgs = JsonUtility.FromJson<BodyPropsArgsEnvelope>(jsonEnvelope);
                        if (propArgs?.args != null)
                        {
                            target.SetBodyProportions(propArgs.args.bust, propArgs.args.waist, propArgs.args.hip, propArgs.args.thigh);
                        }
                        break;

                    case "setcamerapreset":
                    case "setcameraview":
                        var camArgs = JsonUtility.FromJson<CameraArgsEnvelope>(jsonEnvelope);
                        target.SetCameraPreset(camArgs?.args?.preset);
                        break;

                    case "setenvironmentpreset":
                        var envArgs = JsonUtility.FromJson<EnvironmentArgsEnvelope>(jsonEnvelope);
                        target.SetEnvironmentPreset(envArgs?.args?.preset);
                        break;

                    case "setbackdroppreset":
                        var bgArgs = JsonUtility.FromJson<EnvironmentArgsEnvelope>(jsonEnvelope);
                        target.SetBackdropPreset(bgArgs?.args?.preset);
                        break;

                    case "setworkperiod":
                        var workArgs = JsonUtility.FromJson<WorkPeriodArgsEnvelope>(jsonEnvelope);
                        target.SetWorkPeriod(workArgs?.args?.period ?? workArgs?.args?.preset);
                        break;

                    case "setweatherpreset":
                        var weatherArgs = JsonUtility.FromJson<EnvironmentArgsEnvelope>(jsonEnvelope);
                        target.SetWeatherPreset(weatherArgs?.args?.preset);
                        break;

                    case "setactivity":
                        var actArgs = JsonUtility.FromJson<ActivityArgsEnvelope>(jsonEnvelope);
                        target.SetActivity(actArgs?.args?.activity, actArgs?.args?.syncCamera ?? false);
                        break;

                    case "setavatarrenderstyle":
                    case "setrenderstyle":
                        var styleArgs = JsonUtility.FromJson<RenderStyleArgsEnvelope>(jsonEnvelope);
                        target.SetAvatarRenderStyle(styleArgs?.args?.mode ?? styleArgs?.args?.style ?? styleArgs?.args?.preset);
                        break;

                    case "setlookattarget":
                        var lookArgs = JsonUtility.FromJson<LookAtArgsEnvelope>(jsonEnvelope);
                        if (lookArgs?.args != null)
                        {
                            target.SetLookAtTarget(lookArgs.args.normX, lookArgs.args.normY, lookArgs.args.active);
                        }
                        break;

                    case "setarpassthrough":
                        var arArgs = JsonUtility.FromJson<ArArgsEnvelope>(jsonEnvelope);
                        target.SetArPassthrough(arArgs?.args?.enabled ?? false);
                        break;

                    case "setliveliness":
                        var liveArgs = JsonUtility.FromJson<LivelinessArgsEnvelope>(jsonEnvelope);
                        target.SetLiveliness(liveArgs?.args?.preset);
                        break;

                    case "setlistening":
                        var listenArgs = JsonUtility.FromJson<ListeningArgsEnvelope>(jsonEnvelope);
                        target.SetListening(listenArgs?.args?.listening ?? false, listenArgs?.args?.intensity ?? 0.5f);
                        break;

                    case "setthinking":
                        var thinkArgs = JsonUtility.FromJson<ThinkingArgsEnvelope>(jsonEnvelope);
                        target.SetThinking(thinkArgs?.args?.thinking ?? false);
                        break;

                    default:
                        Debug.LogWarning($"[MiyukiUnityBridge] Unknown dispatch command method: {header.method}");
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiUnityBridge] DispatchCommand failed: {ex.Message}");
            }
        }

        [Serializable] private class CommandHeader { public string method; }
        [Serializable] private class BodyPropsPayloadDto { public float bust; public float waist; public float hip; public float thigh; }
        [Serializable] private class LookAtPayloadDto { public float normX; public float normY; public bool active; }
        [Serializable] private class ExpressionArgsEnvelope { public ExpressionArgs args; [Serializable] public class ExpressionArgs { public string emotion; public string value; } }
        [Serializable] private class GestureArgsEnvelope { public GestureArgs args; [Serializable] public class GestureArgs { public string gesture; public float durationSec; } }
        [Serializable] private class VisemeArgsEnvelope { public VisemeArgs args; [Serializable] public class VisemeArgs { public string vowel; public float weight = 0.85f; } }
        [Serializable] private class SpeakingArgsEnvelope { public SpeakingArgs args; [Serializable] public class SpeakingArgs { public bool speaking; } }
        [Serializable] private class BodyPropsArgsEnvelope { public BodyPropsPayloadDto args; }
        [Serializable] private class CameraArgsEnvelope { public CameraArgs args; [Serializable] public class CameraArgs { public string preset; } }
        [Serializable] private class EnvironmentArgsEnvelope { public EnvironmentArgs args; [Serializable] public class EnvironmentArgs { public string preset; } }
        [Serializable] private class LookAtArgsEnvelope { public LookAtPayloadDto args; }
        [Serializable] private class ArArgsEnvelope { public ArArgs args; [Serializable] public class ArArgs { public bool enabled; } }
        [Serializable] private class LivelinessArgsEnvelope { public LivelinessArgs args; [Serializable] public class LivelinessArgs { public string preset; } }
        [Serializable] private class ListeningArgsEnvelope { public ListeningArgs args; [Serializable] public class ListeningArgs { public bool listening; public float intensity = 0.5f; } }
        [Serializable] private class ThinkingArgsEnvelope { public ThinkingArgs args; [Serializable] public class ThinkingArgs { public bool thinking; } }
        [Serializable] private class WorkPeriodArgsEnvelope { public WorkPeriodArgs args; [Serializable] public class WorkPeriodArgs { public string period; public string preset; } }
        [Serializable] private class ActivityArgsEnvelope { public ActivityArgs args; [Serializable] public class ActivityArgs { public string activity; public bool syncCamera; } }
        [Serializable] private class RenderStyleArgsEnvelope { public RenderStyleArgs args; [Serializable] public class RenderStyleArgs { public string mode; public string style; public string preset; } }
    }
}
