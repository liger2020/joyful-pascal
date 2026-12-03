"""
Downloads open, non-gated Hugging Face weights into the shared ComfyUI models directory
(C:\\Users\\super\\Documents\\ComfyUI\\models\\) for the Joyful Pascal AAA 3D pipeline.

Uses native Windows curl.exe (Schannel SSL, resumable -C -, zero hf_xet hangs) for
large binary files and HF API JSON listing for repository snapshots.
"""

import argparse
import json
import os
import subprocess
import sys
import urllib.parse
import urllib.request

try:
    import truststore

    truststore.inject_into_ssl()
except Exception:
    pass

MODELS_DIR = r"C:\Users\super\Documents\ComfyUI\models"


def hf_list_repo_files(repo_id: str) -> list[dict]:
    url = f"https://huggingface.co/api/models/{repo_id}/tree/main?recursive=true"
    req = urllib.request.Request(url, headers={"User-Agent": "joyful-pascal-downloader/1.0"})
    with urllib.request.urlopen(req, timeout=30) as resp:
        items = json.loads(resp.read().decode("utf-8"))
    return [it for it in items if it.get("type") == "file"]


def download_hf_file(repo_id: str, repo_filename: str, dest_path: str, expected_size: int | None = None) -> None:
    if os.path.exists(dest_path):
        cur = os.path.getsize(dest_path)
        if expected_size is not None and cur == expected_size:
            print(f"[SKIP] {os.path.basename(dest_path)} ({cur / (1024**2):.1f} MB) exact match", flush=True)
            return
        if expected_size is None and cur > 1024:
            print(f"[SKIP] {os.path.basename(dest_path)} ({cur / (1024**2):.1f} MB) already exists", flush=True)
            return

    os.makedirs(os.path.dirname(dest_path), exist_ok=True)
    part_path = dest_path + ".part"
    encoded = urllib.parse.quote(repo_filename, safe="/")
    url = f"https://huggingface.co/{repo_id}/resolve/main/{encoded}"
    size_str = f"{expected_size / (1024**2):.1f} MB" if expected_size else "unknown size"
    print(f"[DOWNLOAD] {repo_id} :: {repo_filename} ({size_str}) -> {dest_path}", flush=True)

    cmd = [
        "curl.exe",
        "-fL",
        "--ssl-no-revoke",
        "--retry",
        "4",
        "--retry-delay",
        "2",
        "-C",
        "-",
        "--no-progress-meter",
        "-o",
        part_path,
        url,
    ]
    res = subprocess.run(cmd, check=False)
    if res.returncode != 0:
        raise RuntimeError(f"curl failed (code {res.returncode}) downloading {url}")

    got = os.path.getsize(part_path)
    if expected_size is not None and got != expected_size:
        raise RuntimeError(f"Size mismatch for {dest_path}: got {got}, expected {expected_size}")
    if os.path.exists(dest_path):
        os.remove(dest_path)
    os.replace(part_path, dest_path)
    print(f"[OK] {os.path.basename(dest_path)} ({got / (1024**2):.1f} MB)", flush=True)


def download_hf_snapshot(repo_id: str, dest_dir: str, skip_prefixes=(".git",)) -> None:
    print(f"[SNAPSHOT] Listing {repo_id} ...", flush=True)
    files = hf_list_repo_files(repo_id)
    print(f"[SNAPSHOT] {repo_id}: {len(files)} files", flush=True)
    for item in files:
        rpath = item["path"]
        if any(rpath.startswith(p) for p in skip_prefixes) or rpath == ".gitattributes":
            continue
        size = item.get("lfs", {}).get("size") or item.get("size")
        dest = os.path.join(dest_dir, rpath.replace("/", os.sep))
        download_hf_file(repo_id, rpath, dest, expected_size=size)


def main() -> int:
    parser = argparse.ArgumentParser(description="Download open HF models into shared ComfyUI/models")
    parser.add_argument("--models-dir", default=MODELS_DIR)
    parser.add_argument("--skip-illustrious", action="store_true")
    parser.add_argument("--skip-birefnet", action="store_true")
    parser.add_argument("--skip-trellis2", action="store_true")
    parser.add_argument("--skip-hunyuan", action="store_true")
    args = parser.parse_args()

    mdir = args.models_dir

    # 1. BiRefNet-general (open Apache-2.0 background removal for ComfyUI-RMBG)
    if not args.skip_birefnet:
        biref_dir = os.path.join(mdir, "RMBG", "BiRefNet")
        files_map = {f["path"]: (f.get("lfs", {}).get("size") or f.get("size")) for f in hf_list_repo_files("1038lab/BiRefNet")}
        for fname in ("birefnet.py", "BiRefNet_config.py", "BiRefNet-general.safetensors", "config.json"):
            download_hf_file("1038lab/BiRefNet", fname, os.path.join(biref_dir, fname), expected_size=files_map.get(fname))

    # 2. Illustrious-XL v1.1 (open flat-lit anime concept & 2K texture generator)
    if not args.skip_illustrious:
        files_map = {f["path"]: (f.get("lfs", {}).get("size") or f.get("size")) for f in hf_list_repo_files("OnomaAIResearch/Illustrious-XL-v1.1")}
        fname = "Illustrious-XL-v1.1.safetensors"
        download_hf_file(
            "OnomaAIResearch/Illustrious-XL-v1.1",
            fname,
            os.path.join(mdir, "checkpoints", fname),
            expected_size=files_map.get(fname),
        )

    # 3. TRELLIS.2-4B-FP8 (12 GB VRAM optimized) + open DINOv3 + SS decoder
    if not args.skip_trellis2:
        download_hf_snapshot(
            "visualbruno/dinov3-vitl16-pretrain-lvd1689m",
            os.path.join(mdir, "facebook", "dinov3-vitl16-pretrain-lvd1689m"),
        )
        t_large = {f["path"]: (f.get("lfs", {}).get("size") or f.get("size")) for f in hf_list_repo_files("microsoft/TRELLIS-image-large")}
        for fname in ("ckpts/ss_dec_conv3d_16l8_fp16.json", "ckpts/ss_dec_conv3d_16l8_fp16.safetensors"):
            download_hf_file(
                "microsoft/TRELLIS-image-large",
                fname,
                os.path.join(mdir, "microsoft", "TRELLIS-image-large", fname.replace("/", os.sep)),
                expected_size=t_large.get(fname),
            )
        download_hf_snapshot(
            "visualbruno/TRELLIS.2-4B-FP8",
            os.path.join(mdir, "visualbruno", "TRELLIS.2-4B-FP8"),
        )
        # Ensure upstream ComfyUI-Trellis2's hardcoded reconviagen_pipeline.json target directory exists
        os.makedirs(os.path.join(mdir, "microsoft", "TRELLIS.2-4B"), exist_ok=True)

    # 4. Hunyuan3D-2.1 Shape DiT + VAE + Paint PBR (open weights in shared ComfyUI/models)
    if not args.skip_hunyuan:
        hy_files = {f["path"]: (f.get("lfs", {}).get("size") or f.get("size")) for f in hf_list_repo_files("tencent/Hunyuan3D-2.1")}
        download_hf_file(
            "tencent/Hunyuan3D-2.1",
            "hunyuan3d-dit-v2-1/model.fp16.ckpt",
            os.path.join(mdir, "diffusion_models", "hunyuan3D-dit-v2-1-fp16.ckpt"),
            expected_size=hy_files.get("hunyuan3d-dit-v2-1/model.fp16.ckpt"),
        )
        download_hf_file(
            "tencent/Hunyuan3D-2.1",
            "hunyuan3d-vae-v2-1/model.fp16.ckpt",
            os.path.join(mdir, "vae", "Hunyuan3D-vae-v2-1-fp16.ckpt"),
            expected_size=hy_files.get("hunyuan3d-vae-v2-1/model.fp16.ckpt"),
        )
        paint_root = os.path.join(mdir, "diffusers", "tencent", "Hunyuan3D-2.1")
        for rpath, fsize in sorted(hy_files.items()):
            if rpath.startswith("hunyuan3d-paintpbr-v2-1/"):
                dest = os.path.join(paint_root, rpath.replace("/", os.sep))
                download_hf_file("tencent/Hunyuan3D-2.1", rpath, dest, expected_size=fsize)

    print("\nALL OPEN HF MODELS READY IN:", mdir, flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
