"""Export lightweight Draco + KTX2 BasisU authored mobile GLB stages via Blender 5.3.

Reads the canonical Blender-authored Desktop stage GLBs and PBR texture packs
(`unity-miyuki-desktop/Assets/Models/miyuki_*.glb` + `Assets/Art/Stages/<Stage>/`),
un-mirrors the UniGLTF X-axis flip for native Three.js right-handed framing, wires
512x512 BasisU KTX2 PBR maps (Albedo, Normal, glTF ORM converted from MAS, Emissive,
and Cycles GI Occlusion on UV1), and exports pure Draco + KTX2 GLBs (< 3 MiB each) to:
  - android-companion-app/app/src/main/assets/stages/modern_loft.glb
  - android-companion-app/app/src/main/assets/stages/cafe_window.glb
  - android-companion-app/app/src/main/assets/stages/night_balcony.glb

Never touches Desktop/Studio GLBs or `android-companion-app/app/src/main/assets/models/`.

Run:
  "C:\\Program Files\\Blender Foundation\\Blender 5.3\\blender.exe" --background --python scripts/export_mobile_stages.py
"""

from __future__ import annotations

import json
import struct
import tempfile
from pathlib import Path

import bmesh
import bpy
import numpy as np
from io_scene_gltf2.io.exp.ktx import KtxEncoder


REPO_ROOT = Path(__file__).resolve().parent.parent
DESKTOP_MODELS_DIR = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models"
STAGES_ART_DIR = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Art" / "Stages"
ANDROID_STAGES_DIR = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "stages"

MOBILE_TEX_SIZE = 512
MOBILE_VISTA_TEX_SIZE = 1024
MAX_MOBILE_GLB_BYTES = 3 * 1024 * 1024

STAGE_SPECS = [
    {
        "slug": "modern_loft",
        "src_glb": DESKTOP_MODELS_DIR / "miyuki_modern_loft.glb",
        "art_dir": STAGES_ART_DIR / "ModernLoft",
        "gi_file": "GI_Lightmap_Day.png",
        "mat_map": {
            "Mat_Loft_Parquet": {"stem": "Loft_Parquet", "roughness": 0.46, "metalness": 0.02},
            "Mat_Loft_Brick": {"stem": "Loft_Brick", "roughness": 0.82, "metalness": 0.0},
            "Mat_Loft_Plaster": {"stem": "Loft_Plaster", "roughness": 0.84, "metalness": 0.0},
            "Mat_Loft_Rug": {"stem": "Loft_RugFabric", "roughness": 0.92, "metalness": 0.0},
            "Mat_Loft_SofaFabric": {"stem": "Loft_SofaFabric", "roughness": 0.86, "metalness": 0.0},
            "Mat_Loft_AccentPillow": {"stem": "Loft_SofaFabric", "roughness": 0.84, "metalness": 0.0, "tint_albedo": True},
            "Mat_Loft_Skyline": {
                "vista": "Loft_Vista_Day.png",
                "emissive_strength": 1.02,
                "roughness": 0.95,
                "double_sided": True,
            },
            "Mat_Loft_ExteriorSilhouette": {"roughness": 0.86, "metalness": 0.08, "base_color": [0.14, 0.16, 0.21, 1.0]},
            "Mat_Loft_ExteriorWarmGlow": {"emissive_strength": 1.45, "roughness": 0.35},
            "Mat_Loft_Brass": {"roughness": 0.24, "metalness": 0.88},
            "Mat_Loft_BlackSteel": {"roughness": 0.38, "metalness": 0.72},
            "Mat_Loft_Walnut": {"roughness": 0.48, "metalness": 0.04},
            "Mat_Loft_Ceramic": {"roughness": 0.22, "metalness": 0.02},
            "Mat_Loft_LampGlow": {"emissive_strength": 2.4, "roughness": 0.35},
            "Mat_Loft_CoveGlow": {"emissive_strength": 1.85, "roughness": 0.35},
            "Mat_Loft_SheerCurtain": {"alpha": 0.26, "roughness": 0.88, "metalness": 0.0},
            "Mat_Loft_WindowVeil": {"alpha": 0.08, "roughness": 0.90, "metalness": 0.0},
            "Mat_Loft_WindowGlass": {"alpha": 0.16, "roughness": 0.08, "metalness": 0.12},
        },
    },
    {
        "slug": "cafe_window",
        "src_glb": DESKTOP_MODELS_DIR / "miyuki_cafe_window.glb",
        "art_dir": STAGES_ART_DIR / "CafeWindow",
        "gi_file": "GI_Lightmap_Sunset.png",
        "mat_map": {
            "Mat_Cafe_WoodFloor": {"stem": "Cafe_WoodFloor", "roughness": 0.50, "metalness": 0.02},
            "Mat_Cafe_EspressoWood": {"stem": "Cafe_EspressoWood", "roughness": 0.44, "metalness": 0.04},
            "Mat_Cafe_CreamWall": {"stem": "Cafe_CreamWall", "roughness": 0.84, "metalness": 0.0},
            "Mat_Cafe_Cushion": {"stem": "Cafe_CushionFabric", "roughness": 0.88, "metalness": 0.0},
            "Mat_Cafe_ExteriorStreet": {
                "vista": "Cafe_Vista_Sunset.png",
                "emissive_strength": 1.02,
                "roughness": 0.95,
                "double_sided": True,
            },
            "Mat_Cafe_ExteriorSilhouette": {"roughness": 0.84, "metalness": 0.08, "base_color": [0.16, 0.13, 0.17, 1.0]},
            "Mat_Cafe_StreetLampGlow": {"emissive_strength": 2.35, "roughness": 0.25},
            "Mat_Cafe_Brass": {"roughness": 0.22, "metalness": 0.88},
            "Mat_Cafe_Marble": {"roughness": 0.20, "metalness": 0.02},
            "Mat_Cafe_Porcelain": {"roughness": 0.18, "metalness": 0.02},
            "Mat_Cafe_PendantGlow": {"emissive_strength": 2.5, "roughness": 0.30},
            "Mat_Cafe_CoveGlow": {"emissive_strength": 1.85, "roughness": 0.30},
            "Mat_Cafe_SheerCurtain": {"alpha": 0.26, "roughness": 0.88, "metalness": 0.0},
            "Mat_Cafe_WindowVeil": {"alpha": 0.08, "roughness": 0.90, "metalness": 0.0},
            "Mat_Cafe_WindowGlass": {"alpha": 0.16, "roughness": 0.08, "metalness": 0.10},
        },
    },
    {
        "slug": "night_balcony",
        "src_glb": DESKTOP_MODELS_DIR / "miyuki_night_balcony.glb",
        "art_dir": STAGES_ART_DIR / "NightBalcony",
        "gi_file": "GI_Lightmap_Night.png",
        "mat_map": {
            "Mat_Balcony_SlateDeck": {"stem": "Balcony_SlateDeck", "roughness": 0.44, "metalness": 0.08},
            "Mat_Balcony_Concrete": {"stem": "Balcony_Concrete", "roughness": 0.82, "metalness": 0.02},
            "Mat_Balcony_Cedar": {"stem": "Balcony_CedarWood", "roughness": 0.54, "metalness": 0.02},
            "Mat_Balcony_Cushion": {"stem": "Balcony_BenchCushion", "roughness": 0.88, "metalness": 0.0},
            "Mat_Balcony_Skyline": {
                "vista": "Balcony_Vista_Night.png",
                "emissive_strength": 1.08,
                "roughness": 0.95,
                "double_sided": True,
            },
            "Mat_Balcony_ExteriorSilhouette": {"roughness": 0.86, "metalness": 0.08, "base_color": [0.09, 0.11, 0.18, 1.0]},
            "Mat_Balcony_ExteriorWarmGlow": {"emissive_strength": 1.45, "roughness": 0.32},
            "Mat_Balcony_BrushedSteel": {"roughness": 0.34, "metalness": 0.78},
            "Mat_Balcony_FairyGlow": {"emissive_strength": 2.8, "roughness": 0.20},
            "Mat_Balcony_LanternGlow": {"emissive_strength": 2.5, "roughness": 0.35},
            "Mat_Balcony_CoveGlow": {"emissive_strength": 1.85, "roughness": 0.30},
            "Mat_Balcony_DeckLed": {"emissive_strength": 2.3, "roughness": 0.25},
            "Mat_Balcony_RedBeacon": {"emissive_strength": 2.6, "roughness": 0.25},
            "Mat_Balcony_HorizonVeil": {"alpha": 0.07, "roughness": 0.90, "metalness": 0.0},
            "Mat_Balcony_GlassRail": {"alpha": 0.20, "roughness": 0.08, "metalness": 0.14},
        },
    },
]


def _clear_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def _load_rgba_resized(
    png_path: Path,
    size: int = MOBILE_TEX_SIZE,
    preserve_aspect: bool = False,
) -> tuple[np.ndarray, int, int]:
    """Load PNG via Blender and resize cleanly to multiple-of-4 dimensions, returning float32 (H, W, 4) bottom-to-top."""
    img = bpy.data.images.load(str(png_path), check_existing=False)
    try:
        w, h = int(img.size[0]), int(img.size[1])
        if preserve_aspect and max(w, h) > size:
            scale = size / float(max(w, h))
            target_w = max(4, (int(round(w * scale)) // 4) * 4)
            target_h = max(4, (int(round(h * scale)) // 4) * 4)
        else:
            target_w = max(4, min(size, (w // 4) * 4))
            target_h = max(4, min(size, (h // 4) * 4))
        if w != target_w or h != target_h:
            img.scale(target_w, target_h)
        buf = np.empty(target_w * target_h * 4, dtype=np.float32)
        img.pixels.foreach_get(buf)
        return buf.reshape((target_h, target_w, 4)), target_w, target_h
    finally:
        bpy.data.images.remove(img)


def _encode_ktx2(export_settings: dict, pixels_rgba: np.ndarray, out_path: Path, is_data: bool) -> bytes:
    """Encode float32 (H, W, 4) bottom-to-top image to BasisU KTX2 (ETC1S for color, UASTC+Zstd for data)."""
    h, w, c = pixels_rgba.shape
    channels = 3 if not is_data else 3
    rgb = np.ascontiguousarray(pixels_rgba[:, :, :channels], dtype=np.float32)
    err = KtxEncoder.encode_file(
        export_settings,
        out_path,
        rgb.ravel(),
        w,
        h,
        channels,
        quality=88 if not is_data else 90,
        is_data=is_data,
        use_uastc=bool(is_data),
        compress=10 if is_data else 0,
    )
    if err != 0:
        raise RuntimeError(f"KtxEncoder.encode_file failed (code={err}) for {out_path.name}")
    return out_path.read_bytes()


def _mas_to_orm(mas_rgba: np.ndarray) -> np.ndarray:
    """Convert Unity MAS (R=Metallic, G=AO, B=0, A=Smoothness) -> glTF ORM (R=AO, G=Roughness, B=Metallic, A=1)."""
    orm = np.ones_like(mas_rgba, dtype=np.float32)
    metallic = np.clip(mas_rgba[:, :, 0], 0.0, 1.0)
    ao = np.clip(mas_rgba[:, :, 1], 0.0, 1.0)
    smoothness = np.clip(mas_rgba[:, :, 3], 0.0, 1.0)
    roughness = np.clip(1.0 - smoothness, 0.06, 0.98)
    orm[:, :, 0] = ao
    orm[:, :, 1] = roughness
    orm[:, :, 2] = metallic
    orm[:, :, 3] = 1.0
    return orm


def _gi_to_ao_rgb(gi_rgba: np.ndarray) -> np.ndarray:
    """Convert Cycles GI lightmap to clean luminance AO texture for glTF TEXCOORD_1 occlusionTexture."""
    lum = 0.2126 * gi_rgba[:, :, 0] + 0.7152 * gi_rgba[:, :, 1] + 0.0722 * gi_rgba[:, :, 2]
    # Normalize softly into [0.42 .. 1.0] so corners have rich bounce shadow without going black
    p95 = float(np.percentile(lum, 95)) if lum.size else 1.0
    norm = np.clip(lum / max(p95, 0.25), 0.0, 1.0)
    ao = np.clip(0.45 + 0.55 * (norm ** 0.72), 0.42, 1.0)
    out = np.ones_like(gi_rgba, dtype=np.float32)
    out[:, :, 0] = ao
    out[:, :, 1] = ao
    out[:, :, 2] = ao
    out[:, :, 3] = 1.0
    return out


def _unmirror_x_for_threejs() -> None:
    """Un-mirror the UniGLTF X-axis flip on imported meshes so Three.js matches Unity (x, y, z) 1:1."""
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    for obj in list(bpy.data.objects):
        if obj.type != "MESH" or not obj.data:
            continue
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        for v in bm.verts:
            v.co.x = -v.co.x
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bm.normal_update()
        bm.to_mesh(obj.data)
        bm.free()
        obj.data.update()


def _patch_glb_with_ktx2(
    glb_path: Path,
    mat_specs: dict[str, dict],
    art_dir: Path,
    gi_file: str,
    export_settings: dict,
    tmp_dir: Path,
) -> None:
    """Embed KTX2 BasisU PBR maps (Albedo, Normal, ORM, Emissive, GI AO) directly into Draco GLB."""
    raw = glb_path.read_bytes()
    magic, version, total_len = struct.unpack_from("<III", raw, 0)
    assert magic == 0x46546C67 and version == 2, f"Invalid GLB header in {glb_path}"

    json_len, json_type = struct.unpack_from("<II", raw, 12)
    assert json_type == 0x4E4F534A
    doc = json.loads(raw[20 : 20 + json_len].decode("utf-8"))

    bin_offset = 20 + json_len
    bin_len, bin_type = struct.unpack_from("<II", raw, bin_offset)
    assert bin_type == 0x004E4942
    bin_buf = bytearray(raw[bin_offset + 8 : bin_offset + 8 + bin_len])

    def pad4(buf: bytearray) -> None:
        rem = len(buf) % 4
        if rem:
            buf.extend(b"\x00" * (4 - rem))

    doc.setdefault("bufferViews", [])
    doc.setdefault("images", [])
    doc.setdefault("samplers", [])
    doc.setdefault("textures", [])
    doc.setdefault("extensionsUsed", [])
    doc.setdefault("extensionsRequired", [])

    # Default linear-mipmap repeat sampler + clamp-to-edge sampler for painted city panoramas & GI
    sampler_idx = len(doc["samplers"])
    doc["samplers"].append(
        {
            "magFilter": 9729,  # LINEAR
            "minFilter": 9987,  # LINEAR_MIPMAP_LINEAR
            "wrapS": 10497,     # REPEAT
            "wrapT": 10497,     # REPEAT
        }
    )
    clamp_sampler_idx = len(doc["samplers"])
    doc["samplers"].append(
        {
            "magFilter": 9729,  # LINEAR
            "minFilter": 9987,  # LINEAR_MIPMAP_LINEAR
            "wrapS": 33071,     # CLAMP_TO_EDGE
            "wrapT": 33071,     # CLAMP_TO_EDGE
        }
    )

    tex_cache: dict[str, int] = {}

    def add_ktx2_texture(cache_key: str, ktx_bytes: bytes, clamp: bool = False) -> int:
        if cache_key in tex_cache:
            return tex_cache[cache_key]
        pad4(bin_buf)
        offset = len(bin_buf)
        bin_buf.extend(ktx_bytes)
        bv_idx = len(doc["bufferViews"])
        doc["bufferViews"].append({"buffer": 0, "byteOffset": offset, "byteLength": len(ktx_bytes)})
        img_idx = len(doc["images"])
        doc["images"].append({"name": cache_key, "mimeType": "image/ktx2", "bufferView": bv_idx})
        tex_idx = len(doc["textures"])
        doc["textures"].append(
            {
                "sampler": clamp_sampler_idx if clamp else sampler_idx,
                "extensions": {"KHR_texture_basisu": {"source": img_idx}},
            }
        )
        tex_cache[cache_key] = tex_idx
        return tex_idx

    # Pre-encode shared Cycles GI Lightmap -> UV1 occlusion texture
    gi_tex_idx: int | None = None
    gi_path = art_dir / gi_file
    if gi_path.is_file():
        gi_rgba, _, _ = _load_rgba_resized(gi_path, MOBILE_TEX_SIZE)
        ao_rgba = _gi_to_ao_rgb(gi_rgba)
        gi_bytes = _encode_ktx2(export_settings, ao_rgba, tmp_dir / f"{gi_path.stem}_ao.ktx2", is_data=True)
        gi_tex_idx = add_ktx2_texture(f"{gi_path.stem}_ao", gi_bytes, clamp=True)

    # Check whether meshes carry TEXCOORD_1
    has_uv1 = any(
        "TEXCOORD_1" in prim.get("attributes", {})
        for mesh in doc.get("meshes", [])
        for prim in mesh.get("primitives", [])
    )

    for mat in doc.get("materials", []):
        name = mat.get("name", "")
        cfg = mat_specs.get(name, {})
        pbr = mat.setdefault("pbrMetallicRoughness", {})
        stem = cfg.get("stem")

        if stem:
            albedo_path = art_dir / f"{stem}_Albedo.png"
            normal_path = art_dir / f"{stem}_Normal.png"
            mas_path = art_dir / f"{stem}_MAS.png"

            if albedo_path.is_file():
                key = f"{stem}_albedo"
                if key not in tex_cache:
                    rgba, _, _ = _load_rgba_resized(albedo_path, MOBILE_TEX_SIZE)
                    kb = _encode_ktx2(export_settings, rgba, tmp_dir / f"{key}.ktx2", is_data=False)
                    add_ktx2_texture(key, kb)
                pbr["baseColorTexture"] = {"index": tex_cache[key], "texCoord": 0}
                if not cfg.get("tint_albedo"):
                    pbr["baseColorFactor"] = [1.0, 1.0, 1.0, 1.0]

            if normal_path.is_file():
                key = f"{stem}_normal"
                if key not in tex_cache:
                    rgba, _, _ = _load_rgba_resized(normal_path, MOBILE_TEX_SIZE)
                    kb = _encode_ktx2(export_settings, rgba, tmp_dir / f"{key}.ktx2", is_data=True)
                    add_ktx2_texture(key, kb)
                mat["normalTexture"] = {"index": tex_cache[key], "texCoord": 0, "scale": 0.85}

            if mas_path.is_file():
                key = f"{stem}_orm"
                if key not in tex_cache:
                    mas_rgba, _, _ = _load_rgba_resized(mas_path, MOBILE_TEX_SIZE)
                    orm_rgba = _mas_to_orm(mas_rgba)
                    kb = _encode_ktx2(export_settings, orm_rgba, tmp_dir / f"{key}.ktx2", is_data=True)
                    add_ktx2_texture(key, kb)
                pbr["metallicRoughnessTexture"] = {"index": tex_cache[key], "texCoord": 0}
                pbr["roughnessFactor"] = 1.0
                pbr["metallicFactor"] = 1.0

        if "base_color" in cfg:
            pbr["baseColorFactor"] = list(cfg["base_color"])

        if "roughness" in cfg and "metallicRoughnessTexture" not in pbr:
            pbr["roughnessFactor"] = float(cfg["roughness"])
        if "metalness" in cfg and "metallicRoughnessTexture" not in pbr:
            pbr["metallicFactor"] = float(cfg["metalness"])

        vista_file = cfg.get("vista")
        if vista_file:
            v_path = art_dir / vista_file
            if v_path.is_file():
                key = v_path.stem.lower()
                if key not in tex_cache:
                    rgba, _, _ = _load_rgba_resized(v_path, MOBILE_VISTA_TEX_SIZE, preserve_aspect=True)
                    kb = _encode_ktx2(export_settings, rgba, tmp_dir / f"{key}.ktx2", is_data=False)
                    add_ktx2_texture(key, kb, clamp=True)
                pbr["baseColorTexture"] = {"index": tex_cache[key], "texCoord": 0}
                pbr["baseColorFactor"] = [0.15, 0.15, 0.15, 1.0]
                mat["emissiveTexture"] = {"index": tex_cache[key], "texCoord": 0}
                mat["emissiveFactor"] = [1.0, 1.0, 1.0]

        emissive_file = cfg.get("emissive")
        if emissive_file:
            em_path = art_dir / emissive_file
            if em_path.is_file():
                key = em_path.stem.lower()
                if key not in tex_cache:
                    rgba, _, _ = _load_rgba_resized(em_path, MOBILE_TEX_SIZE)
                    kb = _encode_ktx2(export_settings, rgba, tmp_dir / f"{key}.ktx2", is_data=False)
                    add_ktx2_texture(key, kb)
                mat["emissiveTexture"] = {"index": tex_cache[key], "texCoord": 0}
                mat["emissiveFactor"] = [1.0, 1.0, 1.0]

        if cfg.get("double_sided"):
            mat["doubleSided"] = True

        if "emissive_strength" in cfg:
            mat.setdefault("emissiveFactor", [1.0, 0.9, 0.72])
            mat.setdefault("extensions", {})["KHR_materials_emissive_strength"] = {
                "emissiveStrength": float(cfg["emissive_strength"])
            }
            if "KHR_materials_emissive_strength" not in doc["extensionsUsed"]:
                doc["extensionsUsed"].append("KHR_materials_emissive_strength")

        if "alpha" in cfg:
            bcf = list(pbr.get("baseColorFactor", [0.75, 0.85, 0.95, 1.0]))
            bcf[3] = float(cfg["alpha"])
            pbr["baseColorFactor"] = bcf
            mat["alphaMode"] = "BLEND"
            mat["doubleSided"] = True
        elif gi_tex_idx is not None and has_uv1 and "emissive_strength" not in cfg and "vista" not in cfg and "ExteriorSilhouette" not in name:
            # Apply baked Cycles OIDN GI ambient occlusion on TEXCOORD_1 (UVLightmap)
            mat["occlusionTexture"] = {"index": gi_tex_idx, "texCoord": 1, "strength": 0.55}

    if tex_cache:
        for ext_list in (doc["extensionsUsed"], doc["extensionsRequired"]):
            if "KHR_texture_basisu" not in ext_list:
                ext_list.append("KHR_texture_basisu")

    pad4(bin_buf)
    doc["buffers"][0]["byteLength"] = len(bin_buf)

    json_bytes = json.dumps(doc, separators=(",", ":")).encode("utf-8")
    while len(json_bytes) % 4 != 0:
        json_bytes += b" "

    total_size = 12 + 8 + len(json_bytes) + 8 + len(bin_buf)
    out = bytearray()
    out.extend(struct.pack("<III", 0x46546C67, 2, total_size))
    out.extend(struct.pack("<II", len(json_bytes), 0x4E4F534A))
    out.extend(json_bytes)
    out.extend(struct.pack("<II", len(bin_buf), 0x004E4942))
    out.extend(bin_buf)
    glb_path.write_bytes(bytes(out))


def export_one_stage(spec: dict, export_settings: dict) -> Path:
    slug = spec["slug"]
    src_glb: Path = spec["src_glb"]
    art_dir: Path = spec["art_dir"]
    if not src_glb.is_file():
        raise FileNotFoundError(f"Source Desktop GLB missing: {src_glb}")

    _clear_scene()
    bpy.ops.import_scene.gltf(filepath=str(src_glb))
    _unmirror_x_for_threejs()

    ANDROID_STAGES_DIR.mkdir(parents=True, exist_ok=True)
    out_glb = ANDROID_STAGES_DIR / f"{slug}.glb"

    # Export Draco-compressed geometry (preserving UV0 + UV1/UVLightmap)
    bpy.ops.export_scene.gltf(
        filepath=str(out_glb),
        export_format="GLB",
        export_yup=True,
        export_apply=True,
        export_texcoords=True,
        export_normals=True,
        export_tangents=False,
        export_materials="EXPORT",
        export_image_format="NONE",
        export_draco_mesh_compression_enable=True,
        export_draco_mesh_compression_level=6,
        export_draco_position_quantization=14,
        export_draco_normal_quantization=10,
        export_draco_texcoord_quantization=12,
        export_draco_generic_quantization=12,
    )

    with tempfile.TemporaryDirectory(prefix=f"miyuki_ktx2_{slug}_") as tmp:
        _patch_glb_with_ktx2(out_glb, spec["mat_map"], art_dir, spec["gi_file"], export_settings, Path(tmp))

    size = out_glb.stat().st_size
    if size > MAX_MOBILE_GLB_BYTES:
        raise RuntimeError(f"Mobile stage {out_glb.name} exceeded 3 MiB budget: {size / (1024*1024):.2f} MiB")

    # Verify GLB header & extensions
    raw = out_glb.read_bytes()
    jlen, _ = struct.unpack_from("<II", raw, 12)
    doc = json.loads(raw[20 : 20 + jlen])
    print(
        f"[MobileStage] Exported {out_glb.name}: {size / 1024.0:.1f} KiB | "
        f"textures={len(doc.get('textures', []))} | extsReq={doc.get('extensionsRequired', [])}"
    )
    return out_glb


def main() -> int:
    export_settings: dict = {}
    for spec in STAGE_SPECS:
        export_one_stage(spec, export_settings)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
