using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace JoyfulPascal.Mobile.Editor
{
    /// <summary>
    /// Headless Unity-as-a-Library (UaaL) Gradle exporter for Android ARM64 IL2CPP Vulkan URP.
    /// Invoked by scripts/export_android_unity_library.ps1 with:
    ///   -executeMethod JoyfulPascal.Mobile.Editor.AndroidLibraryExporter.ExportUnityLibrary -exportPath <dir>
    /// </summary>
    public static class AndroidLibraryExporter
    {
        public static void ExportUnityLibrary()
        {
            string exportStagingPath = ResolveArg("-exportPath");
            if (string.IsNullOrWhiteSpace(exportStagingPath))
            {
                exportStagingPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Exports", "android_gradle"));
            }

            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                Debug.LogError(
                    "[AndroidLibraryExporter] Unity Android Build Support (PlaybackEngines/AndroidPlayer) is NOT installed " +
                    "for this Unity Editor version. Install 'Android Build Support' (OpenJDK + Android SDK & NDK Tools) via Unity Hub first.");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(2);
                }
                return;
            }

            MobileSceneBuilder.BuildAndConfigureMobileProject();

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                Debug.Log("[AndroidLibraryExporter] Switching active build target to Android...");
                bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
                if (!switched)
                {
                    Debug.LogError("[AndroidLibraryExporter] Failed to switch build target to Android.");
                    if (Application.isBatchMode) EditorApplication.Exit(3);
                    return;
                }
            }

            EditorUserBuildSettings.exportAsGoogleAndroidProject = true;
            EditorUserBuildSettings.androidBuildSystem = AndroidBuildSystem.Gradle;
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.development = false;

            if (Directory.Exists(exportStagingPath))
            {
                Directory.Delete(exportStagingPath, recursive: true);
            }
            Directory.CreateDirectory(exportStagingPath);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { MobileSceneBuilder.MobileScenePath },
                locationPathName = exportStagingPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };

            Debug.Log($"[AndroidLibraryExporter] Exporting Unity 6 Android Gradle project to '{exportStagingPath}'...");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result != BuildResult.Succeeded)
            {
                Debug.LogError(
                    $"[AndroidLibraryExporter] Export FAILED ({summary.result}) with {summary.totalErrors} error(s), " +
                    $"{summary.totalWarnings} warning(s).");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
                return;
            }

            Debug.Log(
                $"[AndroidLibraryExporter] Export SUCCEEDED in {summary.totalTime.TotalSeconds:F1}s " +
                $"({summary.totalSize / (1024f * 1024f):F2} MB) -> {exportStagingPath}");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        private static string ResolveArg(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return null;
        }
    }
}
