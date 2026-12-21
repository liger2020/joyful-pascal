# Third-Party Notices & License Matrix

Joyful Pascal (Shiba Miyuki Companion) incorporates or integrates with the following open-source libraries, fonts, AI models, and optional local sidecar engines. All trademarks and copyrights belong to their respective owners.

## Bundled Runtime & Editor Libraries

| Component | Version / Pin | License | Notes |
|---|---|---|---|
| **Three.js** | `r170` (`three.module.js`, `OrbitControls.js`, `GLTFLoader.js`, `RGBELoader.js`, `DRACOLoader.js`, `KTX2Loader.js`, `ktx-parse.module.js`, `zstddec.module.js`) | MIT License | Bundled offline inside `android-companion-app/app/src/main/assets/viewer/lib/`. |
| **Google Draco** | Three.js `r170` glTF decoder (`draco_wasm_wrapper.js`, `draco_decoder.wasm`) | Apache License 2.0 | Bundled offline for Draco-compressed mobile stage `.glb` geometry. |
| **Basis Universal** | Three.js `r170` transcoder (`basis_transcoder.js`, `basis_transcoder.wasm`) | Apache License 2.0 | Bundled offline for `KHR_texture_basisu` `.ktx2` GPU-compressed mobile stage textures. |
| **@pixiv/three-vrm** | `3.x` (`three-vrm.module.min.js`) | MIT License | VRM 1.0 & VRMA playback in Android offline WebView. |
| **UniVRM / UniGLTF / VRM10** | `v0.128+` | MIT License | VRM 1.0, MToon10, SpringBone, and VRMA support in Unity 6 Desktop & Studio. |
| **Jetpack Compose / AndroidX / Kotlinx Serialization / Coroutines / ZXing** | See `android-companion-app/gradle/libs.versions.toml` | Apache License 2.0 | Android UI, WebViewAssetLoader, QR code generation, encrypted storage. |
| **Unity URP / TextMeshPro / InputSystem** | Unity `6000.6.11f1` | Unity Companion License | Desktop & Studio rendering and input pipelines. |

## Bundled Fonts

| Font Family | License | Location |
|---|---|---|
| **Plus Jakarta Sans** | SIL Open Font License 1.1 (OFL-1.1) | `unity-miyuki-desktop/Assets/Resources/Fonts/` |
| **Noto Sans JP** | SIL Open Font License 1.1 (OFL-1.1) | `unity-miyuki-desktop/Assets/Resources/Fonts/` |
| **Liberation Sans** | SIL Open Font License 1.1 (OFL-1.1) | Unity TextMeshPro resources |

## Optional Local AI, Voice, Mocap & 3D Tooling

| Component | License | Important Terms & Attribution Notes |
|---|---|---|
| **VOICEVOX Engine & Voice Characters** | **LGPL v3** (Engine) + per-character Terms of Use | Optional local loopback sidecar (`127.0.0.1:50021`) not bundled in repository. When streaming, recording, or publishing audio synthesized via VOICEVOX (e.g., over OBS Virtual Camera or MV Director), you **must display the required character credit** (e.g., `VOICEVOX:<Character Name>`) in accordance with each voicebank's license terms. |
| **Kokoro-82M** | Apache License 2.0 | Optional local loopback English TTS sidecar (`127.0.0.1:5002`). |
| **RTMW3D-x / MMPose / rtmlib** | Apache License 2.0 | Optional local GPU video-to-`.vrma` pose extraction (`tools/mocap/`). |
| **AIST++ Dance Motion Dataset (v1.0)** | **Creative Commons Attribution 4.0 International (CC BY 4.0)** | Curated real human 60 FPS 3D SMPL motion annotations (`tools/mocap/aist_curated/`, Google AI Perception Team, derived from the AIST Dance Video Database) retargeted to Miyuki's built-in multi-phrase dance routines (`miyuki_dance_animations.glb`). No original AIST video or audio files are bundled or redistributed. |
| **BiRefNet** (`1038lab/BiRefNet`) | MIT / Apache 2.0 | Optional background removal model (`tools/comfy3d/download_models.py`, pinned revision & SHA-256). |
| **TRELLIS** (`microsoft/TRELLIS-image-large`) | MIT License | Optional image-to-3D model (`tools/comfy3d/download_models.py`, pinned revision & SHA-256). |
| **Hunyuan3D-2.1** (`tencent/Hunyuan3D-2.1`) | **Tencent Hunyuan3D 2.1 Community License** | Optional local 3D generation weights (downloaded separately via `tools/comfy3d/download_models.py`). Subject to Tencent's Community License terms, including regional availability clauses (EU, UK, South Korea restrictions) and commercial MAU thresholds; review upstream `LICENSE` before commercial use. |
| **Python Test & Tooling Dependencies** (`pytest`, `numpy`, `scipy`, `pillow`, `av`, `jsonschema`) | MIT / BSD-3-Clause / HPND | Exact CI versions pinned in [requirements-ci.txt](requirements-ci.txt). |

## Character Asset Notice (`shiba_miyuki.vrm`)

- `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` (and Desktop/Studio counterparts) contain `VRMC_vrm.meta` metadata authored for personal/non-commercial fan-character companion research (`commercialUsage` metadata field must not be interpreted as a third-party IP grant for commercial redistribution of copyrighted anime likenesses). Users distributing custom builds should substitute their own original `.vrm` avatars via the built-in Custom Avatar Importer.
