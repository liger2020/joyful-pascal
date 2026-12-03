# Project: Shiba Miyuki Companion — Unity & Android Integration SDLC

## Architecture
- **Dual Runtime Pipeline**:
  - **Android WebView 3D Viewport**: High-performance Three.js r170 + `@pixiv/three-vrm` 1.0 engine rendering in `android-companion-app` on Google Pixel 10 Pro XL (Tensor G5, 120Hz LTPO display).
  - **Unity 6 Studio (`unity-miyuki-studio`)**: Unity 6000.6.5f1 URP project for asset authoring, GPU BlendShape baking, multi-layer humanoid animation controllers, and native runtime preview.
- **Unified Bridge Contract**:
  - 9 standard methods across Kotlin (`VrmViewportController.kt`), JavaScript (`window.CompanionBridge` in `index.html`), and C# (`MiyukiUnityBridge.cs` in Unity):
    `setExpression`, `setGesture`, `setViseme`, `setSpeaking`, `setBodyProportions`, `setCameraPreset`, `setEnvironmentPreset`, `setLookAtTarget`, `setArPassthrough`.
- **Concurrency & Serialization Guardrails**:
  - Exclusive filesystem lock on `unity-miyuki-studio` (`Temp/UnityLockfile`): strictly serialized Unity CLI/batchmode commands; zero concurrent `unity.exe` processes.
  - Exclusive Gradle lock: serialized `./gradlew` execution with Adoptium JDK 17 (`$env:JAVA_HOME = "C:\Users\super\.gradle\jdks\eclipse_adoptium-17-amd64-windows.2"`).
  - Exclusive file ownership partitions per worker.

## Feature Inventory
| # | Feature | Description | Milestone | Source |
|---|---------|-------------|-----------|--------|
| F1 | Unity 6 Studio Setup | Initialize `unity-miyuki-studio` with Unity 6000.6.5f1, configure `com.unity.pipeline` & batch scripts | M1 | Survey E1 |
| F2 | GPU BlendShapes Baking | Bake 4 body proportion deformers (`Body_Bust_Size`, `Body_Waist_Slim`, `Body_Hip_Width`, `Body_Thigh_Full`) into native glTF/VRM morph targets on `shiba_miyuki.vrm` | M1 | Survey E1 |
| F3 | GPU Morph Target Viewport | Upgrade `index.html` to update `mesh.morphTargetInfluences` in O(1) with CPU sculptor fallback | M1 | Survey E1 |
| F4 | SpringBone Physics Tuning | Configure sphere colliders (including missing node 130 hips) and tune stiffness/drag on all 15 VRMC_springBone chains | M1 | Survey E1 |
| F5 | Humanoid Rig & AnimatorController | Configure 54-bone rig with multi-layer AnimatorController (Base, Upper-Body Mask, Additive Head/Breathing, Visemes) | M2 | Survey E1 |
| F6 | Skeletal Animation Clips | Author and bake 7 keyframed clips (`Idle`, `Wave`, `Peace`, `Nod`, `Think`, `Bow`, `Headpat_React`) into `miyuki_animations.glb` | M2 | Survey E1 |
| F7 | Viewport AnimationMixer | Upgrade `index.html` with `THREE.AnimationMixer` and `fadeToAction(name, 0.25)` cross-fading | M2 | Survey E1 |
| F8 | Unity MiyukiIkController | Implement C# `OnAnimatorIK` Look-At / Touch IK solver in Unity | M2 | Survey E1 |
| F9 | Viewport Look-At & Touch IK | Implement damped bone-space Look-At IK + continuous touch drag + headpat detection in `index.html` | M2 | Survey E1 |
| F10 | Unity URP Toon Studio | Configure URP profile (Neutral tonemapping, Bloom 0.88/0.65, Vignette 0.24, DoF) & 3-point light rig | M3 | Survey E2 |
| F11 | Viewport Lighting Parity | Configure `index.html` Three.js NeutralToneMapping, MToon parametric rim fresnel glow, and CSS vignette | M3 | Survey E2 |
| F12 | Unified C# MiyukiUnityBridge | Implement `Assets/Scripts/MiyukiUnityBridge.cs` exposing the 9-method contract matching Kotlin & JS | M3 | Survey E2 |
| F13 | Bridge Sanitization & Clamping | Implement parameter clamping matrix, enum whitelists, and `JSONObject.quote` sanitization against script injection | M3 | Survey E2 |
| F14 | 3D Companion Room Backdrop | Author lightweight low-draw-call `miyuki_studio_room.glb` (<500KB) in `assets/models/` | M4 | Survey E3 |
| F15 | 5 Environment Mood Presets | Implement Studio Dark, Daylight Sun, Sunset Warmth, Midnight Neon, AR Desk Mode in Tab 0 & persist in `CompanionSettings` | M4 | Survey E3 |
| F16 | AR Camera Pass-Through Mode | Render camera preview behind transparent WebView with Three.js ground shadowcatcher plane | M4 | Survey E3 |
| F17 | Camera Privacy & Lifecycle | Declare CAMERA permission, prompt only on AR Desk Mode toggle, HUD privacy badge, immediate release on exit/pause/stop, fallback banner | M4 | Survey E3 |
| F18 | Production QA & APK Sync | Verify 100% unit tests pass, 0 lint errors/warnings, assembleDebug producing `Miyuki-Companion-Pixel10ProXL-debug.apk` | M4 | Survey E3 |

## Milestones
| # | Name | Scope | Dependencies | Status |
|---|------|-------|-------------|--------|
| M1 | Unity 6 Studio Setup & GPU Asset Baking Pipeline | Features F1, F2, F3, F4 | none | DONE |
| M2 | Humanoid Animator State Machine, Clips & IK | Features F5, F6, F7, F8, F9 | M1 | IN_PROGRESS (Remediation Complete) |
| M3 | URP Toon/Post-Processing & Unified Bridge | Features F10, F11, F12, F13 | M1, M2 | PLANNED |
| M4 | 3D Room Environment, AR Desk Mode & Final QA | Features F14, F15, F16, F17, F18 | M3 | PLANNED |

## Interface Contracts

### Kotlin `VrmViewportController.kt` ↔ JavaScript `window.CompanionBridge` ↔ C# `MiyukiUnityBridge.cs`
1. `setExpression(emotion: String)`: Whitelist `[neutral, happy, angry, sad, relaxed, surprised]`, default `neutral`.
2. `setGesture(gesture: String, durationSec: Float = 0f)`: Whitelist `[Idle, Wave, Peace, Nod, Think, Bow, Headpat_React]`, duration clamped `[0f, 60f]`.
3. `setViseme(vowel: String?, weight: Float = 0.85f)`: Whitelist `[aa, ih, ou, ee, oh, null]`, weight clamped `[0f, 1f]`.
4. `setSpeaking(speaking: Boolean)`: Boolean flag toggling lip-sync viseme generator.
5. `setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float)`: All 4 clamped `[0f, 1.5f]`.
6. `setCameraPreset(preset: String)`: Whitelist `[face, upper, full]`, default `upper`.
7. `setEnvironmentPreset(preset: String)`: Whitelist `[Studio Dark, Daylight Sun, Sunset Warmth, Midnight Neon, AR Desk Mode]`.
8. `setLookAtTarget(normX: Float, normY: Float, active: Boolean)`: Coordinates clamped `[-1f, 1f]`, boolean active flag.
9. `setArPassthrough(enabled: Boolean)`: Boolean flag toggling transparent background and shadowcatcher.

## Code Layout
- `unity-miyuki-studio/`: Unity 6000.6.5f1 studio project
  - `Assets/Scripts/`: `MiyukiUnityBridge.cs`, `MiyukiIkController.cs`, `Editor/MiyukiStudioBaker.cs`
  - `Assets/Models/`: Model assets, AnimatorControllers, AvatarMasks
  - `Assets/Settings/`: URP Assets, Volume Profiles
- `android-companion-app/app/src/main/`:
  - `assets/models/`: ONLY `shiba_miyuki.vrm` (with baked GPU BlendShapes), `miyuki_animations.glb`, `miyuki_studio_room.glb`
  - `assets/viewer/`: `index.html`, Three.js viewport and shaders
  - `kotlin/com/joyfulpascal/companion/`:
    - `ui/components/`: `VrmWebViewViewport.kt` (WebView bridge, transparent AR support)
    - `ui/main/`: `MainScreen.kt`, `MainScreenViewModel.kt` (Studio Tab 0, AR Desk Mode, camera privacy HUD)
    - `data/model/`: `CompanionModels.kt` (`CompanionSettings`)
    - `data/repository/`: `DataRepository.kt` (encrypted SharedPreferences persistence)
  - `AndroidManifest.xml`: CAMERA permission & optional camera feature
- `android-companion-app/app/src/test/java/`:
  - `com/joyfulpascal/companion/`: Unit tests, security adversarial tests, bridge contract tests
