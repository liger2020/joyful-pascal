using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.AI
{
    public sealed class MixamoFbxImportResult
    {
        public bool Success { get; }
        public string OutputVrmaPath { get; }
        public string ErrorMessage { get; }

        public MixamoFbxImportResult(bool success, string outputVrmaPath, string errorMessage)
        {
            Success = success;
            OutputVrmaPath = outputVrmaPath ?? string.Empty;
            ErrorMessage = errorMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// Validates Mixamo .fbx motion files, locates Blender 5.3 and tools/mocap/fbx_to_vrma.py,
    /// safely executes headless Blender retargeting without shell interpolation, and loads the
    /// resulting .vrma motion into MiyukiDanceController.
    /// </summary>
    public sealed class MixamoFbxImportService
    {
        public const long MinFbxBytes = 32L;
        public const long MaxFbxBytes = 100L * 1024L * 1024L;
        public const long MaxMocapConfigBytes = 64L * 1024L;

        private static readonly HashSet<string> AllowedPythonExecutableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "python.exe",
            "python3.exe",
            "py.exe"
        };

        private static readonly byte[] BinaryFbxMagic = Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0");

        private readonly MiyukiDanceController _danceController;

        public MixamoFbxImportService(MiyukiDanceController danceController = null)
        {
            _danceController = danceController;
        }

        public static bool ValidateFbxFile(string filePath, out string error)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                error = "FBX file path is empty.";
                return false;
            }

            if (HasControlCharsOrQuotes(filePath) || ContainsPathTraversal(filePath))
            {
                error = "FBX file path contains disallowed characters or traversal segments.";
                return false;
            }

            string canonical;
            try
            {
                canonical = Path.GetFullPath(filePath);
            }
            catch (Exception ex)
            {
                error = $"Invalid FBX path: {ex.Message}";
                return false;
            }

            if (!string.Equals(Path.GetExtension(canonical), ".fbx", StringComparison.OrdinalIgnoreCase))
            {
                error = "File must have a .fbx extension.";
                return false;
            }

            if (!File.Exists(canonical))
            {
                error = "FBX file does not exist.";
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(canonical) || PathSecurityHelper.HasReparsePointInPath(canonical))
            {
                error = "FBX file path cannot be a UNC path, symbolic link, or junction.";
                return false;
            }

            long length;
            try
            {
                length = new FileInfo(canonical).Length;
            }
            catch (Exception ex)
            {
                error = $"Unable to inspect FBX file: {ex.Message}";
                return false;
            }

            if (length < MinFbxBytes)
            {
                error = $"FBX file is too small ({length} bytes; minimum {MinFbxBytes}).";
                return false;
            }

            if (length > MaxFbxBytes)
            {
                error = $"FBX file exceeds 100 MB limit ({length} bytes).";
                return false;
            }

            try
            {
                byte[] header = new byte[Math.Min(1024, (int)length)];
                using (var fs = new FileStream(canonical, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int read = fs.Read(header, 0, header.Length);
                    if (read < BinaryFbxMagic.Length && read < 5)
                    {
                        error = "FBX header is truncated.";
                        return false;
                    }

                    if (StartsWithBytes(header, read, BinaryFbxMagic))
                    {
                        error = string.Empty;
                        return true;
                    }

                    string asciiHead = Encoding.UTF8.GetString(header, 0, read);
                    if (asciiHead.StartsWith("; FBX", StringComparison.OrdinalIgnoreCase) ||
                        asciiHead.IndexOf("FBXHeaderExtension", StringComparison.Ordinal) >= 0)
                    {
                        error = string.Empty;
                        return true;
                    }
                }

                error = "File does not contain a valid binary or ASCII FBX header.";
                return false;
            }
            catch (Exception ex)
            {
                error = $"Failed reading FBX header: {ex.Message}";
                return false;
            }
        }

        public static string FindFbxToVrmaScriptPath()
        {
            return FindTrustedToolScriptPath(trustedRootsOverride: null, "tools", "mocap", "fbx_to_vrma.py");
        }

        public static string FindFbxToVrmaScriptPath(IEnumerable<string> trustedRootsOverride)
        {
            return FindTrustedToolScriptPath(trustedRootsOverride, "tools", "mocap", "fbx_to_vrma.py");
        }

        /// <summary>
        /// SEC-01: Resolves a Python tool script strictly within anchored trusted roots
        /// (never Environment.CurrentDirectory or arbitrary ancestor walks) with strict
        /// root containment and reparse-point rejection.
        /// </summary>
        public static string FindTrustedToolScriptPath(IEnumerable<string> trustedRootsOverride, params string[] relativeSegments)
        {
            if (relativeSegments == null || relativeSegments.Length == 0) return null;
            string leaf = relativeSegments[relativeSegments.Length - 1];
            if (string.IsNullOrWhiteSpace(leaf) || !leaf.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return FindTrustedRelativeFile(trustedRootsOverride, relativeSegments);
        }

        /// <summary>
        /// SEC-01: Validates a configured Blender executable path (rooted .exe, exact basename
        /// 'blender.exe', non-UNC, no control chars/quotes/traversal, existing, zero reparse points).
        /// </summary>
        public static bool TryValidateBlenderExecutablePath(string rawPath, out string canonicalPath)
        {
            return TryValidateAllowlistedExecutablePath(rawPath, isBlender: true, out canonicalPath);
        }

        /// <summary>
        /// SEC-01: Validates a configured Python executable path (rooted .exe, allowlisted basename
        /// 'python.exe'/'python3.exe'/'py.exe', non-UNC, no control chars/quotes/traversal, existing, zero reparse points).
        /// </summary>
        public static bool TryValidatePythonExecutablePath(string rawPath, out string canonicalPath)
        {
            return TryValidateAllowlistedExecutablePath(rawPath, isBlender: false, out canonicalPath);
        }

        public static string FindConfiguredBlenderExecutable(IEnumerable<string> trustedRootsOverride = null)
        {
            string cfgPath = FindTrustedRelativeFile(trustedRootsOverride, "tools", "mocap", "mocap_config.json");
            if (string.IsNullOrEmpty(cfgPath)) return null;
            string configured = TryReadConfigValue(cfgPath, "blender_exe", "blenderExe", "blender_path");
            return TryValidateBlenderExecutablePath(configured, out string validCfgExe) ? validCfgExe : null;
        }

        public static string FindConfiguredPythonExecutable(IEnumerable<string> trustedRootsOverride = null)
        {
            string cfgPath = FindTrustedRelativeFile(trustedRootsOverride, "tools", "mocap", "mocap_config.json");
            if (string.IsNullOrEmpty(cfgPath)) return null;
            string configured = TryReadConfigValue(cfgPath, "python_exe", "pythonExe", "mocap_python");
            return TryValidatePythonExecutablePath(configured, out string validCfgExe) ? validCfgExe : null;
        }

        public static string FindBlenderExecutable(string overridePath = null)
        {
            return FindBlenderExecutable(overridePath, trustedRootsOverride: null);
        }

        public static string FindBlenderExecutable(string overridePath, IEnumerable<string> trustedRootsOverride)
        {
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                // Fail closed when caller supplies an explicit override that fails executable validation.
                return TryValidateBlenderExecutablePath(overridePath, out string validOverride)
                    ? validOverride
                    : null;
            }

            string envPath = Environment.GetEnvironmentVariable("JP_BLENDER_EXE");
            if (TryValidateBlenderExecutablePath(envPath, out string validEnv))
            {
                return validEnv;
            }

            string configured = FindConfiguredBlenderExecutable(trustedRootsOverride);
            if (!string.IsNullOrEmpty(configured))
            {
                return configured;
            }

            string[] wellKnownPaths =
            {
                @"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe",
                @"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe",
                @"C:\Program Files\Blender Foundation\Blender 4.4\blender.exe",
                @"C:\Program Files\Blender Foundation\Blender 4.3\blender.exe"
            };
            for (int i = 0; i < wellKnownPaths.Length; i++)
            {
                if (TryValidateBlenderExecutablePath(wellKnownPaths[i], out string validKnown))
                {
                    return validKnown;
                }
            }

            return null;
        }

        public static string FindDefaultVrmPath()
        {
            string streamingDir = Application.streamingAssetsPath;
            if (!string.IsNullOrWhiteSpace(streamingDir) &&
                TryResolveContainedTrustedFile(streamingDir, out string streamingVrm, "shiba_miyuki.vrm"))
            {
                return streamingVrm;
            }

            List<string> roots = GetTrustedToolRoots(trustedRootsOverride: null);
            string[][] relativeCandidates =
            {
                new[] { "Models", "shiba_miyuki.vrm" },
                new[] { "Assets", "Models", "shiba_miyuki.vrm" },
                new[] { "unity-miyuki-desktop", "Assets", "Models", "shiba_miyuki.vrm" },
                new[] { "shiba_miyuki.vrm" }
#if UNITY_EDITOR
                , new[] { "android-companion-app", "app", "src", "main", "assets", "models", "shiba_miyuki.vrm" }
#endif
            };

            for (int r = 0; r < roots.Count; r++)
            {
                for (int c = 0; c < relativeCandidates.Length; c++)
                {
                    if (TryResolveContainedTrustedFile(roots[r], out string resolved, relativeCandidates[c]))
                    {
                        return resolved;
                    }
                }
            }

            return null;
        }

        public static IReadOnlyList<string> BuildBlenderArguments(
            string blenderInputFbx,
            string outputVrma,
            string vrmPath,
            string scriptPath)
        {
            string cleanInput = ValidateSafePathArg(blenderInputFbx, nameof(blenderInputFbx), required: true);
            string cleanOutput = ValidateSafePathArg(outputVrma, nameof(outputVrma), required: true);
            string cleanScript = ValidateSafePathArg(scriptPath, nameof(scriptPath), required: true);
            string cleanVrm = ValidateSafePathArg(vrmPath, nameof(vrmPath), required: false);

            var args = new List<string>(13)
            {
                "--background",
                "--python-exit-code",
                "1",
                "--python",
                cleanScript,
                "--",
                "--input",
                cleanInput,
                "--output",
                cleanOutput
            };

            if (!string.IsNullOrEmpty(cleanVrm))
            {
                args.Add("--vrm");
                args.Add(cleanVrm);
            }

            return args;
        }

        public Task<MixamoFbxImportResult> ImportMixamoFbxAsync(string fbxPath, CancellationToken ct = default)
        {
            return ImportMixamoFbxAsync(fbxPath, null, null, ct);
        }

        public async Task<MixamoFbxImportResult> ImportMixamoFbxAsync(
            string fbxPath,
            string vrmPathOverride,
            string blenderExeOverride,
            CancellationToken ct = default)
        {
            if (!ValidateFbxFile(fbxPath, out string validationError))
            {
                return new MixamoFbxImportResult(false, string.Empty, validationError);
            }

            string scriptPath = FindFbxToVrmaScriptPath();
            if (string.IsNullOrEmpty(scriptPath))
            {
                return new MixamoFbxImportResult(false, string.Empty, "Could not locate tools/mocap/fbx_to_vrma.py.");
            }

            string blenderExe = FindBlenderExecutable(blenderExeOverride);
            if (string.IsNullOrEmpty(blenderExe))
            {
                return new MixamoFbxImportResult(false, string.Empty, "Could not locate Blender 5.3 executable (or JP_BLENDER_EXE).");
            }

            string vrmPath = !string.IsNullOrWhiteSpace(vrmPathOverride) ? Path.GetFullPath(vrmPathOverride) : FindDefaultVrmPath();
            if (string.IsNullOrEmpty(vrmPath) ||
                !File.Exists(vrmPath) ||
                PathSecurityHelper.IsUncOrDevicePath(vrmPath) ||
                PathSecurityHelper.HasReparsePointInPath(vrmPath))
            {
                return new MixamoFbxImportResult(false, string.Empty, "Could not locate shiba_miyuki.vrm for Mixamo retargeting.");
            }

            string dancesDir = _danceController != null
                ? _danceController.GetDancesFolderPath()
                : TextToDanceService.GetDefaultDancesFolderPath();
            Directory.CreateDirectory(dancesDir);

            string stem = TextToDanceService.BuildSafeSlug(Path.GetFileNameWithoutExtension(fbxPath), "mixamo_dance");
            string outputVrma = Path.GetFullPath(Path.Combine(dancesDir, stem + "_mixamo.vrma"));

            IReadOnlyList<string> args;
            try
            {
                args = BuildBlenderArguments(fbxPath, outputVrma, vrmPath, scriptPath);
            }
            catch (ArgumentException ex)
            {
                return new MixamoFbxImportResult(false, string.Empty, ex.Message);
            }

            (int exitCode, string stdErr) = await Task.Run(() => RunBlenderProcess(blenderExe, args, ct), ct);
            if (exitCode != 0 || !File.Exists(outputVrma))
            {
                string detail = string.IsNullOrWhiteSpace(stdErr) ? $"Blender exited with code {exitCode}." : stdErr.Trim();
                return new MixamoFbxImportResult(false, string.Empty, $"Mixamo retarget failed: {detail}");
            }

            if (_danceController != null)
            {
                _danceController.RefreshExternalDances();
                bool loaded = await _danceController.LoadExternalDanceFileAsync(outputVrma, enterDanceIfInactive: true);
                if (!loaded)
                {
                    return new MixamoFbxImportResult(false, outputVrma, "Converted .vrma file failed to load into MiyukiDanceController.");
                }
            }

            return new MixamoFbxImportResult(true, outputVrma, string.Empty);
        }

        private static (int ExitCode, string StdErr) RunBlenderProcess(
            string blenderExe,
            IReadOnlyList<string> args,
            CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = blenderExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            for (int i = 0; i < args.Count; i++)
            {
                psi.ArgumentList.Add(args[i]);
            }

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                {
                    return (-1, "Failed to start Blender process.");
                }

                Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> errTask = proc.StandardError.ReadToEndAsync();

                while (!proc.WaitForExit(150))
                {
                    if (ct.IsCancellationRequested)
                    {
                        try
                        {
                            proc.Kill();
                        }
                        catch (InvalidOperationException)
                        {
                            // Process exited before Kill() ran.
                        }
                        catch (System.ComponentModel.Win32Exception)
                        {
                            // Process termination denied or already tearing down.
                        }
                        ct.ThrowIfCancellationRequested();
                    }
                }

                Task.WaitAll(new Task[] { outTask, errTask }, 3000);
                string err = errTask.IsCompletedSuccessfully ? errTask.Result : string.Empty;
                if (string.IsNullOrWhiteSpace(err) && outTask.IsCompletedSuccessfully && proc.ExitCode != 0)
                {
                    err = outTask.Result;
                }
                return (proc.ExitCode, err ?? string.Empty);
            }
        }

        private static string TryReadConfigValue(string cfgPath, params string[] keys)
        {
            if (string.IsNullOrWhiteSpace(cfgPath) || keys == null || keys.Length == 0) return null;
            try
            {
                if (PathSecurityHelper.IsUncOrDevicePath(cfgPath) || PathSecurityHelper.HasReparsePointInPath(cfgPath))
                {
                    return null;
                }
                var fi = new FileInfo(cfgPath);
                if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxMocapConfigBytes)
                {
                    return null;
                }
                string json = File.ReadAllText(cfgPath, Encoding.UTF8);
                if (!MiniJson.TryDeserialize(json, out object parsed, out _) || !(parsed is IDictionary dict))
                {
                    return null;
                }

                for (int i = 0; i < keys.Length; i++)
                {
                    if (dict.Contains(keys[i]) && dict[keys[i]] != null)
                    {
                        string val = Convert.ToString(dict[keys[i]])?.Trim();
                        if (!string.IsNullOrWhiteSpace(val) && !HasControlCharsOrQuotes(val))
                        {
                            return val;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
            {
                UnityEngine.Debug.LogWarning($"[MixamoFbxImportService] Could not read mocap config '{cfgPath}': {ex.Message}");
            }
            return null;
        }

        private static bool TryValidateAllowlistedExecutablePath(string rawPath, bool isBlender, out string canonicalPath)
        {
            canonicalPath = null;
            if (string.IsNullOrWhiteSpace(rawPath)) return false;
            string trimmed = rawPath.Trim();
            if (HasControlCharsOrQuotes(trimmed) ||
                ContainsPathTraversal(trimmed) ||
                trimmed.IndexOf(';') >= 0 ||
                trimmed.IndexOf('|') >= 0 ||
                PathSecurityHelper.IsUncOrDevicePath(trimmed) ||
                !Path.IsPathFullyQualified(trimmed) ||
                HasAdsColonOrTrailingDotSegment(trimmed))
            {
                return false;
            }

            string full;
            try
            {
                full = Path.GetFullPath(trimmed);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException)
            {
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(full)) return false;
            string ext = Path.GetExtension(full);
            if (!string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string fileName = Path.GetFileName(full);
            if (isBlender)
            {
                if (!string.Equals(fileName, "blender.exe", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            else
            {
                if (!AllowedPythonExecutableNames.Contains(fileName))
                {
                    return false;
                }
            }

            if (!File.Exists(full) || PathSecurityHelper.HasReparsePointInPath(full))
            {
                return false;
            }

            canonicalPath = full;
            return true;
        }

        private static bool HasAdsColonOrTrailingDotSegment(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] == ':')
                {
                    // Allow only a Windows drive-letter colon at index 1 (e.g., C:\...)
                    if (i != 1 || !char.IsLetter(path[0]))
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

        private static string FindTrustedRelativeFile(IEnumerable<string> trustedRootsOverride, params string[] relativeSegments)
        {
            List<string> roots = GetTrustedToolRoots(trustedRootsOverride);
            for (int i = 0; i < roots.Count; i++)
            {
                if (TryResolveContainedTrustedFile(roots[i], out string resolved, relativeSegments))
                {
                    return resolved;
                }
            }
            return null;
        }

        private static bool TryResolveContainedTrustedFile(string trustedRoot, out string canonicalPath, params string[] relativeSegments)
        {
            canonicalPath = null;
            if (string.IsNullOrWhiteSpace(trustedRoot) || relativeSegments == null || relativeSegments.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < relativeSegments.Length; i++)
            {
                string seg = relativeSegments[i];
                if (string.IsNullOrWhiteSpace(seg) ||
                    HasControlCharsOrQuotes(seg) ||
                    seg.IndexOf('/') >= 0 ||
                    seg.IndexOf('\\') >= 0 ||
                    seg.IndexOf(':') >= 0 ||
                    string.Equals(seg, ".", StringComparison.Ordinal) ||
                    string.Equals(seg, "..", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            string rootFull;
            string candidate;
            try
            {
                rootFull = Path.GetFullPath(trustedRoot.Trim());
                string combined = rootFull;
                for (int i = 0; i < relativeSegments.Length; i++)
                {
                    combined = Path.Combine(combined, relativeSegments[i]);
                }
                candidate = Path.GetFullPath(combined);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException)
            {
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(rootFull) ||
                PathSecurityHelper.IsUncOrDevicePath(candidate) ||
                PathSecurityHelper.HasReparsePointInPath(rootFull))
            {
                return false;
            }

            string rootPrefix = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!File.Exists(candidate) || PathSecurityHelper.HasReparsePointInPath(candidate))
            {
                return false;
            }

            canonicalPath = candidate;
            return true;
        }

        internal static List<string> GetTrustedToolRoots(IEnumerable<string> trustedRootsOverride)
        {
            var results = new List<string>(4);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAddRoot(string c)
            {
                if (string.IsNullOrWhiteSpace(c)) return;
                try
                {
                    string full = Path.GetFullPath(c.Trim());
                    if (PathSecurityHelper.IsUncOrDevicePath(full)) return;
                    if (!Directory.Exists(full)) return;
                    if (PathSecurityHelper.HasReparsePointInPath(full)) return;
                    if (seen.Add(full))
                    {
                        results.Add(full);
                    }
                }
                catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException)
                {
                    UnityEngine.Debug.LogWarning($"[MixamoFbxImportService] Skipping invalid trusted root '{c}': {ex.Message}");
                }
            }

            if (trustedRootsOverride != null)
            {
                foreach (string r in trustedRootsOverride)
                {
                    TryAddRoot(r);
                }
                return results;
            }

            // SEC-01: Strictly anchor discovery to install/data roots; NEVER include Environment.CurrentDirectory
            // or walk arbitrary ancestor directories in standalone players.
            TryAddRoot(AppContext.BaseDirectory);
            if (!string.IsNullOrWhiteSpace(Application.dataPath))
            {
                TryAddRoot(Application.dataPath);
                TryAddRoot(Path.Combine(Application.dataPath, ".."));
#if UNITY_EDITOR
                TryAddRoot(Path.Combine(Application.dataPath, "..", ".."));
#endif
            }
            return results;
        }

        private static string ValidateSafePathArg(string path, string paramName, bool required)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                if (required) throw new ArgumentException($"{paramName} cannot be empty.", paramName);
                return string.Empty;
            }

            if (HasControlCharsOrQuotes(path))
            {
                throw new ArgumentException($"{paramName} contains disallowed quotes or control characters.", paramName);
            }

            if (ContainsPathTraversal(path))
            {
                throw new ArgumentException($"{paramName} contains path traversal segments.", paramName);
            }

            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"Invalid {paramName}: {ex.Message}", paramName, ex);
            }
        }

        private static bool HasControlCharsOrQuotes(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (ch < 32 || ch == '"' || ch == '\'')
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsPathTraversal(string value)
        {
            string[] parts = value.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.Equals(parts[i], "..", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool StartsWithBytes(byte[] buffer, int bufferLen, byte[] prefix)
        {
            if (bufferLen < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++)
            {
                if (buffer[i] != prefix[i]) return false;
            }
            return true;
        }
    }
}
