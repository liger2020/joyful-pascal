"""
Fallback VRMC_vrm_animation 1.0 Expression Channel Injector
(tools/mocap/vrma_inject_expressions.py)

Rewrites a `.vrma` GLB's JSON + BIN chunks to add expression nodes whose `translation.x`
channel carries per-frame expression weights (`[0, 1]`), matching the VRMC_vrm_animation 1.0
spec (`extensions.VRMC_vrm_animation.expressions.preset.<name>.node` and
`extensions.VRMC_vrm_animation.expressions.custom.<name>.node` for ARKit-52 tracks).
"""

from __future__ import annotations

import json
import math
import struct
from pathlib import Path
from typing import Dict, Mapping, Optional, Sequence


def inject_vrma_expressions(
    vrma_path: Path,
    expressions: Mapping[str, Sequence[float]],
    fps: float,
    output_path: Path | None = None,
    custom_expressions: Optional[Mapping[str, Sequence[float]]] = None,
) -> Dict[str, object]:
    raw = vrma_path.read_bytes()
    if len(raw) < 20:
        raise ValueError(f"Invalid GLB (too small): {vrma_path}")
    magic, version, _total_len = struct.unpack_from("<III", raw, 0)
    if magic != 0x46546C67 or version != 2:
        raise ValueError(f"Invalid GLB header in {vrma_path}")

    json_len, json_type = struct.unpack_from("<II", raw, 12)
    if json_type != 0x4E4F534A:
        raise ValueError(f"Missing JSON chunk in {vrma_path}")
    gltf = json.loads(raw[20 : 20 + json_len].decode("utf-8").rstrip("\x00 "))

    bin_offset = 20 + json_len
    bin_bytes = bytearray()
    if bin_offset + 8 <= len(raw):
        bin_len, bin_type = struct.unpack_from("<II", raw, bin_offset)
        if bin_type == 0x004E4942:
            bin_bytes.extend(raw[bin_offset + 8 : bin_offset + 8 + bin_len])

    nodes = gltf.setdefault("nodes", [])
    scenes = gltf.setdefault("scenes", [{"nodes": []}])
    scene_nodes = scenes[0].setdefault("nodes", [])
    buffers = gltf.setdefault("buffers", [{"byteLength": len(bin_bytes)}])
    buffer_views = gltf.setdefault("bufferViews", [])
    accessors = gltf.setdefault("accessors", [])
    animations = gltf.setdefault("animations", [{"channels": [], "samplers": []}])
    anim = animations[0]
    channels = anim.setdefault("channels", [])
    samplers = anim.setdefault("samplers", [])

    exts = gltf.setdefault("extensions", {})
    vrma_ext = exts.setdefault("VRMC_vrm_animation", {"specVersion": "1.0", "humanoid": {"humanBones": {}}})
    expr_ext = vrma_ext.setdefault("expressions", {})
    preset_ext = expr_ext.setdefault("preset", {})
    custom_ext = expr_ext.get("custom")

    dt = 1.0 / max(1e-3, float(fps))
    injected: list[str] = []
    injected_custom: list[str] = []

    def _append_expr_channel(expr_name: str, vals_raw: Sequence[float], target_map: dict, out_list: list[str]) -> None:
        vals = []
        for raw_v in vals_raw:
            fv = float(raw_v)
            vals.append(max(0.0, min(1.0, fv)) if math.isfinite(fv) else 0.0)
        if not vals or expr_name in target_map:
            return

        node_idx = len(nodes)
        nodes.append({"name": expr_name})
        scene_nodes.append(node_idx)
        target_map[expr_name] = {"node": node_idx}

        while len(bin_bytes) % 4:
            bin_bytes.append(0)
        t_off = len(bin_bytes)
        times = [i * dt for i in range(len(vals))]
        t_bytes = struct.pack("<" + "f" * len(times), *times)
        bin_bytes.extend(t_bytes)
        t_bv = len(buffer_views)
        buffer_views.append({"buffer": 0, "byteOffset": t_off, "byteLength": len(t_bytes)})
        t_acc = len(accessors)
        accessors.append({
            "bufferView": t_bv,
            "componentType": 5126,
            "count": len(times),
            "type": "SCALAR",
            "min": [min(times)],
            "max": [max(times)],
        })

        while len(bin_bytes) % 4:
            bin_bytes.append(0)
        v_off = len(bin_bytes)
        vec_vals = []
        z_tag = 0.0
        for w in vals:
            vec_vals.extend((w, 0.0, z_tag))
        v_bytes = struct.pack("<" + "f" * len(vec_vals), *vec_vals)
        bin_bytes.extend(v_bytes)
        v_bv = len(buffer_views)
        buffer_views.append({"buffer": 0, "byteOffset": v_off, "byteLength": len(v_bytes)})
        v_acc = len(accessors)
        accessors.append({
            "bufferView": v_bv,
            "componentType": 5126,
            "count": len(vals),
            "type": "VEC3",
            "min": [min(vals), 0.0, z_tag],
            "max": [max(vals), 0.0, z_tag],
        })

        smp_idx = len(samplers)
        samplers.append({"input": t_acc, "output": v_acc})
        channels.append({"sampler": smp_idx, "target": {"node": node_idx, "path": "translation"}})
        out_list.append(expr_name)

    for expr_name, vals_raw in expressions.items():
        _append_expr_channel(expr_name, vals_raw, preset_ext, injected)

    if custom_expressions:
        if custom_ext is None:
            custom_ext = {}
        for expr_name, vals_raw in custom_expressions.items():
            _append_expr_channel(expr_name, vals_raw, custom_ext, injected_custom)
        if custom_ext:
            expr_ext["custom"] = custom_ext

    while len(bin_bytes) % 4:
        bin_bytes.append(0)
    buffers[0]["byteLength"] = len(bin_bytes)

    json_bytes = bytearray(json.dumps(gltf, separators=(",", ":"), ensure_ascii=False).encode("utf-8"))
    while len(json_bytes) % 4:
        json_bytes.extend(b" ")

    total_len = 12 + 8 + len(json_bytes) + 8 + len(bin_bytes)
    header = struct.pack("<III", 0x46546C67, 2, total_len)
    json_hdr = struct.pack("<II", len(json_bytes), 0x4E4F534A)
    bin_hdr = struct.pack("<II", len(bin_bytes), 0x004E4942)

    out_file = output_path if output_path is not None else vrma_path
    out_file.write_bytes(header + json_hdr + bytes(json_bytes) + bin_hdr + bytes(bin_bytes))
    return {
        "injected": injected,
        "injected_custom": injected_custom,
        "preset_keys": sorted(preset_ext.keys()),
        "custom_keys": sorted(custom_ext.keys()) if isinstance(custom_ext, dict) else [],
        "file_bytes": total_len,
    }
