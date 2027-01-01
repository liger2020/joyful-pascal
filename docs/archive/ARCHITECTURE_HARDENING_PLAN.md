# Shiba Miyuki Companion — Architecture Hardening Plan (`H1 → H4`)

> **Status:** Approved & In Execution (Pre-Release 3.0-A Gate)  
> **Baseline Commit:** `9832a79` (`v2.4.0`, `master`)  
> **Scope Boundary:** Complete **Rounds H1 → H4**, pass an **independent 3-agent verification audit** + **fix-and-reverify remediation loop**, rebuild `MiyukiCompanion.exe` & Android Debug/Release (R8) APKs, pass `scripts/verify_all.ps1` + visual QA, and sync the living Google Doc **before** starting Release 3.0-A.

---

## 1. Quantitative Baseline Audit Findings

| Area | Current State at `v2.4.0` (`9832a79`) | Target State after `H1 → H4` |
|---|---|---|
| **Desktop UI God-Files** | `DesktopCompanionUi.cs` (`3,081`), `StudioUiControllerPart.cs` (`3,093`), `DesktopUiBuilder.cs` (`1,482`), `StudioUiBuilder.cs` (`1,796`) | Coordinator + focused `IDrawerController` & builder modules (`< 700` lines each) |
| **Shared Backdrop God-Class** | `MiyukiBackdropController.cs` (`2,367` lines) | Slim orchestrator (`< 800` lines) + modular `IBackdropStageProvider` classes |
| **Async / Error Safety** | `15` `async void` methods; `35+` silent empty `catch {}` blocks | `0` `async void` via `SafeFireAndForget`; `0` bare empty catches |
| **Module Registry** | `_modules` (`8`) + `_extensionModules` (`7`) split around brittle `Modules.Count == 8` assertions | Unified `IReadOnlyList<ICompanionModule> Modules` + `GetModule<T>()` |
| **Multi-Avatar Readiness** | `38+` runtime `FindAnyObjectByType` / `GameObject.Find` calls | Explicit `MiyukiAvatarContext` injection; `0` hot-path singleton lookups |
| **Cross-Project C# Parity** | `92` allowlisted diff hunks in `parity_allowlist.json` | Shared helpers extracted to `com.joyfulpascal.miyuki.core`; `< 45` hunks |
| **Unity Assembly Boundaries** | Single monolithic `JoyfulPascal.Desktop.asmdef` | Acyclic layered `.asmdef`s (`Core`, `Avatar`, `Platform.Win32`, `Services`, `UI`, root) |
| **Cross-Language Schema** | Implicit C# ↔ Kotlin DTO v2 matching | Canonical `schemas/companion_dto_v2.schema.json` + automated contract test |
| **Android 3D WebView Viewer** | `3,098`-line monolithic `assets/viewer/index.html`, zero JS execution tests | Offline ES modules (`assets/viewer/src/*.js`) + headless V8 unit tests |
| **Android UI / Data / DI** | `MainScreen.kt` (`2,735`), `DataRepository.kt` (`1,108`), zero DI factory, zero `androidTest` | Decomposed components (`< 550`), delegate stores, `ViewModelProvider.Factory`, Compose `androidTest` |
| **Repo & Release Hygiene** | No `.gitattributes`, `.editorconfig`, CI workflow; `custom_dances` missing from backup exclusion; R8 `isMinifyEnabled = false` | LF/CRLF `.gitattributes`, `.editorconfig`, `.github/workflows/ci.yml`, `custom_dances` excluded, R8 enabled & verified |

---

## 2. Protected Contracts & Guardrails (Non-Negotiable)

1. **Single Unity Process Only:** Verify zero running `Unity.exe` instances before every batchmode/Build/test invocation.
2. **GPU Context Required:** Never pass `-nographics` to Unity PlayMode tests, screenshot captures, or `DesktopPlayerBuilder.BuildWindowsX64`.
3. **Temp Logs Only:** Always direct `-logFile` and `-testResults` to `$env:TEMP`; zero `unity_*.log` in repo root.
4. **Android VRM Lock:** Never modify `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` (`SHA256: 2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`), and keep strictly 5 files in `assets/models/`.
5. **Studio URP Baseline Contract:** Preserve all 11 `Baseline*` constants in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs`.
6. **UI P/Invoke Boundary:** Keep `unity-miyuki-desktop/Assets/Scripts/UI/*.cs` free of `DllImport` (compiler-enforced via `.asmdef` from Round H3 onward).
7. **Option 1 Visible-Hands ASMR:** Preserve `Desk_HeadRest_ASMR_Loop`, hidden `HoloKeyboard`, and unobstructed subtitles.
8. **ComfyUI `.venv` Isolation:** Never touch `C:\Users\super\Documents\ComfyUI\.venv`.
9. **Local Git Only:** Clean local commits per verified round; never push to GitHub unless explicitly requested.

---

## 3. Round-by-Round Execution Plan

### Round H1 — Repo Hygiene, Async/Error Safety, Unified Module Registry, CI & Android Release Hardening
- Add `.gitattributes`, `.editorconfig`, and `.github/workflows/ci.yml`.
- Add `AsyncTaskExtensions.SafeFireAndForget` and eliminate all `15` `async void` handlers across `DesktopCompanionUi.cs` and `StudioUiControllerPart.cs`.
- Eliminate all silent empty `catch {}` blocks across `packages-shared/`, Desktop, and Studio runtime scripts.
- Merge `_extensionModules` into `DesktopCompanionApp._modules`, add `GetModule<T>()`, and replace brittle `Modules.Count == 8` test assertions with semantic module checks.
- Exclude `custom_dances` in Android `backup_rules.xml` & `data_extraction_rules.xml`; externalize `versionCode`/`versionName`; enable R8 (`isMinifyEnabled = true`, `isShrinkResources = true`) with updated `proguard-rules.pro`; verify `.\gradlew.bat assembleRelease --no-daemon`.
- **Gate:** `scripts/verify_all.ps1` + Android `assembleRelease` -> clean local commit.

### Round H2 — Break Up Desktop UI & Core God-Classes + Multi-Avatar Readiness & Parity Shrinkage
- Decompose `DesktopCompanionUi.cs` + `StudioUiControllerPart.cs` into a slim coordinator (`< 700` lines) + focused `IDrawerController` classes under `Assets/Scripts/UI/Controllers/` and split builders under `Assets/Scripts/UI/Builders/`.
- Decompose `MiyukiBackdropController.cs` into modular `IBackdropStageProvider` implementations under `packages-shared/com.joyfulpascal.miyuki.core/Runtime/Stages/`.
- Introduce `MiyukiAvatarContext` and `BindContext(...)` across avatar controllers, removing runtime `FindAnyObjectByType` / `GameObject.Find` calls from hot paths and proving two independent contexts can coexist in EditMode tests.
- Extract shared bridge/URP helpers into `com.joyfulpascal.miyuki.core/Runtime/` (`MiyukiBridgeSharedHelpers.cs`, `MiyukiUrpSharedHelpers.cs`) while preserving all 11 Studio `Baseline*` constants, shrinking `parity_allowlist.json` below `45` hunks.
- **Gate:** `scripts/verify_all.ps1` + GPU Visual QA via `read_file` on regenerated `1280×720+` renders -> clean local commit.

### Round H3 — Compiler-Enforced Layered Unity Assemblies (`.asmdef`) & Shared Cross-Language Schema Contract
- Split `JoyfulPascal.Desktop.asmdef` into acyclic layers preserving `.cs.meta` GUIDs and `MiyukiUnityBridge.cs` / `MiyukiUrpSetup.cs` paths:
  - `JoyfulPascal.Desktop.Core.asmdef`
  - `JoyfulPascal.Desktop.Avatar.asmdef`
  - `JoyfulPascal.Desktop.Platform.Win32.asmdef` (all `DllImport` files isolated here)
  - `JoyfulPascal.Desktop.Services.asmdef` (no reference to `Platform.Win32` or `UI`)
  - `JoyfulPascal.Desktop.UI.asmdef` (no reference to `Platform.Win32`)
  - Root `JoyfulPascal.Desktop.asmdef` (`DesktopCompanionApp.cs` composition root) + updated Editor/Test `.asmdef`s.
- Add `schemas/companion_dto_v2.schema.json` + `tests/python/test_schema_contract.py` validating C# & Kotlin DTO v2 parity.
- **Gate:** `scripts/verify_all.ps1` (including `0` missing scripts in `DesktopCompanion.unity`) -> clean local commit.

### Round H4 — Android Modularization, Offline ES Module Viewer (+ Headless V8 Tests), DI Factory & Compose UI Tests
- Split `android-companion-app/app/src/main/assets/viewer/index.html` into `styles.css` + offline ES modules under `assets/viewer/src/` (`scene.js`, `lighting.js`, `pbrStyle.js`, `expressions.js`, `vrmaPlayer.js`, `rooms.js`, `bridge.js`, `main.js`), updating existing bridge/parity tests to inspect the modular viewer bundle cleanly.
- Add real V8 JS execution tests (`tests/python/test_android_viewer_js_modules.py`) via local headless Chrome/Edge over an ephemeral loopback HTTP server.
- Split `MainScreen.kt` into focused Compose files under `ui/components/` and `DataRepository.kt` into store delegates under `data/stores/`.
- Add `MainScreenViewModelFactory.kt` wired in `MainActivity.kt` while preserving default `(Application)` instantiation.
- Add `android-companion-app/app/src/androidTest/java/com/joyfulpascal/companion/MainScreenComposeTest.kt` and verify compilation + lint.
- **Gate:** Android `compileDebugAndroidTestKotlin assembleDebug assembleRelease` + `scripts/verify_all.ps1` -> clean local commit.

---

## 4. Independent Verification Team & Remediation Gate (Pre-3.0-A)

After Round H4 commits cleanly:
1. Launch **3 independent read-only audit sub-agents in parallel**:
   - **Auditor A:** Unity C#, `.asmdef` graph, God-class sizes, `async void`/empty-catch elimination, `MiyukiAvatarContext`, parity shrinkage, `DesktopCompanion.unity` scene integrity.
   - **Auditor B:** Android Kotlin/Compose decomposition, DI factory, R8 `assembleRelease`, backup rules, ES module viewer + V8 tests, `androidTest`, locked VRM integrity.
   - **Auditor C:** Security boundaries, `schemas/companion_dto_v2.schema.json` contract rigor, `.gitattributes`/`.editorconfig`/CI workflow hygiene.
2. Fix **every confirmed finding** without exception and re-audit.
3. Run final post-edit verification:
   - Rebuild `MiyukiCompanion.exe` (`DesktopPlayerBuilder.BuildWindowsX64`, live GPU) + `scripts/smoke_test_exe.ps1`
   - Rebuild Android `compileDebugAndroidTestKotlin assembleDebug assembleRelease`
   - Run full `scripts/verify_all.ps1`
   - Visually inspect regenerated `1280×720+` PNG renders via `read_file`
   - Sync all 3 tabs of **[Shiba Miyuki Companion — Feature Inventory & Product Roadmap](https://docs.google.com/document/d/1_upYwiQQFFDCq7YxIPuGFR0pOpnLzaBO4ANnFAdJMbI/edit)**
   - Final clean local Git commit, then **stop cleanly before Release 3.0-A**.
