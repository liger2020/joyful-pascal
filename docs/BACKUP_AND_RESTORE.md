# Joyful Pascal — Backup & Disaster Recovery Guide

This repository contains the **Shiba Miyuki** Unity 6 URP projects (`unity-miyuki-desktop`, `unity-miyuki-studio`), the shared local UPM core package (`packages-shared/com.joyfulpascal.miyuki.core/`), the Android companion app (`android-companion-app/`), Blender/Python authoring & animation scripts (`scripts/`, `tests/python/`), the ComfyUI 3D & Video-to-Mocap pipelines (`tools/comfy3d/`, `tools/mocap/`), and the external environment lockfiles (`backups/env_lock/`).

---

## 1. Restore the Repository

### Option A — From GitHub (SSH Deploy Key)
```powershell
git clone -c core.sshCommand="C:/Windows/System32/OpenSSH/ssh.exe -i $env:USERPROFILE/.ssh/id_ed25519_joyful_pascal -o IdentitiesOnly=yes" `
  git@github.com:liger2020/joyful-pascal.git joyful-pascal
```

### Option B — From Google Drive (`Joyful-Pascal-Backups`)
Either clone cleanly from the self-contained Git bundle:
```powershell
git clone joyful-pascal_git_repo.bundle joyful-pascal
```
Or extract `Joyful-Pascal_Full_Backup_2026-12-03.zip` directly into `C:\Users\super\Documents\Antigravity\joyful-pascal` (the zip includes everything except `.git/` and regenerable `Library/`, `Temp/`, `Logs/`, `obj/`, `Build/`, `UserSettings/`, `.gradle/`, `app/build/`, `__pycache__/`, and `.pytest_cache/`).

---

## 2. Restore External Tools & Python/CUDA Environment
1. **Required Desktop Apps:**
   - **Unity Hub / Editor:** `6000.6.11f1` (URP + Android Build Support)
   - **Blender:** `5.3.0` (with `bl_ext.blender_org.vrm` add-on enabled)
   - **Python:** `3.12`
   - **JDK / Android SDK:** OpenJDK 17+ (`JAVA_HOME`) + Android SDK (`ANDROID_HOME`)
2. **Recreate `ComfyUI_3D_env` (if wiped):**
   ```powershell
   py -3.12 -m venv "C:\Users\super\Documents\ComfyUI_3D_env"
   & "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" -m pip install -r backups\env_lock\comfyui_3d_env_requirements.lock.txt
   ```
   *(Custom ComfyUI 3D nodes & commits are recorded in `backups/env_lock/comfyui_3d_custom_nodes.lock.json`.)*
3. **Restore Local Video-to-Mocap ONNX Weights (`RTMW3D-x` + `YOLOX`):**
   ```powershell
   & "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" tools\mocap\setup_mocap_env.py
   ```
   *(Model URLs and pinned SHA-256 hashes are saved in `backups/env_lock/mocap_models_manifest.json`.)*
4. **Restore Android SDK local path:**
   Create `android-companion-app/local.properties` containing `sdk.dir=C\:\\Users\\super\\AppData\\Local\\Android\\Sdk`.

---

## 3. Open Unity Projects & Verify Integrity
1. Add both projects in Unity Hub (`unity-miyuki-desktop` and `unity-miyuki-studio` — Unity will rebuild `Library/` cleanly on first open; the shared local UPM package `packages-shared/com.joyfulpascal.miyuki.core/` is already referenced via `file:` in both `Packages/manifest.json` files).
2. Run the parity guard, Python tests, and workstation integrity checks:
   ```powershell
   & "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" tools\parity\check_parity.py
   & "C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe" -m pytest tests\python -q
   ```
3. Run the sequential 5-suite verification in `.agents/skills/joyful-pascal-verification/SKILL.md` to confirm all Desktop, Studio, and Android suites pass cleanly.
