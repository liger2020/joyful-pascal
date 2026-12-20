[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$BuildDir = Join-Path $RepoRoot "unity-miyuki-desktop\Builds\MiyukiDesktopCompanion"
$ExePath = Join-Path $BuildDir "MiyukiCompanion.exe"
$LogPath = Join-Path $env:TEMP "miyuki_exe_smoke.log"

if (-not (Test-Path $ExePath)) {
    throw "Standalone executable not found: $ExePath"
}

$exeInfo = Get-Item $ExePath
Write-Host "[SmokeTest] Found $ExePath ($([math]::Round($exeInfo.Length / 1MB, 2)) MB)"

if (Test-Path $LogPath) {
    Remove-Item $LogPath -Force
}

$proc = Start-Process -FilePath $ExePath `
    -WorkingDirectory $BuildDir `
    -ArgumentList @("-logFile", "`"$LogPath`"") `
    -PassThru

try {
    Start-Sleep -Seconds 8
    $proc.Refresh()

    if ($proc.HasExited) {
        if (Test-Path $LogPath) {
            Write-Host "--- Tail of $LogPath ---"
            Get-Content $LogPath -Tail 50
        }
        throw "MiyukiCompanion.exe exited prematurely during 8s smoke window (ExitCode=$($proc.ExitCode))."
    }

    $hwnd = $proc.MainWindowHandle
    $responding = $proc.Responding
    Write-Host "[SmokeTest] Alive after 8s: PID=$($proc.Id), MainWindowHandle=$hwnd, Responding=$responding"

    if ($hwnd -eq [IntPtr]::Zero -or -not $responding) {
        throw "MiyukiCompanion.exe window unhealthy: MainWindowHandle=$hwnd, Responding=$responding"
    }
}
finally {
    if ($proc -and -not $proc.HasExited) {
        $null = $proc.CloseMainWindow()
        Start-Sleep -Milliseconds 1500
        $proc.Refresh()
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            $null = $proc.WaitForExit(5000)
        }
    }
}

if (-not (Test-Path $LogPath)) {
    throw "Smoke log was not created at $LogPath"
}

$logLines = Get-Content $LogPath
$d3dLines = @($logLines | Where-Object { $_ -match "Direct3D:|D3D11" })
if ($d3dLines.Count -eq 0) {
    throw "D3D11 initialization signature not found in $LogPath"
}

$badPatterns = @(
    "Unhandled Exception",
    "\b[A-Za-z0-9_]+Exception\b",
    "Shader error",
    "Shader unsupported",
    "Crash!!!",
    "\bFatal\b"
)
$badRegex = ($badPatterns -join "|")
$badHits = @($logLines | Where-Object { $_ -match $badRegex })

Write-Host "[SmokeTest] Log lines=$($logLines.Count), D3D11 matches=$($d3dLines.Count), Error hits=$($badHits.Count)"
Write-Host "[SmokeTest] D3D11: $($d3dLines[0])"

if ($badHits.Count -gt 0) {
    Write-Host "--- Matched error lines in $LogPath ---"
    $badHits | ForEach-Object { Write-Host "  $_" }
    throw "Smoke test detected $($badHits.Count) exception/shader/fatal log hit(s)."
}

Write-Host "[SmokeTest] PASSED."
