<#
.SYNOPSIS
    Exports unity-miyuki-mobile as an Android ARM64 IL2CPP Vulkan Unity-as-a-Library (unityLibrary/)
    module and applies the 12-point AGP 9.0.1 + compileSdk 36 + FAIL_ON_PROJECT_REPOS patcher.

.PARAMETER PatchOnly
    Skip Unity batchmode export and only run the AGP 9.0.1 patcher against an existing unityLibrary directory.

.PARAMETER UnityExe
    Path to Unity 6000.6.11f1 Unity.exe.

.PARAMETER TargetUnityLibraryDir
    Destination directory for the patched unityLibrary module (default: android-companion-app/unityLibrary).
#>
param(
    [switch]$PatchOnly,
    [string]$UnityExe = "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe",
    [string]$PythonExe = "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe",
    [string]$TargetUnityLibraryDir = ""
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$MobileProject = Join-Path $RepoRoot "unity-miyuki-mobile"
$StagingExport = Join-Path $MobileProject "Exports\android_gradle"
if ([string]::IsNullOrWhiteSpace($TargetUnityLibraryDir)) {
    $TargetUnityLibraryDir = Join-Path $RepoRoot "android-companion-app\unityLibrary"
}
$PatcherScript = Join-Path $RepoRoot "tools\android\patch_unity_library_agp9.py"

if (-not (Test-Path $PythonExe)) {
    $PythonExe = "python"
}

if (-not $PatchOnly) {
    if (-not (Test-Path $UnityExe)) {
        Write-Error "Unity executable not found at: $UnityExe" -ErrorAction Continue
        exit 1
    }

    $EditorDir = Split-Path -Parent $UnityExe
    $AndroidPlayerDir = Join-Path $EditorDir "Data\PlaybackEngines\AndroidPlayer"
    if (-not (Test-Path $AndroidPlayerDir)) {
        Write-Error ("Unity Android Build Support is NOT installed at: $AndroidPlayerDir`n" +
            "Install 'Android Build Support' (with OpenJDK + Android SDK & NDK Tools) via Unity Hub -> Installs -> 6000.6.11f1 -> Add modules, then re-run this script.") -ErrorAction Continue
        exit 2
    }

    if (@(Get-Process Unity -ErrorAction SilentlyContinue | Where-Object { $_.Path -notmatch "WindowsApps" }).Count -ne 0) {
        Write-Error "Another Unity.exe process is currently running. Close it before exporting unityLibrary." -ErrorAction Continue
        exit 1
    }

    $UnityLog = Join-Path $env:TEMP "unity_mobile_android_export.log"
    if (Test-Path $UnityLog) { Remove-Item $UnityLog -Force }

    Write-Host "[UaaL Export] Exporting unity-miyuki-mobile -> $StagingExport (log: $UnityLog)..."
    $proc = Start-Process -FilePath $UnityExe -ArgumentList @(
        "-batchmode",
        "-projectPath", "`"$MobileProject`"",
        "-buildTarget", "Android",
        "-executeMethod", "JoyfulPascal.Mobile.Editor.AndroidLibraryExporter.ExportUnityLibrary",
        "-exportPath", "`"$StagingExport`"",
        "-quit",
        "-logFile", "`"$UnityLog`""
    ) -Wait -PassThru

    if ($proc.ExitCode -ne 0) {
        Write-Error "Unity Android library export failed with exit code $($proc.ExitCode). See $UnityLog" -ErrorAction Continue
        exit $proc.ExitCode
    }

    $ExportedLib = Join-Path $StagingExport "unityLibrary"
    if (-not (Test-Path $ExportedLib)) {
        Write-Error "Expected exported unityLibrary directory missing at: $ExportedLib" -ErrorAction Continue
        exit 1
    }

    $targetParent = Split-Path -Parent $TargetUnityLibraryDir
    if ($targetParent -and -not (Test-Path $targetParent)) {
        New-Item -ItemType Directory -Path $targetParent -Force | Out-Null
    }
    if (Test-Path $TargetUnityLibraryDir) {
        Remove-Item -Recurse -Force $TargetUnityLibraryDir
    }
    Write-Host "[UaaL Export] Copying exported unityLibrary -> $TargetUnityLibraryDir..."
    Copy-Item -Recurse -Force $ExportedLib $TargetUnityLibraryDir
}

Write-Host "[UaaL Export] Applying 12-point AGP 9.0.1 + compileSdk 36 patcher..."
& $PythonExe $PatcherScript --unity-library $TargetUnityLibraryDir --compile-sdk 36 --min-sdk 31
if ($LASTEXITCODE -ne 0) {
    Write-Error "AGP 9.0.1 patcher failed with exit code $LASTEXITCODE" -ErrorAction Continue
    exit $LASTEXITCODE
}

$UnityOpenJdk = Join-Path (Split-Path -Parent $UnityExe) "Data\PlaybackEngines\AndroidPlayer\OpenJDK"
Write-Host "[UaaL Export] SUCCESS: Patched unityLibrary is ready at $TargetUnityLibraryDir"
Write-Host "[UaaL Export] Next: cd android-companion-app; .\gradlew.bat assembleDebug -PmiyukiEnableUnity=true `"-Dorg.gradle.java.home=$UnityOpenJdk`""
