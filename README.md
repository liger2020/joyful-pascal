# Joyful Pascal — Shiba Miyuki 3D AI Companion (v3.0.0)

An offline-first, privacy-hardened 3D anime & semi-realistic AI desktop and Android companion built across four synchronized pillars:

1. **Windows Desktop Companion (`unity-miyuki-desktop`)** — Unity `6000.6.11f1` (URP + D3D11) standalone transparent desktop overlay & multi-stage 3D studio (`MiyukiCompanion.exe`).
2. **Unity Studio (`unity-miyuki-studio`)** — Authoring, look-dev, GPU BlendShape baking, and URP parity project.
3. **Android Companion App (`android-companion-app`)** — Kotlin + Jetpack Compose + offline Three.js r170 / `@pixiv/three-vrm` WebView viewport, on-device Gemini Nano, AR Desk passthrough, and home-screen widget.
4. **Blender 5.3 Animation, Mocap & Creative Pipeline (`scripts/`, `tools/mocap/`, `tools/comfy3d/`)** — Data-driven Anime Motion 2.0 authoring, local GPU video-to-`.vrma` mocap, live webcam pose mirror, and MP4 MV encoding.

## Key Capabilities

- **Dual-Style 3D Avatar Engine:** Auto-detects `AnimeToon` (AAA MToon10 cel-shading + outlines) and `SemiRealisticPBR` (SSS skin, anisotropic hair, cornea specular, IBL/PMREM).
- **Rich 3D Stages & 3DGS Rooms:** `Cozy Study Desk`, `Anime Room`, `Studio Stage`, `Modern Loft`, `Cafe Window`, `Night Balcony`, `Transparent Overlay`, and offline `.splat` / `.ply` **3D Gaussian Splatting** rooms.
- **Local AI, Study Coach & Memory:** Loopback LM Studio / Ollama / llama.cpp chat & Vision Q&A, offline RAG document study vault (`.pdf`, `.md`, `.txt`, `.html`), Agentic Memory Mind Map, opt-in privacy-filtered Live Watch-Along, and permission-gated Local MCP tools.
- **Voice, Singing & Soundscape:** Full-duplex VAD barge-in voice conversation, Kokoro (EN) & VOICEVOX (JA) local loopback TTS sidecars with Windows SAPI fallback, built-in Singing/Karaoke mode, binaural ASMR mode, and procedural ambient soundscape mixer.
- **Multi-Character Roster & Creative Studio:** Up to 5-dancer Group Dance formations (`Unison` / `Mirror` / `CanonWave`), Custom Dance Studio (`.vrma` / `.vmd` / Mixamo `.fbx`), live Webcam Pose Mirror, 4K Photo Mode with encrypted Photo Diary, MP4 MV Director, OBS Virtual Camera loopback server (`AsyncGPUReadback` 2-slot RT ring), and `.miyukipack` Creator Mod Packs.
- **Encrypted Cross-Device Sync:** Offline AES-256-GCM LAN QR Sync between Desktop and Android with idempotent merge semantics.

## Documentation & Guides

- **Architecture & Contracts:** [PROJECT.md](PROJECT.md)
- **Test Infrastructure & Verification Commands:** [TEST_INFRA.md](TEST_INFRA.md)
- **Third-Party Licenses & Attribution Notices:** [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)
- **Workspace Guardrails:** [AGENTS.md](AGENTS.md)
- **Archived Architecture & Motion Plans:** [docs/archive/ARCHITECTURE_HARDENING_PLAN.md](docs/archive/ARCHITECTURE_HARDENING_PLAN.md), [docs/archive/ANIMATION_2_0_PLAN.md](docs/archive/ANIMATION_2_0_PLAN.md)

## Quick Start

### 1. Standalone Windows Companion (`MiyukiCompanion.exe`)
1. Launch `unity-miyuki-desktop/Builds/MiyukiDesktopCompanion/MiyukiCompanion.exe`.
2. On first run, follow the built-in **Setup Wizard** to choose your local LLM backend (LM Studio / Ollama / llama.cpp on `127.0.0.1`), optional English/Japanese voice engine, and default stage.
3. Optional local sidecars (all bound strictly to loopback `127.0.0.1`):
   - **LLM:** LM Studio (`http://127.0.0.1:1234`), Ollama (`http://127.0.0.1:11434`), or llama.cpp (`http://127.0.0.1:8080`).
   - **Voice TTS:** Kokoro local server (`127.0.0.1:5002`) for English and VOICEVOX Engine (`127.0.0.1:50021`) for Japanese (see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for VOICEVOX character attribution terms when streaming).
   - **STT / Webcam / OBS Bridge:** Optional local Whisper (`127.0.0.1:8178`), `tools/mocap/webcam_pose_streamer.py`, and `tools/vcam/virtual_cam_bridge.py`.

### 2. Android Companion App (`v3.0.0`)
- Requires **JDK 21** and Android SDK 36 (`minSdk 31`, `targetSdk 36`).
- Run unit tests, instrumentation test compile, and lint:
  ```powershell
  cd android-companion-app
  .\gradlew.bat testDebugUnitTest compileDebugAndroidTestKotlin lintDebug --rerun-tasks --no-daemon
  ```

### 3. Full Verification Pipeline (Parity + Python/V8 + 4 Unity Suites + Android)
Ensure no `Unity.exe` process is running, then execute:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify_all.ps1
```
After rebuilding the Windows executable via `JoyfulPascal.Desktop.Editor.DesktopPlayerBuilder.BuildWindowsX64`, run:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\smoke_test_exe.ps1
```
