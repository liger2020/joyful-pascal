# E2E Test Infra: Shiba Miyuki Companion

## Test Philosophy
- Opaque-box, requirement-driven SDLC verification.
- Methodology: Category-Partition + Boundary Value Analysis (BVA) + Pairwise Combinatorial Testing + Real-World Workload Testing on Google Pixel 10 Pro XL.
- Verification commands:
  - Unit tests: `$env:JAVA_HOME = "C:\Users\super\.gradle\jdks\eclipse_adoptium-17-amd64-windows.2"; cd android-companion-app; .\gradlew.bat testDebugUnitTest`
  - Lint: `$env:JAVA_HOME = "C:\Users\super\.gradle\jdks\eclipse_adoptium-17-amd64-windows.2"; cd android-companion-app; .\gradlew.bat lintDebug`
  - APK build: `$env:JAVA_HOME = "C:\Users\super\.gradle\jdks\eclipse_adoptium-17-amd64-windows.2"; cd android-companion-app; .\gradlew.bat assembleDebug`
  - Unity batchmode: `& "C:\Program Files\Unity\Hub\Editor\6000.6.5f1\Editor\Unity.exe" -projectPath "c:\Users\super\Documents\antigravity\joyful-pascal\unity-miyuki-studio" -batchmode -nographics -quit -logFile -`

## Feature Inventory & Test Mapping
| # | Feature | Milestone | Tier 1 (Feature) | Tier 2 (Boundary) | Tier 3 (Cross-Feature) | Tier 4 (Real-World) |
|---|---------|-----------|:----------------:|:-----------------:|:----------------------:|:-------------------:|
| F1 | Unity 6 Studio Setup | M1 | ✓ | ✓ | ✓ | ✓ |
| F2 | GPU BlendShapes Baking | M1 | ✓ | ✓ | ✓ | ✓ |
| F3 | GPU Morph Target Viewport | M1 | ✓ | ✓ | ✓ | ✓ |
| F4 | SpringBone Physics Tuning | M1 | ✓ | ✓ | ✓ | ✓ |
| F5 | Humanoid Rig & Animator | M2 | ✓ | ✓ | ✓ | ✓ |
| F6 | Skeletal Animation Clips | M2 | ✓ | ✓ | ✓ | ✓ |
| F7 | Viewport AnimationMixer | M2 | ✓ | ✓ | ✓ | ✓ |
| F8 | Unity MiyukiIkController | M2 | ✓ | ✓ | ✓ | ✓ |
| F9 | Viewport Look-At & Touch IK | M2 | ✓ | ✓ | ✓ | ✓ |
| F10 | Unity URP Toon Studio | M3 | ✓ | ✓ | ✓ | ✓ |
| F11 | Viewport Lighting Parity | M3 | ✓ | ✓ | ✓ | ✓ |
| F12 | Unified C# MiyukiUnityBridge | M3 | ✓ | ✓ | ✓ | ✓ |
| F13 | Bridge Sanitization & Clamping | M3 | ✓ | ✓ | ✓ | ✓ |
| F14 | 3D Room Backdrop Asset | M4 | ✓ | ✓ | ✓ | ✓ |
| F15 | 5 Environment Mood Presets | M4 | ✓ | ✓ | ✓ | ✓ |
| F16 | AR Camera Pass-Through Mode | M4 | ✓ | ✓ | ✓ | ✓ |
| F17 | Camera Privacy & Lifecycle | M4 | ✓ | ✓ | ✓ | ✓ |
| F18 | Production QA & APK Sync | M4 | ✓ | ✓ | ✓ | ✓ |

## Test Architecture
- **Tier 1 (Feature Coverage)**: Validates each bridge method, morph target, animation state, and environment preset with nominal inputs.
- **Tier 2 (Boundary & Corner Cases)**: Validates boundary values (0.0f, 1.0f, 1.5f), numeric anomalies (`NaN`, `Infinity`, negative durations), invalid enums, and rapid switching.
- **Tier 3 (Cross-Feature Interactions)**: Validates concurrent gesture + viseme speaking + look-at touch tracking + environment switching + body deformation without crashing or clipping.
- **Tier 4 (Real-World Application Scenarios)**:
  1. Full companion interaction session: Idle -> User touches head -> Look-at tracks touch -> Headpat_React gesture triggers -> Viseme speech responds.
  2. Studio customization session: Adjust all 4 body sliders -> Switch through all 5 environment presets -> Switch camera views (`face`, `upper`, `full`).
  3. AR Desk Mode session: Toggle AR Desk Mode -> Camera preview activates -> Ground shadowcatcher visible -> App backgrounded (`ON_PAUSE`) -> Camera immediately released -> App restored -> Camera reconnects -> Toggle off -> Reverts to Studio Dark.
  4. Privacy & Security session: Deny camera permission -> Status banner displayed -> Fallback to Studio Dark -> Verify 0 disk frames written and 0 network packets sent.
  5. Cold start & persistence: Save settings -> Kill process -> Re-launch app -> Verify AES-256-GCM decryption restores environment preset and body sliders accurately.

## Coverage Thresholds
- Tier 1: ≥5 test cases per feature area.
- Tier 2: ≥5 boundary/corner test cases per feature area.
- Tier 3: Pairwise coverage across major feature interactions.
- Tier 4: ≥5 realistic end-user companion scenarios.
