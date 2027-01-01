using System;
using UnityEngine;
using UnityEngine.Scripting;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// JSON command envelope sent from Android Kotlin UnityViewportBackend via:
    /// UnityPlayer.UnitySendMessage("MiyukiMobileBridge", "DispatchCommand", jsonEnvelope).
    /// </summary>
    [Serializable]
    [Preserve]
    public sealed class BridgeCommandEnvelope
    {
        public string cmd = string.Empty;
        public string strArg = string.Empty;
        public string strArg2 = string.Empty;
        public float f0;
        public float f1;
        public float f2;
        public float f3;
        public bool b0;
        public int i0;
    }

    [Serializable]
    [Preserve]
    internal sealed class MobileModelStatsPayload
    {
        public string fileName;
        public string format;
        public int triangles;
        public int bones;
        public int shapeKeys;
    }

    [Serializable]
    [Preserve]
    internal sealed class MobileVrmaStatePayload
    {
        public bool playing;
        public string name;
    }

    [Serializable]
    [Preserve]
    internal sealed class MobileSnapshotPayload
    {
        public string dataUrl;
        public int width;
        public int height;
        public string stage;
        public string emotion;
        public string gesture;
        public bool poseFrozen;
    }

    /// <summary>
    /// Persistent GameObject receiver ("MiyukiMobileBridge") for Kotlin <-> Unity UaaL messaging.
    /// </summary>
    [Preserve]
    [DisallowMultipleComponent]
    public sealed class MiyukiMobileBridge : MonoBehaviour
    {
        public const string BridgeObjectName = "MiyukiMobileBridge";
        private const string AndroidReceiverClass = "com.joyfulpascal.companion.ui.components.MiyukiUnityReceiver";

        private MiyukiMobileBootstrap _bootstrap;

        private void Awake()
        {
            gameObject.name = BridgeObjectName;
            _bootstrap = GetComponent<MiyukiMobileBootstrap>() ?? FindAnyObjectByType<MiyukiMobileBootstrap>();
        }

        [Preserve]
        public void DispatchCommand(string jsonEnvelope)
        {
            if (string.IsNullOrWhiteSpace(jsonEnvelope) || _bootstrap == null) return;
            BridgeCommandEnvelope env;
            try
            {
                env = JsonUtility.FromJson<BridgeCommandEnvelope>(jsonEnvelope);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBridge] Malformed envelope: {ex.Message}");
                return;
            }
            if (env == null || string.IsNullOrWhiteSpace(env.cmd)) return;

            switch (env.cmd)
            {
                case "setExpression":
                    _bootstrap.SetExpression(env.strArg);
                    break;
                case "setGesture":
                    _bootstrap.SetGesture(env.strArg, env.f0);
                    break;
                case "setViseme":
                    _bootstrap.SetViseme(string.IsNullOrEmpty(env.strArg) ? null : env.strArg, env.f0);
                    break;
                case "setSpeechArticulationFrame":
                    _bootstrap.SetSpeechArticulationFrame(env.strArg);
                    break;
                case "setSpeaking":
                    _bootstrap.SetSpeaking(env.b0);
                    break;
                case "setListening":
                    _bootstrap.SetListening(env.b0, env.f0);
                    break;
                case "setThinking":
                    _bootstrap.SetThinking(env.b0);
                    break;
                case "setCameraPreset":
                    _bootstrap.SetCameraPreset(env.strArg);
                    break;
                case "setEnvironmentPreset":
                    _bootstrap.ApplyEnvironmentPreset(env.strArg);
                    break;
                case "setLookAtTarget":
                    _bootstrap.SetLookAtTarget(env.f0, env.f1, env.b0);
                    break;
                case "setArPassthrough":
                    _bootstrap.SetArPassthrough(env.b0);
                    break;
                case "setArLightEstimate":
                    _bootstrap.SetArLightEstimate(env.f0, env.f1, env.f2, env.f3);
                    break;
                case "setLiveliness":
                    _bootstrap.SetLiveliness(env.strArg);
                    break;
                case "setRenderStyle":
                    _bootstrap.SetRenderStyle(env.strArg);
                    break;
                case "setRoomStage":
                    _bootstrap.SetRoomStage(env.strArg);
                    break;
                case "setRoomRealismBlend":
                    _bootstrap.SetRoomRealismBlend(env.f0);
                    break;
                case "setOutline":
                    _bootstrap.SetOutline(env.b0);
                    break;
                case "setPoseFrozen":
                    _bootstrap.SetPoseFrozen(env.b0);
                    break;
                case "loadModelUrl":
                    _ = _bootstrap.LoadModelFromPathAsync(env.strArg, env.strArg2);
                    break;
                case "loadVrmaDance":
                    _ = _bootstrap.LoadVrmaDanceAsync(env.strArg, env.strArg2, env.b0);
                    break;
                case "stopVrmaDance":
                    _bootstrap.StopVrmaDance();
                    break;
                case "setVrmaDanceSpeed":
                    _bootstrap.SetVrmaDanceSpeed(env.f0);
                    break;
                case "captureSnapshot":
                    _bootstrap.CaptureSnapshot(env.i0 > 0 ? env.i0 : 720, env.f0 > 0f ? env.f0 : 0.86f);
                    break;
                case "setPerformanceTier":
                    _bootstrap.SetPerformanceTier(env.strArg);
                    break;
                case "setWorkPeriod":
                    _bootstrap.SetWorkPeriod(env.strArg);
                    break;
                case "setActivity":
                    _bootstrap.SetActivity(env.strArg);
                    break;
                case "setFabricStudioProfile":
                    _bootstrap.SetFabricStudioProfile(env.strArg);
                    break;
                case "setModularAccessory":
                    _bootstrap.SetModularAccessory(env.strArg, env.strArg2);
                    break;
                case "clearModularAccessory":
                    _bootstrap.ClearModularAccessory(env.strArg);
                    break;
                case "setDeskChairCollidersEnabled":
                    _bootstrap.SetDeskChairCollidersEnabled(env.b0);
                    break;
                case "setHoloChalkBoard":
                    _bootstrap.SetHoloChalkBoard(env.strArg);
                    break;
                case "clearHoloChalkBoard":
                    _bootstrap.ClearHoloChalkBoard();
                    break;
                case "pointAtHoloChalk":
                    _bootstrap.PointAtHoloChalk(env.strArg, env.i0, env.f0);
                    break;
                case "setLivePoseFrame":
                    _bootstrap.SetLivePoseFrame(env.strArg);
                    break;
                case "clearLivePose":
                    _bootstrap.ClearLivePose();
                    break;
                case "applyLookDevProfile":
                    _bootstrap.ApplyLookDevProfileJson(env.strArg);
                    break;
                case "resetLookDevProfile":
                    _bootstrap.ResetLookDevProfile();
                    break;
                case "rebakeFaceSdf":
                    _bootstrap.RebakeFaceSdf(env.b0);
                    break;
                case "setLumenMirrorConfig":
                    _bootstrap.SetLumenMirrorConfigJson(env.strArg);
                    break;
                case "setWeatherPreset":
                    _bootstrap.SetWeatherPreset(env.strArg);
                    break;
                case "setMoodWeatherState":
                    _bootstrap.SetMoodWeatherStateJson(env.strArg);
                    break;
                case "setSleepSanctuaryState":
                    _bootstrap.SetSleepSanctuaryStateJson(env.strArg);
                    break;
                case "setRealityLockState":
                    _bootstrap.SetRealityLockStateJson(env.strArg);
                    break;
                case "setDeskWindow3DState":
                    _bootstrap.SetDeskWindow3DStateJson(env.strArg);
                    break;
                case "clearDeskWindow3D":
                    _bootstrap.ClearDeskWindow3D();
                    break;
                case "walkToArPoint":
                    _bootstrap.WalkToArPoint(env.f0, env.f1);
                    break;
                case "cancelArWalk":
                    _bootstrap.CancelArWalk(env.b0);
                    break;
                case "setArDepthSurface":
                    _bootstrap.SetArDepthSurfaceJson(env.strArg);
                    break;
                case "clearArDepthSurface":
                    _bootstrap.ClearArDepthSurface();
                    break;
                case "evaluateCinemaCamera":
                    _bootstrap.EvaluateCinemaCameraJson(env.strArg);
                    break;
                case "clearCinemaCamera":
                    _bootstrap.ClearCinemaCamera();
                    break;
                case "setCinemaExposureBias":
                    _bootstrap.SetCinemaExposureBias(env.f0);
                    break;
                case "captureCinemaFrame":
                    _bootstrap.CaptureSnapshot(env.i0 > 0 ? env.i0 : 1280, env.f0 > 0f ? env.f0 : 0.92f);
                    break;
                case "stopGroupDance":
                case "setBodyProportions":
                case "setBodyMorph":
                case "resetBodyMorphs":
                case "setTheme":
                case "setGroupDanceSquad":
                case "setGroupFormation":
                case "setGroupSyncPattern":
                case "setDanceMirror":
                case "setSoloPracticeDance":
                case "loadGaussianSplat":
                case "clearGaussianSplat":
                case "triggerTouchZone":
                case "setActiveToy":
                case "updateToyPointer":
                case "handProp":
                case "setDeviceTilt":
                case "triggerPhoneShake":
                case "setDeskWallArtDataUrl":
                case "setDeskKeepsakeVisual":
                case "setDeskTeacupStyle":
                    // Accepted gracefully by mobile Vulkan host; extended handlers can bind incrementally.
                    break;
                default:
                    Debug.Log($"[MiyukiMobileBridge] Unhandled command '{env.cmd}'.");
                    break;
            }
        }

        public void NotifyBridgeReady() => InvokeAndroidStatic("onBridgeReady", string.Empty);

        public void NotifyModelLoaded(string fileName, string format, int triangles, int bones, int shapeKeys)
        {
            var payload = new MobileModelStatsPayload
            {
                fileName = string.IsNullOrWhiteSpace(fileName) ? "shiba_miyuki.vrm" : fileName,
                format = string.IsNullOrWhiteSpace(format) ? "VRM 1.0 (Unity Vulkan URP)" : format,
                triangles = triangles,
                bones = bones,
                shapeKeys = shapeKeys
            };
            InvokeAndroidStatic("onModelLoaded", JsonUtility.ToJson(payload));
        }

        public void NotifyModelError(string message) => InvokeAndroidStatic("onModelError", message ?? "Unknown Unity VRM error");
        public void NotifyAvatarTouched(string zone) => InvokeAndroidStatic("onAvatarTouched", string.IsNullOrWhiteSpace(zone) ? "headpat" : zone);

        public void NotifyVrmaDanceStateChanged(bool playing, string name)
        {
            var payload = new MobileVrmaStatePayload { playing = playing, name = name ?? string.Empty };
            InvokeAndroidStatic("onVrmaDanceStateChanged", JsonUtility.ToJson(payload));
        }

        public void NotifyVrmaDanceError(string errorMsg) => InvokeAndroidStatic("onVrmaDanceError", errorMsg ?? "Unknown VRMA error");

        public void NotifySnapshotCaptured(string dataUrl, int width, int height, string stage, string emotion, string gesture, bool poseFrozen)
        {
            var payload = new MobileSnapshotPayload
            {
                dataUrl = dataUrl ?? string.Empty,
                width = width,
                height = height,
                stage = stage ?? "Cozy Study Desk",
                emotion = emotion ?? "neutral",
                gesture = gesture ?? "Idle",
                poseFrozen = poseFrozen
            };
            InvokeAndroidStatic("onSnapshotCaptured", JsonUtility.ToJson(payload));
        }

        private static void InvokeAndroidStatic(string methodName, string payload)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var receiver = new AndroidJavaClass(AndroidReceiverClass))
                {
                    receiver.CallStatic(methodName, payload ?? string.Empty);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBridge] Android callback '{methodName}' failed: {ex.Message}");
            }
#else
            Debug.Log($"[MiyukiMobileBridge] (Editor) {methodName}: {(payload != null && payload.Length > 120 ? payload.Substring(0, 120) + "..." : payload)}");
#endif
        }
    }
}
