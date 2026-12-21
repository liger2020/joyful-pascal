using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace JoyfulPascal.Desktop.Creative
{
    /// <summary>
    /// Pipes raw RGB24 frames and optional PCM .wav audio into tools/mocap/encode_mv_mp4.py
    /// using PyAV with zero external ffmpeg.exe dependency.
    /// </summary>
    public sealed class PyAvMvVideoEncoder : IMvVideoEncoder
    {
        private Process _activeProcess;
        private readonly object _procGate = new object();
        private bool _disposed;

        public async Task<bool> EncodeRgb24StreamAsync(
            string outputMp4Path,
            int width,
            int height,
            float fps,
            string audioWavPath,
            Func<int, CancellationToken, byte[]> frameProvider,
            int totalFrames,
            Action<int, int> onFrameEncoded,
            CancellationToken ct)
        {
            if (_disposed || frameProvider == null || totalFrames <= 0) return false;
            if (!IsSafePath(outputMp4Path)) return false;

            string pythonExe = FindMocapPythonExecutable();
            string scriptPath = FindEncoderScriptPath();
            if (string.IsNullOrEmpty(pythonExe) || string.IsNullOrEmpty(scriptPath))
            {
                Debug.LogWarning("[PyAvMvVideoEncoder] Could not locate mocap python.exe or tools/mocap/encode_mv_mp4.py.");
                return false;
            }

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add("--output");
            psi.ArgumentList.Add(Path.GetFullPath(outputMp4Path));
            psi.ArgumentList.Add("--width");
            psi.ArgumentList.Add(width.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--height");
            psi.ArgumentList.Add(height.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--fps");
            psi.ArgumentList.Add(fps.ToString("0.###", CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--stdin-rgb24");
            if (!string.IsNullOrWhiteSpace(audioWavPath) && File.Exists(audioWavPath) && IsSafePath(audioWavPath))
            {
                psi.ArgumentList.Add("--audio-wav");
                psi.ArgumentList.Add(Path.GetFullPath(audioWavPath));
            }

            Process proc = null;
            try
            {
                proc = Process.Start(psi);
                if (proc == null) return false;
                lock (_procGate) { _activeProcess = proc; }

                Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

                int expectedBytes = width * height * 3;
                Stream stdin = proc.StandardInput.BaseStream;
                for (int frameIdx = 0; frameIdx < totalFrames; frameIdx++)
                {
                    if (ct.IsCancellationRequested || _disposed)
                    {
                        KillProcessSafe(proc);
                        return false;
                    }

                    byte[] rgb24 = frameProvider(frameIdx, ct);
                    if (rgb24 == null || rgb24.Length < expectedBytes)
                    {
                        KillProcessSafe(proc);
                        return false;
                    }

                    await stdin.WriteAsync(rgb24, 0, expectedBytes, ct);
                    onFrameEncoded?.Invoke(frameIdx + 1, totalFrames);
                }

                await stdin.FlushAsync(ct);
                stdin.Close();

                while (!proc.HasExited)
                {
                    if (ct.IsCancellationRequested || _disposed)
                    {
                        KillProcessSafe(proc);
                        return false;
                    }
                    await Task.Delay(25, ct);
                }

                await Task.WhenAll(stdoutTask, stderrTask);
                if (proc.ExitCode != 0)
                {
                    Debug.LogWarning($"[PyAvMvVideoEncoder] Encoder exited {proc.ExitCode}: {stderrTask.Result}");
                    return false;
                }
                return File.Exists(outputMp4Path);
            }
            catch (OperationCanceledException)
            {
                KillProcessSafe(proc);
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                KillProcessSafe(proc);
                Debug.LogWarning($"[PyAvMvVideoEncoder] Encoding failed: {ex.Message}");
                return false;
            }
            finally
            {
                lock (_procGate)
                {
                    if (ReferenceEquals(_activeProcess, proc)) _activeProcess = null;
                }
                proc?.Dispose();
            }
        }

        public void CancelActiveProcess()
        {
            lock (_procGate)
            {
                KillProcessSafe(_activeProcess);
                _activeProcess = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CancelActiveProcess();
        }

        public static string FindMocapPythonExecutable()
        {
            string envPy = Environment.GetEnvironmentVariable("JP_MOCAP_PYTHON");
            if (!string.IsNullOrWhiteSpace(envPy) && File.Exists(envPy)) return Path.GetFullPath(envPy);
            const string defaultPy = @"C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe";
            if (File.Exists(defaultPy)) return defaultPy;
            return null;
        }

        public static string FindEncoderScriptPath()
        {
            foreach (string root in EnumerateSearchRoots())
            {
                var dir = new DirectoryInfo(root);
                for (int i = 0; i < 6 && dir != null; i++)
                {
                    string candidate = Path.Combine(dir.FullName, "tools", "mocap", "encode_mv_mp4.py");
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                    dir = dir.Parent;
                }
            }
            return null;
        }

        private static IEnumerable<string> EnumerateSearchRoots()
        {
            if (!string.IsNullOrEmpty(Application.dataPath)) yield return Application.dataPath;
            yield return Directory.GetCurrentDirectory();
            yield return AppDomain.CurrentDomain.BaseDirectory;
        }

        private static bool IsSafePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.Contains("..", StringComparison.Ordinal)) return false;
            for (int i = 0; i < path.Length; i++)
            {
                char c = path[i];
                if (c < 0x20 || c == '"' || c == '\'' || c == '|' || c == ';') return false;
            }
            return true;
        }

        private static void KillProcessSafe(Process proc)
        {
            if (proc == null) return;
            try
            {
                if (!proc.HasExited) proc.Kill();
            }
            catch (InvalidOperationException) { /* Already exited */ }
            catch (System.ComponentModel.Win32Exception) { /* Access denied or exiting */ }
        }
    }

    /// <summary>
    /// Deterministic beat-synced AI Music Video camera director and deterministic MP4 exporter
    /// supporting both Solo (MiyukiDanceController) and Group (GroupDanceDirector) performances
    /// across CozyRoomOpenFloor, CrystalHoloStage, and NightBalcony.
    /// </summary>
    public sealed class MusicVideoDirectorService : IDisposable
    {
        private static readonly List<MvDirectorPreset> BuiltInPresets = new List<MvDirectorPreset>
        {
            new MvDirectorPreset
            {
                PresetId = "IdolShowcase",
                DisplayName = "Idol Showcase",
                BeatCutInterval = 4,
                DofBokehEnabled = true,
                SparkleWeatherBurst = true,
                RollAngleDeg = 3.0f,
                Shots = new List<MvShotStyle>
                {
                    MvShotStyle.WideFormation,
                    MvShotStyle.LowHeroPushIn,
                    MvShotStyle.CraneOrbit,
                    MvShotStyle.SoloistCloseUp,
                    MvShotStyle.DollyPan
                }
            },
            new MvDirectorPreset
            {
                PresetId = "BalconyBallad",
                DisplayName = "Balcony Ballad",
                BeatCutInterval = 8,
                DofBokehEnabled = true,
                SparkleWeatherBurst = true,
                RollAngleDeg = 2.0f,
                Shots = new List<MvShotStyle>
                {
                    MvShotStyle.WideFormation,
                    MvShotStyle.DollyPan,
                    MvShotStyle.SoloistCloseUp,
                    MvShotStyle.CraneOrbit
                }
            },
            new MvDirectorPreset
            {
                PresetId = "HighEnergyCut",
                DisplayName = "High-Energy 4-Beat",
                BeatCutInterval = 4,
                DofBokehEnabled = true,
                SparkleWeatherBurst = true,
                RollAngleDeg = 5.5f,
                Shots = new List<MvShotStyle>
                {
                    MvShotStyle.LowHeroPushIn,
                    MvShotStyle.SoloistCloseUp,
                    MvShotStyle.CraneOrbit,
                    MvShotStyle.DollyPan,
                    MvShotStyle.WideFormation
                }
            },
            new MvDirectorPreset
            {
                PresetId = "KpopChoreo",
                DisplayName = "K-Pop Choreo",
                BeatCutInterval = 4,
                DofBokehEnabled = true,
                SparkleWeatherBurst = true,
                RollAngleDeg = 3.6f,
                ContinuousGlide = false,
                BeatPunchFovDeg = 1.4f,
                Shots = new List<MvShotStyle>
                {
                    MvShotStyle.WideFormation,
                    MvShotStyle.FootworkGlide,
                    MvShotStyle.LowHeroPushIn,
                    MvShotStyle.FormationDiagonal,
                    MvShotStyle.SoloistCloseUp,
                    MvShotStyle.CraneOrbit
                }
            },
            new MvDirectorPreset
            {
                PresetId = "StudioChoom",
                DisplayName = "One-Take Glide",
                BeatCutInterval = 8,
                DofBokehEnabled = true,
                SparkleWeatherBurst = true,
                RollAngleDeg = 2.4f,
                ContinuousGlide = true,
                BeatPunchFovDeg = 0.9f,
                Shots = new List<MvShotStyle>
                {
                    MvShotStyle.OneTakeSteadicam
                }
            }
        };

        private readonly MiyukiUnityBridge _bridge;
        private readonly MiyukiCameraDirector _cameraDirector;
        private readonly MiyukiDanceController _danceController;
        private GroupDanceDirector _groupDirector;
        private readonly MiyukiSoundscapeMixer _soundscapeMixer;
        private readonly CompanionEventBus _eventBus;
        private readonly IMvVideoEncoder _encoder;
        private readonly bool _ownsEncoder;

        private MvDirectorPreset _activePreset;
        private bool _isDirectorActive;
        private bool _dofBokehEnabled = true;
        private bool _sparkleBurstsEnabled = true;
        private int _beatCutInterval = 4;
        private int _lastShotStep = -1;
        private MvShotStyle _latchedShotForStep = MvShotStyle.WideFormation;
        private MvShotStyle _currentShot = MvShotStyle.WideFormation;
        private int _currentShotIndex;
        private int _currentBeatIndex;
        private float _currentShotPhase01;

        private CancellationTokenSource _exportCts;
        private bool _isExporting;
        private bool _subscribedDanceController;
        private bool _subscribedGroupDirector;
        private MvExportProgress _lastExportProgress = new MvExportProgress();
        private bool _disposed;

        public MusicVideoDirectorService(
            MiyukiUnityBridge bridge,
            MiyukiSoundscapeMixer soundscapeMixer = null,
            CompanionEventBus eventBus = null,
            IMvVideoEncoder videoEncoder = null)
        {
            _bridge = bridge;
            _cameraDirector = bridge != null ? bridge.CameraDirector : null;
            _danceController = bridge != null ? bridge.DanceController : null;
            _groupDirector = bridge != null
                ? (bridge.GetComponent<GroupDanceDirector>() ?? UnityEngine.Object.FindAnyObjectByType<GroupDanceDirector>())
                : null;
            _soundscapeMixer = soundscapeMixer;
            _eventBus = eventBus;
            _encoder = videoEncoder ?? new PyAvMvVideoEncoder();
            _ownsEncoder = videoEncoder == null;
            _activePreset = BuiltInPresets[0].Clone();
            _beatCutInterval = _activePreset.BeatCutInterval;
            _dofBokehEnabled = _activePreset.DofBokehEnabled;
            _sparkleBurstsEnabled = _activePreset.SparkleWeatherBurst;
            EnsureDanceSubscriptions();
        }

        public IReadOnlyList<MvDirectorPreset> Presets => BuiltInPresets;
        public MvDirectorPreset ActivePreset => _activePreset;
        public bool IsDirectorActive => _isDirectorActive;
        public bool IsExporting => _isExporting;
        public int BeatCutInterval
        {
            get => _beatCutInterval;
            set => _beatCutInterval = value >= 6 ? 8 : 4;
        }
        public bool DofBokehEnabled
        {
            get => _dofBokehEnabled;
            set => _dofBokehEnabled = value;
        }
        public bool SparkleBurstsEnabled
        {
            get => _sparkleBurstsEnabled;
            set => _sparkleBurstsEnabled = value;
        }
        public MvShotStyle CurrentShot => _currentShot;
        public int CurrentShotIndex => _currentShotIndex;
        public int CurrentBeatIndex => _currentBeatIndex;
        public float CurrentShotPhase01 => _currentShotPhase01;
        public MvExportProgress LastExportProgress => _lastExportProgress;

        public void SelectPreset(string presetId)
        {
            for (int i = 0; i < BuiltInPresets.Count; i++)
            {
                if (string.Equals(BuiltInPresets[i].PresetId, presetId, StringComparison.OrdinalIgnoreCase))
                {
                    _activePreset = BuiltInPresets[i].Clone();
                    _beatCutInterval = _activePreset.BeatCutInterval;
                    _dofBokehEnabled = _activePreset.DofBokehEnabled;
                    _sparkleBurstsEnabled = _activePreset.SparkleWeatherBurst;
                    _lastShotStep = -1;
                    if (_isDirectorActive) EvaluateShotAtCurrentClock(immediate: true);
                    _eventBus?.Publish(new CreativeStudioStateChangedEvent($"MV preset: {_activePreset.DisplayName}"));
                    return;
                }
            }
        }

        public void StartDirector(string presetId = null, bool startSoloDanceIfInactive = false)
        {
            if (_disposed) return;
            if (!string.IsNullOrWhiteSpace(presetId)) SelectPreset(presetId);

            GroupDanceDirector groupDir = ResolveGroupDirector();
            bool groupActive = groupDir != null && groupDir.IsGroupDanceActive;
            if (startSoloDanceIfInactive && !groupActive && _danceController != null && !_danceController.IsDanceActive)
            {
                _danceController.EnterDanceMode();
            }

            _isDirectorActive = true;
            _lastShotStep = -1;
            EvaluateShotAtCurrentClock(immediate: true);
            _eventBus?.Publish(new CreativeStudioStateChangedEvent("AI MV Director active."));
        }

        public void StopDirector()
        {
            if (!_isDirectorActive) return;
            _isDirectorActive = false;
            _lastShotStep = -1;
            _cameraDirector?.ClearExternalCameraOverride();
            _eventBus?.Publish(new CreativeStudioStateChangedEvent("AI MV Director stopped."));
        }

        public void Tick(float dt)
        {
            if (_disposed || !_isDirectorActive || _isExporting) return;
            EvaluateShotAtCurrentClock(immediate: false);
        }

        public void EvaluateShotAtTime(float elapsedSeconds, float bpm, bool immediate = false)
        {
            float safeBpm = Mathf.Clamp(bpm > 1f ? bpm : 120f, 60f, 180f);
            float beatFloat = Mathf.Max(0f, elapsedSeconds) * (safeBpm / 60f);
            EvaluateShotAtBeat(beatFloat, immediate);
        }

        public void EvaluateShotAtBeat(float beatFloat, bool immediate = false)
        {
            float safeBeatFloat = Mathf.Max(0f, beatFloat);
            int beatIdx = Mathf.FloorToInt(safeBeatFloat);
            int interval = Math.Max(1, _beatCutInterval);
            int shotStep = beatIdx / interval;

            List<MvShotStyle> shots = _activePreset?.Shots;
            if (shots == null || shots.Count == 0)
            {
                shots = BuiltInPresets[0].Shots;
            }

            bool isContinuousGlide = _activePreset != null && _activePreset.ContinuousGlide;
            _currentBeatIndex = beatIdx;
            _currentShotIndex = isContinuousGlide ? 0 : (shotStep % shots.Count);
            _currentShotPhase01 = isContinuousGlide
                ? Mathf.Repeat(safeBeatFloat / 16f, 1f)
                : Mathf.Clamp01((safeBeatFloat - shotStep * interval) / interval);

            bool shotCut = shotStep != _lastShotStep;
            MvShotStyle resolvedShot = isContinuousGlide ? MvShotStyle.OneTakeSteadicam : shots[_currentShotIndex];
            if (!isContinuousGlide)
            {
                if (shotCut || immediate)
                {
                    // Spin-safe close-up guard latched on shot entry so the camera never oscillates mid-phrase
                    bool useSpinGuard = _activePreset != null &&
                        (string.Equals(_activePreset.PresetId, "KpopChoreo", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(_activePreset.PresetId, "HighEnergyCut", StringComparison.OrdinalIgnoreCase));
                    if (resolvedShot == MvShotStyle.SoloistCloseUp && useSpinGuard && IsDancerFacingAwayFromFrontCamera())
                    {
                        resolvedShot = MvShotStyle.FormationDiagonal;
                    }
                    _latchedShotForStep = resolvedShot;
                }
                else
                {
                    resolvedShot = _latchedShotForStep;
                }
            }
            else
            {
                _latchedShotForStep = resolvedShot;
            }
            _currentShot = resolvedShot;
            _lastShotStep = shotStep;

            if (shotCut && _sparkleBurstsEnabled && (shotStep % 2) == 0)
            {
                TriggerConcertSparkleBurst();
            }

            ResolveFramingAnchors(out Vector3 focusCenter, out float distMeters, out Vector3? soloistPelvis);
            float eyeOffset = _cameraDirector != null ? _cameraDirector.EyeLevelOffsetMeters : 0f;
            float beatSubPhase = Mathf.Clamp01(safeBeatFloat - beatIdx);
            float beatPulse01 = Mathf.Exp(-beatSubPhase * 5.2f);
            float beatPunchDeg = (_activePreset != null && _activePreset.BeatPunchFovDeg > 0f)
                ? _activePreset.BeatPunchFovDeg * beatPulse01
                : 0f;

            Vector3 camPos;
            Vector3 camTarget;
            float fov;
            float rollDeg;
            float? dofStart;
            float? dofEnd;
            float? dofMaxRadius;
            if (isContinuousGlide)
            {
                ComputeOneTakeContinuousPose(
                    safeBeatFloat,
                    focusCenter,
                    distMeters,
                    _activePreset != null ? _activePreset.RollAngleDeg : 2.4f,
                    _dofBokehEnabled,
                    out camPos,
                    out camTarget,
                    out fov,
                    out rollDeg,
                    out dofStart,
                    out dofEnd,
                    out dofMaxRadius,
                    eyeOffset,
                    beatPunchDeg);
            }
            else
            {
                ComputeShotCameraPose(
                    _currentShot,
                    _currentShotPhase01,
                    focusCenter,
                    distMeters,
                    soloistPelvis,
                    _activePreset != null ? _activePreset.RollAngleDeg : 3.0f,
                    _dofBokehEnabled,
                    out camPos,
                    out camTarget,
                    out fov,
                    out rollDeg,
                    out dofStart,
                    out dofEnd,
                    out dofMaxRadius,
                    eyeOffset,
                    beatPunchDeg);
            }

            bool useOpticalBokeh = _dofBokehEnabled &&
                (_currentShot == MvShotStyle.SoloistCloseUp ||
                 _currentShot == MvShotStyle.LowHeroPushIn ||
                 _currentShot == MvShotStyle.CraneOrbit ||
                 _currentShot == MvShotStyle.OneTakeSteadicam ||
                 _currentShot == MvShotStyle.FootworkGlide);

            // Crisp beat-synced hard cut in live mode for cut-based presets; continuous glide for One-Take Steadicam presets
            bool snapHardCut = immediate || (shotCut && !isContinuousGlide);

            _cameraDirector?.SetExternalCameraOverride(
                camPos,
                camTarget,
                fov,
                rollDeg,
                immediate: snapHardCut,
                dofStart: useOpticalBokeh ? (float?)null : dofStart,
                dofEnd: useOpticalBokeh ? (float?)null : dofEnd,
                dofMaxRadius: useOpticalBokeh ? (float?)null : dofMaxRadius);

            if (useOpticalBokeh && _cameraDirector != null)
            {
                float aperture;
                float focalMm;
                switch (_currentShot)
                {
                    case MvShotStyle.SoloistCloseUp:
                        aperture = 2.0f;
                        focalMm = 75f;
                        break;
                    case MvShotStyle.LowHeroPushIn:
                        aperture = 2.8f;
                        focalMm = 55f;
                        break;
                    case MvShotStyle.OneTakeSteadicam:
                        aperture = 3.2f;
                        focalMm = 50f;
                        break;
                    case MvShotStyle.FootworkGlide:
                        aperture = 3.6f;
                        focalMm = 45f;
                        break;
                    default:
                        aperture = 4.2f;
                        focalMm = 42f;
                        break;
                }
                _cameraDirector.SetBokehDofOverride(
                    autoFocusEye: true,
                    manualFocusDistanceMeters: Vector3.Distance(camPos, camTarget),
                    apertureFStop: aperture,
                    focalLengthMm: focalMm,
                    immediate: snapHardCut,
                    ownedByExternalOverride: true);
            }
            else
            {
                _cameraDirector?.ClearBokehDofOverride(onlyIfOwnedByExternal: true);
            }
        }

        public static void ComputeShotForBeat(
            int beatIndex,
            float beatFloat,
            MvDirectorPreset preset,
            int beatCutIntervalOverride,
            out MvShotStyle shot,
            out int shotIndex,
            out float phase01)
        {
            List<MvShotStyle> shots = preset?.Shots != null && preset.Shots.Count > 0
                ? preset.Shots
                : BuiltInPresets[0].Shots;
            int interval = Math.Max(1, beatCutIntervalOverride > 0 ? beatCutIntervalOverride : (preset != null ? preset.BeatCutInterval : 4));
            int safeBeat = Math.Max(0, beatIndex);
            int step = safeBeat / interval;
            shotIndex = step % shots.Count;
            shot = shots[shotIndex];
            phase01 = Mathf.Clamp01((Mathf.Max(0f, beatFloat) - step * interval) / interval);
        }

        public static void ComputeShotCameraPose(
            MvShotStyle shot,
            float phase01,
            Vector3 focusCenter,
            float distanceMeters,
            Vector3? soloistPelvis,
            float maxRollDeg,
            bool dofBokehEnabled,
            out Vector3 camPos,
            out Vector3 camTarget,
            out float fov,
            out float rollDeg,
            out float? dofStart,
            out float? dofEnd,
            out float? dofMaxRadius,
            float eyeLevelOffsetMeters = 0f,
            float beatPunchFovDeg = 0f)
        {
            float p = Mathf.Clamp01(phase01);
            float easedP = Mathf.SmoothStep(0f, 1f, p);
            float dist = Mathf.Clamp(distanceMeters, 2.2f, 12f);
            float eyeShift = Mathf.Clamp(eyeLevelOffsetMeters, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters);
            Vector3 solo = soloistPelvis ?? (focusCenter + new Vector3(0f, 0.24f, 0f));
            dofStart = null;
            dofEnd = null;
            dofMaxRadius = null;

            switch (shot)
            {
                case MvShotStyle.CraneOrbit:
                {
                    // Arc-length-parameterized Centripetal Catmull-Rom 4-waypoint crane sweep
                    Vector3 w0 = focusCenter + new Vector3(Mathf.Sin(-0.46f) * dist * 0.86f, 0.55f + eyeShift * 0.5f, Mathf.Cos(-0.46f) * dist * 0.88f);
                    Vector3 w1 = focusCenter + new Vector3(Mathf.Sin(-0.16f) * dist * 0.84f, 0.72f + eyeShift * 0.5f, Mathf.Cos(-0.16f) * dist * 0.90f);
                    Vector3 w2 = focusCenter + new Vector3(Mathf.Sin( 0.16f) * dist * 0.84f, 0.89f + eyeShift * 0.5f, Mathf.Cos( 0.16f) * dist * 0.90f);
                    Vector3 w3 = focusCenter + new Vector3(Mathf.Sin( 0.46f) * dist * 0.86f, 1.05f + eyeShift * 0.5f, Mathf.Cos( 0.46f) * dist * 0.88f);
                    camPos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    camTarget = focusCenter + new Vector3(0f, 0.14f + eyeShift * 0.5f, 0f);
                    fov = 29f;
                    rollDeg = Mathf.Lerp(-maxRollDeg * 0.6f, maxRollDeg * 0.6f, easedP);
                    break;
                }

                case MvShotStyle.SoloistCloseUp:
                {
                    float yPos = solo.y + 0.36f + eyeShift;
                    Vector3 w0 = new Vector3(solo.x - 0.30f, yPos, solo.z + 1.86f);
                    Vector3 w1 = new Vector3(solo.x - 0.10f, yPos, solo.z + 1.83f);
                    Vector3 w2 = new Vector3(solo.x + 0.10f, yPos, solo.z + 1.83f);
                    Vector3 w3 = new Vector3(solo.x + 0.30f, yPos, solo.z + 1.86f);
                    camPos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    camTarget = solo + new Vector3(0f, 0.30f + eyeShift, 0f);
                    fov = 25f;
                    rollDeg = maxRollDeg * 0.55f;
                    if (dofBokehEnabled)
                    {
                        // Camera-to-soloist distance is ~1.84m; start background blur past the soloist so their face stays crisp
                        dofStart = 2.15f;
                        dofEnd = 4.60f;
                        dofMaxRadius = 0.95f;
                    }
                    break;
                }

                case MvShotStyle.LowHeroPushIn:
                {
                    float yLow = focusCenter.y - 0.22f + eyeShift * 0.5f;
                    Vector3 w0 = new Vector3(focusCenter.x + 0.58f, yLow - 0.04f, focusCenter.z + dist * 0.82f);
                    Vector3 w1 = new Vector3(focusCenter.x + 0.44f, yLow - 0.01f, focusCenter.z + dist * 0.77f);
                    Vector3 w2 = new Vector3(focusCenter.x + 0.31f, yLow + 0.02f, focusCenter.z + dist * 0.72f);
                    Vector3 w3 = new Vector3(focusCenter.x + 0.20f, yLow + 0.04f, focusCenter.z + dist * 0.68f);
                    camPos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    camTarget = focusCenter + new Vector3(0f, 0.16f + eyeShift * 0.5f, 0f);
                    fov = 28f;
                    rollDeg = -maxRollDeg * 0.75f;
                    if (dofBokehEnabled)
                    {
                        dofStart = 2.40f;
                        dofEnd = 6.50f;
                        dofMaxRadius = 0.85f;
                    }
                    break;
                }

                case MvShotStyle.DollyPan:
                {
                    float yPan = focusCenter.y + 0.24f + eyeShift * 0.5f;
                    Vector3 w0 = new Vector3(focusCenter.x - 1.25f, yPan, focusCenter.z + dist * 0.86f);
                    Vector3 w1 = new Vector3(focusCenter.x - 0.42f, yPan + 0.03f, focusCenter.z + dist * 0.82f);
                    Vector3 w2 = new Vector3(focusCenter.x + 0.42f, yPan + 0.03f, focusCenter.z + dist * 0.82f);
                    Vector3 w3 = new Vector3(focusCenter.x + 1.25f, yPan, focusCenter.z + dist * 0.86f);
                    camPos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    camTarget = focusCenter + new Vector3(Mathf.Lerp(-0.18f, 0.18f, easedP), 0.08f + eyeShift * 0.5f, 0f);
                    fov = 27.5f;
                    rollDeg = 0f;
                    break;
                }

                case MvShotStyle.FootworkGlide:
                {
                    // Low stage-level sweeping arc showcasing grounded K-pop footwork & floor reflections with full head-to-boot framing
                    float yFoot = Mathf.Max(0.46f, focusCenter.y - 0.34f) + eyeShift * 0.30f;
                    Vector3 w0 = new Vector3(focusCenter.x - 1.08f, yFoot, focusCenter.z + dist * 1.04f);
                    Vector3 w1 = new Vector3(focusCenter.x - 0.36f, yFoot + 0.03f, focusCenter.z + dist * 0.98f);
                    Vector3 w2 = new Vector3(focusCenter.x + 0.36f, yFoot + 0.06f, focusCenter.z + dist * 0.98f);
                    Vector3 w3 = new Vector3(focusCenter.x + 1.08f, yFoot + 0.09f, focusCenter.z + dist * 1.04f);
                    camPos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    camTarget = new Vector3(focusCenter.x, Mathf.Max(0.58f, focusCenter.y - 0.22f) + eyeShift * 0.35f, focusCenter.z);
                    fov = 29.5f;
                    rollDeg = Mathf.Lerp(maxRollDeg * 0.55f, -maxRollDeg * 0.55f, easedP);
                    if (dofBokehEnabled)
                    {
                        dofStart = 2.65f;
                        dofEnd = 7.20f;
                        dofMaxRadius = 0.75f;
                    }
                    break;
                }

                case MvShotStyle.FormationDiagonal:
                {
                    // Elevated 3/4 diagonal K-pop choreography crane sweep with full head-to-boot HUD clearance
                    float yHigh = focusCenter.y + 0.78f + eyeShift * 0.45f;
                    Vector3 w0 = new Vector3(focusCenter.x - 1.56f, yHigh, focusCenter.z + dist * 0.99f);
                    Vector3 w1 = new Vector3(focusCenter.x - 1.20f, yHigh - 0.05f, focusCenter.z + dist * 0.96f);
                    Vector3 w2 = new Vector3(focusCenter.x - 0.86f, yHigh - 0.11f, focusCenter.z + dist * 0.93f);
                    Vector3 w3 = new Vector3(focusCenter.x - 0.54f, yHigh - 0.16f, focusCenter.z + dist * 0.90f);
                    camPos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    camTarget = focusCenter + new Vector3(0f, -0.14f + eyeShift * 0.45f, 0f);
                    fov = 29f;
                    rollDeg = Mathf.Lerp(-maxRollDeg * 0.50f, maxRollDeg * 0.40f, easedP);
                    break;
                }

                case MvShotStyle.OneTakeSteadicam:
                {
                    // Studio Choom-style continuous Steadicam push-orbit-pull glide
                    float yMid = focusCenter.y + 0.12f + eyeShift * 0.50f;
                    Vector3 w0 = new Vector3(focusCenter.x - 0.92f, yMid + 0.10f, focusCenter.z + dist * 0.92f);
                    Vector3 w1 = new Vector3(focusCenter.x - 0.24f, yMid - 0.04f, focusCenter.z + dist * 0.74f);
                    Vector3 w2 = new Vector3(focusCenter.x + 0.36f, yMid + 0.02f, focusCenter.z + dist * 0.72f);
                    Vector3 w3 = new Vector3(focusCenter.x + 0.96f, yMid + 0.14f, focusCenter.z + dist * 0.88f);
                    camPos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, easedP);
                    camTarget = focusCenter + new Vector3(Mathf.Lerp(-0.08f, 0.08f, easedP), 0.06f + eyeShift * 0.50f, 0f);
                    fov = Mathf.Lerp(29.5f, 26.8f, Mathf.Sin(easedP * Mathf.PI));
                    rollDeg = Mathf.Sin((easedP - 0.5f) * Mathf.PI) * maxRollDeg * 0.75f;
                    if (dofBokehEnabled)
                    {
                        dofStart = 2.50f;
                        dofEnd = 6.80f;
                        dofMaxRadius = 0.80f;
                    }
                    break;
                }

                case MvShotStyle.WideFormation:
                default:
                    camTarget = focusCenter + new Vector3(0f, eyeShift * 0.4f, 0f);
                    camPos = focusCenter + new Vector3(Mathf.Sin(p * Mathf.PI * 2f) * 0.26f, 0.34f + eyeShift * 0.4f, dist);
                    fov = 31f;
                    rollDeg = 0f;
                    break;
            }

            if (beatPunchFovDeg > 1e-4f)
            {
                fov = Mathf.Clamp(fov - Mathf.Clamp(beatPunchFovDeg, 0f, 3.5f), 18f, 45f);
            }
        }

        public static void ComputeOneTakeContinuousPose(
            float beatFloat,
            Vector3 focusCenter,
            float distanceMeters,
            float maxRollDeg,
            bool dofBokehEnabled,
            out Vector3 camPos,
            out Vector3 camTarget,
            out float fov,
            out float rollDeg,
            out float? dofStart,
            out float? dofEnd,
            out float? dofMaxRadius,
            float eyeLevelOffsetMeters = 0f,
            float beatPunchFovDeg = 0f)
        {
            float dist = Mathf.Clamp(distanceMeters, 2.2f, 12f);
            float eyeShift = Mathf.Clamp(eyeLevelOffsetMeters, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters);
            float theta16 = Mathf.Max(0f, beatFloat) * (Mathf.PI * 2f / 16f);

            float yaw = 0.38f * Mathf.Sin(theta16);
            float orbitDist = dist * (0.92f - 0.13f * Mathf.Cos(theta16 * 2f));
            float camY = focusCenter.y + 0.06f + eyeShift * 0.45f + 0.18f * Mathf.Sin(theta16);

            camPos = new Vector3(
                focusCenter.x + Mathf.Sin(yaw) * orbitDist,
                camY,
                focusCenter.z + Mathf.Cos(yaw) * orbitDist);
            camTarget = focusCenter + new Vector3(Mathf.Sin(theta16) * 0.06f, -0.02f + eyeShift * 0.45f, 0f);
            fov = Mathf.Lerp(29.2f, 27.2f, 0.5f + 0.5f * Mathf.Cos(theta16 * 2f));
            if (beatPunchFovDeg > 1e-4f)
            {
                fov = Mathf.Clamp(fov - Mathf.Clamp(beatPunchFovDeg, 0f, 3.5f), 18f, 45f);
            }
            rollDeg = Mathf.Sin(theta16) * maxRollDeg * 0.78f;

            if (dofBokehEnabled)
            {
                dofStart = 2.50f;
                dofEnd = 6.80f;
                dofMaxRadius = 0.80f;
            }
            else
            {
                dofStart = null;
                dofEnd = null;
                dofMaxRadius = null;
            }
        }

        public void CancelExport()
        {
            if (_exportCts != null && !_exportCts.IsCancellationRequested)
            {
                _exportCts.Cancel();
            }
            _encoder?.CancelActiveProcess();
        }

        public async Task<MvExportProgress> ExportMusicVideoAsync(
            string outputMp4Path,
            int width = 1280,
            int height = 720,
            float fps = 30f,
            float durationSeconds = 6f,
            Action<MvExportProgress> onProgress = null,
            Func<int, int, byte[]> customFrameCapture = null,
            CancellationToken ct = default)
        {
            var progress = new MvExportProgress { OutputPath = outputMp4Path ?? string.Empty };
            if (_disposed || _isExporting)
            {
                progress.ErrorMessage = "MV export is already running or service disposed.";
                return progress;
            }

            if (string.IsNullOrWhiteSpace(outputMp4Path) ||
                !string.Equals(Path.GetExtension(outputMp4Path), ".mp4", StringComparison.OrdinalIgnoreCase) ||
                outputMp4Path.Contains("..", StringComparison.Ordinal))
            {
                progress.ErrorMessage = "Invalid .mp4 output path.";
                _lastExportProgress = progress;
                return progress;
            }

            int w = Mathf.Clamp(width, 16, 3840) & ~1;
            int h = Mathf.Clamp(height, 16, 2160) & ~1;
            float safeFps = Mathf.Clamp(fps, 12f, 60f);
            float safeDur = Mathf.Clamp(durationSeconds, 0.2f, 180f);
            int totalFrames = Math.Max(1, Mathf.RoundToInt(safeDur * safeFps));

            _exportCts?.Dispose();
            _exportCts = ct.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                : new CancellationTokenSource();
            CancellationToken token = _exportCts.Token;

            _isExporting = true;
            progress.IsExporting = true;
            progress.TotalFrames = totalFrames;
            progress.StageLabel = "Preparing audio & stage...";
            _lastExportProgress = progress;
            onProgress?.Invoke(progress);

            bool wasDirectorActive = _isDirectorActive;
            bool enteredTempDance = false;
            string tempWavPath = null;
            try
            {
                _soundscapeMixer?.SetExternalPause(true);

                GroupDanceDirector groupDir = ResolveGroupDirector();
                bool groupActive = groupDir != null && groupDir.IsGroupDanceActive;
                if (!groupActive && _danceController != null && !_danceController.IsDanceActive)
                {
                    _danceController.EnterDanceMode(autoPlayMusic: false);
                    enteredTempDance = true;
                }

                _isDirectorActive = true;
                _lastShotStep = -1;

                float bpm = ResolveActiveBpm();
                tempWavPath = Path.Combine(Path.GetTempPath(), $"miyuki_mv_audio_{Guid.NewGuid():N}.wav");
                if (!TryExportActiveTrackWavSlice(tempWavPath, safeDur))
                {
                    tempWavPath = null;
                }

                progress.StageLabel = "Rendering & encoding MP4...";
                onProgress?.Invoke(progress);

                bool ok = await _encoder.EncodeRgb24StreamAsync(
                    outputMp4Path,
                    w,
                    h,
                    safeFps,
                    tempWavPath,
                    (frameIdx, frameCt) =>
                    {
                        float t = frameIdx / safeFps;
                        GroupDanceDirector activeGroup = ResolveGroupDirector();
                        if (activeGroup != null && activeGroup.IsGroupDanceActive)
                        {
                            activeGroup.StepGroupDanceAtTime(t, 1f / safeFps);
                        }
                        else if (_danceController != null)
                        {
                            _danceController.EvaluateDanceFrameAtTime(t);
                        }

                        EvaluateShotAtTime(t, bpm, immediate: true);

                        if (customFrameCapture != null)
                        {
                            return customFrameCapture(w, h);
                        }
                        return _bridge != null
                            ? _bridge.CaptureCleanRenderTextureRgb24(w, h)
                            : new byte[w * h * 3];
                    },
                    totalFrames,
                    (done, total) =>
                    {
                        progress.CurrentFrame = done;
                        progress.TotalFrames = total;
                        progress.StageLabel = $"Encoding frame {done}/{total}";
                        onProgress?.Invoke(progress);
                    },
                    token);

                progress.Succeeded = ok && !token.IsCancellationRequested;
                progress.StageLabel = progress.Succeeded ? "Export complete." : (token.IsCancellationRequested ? "Export cancelled." : "Export failed.");
                if (!progress.Succeeded && string.IsNullOrEmpty(progress.ErrorMessage))
                {
                    progress.ErrorMessage = progress.StageLabel;
                }
                return progress;
            }
            catch (OperationCanceledException)
            {
                progress.Succeeded = false;
                progress.StageLabel = "Export cancelled.";
                progress.ErrorMessage = "Export cancelled.";
                return progress;
            }
            finally
            {
                _isExporting = false;
                progress.IsExporting = false;
                _lastExportProgress = progress;

                if (enteredTempDance && _danceController != null && _danceController.IsDanceActive)
                {
                    _danceController.ExitDanceMode();
                }
                if (!wasDirectorActive)
                {
                    StopDirector();
                }
                _soundscapeMixer?.SetExternalPause(false);

                if (!string.IsNullOrEmpty(tempWavPath) && File.Exists(tempWavPath))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(tempWavPath));
                }
                onProgress?.Invoke(progress);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnsubscribeDanceEvents();
            CancelExport();
            _exportCts?.Dispose();
            _exportCts = null;
            if (_isDirectorActive)
            {
                _isDirectorActive = false;
                _cameraDirector?.ClearExternalCameraOverride();
            }
            if (_ownsEncoder) _encoder?.Dispose();
        }

        private void EnsureDanceSubscriptions()
        {
            if (!_subscribedDanceController && _danceController != null)
            {
                _danceController.OnDanceModeChanged += HandleAnyDanceModeChanged;
                _subscribedDanceController = true;
            }
            if (!_subscribedGroupDirector && _groupDirector != null)
            {
                _groupDirector.OnGroupDanceStateChanged += HandleAnyDanceModeChanged;
                _subscribedGroupDirector = true;
            }
        }

        private void UnsubscribeDanceEvents()
        {
            if (_subscribedDanceController && _danceController != null)
            {
                _danceController.OnDanceModeChanged -= HandleAnyDanceModeChanged;
                _subscribedDanceController = false;
            }
            if (_subscribedGroupDirector && _groupDirector != null)
            {
                _groupDirector.OnGroupDanceStateChanged -= HandleAnyDanceModeChanged;
                _subscribedGroupDirector = false;
            }
        }

        private void HandleAnyDanceModeChanged(bool active)
        {
            if (active || _disposed || !_isDirectorActive || _isExporting) return;
            bool soloActive = _danceController != null && _danceController.IsDanceActive;
            bool groupActive = _groupDirector != null && _groupDirector.IsGroupDanceActive;
            if (!soloActive && !groupActive)
            {
                StopDirector();
            }
        }

        private GroupDanceDirector ResolveGroupDirector()
        {
            if (_groupDirector == null && _bridge != null)
            {
                _groupDirector = _bridge.GetComponent<GroupDanceDirector>()
                    ?? UnityEngine.Object.FindAnyObjectByType<GroupDanceDirector>();
            }
            EnsureDanceSubscriptions();
            return _groupDirector;
        }

        private void EvaluateShotAtCurrentClock(bool immediate)
        {
            GroupDanceDirector groupDir = ResolveGroupDirector();
            if (groupDir != null && groupDir.IsGroupDanceActive)
            {
                EvaluateShotAtTime(groupDir.MasterElapsedSeconds, groupDir.EffectiveBpm, immediate);
                return;
            }
            if (_danceController != null && _danceController.IsDanceActive)
            {
                EvaluateShotAtBeat(_danceController.CurrentBeatFloat, immediate);
                return;
            }
            float bpm = ResolveActiveBpm();
            float elapsed = _danceController != null ? _danceController.TrackElapsedSeconds : Time.time;
            EvaluateShotAtTime(elapsed, bpm, immediate);
        }

        private float ResolveActiveBpm()
        {
            GroupDanceDirector groupDir = ResolveGroupDirector();
            if (groupDir != null && groupDir.IsGroupDanceActive)
            {
                return groupDir.EffectiveBpm;
            }
            if (_danceController != null)
            {
                return _danceController.EffectiveBpm;
            }
            if (_soundscapeMixer != null && _soundscapeMixer.EstimatedBpm > 10f)
            {
                return _soundscapeMixer.EstimatedBpm;
            }
            return 120f;
        }

        private bool IsDancerFacingAwayFromFrontCamera()
        {
            if (_bridge == null) return false;
            Transform lHip = _bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform rHip = _bridge.GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg);
            if (lHip != null && rHip != null)
            {
                Vector3 right = rHip.position - lHip.position;
                right.y = 0f;
                if (right.sqrMagnitude > 1e-5f)
                {
                    Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;
                    return fwd.z < -0.25f;
                }
            }
            return false;
        }

        private void ResolveFramingAnchors(out Vector3 focusCenter, out float distMeters, out Vector3? soloistPelvis)
        {
            GroupDanceDirector groupDir = ResolveGroupDirector();
            if (groupDir != null && groupDir.IsGroupDanceActive && _cameraDirector != null && _cameraDirector.HasGroupDanceOverride)
            {
                focusCenter = _cameraDirector.GroupLookCenter;
                distMeters = Mathf.Max(3.4f, _cameraDirector.GroupDistanceMeters);
                soloistPelvis = _cameraDirector.GroupSoloistPelvisWorld
                    ?? (_bridge != null ? _bridge.GetHipsWorldPosition() : (focusCenter + new Vector3(0f, 0.24f, 0f)));
                return;
            }

            Vector3 hips = _bridge != null ? _bridge.GetHipsWorldPosition() : new Vector3(0f, 0.92f, 0f);
            focusCenter = new Vector3(Mathf.Clamp(hips.x * 0.45f, -0.40f, 0.40f), 0.84f, Mathf.Clamp(hips.z * 0.25f, -0.30f, 0.30f));
            distMeters = 4.35f;
            soloistPelvis = hips;
        }

        private void TriggerConcertSparkleBurst()
        {
            MiyukiEnvironmentDirector env = _bridge?.EnvironmentDirector;
            if (env == null) return;
            ParticleSystem stars = env.GetEmitter(WeatherPreset.ShootingStars);
            if (stars != null && stars.gameObject.activeInHierarchy)
            {
                stars.Emit(12);
                return;
            }
            ParticleSystem fireworks = env.GetEmitter(WeatherPreset.Fireworks);
            if (fireworks != null && fireworks.gameObject.activeInHierarchy)
            {
                fireworks.Emit(12);
            }
        }

        private bool TryExportActiveTrackWavSlice(string wavPath, float durationSec)
        {
            if (_soundscapeMixer == null) return false;
            SoundscapeTrackInfo track = _soundscapeMixer.ActiveTrack;
            if (track != null && !string.IsNullOrEmpty(track.FilePath) &&
                string.Equals(Path.GetExtension(track.FilePath), ".wav", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(track.FilePath))
            {
                try
                {
                    File.Copy(track.FilePath, wavPath, overwrite: true);
                    return true;
                }
                catch (IOException)
                {
                    // Fall through to AudioClip.GetData extraction
                }
            }

            AudioClip clip = _soundscapeMixer.MusicAudioSource?.clip;
            if (clip == null && track != null)
            {
                clip = _soundscapeMixer.EnsureTrackClipLoaded(track.Id);
            }
            if (clip == null || clip.samples <= 0 || clip.channels <= 0 || clip.frequency <= 0)
            {
                return false;
            }

            try
            {
                int channels = Math.Min(2, clip.channels);
                int sampleRate = clip.frequency;
                int targetFrames = Math.Min(clip.samples, Math.Max(1, Mathf.RoundToInt(durationSec * sampleRate)));
                float[] data = new float[targetFrames * clip.channels];
                if (!clip.GetData(data, 0)) return false;

                WritePcm16Wav(wavPath, data, clip.channels, channels, targetFrames, sampleRate);
                return File.Exists(wavPath);
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidOperationException)
            {
                return false;
            }
        }

        private static void WritePcm16Wav(string path, float[] src, int srcChannels, int outChannels, int frames, int sampleRate)
        {
            int dataBytes = frames * outChannels * 2;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)outChannels);
                bw.Write(sampleRate);
                bw.Write(sampleRate * outChannels * 2);
                bw.Write((short)(outChannels * 2));
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);

                for (int i = 0; i < frames; i++)
                {
                    for (int c = 0; c < outChannels; c++)
                    {
                        float s = Mathf.Clamp(src[i * srcChannels + Math.Min(c, srcChannels - 1)], -1f, 1f);
                        short pcm = (short)Mathf.RoundToInt(s * 32767f);
                        bw.Write(pcm);
                    }
                }
            }
        }
    }
}
