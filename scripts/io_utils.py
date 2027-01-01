"""Shared deterministic binary I/O, SHA-256 hashing, GLB/VRM chunk pack/unpack,
and Blender scene-clearing helpers for `scripts/*.py`.

Pure-Python helpers (`sha256_file`, `pad4_bytes`, `load_glb`, `save_glb`) require no
Blender runtime and can be imported freely from standalone CPython tools and pytest.
Blender helpers (`clear_scene`, `clear_scene_keep_addons`) gracefully no-op when
imported outside Blender.
"""

from __future__ import annotations

import hashlib
import json
import struct
from pathlib import Path
from typing import Any, Tuple, Union

try:
    import addon_utils
    import bpy
except ImportError:
    addon_utils = None  # type: ignore[assignment]
    bpy = None  # type: ignore[assignment]


GLB_MAGIC = 0x46546C67
GLB_VERSION = 2
GLB_CHUNK_JSON = 0x4E4F534A
GLB_CHUNK_BIN = 0x004E4942

PathLike = Union[str, Path]


def sha256_file(path: PathLike, *, uppercase: bool = True) -> str:
    """Computes streaming SHA-256 hex digest of a file."""
    h = hashlib.sha256()
    with Path(path).open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    digest = h.hexdigest()
    return digest.upper() if uppercase else digest


def pad4_bytes(buf: bytearray, pad_byte: int = 0x00) -> bytearray:
    """Pads a mutable bytearray in-place to a 4-byte boundary."""
    rem = len(buf) % 4
    if rem:
        buf.extend(bytes([pad_byte]) * (4 - rem))
    return buf


def load_glb(path: PathLike, *, require_bin: bool = True) -> Tuple[dict[str, Any], bytearray]:
    """Reads a glTF 2.0 binary (`.glb` / `.vrm`) container into `(gltf_json_dict, bin_bytearray)`."""
    p = Path(path)
    with p.open("rb") as f:
        header = f.read(12)
        if len(header) < 12:
            raise ValueError(f"Truncated GLB header in {p}")
        magic, ver, _total_len = struct.unpack("<III", header)
        if magic != GLB_MAGIC or ver != GLB_VERSION:
            raise ValueError(f"Invalid glTF2/VRM header in {p}: magic=0x{magic:08x}, ver={ver}")

        gltf: dict[str, Any] | None = None
        bin_data: bytearray | None = None
        while True:
            chunk_hdr = f.read(8)
            if not chunk_hdr:
                break
            if len(chunk_hdr) < 8:
                raise ValueError(f"Truncated chunk header in {p}")
            chunk_len, chunk_type = struct.unpack("<II", chunk_hdr)
            chunk_payload = f.read(chunk_len)
            if len(chunk_payload) < chunk_len:
                raise ValueError(f"Truncated chunk payload in {p}")
            if chunk_type == GLB_CHUNK_JSON and gltf is None:
                gltf = json.loads(chunk_payload.decode("utf-8"))
            elif chunk_type == GLB_CHUNK_BIN and bin_data is None:
                bin_data = bytearray(chunk_payload)

    if gltf is None:
        raise ValueError(f"Missing JSON chunk in {p}")
    if bin_data is None:
        if require_bin:
            raise ValueError(f"Missing BIN chunk in {p}")
        bin_data = bytearray()
    return gltf, bin_data


def save_glb(path: PathLike, gltf: dict[str, Any], bin_data: bytearray) -> int:
    """Writes `(gltf_json_dict, bin_bytearray)` to a 4-byte-aligned glTF 2.0 `.glb`/`.vrm` file."""
    pad4_bytes(bin_data, 0x00)
    buffers = gltf.get("buffers")
    if isinstance(buffers, list) and len(buffers) > 0 and isinstance(buffers[0], dict):
        buffers[0]["byteLength"] = len(bin_data)
    else:
        gltf["buffers"] = [{"byteLength": len(bin_data)}]

    json_bytes = bytearray(json.dumps(gltf, separators=(",", ":")).encode("utf-8"))
    pad4_bytes(json_bytes, 0x20)
    total_len = 12 + 8 + len(json_bytes) + 8 + len(bin_data)

    p = Path(path)
    p.resolve().parent.mkdir(parents=True, exist_ok=True)
    with p.open("wb") as f:
        f.write(struct.pack("<III", GLB_MAGIC, GLB_VERSION, total_len))
        f.write(struct.pack("<II", len(json_bytes), GLB_CHUNK_JSON))
        f.write(json_bytes)
        f.write(struct.pack("<II", len(bin_data), GLB_CHUNK_BIN))
        f.write(bin_data)
    return total_len


def clear_scene(
    *,
    enable_vrm_addon: bool = False,
    remove_unused_only: bool = False,
    include_lights: bool = True,
    include_images: bool = True,
    include_armatures: bool = False,
    include_actions: bool = False,
) -> None:
    """Clears the current Blender scene objects and datablocks (safe no-op outside Blender)."""
    if bpy is None:
        return
    if enable_vrm_addon and addon_utils is not None:
        addon_utils.enable("bl_ext.blender_org.vrm", default_set=True)

    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)

    collections = [bpy.data.meshes, bpy.data.materials]
    if include_armatures:
        collections.append(bpy.data.armatures)
    if include_lights:
        collections.append(bpy.data.lights)
    if include_images:
        collections.append(bpy.data.images)

    for col in collections:
        for item in list(col):
            if not remove_unused_only or item.users == 0:
                col.remove(item)

    if include_actions:
        for act in list(bpy.data.actions):
            bpy.data.actions.remove(act)


def clear_scene_keep_addons(*, include_images: bool = True) -> None:
    """Enables the Blender VRM addon and clears objects plus zero-user datablocks."""
    clear_scene(
        enable_vrm_addon=True,
        remove_unused_only=True,
        include_lights=False,
        include_images=include_images,
        include_armatures=True,
        include_actions=False,
    )
