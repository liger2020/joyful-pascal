"""
Stage 1 Generator for Joyful Pascal AAA 3D Asset Pipeline (tools/comfy3d/run_stage1_generate.py).

Config-driven orchestration (reads aaa_asset_manifest.json):
  1. Ensures isolated ComfyUI 3D server (127.0.0.1:8189) is running (refuses if Unity.exe is open).
  2. Generates flat-lit anime concepts (Illustrious-XL) + foreground alpha cutouts (BiRefNet-general).
  3. Calls POST /free to release 2D weights from 12 GB VRAM before loading 3D models.
  4. Generates 3D candidate meshes via TRELLIS.2-4B-FP8 (hard-surface/accessories) or Hunyuan3D-2.1 (organic outfits).
  5. Calls POST /free after each 3D generation.
  6. Renders labeled 4-angle Blender 5.3 contact sheets (Front, 3/4, Side, Back + Concept Cutout).
  7. Writes stage1_selection.json supporting BOTH:
     - --mode manual : pauses for human visual review & selection before Stage 2
     - --mode auto   : pre-selects best geometric candidate and prints sheet paths for agent/human read_file QA
     - --reroll <asset_id>:<seed> : generates an extra seed candidate and updates stage1_selection.json
"""

import argparse
import copy
import json
import os
import shutil
import struct
import subprocess
import sys
import time

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(os.path.dirname(SCRIPT_DIR))
sys.path.insert(0, SCRIPT_DIR)

from comfy_api import Comfy3DClient

BLENDER_EXE = r"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"
LAUNCHER_PS1 = os.path.join(SCRIPT_DIR, "launch_comfy3d_ui.ps1")
WORKFLOWS_DIR = os.path.join(SCRIPT_DIR, "workflows")
DEFAULT_MANIFEST = os.path.join(REPO_ROOT, "aaa_asset_manifest.json")
DEFAULT_OUT_DIR = os.path.join(REPO_ROOT, "renders", "aaa_stage1")


def load_json(path: str) -> dict:
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def save_json(path: str, data: dict) -> None:
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, indent=2)


def inspect_glb_stats(glb_path: str) -> dict:
    """Fast header/accessor inspection of a .glb for automated sanity scoring."""
    try:
        with open(glb_path, "rb") as f:
            magic, ver, _ = struct.unpack("<III", f.read(12))
            if magic != 0x46546C67 or ver != 2:
                return {"valid": False, "verts": 0, "tris": 0, "bytes": os.path.getsize(glb_path)}
            jlen, _ = struct.unpack("<II", f.read(8))
            gltf = json.loads(f.read(jlen).decode("utf-8"))
        verts = 0
        tris = 0
        has_tex = len(gltf.get("images", [])) > 0
        for mesh in gltf.get("meshes", []):
            for prim in mesh.get("primitives", []):
                pos_idx = prim.get("attributes", {}).get("POSITION")
                if pos_idx is not None:
                    verts += gltf["accessors"][pos_idx]["count"]
                idx_acc = prim.get("indices")
                if idx_acc is not None:
                    tris += gltf["accessors"][idx_acc]["count"] // 3
                elif pos_idx is not None:
                    tris += gltf["accessors"][pos_idx]["count"] // 3
        return {
            "valid": verts >= 100 and tris >= 100,
            "verts": verts,
            "tris": tris,
            "has_texture": has_tex,
            "bytes": os.path.getsize(glb_path),
        }
    except Exception as exc:
        return {"valid": False, "verts": 0, "tris": 0, "error": str(exc)}


def extract_saved_images(history_entry: dict, node_id: str) -> list[dict]:
    outputs = history_entry.get("outputs", {})
    node_out = outputs.get(str(node_id), {})
    return node_out.get("images", [])


def find_newest_glb(output_root: str, prefix_subpath: str, started_after: float) -> str:
    """Locates the newest exported .glb under ComfyUI output directory matching prefix."""
    search_dir = os.path.join(output_root, os.path.dirname(prefix_subpath))
    stem = os.path.basename(prefix_subpath)
    candidates = []
    for root in (search_dir, output_root):
        if not os.path.isdir(root):
            continue
        for dp, _, files in os.walk(root):
            for fn in files:
                if not fn.lower().endswith(".glb"):
                    continue
                fp = os.path.join(dp, fn)
                mtime = os.path.getmtime(fp)
                if mtime >= started_after - 2.0 and (stem.lower() in fn.lower() or dp.startswith(search_dir)):
                    candidates.append((mtime, fp))
    if not candidates:
        raise FileNotFoundError(f"No exported .glb found under {output_root} matching '{prefix_subpath}'")
    candidates.sort(key=lambda x: x[0], reverse=True)
    return candidates[0][1]


def generate_concept_and_cutout(
    client: Comfy3DClient,
    manifest: dict,
    asset: dict,
    seed: int,
    asset_dir: str,
) -> tuple[str, str]:
    wf = copy.deepcopy(load_json(os.path.join(WORKFLOWS_DIR, "illustrious_concept_birefnet.json")))
    wf["1"]["inputs"]["ckpt_name"] = manifest["comfy3d"]["illustrious_checkpoint"]
    wf["2"]["inputs"]["text"] = asset["concept_prompt"]
    wf["3"]["inputs"]["text"] = asset["concept_negative"]
    wf["5"]["inputs"]["seed"] = int(seed)
    wf["7"]["inputs"]["filename_prefix"] = f"aaa_stage1/{asset['id']}_s{seed}_raw"
    wf["8"]["inputs"]["model"] = manifest["comfy3d"]["birefnet_model"]
    wf["9"]["inputs"]["filename_prefix"] = f"aaa_stage1/{asset['id']}_s{seed}_cutout"

    print(f"  [Stage1/2D] Generating Illustrious-XL concept + BiRefNet cutout ({asset['id']} seed={seed}) ...", flush=True)
    hist = client.queue_and_wait(wf, timeout_sec=360)

    raw_imgs = extract_saved_images(hist, "7")
    cut_imgs = extract_saved_images(hist, "9")
    if not raw_imgs or not cut_imgs:
        raise RuntimeError(f"Concept/BiRefNet workflow produced no images for {asset['id']} seed={seed}")

    raw_dst = os.path.join(asset_dir, f"seed_{seed}_concept.png")
    cut_dst = os.path.join(asset_dir, f"seed_{seed}_cutout.png")
    client.download_output_image(raw_imgs[0]["filename"], raw_imgs[0].get("subfolder", ""), raw_dst)
    client.download_output_image(cut_imgs[0]["filename"], cut_imgs[0].get("subfolder", ""), cut_dst)
    return raw_dst, cut_dst


def generate_3d_trellis2(
    client: Comfy3DClient,
    manifest: dict,
    asset: dict,
    seed: int,
    cutout_png: str,
    asset_dir: str,
) -> str:
    uploaded = client.upload_image(cutout_png)
    wf = copy.deepcopy(load_json(os.path.join(WORKFLOWS_DIR, "trellis2_img_to_3d.json")))
    c3d = manifest["comfy3d"]
    ov = asset.get("trellis2_overrides", {})

    wf["1"]["inputs"]["image"] = uploaded
    wf["3"]["inputs"]["modelname"] = c3d.get("trellis2_model", "visualbruno/TRELLIS.2-4B-FP8")
    wf["3"]["inputs"]["backend"] = c3d.get("trellis2_attn_backend", "flash_attn")
    wf["3"]["inputs"]["sparse_backend"] = c3d.get("trellis2_attn_backend", "flash_attn")
    wf["3"]["inputs"]["conv_backend"] = c3d.get("trellis2_conv_backend", "flex_gemm")
    wf["3"]["inputs"]["low_vram"] = True
    wf["3"]["inputs"]["keep_models_loaded"] = False

    wf["4"]["inputs"]["seed"] = int(seed)
    wf["4"]["inputs"]["pipeline_type"] = ov.get("pipeline_type", c3d.get("trellis2_pipeline_type", "1024_cascade"))
    wf["4"]["inputs"]["sparse_structure_steps"] = int(ov.get("sparse_structure_steps", 12))
    wf["4"]["inputs"]["shape_steps"] = int(ov.get("shape_steps", 12))
    wf["4"]["inputs"]["texture_steps"] = int(ov.get("texture_steps", 12))

    wf["5"]["inputs"]["target_face_num"] = int(ov.get("target_face_num", 100000))
    wf["5"]["inputs"]["texture_size"] = int(ov.get("texture_size", 1024))

    prefix = f"aaa_stage1/{asset['id']}_s{seed}_trellis2"
    wf["6"]["inputs"]["filename_prefix"] = prefix

    t0 = time.time()
    print(f"  [Stage1/3D] Running TRELLIS.2 ({wf['3']['inputs']['modelname']}, {wf['4']['inputs']['pipeline_type']}) for {asset['id']} seed={seed} ...", flush=True)
    client.queue_and_wait(wf, timeout_sec=900)

    glb_src = find_newest_glb(os.path.join(client.base_dir, "output"), prefix, t0)
    glb_dst = os.path.join(asset_dir, f"seed_{seed}_raw.glb")
    shutil.copy2(glb_src, glb_dst)
    return glb_dst


def generate_3d_hunyuan21(
    client: Comfy3DClient,
    manifest: dict,
    asset: dict,
    seed: int,
    cutout_png: str,
    asset_dir: str,
) -> str:
    uploaded = client.upload_image(cutout_png)

    # Step A: Shape generation
    wf_shape = copy.deepcopy(load_json(os.path.join(WORKFLOWS_DIR, "hunyuan3d_2_1_shape.json")))
    wf_shape["1"]["inputs"]["image"] = uploaded
    wf_shape["3"]["inputs"]["seed"] = int(seed)
    prefix = f"aaa_stage1/{asset['id']}_s{seed}_hy3d21_shape"
    wf_shape["7"]["inputs"]["filename_prefix"] = prefix

    t0 = time.time()
    print(f"  [Stage1/3D] Running Hunyuan3D-2.1 Shape for {asset['id']} seed={seed} ...", flush=True)
    client.queue_and_wait(wf_shape, timeout_sec=900)
    shape_glb = find_newest_glb(os.path.join(client.base_dir, "output"), prefix, t0)
    client.free_vram()

    # Step B: Paint generation (isolated after POST /free for 12 GB VRAM)
    wf_paint = copy.deepcopy(load_json(os.path.join(WORKFLOWS_DIR, "hunyuan3d_2_1_paint.json")))
    wf_paint["1"]["inputs"]["image"] = uploaded
    wf_paint["2"]["inputs"]["glb_path"] = shape_glb
    wf_paint["4"]["inputs"]["seed"] = int(seed)
    out_stem = f"aaa_stage1_{asset['id']}_s{seed}_painted"
    wf_paint["6"]["inputs"]["output_mesh_name"] = out_stem

    t1 = time.time()
    print(f"  [Stage1/3D] Running Hunyuan3D-2.1 Paint for {asset['id']} seed={seed} ...", flush=True)
    client.queue_and_wait(wf_paint, timeout_sec=900)
    painted_glb = find_newest_glb(os.path.join(client.base_dir, "output"), out_stem, t1)

    glb_dst = os.path.join(asset_dir, f"seed_{seed}_raw.glb")
    shutil.copy2(painted_glb, glb_dst)
    return glb_dst


def render_contact_sheet(mesh_path: str, concept_path: str, sheet_path: str, label: str) -> None:
    cmd = [
        BLENDER_EXE,
        "--background",
        "--python",
        os.path.join(SCRIPT_DIR, "blender_preview_sheet.py"),
        "--",
        "--mesh",
        mesh_path,
        "--concept",
        concept_path,
        "--out",
        sheet_path,
        "--label",
        label,
    ]
    res = subprocess.run(cmd, check=False, capture_output=True, text=True)
    if res.returncode != 0 or not os.path.exists(sheet_path):
        raise RuntimeError(f"Blender preview sheet failed for {mesh_path}:\n{res.stdout}\n{res.stderr}")


def run_candidate(client: Comfy3DClient, manifest: dict, asset: dict, seed: int, out_dir: str, force: bool = False, concepts_only: bool = False) -> dict:
    asset_dir = os.path.join(out_dir, asset["id"])
    os.makedirs(asset_dir, exist_ok=True)
    concept_png = os.path.join(asset_dir, f"seed_{seed}_concept.png")
    cutout_png = os.path.join(asset_dir, f"seed_{seed}_cutout.png")
    glb_path = os.path.join(asset_dir, f"seed_{seed}_raw.glb")
    sheet_png = os.path.join(asset_dir, f"seed_{seed}_sheet.png")

    if force or not (os.path.exists(concept_png) and os.path.exists(cutout_png)):
        concept_png, cutout_png = generate_concept_and_cutout(client, manifest, asset, seed, asset_dir)
        client.free_vram()
    else:
        print(f"  [Stage1/2D] Reusing existing concept/cutout for {asset['id']} seed={seed}", flush=True)

    if concepts_only:
        return {
            "seed": int(seed),
            "concept_png": os.path.relpath(concept_png, REPO_ROOT).replace("\\", "/"),
            "cutout_png": os.path.relpath(cutout_png, REPO_ROOT).replace("\\", "/"),
            "raw_glb": os.path.relpath(glb_path, REPO_ROOT).replace("\\", "/") if os.path.exists(glb_path) else None,
            "contact_sheet_png": os.path.relpath(sheet_png, REPO_ROOT).replace("\\", "/") if os.path.exists(sheet_png) else None,
            "stats": inspect_glb_stats(glb_path) if os.path.exists(glb_path) else {"valid": False, "verts": 0, "tris": 0},
        }

    if force or not os.path.exists(glb_path):
        gen = asset.get("generator", "trellis2")
        if gen == "trellis2":
            glb_path = generate_3d_trellis2(client, manifest, asset, seed, cutout_png, asset_dir)
        elif gen == "hunyuan3d_2_1":
            glb_path = generate_3d_hunyuan21(client, manifest, asset, seed, cutout_png, asset_dir)
        else:
            raise ValueError(f"Unsupported generator: {gen}")
        client.free_vram()
    else:
        print(f"  [Stage1/3D] Reusing existing GLB for {asset['id']} seed={seed}", flush=True)

    if force or not os.path.exists(sheet_png):
        label = f"{asset['id']} | {asset['generator']} | seed {seed}"
        render_contact_sheet(glb_path, cutout_png, sheet_png, label)

    stats = inspect_glb_stats(glb_path)
    return {
        "seed": int(seed),
        "concept_png": os.path.relpath(concept_png, REPO_ROOT).replace("\\", "/"),
        "cutout_png": os.path.relpath(cutout_png, REPO_ROOT).replace("\\", "/"),
        "raw_glb": os.path.relpath(glb_path, REPO_ROOT).replace("\\", "/"),
        "contact_sheet_png": os.path.relpath(sheet_png, REPO_ROOT).replace("\\", "/"),
        "stats": stats,
    }


def score_candidate(cand: dict) -> float:
    st = cand.get("stats", {})
    if not st.get("valid", False):
        return -1.0
    score = 100.0
    if st.get("has_texture"):
        score += 20.0
    tris = st.get("tris", 0)
    if 2000 <= tris <= 250000:
        score += 15.0
    score += min(10.0, tris / 20000.0)
    return score


def main() -> int:
    parser = argparse.ArgumentParser(description="Stage 1: Generate concepts, 3D meshes, and 4-angle QA sheets")
    parser.add_argument("--manifest", default=DEFAULT_MANIFEST)
    parser.add_argument("--round", type=int, default=1, help="Filter manifest assets by round number")
    parser.add_argument("--assets", default="", help="Comma-separated asset IDs override")
    parser.add_argument("--mode", choices=["manual", "auto"], default="auto")
    parser.add_argument("--reroll", action="append", default=[], help="Extra seed override like acc_headphones:40999")
    parser.add_argument("--select", action="append", default=[], help="Force selected seed like acc_headphones:40729")
    parser.add_argument("--out-dir", default=DEFAULT_OUT_DIR)
    parser.add_argument("--force", action="store_true", help="Regenerate even if files exist")
    parser.add_argument("--concepts-only", action="store_true", help="Only generate 2D Illustrious-XL concepts & BiRefNet cutouts for fast visual gating before 3D")
    parser.add_argument("--only-seeds", action="append", default=[], help="Restrict generation for an asset to specific seeds like acc_headphones:40711")
    parser.add_argument("--stop-after", action="store_true", help="Stop ComfyUI 3D server cleanly upon completion")
    args = parser.parse_args()

    manifest = load_json(args.manifest)
    char_cfg_rel = manifest.get("character_config")
    char_cfg_path = os.path.join(REPO_ROOT, char_cfg_rel) if char_cfg_rel else ""
    if char_cfg_path and os.path.exists(char_cfg_path):
        char_cfg = load_json(char_cfg_path)
        print(f"[Stage1] Loaded character_config: {char_cfg.get('character_name', os.path.basename(char_cfg_path))}", flush=True)
    c3d = manifest["comfy3d"]
    client = Comfy3DClient(host=c3d.get("host", "127.0.0.1"), port=int(c3d.get("port", 8189)))

    # Parse rerolls & manual selections
    reroll_map: dict[str, list[int]] = {}
    for item in args.reroll:
        aid, s = item.split(":", 1)
        reroll_map.setdefault(aid.strip(), []).append(int(s.strip()))

    forced_select: dict[str, int] = {}
    for item in args.select:
        aid, s = item.split(":", 1)
        forced_select[aid.strip()] = int(s.strip())

    only_seeds_map: dict[str, list[int]] = {}
    for item in args.only_seeds:
        aid, s = item.split(":", 1)
        only_seeds_map.setdefault(aid.strip(), []).append(int(s.strip()))

    # Filter target assets
    wanted_ids = {x.strip() for x in args.assets.split(",") if x.strip()}
    target_assets = []
    for a in manifest["assets"]:
        if wanted_ids:
            if a["id"] in wanted_ids:
                target_assets.append(a)
        elif int(a.get("round", 1)) == args.round:
            target_assets.append(a)

    if not target_assets:
        print("No matching assets found in manifest.", file=sys.stderr)
        return 1

    # Load existing selection file if present so partial rerolls merge cleanly
    sel_path = os.path.join(args.out_dir, "stage1_selection.json")
    selection_doc = load_json(sel_path) if os.path.exists(sel_path) else {"round": args.round, "assets": {}}
    selection_doc["round"] = args.round
    selection_doc["mode"] = args.mode

    # Only start ComfyUI if we actually need to generate anything (allows pure --select update offline)
    need_comfy = args.force or bool(reroll_map)
    if not need_comfy:
        for asset in target_assets:
            aid = asset["id"]
            check_seeds = only_seeds_map[aid] if aid in only_seeds_map else asset.get("seeds", [])[: asset.get("candidates", 2)]
            for seed in check_seeds:
                if args.concepts_only:
                    if not os.path.exists(os.path.join(args.out_dir, aid, f"seed_{seed}_cutout.png")):
                        need_comfy = True
                        break
                elif not os.path.exists(os.path.join(args.out_dir, aid, f"seed_{seed}_raw.glb")):
                    need_comfy = True
                    break

    if need_comfy:
        client.ensure_server_running(LAUNCHER_PS1)

    try:
        for asset in target_assets:
            aid = asset["id"]
            print(f"\n=== Stage 1 Asset: {aid} ({asset['generator']} -> {asset.get('target_vrm_mesh', asset.get('target_glb'))}) ===", flush=True)
            if aid in only_seeds_map:
                seeds = list(only_seeds_map[aid])
            else:
                seeds = list(asset.get("seeds", [1001]))[: int(asset.get("candidates", 2))]
            if aid in reroll_map:
                for rs in reroll_map[aid]:
                    if rs not in seeds:
                        seeds.append(rs)

            existing_cands = {c["seed"]: c for c in selection_doc.get("assets", {}).get(aid, {}).get("candidates", [])}
            for seed in seeds:
                cand = run_candidate(client, manifest, asset, seed, args.out_dir, force=args.force, concepts_only=args.concepts_only)
                existing_cands[seed] = cand

            cand_list = list(existing_cands.values())
            if aid in forced_select:
                chosen_seed = forced_select[aid]
            elif args.mode == "auto":
                best = max(cand_list, key=score_candidate)
                chosen_seed = best["seed"]
            else:
                chosen_seed = selection_doc.get("assets", {}).get(aid, {}).get("selected_seed")

            chosen_entry = next((c for c in cand_list if c["seed"] == chosen_seed), None)
            selection_doc["assets"][aid] = {
                "id": aid,
                "round": asset["round"],
                "kind": asset["kind"],
                "generator": asset["generator"],
                "target_vrm_mesh": asset.get("target_vrm_mesh"),
                "target_material": asset.get("target_material"),
                "selected_seed": chosen_seed,
                "selected_glb": chosen_entry["raw_glb"] if chosen_entry else None,
                "selected_sheet": chosen_entry["contact_sheet_png"] if chosen_entry else None,
                "candidates": cand_list,
            }
            save_json(sel_path, selection_doc)

        round_assets = [a for a in selection_doc["assets"].values() if int(a.get("round", args.round)) == args.round]
        all_round_selected = bool(round_assets) and all(
            a.get("selected_seed") is not None
            and a.get("selected_glb")
            and os.path.exists(os.path.join(REPO_ROOT, a["selected_glb"]))
            for a in round_assets
        )
        if args.concepts_only:
            selection_doc["status"] = "awaiting_3d_generation"
        elif args.mode == "manual" and not (forced_select and all_round_selected):
            selection_doc["status"] = "awaiting_manual_selection"
        elif all_round_selected:
            selection_doc["status"] = "ready_for_stage2"
        else:
            selection_doc["status"] = "awaiting_manual_selection"
        save_json(sel_path, selection_doc)
    finally:
        if args.stop_after and client.is_alive():
            client.stop_server(LAUNCHER_PS1)

    print(f"\n[Stage1] Saved selection manifest -> {sel_path} (status={selection_doc['status']})")
    for aid, info in selection_doc["assets"].items():
        print(f"  - {aid}: selected_seed={info['selected_seed']} | sheets={[c['contact_sheet_png'] for c in info['candidates']]}")
    if selection_doc["status"] == "awaiting_manual_selection":
        print("\n[Manual Gate] Inspect the contact sheets above, then select seeds via:")
        print("  run_stage1_generate.py --mode manual --select acc_headphones:<seed> --select ...")
    return 0


if __name__ == "__main__":
    sys.exit(main())
