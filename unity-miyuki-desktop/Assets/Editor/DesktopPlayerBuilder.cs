#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Desktop.Editor
{
    /// <summary>
    /// Builds the standalone Windows x64 executable (MiyukiCompanion.exe) after populating
    /// DesktopCompanion.unity and strictly verifying transparent swapchain, InputSystem, D3D11, and MToon10 invariants.
    /// </summary>
    public static class DesktopPlayerBuilder
    {
        public const string ScenePath = "Assets/Scenes/DesktopCompanion.unity";
        public const string OutputExeRelativePath = "Builds/MiyukiDesktopCompanion/MiyukiCompanion.exe";

        [MenuItem("Miyuki Desktop/Build Windows x64 Player")]
        public static void BuildWindowsX64()
        {
            bool succeeded = false;
            try
            {
                Debug.Log("[DesktopPlayerBuilder] Populating scene before Windows x64 build...");
                if (!DesktopScenePopulator.PopulateDesktopSceneInternal())
                {
                    throw new InvalidOperationException("DesktopScenePopulator.PopulateDesktopSceneInternal failed.");
                }

                VerifyAndEnforceBuildSettings();

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string fullExePath = Path.Combine(projectRoot, OutputExeRelativePath);
                string outputDir = Path.GetDirectoryName(fullExePath);
                if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
                {
                    Directory.CreateDirectory(outputDir);
                }

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = fullExePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                Debug.Log($"[DesktopPlayerBuilder] Building Windows x64 player -> {fullExePath}");
                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary summary = report.summary;

                Debug.Log($"[DesktopPlayerBuilder] Build result={summary.result}, totalErrors={summary.totalErrors}, totalWarnings={summary.totalWarnings}, totalSize={summary.totalSize} bytes, totalTime={summary.totalTime.TotalSeconds:0.0}s");

                if (summary.result != BuildResult.Succeeded || summary.totalErrors > 0 || !File.Exists(fullExePath))
                {
                    throw new InvalidOperationException(
                        $"Windows x64 build failed: result={summary.result}, errors={summary.totalErrors}, exeExists={File.Exists(fullExePath)}");
                }

                succeeded = true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DesktopPlayerBuilder] BuildWindowsX64 failed: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
                else
                {
                    throw;
                }
            }

            if (succeeded && Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        private static void VerifyAndEnforceBuildSettings()
        {
            DesktopScenePopulator.EnforcePlayerAndGraphicsSettings();

            if (!PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64))
            {
                GraphicsDeviceType[] currentApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
                if (currentApis == null || currentApis.Length != 1 || currentApis[0] != GraphicsDeviceType.Direct3D11)
                {
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
                }
            }
            else
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            }

            PlayerSettings[] psAssets = Resources.FindObjectsOfTypeAll<PlayerSettings>();
            if (psAssets == null || psAssets.Length == 0)
            {
                throw new InvalidOperationException("Unable to load PlayerSettings asset for invariant verification.");
            }

            var psSo = new SerializedObject(psAssets[0]);
            bool flipModel = psSo.FindProperty("useFlipModelSwapchain")?.boolValue ?? true;
            bool preserveAlpha = psSo.FindProperty("preserveFramebufferAlpha")?.boolValue ?? false;
            int inputHandler = psSo.FindProperty("activeInputHandler")?.intValue ?? -1;

            if (flipModel)
            {
                throw new InvalidOperationException("Invariant #2 violated: PlayerSettings.useFlipModelSwapchain must be false.");
            }
            if (!preserveAlpha || !PlayerSettings.preserveFramebufferAlpha)
            {
                throw new InvalidOperationException("Invariant #2 violated: PlayerSettings.preserveFramebufferAlpha must be true.");
            }
            if (!PlayerSettings.runInBackground ||
                PlayerSettings.fullScreenMode != FullScreenMode.Windowed ||
                PlayerSettings.defaultScreenWidth != 460 ||
                PlayerSettings.defaultScreenHeight != 640)
            {
                throw new InvalidOperationException("Invariant #2 violated: Windowed 460x640 / runInBackground settings invalid.");
            }
            if (inputHandler != 2)
            {
                throw new InvalidOperationException($"Invariant #7 violated: activeInputHandler must be 2 (Both), found {inputHandler}.");
            }

            Shader mtoon = Shader.Find("VRM10/Universal Render Pipeline/MToon10");
            if (mtoon == null)
            {
                throw new InvalidOperationException("MToon10 URP shader could not be resolved before build.");
            }

            AssetDatabase.SaveAssets();
        }
    }
}
#endif
