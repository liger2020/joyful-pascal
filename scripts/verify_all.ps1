[CmdletBinding()]
param(
    [switch]$SkipAndroid,
    [switch]$SkipUnity
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$PythonExe = "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe"
$UnityExe = "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe"
$ComfyVenv = "C:\Users\super\Documents\ComfyUI\.venv"

if (-not (Test-Path $PythonExe)) {
    throw "Required Python interpreter not found: $PythonExe"
}

function Assert-NoUnityRunning {
    $running = @(Get-Process Unity -ErrorAction SilentlyContinue | Where-Object { $_.Path -notmatch "WindowsApps" })
    if ($running.Count -gt 0) {
        throw "Single-Unity guardrail violated: $($running.Count) Unity.exe process(es) running."
    }
}

function Get-VenvSnapshot([string]$Path) {
    if (-not (Test-Path $Path)) { return $null }
    $snap = @{}
    foreach ($sub in @("pyvenv.cfg", "Scripts", "Lib")) {
        $p = Join-Path $Path $sub
        if (Test-Path $p) {
            $snap[$sub] = (Get-Item $p).LastWriteTimeUtc.Ticks
        }
    }
    return $snap
}

$venvBefore = Get-VenvSnapshot $ComfyVenv

Write-Host "[VerifyAll] 1/4 Pre-flight single-Unity check, parity guard, and Python tests..."
Assert-NoUnityRunning

Push-Location $RepoRoot
try {
    & $PythonExe "tools\parity\check_parity.py"
    if ($LASTEXITCODE -ne 0) {
        throw "tools/parity/check_parity.py failed with exit code $LASTEXITCODE"
    }

    & $PythonExe -m pytest "tests\python" -q
    if ($LASTEXITCODE -ne 0) {
        throw "pytest tests/python failed with exit code $LASTEXITCODE"
    }

    if (-not $SkipUnity) {
        if (-not (Test-Path $UnityExe)) {
            throw "Unity editor not found: $UnityExe"
        }
        $nortonCa = "$env:LOCALAPPDATA\Unity\config\norton-root-ca.pem"
        if (Test-Path $nortonCa) {
            $env:NODE_EXTRA_CA_CERTS = $nortonCa
        }

        $suites = @(
            @{
                Name = "JoyfulPascal.Desktop.EditModeTests"
                Project = (Join-Path $RepoRoot "unity-miyuki-desktop")
                Platform = "EditMode"
                Xml = (Join-Path $env:TEMP "desktop_edit_results.xml")
                Log = (Join-Path $env:TEMP "desktop_edit.log")
            },
            @{
                Name = "JoyfulPascal.Desktop.PlayModeTests"
                Project = (Join-Path $RepoRoot "unity-miyuki-desktop")
                Platform = "PlayMode"
                Xml = (Join-Path $env:TEMP "desktop_play_results.xml")
                Log = (Join-Path $env:TEMP "desktop_play.log")
            },
            @{
                Name = "JoyfulPascal.Studio.EditModeTests"
                Project = (Join-Path $RepoRoot "unity-miyuki-studio")
                Platform = "EditMode"
                Xml = (Join-Path $env:TEMP "studio_edit_results.xml")
                Log = (Join-Path $env:TEMP "studio_edit.log")
            },
            @{
                Name = "JoyfulPascal.Studio.PlayModeTests"
                Project = (Join-Path $RepoRoot "unity-miyuki-studio")
                Platform = "PlayMode"
                Xml = (Join-Path $env:TEMP "studio_play_results.xml")
                Log = (Join-Path $env:TEMP "studio_play.log")
            }
        )

        Write-Host "[VerifyAll] 2/4 Running 4 sequential Unity test suites (GPU PlayMode without -nographics)..."
        foreach ($suite in $suites) {
            Assert-NoUnityRunning
            if (Test-Path $suite.Xml) {
                Remove-Item $suite.Xml -Force
            }
            Write-Host "  -> Running $($suite.Name) ($($suite.Platform))..."
            $argList = @(
                "-batchmode",
                "-projectPath", "`"$($suite.Project)`"",
                "-runTests",
                "-testPlatform", $suite.Platform,
                "-assemblyNames", $suite.Name,
                "-testResults", "`"$($suite.Xml)`"",
                "-logFile", "`"$($suite.Log)`""
            )
            $proc = Start-Process -FilePath $UnityExe -Wait -PassThru -WindowStyle Hidden -ArgumentList $argList
            if ($proc.ExitCode -ne 0) {
                if (Test-Path $suite.Log) {
                    Write-Host "--- Tail of $($suite.Log) ---"
                    Get-Content $suite.Log -Tail 40
                }
                throw "$($suite.Name) failed with exit code $($proc.ExitCode)"
            }
        }
    }
    else {
        Write-Host "[VerifyAll] 2/4 Skipping Unity suites (-SkipUnity)."
    }

    if (-not $SkipAndroid) {
        Write-Host "[VerifyAll] 3/4 Running uncached Android testDebugUnitTest lintDebug..."
        $env:JAVA_HOME = "C:\Program Files\JetBrains\PyCharm 2025.2.3\jbr"
        $env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
        $env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
        $env:ANDROID_HOME = "C:\Users\super\AppData\Local\Android\Sdk"

        Push-Location (Join-Path $RepoRoot "android-companion-app")
        try {
            & .\gradlew.bat testDebugUnitTest lintDebug --rerun-tasks --no-daemon
            if ($LASTEXITCODE -ne 0) {
                throw "Android Gradle testDebugUnitTest lintDebug failed with exit code $LASTEXITCODE"
            }
        }
        finally {
            Pop-Location
        }
    }
    else {
        Write-Host "[VerifyAll] 3/4 Skipping Android Gradle suite (-SkipAndroid)."
    }

    Write-Host "[VerifyAll] 4/4 Running XML freshness & workspace guardrail audit..."
    $env:VERIFY_REPO_ROOT = $RepoRoot
    $env:VERIFY_SKIP_UNITY = if ($SkipUnity) { "1" } else { "0" }
    $env:VERIFY_TEMP_DIR = $env:TEMP

    @'
import hashlib
import os
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

repo_root = Path(os.environ["VERIFY_REPO_ROOT"])
temp_dir = Path(os.environ["VERIFY_TEMP_DIR"])
skip_unity = os.environ.get("VERIFY_SKIP_UNITY") == "1"

PRUNE_DIRS = {"Library", "Temp", "Logs", "obj", "build", ".gradle", "Packages", ".git"}
WATCHED_EXTS = {
    ".cs", ".shader", ".hlsl", ".compute", ".vrm", ".fbx", ".glb", ".anim", ".ogg", ".json",
    ".asset", ".mat", ".unity", ".prefab", ".png", ".exr", ".vrma", ".asmdef",
}
PLAYMODE_MUTATED_ASSET_DIRS = {"Generated", "CozyDeskMaterials", "AuthoredStages", "Fonts"}

def latest_source_mtime(root: Path) -> float:
    latest = 0.0
    if not root.exists():
        return latest
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in PRUNE_DIRS]
        parts = set(Path(dirpath).parts)
        is_playmode_mutated = bool(parts & PLAYMODE_MUTATED_ASSET_DIRS)
        for fn in filenames:
            p = Path(dirpath) / fn
            ext = p.suffix.lower()
            if ext in WATCHED_EXTS:
                if is_playmode_mutated and ext in {".asset", ".mat"}:
                    continue
                latest = max(latest, p.stat().st_mtime)
    return latest

errors = []

if not skip_unity:
    core_mtime = latest_source_mtime(repo_root / "packages-shared" / "com.joyfulpascal.miyuki.core")
    suites = [
        ("desktop_edit_results.xml", repo_root / "unity-miyuki-desktop" / "Assets"),
        ("desktop_play_results.xml", repo_root / "unity-miyuki-desktop" / "Assets"),
        ("studio_edit_results.xml", repo_root / "unity-miyuki-studio" / "Assets"),
        ("studio_play_results.xml", repo_root / "unity-miyuki-studio" / "Assets"),
    ]
    for xml_name, assets_dir in suites:
        xp = temp_dir / xml_name
        if not xp.exists():
            errors.append(f"Missing test results XML: {xp}")
            continue
        src_mtime = max(latest_source_mtime(assets_dir), core_mtime)
        xml_mtime = xp.stat().st_mtime
        if xml_mtime + 1e-6 < src_mtime:
            errors.append(f"Stale XML {xml_name}: mtime={xml_mtime:.1f} < latest_src={src_mtime:.1f}")
        root = ET.parse(xp).getroot()
        total = int(root.attrib.get("total", "0"))
        passed = int(root.attrib.get("passed", "0"))
        failed = int(root.attrib.get("failed", "-1"))
        skipped = int(root.attrib.get("skipped", "-1"))
        if total <= 0 or failed != 0 or skipped != 0 or passed != total:
            errors.append(f"{xml_name}: total={total}, passed={passed}, failed={failed}, skipped={skipped}")
        else:
            print(f"  [Audit] {xml_name}: total={total}, passed={passed}, failed=0, skipped=0 (fresh)")

# UI P/Invoke boundary
ui_dir = repo_root / "unity-miyuki-desktop" / "Assets" / "Scripts" / "UI"
for p in sorted(ui_dir.rglob("*.cs")):
    txt = p.read_text(encoding="utf-8", errors="ignore")
    if "DllImport" in txt:
        errors.append(f"DllImport found in Desktop UI script: {p.relative_to(repo_root)}")

# Root unity_*.log files
root_logs = list(repo_root.glob("unity_*.log"))
if root_logs:
    errors.append(f"Root unity_*.log files present: {[p.name for p in root_logs]}")

# Android VRM SHA-256
vrm_path = repo_root / "android-companion-app" / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki.vrm"
expected_sha = "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF"
actual_sha = hashlib.sha256(vrm_path.read_bytes()).hexdigest().upper()
if actual_sha != expected_sha:
    errors.append(f"Android VRM SHA-256 mismatch: {actual_sha} != {expected_sha}")
else:
    print(f"  [Audit] Android VRM SHA-256 verified: {actual_sha[:16]}...")

# 11 Baseline* constants in Studio MiyukiUrpSetup.cs
urp_path = repo_root / "unity-miyuki-studio" / "Assets" / "Scripts" / "MiyukiUrpSetup.cs"
urp_text = urp_path.read_text(encoding="utf-8")
expected_baselines = [
    "BaselineTonemappingMode",
    "BaselineBloomThreshold",
    "BaselineBloomIntensity",
    "BaselineBloomScatter",
    "BaselineVignetteIntensity",
    "BaselineDofMode",
    "BaselineDofGaussianStart",
    "BaselineDofGaussianEnd",
    "BaselineKeyIntensity",
    "BaselineFillIntensity",
    "BaselineRimIntensity",
]
missing_baselines = []
for const_name in expected_baselines:
    if not re.search(rf"\bconst\b.*\b{re.escape(const_name)}\b", urp_text):
        missing_baselines.append(const_name)
        errors.append(f"Missing Baseline constant in Studio MiyukiUrpSetup.cs: {const_name}")
if not missing_baselines:
    print(f"  [Audit] Verified all {len(expected_baselines)} Baseline* constants in MiyukiUrpSetup.cs")

if errors:
    for e in errors:
        print(f"  [Audit ERROR] {e}", file=sys.stderr)
    sys.exit(1)
print("[Audit] All guardrails passed.")
'@ | & $PythonExe -

    if ($LASTEXITCODE -ne 0) {
        throw "Python guardrail audit failed with exit code $LASTEXITCODE"
    }

    $venvAfter = Get-VenvSnapshot $ComfyVenv
    if ($venvBefore -and $venvAfter) {
        foreach ($k in $venvBefore.Keys) {
            if ($venvAfter[$k] -ne $venvBefore[$k]) {
                throw "Guardrail violated: ComfyUI\.venv\$k timestamp changed during verification."
            }
        }
        Write-Host "  [Audit] ComfyUI\.venv untouched."
    }

    Write-Host "[VerifyAll] ALL CHECKS PASSED."
}
finally {
    Pop-Location
}
