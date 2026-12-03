# VRoid Studio Co-Pilot & VRM 1.0 Export Guide

Use this checklist when guiding the user through the 5-minute VRoid Studio creation or customization step.

## 1. Setup & Quick Quality Tips
1. Open **VRoid Studio** -> **Create New -> Female** (or open an existing `.vroid` project).
2. Save a source `.vroid` file immediately via **File -> Save** so sliders remain editable later.
3. **Out-of-range slider trick:** Click any numeric slider box and type values outside the slider UI bounds (e.g., `115` or `-20`) for sharper anime eye/chin silhouettes.
4. **Face & Skin:** Keep nose geometry delicate (check the **Side** view with right-mouse drag). Import `iris_aaa_2k.png` under **Face -> Iris -> Custom -> Edit Texture -> Import**, and `blush_makeup_2k.png` under **Face -> Cheek** (or **Skin**).
5. **4-Layer Layered Hair:** Build hair in **Front (bangs)**, **Side (hime-cut cheek locks)**, **Back (long silhouette)**, and **Extra Strands** (thin wispy temple/tip strands so hair does not read as a helmet). Verify hair bone groups under **Hairstyle -> Hair Bounce**.
6. **Outfit:** Use clean base garments matching the palette in `palette_swatches.png` (complex 3D accessories like capelets or hairpins are added cleanly in Blender afterward).

## 2. Mandatory VRM 1.0 Export Settings

Click **Export -> Export as VRM** and set **every** toggle below exactly as listed:

| Export Setting | Required Value | Why It Matters Downstream |
| :--- | :--- | :--- |
| **VRM Version** | **VRM 1.0** | Matches Blender VRM Add-on (`VRMC_vrm`), Unity `UniVRM10` (`MToon10`), and `@pixiv/three-vrm` 1.0 |
| **Reduce Polygons** | **OFF** | Preserves smooth curvature around eyes, jawline, fingertips, and hair tips |
| **Delete Transparent Meshes** | **ON** | Removes hidden body triangles under clothes so skin never pokes through |
| **Combine Hair Meshes** | **ON** | Simplifies hair SpringBone hierarchy and reduces draw calls |
| **Reduce Materials / Merge All** | **OFF** | **Critical:** keeps Face, Body, Hair, Eyelash, and Outfit materials separate so Blender/Unity can assign smoothed face normals and per-material colored outlines |
| **Texture Resolution** | **Original (2048x2048)** | Retains crisp iris highlights and fabric trim linework |

## 3. Target Output Path
Ask the user to export directly to the project's staged input path (e.g., `refs/<character>_vroid.vrm`) and reply when done so automated Blender 5.2 refinement can begin.
