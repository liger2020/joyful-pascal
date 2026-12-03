# AAA Anime Lookdev Reference (Blender 5.3, MToon10 & Unity URP)

## 1. Smoothed Anime Face Normals (Shape-Key Safe)
Raw vertex normals around an anime nose bridge and cheek ridge produce jagged triangular shadows under directional lights.
* **Never** apply a `DATA_TRANSFER` modifier directly onto a VRM `Face` mesh inside Blender—the `Face` mesh carries 15–52 VRM facial/viseme shape keys and `bpy.ops.object.modifier_apply` fails on meshes with shape keys.
* Instead, compute smooth ellipsoid normals centered slightly behind the head bounding box (`center = bbox_center + back_offset`), exclude alpha-blended eyelashes/brows/highlights/inner mouth polygons, blend `v.normal.lerp(ellipsoid_normal, 0.75).normalized()` for facial skin vertices, and write split normals via `mesh.normals_split_custom_set_from_vertices(normals)`.

## 2. MToon10 (`VRMC_materials_mtoon`) Material Presets

| Material Role | `shadingToonyFactor` | `shadingShiftFactor` | `shadeColorFactor` (RGB) | `outlineWidthMode` / `Width` | `outlineColorFactor` (RGB) | Extras |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **Face Skin** | `0.90` | `-0.05` | `[0.96, 0.85, 0.84]` | `worldCoordinates` / `0.00045` | `[0.25, 0.12, 0.11]` | Outline mask (`0.37` inner face, `1.0` outer jaw), subtle rim `[0.14, 0.24, 0.32]` |
| **Body Skin** | `0.89` | `-0.05` | `[0.95, 0.84, 0.83]` | `worldCoordinates` / `0.0009` | `[0.26, 0.13, 0.12]` | Soft warm peach shadow, Fresnel power `4.8` |
| **Hair** | `0.88` | `-0.03` | `[0.38, 0.42, 0.58]` | `worldCoordinates` / `0.0008` | `[0.02, 0.03, 0.09]` | Subtle angel-ring MatCap (`matcapFactor = [0.16, 0.20, 0.34]`), rim `[0.08, 0.14, 0.28]` |
| **Uniform / Outfit** | `0.90` | `-0.04` | `[0.80, 0.87, 0.94]` | `worldCoordinates` / `0.0010` | `[0.06, 0.17, 0.18]` | Crisp cel step, tinted teal/navy outline |
| **Lashes / Sheer (`BLEND`)** | `0.80–0.90` | `0.0–0.1` | `[1.0, 1.0, 1.0]` | `none` / `0.0` | — | Never render outlines on `BLEND` alpha cards |

## 3. Unity URP & 3-Point Anime Lighting
* **Tonemapping:** `Neutral` (preserves clean skin tones and mint/white uniform values without ACES hue shift).
* **Bloom:** Threshold `~1.05`, Intensity `~0.65`, Scatter `~0.65` (gives eye catchlights and crystal accessories a soft glow without blowing out white fabric).
* **3-Point Rig:** Warm directional Key (`1.0, 0.98, 0.96`), cool directional Fill (`0.86, 0.92, 1.0`) with shadows off, and colored back Rim (`0.43, 0.91, 0.72` or character accent) to separate dark hair from dark backgrounds.

## 4. Natural Anime Pose & 30-Finger Curl
Stiff horizontal arms or flat plank fingers break immersion faster than low poly counts:
* Lower upper arms ~70–73 deg from T-pose with a slight forward elbow flex (`x = -0.08 rad`) and inward forearm rotation (`y = ±0.16 rad`).
* Apply cascading finger curls across **all 30 finger bones** (both left and right hands) in the base `Idle` layer:
  * **Thumb:** `0.24 rad`, **Index:** `0.28 rad`, **Middle:** `0.38 rad`, **Ring:** `0.48 rad`, **Little:** `0.58 rad` (mirrored sign between right `+z` and left `-z` character space), with gentle chest breathing (`±0.018 rad`).

## 5. Modular Outfits, Skin Outlines & Wrist-Safe Cloth Morphs
* **Skin vs. Clothing Outline Width:** Keep runtime `isSkin` outline width thin (`~0.0019` world units rather than `>=0.0030`) so close-ups and modular sleeveless/cuff boundaries do not produce heavy dark seams.
* **Outfit-Scoped Skin Occlusion:** When rigging multiple built-in outfits on one VRM, pair each outfit toggle with scoped skin occlusion/morphs and avoid placing opaque proximal cuff rims directly over exposed limb skin caps.
* **Distal Cuff Pullback Safety:** Keep desk-resting lace/sleeve pullback morphs strictly distal to `J_Bip_Hand` (never crossing the wrist pivot) to prevent upward cuff folding or ballooning, and lock additive organic sway on resting shoulders/arms/hands during desk-rest poses.

## 6. URP Dual-Camera SDF UI & Modal Framing
* **Sharp HUD Over Depth-of-Field Bokeh:** Render `TextMeshProUGUI` SDF HUD elements on a dedicated orthographic URP `Overlay` camera above scene `DepthOfField`, backed by a 2-pass Dual-Kawase frosted blur pass rather than blurring the HUD itself.
* **Modal Framing Offset:** Shift the main camera target laterally (`~+0.16m X`) while right-hand modals are open so panels never cover the avatar's face.

## 7. Camera & External Motion State Restoration
* **Pre-Dance Camera Cache:** When transitioning from seated/desk mode into standing dance mode, cache the active camera preset/sub-preset and switch to the dance camera *before* toggling `SetSeatedMode(false)` so exiting dance or compact overlay mode restores exact pre-dance desk framing.
* **Looping External Motion Cameras:** Wrap external `.vmd` camera evaluation with `Mathf.Repeat(timeSeconds, durationSeconds)` so looping choreography never freezes the camera at clip end.

## 8. HSR/ZZZ Hybrid URP Shaders (`_SpecMaskMap`, Hair Normals & Prop Baking)
For AAA anime lookdev in Unity 6 URP while preserving VRM 1.0 MToon10 compatibility:
* **ZZZ Channel-Packed `_SpecMaskMap` (Linear Import Required):**
  * `R` = **Metallic mask** (`0.0` matte cloth/knit/leather, `0.75–1.0` gold/silver hardware, buckles, brooches, metallic piping).
  * `G` = **Gloss / Specular sharpness** (`0.12–0.22` knit wool, `0.30–0.42` twill uniform/Oxford cotton, `0.55–0.75` leather/satin, `0.90–0.98` crystal/polished metal).
  * `B` = **Crease Ambient Occlusion** (baked fold/pleat/welt cavity AO; never paint dark shadow stripes into base albedo!).
  * Always import `Assets/Resources/Textures/SpecMasks/*_specmask.png` with `sRGBTexture = false` (`MiyukiSpecMaskImportPostprocessor`) so gamma lifting does not wash out metallic/gloss thresholds.
  * Runtime bridge (`MiyukiUnityBridge.ApplyAnimeMToonPolish`) auto-binds `Resources.Load<Texture2D>("Textures/SpecMasks/" + cleanKey + "_specmask")` alongside per-material `_BumpScale` (Honor Uniform `0.26`, Dress Shirt `0.24`, Crystal Idol `0.38`, Cozy Knit `0.40`, Honor Boots `0.42`, Accessories/Metals `0.58`, Hair `0.68`).
* **Hero Hair (`MiyukiAAAAnimeHair` + 2K UV-Aligned Strand Normals):**
  * Pair a 2048px UV-aligned anisotropic strand normal map (stored in VRM image slot `miyuki_hair_nml_512.png` for backward compatibility) with Kajiya-Kay dual-lobe angel-ring specular highlights (`_AngelRingIntensity`, `_AngelRingShift`, `_SecondaryRingIntensity`) while keeping brow-through-bangs (`JoyfulPascal/MToon10Bangs`, `JoyfulPascal/MToon10BrowThroughBangs`) and eye-lens transparency (`JoyfulPascal/MiyukiGlassLens`) intact.
* **Crystalline Sheer Overlay (`MiyukiAAAAnimeSheer`):**
  * Always keep Pass 1 (`SheerDepthPrepass`, `ColorMask 0`, `ZWrite On`, `AlphaClip`) ahead of Pass 2 (`UniversalForward`, `Blend SrcAlpha OneMinusSrcAlpha`) so multi-layered transparent skirt/gown folds never self-sort violently.
  * **Serialized `_Cutoff` Trap:** UniVRM MToon10 materials serialize `_Cutoff = 0.5`; when swapping onto `JoyfulPascal/AAAAnimeSheer`, explicitly reset `mat.SetFloat("_Cutoff", 0.04f)` in `MiyukiUnityBridge.ApplyAnimeMToonPolish`, otherwise translucent sheer skirts and crystal ribbons (`alpha <= 0.50`) will be clipped into jagged edges.
  * Add an HSR iridescent pearl-cyan-lavender Fresnel rim shimmer and subtle lace highlight glint on top of scrubbed snowflake embroidery alpha (scrub all dark/grey anti-aliased fringe pixels down to `alpha > 0.02` so zero dark specks surface at `_Cutoff = 0.04`).
* **TRELLIS.2 Desk Hero Props Under `JoyfulPascal/AnimeCelToon`:**
  * Keep all desk/room props strictly on `JoyfulPascal/AnimeCelToon` (zero URP/Lit or Standard fallback). Enable backward-compatible tangent-space `_BumpMap` + `_BumpScale` (default `0.0` so flat lightmapped room geometry stays identical; `0.28` porcelain, `0.30` plushie, `0.36` metallic CAD pedestals). Unpack via URP's `UnpackNormalScale` (`UnpackNormalMapRGorAG`) which natively handles both raw uncompressed linear RGB GLB normals and DXT5nm, and triangulate normal-mapped prop meshes before glTF export so Blender emits MikkTSpace `TANGENT` attributes.
  * **Naming Guardrail:** Avoid naming opaque metallic CAD pedestal materials `Mat_Holo_Cad*` if the scene populator detects `"holo_cad"` as a transparent hologram shader trigger—use `Mat_CadTerminal_Metallic` so the base stays opaque cel-shaded metal beneath the translucent hologram beam.
* **Cycles Selected-to-Active Emit-Redirect Baking & MToon De-lighting:**
  * Blender Cycles `DIFFUSE` color baking returns pure black (`0,0,0`) on high-metallic (`Metallic >= 0.9`) TRELLIS.2 / Hunyuan3D source PBR materials. Before baking albedo from high-poly generated `.glb` assets, redirect each source material's Base Color socket into an `Emission` shader (`Strength = 1.0`) and bake `EMIT` instead of `DIFFUSE`.
  * Sanitize ray-miss normal pixels (`nz < 0.48` on VRM bakes / `nz < 0.52` on desk props, i.e. encoded `B < 0.74–0.76`) to flat tangent neutral `[128, 128, 255]`, run iterative edge-pixel UV gutter dilation to prevent mipmap seam bleeding, and apply pure-numpy luminance-flattened MToon de-lighting (`delight_strength ~0.55–0.62`) so directional baked shadows from generative 3D textures do not clash with Unity URP's live 3-point cel lighting.
