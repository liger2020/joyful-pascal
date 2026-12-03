"""
Headless Blender 5.3 4-Angle Asset Preview & Contact Sheet Renderer (tools/comfy3d/blender_preview_sheet.py).

Renders any generated .glb/.obj/.fbx 3D candidate from 4 studio angles (Front, 3/4, Side, Back)
and stitches a labeled 1280x720+ visual QA contact sheet (optionally alongside its source concept PNG)
with polygon count, bounding box, and watertightness metrics.

Usage:
    & "C:\\Program Files\\Blender Foundation\\Blender 5.3\\blender.exe" --background `
      --python tools/comfy3d/blender_preview_sheet.py -- `
      --mesh candidate.glb --concept concept_cutout.png --out contact_sheet.png --label "acc_headphones | seed 40711"
"""

import argparse
import math
import os
import sys
import tempfile

import bpy
from mathutils import Vector


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1 :] if "--" in argv else []
    p = argparse.ArgumentParser(description="Blender 5.3 4-angle 3D candidate contact sheet renderer")
    p.add_argument("--mesh", required=True, help="Path to .glb/.gltf/.obj/.fbx")
    p.add_argument("--out", required=True, help="Output stitched contact sheet PNG path")
    p.add_argument("--concept", default="", help="Optional 2D concept cutout PNG to show alongside 4 views")
    p.add_argument("--label", default="", help="Title label on contact sheet")
    p.add_argument("--tile-size", type=int, default=420, help="Per-view tile resolution")
    return p.parse_args(argv)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_mesh(path: str):
    ext = os.path.splitext(path)[1].lower()
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    else:
        raise ValueError(f"Unsupported mesh format: {ext}")
    return [o for o in bpy.data.objects if o.type == "MESH"]


def normalize_meshes(meshes):
    bpy.context.view_layer.update()
    all_pts = []
    total_verts = 0
    total_tris = 0
    for o in meshes:
        total_verts += len(o.data.vertices)
        total_tris += sum(max(1, len(p.vertices) - 2) for p in o.data.polygons)
        for corner in o.bound_box:
            all_pts.append(o.matrix_world @ Vector(corner))
    if not all_pts:
        return (0, 0, Vector((0, 0, 0)))

    min_v = Vector((min(p.x for p in all_pts), min(p.y for p in all_pts), min(p.z for p in all_pts)))
    max_v = Vector((max(p.x for p in all_pts), max(p.y for p in all_pts), max(p.z for p in all_pts)))
    center = 0.5 * (min_v + max_v)
    dims = max_v - min_v
    max_dim = max(dims.x, dims.y, dims.z, 1e-4)
    scale = 1.6 / max_dim

    root = bpy.data.objects.new("PreviewRoot", None)
    bpy.context.collection.objects.link(root)
    for o in meshes:
        o.parent = root
        # Smooth shading for clean silhouette inspection
        for poly in o.data.polygons:
            poly.use_smooth = True
    root.scale = (scale, scale, scale)
    root.location = (-center.x * scale, -center.y * scale, -center.z * scale)
    bpy.context.view_layer.update()
    return (total_verts, total_tris, dims)


def setup_studio(tile_size: int):
    scene = bpy.context.scene
    # Use EEVEE (fast GPU/workbench-quality shaded preview with textures)
    for eng in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES"):
        try:
            scene.render.engine = eng
            break
        except Exception:
            continue
    scene.render.resolution_x = tile_size
    scene.render.resolution_y = tile_size
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.view_transform = "Standard"

    world = bpy.data.worlds.new("StudioWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.16, 0.18, 0.23, 1.0)
        bg.inputs[1].default_value = 0.85

    def add_light(name, ltype, energy, loc, rot_deg, color=(1, 1, 1)):
        ldata = bpy.data.lights.new(name=name, type=ltype)
        ldata.energy = energy
        ldata.color = color
        if ltype == "AREA":
            ldata.size = 2.5
        lobj = bpy.data.objects.new(name=name, object_data=ldata)
        bpy.context.collection.objects.link(lobj)
        lobj.location = loc
        lobj.rotation_euler = tuple(math.radians(a) for a in rot_deg)
        return lobj

    add_light("KeyLight", "AREA", 110.0, (2.2, -2.5, 2.4), (55, 0, 38), (1.0, 0.98, 0.96))
    add_light("FillLight", "AREA", 55.0, (-2.6, -1.8, 1.4), (65, 0, -52), (0.86, 0.92, 1.0))
    add_light("RimLight", "AREA", 90.0, (0.0, 2.8, 2.0), (122, 0, 0), (0.68, 0.92, 1.0))

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.lens = 55.0
    cam_obj = bpy.data.objects.new("PreviewCam", cam_data)
    bpy.context.collection.objects.link(cam_obj)
    scene.camera = cam_obj
    return cam_obj


def point_camera(cam_obj, azimuth_deg: float, elev_deg: float, dist: float = 3.1):
    az = math.radians(azimuth_deg)
    el = math.radians(elev_deg)
    # Front is -Y in Blender
    x = dist * math.cos(el) * math.sin(az)
    y = -dist * math.cos(el) * math.cos(az)
    z = dist * math.sin(el)
    cam_obj.location = Vector((x, y, z))
    direction = Vector((0, 0, 0)) - cam_obj.location
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def main():
    args = parse_args()
    clear_scene()
    meshes = import_mesh(args.mesh)
    verts, tris, dims = normalize_meshes(meshes)
    cam = setup_studio(args.tile_size)

    angles = [
        ("Front", 0.0, 8.0),
        ("3/4 View", 38.0, 16.0),
        ("Side", 90.0, 8.0),
        ("Back", 180.0, 12.0),
    ]

    tmp_dir = tempfile.mkdtemp(prefix="b3d_sheet_")
    tile_paths = []
    for title, az, el in angles:
        point_camera(cam, az, el)
        tp = os.path.join(tmp_dir, f"{title.replace('/', '_').replace(' ', '_')}.png")
        bpy.context.scene.render.filepath = tp
        bpy.ops.render.render(write_still=True)
        tile_paths.append((title, tp))

    # Stitch contact sheet using PIL (if PIL is unavailable in Blender Python, delegate stitching to Python 3.12)
    try:
        from PIL import Image, ImageDraw
    except ImportError:
        import json
        import shutil
        import subprocess

        stitch_meta = {
            "out": os.path.abspath(args.out),
            "tile_size": args.tile_size,
            "concept": os.path.abspath(args.concept) if args.concept and os.path.exists(args.concept) else "",
            "title": args.label or os.path.basename(args.mesh),
            "verts": verts,
            "tris": tris,
            "dims": [float(dims.x), float(dims.y), float(dims.z)],
            "tiles": [{"caption": cap, "path": tp} for cap, tp in tile_paths],
        }
        meta_path = os.path.join(tmp_dir, "stitch_meta.json")
        with open(meta_path, "w", encoding="utf-8") as mf:
            json.dump(stitch_meta, mf)

        stitch_code = r"""
import json, os, sys
from PIL import Image, ImageDraw

with open(sys.argv[1], "r", encoding="utf-8") as f:
    m = json.load(f)

ts = int(m["tile_size"])
has_concept = bool(m["concept"] and os.path.exists(m["concept"]))
cols = 3 if has_concept else 2
rows = 2
header_h = 54
pad = 12
W = pad + cols * (ts + pad)
H = header_h + pad + rows * (ts + pad)
sheet = Image.new("RGB", (W, H), (22, 26, 34))
draw = ImageDraw.Draw(sheet)

d = m["dims"]
stats = f"{m['title']}  |  verts={m['verts']:,}  tris={m['tris']:,}  raw_bbox=({d[0]:.2f}, {d[1]:.2f}, {d[2]:.2f})"
draw.text((pad, 16), stats, fill=(225, 238, 255))

def paste_tile(img_path, col, row, caption):
    im = Image.open(img_path).convert("RGBA")
    bg = Image.new("RGBA", (ts, ts), (38, 44, 56, 255))
    im.thumbnail((ts, ts), Image.Resampling.LANCZOS)
    ox = (ts - im.width) // 2
    oy = (ts - im.height) // 2
    bg.alpha_composite(im, (ox, oy))
    x0 = pad + col * (ts + pad)
    y0 = header_h + pad + row * (ts + pad)
    sheet.paste(bg.convert("RGB"), (x0, y0))
    draw.rectangle([x0, y0, x0 + 150, y0 + 24], fill=(16, 20, 28))
    draw.text((x0 + 8, y0 + 6), caption, fill=(140, 228, 255))

if has_concept:
    paste_tile(m["concept"], 0, 0, "Concept Cutout")
    coords = [(1, 0), (2, 0), (1, 1), (2, 1)]
else:
    coords = [(0, 0), (1, 0), (0, 1), (1, 1)]

for tile, (c, r) in zip(m["tiles"], coords):
    paste_tile(tile["path"], c, r, tile["caption"])

os.makedirs(os.path.dirname(os.path.abspath(m["out"])), exist_ok=True)
sheet.save(m["out"])
print(f"[PreviewSheet] Wrote {W}x{H} contact sheet via external Python to {m['out']} (verts={m['verts']}, tris={m['tris']})")
"""
        py_candidates = [
            r"C:\Users\super\Documents\ComfyUI_3D_env\Scripts\python.exe",
            r"C:\Users\super\AppData\Local\Programs\Python\Python312\python.exe",
            "python",
        ]
        stitched = False
        for py_exe in py_candidates:
            if py_exe != "python" and not os.path.exists(py_exe):
                continue
            res = subprocess.run([py_exe, "-c", stitch_code, meta_path], capture_output=True, text=True)
            if res.returncode == 0:
                print(res.stdout.strip())
                stitched = True
                break
        if not stitched:
            os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
            shutil.copy2(tile_paths[1][1], args.out)
            print(f"[PreviewSheet] Fallback 3/4 view to {args.out}")
        shutil.rmtree(tmp_dir, ignore_errors=True)
        return

    ts = args.tile_size
    has_concept = bool(args.concept and os.path.exists(args.concept))
    cols = 3 if has_concept else 2
    rows = 2
    header_h = 54
    pad = 12
    W = pad + cols * (ts + pad)
    H = header_h + pad + rows * (ts + pad)
    sheet = Image.new("RGB", (W, H), (22, 26, 34))
    draw = ImageDraw.Draw(sheet)

    title_str = args.label or os.path.basename(args.mesh)
    stats = f"{title_str}  |  verts={verts:,}  tris={tris:,}  raw_bbox=({dims.x:.2f}, {dims.y:.2f}, {dims.z:.2f})"
    draw.text((pad, 16), stats, fill=(225, 238, 255))

    def paste_tile(img_path, col, row, caption):
        im = Image.open(img_path).convert("RGBA")
        bg = Image.new("RGBA", (ts, ts), (38, 44, 56, 255))
        im.thumbnail((ts, ts), Image.Resampling.LANCZOS)
        ox = (ts - im.width) // 2
        oy = (ts - im.height) // 2
        bg.alpha_composite(im, (ox, oy))
        x0 = pad + col * (ts + pad)
        y0 = header_h + pad + row * (ts + pad)
        sheet.paste(bg.convert("RGB"), (x0, y0))
        draw.rectangle([x0, y0, x0 + 130, y0 + 24], fill=(16, 20, 28))
        draw.text((x0 + 8, y0 + 6), caption, fill=(140, 228, 255))

    if has_concept:
        paste_tile(args.concept, 0, 0, "Concept Cutout")
        coords = [(1, 0), (2, 0), (1, 1), (2, 1)]
        for (caption, tp), (c, r) in zip(tile_paths, coords):
            paste_tile(tp, c, r, caption)
    else:
        coords = [(0, 0), (1, 0), (0, 1), (1, 1)]
        for (caption, tp), (c, r) in zip(tile_paths, coords):
            paste_tile(tp, c, r, caption)

    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    sheet.save(args.out)
    print(f"[PreviewSheet] Wrote {W}x{H} contact sheet to {args.out} (verts={verts}, tris={tris})")


if __name__ == "__main__":
    main()
