---
name: joyful-pascal-verification
description: >-
  Runs the full 5-suite verification pipeline (Unity Desktop EditMode & GPU PlayMode,
  Unity Studio EditMode & GPU PlayMode, and uncached Android Gradle test + lint),
  verifies test XML freshness against latest source edits, and validates all
  joyful-pascal repo guardrails. Use after modifying Unity scripts, shaders, VRM assets,
  or Android code, or at the end of each milestone round.
---

# Joyful Pascal Verification Runbook

Run all Unity suites **sequentially** (never concurrently) and direct logs/results to `$env:TEMP`.

## 1. Pre-Flight Check & Parity Guard
Confirm zero running Unity processes and pass the cross-project parity guard + Python tests before launching any Unity suite:
```powershell
@(Get-Process Unity -ErrorAction SilentlyContinue).Count
& "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" tools\parity\check_parity.py
& "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" -m pytest tests\python -q
```

## 2. Sequential 5-Suite Execution
```powershell
$unity = "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe"
$nortonCa = "$env:LOCALAPPDATA\Unity\config\norton-root-ca.pem"
if (Test-Path $nortonCa) {
  $env:NODE_EXTRA_CA_CERTS = $nortonCa
}

# Note: Use Start-Process -Wait -PassThru -NoNewWindow so PowerShell waits for Unity.exe,
# filter with -assemblyNames to avoid running embedded UniVRM package tests,
# and omit -nographics so UniVRM/URP shader resolution and GPU captures always have a live GPU context.

# 1. Unity Desktop EditMode
Start-Process -FilePath $unity -Wait -PassThru -NoNewWindow -ArgumentList @(
  "-batchmode", "-projectPath", '"C:\Users\super\Documents\Antigravity\joyful-pascal\unity-miyuki-desktop"',
  "-runTests", "-testPlatform", "EditMode", "-assemblyNames", "JoyfulPascal.Desktop.EditModeTests",
  "-testResults", "`"$env:TEMP\desktop_edit_results.xml`"", "-logFile", "`"$env:TEMP\desktop_edit.log`""
)

# 2. Unity Desktop PlayMode (GPU — NO -nographics)
Start-Process -FilePath $unity -Wait -PassThru -NoNewWindow -ArgumentList @(
  "-batchmode", "-projectPath", '"C:\Users\super\Documents\Antigravity\joyful-pascal\unity-miyuki-desktop"',
  "-runTests", "-testPlatform", "PlayMode", "-assemblyNames", "JoyfulPascal.Desktop.PlayModeTests",
  "-testResults", "`"$env:TEMP\desktop_play_results.xml`"", "-logFile", "`"$env:TEMP\desktop_play.log`""
)

# 3. Unity Studio EditMode
Start-Process -FilePath $unity -Wait -PassThru -NoNewWindow -ArgumentList @(
  "-batchmode", "-projectPath", '"C:\Users\super\Documents\Antigravity\joyful-pascal\unity-miyuki-studio"',
  "-runTests", "-testPlatform", "EditMode", "-assemblyNames", "JoyfulPascal.Studio.EditModeTests",
  "-testResults", "`"$env:TEMP\studio_edit_results.xml`"", "-logFile", "`"$env:TEMP\studio_edit.log`""
)

# 4. Unity Studio PlayMode (GPU — NO -nographics)
Start-Process -FilePath $unity -Wait -PassThru -NoNewWindow -ArgumentList @(
  "-batchmode", "-projectPath", '"C:\Users\super\Documents\Antigravity\joyful-pascal\unity-miyuki-studio"',
  "-runTests", "-testPlatform", "PlayMode", "-assemblyNames", "JoyfulPascal.Studio.PlayModeTests",
  "-testResults", "`"$env:TEMP\studio_play_results.xml`"", "-logFile", "`"$env:TEMP\studio_play.log`""
)

# 5. Uncached Android Unit Tests & Lint
$env:JAVA_HOME = "C:\Program Files\JetBrains\PyCharm 2025.2.3\jbr"
$env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
$env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
$env:ANDROID_HOME = "C:\Users\super\AppData\Local\Android\Sdk"
Push-Location android-companion-app
.\gradlew.bat testDebugUnitTest lintDebug --rerun-tasks --no-daemon
Pop-Location
```

## 3. Post-Edit Freshness & Guardrail Audit
Verify via `@' ... '@ | py -3.12 -`:
1. `tools/parity/check_parity.py` exits `0` and `pytest tests/python -q` passes with `0` failures.
2. Each XML's `mtime` is newer than the latest `.cs`/`.shader`/`.vrm`/`.fbx`/`.anim`/`.ogg`/`.json` edit in its project (and newer than `packages-shared/com.joyfulpascal.miyuki.core/`) and reports `failed="0"` and `skipped="0"`.
3. `0` `DllImport` occurrences in `unity-miyuki-desktop/Assets/Scripts/UI/*.cs`.
4. `0` root `unity_*.log` files.
5. `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` SHA256 equals `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`.
6. All 11 `Baseline*` constants remain intact in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs`.
7. Inspect regenerated showcase PNGs in `renders/` via `read_file` before reporting completion.
