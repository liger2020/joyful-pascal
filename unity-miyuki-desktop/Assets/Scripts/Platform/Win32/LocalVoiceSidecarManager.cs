using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Networking;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Diagnostics;
using Debug = UnityEngine.Debug;
#endif

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// On-demand lifecycle manager for local loopback Kokoro (EN) and VOICEVOX (JA) sidecar servers.
    /// Only runs the active language engine, binds spawned child processes to a Windows Job Object
    /// (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000) in standalone Windows builds, and uses
    /// non-blocking UnityWebRequest polling with redirectLimit = 0.
    /// </summary>
    public sealed class LocalVoiceSidecarManager : ICompanionModule, IVoiceSidecarManager
    {
        public const uint JobObjectLimitKillOnJobClose = 0x2000u;
        public const string KokoroTokenEnvVar = "MIYUKI_KOKORO_TOKEN";
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const int JobObjectExtendedLimitInfoClass = 9;
        private const int HealthProbeTimeoutSeconds = 2;
        private const float InitialRetryDelaySeconds = 0.35f;
        private const float MaxRetryDelaySeconds = 1.50f;
        private const float KokoroStartupTimeoutSeconds = 45f;
        private const float VoiceVoxStartupTimeoutSeconds = 90f;
#endif

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectBasicLimitInformation
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectExtendedLimitInformation
        {
            public JobObjectBasicLimitInformation BasicLimitInformation;
            public IoCounters IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        private CompanionEventBus _eventBus;
        private bool _initialized;
        private bool _disposed;

        private VoiceLanguage _activeLanguage = VoiceLanguage.English;
        private VoiceEngineStatus _activeStatus = VoiceEngineStatus.Stopped;
        private string _activeStatusDetail = "Voice sidecar stopped.";
        private bool _autoManageEnabled = true;

        private string _kokoroUrl = DesktopSettingsDto.DefaultNeuralTtsUrl;
        private string _voiceVoxUrl = DesktopSettingsDto.DefaultVoiceVoxUrl;
        private string _voiceEnginesRoot;
        private Uri _activeHealthUri;
        private long _probeGeneration;
        private string _kokoroSessionToken = string.Empty;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private string _activeLoopbackHost = "127.0.0.1";
        private int _activePort = 5002;
        private bool _spawnAttempted;
        private float _retryDelaySeconds = InitialRetryDelaySeconds;
        private float _retryCountdown;
        private float _startupElapsed;
        private float _startupTimeoutSeconds = KokoroStartupTimeoutSeconds;

        private UnityWebRequest _probeRequest;
        private UnityWebRequestAsyncOperation _probeOp;
        private long _probeRequestGeneration;
        private Process _childProcess;
        private IntPtr _jobHandle = IntPtr.Zero;

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(
            IntPtr hJob,
            int jobObjectInfoClass,
            ref JobObjectExtendedLimitInformation lpJobObjectInfo,
            uint cbJobObjectInfoLength);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);
#else
        private readonly Func<Uri, VoiceEngineStatus?> _probeOverrideForTests;
#endif

        public string ModuleId => nameof(LocalVoiceSidecarManager);
        public VoiceEngineStatus ActiveStatus => _activeStatus;
        public VoiceLanguage ActiveLanguage => _activeLanguage;
        public string ActiveStatusDetail => _activeStatusDetail;
        public bool AutoManageEnabled => _autoManageEnabled;
        public string ActiveKokoroAuthToken => _kokoroSessionToken;
        public string ActiveHealthUri => _activeHealthUri != null ? _activeHealthUri.AbsoluteUri : string.Empty;
        public long ProbeGeneration => _probeGeneration;

        public static string GenerateSessionTokenHex()
        {
            byte[] tokenBytes = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(tokenBytes);
            }
            var sb = new StringBuilder(32);
            for (int i = 0; i < tokenBytes.Length; i++)
            {
                sb.Append(tokenBytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public LocalVoiceSidecarManager()
        {
            _voiceEnginesRoot = NormalizeVoiceEnginesRoot(null);
        }

#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
        public LocalVoiceSidecarManager(Func<Uri, VoiceEngineStatus?> probeOverrideForTests)
            : this()
        {
            _probeOverrideForTests = probeOverrideForTests;
        }
#endif

        /// <summary>
        /// Returns the verified native struct size of JOBOBJECT_EXTENDED_LIMIT_INFORMATION (144 bytes on x64).
        /// </summary>
        public static int GetJobObjectExtendedLimitInfoStructSize()
        {
            return Marshal.SizeOf<JobObjectExtendedLimitInformation>();
        }

        /// <summary>
        /// Returns the default install directory (%LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\voice_engines).
        /// </summary>
        public static string GetDefaultVoiceEnginesRoot()
        {
            return Path.Combine(CompanionStoragePaths.GetDefaultStorageDirectory(), "voice_engines");
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            _eventBus = context.EventBus;
            _initialized = true;

            if (_autoManageEnabled)
            {
                EnsureActiveEngineRunning();
            }
        }

        public void Configure(
            VoiceLanguage language,
            bool autoManage,
            string kokoroUrl,
            string voiceVoxUrl,
            string voiceEnginesRoot = null)
        {
            if (_disposed) return;

            string safeKokoro = string.IsNullOrWhiteSpace(kokoroUrl)
                ? DesktopSettingsDto.DefaultNeuralTtsUrl
                : kokoroUrl.Trim();
            string safeVoiceVox = string.IsNullOrWhiteSpace(voiceVoxUrl)
                ? DesktopSettingsDto.DefaultVoiceVoxUrl
                : voiceVoxUrl.Trim();
            string safeRoot = NormalizeVoiceEnginesRoot(voiceEnginesRoot);

            bool languageChanged = _activeLanguage != language;
            bool endpointChanged = !string.Equals(_kokoroUrl, safeKokoro, StringComparison.Ordinal) ||
                                   !string.Equals(_voiceVoxUrl, safeVoiceVox, StringComparison.Ordinal) ||
                                   !string.Equals(_voiceEnginesRoot, safeRoot, StringComparison.Ordinal);

            _activeLanguage = language;
            _autoManageEnabled = autoManage;
            _kokoroUrl = safeKokoro;
            _voiceVoxUrl = safeVoiceVox;
            _voiceEnginesRoot = safeRoot;

            if (!_autoManageEnabled)
            {
                ShutdownEngines();
                return;
            }

            if (languageChanged || endpointChanged)
            {
                _probeGeneration++;
                AbortPendingProbe();
                StopActiveSidecarProcess();
                ResetProbeState();
                _activeHealthUri = null;
                SetStatus(VoiceEngineStatus.Stopped, "Switching local voice engine...");
            }

            if (_initialized)
            {
                EnsureActiveEngineRunning();
            }
        }

        public void EnsureActiveEngineRunning()
        {
            if (_disposed) return;

            if (!_autoManageEnabled)
            {
                SetStatus(VoiceEngineStatus.Stopped, "Voice engine auto-management disabled.");
                return;
            }

            string rawTargetUrl = _activeLanguage == VoiceLanguage.Japanese ? _voiceVoxUrl : _kokoroUrl;
            if (!TryResolveLoopbackHealthTarget(rawTargetUrl, _activeLanguage, out Uri healthUri, out string host, out int port, out string urlErr))
            {
                _probeGeneration++;
                AbortPendingProbe();
                StopActiveSidecarProcess();
                ResetProbeState();
                _activeHealthUri = null;
                SetStatus(VoiceEngineStatus.Unavailable, $"Rejected non-loopback voice engine URL: {urlErr}");
                return;
            }

            bool sameActiveTarget =
                _activeHealthUri != null &&
                string.Equals(_activeHealthUri.AbsoluteUri, healthUri.AbsoluteUri, StringComparison.Ordinal);

            if ((_activeStatus == VoiceEngineStatus.Ready || _activeStatus == VoiceEngineStatus.Starting) &&
                sameActiveTarget)
            {
                if (IsChildProcessAliveOrExternal())
                {
                    return;
                }

                StopActiveSidecarProcess();
            }

            _activeHealthUri = healthUri;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            _activeLoopbackHost = host;
            _activePort = port;
            _startupTimeoutSeconds = _activeLanguage == VoiceLanguage.Japanese
                ? VoiceVoxStartupTimeoutSeconds
                : KokoroStartupTimeoutSeconds;

            if (_probeRequest != null && _probeRequestGeneration == _probeGeneration)
            {
                return;
            }

            _probeGeneration++;
            _spawnAttempted = false;
            _startupElapsed = 0f;
            _retryDelaySeconds = InitialRetryDelaySeconds;
            _retryCountdown = 0f;
            SetStatus(VoiceEngineStatus.Starting, $"Checking local {GetLanguageEngineDisplayName(_activeLanguage)} engine...");
            BeginHealthProbe();
#else
            _ = host;
            _ = port;
            if (_probeOverrideForTests != null)
            {
                long expectedGen = _probeGeneration;
                VoiceEngineStatus? simulatedStatus = _probeOverrideForTests(healthUri);
                if (expectedGen == _probeGeneration && simulatedStatus.HasValue)
                {
                    SetStatus(simulatedStatus.Value, $"Probe resolved {simulatedStatus.Value} for {healthUri.AbsoluteUri}.");
                }
                return;
            }

            SetStatus(
                VoiceEngineStatus.FallbackSapi,
                "Voice sidecar auto-launch is disabled in Unity Editor; using Windows SAPI fallback.");
#endif
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _disposed) return;
            float dt = Math.Max(0f, deltaTime);

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (_childProcess != null && _childProcess.HasExited && _activeStatus == VoiceEngineStatus.Ready)
            {
                int code = _childProcess.ExitCode;
                StopActiveSidecarProcess();
                SetStatus(VoiceEngineStatus.FallbackSapi, $"{GetLanguageEngineDisplayName(_activeLanguage)} exited (code {code}); using Windows SAPI fallback.");
                return;
            }

            if (_probeRequest != null)
            {
                PollHealthProbe();
                return;
            }

            if (_activeStatus == VoiceEngineStatus.Starting && _autoManageEnabled)
            {
                _startupElapsed += dt;
                if (_startupElapsed >= _startupTimeoutSeconds)
                {
                    StopActiveSidecarProcess();
                    SetStatus(
                        VoiceEngineStatus.FallbackSapi,
                        $"{GetLanguageEngineDisplayName(_activeLanguage)} startup timed out; using Windows SAPI fallback.");
                    return;
                }

                _retryCountdown -= dt;
                if (_retryCountdown <= 0f)
                {
                    BeginHealthProbe();
                }
            }
#else
            _ = dt;
#endif
        }

        public void ShutdownEngines()
        {
            _probeGeneration++;
            AbortPendingProbe();
            StopActiveSidecarProcess();
            ResetProbeState();
            _activeHealthUri = null;
            SetStatus(VoiceEngineStatus.Stopped, "Voice sidecar stopped.");
        }

        private static string NormalizeVoiceEnginesRoot(string voiceEnginesRoot)
        {
            string raw = string.IsNullOrWhiteSpace(voiceEnginesRoot)
                ? GetDefaultVoiceEnginesRoot()
                : voiceEnginesRoot.Trim();
            try
            {
                return Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException)
            {
                return raw.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        public static bool TryValidateContainedSidecarPath(
            string rootDir,
            string candidatePath,
            bool expectDirectory,
            out string canonicalPath,
            out string error)
        {
            return TryValidateContainedSidecarPath(
                rootDir,
                candidatePath,
                expectDirectory,
                requiredExtension: null,
                out canonicalPath,
                out error);
        }

        public static bool TryValidateContainedSidecarPath(
            string rootDir,
            string candidatePath,
            bool expectDirectory,
            string requiredExtension,
            out string canonicalPath,
            out string error)
        {
            canonicalPath = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(rootDir) || ContainsUnsafePathChars(rootDir))
            {
                error = "Voice engines root directory is invalid.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(candidatePath))
            {
                error = "Sidecar path is empty.";
                return false;
            }

            string trimmedCandidate = candidatePath.Trim();
            if (ContainsUnsafePathChars(trimmedCandidate) || trimmedCandidate.Contains("..", StringComparison.Ordinal))
            {
                error = "Sidecar path contains disallowed characters or '..' traversal.";
                return false;
            }

            string trimmedRoot = rootDir.Trim();
            if (trimmedRoot.Contains("..", StringComparison.Ordinal))
            {
                error = "Voice engines root contains disallowed '..' traversal.";
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(trimmedRoot) || PathSecurityHelper.IsUncOrDevicePath(trimmedCandidate))
            {
                error = "UNC and device paths are blocked for voice sidecars.";
                return false;
            }

            bool candidateFullyQualified = Path.IsPathFullyQualified(trimmedCandidate);
            if (!candidateFullyQualified && Path.IsPathRooted(trimmedCandidate))
            {
                error = "Drive-relative or root-relative sidecar paths are blocked.";
                return false;
            }

            if (HasUnsafeSidecarColonOrTrailingDot(trimmedRoot, allowDrivePrefix: true) ||
                HasUnsafeSidecarColonOrTrailingDot(trimmedCandidate, allowDrivePrefix: candidateFullyQualified))
            {
                error = "Sidecar path contains disallowed NTFS alternate data stream colon or trailing dot.";
                return false;
            }

            string canonicalRoot;
            try
            {
                canonicalRoot = Path.GetFullPath(trimmedRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string combined = candidateFullyQualified
                    ? trimmedCandidate
                    : Path.Combine(canonicalRoot, trimmedCandidate);
                canonicalPath = Path.GetFullPath(combined).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex)
            {
                error = $"Invalid sidecar path: {ex.Message}";
                return false;
            }

            if (ContainsUnsafePathChars(canonicalPath))
            {
                error = "Resolved sidecar path contains disallowed control or quote characters.";
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(canonicalRoot) || PathSecurityHelper.IsUncOrDevicePath(canonicalPath))
            {
                error = "Resolved sidecar path cannot be a UNC or device path.";
                return false;
            }

            if (PathSecurityHelper.HasReparsePointInPath(canonicalRoot) || PathSecurityHelper.HasReparsePointInPath(canonicalPath))
            {
                error = "Symbolic links and NTFS junctions are blocked for voice sidecars.";
                return false;
            }

            string rootPrefix = canonicalRoot + Path.DirectorySeparatorChar;
            bool insideRoot = canonicalPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
                              (expectDirectory && string.Equals(canonicalPath, canonicalRoot, StringComparison.OrdinalIgnoreCase));
            if (!insideRoot)
            {
                error = "Sidecar path escapes allowed voice_engines directory.";
                return false;
            }

            if (expectDirectory)
            {
                if (!Directory.Exists(canonicalPath))
                {
                    error = "Sidecar directory does not exist.";
                    return false;
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(requiredExtension))
                {
                    string ext = Path.GetExtension(canonicalPath);
                    if (!string.Equals(ext, requiredExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Sidecar file extension '{ext}' is not allowed (expected '{requiredExtension}').";
                        return false;
                    }
                }
                if (!File.Exists(canonicalPath))
                {
                    error = "Sidecar executable or script does not exist.";
                    return false;
                }
            }

            return true;
        }

        private static bool ContainsUnsafePathChars(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            for (int i = 0; i < path.Length; i++)
            {
                char ch = path[i];
                if (ch == '"' || ch == '\n' || ch == '\r' || char.IsControl(ch))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool TryResolveSidecarLaunchSpec(
            string rootDir,
            VoiceLanguage language,
            string loopbackHost,
            int port,
            out string exePath,
            out IReadOnlyList<string> argumentList,
            out string workingDir,
            out string error)
        {
            exePath = string.Empty;
            argumentList = Array.Empty<string>();
            workingDir = rootDir;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(rootDir) ||
                ContainsUnsafePathChars(rootDir) ||
                rootDir.Contains("..", StringComparison.Ordinal))
            {
                error = "Voice engines root directory is invalid.";
                return false;
            }

            string canonicalRoot;
            try
            {
                canonicalRoot = Path.GetFullPath(rootDir.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex)
            {
                error = $"Invalid voice engines root: {ex.Message}";
                return false;
            }

            if (!string.Equals(loopbackHost, "127.0.0.1", StringComparison.Ordinal) &&
                !string.Equals(loopbackHost, "::1", StringComparison.Ordinal))
            {
                error = "Invalid loopback bind host for voice sidecar.";
                return false;
            }
            if (port < 1 || port > 65535)
            {
                error = "Invalid port for voice sidecar.";
                return false;
            }

            string portStr = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Dictionary<string, object> manifest = TryReadEngineManifest(canonicalRoot);

            if (language == VoiceLanguage.Japanese)
            {
                string manifestVvExe = ReadManifestString(manifest, "voiceVoxExe");
                string vvExe;
                if (!string.IsNullOrEmpty(manifestVvExe))
                {
                    if (!TryValidateContainedSidecarPath(canonicalRoot, manifestVvExe, expectDirectory: false, requiredExtension: ".exe", out vvExe, out error))
                    {
                        return false;
                    }
                }
                else
                {
                    string candidateA = Path.Combine(canonicalRoot, "voicevox", "windows-cpu", "run.exe");
                    string candidateB = Path.Combine(canonicalRoot, "voicevox", "run.exe");
                    string chosen = File.Exists(candidateA) ? candidateA : candidateB;
                    if (!TryValidateContainedSidecarPath(canonicalRoot, chosen, expectDirectory: false, requiredExtension: ".exe", out vvExe, out _))
                    {
                        error = "VOICEVOX Engine (run.exe) is not installed.";
                        return false;
                    }
                }

                exePath = vvExe;
                workingDir = Path.GetDirectoryName(vvExe) ?? canonicalRoot;
                argumentList = new[] { "--host", loopbackHost, "--port", portStr };
                return true;
            }

            string manifestPyExe = ReadManifestString(manifest, "kokoroPythonExe");
            string manifestScript = ReadManifestString(manifest, "kokoroServerScript");
            string manifestModels = ReadManifestString(manifest, "kokoroModelsDir");

            string pyExe;
            if (!string.IsNullOrEmpty(manifestPyExe))
            {
                if (!TryValidateContainedSidecarPath(canonicalRoot, manifestPyExe, expectDirectory: false, requiredExtension: ".exe", out pyExe, out error))
                {
                    return false;
                }
            }
            else if (!TryValidateContainedSidecarPath(
                canonicalRoot,
                Path.Combine(canonicalRoot, "kokoro", "venv", "Scripts", "python.exe"),
                expectDirectory: false,
                requiredExtension: ".exe",
                out pyExe,
                out _))
            {
                error = "Kokoro local voice engine is not installed.";
                return false;
            }

            string serverScript;
            if (!string.IsNullOrEmpty(manifestScript))
            {
                if (!TryValidateContainedSidecarPath(canonicalRoot, manifestScript, expectDirectory: false, requiredExtension: ".py", out serverScript, out error))
                {
                    return false;
                }
            }
            else if (!TryValidateContainedSidecarPath(
                canonicalRoot,
                Path.Combine(canonicalRoot, "kokoro", "miyuki_kokoro_server.py"),
                expectDirectory: false,
                requiredExtension: ".py",
                out serverScript,
                out _))
            {
                error = "Kokoro local voice engine is not installed.";
                return false;
            }

            string modelsDir;
            if (!string.IsNullOrEmpty(manifestModels))
            {
                if (!TryValidateContainedSidecarPath(canonicalRoot, manifestModels, expectDirectory: true, out modelsDir, out error))
                {
                    return false;
                }
            }
            else if (!TryValidateContainedSidecarPath(
                canonicalRoot,
                Path.Combine(canonicalRoot, "kokoro"),
                expectDirectory: true,
                out modelsDir,
                out _))
            {
                error = "Kokoro models directory is missing.";
                return false;
            }

            exePath = pyExe;
            workingDir = modelsDir;
            argumentList = new[] { serverScript, "--host", loopbackHost, "--port", portStr, "--models-dir", modelsDir };
            return true;
        }

        public static bool TryResolveSidecarPaths(
            string rootDir,
            VoiceLanguage language,
            string loopbackHost,
            int port,
            out string exePath,
            out string arguments,
            out string workingDir,
            out string error)
        {
            arguments = string.Empty;
            if (!TryResolveSidecarLaunchSpec(rootDir, language, loopbackHost, port, out exePath, out IReadOnlyList<string> argList, out workingDir, out error))
            {
                return false;
            }

            var formatted = new string[argList.Count];
            for (int i = 0; i < argList.Count; i++)
            {
                string a = argList[i];
                formatted[i] = a.IndexOf(' ') >= 0 ? $"\"{a}\"" : a;
            }
            arguments = string.Join(" ", formatted);
            return true;
        }

        private const long MaxEngineManifestBytes = 64L * 1024L;

        private static bool HasUnsafeSidecarColonOrTrailingDot(string path, bool allowDrivePrefix)
        {
            if (string.IsNullOrEmpty(path)) return true;
            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] == ':')
                {
                    if (!allowDrivePrefix || i != 1 || !char.IsLetter(path[0]))
                    {
                        return true;
                    }
                }
            }
            if (path.EndsWith(".", StringComparison.Ordinal)) return true;
            string[] segments = path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                if (seg.EndsWith(".", StringComparison.Ordinal) || seg.EndsWith(" ", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static Dictionary<string, object> TryReadEngineManifest(string rootDir)
        {
            string manifestPath = Path.Combine(rootDir, "engine_manifest.json");
            if (!File.Exists(manifestPath) || PathSecurityHelper.HasReparsePointInPath(manifestPath)) return null;

            try
            {
                var info = new FileInfo(manifestPath);
                if (info.Length <= 0 || info.Length > MaxEngineManifestBytes)
                {
                    UnityEngine.Debug.LogWarning($"[LocalVoiceSidecarManager] Ignoring manifest '{manifestPath}' exceeding {MaxEngineManifestBytes} byte cap.");
                    return null;
                }

                string json = File.ReadAllText(manifestPath);
                if (MiniJson.TryDeserialize(json, out object parsed, out _) &&
                    parsed is Dictionary<string, object> dict)
                {
                    return dict;
                }
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[LocalVoiceSidecarManager] Ignoring malformed manifest '{manifestPath}': {ex.Message}");
            }

            return null;
        }

        private static string ReadManifestString(Dictionary<string, object> manifest, string key)
        {
            if (manifest != null && manifest.TryGetValue(key, out object val) && val is string s)
            {
                return s.Trim();
            }
            return string.Empty;
        }

        public void Shutdown()
        {
            if (!_initialized && _activeStatus == VoiceEngineStatus.Stopped) return;
            _initialized = false;
            ShutdownEngines();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _initialized = false;
            ShutdownEngines();
        }

        internal static bool TryResolveLoopbackHealthTarget(
            string rawUrl,
            VoiceLanguage language,
            out Uri healthUri,
            out string bindHost,
            out int port,
            out string error)
        {
            healthUri = null;
            bindHost = "127.0.0.1";
            port = language == VoiceLanguage.Japanese ? 50021 : 5002;

            if (!LoopbackUrlValidator.TryValidate(rawUrl, out Uri baseUri, out error))
            {
                return false;
            }

            string authority = baseUri.GetLeftPart(UriPartial.Authority);
            string healthPath = language == VoiceLanguage.Japanese ? "/version" : "/health";
            if (!LoopbackUrlValidator.TryBuildEndpointUri(authority, healthPath, out healthUri, out error))
            {
                return false;
            }

            string uriHost = baseUri.Host;
            bindHost = (string.Equals(uriHost, "::1", StringComparison.Ordinal) ||
                        string.Equals(uriHost, "[::1]", StringComparison.Ordinal))
                ? "::1"
                : "127.0.0.1";
            port = baseUri.Port;
            return true;
        }

        private void SetStatus(VoiceEngineStatus status, string detail)
        {
            string safeDetail = detail ?? string.Empty;
            if (_activeStatus == status && string.Equals(_activeStatusDetail, safeDetail, StringComparison.Ordinal))
            {
                return;
            }

            _activeStatus = status;
            _activeStatusDetail = safeDetail;
            _eventBus?.Publish(new VoiceEngineStatusChangedEvent(_activeLanguage, _activeStatus, _activeStatusDetail));
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private void ResetProbeState()
        {
            _spawnAttempted = false;
            _startupElapsed = 0f;
            _retryDelaySeconds = InitialRetryDelaySeconds;
            _retryCountdown = 0f;
        }

        private void AbortPendingProbe()
        {
            if (_probeRequest != null)
            {
                SafeExecution.SafeAbortAndDispose(_probeRequest);
                _probeRequest = null;
                _probeOp = null;
            }
        }
        private void BeginHealthProbe()
        {
            if (_activeHealthUri == null || !LoopbackUrlValidator.IsValidLoopbackUrl(_activeHealthUri.AbsoluteUri))
            {
                SetStatus(VoiceEngineStatus.Unavailable, "Invalid loopback health probe URI.");
                return;
            }

            AbortPendingProbe();
            var req = UnityWebRequest.Get(_activeHealthUri.AbsoluteUri);
            req.redirectLimit = 0;
            req.timeout = HealthProbeTimeoutSeconds;
            if (_activeLanguage == VoiceLanguage.English && !string.IsNullOrEmpty(_kokoroSessionToken))
            {
                req.SetRequestHeader("Authorization", "Bearer " + _kokoroSessionToken);
            }
            _probeRequestGeneration = _probeGeneration;
            _probeRequest = req;
            _probeOp = req.SendWebRequest();
        }

        private void PollHealthProbe()
        {
            if (_probeOp == null || !_probeOp.isDone) return;

            long reqGeneration = _probeRequestGeneration;
            UnityWebRequest req = _probeRequest;
            _probeRequest = null;
            _probeOp = null;

            bool ok = req.result == UnityWebRequest.Result.Success &&
                      req.responseCode >= 200 &&
                      req.responseCode < 300;
            req.Dispose();

            if (reqGeneration != _probeGeneration || !_autoManageEnabled)
            {
                return;
            }

            if (ok)
            {
                _retryDelaySeconds = InitialRetryDelaySeconds;
                SetStatus(VoiceEngineStatus.Ready, $"{GetLanguageEngineDisplayName(_activeLanguage)} ready on {_activeLoopbackHost}:{_activePort}.");
                return;
            }

            if (_spawnAttempted)
            {
                if (_childProcess != null && _childProcess.HasExited)
                {
                    int code = _childProcess.ExitCode;
                    StopActiveSidecarProcess();
                    SetStatus(
                        VoiceEngineStatus.FallbackSapi,
                        $"{GetLanguageEngineDisplayName(_activeLanguage)} failed to start (exit code {code}); using Windows SAPI fallback.");
                    return;
                }

                _retryCountdown = _retryDelaySeconds;
                _retryDelaySeconds = Math.Min(MaxRetryDelaySeconds, _retryDelaySeconds * 1.45f);
                return;
            }

            _spawnAttempted = true;
            if (!TrySpawnActiveSidecar(out string spawnError))
            {
                SetStatus(VoiceEngineStatus.FallbackSapi, $"{spawnError} Using Windows SAPI fallback.");
                return;
            }

            SetStatus(VoiceEngineStatus.Starting, $"Starting {GetLanguageEngineDisplayName(_activeLanguage)} on {_activeLoopbackHost}:{_activePort}...");
            _retryCountdown = InitialRetryDelaySeconds;
        }

        private bool IsChildProcessAliveOrExternal()
        {
            return _childProcess == null || !_childProcess.HasExited;
        }

        private bool TrySpawnActiveSidecar(out string error)
        {
            error = string.Empty;
            string rootDir = string.IsNullOrWhiteSpace(_voiceEnginesRoot)
                ? GetDefaultVoiceEnginesRoot()
                : _voiceEnginesRoot;

            if (!TryResolveSidecarLaunchSpec(rootDir, _activeLanguage, _activeLoopbackHost, _activePort, out string exePath, out IReadOnlyList<string> argumentList, out string workingDir, out error))
            {
                return false;
            }

            StopActiveSidecarProcess();

            if (!EnsureJobObject(out string jobError))
            {
                Debug.LogWarning($"[LocalVoiceSidecarManager] Job Object setup warning: {jobError}");
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = workingDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                if (_activeLanguage == VoiceLanguage.English)
                {
                    // SEC-03: Pass per-session CSPRNG bearer token strictly via env var (never CLI argv).
                    _kokoroSessionToken = GenerateSessionTokenHex();
                    psi.Environment[KokoroTokenEnvVar] = _kokoroSessionToken;
                }
                else
                {
                    _kokoroSessionToken = string.Empty;
                }
                for (int i = 0; i < argumentList.Count; i++)
                {
                    psi.ArgumentList.Add(argumentList[i]);
                }

                Process started = Process.Start(psi);
                if (started == null)
                {
                    error = $"Could not start {GetLanguageEngineDisplayName(_activeLanguage)} process.";
                    return false;
                }

                _childProcess = started;
                if (_jobHandle != IntPtr.Zero)
                {
                    if (!AssignProcessToJobObject(_jobHandle, started.Handle))
                    {
                        int winErr = Marshal.GetLastWin32Error();
                        Debug.LogWarning($"[LocalVoiceSidecarManager] AssignProcessToJobObject failed (Win32 {winErr}).");
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                error = $"Failed launching {GetLanguageEngineDisplayName(_activeLanguage)}: {ex.Message}";
                StopActiveSidecarProcess();
                return false;
            }
        }

        private bool TryResolveSidecarPaths(
            string rootDir,
            VoiceLanguage language,
            out string exePath,
            out string arguments,
            out string workingDir,
            out string error)
        {
            return TryResolveSidecarPaths(
                rootDir,
                language,
                _activeLoopbackHost,
                _activePort,
                out exePath,
                out arguments,
                out workingDir,
                out error);
        }

        private bool EnsureJobObject(out string error)
        {
            error = string.Empty;
            if (_jobHandle != IntPtr.Zero) return true;

            IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                error = $"CreateJobObjectW failed (Win32 {Marshal.GetLastWin32Error()}).";
                return false;
            }

            var info = new JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new JobObjectBasicLimitInformation
                {
                    LimitFlags = JobObjectLimitKillOnJobClose
                }
            };

            uint cb = (uint)GetJobObjectExtendedLimitInfoStructSize();
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInfoClass, ref info, cb))
            {
                int winErr = Marshal.GetLastWin32Error();
                CloseHandle(job);
                error = $"SetInformationJobObject failed (Win32 {winErr}).";
                return false;
            }

            _jobHandle = job;
            return true;
        }

        private void StopActiveSidecarProcess()
        {
            _kokoroSessionToken = string.Empty;
            if (_childProcess != null)
            {
                try
                {
                    if (!_childProcess.HasExited)
                    {
                        _childProcess.Kill();
                        _childProcess.WaitForExit(1500);
                    }
                }
                catch (Exception)
                {
                    // Best-effort process cleanup
                }
                finally
                {
                    _childProcess.Dispose();
                    _childProcess = null;
                }
            }

            if (_jobHandle != IntPtr.Zero)
            {
                CloseHandle(_jobHandle);
                _jobHandle = IntPtr.Zero;
            }
        }

        private static string GetLanguageEngineDisplayName(VoiceLanguage language)
        {
            return language == VoiceLanguage.Japanese ? "VOICEVOX" : "Kokoro";
        }
#else
        private static bool IsChildProcessAliveOrExternal()
        {
            return true;
        }

        private void ResetProbeState()
        {
            // No-op in Editor / non-standalone targets.
        }

        private void AbortPendingProbe()
        {
            // No-op in Editor / non-standalone targets.
        }

        private void StopActiveSidecarProcess()
        {
            // No-op in Editor / non-standalone targets.
        }
#endif
    }
}
