"""Mobile Character 2.0 VRM exporter (< 12 MB) for Android Three.js viewport.

Usage:
    python scripts/export_mobile_vrm.py \
        --input unity-miyuki-desktop/Assets/Models/shiba_miyuki.vrm \
        --output android-companion-app/app/src/main/assets/models/shiba_miyuki_v2_mobile.vrm
"""

from __future__ import annotations

import argparse
import copy
import io
import json
import os
import struct
import sys
from pathlib import Path
from typing import Any, Dict, List, Optional, Set, Tuple

import numpy as np
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent
LOCKED_ANDROID_VRM_REL = Path("android-companion-app") / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki.vrm"

DEFAULT_INPUT = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"
DEFAULT_OUTPUT = REPO_ROOT / "android-companion-app" / "app" / "src" / "main" / "assets" / "models" / "shiba_miyuki_v2_mobile.vrm"
DEFAULT_MAX_BYTES = 12 * 1024 * 1024  # 12,582,912 bytes

STRIPPED_WARDROBE_MESHES: Tuple[str, ...] = (
    "Body_Skin_Calves",
    "Body_Skin_IdolLimbs",
    "Body_Skin_KnitThighs",
    "Miyuki_Acc_Glasses",
    "Miyuki_Acc_Headphones",
    "Miyuki_Boots_Honor",
    "Miyuki_Outfit_CozyKnit",
    "Miyuki_Outfit_CrystalIdol",
    "Miyuki_Outfit_DressShirt",
)

CORE_MESHES: Tuple[str, ...] = (
    "Body.baked",
    "Face.baked.001",
    "Miyuki_BloomCrests",
    "Miyuki_CheekBlush",
    "Miyuki_HairBoots",
    "Miyuki_Sheer",
    "Miyuki_Uniform",
)

STRIPPED_IDOL_SPRINGS: Tuple[str, ...] = (
    "IdolRibbon_L",
    "IdolRibbon_R",
    "IdolSkirt_F",
    "IdolSkirt_B",
)

REQUIRED_PRESET_EXPRESSIONS: Tuple[str, ...] = (
    "neutral", "happy", "angry", "sad", "relaxed", "surprised",
    "aa", "ih", "ou", "ee", "oh",
    "blink", "blinkLeft", "blinkRight",
    "lookUp", "lookDown", "lookLeft", "lookRight",
)

REQUIRED_CUSTOM_EXPRESSIONS: Tuple[str, ...] = (
    "Body_Bust_Size",
    "Body_Waist_Slim",
    "Body_Hip_Width",
    "Body_Thigh_Full",
    "Extra",
    "cheekBlush",
    "softCatSmile",
    "sleepyHalfLid",
    "curiousPout",
    "yawnOpen",
    "Sit_Chair_Drape",
    "Lean_Desk_Drape",
    "Finger_Bend_Correct_L",
    "Finger_Bend_Correct_R",
)

CORE_BIND_NODES_ALLOWLIST: Tuple[str, ...] = (
    "Body",
    "Face",
    "Miyuki_CheekBlush",
    "Miyuki_Sheer",
    "Miyuki_Uniform",
)

BLEND_TEXTURE_STEMS: Tuple[str, ...] = (
    "miyuki_hero_face_2k",
    "miyuki_sheer_crystal_1k",
    "miyuki_cheek_blush_256",
)

_TYPE_NCOMP: Dict[str, int] = {
    "SCALAR": 1,
    "VEC2": 2,
    "VEC3": 3,
    "VEC4": 4,
    "MAT2": 4,
    "MAT3": 9,
    "MAT4": 16,
}

_CTYPE_INFO: Dict[int, Tuple[str, int]] = {
    5120: ("b", 1),
    5121: ("B", 1),
    5122: ("h", 2),
    5123: ("H", 2),
    5125: ("I", 4),
    5126: ("f", 4),
}


def _pad4(buf: bytearray, pad_byte: int = 0) -> None:
    rem = len(buf) % 4
    if rem:
        buf.extend(bytes([pad_byte]) * (4 - rem))


def assert_output_not_locked_android_vrm(output_path: Path) -> None:
    resolved_out = output_path.resolve()
    locked_abs = (REPO_ROOT / LOCKED_ANDROID_VRM_REL).resolve()
    if resolved_out == locked_abs:
        raise ValueError(
            f"Refusing to overwrite Option A locked Android VRM: {resolved_out}"
        )
    norm_posix = resolved_out.as_posix().lower()
    if norm_posix.endswith("/android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm"):
        raise ValueError(
            f"Refusing to overwrite Option A locked Android VRM path: {resolved_out}"
        )


def load_glb(path: Path) -> Tuple[dict, bytearray]:
    with path.open("rb") as f:
        header = f.read(12)
        if len(header) < 12:
            raise ValueError(f"Truncated GLB header in {path}")
        magic, ver, total_len = struct.unpack("<III", header)
        if magic != 0x46546C67 or ver != 2:
            raise ValueError(f"Invalid glTF2/VRM header in {path}: magic=0x{magic:08x}, ver={ver}")
        json_hdr = f.read(8)
        if len(json_hdr) < 8:
            raise ValueError(f"Missing JSON chunk header in {path}")
        json_len, json_type = struct.unpack("<II", json_hdr)
        if json_type != 0x4E4F534A:
            raise ValueError(f"Expected JSON chunk in {path}, got 0x{json_type:08x}")
        gltf = json.loads(f.read(json_len).decode("utf-8"))
        bin_hdr = f.read(8)
        if len(bin_hdr) < 8:
            raise ValueError(f"Missing BIN chunk header in {path}")
        bin_len, bin_type = struct.unpack("<II", bin_hdr)
        if bin_type != 0x004E4942:
            raise ValueError(f"Expected BIN chunk in {path}, got 0x{bin_type:08x}")
        bin_data = bytearray(f.read(bin_len))
    return gltf, bin_data


def save_glb(path: Path, gltf: dict, bin_data: bytearray) -> int:
    _pad4(bin_data, 0x00)
    gltf["buffers"] = [{"byteLength": len(bin_data)}]
    json_bytes = bytearray(json.dumps(gltf, separators=(",", ":")).encode("utf-8"))
    _pad4(json_bytes, 0x20)
    total_len = 12 + 8 + len(json_bytes) + 8 + len(bin_data)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, total_len))
        f.write(struct.pack("<II", len(json_bytes), 0x4E4F534A))
        f.write(json_bytes)
        f.write(struct.pack("<II", len(bin_data), 0x004E4942))
        f.write(bin_data)
    return total_len


def _extract_accessor_packed_bytes(gltf: dict, bin_data: bytearray, acc_idx: int) -> bytes:
    acc = gltf["accessors"][acc_idx]
    ncomp = _TYPE_NCOMP[acc["type"]]
    fmt, elem_sz = _CTYPE_INFO[acc["componentType"]]
    item_bytes = ncomp * elem_sz
    cnt = int(acc["count"])

    if "bufferView" not in acc:
        base = np.zeros(cnt * ncomp, dtype=f"<{fmt}")
    else:
        bv = gltf["bufferViews"][acc["bufferView"]]
        off = bv.get("byteOffset", 0) + acc.get("byteOffset", 0)
        stride = bv.get("byteStride", item_bytes)
        if stride == item_bytes:
            end = off + cnt * item_bytes
            raw = bytes(bin_data[off:end])
            if "sparse" not in acc:
                return raw
            base = np.frombuffer(raw, dtype=f"<{fmt}").copy()
        else:
            out = bytearray(cnt * item_bytes)
            for i in range(cnt):
                src_p = off + i * stride
                out[i * item_bytes : (i + 1) * item_bytes] = bin_data[src_p : src_p + item_bytes]
            if "sparse" not in acc:
                return bytes(out)
            base = np.frombuffer(bytes(out), dtype=f"<{fmt}").copy()

    if "sparse" in acc:
        sp = acc["sparse"]
        sp_cnt = int(sp["count"])
        idx_info = sp["indices"]
        idx_bv = gltf["bufferViews"][idx_info["bufferView"]]
        idx_off = idx_bv.get("byteOffset", 0) + idx_info.get("byteOffset", 0)
        idx_fmt, _ = _CTYPE_INFO[idx_info["componentType"]]
        sp_idx = np.frombuffer(bin_data, dtype=f"<{idx_fmt}", count=sp_cnt, offset=idx_off)

        val_info = sp["values"]
        val_bv = gltf["bufferViews"][val_info["bufferView"]]
        val_off = val_bv.get("byteOffset", 0) + val_info.get("byteOffset", 0)
        sp_val = np.frombuffer(bin_data, dtype=f"<{fmt}", count=sp_cnt * ncomp, offset=val_off).reshape(sp_cnt, ncomp)

        base_2d = base.reshape(cnt, ncomp)
        base_2d[sp_idx] = sp_val

    return base.tobytes()


def _walk_material_texture_refs(obj: Any, refs: List[Dict[str, Any]]) -> None:
    if isinstance(obj, dict):
        for k, v in obj.items():
            if k.endswith("Texture") and isinstance(v, dict) and isinstance(v.get("index"), int):
                refs.append(v)
            else:
                _walk_material_texture_refs(v, refs)
    elif isinstance(obj, list):
        for item in obj:
            _walk_material_texture_refs(item, refs)


def _resize_image(pil_img: Image.Image, max_dim: int) -> Image.Image:
    w, h = pil_img.size
    cur_max = max(w, h)
    if cur_max <= max_dim:
        return pil_img
    scale = max_dim / float(cur_max)
    nw = max(1, int(round(w * scale)))
    nh = max(1, int(round(h * scale)))
    return pil_img.resize((nw, nh), Image.Resampling.LANCZOS)


def export_mobile_vrm(
    input_path: Path,
    output_path: Path,
    max_bytes: int = DEFAULT_MAX_BYTES,
    max_tex_dim: int = 1024,
    normal_tex_dim: int = 512,
    jpeg_quality: int = 86,
) -> Dict[str, Any]:
    input_path = Path(input_path)
    output_path = Path(output_path)
    assert_output_not_locked_android_vrm(output_path)

    if not input_path.is_file():
        raise FileNotFoundError(f"Input VRM not found: {input_path}")

    gltf, bin_data = load_glb(input_path)
    gltf = copy.deepcopy(gltf)

    old_meshes = gltf.get("meshes", [])
    old_nodes = gltf.get("nodes", [])
    old_materials = gltf.get("materials", [])
    old_textures = gltf.get("textures", [])
    old_images = gltf.get("images", [])

    # 1. Filter meshes: strip 9 Wardrobe 3.0 meshes, keep 7 Core meshes
    stripped_mesh_set = set(STRIPPED_WARDROBE_MESHES)
    keep_mesh_indices: List[int] = [
        mi for mi, m in enumerate(old_meshes) if (m.get("name") or "") not in stripped_mesh_set
    ]
    mesh_remap: Dict[int, int] = {old_mi: new_mi for new_mi, old_mi in enumerate(keep_mesh_indices)}
    new_meshes = [old_meshes[old_mi] for old_mi in keep_mesh_indices]

    # 2. Filter nodes: prune nodes pointing to stripped meshes (keep all skeleton joints & core nodes)
    keep_node_indices: List[int] = []
    for ni, n in enumerate(old_nodes):
        if "mesh" in n and n["mesh"] not in mesh_remap:
            continue
        keep_node_indices.append(ni)

    node_remap: Dict[int, int] = {old_ni: new_ni for new_ni, old_ni in enumerate(keep_node_indices)}
    new_nodes: List[dict] = []
    for old_ni in keep_node_indices:
        node = copy.deepcopy(old_nodes[old_ni])
        if "mesh" in node:
            node["mesh"] = mesh_remap[node["mesh"]]
        if "children" in node:
            children = [node_remap[c] for c in node["children"] if c in node_remap]
            if children:
                node["children"] = children
            else:
                node.pop("children", None)
        new_nodes.append(node)
    gltf["nodes"] = new_nodes
    gltf["meshes"] = new_meshes

    # Remap scenes
    for sc in gltf.get("scenes", []):
        if "nodes" in sc:
            sc["nodes"] = [node_remap[ni] for ni in sc["nodes"] if ni in node_remap]

    # Remap skins
    for sk in gltf.get("skins", []):
        if "joints" in sk:
            sk["joints"] = [node_remap[ni] for ni in sk["joints"] if ni in node_remap]
        if "skeleton" in sk and sk["skeleton"] in node_remap:
            sk["skeleton"] = node_remap[sk["skeleton"]]

    # Remap VRMC_vrm humanoid, firstPerson, expressions
    vrm_ext = gltf.get("extensions", {}).get("VRMC_vrm", {})
    human_bones = vrm_ext.get("humanoid", {}).get("humanBones", {})
    for hb in human_bones.values():
        if isinstance(hb, dict) and isinstance(hb.get("node"), int):
            hb["node"] = node_remap[hb["node"]]

    first_person = vrm_ext.get("firstPerson", {})
    if isinstance(first_person.get("meshAnnotations"), list):
        kept_ann = []
        for ann in first_person["meshAnnotations"]:
            if isinstance(ann, dict) and ann.get("node") in node_remap:
                ann["node"] = node_remap[ann["node"]]
                kept_ann.append(ann)
        first_person["meshAnnotations"] = kept_ann

    expressions = vrm_ext.get("expressions", {})
    for section in ("preset", "custom"):
        sec_map = expressions.get(section, {})
        for expr_obj in sec_map.values():
            binds = expr_obj.get("morphTargetBinds")
            if isinstance(binds, list):
                new_binds = []
                for b in binds:
                    old_n = b.get("node")
                    if old_n in node_remap:
                        nb = dict(b)
                        nb["node"] = node_remap[old_n]
                        new_binds.append(nb)
                expr_obj["morphTargetBinds"] = new_binds

    # 3. Filter VRMC_springBone: drop 4 Idol* chains, keep 18 Core chains & 13 colliderGroups, remap node indices
    sb_ext = gltf.get("extensions", {}).get("VRMC_springBone", {})
    if sb_ext:
        stripped_springs = set(STRIPPED_IDOL_SPRINGS)
        for col in sb_ext.get("colliders", []):
            if isinstance(col.get("node"), int):
                col["node"] = node_remap[col["node"]]
        kept_springs = []
        for sp in sb_ext.get("springs", []):
            if (sp.get("name") or "") in stripped_springs:
                continue
            sp_copy = copy.deepcopy(sp)
            if isinstance(sp_copy.get("center"), int):
                sp_copy["center"] = node_remap[sp_copy["center"]]
            for j in sp_copy.get("joints", []):
                if isinstance(j.get("node"), int):
                    j["node"] = node_remap[j["node"]]
            kept_springs.append(sp_copy)
        sb_ext["springs"] = kept_springs

    # 4. Drop TANGENT and COLOR_0 from all kept primitives and collect used materials
    used_mat_indices: Set[int] = set()
    for mesh in new_meshes:
        for prim in mesh.get("primitives", []):
            attrs = prim.get("attributes", {})
            attrs.pop("TANGENT", None)
            attrs.pop("COLOR_0", None)
            if "material" in prim:
                used_mat_indices.add(prim["material"])

    keep_mat_indices = sorted(used_mat_indices)
    mat_remap: Dict[int, int] = {old_mi: new_mi for new_mi, old_mi in enumerate(keep_mat_indices)}
    new_materials = [copy.deepcopy(old_materials[old_mi]) for old_mi in keep_mat_indices]
    for mesh in new_meshes:
        for prim in mesh.get("primitives", []):
            if "material" in prim:
                prim["material"] = mat_remap[prim["material"]]

    # 5. Filter textures and images to only those referenced by kept materials
    used_tex_indices: Set[int] = set()
    for mat in new_materials:
        refs: List[Dict[str, Any]] = []
        _walk_material_texture_refs(mat, refs)
        for r in refs:
            used_tex_indices.add(r["index"])

    keep_tex_indices = sorted(used_tex_indices)
    tex_remap: Dict[int, int] = {old_ti: new_ti for new_ti, old_ti in enumerate(keep_tex_indices)}

    used_img_indices: Set[int] = set()
    for old_ti in keep_tex_indices:
        src = old_textures[old_ti].get("source")
        if isinstance(src, int):
            used_img_indices.add(src)
    keep_img_indices = sorted(used_img_indices)
    img_remap: Dict[int, int] = {old_ii: new_ii for new_ii, old_ii in enumerate(keep_img_indices)}

    new_textures: List[dict] = []
    for old_ti in keep_tex_indices:
        tex = copy.deepcopy(old_textures[old_ti])
        if isinstance(tex.get("source"), int):
            tex["source"] = img_remap[tex["source"]]
        new_textures.append(tex)

    new_images: List[dict] = [copy.deepcopy(old_images[old_ii]) for old_ii in keep_img_indices]

    for mat in new_materials:
        refs = []
        _walk_material_texture_refs(mat, refs)
        for r in refs:
            r["index"] = tex_remap[r["index"]]

    gltf["materials"] = new_materials
    gltf["textures"] = new_textures
    gltf["images"] = new_images

    # Classify kept images for normal downscaling and PNG vs JPEG encoding
    tex_to_new_img: Dict[int, int] = {
        ti: tex["source"] for ti, tex in enumerate(new_textures) if isinstance(tex.get("source"), int)
    }
    normal_img_indices: Set[int] = set()
    blend_img_indices: Set[int] = set()
    for mat in new_materials:
        nrm = mat.get("normalTexture")
        if isinstance(nrm, dict) and nrm.get("index") in tex_to_new_img:
            normal_img_indices.add(tex_to_new_img[nrm["index"]])
        if mat.get("alphaMode") == "BLEND":
            refs = []
            _walk_material_texture_refs(mat, refs)
            for r in refs:
                if r["index"] in tex_to_new_img:
                    blend_img_indices.add(tex_to_new_img[r["index"]])

    for new_ii, img in enumerate(new_images):
        img_name = (img.get("name") or "").lower()
        if any(stem in img_name for stem in BLEND_TEXTURE_STEMS):
            blend_img_indices.add(new_ii)
        if "nml" in img_name or "normal" in img_name:
            normal_img_indices.add(new_ii)

    # 6. Rebuild accessors, bufferViews, and BIN chunk cleanly (zero dangling indices or BIN gaps)
    new_bin = bytearray()
    new_buffer_views: List[dict] = []
    new_accessors: List[dict] = []
    acc_remap: Dict[int, int] = {}

    def append_bv(data: bytes, target: Optional[int] = None) -> int:
        _pad4(new_bin, 0x00)
        offset = len(new_bin)
        new_bin.extend(data)
        bv_obj: Dict[str, Any] = {
            "buffer": 0,
            "byteOffset": offset,
            "byteLength": len(data),
        }
        if target is not None:
            bv_obj["target"] = target
        bv_idx = len(new_buffer_views)
        new_buffer_views.append(bv_obj)
        return bv_idx

    morph_pos_accs: Set[int] = set()
    referenced_acc_order: List[int] = []
    seen_accs: Set[int] = set()

    def track_acc(acc_idx: Optional[int]) -> None:
        if isinstance(acc_idx, int) and acc_idx not in seen_accs:
            seen_accs.add(acc_idx)
            referenced_acc_order.append(acc_idx)

    for mesh in new_meshes:
        for prim in mesh.get("primitives", []):
            track_acc(prim.get("indices"))
            for acc_idx in prim.get("attributes", {}).values():
                track_acc(acc_idx)
            for targ in prim.get("targets", []):
                if "POSITION" in targ:
                    morph_pos_accs.add(targ["POSITION"])
                for acc_idx in targ.values():
                    track_acc(acc_idx)

    for sk in gltf.get("skins", []):
        track_acc(sk.get("inverseBindMatrices"))

    for anim in gltf.get("animations", []):
        for samp in anim.get("samplers", []):
            track_acc(samp.get("input"))
            track_acc(samp.get("output"))

    old_accessors = gltf.get("accessors", [])
    old_buffer_views = gltf.get("bufferViews", [])

    sparse_morph_count = 0
    zero_morph_count = 0

    for old_ai in referenced_acc_order:
        old_acc = old_accessors[old_ai]
        new_acc: Dict[str, Any] = {
            "componentType": old_acc["componentType"],
            "count": int(old_acc["count"]),
            "type": old_acc["type"],
        }
        if "normalized" in old_acc:
            new_acc["normalized"] = bool(old_acc["normalized"])
        if "min" in old_acc:
            new_acc["min"] = list(old_acc["min"])
        if "max" in old_acc:
            new_acc["max"] = list(old_acc["max"])

        raw_bytes = _extract_accessor_packed_bytes(gltf, bin_data, old_ai)

        if old_ai in morph_pos_accs and old_acc["componentType"] == 5126 and old_acc["type"] == "VEC3":
            cnt = int(old_acc["count"])
            deltas = np.frombuffer(raw_bytes, dtype="<f4").reshape(cnt, 3)
            nz_mask = np.any(np.abs(deltas) > 1e-7, axis=1)
            nz_count = int(np.sum(nz_mask))
            if nz_count == 0:
                # Per GLTFLoader.js:L3045-3054, omitting bufferView and sparse yields zero BufferAttribute
                zero_morph_count += 1
                new_acc.setdefault("min", [0.0, 0.0, 0.0])
                new_acc.setdefault("max", [0.0, 0.0, 0.0])
            else:
                idx_ctype = 5123 if cnt <= 65535 else 5125
                idx_dtype = "<u2" if idx_ctype == 5123 else "<u4"
                nz_indices = np.where(nz_mask)[0].astype(idx_dtype)
                nz_values = deltas[nz_mask].astype("<f4")
                idx_bytes = nz_indices.tobytes()
                val_bytes = nz_values.tobytes()
                sparse_padded_bytes = ((len(idx_bytes) + 3) // 4) * 4 + ((len(val_bytes) + 3) // 4) * 4
                dense_bytes = cnt * 12

                if sparse_padded_bytes < dense_bytes:
                    idx_bv = append_bv(idx_bytes)
                    val_bv = append_bv(val_bytes)
                    new_acc["sparse"] = {
                        "count": nz_count,
                        "indices": {
                            "bufferView": idx_bv,
                            "componentType": idx_ctype,
                        },
                        "values": {
                            "bufferView": val_bv,
                        },
                    }
                    sparse_morph_count += 1
                else:
                    new_acc["bufferView"] = append_bv(raw_bytes)
        else:
            old_target = None
            if "bufferView" in old_acc:
                old_target = old_buffer_views[old_acc["bufferView"]].get("target")
            new_acc["bufferView"] = append_bv(raw_bytes, target=old_target)

        new_ai = len(new_accessors)
        new_accessors.append(new_acc)
        acc_remap[old_ai] = new_ai

    for mesh in new_meshes:
        for prim in mesh.get("primitives", []):
            if "indices" in prim:
                prim["indices"] = acc_remap[prim["indices"]]
            attrs = prim.get("attributes", {})
            for k in list(attrs.keys()):
                attrs[k] = acc_remap[attrs[k]]
            for targ in prim.get("targets", []):
                for k in list(targ.keys()):
                    targ[k] = acc_remap[targ[k]]

    for sk in gltf.get("skins", []):
        if "inverseBindMatrices" in sk:
            sk["inverseBindMatrices"] = acc_remap[sk["inverseBindMatrices"]]

    for anim in gltf.get("animations", []):
        for samp in anim.get("samplers", []):
            if "input" in samp:
                samp["input"] = acc_remap[samp["input"]]
            if "output" in samp:
                samp["output"] = acc_remap[samp["output"]]

    # 7. Downscale and re-encode kept images
    png_count = 0
    jpeg_count = 0
    for new_ii, img in enumerate(new_images):
        old_bv = old_buffer_views[img["bufferView"]]
        off = old_bv.get("byteOffset", 0)
        raw_img = bytes(bin_data[off : off + old_bv["byteLength"]])
        pil = Image.open(io.BytesIO(raw_img))
        limit = normal_tex_dim if new_ii in normal_img_indices else max_tex_dim
        pil = _resize_image(pil, limit)

        out_buf = io.BytesIO()
        if new_ii in blend_img_indices:
            if pil.mode != "RGBA":
                pil = pil.convert("RGBA")
            pil.save(out_buf, format="PNG", optimize=True)
            img["mimeType"] = "image/png"
            png_count += 1
        else:
            if pil.mode != "RGB":
                pil = pil.convert("RGB")
            pil.save(out_buf, format="JPEG", quality=jpeg_quality, optimize=True)
            img["mimeType"] = "image/jpeg"
            jpeg_count += 1

        img.pop("uri", None)
        img["bufferView"] = append_bv(out_buf.getvalue())

    gltf["accessors"] = new_accessors
    gltf["bufferViews"] = new_buffer_views

    total_len = save_glb(output_path, gltf, new_bin)
    stats = validate_mobile_vrm(output_path, max_bytes=max_bytes)
    stats["sparse_morph_accessors"] = sparse_morph_count
    stats["zero_morph_accessors"] = zero_morph_count
    stats["png_images"] = png_count
    stats["jpeg_images"] = jpeg_count
    print(
        f"[MobileVRM] Exported {output_path} ({total_len:,} bytes / {total_len / (1024 * 1024):.2f} MB) | "
        f"meshes={stats['meshes']} materials={stats['materials']} images={stats['images']} "
        f"(PNG={png_count}, JPEG={jpeg_count}) | sparseMorphs={sparse_morph_count} zeroMorphs={zero_morph_count} | "
        f"springs={stats['springs']} colliderGroups={stats['collider_groups']}"
    )
    return stats


def validate_mobile_vrm(path: Path, max_bytes: int = DEFAULT_MAX_BYTES) -> Dict[str, Any]:
    path = Path(path)
    file_size = path.stat().st_size
    if file_size >= max_bytes:
        raise ValueError(
            f"Exported Mobile VRM exceeds max_bytes ({file_size} >= {max_bytes})"
        )

    with path.open("rb") as f:
        header = f.read(12)
        magic, ver, declared_total = struct.unpack("<III", header)
        if magic != 0x46546C67:
            raise ValueError(f"Invalid GLB magic: 0x{magic:08x}")
        if ver != 2:
            raise ValueError(f"Invalid GLB version: {ver}")
        if declared_total != file_size:
            raise ValueError(f"Declared totalLength {declared_total} != actual file size {file_size}")

    gltf, bin_data = load_glb(path)
    if gltf["buffers"][0]["byteLength"] != len(bin_data):
        raise ValueError("buffers[0].byteLength mismatch with BIN chunk length")

    nodes = gltf.get("nodes", [])
    meshes = gltf.get("meshes", [])
    materials = gltf.get("materials", [])
    textures = gltf.get("textures", [])
    images = gltf.get("images", [])
    accessors = gltf.get("accessors", [])
    buffer_views = gltf.get("bufferViews", [])
    skins = gltf.get("skins", [])

    # Check BIN bufferViews: bounds, zero unreferenced bufferViews, zero BIN gaps
    referenced_bvs: Set[int] = set()
    for ai, acc in enumerate(accessors):
        if "bufferView" in acc:
            bvi = acc["bufferView"]
            if not (0 <= bvi < len(buffer_views)):
                raise ValueError(f"Dangling accessor[{ai}].bufferView={bvi}")
            referenced_bvs.add(bvi)
        if "sparse" in acc:
            sp = acc["sparse"]
            for part in ("indices", "values"):
                bvi = sp[part]["bufferView"]
                if not (0 <= bvi < len(buffer_views)):
                    raise ValueError(f"Dangling accessor[{ai}].sparse.{part}.bufferView={bvi}")
                referenced_bvs.add(bvi)

    for ii, img in enumerate(images):
        bvi = img.get("bufferView")
        if not isinstance(bvi, int) or not (0 <= bvi < len(buffer_views)):
            raise ValueError(f"Dangling image[{ii}].bufferView={bvi}")
        referenced_bvs.add(bvi)
        if img.get("mimeType") not in ("image/png", "image/jpeg"):
            raise ValueError(f"Unsupported image mimeType on image[{ii}]: {img.get('mimeType')}")

    if len(referenced_bvs) != len(buffer_views):
        raise ValueError(
            f"Unreferenced bufferViews present: referenced={len(referenced_bvs)} != total={len(buffer_views)}"
        )

    cursor = 0
    for bvi, bv in enumerate(buffer_views):
        off = bv.get("byteOffset", 0)
        blen = bv["byteLength"]
        pad = (4 - (cursor % 4)) % 4
        if off != cursor + pad:
            raise ValueError(f"BIN gap or out-of-order bufferView[{bvi}]: offset={off}, expected={cursor + pad}")
        if off + blen > len(bin_data):
            raise ValueError(f"bufferView[{bvi}] exceeds BIN length")
        cursor = off + blen
    pad_end = (4 - (cursor % 4)) % 4
    if cursor + pad_end != len(bin_data):
        raise ValueError(f"Trailing BIN gap: cursor={cursor}, bin_len={len(bin_data)}")

    # Check meshes, primitives, attributes, and index bounds
    mesh_names = {m.get("name") for m in meshes}
    for req_core in CORE_MESHES:
        if req_core not in mesh_names:
            raise ValueError(f"Missing Core mesh: {req_core}")
    for stripped in STRIPPED_WARDROBE_MESHES:
        if stripped in mesh_names:
            raise ValueError(f"Wardrobe 3.0 mesh was not stripped: {stripped}")

    for mi, mesh in enumerate(meshes):
        for pi, prim in enumerate(mesh.get("primitives", [])):
            if "material" in prim and not (0 <= prim["material"] < len(materials)):
                raise ValueError(f"Dangling mesh[{mi}].prim[{pi}].material={prim['material']}")
            if "indices" in prim and not (0 <= prim["indices"] < len(accessors)):
                raise ValueError(f"Dangling mesh[{mi}].prim[{pi}].indices={prim['indices']}")
            attrs = prim.get("attributes", {})
            if "TANGENT" in attrs or "COLOR_0" in attrs:
                raise ValueError(f"TANGENT/COLOR_0 not stripped from {mesh.get('name')} prim[{pi}]")
            for k, ai in attrs.items():
                if not (0 <= ai < len(accessors)):
                    raise ValueError(f"Dangling mesh[{mi}].prim[{pi}].attributes[{k}]={ai}")
            for ti, targ in enumerate(prim.get("targets", [])):
                for k, ai in targ.items():
                    if not (0 <= ai < len(accessors)):
                        raise ValueError(f"Dangling mesh[{mi}].prim[{pi}].targets[{ti}][{k}]={ai}")

    # Check materials -> textures -> images
    for mai, mat in enumerate(materials):
        refs: List[Dict[str, Any]] = []
        _walk_material_texture_refs(mat, refs)
        for r in refs:
            ti = r["index"]
            if not (0 <= ti < len(textures)):
                raise ValueError(f"Dangling material[{mai}] texture={ti}")
    for ti, tex in enumerate(textures):
        src = tex.get("source")
        if not isinstance(src, int) or not (0 <= src < len(images)):
            raise ValueError(f"Dangling texture[{ti}].source={src}")

    # Check nodes, scenes, skins
    for sc in gltf.get("scenes", []):
        for ni in sc.get("nodes", []):
            if not (0 <= ni < len(nodes)):
                raise ValueError(f"Dangling scene node={ni}")
    for ni, n in enumerate(nodes):
        if "mesh" in n and not (0 <= n["mesh"] < len(meshes)):
            raise ValueError(f"Dangling node[{ni}].mesh={n['mesh']}")
        if "skin" in n and not (0 <= n["skin"] < len(skins)):
            raise ValueError(f"Dangling node[{ni}].skin={n['skin']}")
        for c in n.get("children", []):
            if not (0 <= c < len(nodes)):
                raise ValueError(f"Dangling node[{ni}].child={c}")
    for ski, sk in enumerate(skins):
        if "inverseBindMatrices" in sk and not (0 <= sk["inverseBindMatrices"] < len(accessors)):
            raise ValueError(f"Dangling skin[{ski}].inverseBindMatrices")
        for j in sk.get("joints", []):
            if not (0 <= j < len(nodes)):
                raise ValueError(f"Dangling skin[{ski}].joint={j}")

    # Check VRMC_vrm expressions & humanoid
    vrm = gltf.get("extensions", {}).get("VRMC_vrm", {})
    for hb_name, hb in vrm.get("humanoid", {}).get("humanBones", {}).items():
        if not (0 <= hb.get("node", -1) < len(nodes)):
            raise ValueError(f"Dangling humanBone {hb_name} node")

    presets = vrm.get("expressions", {}).get("preset", {})
    custom = vrm.get("expressions", {}).get("custom", {})
    for req_p in REQUIRED_PRESET_EXPRESSIONS:
        if req_p not in presets:
            raise ValueError(f"Missing preset expression: {req_p}")
    for req_c in REQUIRED_CUSTOM_EXPRESSIONS:
        if req_c not in custom:
            raise ValueError(f"Missing custom expression: {req_c}")

    for sec_name, sec_map in (("preset", presets), ("custom", custom)):
        for ename, eobj in sec_map.items():
            for b in eobj.get("morphTargetBinds", []):
                ni = b.get("node", -1)
                if not (0 <= ni < len(nodes)):
                    raise ValueError(f"Dangling {sec_name}.{ename} bind node={ni}")
                node_mesh = nodes[ni].get("mesh")
                if node_mesh is None:
                    raise ValueError(f"Expression {sec_name}.{ename} binds to non-mesh node {ni}")
                prims = meshes[node_mesh].get("primitives", [])
                t_idx = b.get("index", -1)
                if not prims or not (0 <= t_idx < len(prims[0].get("targets", []))):
                    raise ValueError(f"Dangling {sec_name}.{ename} target index={t_idx} on node {ni}")
                if sec_name == "custom" and ename in ("Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full", "Sit_Chair_Drape", "Lean_Desk_Drape"):
                    nname = nodes[ni].get("name", "")
                    if nname not in CORE_BIND_NODES_ALLOWLIST:
                        raise ValueError(f"Unexpected non-core bind node {nname} on {ename}")

    # Check VRMC_springBone
    sb = gltf.get("extensions", {}).get("VRMC_springBone", {})
    colliders = sb.get("colliders", [])
    cgroups = sb.get("colliderGroups", [])
    springs = sb.get("springs", [])
    for ci, col in enumerate(colliders):
        if not (0 <= col.get("node", -1) < len(nodes)):
            raise ValueError(f"Dangling collider[{ci}].node")
    for cgi, cg in enumerate(cgroups):
        for ci in cg.get("colliders", []):
            if not (0 <= ci < len(colliders)):
                raise ValueError(f"Dangling colliderGroup[{cgi}].collider={ci}")
    for spi, sp in enumerate(springs):
        sname = sp.get("name", "")
        if sname in STRIPPED_IDOL_SPRINGS:
            raise ValueError(f"Idol SpringBone chain was not stripped: {sname}")
        if "center" in sp and not (0 <= sp["center"] < len(nodes)):
            raise ValueError(f"Dangling spring[{spi}].center")
        for j in sp.get("joints", []):
            if not (0 <= j.get("node", -1) < len(nodes)):
                raise ValueError(f"Dangling spring[{spi}].joint.node")
        for cgi in sp.get("colliderGroups", []):
            if not (0 <= cgi < len(cgroups)):
                raise ValueError(f"Dangling spring[{spi}].colliderGroup={cgi}")

    if len(springs) != 18:
        raise ValueError(f"Expected 18 Core SpringBone chains, found {len(springs)}")
    if len(cgroups) != 13:
        raise ValueError(f"Expected 13 colliderGroups, found {len(cgroups)}")

    return {
        "bytes": file_size,
        "meshes": len(meshes),
        "materials": len(materials),
        "textures": len(textures),
        "images": len(images),
        "nodes": len(nodes),
        "accessors": len(accessors),
        "buffer_views": len(buffer_views),
        "preset_expressions": len(presets),
        "custom_expressions": len(custom),
        "springs": len(springs),
        "collider_groups": len(cgroups),
    }


def parse_args(argv: Optional[List[str]] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Export < 12 MB Mobile Character 2.0 VRM from Desktop VRM.")
    parser.add_argument("--input", type=Path, default=DEFAULT_INPUT, help="Desktop Character 2.0 VRM path")
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT, help="Mobile Character 2.0 VRM output path")
    parser.add_argument("--max-bytes", type=int, default=DEFAULT_MAX_BYTES, help="Maximum allowed output byte size")
    parser.add_argument("--max-tex-dim", type=int, default=1024, help="Max dimension for non-normal textures")
    parser.add_argument("--normal-tex-dim", type=int, default=512, help="Max dimension for normal map textures")
    parser.add_argument("--jpeg-quality", type=int, default=86, help="JPEG quality for OPAQUE textures")
    return parser.parse_args(argv)


def main(argv: Optional[List[str]] = None) -> int:
    args = parse_args(argv)
    try:
        export_mobile_vrm(
            input_path=args.input,
            output_path=args.output,
            max_bytes=args.max_bytes,
            max_tex_dim=args.max_tex_dim,
            normal_tex_dim=args.normal_tex_dim,
            jpeg_quality=args.jpeg_quality,
        )
        return 0
    except Exception as ex:
        print(f"[MobileVRM] ERROR: {ex}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
