# Joyful Pascal — Workspace Guardrails

## Unity Execution & Visual Verification
- **Single Unity Process Only:** Never run two `Unity.exe` instances concurrently against this workspace (`unity-miyuki-desktop` / `unity-miyuki-studio`). Verify `@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0` before launching.
- **GPU Context Required for PlayMode & Captures:** Never pass `-nographics` to Unity PlayMode test runs or screenshot captures (URP `DepthNormals`, Dual-Kawase blur, and render-texture captures require a live GPU context).
- **Temp Logs Only:** Always direct Unity `-logFile` and `-testResults` to `$env:TEMP`. Never leave `unity_*.log` files in the repository root.
- **Visual QA Gate:** After visual, shader, animation, wardrobe, dance, or UI changes, inspect regenerated `1280x720+` PNG renders via `read_file` before declaring work complete.

## Cross-Project Parity & Protected Contracts
- **Desktop / Studio Parity:** Keep shared avatar, shader, wardrobe, dance, audio, and environment systems synchronized across `unity-miyuki-desktop` and `unity-miyuki-studio`.
- **Android VRM Lock:** Never modify `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` (expected `SHA256`: `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`).
- **Studio URP Baseline Contract:** Preserve all 11 `Baseline*` constants in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs` (`BaselineTonemappingMode` through `BaselineRimIntensity`).
- **UI P/Invoke Boundary:** Keep `unity-miyuki-desktop/Assets/Scripts/UI/*.cs` free of `DllImport`.
- **Option 1 Visible-Hands ASMR:** Preserve Miyuki's visible-hands desk-pillow pose (`Desk_HeadRest_ASMR_Loop`), hiding `HoloKeyboard` during `AsmrHeadRest`, locking resting-limb additive sway during live speech, and keeping subtitles unobstructed.

## Multi-Phase Delivery Discipline
- For large multi-phase plans, execute sequentially in bounded 2-phase milestone rounds with independent visual render inspection and automated tests between rounds so later phases are never compressed.
- Never report all checks passed unless every required suite ran cleanly **after** the final source/asset edit.

## Windows Tooling Hygiene
- Pipe multi-line Python scripts via `@' ... '@ | py -3.12 -` in PowerShell to avoid quoting errors and profile script noise.
- Prune `Library`, `Temp`, `Logs`, `obj`, `build`, `.gradle`, `Packages`, and `.git` during directory scans.
