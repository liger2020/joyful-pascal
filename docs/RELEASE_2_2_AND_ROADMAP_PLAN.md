# Shiba Miyuki Companion — Master Implementation Plan (Polish & Release 2.2 + Full Product Roadmap)

**Master Roadmap Doc:** [Shiba Miyuki Companion — Feature Inventory & Product Roadmap](https://docs.google.com/document/d/1_upYwiQQFFDCq7YxIPuGFR0pOpnLzaBO4ANnFAdJMbI/edit) (`1_upYwiQQFFDCq7YxIPuGFR0pOpnLzaBO4ANnFAdJMbI`, Tabs 1–3)  
**Approved Date:** 2026-12-06  
**Workspace:** `c:\Users\super\Documents\Antigravity\joyful-pascal`

---

## Approved Execution & Policy Decisions (2026-12-06)

1. **Release 2.2 Autonomous Execution:** Run `2.2-A -> 2.2-B -> 2.2-C` sequentially with bounded `/boost` delegation, 5-gate verification, live Google Doc sync, and clean local Git commits per round, then pause cleanly at `v2.2.0` so the user can test `MiyukiCompanion.exe` and start Release 2.3 in a fresh session.
2. **Android VRM Lock Policy (Round 2.3-A):** **Option A** — keep `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` (`SHA256: 2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`) untouched permanently, and add selectable `<12 MB` `shiba_miyuki_v2_mobile.vrm` as an additive asset in Round 2.3-A.
3. **Real-World Dance Video Mocap Validation (Round 2.2-A):** **Postponed / Deferred** — keep `tools/mocap/` and `tests/python/` suites green without downloading a CC0 clip; defer real-world `.mp4` validation until the user provides a local `.mp4` or Round 2.4-C.
4. **Round 2.2-C (`MiyukiUnityBridge.cs` Modular Split):** **Included** right after Round 2.2-B as part of Release 2.2.
5. **Google Doc Live Sync:** Non-destructive in-place updates across all 3 tabs (`t.0`, `t.quwizylzq2rd`, `t.uuyq2qq8uivj`) at the close of every verified round.

---

## Status Reconciliation (Nov 30 Doc Snapshot -> Dec 6 Codebase)

- **Git Hygiene & Backup:** Shipped (`.gitignore`, SHA-256 GitHub push `liger2020/joyful-pascal`, Google Drive backup bundle + zip, `backups/env_lock/*`); Release `v2.2.0` tag added after Release 2.2 completion.
- **Desktop Phases 5–8 QA:** Shipped (`173` Desktop EditMode / `26` Desktop PlayMode / `24` Studio EditMode / `11` Studio PlayMode / `75` Android / `41` Python tests baseline).
- **Wardrobe, Outfits & Hair Accessories:** Shipped on Desktop + Studio (`MiyukiWardrobeController`, `Honor`/`CrystalIdol`/`CozyKnit`/`DressShirt`, `TRELLIS.2`/`Hunyuan3D-2.1` props). Android parity scheduled in Release 3.0-D.
- **Custom Dance Studio (Partial):** Local `RTMW3D-x` GPU Video-to-Mocap + Blender 5.3 `.vrma` (`tools/mocap/`) + Unity `VrmaMotionLoader` / `VmdMotionParser` / `MiyukiDanceController` (3 built-in dances) shipped. Remaining Text-to-Dance, Visual Beat-Grid Choreography Editor, Mixamo `.fbx`, and Android `.vrma` scheduled in Round 2.4-C.
- **Shared Unity Core UPM Package (Partial):** 13 files extracted into `packages-shared/com.joyfulpascal.miyuki.core/` with `tools/parity/check_parity.py`. Remaining 6 low-hunk controllers consolidated in Round 2.2-B and `MiyukiUnityBridge` modularized in Round 2.2-C.
- **Animation 2.0 / 2.1 + Visual Polish:** PCHIP/TCB/SLERP/Soft-IK, secondary springs, contact shadows, overlay color parity, plushie relocation shipped; final polish items closed in Round 2.2-A.

---

## Release Roadmap Overview

### Release 2.2 — Polish, Standalone Windows `.exe` & Architecture Finish
- **Round 2.2-A:** Crystal Idol full `hit`-tagged head-spotting (`spot_yaw` track), golden v2.1 metrics freeze (`motion_metrics_v2_1_golden.json`) + `--protect-baseline` write-guard + `non_hit_max_dOmega`, Overlay mode lighting & cel-contrast polish, `scripts/verify_all.ps1`, JDK 21 doc alignment (`PROJECT.md`, `TEST_INFRA.md`), standalone Windows `MiyukiCompanion.exe` build + `scripts/smoke_test_exe.ps1`, and Track 0 + 2.2-A Google Doc sync. (Real-world `.mp4` mocap validation deferred per user decision.)
- **Round 2.2-B:** Move 6 low-hunk controllers (`MiyukiEnvironmentDirector`, `MiyukiBinauralAsmrFilter`, `MiyukiMotionDynamics`, `MiyukiActivityController`, `MiyukiIkController`, `MiyukiWardrobeController`) into `packages-shared/com.joyfulpascal.miyuki.core/Runtime/`, `scripts/build_all_assets.py`, formalize 13-method Bridge Contract v2 across Unity & Android, verify & sync Google Doc.
- **Round 2.2-C:** Modularize `MiyukiUnityBridge.cs` into shared `MiyukiMToonPolishUtility`, `MiyukiFacialExpressionController`, and `MiyukiAvatarPoseCompositor` + thin Desktop/Studio adapters, rebuild final `MiyukiCompanion.exe`, smoke test, 5-gate verify, visual QA, sync Google Doc, tag `v2.2.0`.

### Release 2.3 (Roadmap v1.0b + v1.1) — Android Parity & Desktop Voice / UX
- **Round 2.3-A:** Mobile Blender export (`<12 MB` `shiba_miyuki_v2_mobile.vrm` additive under Option A + mobile `miyuki_mellow_animations.glb`), Android 13-method Bridge v2 + Compose `workPeriod`/`weatherPreset`/`interactionLiveliness`/`activeModelSource`, APK build.
- **Round 2.3-B:** Desktop offline Whisper STT + global Push-to-Talk + Barge-In interrupt, In-App Voice & LLM Onboarding Wizard + `<500ms` latency pre-warm, Ollama & `llama.cpp` loopback `ILlmProvider` backends + Fast/Deep toggle, Opt-In Quiet Companion Reactions & Dynamic Story Context.

### Release 2.4 (Roadmap v1.2) — Memory Mind Map, Local MCP, Sync, Mobile Port, Custom Dance & Dual-Style PBR
- **Round 2.4-A:** Agentic Memory Mind Map + Idle Distillation, Permission-Gated Local MCP Desktop Action Bridge (`.ics`, git/build logs, study notes, daily briefings), Multi-Day Story Arcs / User Story Packs, 3 Modular Desk Slots, Weekly Focus Heatmap.
- **Round 2.4-B:** Cross-Device Encrypted LAN QR Sync (`Desktop <-> Android`), Android Port of `MiyukiSoundscapeMixer` & `MiyukiStoryController`.
- **Round 2.4-C:** Custom Dance Studio completion (LLM Text-to-Dance, Visual Beat-Grid Choreography Editor, Mixamo `.fbx` import, Android `.vrma` playback, deferred real-world `.mp4` mocap validation).
- **Round 2.4-D:** Dual-Style Avatar Engine Phases A–B (Auto-detect `AnimeToon` vs. `SemiRealisticPBR`, URP SSS skin / anisotropic hair / cornea eye shaders + IBL, Android `MeshPhysicalMaterial` + PMREM + ACES).
- **Round 2.4-E:** Dual-Style Avatar Engine Phases C–D (VRM 1.0 + ARKit 52 remapper, Import Calibration Wizard, Room Realism Blend, Modern Loft & Cafe Window stages, realistic Kokoro voices, Mandatory 7-Area Feature Parity Gate).

### Release 3.0 (Roadmap v2.0 Companion+) — Multi-Character, Co-Play, MV/Webcam, Voice+, 3DGS & Mod Ecosystem
- **Round 3.0-A:** Multi-Character Roster & Persona Vaults, Group Dance Stage (2–5 mixed-style dancers, formations, Mirror/Canon Wave, `GroupDanceDirector` DSP sync), Shared-Room Group Chat.
- **Round 3.0-B:** Opt-In Live Watch-Along & Gaming Co-Reaction (zero-disk local VLM screen watching + Screenshot/Camera Q&A), Offline Study & Document Coach (Local RAG).
- **Round 3.0-C:** AI Music-Video Director & 4K Photo Studio, Live Webcam Dance-With-Me Mirror & zero-suit `.vrma` recording, OBS Virtual Camera & Encrypted 3D Photo Diary.
- **Round 3.0-D:** Full-Duplex Voice (Sesame CSM-1B / Moshi) + DiffSinger Singing + Custom Voice Packs (F5-TTS/Style-BERT-VITS2), 3D Gaussian Splatting (`.ply/.splat`) Rooms & Night Balcony Stage, Android WebGPU + ARCore Tabletop & Light Estimation, Android Wardrobe Parity, Creator Mod Pack Wizard & Glance/WearOS Widgets.

### Horizon 2027 (Roadmap v3.0 — Exploratory R&D Spikes)
- **Spike 3.1:** Generative Interactive 'Pocket Worlds' (3D/4D world models).
- **Spike 3.2:** Bio-Adaptive Empathy (Android Health Connect HRV) & Android XR Spatial Presence.
