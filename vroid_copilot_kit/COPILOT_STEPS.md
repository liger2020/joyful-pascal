# 5-Minute VRoid Studio Co-Pilot Checklist — Miyuki_Style_Preset

**Target Design:** Anime female magic-high-school student inspired by Mahouka Koukou no Rettousei, long flowing dark-blue hime-cut hair with snowflake hairpins, violet-blue anime eyes, wearing a fitted white and mint-green First High School blazer dress with a shoulder capelet and pleated skirt

## Prepared Assets in This Folder
- `palette_swatches.png` — Exact color swatches to copy into VRoid Studio
- `iris_aaa_2k.png` — Custom 2048x1024 anime iris texture with catchlights & limbal ring
- `blush_makeup_2k.png` — Soft 2048x2048 anime cheek blush & cheek highlight overlay

## Quick VRoid Studio Setup (~5 Minutes)
1. **Start Base:** Open **Create New -> Female**, then immediately **File -> Save** your `.vroid` project.
2. **Face & Eyes (`#FFEADF`, `#4F6DF5`):**
   - Shape refined anime jawline & delicate nose (orbit to **Side** view to verify nose profile).
   - Under **Face -> Eye Iris -> Custom -> Edit Texture -> Import**, load `iris_aaa_2k.png`.
   - Under **Face -> Cheek**, optionally import `blush_makeup_2k.png` (or adjust built-in blush softly).
   - *Tip:* Click numeric slider boxes to type values beyond default bounds if needed.
3. **Layered Hair (`#161B2E`):**
   - Build in 4 layers: **Front** (bangs), **Side** (hime-cut cheek locks), **Back** (long hair), plus **Extra Strands** (thin wispy strands near temples & tips).
   - Open **Hairstyle -> Hair Bounce** and confirm long hair bone groups are assigned.
4. **Body Proportions:**
   - Target height `7.5` heads, slim waist `0.75`, slender shoulders `0.88`.
   - *(Dynamic `Body_Bust_Size`, `Body_Waist_Slim`, `Body_Hip_Width`, `Body_Thigh_Full` sliders will be auto-baked after export.)*
5. **Base Outfit (`#F8FAFC`, `#6EE7B7`):**
   - Pick a fitted white blazer/top + mint-accented pleated skirt + dark thigh-high stockings + loafers.
   - *(Custom 3D shoulder capelet and crystal snowflake hairpins can be added automatically in Blender afterward.)*

## CRITICAL Export as VRM Settings
Click **Export (top-right) -> Export as VRM** with these exact toggles:
- **VRM Version:** `VRM 1.0`
- **Reduce Polygons:** `OFF`
- **Delete Transparent Meshes:** `ON`
- **Combine Hair Meshes:** `ON`
- **Reduce Materials / Merge All:** `OFF` *(Crucial so Face, Body, Hair, Eyelash, and Outfit stay separate!)*
- **Texture Size:** `Original (2048x2048)`

Save the exported file to `refs/shiba_miyuki_vroid.vrm` (or your target `refs/<character>_vroid.vrm`) and tell Antigravity **"Exported"**.
