# Joyful Pascal — Local ComfyUI 3D + Blender 5.3 + Unity 6 AAA Character Upgrade Plan

This document is the authoritative 3-round roadmap for upgrading **Shiba Miyuki** (`shiba_miyuki.vrm` in `unity-miyuki-desktop` & `unity-miyuki-studio`) and her Cozy Study Desk hero props using a **100% local AI + Blender 5.3 + Unity 6 URP** modular AAA pipeline inspired by **Honkai: Star Rail (HSR) / Zenless Zone Zero (ZZZ)**.

Each round is executed in a bounded, independent milestone session with before/after visual QA (`read_file` on `1280x720+` renders) and full 5-suite verification before advancing to the next round.

---

## 1. Locked Workstation & Environment Specification

| Component | Locked Specification |
| :--- | :--- |
| **GPU / CPU / RAM** | NVIDIA RTX 4070 Ti (12 GB VRAM), Intel i7-13700KF, 31.8 GB RAM |
| **OS / Python** | Windows, Python `3.12.10` (`C:\Users\super\AppData\Local\Programs\Python\Python312\python.exe`) |
| **3D / Game Engines** | Blender `5.3.0` (`C:\Program Files\Blender Foundation\Blender 5.3\blender.exe`), Unity `6000.6.11f1` |
| **Existing ComfyUI Desktop** | App: `C:\Users\super\AppData\Local\Programs\ComfyUI\resources\ComfyUI` (v0.18.2), User Data: `C:\Users\super\Documents\ComfyUI` (`.venv` / Wan 2.1–2.2 kept **100% untouched**) |
| **Isolated 3D Venv** | `C:\Users\super\Documents\ComfyUI_3D_env` (`torch==2.8.0+cu128`, `torchvision==0.23.0+cu128`, matching `cp312` prebuilt CUDA wheels for `o_voxel`, `flex_gemm`, `cumesh`, `nvdiffrast`, `flash_attn`, `custom_rasterizer`, `mesh_inpaint_processor`) |
| **Isolated 3D Base Dir** | `C:\Users\super\Documents\ComfyUI_3D_base` (`custom_nodes`, `input`, `output`, `temp`, `user`) |
| **Shared Model Pool** | `C:\Users\super\Documents\ComfyUI\models\` via `tools/comfy3d/extra_model_paths.yaml` (reuses existing `hunyuan_3d_v2.1.safetensors`, `hunyuan3d-dit-v2-mv-turbo_fp16.safetensors`, `clip_vision_h.safetensors` + open HF downloads) |
| **ComfyUI 3D Port & Launcher** | `http://127.0.0.1:8189` via `tools/comfy3d/launch_comfy3d_ui.ps1` (`--lowvram`, `PYTORCH_CUDA_ALLOC_CONF=expandable_segments:True`, sequential `POST /free` unloading) |

### 100% Local AI Model Stack
1. **Illustrious-XL** (open HF `.safetensors` in `models/checkpoints/`): Flat-lit anime concepts & 2K texture sheets (eyes, hair strands, fabric details).
2. **BiRefNet (`ZhengPeng7/BiRefNet`) / RMBG**: Clean non-gated foreground alpha segmentation prior to 3D reconstruction.
3. **TRELLIS.2 (`microsoft/TRELLIS.2-4B`)**: Sharp hard-surface, thin-shell, and metallic accessories/props (Headphones, Glasses frame, Bloom Crests, Desk Hero Props). Runs natively with CUDA `o_voxel` / `flex_gemm` / `cumesh` / `nvdiffrast` / `flash_attn` + CPU offloading tuned for 12 GB VRAM (`512³`/`1024³` cascade).
4. **Hunyuan3D v2.1 (`tencent/Hunyuan3D-2.1` Geometry + PBR Paint)**: Organic garments, layered dresses, cable-knit sweaters, boots. Runs sequentially (`Shape` -> `POST /free` -> `Paint`) with `custom_rasterizer`, `mesh_inpaint_processor`, and low-VRAM CPU offloading.
5. **Blender 5.3 + Python Bakery (`scripts/bake_character_2_0.py`)**: Retopology/decimation to game budgets, clean UV packing, high-to-low tangent-space Normal/AO/SpecMask baking, MToon albedo de-lighting, exact LBS weight transfer & corrective morph preservation, VRM 1.0 export & integrity verification.

---

## 2. Art Direction (HSR / ZZZ Hybrid) & Modular VRM Architecture

- **Face / Skin / Eyes / Hair (HSR Luminous Anime)**:
  - Warm luminous porcelain-peach cel-shaded skin (`MiyukiAAAAnimeFace.shader`), coral SSS terminator, delicate warm-rose outline, crisp dynamic hair-bang depth shadow.
  - Sparkling 2K jewel-grade VTuber / Blue Archive / HSR eyes (`MiyukiAAAAnimeEye.shader` + `MiyukiAAAAnimeEyeHighlight.shader`) with multi-layer iris refraction, starlight micro-sparkle, and shape-key-safe sculpted 3D upper lashes.
  - Glossy midnight-indigo hair (`MiyukiAAAAnimeHair.shader` + `MiyukiMToonBangs.shader`) with live 2K strand normal sampling (`_BumpMap`), dual-lobe shifted-tangent Kajiya-Kay angel-ring sheen, and crisp ZZZ back rim separation so hair never crushes to flat black.
- **Outfits & Hard-Surface Accessories (ZZZ Stylized PBR Contrast)**:
  - Backward-compatible `_SpecMaskMap` (`R=Metallic, G=Gloss/Roughness, B=Crease AO`) + `_SpecMaskStrength` on `MiyukiAAAAnimeToon.shader`, paired with crisp baked fabric/knit/leather/enamel normal maps and sharp back rim light.
- **Modular Rig Preservation**:
  - Retain Miyuki's exact 54-bone humanoid rig (30 fingers), 20 facial/viseme morphs + 5 micro-expressions, `>= 22` VRMC_springBone chains, 4 built-in Wardrobe 3.0 outfits + 2 modular accessories, all 6 proportion/drape morphs (`Body_Bust_Size`, `Body_Waist_Slim`, `Body_Hip_Width`, `Body_Thigh_Full`, `Sit_Chair_Drape`, `Lean_Desk_Drape`), Option 1 Visible-Hands ASMR, and all 71 Unity scripts.

---

## 3. Protected Contracts & Workspace Guardrails (All 3 Rounds)

1. **Zero Concurrent GPU Engines**: Never run ComfyUI while `Unity.exe` is open; always run `POST /free` and stop ComfyUI 3D before launching Unity. Never run two `Unity.exe` instances concurrently (`@(Get-Process Unity -ErrorAction SilentlyContinue).Count -eq 0`).
2. **GPU Context Required**: Never pass `-nographics` to Unity PlayMode tests or render captures.
3. **Temp Logs Only**: Direct all Unity `-logFile` and `-testResults` to `$env:TEMP` (`0` `unity_*.log` files in repo root).
4. **Desktop / Studio Parity**: Keep all shared shaders, `MiyukiUnityBridge.cs`, `shiba_miyuki.vrm`, and desk props synchronized across `unity-miyuki-desktop` and `unity-miyuki-studio`.
5. **Android VRM Lock**: Never touch `android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm` (SHA256: `2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF`).
6. **Studio URP Baseline Contract**: Preserve all 11 `Baseline*` constants in `unity-miyuki-studio/Assets/Scripts/MiyukiUrpSetup.cs`.
7. **UI P/Invoke Boundary**: Keep `unity-miyuki-desktop/Assets/Scripts/UI/*.cs` free of `DllImport`.
8. **Option 1 Visible-Hands ASMR**: Preserve `Desk_HeadRest_ASMR_Loop`, hiding `HoloKeyboard` during `AsmrHeadRest`, wrist-safe cuffs (`Lean_Desk_Drape`), resting-limb sway lock during speech, and unobstructed subtitles.
9. **Wardrobe & Rig Contracts (`Phase1112WardrobeTests.cs` & `Phase12CharacterAndStageTests.cs`)**:
   - Preserve all 16 `SkinnedMeshRenderer` names (`Body`, `Face`, `Body_Skin_Calves`, `Body_Skin_KnitThighs`, `Body_Skin_IdolLimbs`, `Miyuki_Uniform`, `Miyuki_Sheer`, `Miyuki_Boots_Honor`, `Miyuki_Outfit_DressShirt`, `Miyuki_Outfit_CozyKnit`, `Miyuki_Outfit_CrystalIdol`, `Miyuki_Acc_Glasses`, `Miyuki_Acc_Headphones`, `Miyuki_BloomCrests`, `Miyuki_CheekBlush`, `Miyuki_HairBoots`).
   - Preserve `Sit_Chair_Drape` and `Lean_Desk_Drape` on all 5 outfit meshes (`Miyuki_Uniform`, `Miyuki_Sheer`, `Miyuki_Outfit_DressShirt`, `Miyuki_Outfit_CozyKnit`, `Miyuki_Outfit_CrystalIdol`).
   - Preserve `JoyfulPascal/MiyukiGlassLens` shader on `Miyuki_Acc_Glasses` lens material.
   - Preserve `JoyfulPascal/MToon10Bangs` on `miyuki.hair_bangs` and `JoyfulPascal/MToon10BrowThroughBangs` on `miyuki.face_brow_lash`.
   - Preserve `>= 22` SpringBone chains and `>= 13` collider groups.
   - Preserve zero unweighted / `neutral_bone` vertices on all Wardrobe 3.0 meshes.
   - Preserve `JoyfulPascal/AnimeCelToon` (zero URP/Lit or Standard) and all required child names on `CozyStudyDeskRoot`.
10. **Verification Gate**: Inspect regenerated `1280x720+` PNGs via `read_file` and run all 5 verification suites cleanly **after** the final edit of each round.

---

## 4. Round-by-Round Execution Plan

### Round 1 — Infrastructure, HSR/ZZZ Shaders, Hero Face/Eyes/Hair & TRELLIS.2 Accessories

#### Phase 1A: Isolated Local ComfyUI 3D Stack & Two-Stage Pipeline
1. Guard missing `norton-root-ca.pem` in `.agents/skills/joyful-pascal-verification/SKILL.md`.
2. Build isolated `C:\Users\super\Documents\ComfyUI_3D_env` (Python 3.12 + `torch==2.8.0+cu128` + ComfyUI requirements) and isolated `C:\Users\super\Documents\ComfyUI_3D_base` without touching `C:\Users\super\Documents\ComfyUI\.venv` or `custom_nodes`.
3. Install custom nodes (`ComfyUI-Trellis2`, `ComfyUI-Hunyuan3d-2-1`, `ComfyUI-BiRefNet`/RMBG) and prebuilt `cp312` `cu128` `torch 2.8.0` wheels (`o_voxel`, `flex_gemm`, `cumesh`, `nvdiffrast`, `flash_attn`, `custom_rasterizer`, `mesh_inpaint_processor`, `triton-windows`).
4. Run real native CUDA kernel smoke tests via `tools/comfy3d/verify_cuda_stack.py` (verifying GPU execution for both TRELLIS.2 and Hunyuan3D-2.1 Paint extensions).
5. Download open HF weights into shared `C:\Users\super\Documents\ComfyUI\models\`:
   - `Illustrious-XL` checkpoint (`models/checkpoints/`)
   - `ZhengPeng7/BiRefNet`
   - `microsoft/TRELLIS.2-4B` (+ open DINOv3 vision encoder mirror if needed)
   - `tencent/Hunyuan3D-2.1` (`hunyuan3d-dit-v2-1` + `hunyuan3d-paintpbr-v2-1`)
6. Author `tools/comfy3d/extra_model_paths.yaml`, `tools/comfy3d/launch_comfy3d_ui.ps1` (port `8189`, Unity guard, browser open option, `-Stop` unload helper), reusable API workflows in `tools/comfy3d/workflows/`, config-driven `aaa_asset_manifest.json`, `tools/comfy3d/comfy_api.py`, `tools/comfy3d/blender_preview_sheet.py`, `tools/comfy3d/run_stage1_generate.py` (`--mode manual` & `--mode auto`), and `tools/comfy3d/run_stage2_integrate.py`.

#### Phase 1B: HSR/ZZZ Shaders + Hero Face/Eyes/Hair + TRELLIS.2 Accessories
1. **Unity HSR/ZZZ Shader Upgrades (Desktop + Studio byte-identical parity)**:
   - `MiyukiAAAAnimeHair.shader` & `MiyukiMToonBangs.shader`: Wire `_BumpMap` normal sampling + tangent-space perturbation into cel shading and dual-lobe Kajiya-Kay angel-ring sheen; enhance HSR indigo highlight richness & ZZZ back-rim separation.
   - `MiyukiAAAAnimeFace.shader`: Refine coral SSS terminator, warm peach cheek/nose luminance, hair shadow blending, and subtle lip sheen.
   - `MiyukiAAAAnimeEye.shader`: Upgrade cornea parallax depth, multi-ring sapphire-violet jewel luminescence, starlight prism pulse, and crisp meniscus glint.
   - `MiyukiAAAAnimeToon.shader`: Add backward-compatible `_SpecMaskMap` + `_SpecMaskStrength` (R=Metal, G=Gloss, B=AO) for ZZZ sharp metallic/accessory & fabric contrast, plus crisp normal-mapped creases & rim lighting.
   - `MiyukiUnityBridge.cs` (Desktop + Studio): Enable `_BumpScale` on hair/bangs/textured accessories/outfits and bind/configure `_SpecMaskStrength` & specular tuning cleanly inside `ApplyAnimeMToonPolish`.
2. **Hero Face / Eyes / Hair + 2K Hair Normals + 3D Lashes**:
   - Replace 1 KB `miyuki_hair_nml_512.png` with rich anti-moire 2048x2048 UV-aligned strand + braid normal map and upgrade hair albedo to 2K HSR indigo-midnight strand detail.
   - Upgrade `miyuki_hero_face_2k.png` to jewel-grade 2K Blue Archive / HSR eyes (radial iris fibers, limbal depth, faceted pupil, starlight catchlights) + warm HSR skin & delicate lip highlight.
   - Sculpt shape-key-safe 3D upper eyelashes on `Face` (`miyuki.face_brow_lash`) preserving Basis and all 20 shape keys (`blink`, `blinkLeft`, `blinkRight`, `happy`, `sleepyHalfLid`, etc.).
3. **TRELLIS.2 Hard-Surface Accessories (Stage 1 Auto-QA + Stage 2 Integration)**:
   - Generate multi-seed concepts (Illustrious-XL -> BiRefNet) + 3D meshes (TRELLIS.2) + Blender 5.3 4-angle contact sheets for:
     - `Miyuki_Acc_Headphones` (Studio Headphones + glowing cyan snowflake emblems)
     - `Miyuki_Acc_Glasses` (Sleek silver filigree half-rim frame paired with `JoyfulPascal/MiyukiGlassLens` curved lenses)
     - `Miyuki_BloomCrests` (Ornate 3D eight-petal snowflake-blossom metallic-enamel crests) + sculpted 3D snowflake hairpins & braided gold tassels (`miyuki.tassel_metallic`)
   - Visually inspect every Stage 1 contact sheet via `read_file`; re-roll any flawed seeds automatically.
   - Run Stage 2 Blender 5.3 retopo/UV/Normal+AO+SpecMask baking/MToon de-lighting/rigging -> `scripts/bake_character_2_0.py` VRM export + integrity checks -> sync to Unity Desktop & Studio -> stop ComfyUI 3D -> Unity GPU showcase renders -> inspect before/after PNGs via `read_file` -> full 5-suite verification + guardrail audit.

---

### Round 2 — Hunyuan3D v2.1 Organic Outfits (`CrystalIdol` & `CozyKnit`) *(Execute in Fresh Session)*

#### Phase 2A: Crystal Idol Stage Dress (`Miyuki_Outfit_CrystalIdol`) Rebuild
- **Stage 1 (`run_stage1_generate.py --round 2 --assets crystal_idol_dress,crystal_idol_boots`)**:
  - Generate flat-lit HSR/ZZZ anime idol stage dress & crystal-heeled idol boots concepts via `Illustrious-XL` + `BiRefNet`.
  - Reconstruct 3D garment shell & boots sequentially via `Hunyuan3D v2.1` (`Shape` -> `POST /free` -> `Paint` with low-VRAM CPU offload on RTX 4070 Ti 12 GB).
  - Inspect Blender 5.3 4-angle contact sheets via `read_file`; re-roll defective seeds until silhouettes, layered pleated skirt volume, crystal snowflake waist brooch, and boot heels look clean.
- **Stage 2 (`run_stage2_integrate.py --round 2`)**:
  - Blender 5.3 retopology to target poly budget (`~12k–18k` tris total), clean non-overlapping 2K UV layout, high-to-low tangent-space Normal (`miyuki_crystal_idol_nml_2k.png`), AO, and ZZZ `_SpecMaskMap` (`R=metallic trim/brooch`, `G=satin/crystal gloss`, `B=pleat crease AO`), plus MToon de-lighting.
  - Preserve exact material slots (`miyuki.outfit_crystal_idol`, `miyuki.outfit_crystal_brooch`, `miyuki.outfit_crystal_ribbon`), translucent SpringBone ribbon tails (`IdolRibbon_L/R`, `IdolSkirt_F/B`), `Body_Skin_IdolLimbs` occlusion boundaries, and all 6 morphs (`Body_Bust_Size`, `Body_Waist_Slim`, `Body_Hip_Width`, `Body_Thigh_Full`, `Sit_Chair_Drape`, `Lean_Desk_Drape`) with zero unweighted/`neutral_bone` verts.

#### Phase 2B: Cozy Knit Loungewear (`Miyuki_Outfit_CozyKnit`) Rebuild + Round 2 QA
- **Stage 1 (`run_stage1_generate.py --round 2 --assets cozy_knit_cardigan,cozy_knit_slippers`)**:
  - Generate flat-lit cream/sage cable-knit off-shoulder cardigan, pleated lounge skirt, knit knee socks, and fleece slippers concepts via `Illustrious-XL` + `BiRefNet`.
  - Reconstruct via `Hunyuan3D v2.1` Geometry + Paint sequentially (`POST /free` between models).
  - Inspect 4-angle contact sheets via `read_file`; re-roll until cable-knit relief, wooden buttons, collar drape, and cuffs are crisp.
- **Stage 2 & Round 2 Verification**:
  - Blender 5.3 retopo, 2K UV & high-to-low cable-knit Normal + AO + SpecMask baking, MToon de-lighting, exact `offshoulder_knit_weights` / `skirt_bone_weights` / `leg_bone_weights` rigging.
  - **Strict Option 1 Visible-Hands ASMR Guarantee**: Cuff ends terminate cleanly proximal to `J_Bip_L/R_Hand` with smooth inward-rolled lips and `Lean_Desk_Drape` >= 80 wrist pullback so bare hands and fingernails rest unobstructed on the desk with zero sleeve-over-wrist clipping or dark outline artifacts.
  - Preserve all 6 morphs and `Body_Skin_KnitThighs` occlusion boundaries.
  - Export VRM via `scripts/bake_character_2_0.py`, sync to Desktop & Studio, stop ComfyUI 3D, capture Unity GPU renders (`wardrobe_crystal_idol_standing.png`, `wardrobe_cozy_knit_headphones_asmr.png`, `dance_crystal_holo_stage.png`, `phase4_asmr_headrest_closeup.png`), inspect via `read_file`, and run full 5-suite verification + guardrail audit.

---

### Round 3 — Honor Uniform Polish, TRELLIS.2 Desk Hero Props & Skill Documentation *(Execute in Fresh Session)*

#### Phase 3A: Honor Uniform & Boots AAA Polish (`Miyuki_Uniform`, `Miyuki_Sheer`, `Miyuki_Boots_Honor`)
- Upgrade `Miyuki_Uniform` 2K normal map (`miyuki_uniform_nml_2k.png`) + `_SpecMaskMap` (crisp pleated wool-blend sheen, emerald piping contrast, gold trim specular, clean seam/pocket/button micro-normals) and polish `Miyuki_Sheer` crystalline lace embroidery alpha + soft iridescent rim.
- Rebuild/polish `Miyuki_Boots_Honor` using `Hunyuan3D v2.1` / `TRELLIS.2` high-detail leather ankle/mid-calf academy boots (sculpted welt sole, subtle buckle/zipper hardware, crisp leather crease normals + `_SpecMaskMap` gloss contrast), preserving all 6 morphs, `Body_Skin_Calves` boundary, and seated floor contact.
- Preserve `Miyuki_Outfit_DressShirt` crisp cotton weave normal + emerald cuff trim consistency.

#### Phase 3B: TRELLIS.2 Desk Hero Props (`miyuki_cozy_study_desk.glb`) + Skill Docs + Final Verification
- **Stage 1 & 2 Desk Hero Props**:
  - Generate via `Illustrious-XL` -> `BiRefNet` -> `TRELLIS.2` with 4-angle visual QA:
    1. `Prop_Teacup` & `Prop_Saucer`: Delicate porcelain snowflake-rimmed teacup & matching saucer with sculpted handle & rim detail.
    2. `Prop_Plushie`: Adorable stylized anime Shiba Inu / bunny desk mascot plushie with soft stitched seam normals and emerald ribbon bow.
    3. Sculpted CAD Device / Magic Notebook accent prop (`Holo_MagicCad` pedestal / academy CAD terminal).
  - Integrate cleanly into `scripts/author_cozy_study_desk.py` -> rebuild `unity-miyuki-desktop/Assets/Models/miyuki_cozy_study_desk.glb` & `unity-miyuki-studio/Assets/Models/miyuki_cozy_study_desk.glb`, keeping **every required child name** (`Desk_Chair`, `Desk_Body`, `HoloMonitor_Main`, `HoloMonitor_Sub`, `HoloKeyboard`, `Prop_Saucer`, `Prop_Teacup`, `Prop_DeskLamp`, `Prop_Plushie`, `DeskLampLight`) and **`JoyfulPascal/AnimeCelToon` exclusively** (zero URP/Lit or Standard shaders).
- **Update Reusable Skill Documentation**:
  - Update `.agents/skills/anime-vrm-studio/SKILL.md` and `.agents/skills/anime-vrm-studio/references/mtoon10-urp-lookdev.md` to document the reusable local ComfyUI 3D (TRELLIS.2 / Hunyuan3D-2.1 / Illustrious-XL) two-stage pipeline, `aaa_asset_manifest.json` schema, HSR/ZZZ `_SpecMaskMap` & hair normal shader lookdev, and 12 GB VRAM sequential execution discipline.
- **Final Round 3 QA**:
  - Stop ComfyUI 3D, regenerate all Unity Desktop & Studio showcase renders (`phase1_*`, `phase2_*`, `phase4_*`, `wardrobe_*`, `dance_*`, `unity_studio_*`), inspect all regenerated PNGs via `read_file`, and run the complete 5-suite verification + guardrail audit cleanly after the final edit.
