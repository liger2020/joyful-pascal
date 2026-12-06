# E2E Test Infra: Shiba Miyuki Companion

> **Product Roadmap & Inventory:** [Shiba Miyuki Companion — Feature Inventory & Product Roadmap](https://docs.google.com/document/d/1_upYwiQQFFDCq7YxIPuGFR0pOpnLzaBO4ANnFAdJMbI/edit)

## Test Philosophy
- Opaque-box, requirement-driven SDLC verification across all 4 pillars: **Desktop (Unity `6000.6.11f1`)**, **Studio (Unity `6000.6.11f1`)**, **Android (JDK 21 + Gradle)**, and **Blender 5.3 + Mocap / Motion QA**.
- Methodology: Category-Partition + Boundary Value Analysis (BVA) + Pairwise Combinatorial Testing + GPU render/pixel QA + automated motion continuity verification.

## Canonical Verification Pipeline (`scripts/verify_all.ps1`)
Run the full verification pipeline from repository root:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1
```
Optional convenience switches: `-SkipAndroid`, `-SkipUnity`.

### Pipeline Stages Executed Sequentially
1. **Pre-Flight & Cross-Project Parity + Python Unit Tests**:
   - Single-Unity process check: `@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0`
   - Parity guard: `& "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" tools\parity\check_parity.py`
   - Python suite: `& "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" -m pytest tests\python -q`
2. **4 Sequential Unity `6000.6.11f1` Test Suites** (GPU context enabled — **never** pass `-nographics` to PlayMode; all `-testResults` XML and `-logFile` paths under `$env:TEMP`):
   - `JoyfulPascal.Desktop.EditModeTests` (`unity-miyuki-desktop`, `EditMode`)
   - `JoyfulPascal.Desktop.PlayModeTests` (`unity-miyuki-desktop`, `PlayMode` GPU)
   - `JoyfulPascal.Studio.EditModeTests` (`unity-miyuki-studio`, `EditMode`)
   - `JoyfulPascal.Studio.PlayModeTests` (`unity-miyuki-studio`, `PlayMode` GPU)
3. **Uncached Android Unit Tests & Lint** (`android-companion-app` with JDK 21):
   ```powershell
   $env:JAVA_HOME = "C:\Program Files\JetBrains\PyCharm 2025.2.3\jbr"
   $env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
   $env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"
   $env:ANDROID_HOME = "C:\Users\super\AppData\Local\Android\Sdk"
   cd android-companion-app; .\gradlew.bat testDebugUnitTest lintDebug --rerun-tasks --no-daemon
   ```
4. **Post-Edit Freshness & Guardrail Audit**:
   - Every test XML `mtime >= latest edited source/asset mtime` in its project + `packages-shared/com.joyfulpascal.miyuki.core/`, with `failed="0"` and `skipped="0"`.
   - `0` `DllImport` occurrences in `unity-miyuki-desktop/Assets/Scripts/UI/*.cs`.
   - `0` root `unity_*.log` files.
   - **Option A Android VRM Lock**: `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` SHA-256 equals `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`.
   - All 11 `Baseline*` constants intact in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs`.
   - `C:\Users\super\Documents\ComfyUI\.venv` untouched.

## Standalone Windows x64 Build & Smoke Test
1. **Batchmode Build** (single Unity process, live GPU context, log in `$env:TEMP`):
   ```powershell
   & "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe" -batchmode -projectPath "C:\Users\super\Documents\Antigravity\joyful-pascal\unity-miyuki-desktop" -executeMethod JoyfulPascal.Desktop.Editor.DesktopPlayerBuilder.BuildWindowsX64 -logFile "$env:TEMP\desktop_build_x64.log"
   ```
2. **Executable Smoke Test**:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\smoke_test_exe.ps1
   ```
   Verifies `MiyukiCompanion.exe` launches, stays alive 8 seconds with valid `MainWindowHandle` and responsive UI, shuts down cleanly, initializes D3D11, and produces `0` unhandled exceptions, `Shader error`, `MissingReferenceException`, `MissingComponentException`, or `Fatal` log lines.

## Blender Motion & Mocap QA
- Rebake dance animations: `& "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" --background --python scripts\author_dance_animations.py`
- Motion QA comparison against frozen v2.1 golden baseline:
  ```powershell
  & "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" scripts\motion_metrics.py --compare renders\motion_qa\motion_metrics_v2_1_golden.json --out renders\motion_qa\motion_metrics_latest.json
  ```
  Protected `*_baseline.json` and `*_golden.json` files are write-protected by default (`--protect-baseline`).

## Feature Inventory & Test Mapping
| # | Feature Area | Desktop | Studio | Android | Python / Blender |
|---|--------------|---------|--------|---------|------------------|
| 1 | VRM Rig, Morphs, SpringBones & Wardrobe | EditMode + PlayMode | EditMode + PlayMode | Three.js + Unit | `test_anime_motion_core.py` |
| 2 | MToon10 / AAA Anime Shaders & Overlay Contrast | EditMode + GPU PlayMode | EditMode + GPU PlayMode | WebView Parity | `check_parity.py` |
| 3 | Unified 9-Method Companion Bridge & Security | EditMode + PlayMode | EditMode + PlayMode | Unit + Lint | — |
| 4 | Seated Activities, ASMR Option 1 & Audio Foley | EditMode + PlayMode | EditMode + PlayMode | — | `motion_metrics.py` |
| 5 | Dance Stage, Head-Spotting & Mocap Retargeting | EditMode + PlayMode | EditMode + PlayMode | — | `test_mocap_*.py`, `test_motion_metrics.py` |
| 6 | Standalone Windows x64 Player & Overlay SSAA | `DesktopPlayerBuilder` + `smoke_test_exe.ps1` | — | `assembleDebug` | — |
