<#
.SYNOPSIS
    One-command PowerShell wrapper for Joyful Pascal's 100% local GPU Video-to-VRMA pipeline.
.DESCRIPTION
    Converts a local dance/reference video (.mp4/.mov/.webm) or batch folder into spec-compliant
    VRM Animation 1.0 (.vrma) + paired audio + skeleton preview + quality report using RTMW3D-x
    on local CUDA ONNXRuntime (ComfyUI_3D_env) and Blender 5.3's native bpy.ops.export_scene.vrma.
    Path precedence: CLI param (-MocapPython, -Blender, -CacheDir) > env vars
    (JP_MOCAP_PYTHON, JP_BLENDER_EXE, JP_MOCAP_MODELS) > tools/mocap/mocap_config.json > defaults.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$Video = "",

    [Parameter(Mandatory = $false)]
    [string]$Batch = "",

    [Parameter(Mandatory = $false)]
    [string]$SmplNpz = "",

    [ValidateSet("rtmw3d", "smpl_npz")]
    [string]$Backend = "rtmw3d",

    [string]$Output = "",
    [string]$WorkDir = "",
    [double]$Fps = 0.0,
    [int]$MaxFrames = 0,
    [double]$Start = 0.0,
    [double]$End = 0.0,
    [int]$PersonIndex = 0,
    [string]$SeedBbox = "",

    [ValidateSet("dance", "subtle", "raw")]
    [string]$Smooth = "dance",
    [double]$ButterCutoff = -1.0,
    [double]$Speed = 1.0,
    [switch]$Mirror,
    [switch]$NoFace,
    [switch]$NoStaticCamera,
    [ValidateSet("auto", "static", "moving", "inplace")]
    [string]$CameraMode = "auto",
    [double]$ShotCutThresh = 0.42,
    [double]$MaxSpinDegPerSec = 540.0,
    [switch]$NoSkirtClearance,
    [switch]$Kpop,

    [switch]$Loop,
    [switch]$NoAudio,
    [switch]$NoSkeleton,
    [switch]$PreviewFilmstrip,
    [switch]$Deploy,
    [string]$DeployDir = "",
    [switch]$Cpu,
    [switch]$Offline,
    [switch]$SetupOnly,

    [string]$MocapPython = "",
    [string]$Blender = "",
    [string]$CacheDir = ""
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$configPath = Join-Path $scriptDir "mocap_config.json"
$cfg = @{}
if (Test-Path $configPath) {
    $parsed = Get-Content $configPath -Raw | ConvertFrom-Json
    if ($null -ne $parsed) {
        foreach ($prop in $parsed.PSObject.Properties) {
            $cfg[$prop.Name] = "$($prop.Value)"
        }
    }
}

function Resolve-MocapPath([string]$CliVal, [string]$EnvKey, [string[]]$CfgKeys, [string]$DefaultVal) {
    if (-not [string]::IsNullOrWhiteSpace($CliVal)) { return $CliVal }
    $envVal = [Environment]::GetEnvironmentVariable($EnvKey)
    if (-not [string]::IsNullOrWhiteSpace($envVal)) { return $envVal }
    foreach ($ck in $CfgKeys) {
        if ($cfg.ContainsKey($ck) -and -not [string]::IsNullOrWhiteSpace($cfg[$ck])) {
            return $cfg[$ck]
        }
    }
    return $DefaultVal
}

$mocapPy = Resolve-MocapPath $MocapPython "JP_MOCAP_PYTHON" @("mocap_python", "JP_MOCAP_PYTHON") "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe"
$blenderExe = Resolve-MocapPath $Blender "JP_BLENDER_EXE" @("blender", "blender_exe", "JP_BLENDER_EXE") "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"
$resolvedCache = Resolve-MocapPath $CacheDir "JP_MOCAP_MODELS" @("cache_dir", "models_dir", "JP_MOCAP_MODELS") ""

if (-not (Test-Path $mocapPy)) {
    throw "Mocap Python not found at '$mocapPy'."
}

if ($SetupOnly) {
    $setupArgs = @((Join-Path $scriptDir "setup_mocap_env.py"))
    if ($Cpu) { $setupArgs += "--cpu" }
    if ($Offline) { $setupArgs += "--verify-only" }
    if (-not [string]::IsNullOrWhiteSpace($resolvedCache)) { $setupArgs += @("--cache-dir", $resolvedCache) }
    & $mocapPy @setupArgs
    exit $LASTEXITCODE
}

if (-not (Test-Path $blenderExe)) {
    throw "Blender executable not found at '$blenderExe'."
}

$cliArgs = @(
    (Join-Path $scriptDir "video_to_vrma.py"),
    "--backend", $Backend,
    "--speed", "$Speed",
    "--person-index", "$PersonIndex",
    "--mocap-python", $mocapPy,
    "--blender", $blenderExe
)
if ($PSBoundParameters.ContainsKey("Fps")) { $cliArgs += @("--fps", "$Fps") }
if ($PSBoundParameters.ContainsKey("Smooth")) { $cliArgs += @("--smooth", $Smooth) }

if (-not [string]::IsNullOrWhiteSpace($resolvedCache)) {
    $cliArgs += @("--cache-dir", $resolvedCache)
}

if (-not [string]::IsNullOrWhiteSpace($Batch)) {
    $cliArgs += @("--batch", $Batch)
} elseif ($Backend -eq "rtmw3d") {
    if ([string]::IsNullOrWhiteSpace($Video)) {
        throw "Provide -Video <path> or -Batch <folder> when -Backend is 'rtmw3d'."
    }
    $cliArgs += @("--video", $Video)
} else {
    if ([string]::IsNullOrWhiteSpace($SmplNpz)) {
        throw "Provide -SmplNpz <path> when -Backend is 'smpl_npz'."
    }
    $cliArgs += @("--smpl-npz", $SmplNpz)
}

if (-not [string]::IsNullOrWhiteSpace($Output)) { $cliArgs += @("--output", $Output) }
if (-not [string]::IsNullOrWhiteSpace($WorkDir)) { $cliArgs += @("--work-dir", $WorkDir) }
if ($MaxFrames -gt 0) { $cliArgs += @("--max-frames", "$MaxFrames") }
if ($Start -gt 0.0) { $cliArgs += @("--start", "$Start") }
if ($End -gt 0.0) { $cliArgs += @("--end", "$End") }
if (-not [string]::IsNullOrWhiteSpace($SeedBbox)) { $cliArgs += @("--seed-bbox", $SeedBbox) }
if ($ButterCutoff -gt 0.0) { $cliArgs += @("--butter-cutoff", "$ButterCutoff") }
if ($Loop) { $cliArgs += "--loop" }
if ($Mirror) { $cliArgs += "--mirror" }
if ($NoFace) { $cliArgs += "--no-face" }
if ($NoStaticCamera) { $cliArgs += "--no-static-camera" }
if ($PSBoundParameters.ContainsKey("CameraMode")) { $cliArgs += @("--camera-mode", $CameraMode) }
$cliArgs += @("--shot-cut-thresh", "$ShotCutThresh")
if ($PSBoundParameters.ContainsKey("MaxSpinDegPerSec")) { $cliArgs += @("--max-spin-deg-per-sec", "$MaxSpinDegPerSec") }
if ($NoSkirtClearance) { $cliArgs += "--no-skirt-clearance" }
if ($Kpop) { $cliArgs += "--kpop" }
if ($NoAudio) { $cliArgs += "--no-audio" }
if ($NoSkeleton) { $cliArgs += "--no-skeleton" }
if ($PreviewFilmstrip) { $cliArgs += "--preview-filmstrip" }
if ($Deploy) { $cliArgs += "--deploy" }
if (-not [string]::IsNullOrWhiteSpace($DeployDir)) { $cliArgs += @("--deploy-dir", $DeployDir) }
if ($Cpu) { $cliArgs += @("--device", "cpu") }
if ($Offline) { $cliArgs += "--offline" }

& $mocapPy @cliArgs
exit $LASTEXITCODE
