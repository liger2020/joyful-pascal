<#
.SYNOPSIS
    Launches or stops the isolated Joyful Pascal ComfyUI 3D server (TRELLIS.2 + Hunyuan3D-2.1 + Illustrious-XL)
    on http://127.0.0.1:8189 using C:\Users\super\Documents\ComfyUI_3D_env and sharing
    C:\Users\super\Documents\ComfyUI\models\ without touching ComfyUI Desktop's .venv.
#>
[CmdletBinding()]
param(
    [int]$Port = 8189,
    [string]$Listen = "127.0.0.1",
    [switch]$NoBrowser,
    [switch]$Background,
    [switch]$Stop,
    [switch]$Status,
    [switch]$AllowWithUnity
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$ComfyAppDir = "C:\Users\super\AppData\Local\Programs\ComfyUI\resources\ComfyUI"
$VenvPython = "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe"
$BaseDir = "C:\Users\super\Documents\ComfyUI_3D_base"
$ExtraPathsYaml = Join-Path $PSScriptRoot "extra_model_paths.yaml"
$PidFile = Join-Path $env:TEMP "joyful_pascal_comfy3d_$Port.pid"
$LogOut = Join-Path $env:TEMP "joyful_pascal_comfy3d_$Port.log"
$LogErr = Join-Path $env:TEMP "joyful_pascal_comfy3d_$Port.err.log"
$ServerUrl = "http://${Listen}:${Port}"

function Test-ComfyReady {
    param([string]$Url)
    try {
        $resp = Invoke-RestMethod -Uri "$Url/system_stats" -Method Get -TimeoutSec 2
        return ($null -ne $resp)
    } catch {
        return $false
    }
}

function Stop-Comfy3D {
    if (Test-ComfyReady -Url $ServerUrl) {
        Write-Host "[Comfy3D] Unloading VRAM models via POST $ServerUrl/free ..."
        try {
            $body = '{"unload_models": true, "free_memory": true}'
            Invoke-RestMethod -Uri "$ServerUrl/free" -Method Post -Body $body -ContentType "application/json" -TimeoutSec 10 | Out-Null
            Start-Sleep -Milliseconds 600
        } catch {
            Write-Warning "[Comfy3D] /free returned warning: $_"
        }
    }

    $stopped = $false
    if (Test-Path $PidFile) {
        $savedPid = (Get-Content $PidFile -ErrorAction SilentlyContinue | Select-Object -First 1).Trim()
        if ($savedPid -match '^\d+$') {
            $proc = Get-Process -Id ([int]$savedPid) -ErrorAction SilentlyContinue
            if ($proc) {
                Write-Host "[Comfy3D] Stopping server PID $savedPid ..."
                Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
                $stopped = $true
            }
        }
        Remove-Item $PidFile -Force -ErrorAction SilentlyContinue
    }

    # Also stop any python listening on $Port bound to our ComfyUI_3D_env
    $listeners = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    foreach ($conn in $listeners) {
        $p = Get-Process -Id $conn.OwningProcess -ErrorAction SilentlyContinue
        if ($p) {
            Write-Host "[Comfy3D] Stopping listener on port $Port (PID $($p.Id), $($p.ProcessName)) ..."
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            $stopped = $true
        }
    }

    if ($stopped) {
        Start-Sleep -Milliseconds 800
        Write-Host "[Comfy3D] Server stopped cleanly and VRAM released."
    } else {
        Write-Host "[Comfy3D] No ComfyUI 3D server was running on port $Port."
    }
}

if ($Status) {
    if (Test-ComfyReady -Url $ServerUrl) {
        Write-Host "[Comfy3D] RUNNING at $ServerUrl"
        exit 0
    } else {
        Write-Host "[Comfy3D] STOPPED ($ServerUrl not responding)"
        exit 1
    }
}

if ($Stop) {
    Stop-Comfy3D
    exit 0
}

# Guardrail: Never run ComfyUI 3D while Unity.exe is open (prevents 12 GB VRAM contention/OOM)
if (-not $AllowWithUnity) {
    $unityProcs = @(Get-Process Unity -ErrorAction SilentlyContinue)
    if ($unityProcs.Count -gt 0) {
        throw "[Comfy3D] Refusing to start while $($unityProcs.Count) Unity.exe process(es) are active. Close Unity first to protect 12 GB VRAM."
    }
}

if (-not (Test-Path $VenvPython)) {
    throw "[Comfy3D] Isolated venv not found at $VenvPython"
}
if (-not (Test-Path (Join-Path $ComfyAppDir "main.py"))) {
    throw "[Comfy3D] ComfyUI main.py not found under $ComfyAppDir"
}

foreach ($sub in @("user", "input", "output", "temp")) {
    New-Item -ItemType Directory -Force -Path (Join-Path $BaseDir $sub) | Out-Null
}

if (Test-ComfyReady -Url $ServerUrl) {
    Write-Host "[Comfy3D] Already running at $ServerUrl"
    if (-not $NoBrowser) {
        Start-Process $ServerUrl
    }
    exit 0
}

# Environment tuning for RTX 4070 Ti 12 GB VRAM + Windows SSL certs
$env:PYTORCH_CUDA_ALLOC_CONF = "expandable_segments:True"
$env:OPENCV_IO_ENABLE_OPENEXR = "1"
$env:HF_HUB_DISABLE_XET = "1"
$env:PYTHONUTF8 = "1"

# Use Windows cert bundle / combined CA if Norton CA is present
$combinedCa = Join-Path $env:TEMP "joyful_pascal_ca_bundle.pem"
if (Test-Path $combinedCa) {
    $env:REQUESTS_CA_BUNDLE = $combinedCa
    $env:SSL_CERT_FILE = $combinedCa
}

$argsList = @(
    "`"$ComfyAppDir\main.py`"",
    "--listen", $Listen,
    "--port", "$Port",
    "--lowvram",
    "--disable-auto-launch",
    "--base-directory", "`"$BaseDir`"",
    "--extra-model-paths-config", "`"$ExtraPathsYaml`""
)

Write-Host "[Comfy3D] Launching isolated ComfyUI 3D server on $ServerUrl ..."
Write-Host "[Comfy3D] Logs: $LogOut (stderr: $LogErr)"

if ($Background) {
    $proc = Start-Process -FilePath $VenvPython -ArgumentList $argsList -WorkingDirectory $ComfyAppDir `
        -RedirectStandardOutput $LogOut -RedirectStandardError $LogErr -PassThru -WindowStyle Hidden
    Set-Content -Path $PidFile -Value $proc.Id

    $deadline = (Get-Date).AddSeconds(120)
    while ((Get-Date) -lt $deadline) {
        if ($proc.HasExited) {
            Write-Error "[Comfy3D] Server exited prematurely (code $($proc.ExitCode)). Check $LogErr"
            Get-Content $LogErr -Tail 40 -ErrorAction SilentlyContinue
            exit 1
        }
        if (Test-ComfyReady -Url $ServerUrl) {
            Write-Host "[Comfy3D] Ready at $ServerUrl (PID $($proc.Id))"
            if (-not $NoBrowser) {
                Start-Process $ServerUrl
            }
            exit 0
        }
        Start-Sleep -Milliseconds 1000
    }
    throw "[Comfy3D] Timed out waiting for $ServerUrl after 120s. Check $LogOut / $LogErr"
} else {
    if (-not $NoBrowser) {
        Start-Job -ScriptBlock {
            param($url)
            for ($i = 0; $i -lt 90; $i++) {
                try {
                    Invoke-RestMethod -Uri "$url/system_stats" -Method Get -TimeoutSec 2 | Out-Null
                    Start-Process $url
                    break
                } catch {
                    Start-Sleep -Seconds 1
                }
            }
        } -ArgumentList $ServerUrl | Out-Null
    }
    & $VenvPython "$ComfyAppDir\main.py" --listen $Listen --port $Port --lowvram --disable-auto-launch `
        --base-directory $BaseDir --extra-model-paths-config $ExtraPathsYaml
}
