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
            foreach (string root in EnumerateSearchRoots())
            {
                DirectoryInfo dir = new DirectoryInfo(root);
                for (int depth = 0; depth < 6 && dir != null; depth++)
                {
                    string candidate = Path.Combine(dir.FullName, "tools", "mocap", "fbx_to_vrma.py");
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                    dir = dir.Parent;
                }
            }

            return null;
        }

        public static string FindBlenderExecutable(string overridePath = null)
        {
            if (!string.IsNullOrWhiteSpace(overridePath) &&
                !HasControlCharsOrQuotes(overridePath) &&
                File.Exists(overridePath))
            {
                return Path.GetFullPath(overridePath);
            }

            string envPath = Environment.GetEnvironmentVariable("JP_BLENDER_EXE");
            if (!string.IsNullOrWhiteSpace(envPath) &&
                !HasControlCharsOrQuotes(envPath) &&
                File.Exists(envPath))
            {
                return Path.GetFullPath(envPath);
            }

            foreach (string root in EnumerateSearchRoots())
            {
                DirectoryInfo dir = new DirectoryInfo(root);
                for (int depth = 0; depth < 6 && dir != null; depth++)
                {
                    string cfgPath = Path.Combine(dir.FullName, "tools", "mocap", "mocap_config.json");
                    if (File.Exists(cfgPath))
                    {
                        string configured = TryReadBlenderPathFromConfig(cfgPath);
                        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
                        {
                            return Path.GetFullPath(configured);
                        }
                    }
                    dir = dir.Parent;
                }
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
                if (File.Exists(wellKnownPaths[i]))
                {
                    return wellKnownPaths[i];
                }
            }

            return null;
        }

        public static string FindDefaultVrmPath()
        {
            string streamingVrm = Path.Combine(Application.streamingAssetsPath ?? string.Empty, "shiba_miyuki.vrm");
            if (!string.IsNullOrWhiteSpace(streamingVrm) && File.Exists(streamingVrm))
            {
                return Path.GetFullPath(streamingVrm);
            }

            foreach (string root in EnumerateSearchRoots())
            {
                DirectoryInfo dir = new DirectoryInfo(root);
                for (int depth = 0; depth < 6 && dir != null; depth++)
                {
                    string desktopVrm = Path.Combine(dir.FullName, "unity-miyuki-desktop", "Assets", "Models", "shiba_miyuki.vrm");
                    if (File.Exists(desktopVrm))
                    {
                        return Path.GetFullPath(desktopVrm);
                    }
                    string rootVrm = Path.Combine(dir.FullName, "shiba_miyuki.vrm");
                    if (File.Exists(rootVrm))
                    {
                        return Path.GetFullPath(rootVrm);
                    }
                    string androidVrm = Path.Combine(dir.FullName, "android-companion-app", "app", "src", "main", "assets", "models", "shiba_miyuki.vrm");
                    if (File.Exists(androidVrm))
                    {
                        return Path.GetFullPath(androidVrm);
                    }
                    dir = dir.Parent;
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
            if (string.IsNullOrEmpty(vrmPath) || !File.Exists(vrmPath))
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

        private static string TryReadBlenderPathFromConfig(string cfgPath)
        {
            try
            {
                string json = File.ReadAllText(cfgPath);
                if (!MiniJson.TryDeserialize(json, out object parsed, out _) || !(parsed is IDictionary dict))
                {
                    return null;
                }

                string[] keys = { "blender_exe", "blenderExe", "blender_path" };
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
                UnityEngine.Debug.LogWarning($"[MixamoFbxImportService] Could not read Blender config '{cfgPath}': {ex.Message}");
            }
            return null;
        }

        private static List<string> EnumerateSearchRoots()
        {
            var results = new List<string>(3);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] candidates =
            {
                Environment.CurrentDirectory,
                AppContext.BaseDirectory,
                Application.dataPath
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                string c = candidates[i];
                if (string.IsNullOrWhiteSpace(c)) continue;
                try
                {
                    string full = Path.GetFullPath(c);
                    if (seen.Add(full))
                    {
                        results.Add(full);
                    }
                }
                catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException)
                {
                    UnityEngine.Debug.LogWarning($"[MixamoFbxImportService] Skipping invalid search root '{c}': {ex.Message}");
                }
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
