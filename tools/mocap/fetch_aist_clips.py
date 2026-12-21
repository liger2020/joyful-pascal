"""Curated AIST++ real human dance mocap fetcher & verifier (tools/mocap/fetch_aist_clips.py).

Downloads Google's official AIST++ v1.0 SMPL motion release (CC BY 4.0) into a temporary
cache directory (never polluting the repository with the 75 MB archive), verifies that
every curated sequence is excluded from `ignore_list.txt` and matches its pinned SHA-256
digest, and exports compact compressed `.npz` archives + provenance `manifest.json` into
`tools/mocap/aist_curated/`.

Usage:
    python tools/mocap/fetch_aist_clips.py
    python tools/mocap/fetch_aist_clips.py --verify-only
    python tools/mocap/fetch_aist_clips.py --zip-path %TEMP%\\aist_plusplus\\motions.zip
"""

from __future__ import annotations

import argparse
import hashlib
import io
import json
import os
import pickle
import pickletools
import sys
import urllib.request
import zipfile
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

import numpy as np


REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_OUT_DIR = Path(__file__).resolve().parent / "aist_curated"
AIST_RELEASE_BASE = "https://github.com/google/aistplusplus_dataset/releases/download/v1.0"
AIST_MOTIONS_URL = f"{AIST_RELEASE_BASE}/motions.zip"
AIST_IGNORE_URL = f"{AIST_RELEASE_BASE}/ignore_list.txt"
AIST_LICENSE = "CC BY 4.0 (AIST++ Dance Motion Dataset, Google AI Perception Team)"
AIST_FPS = 60.0
MAX_UPSTREAM_PKL_BYTES = 16 * 1024 * 1024  # Real AIST++ SMPL .pkl entries are <= 250 KB; caps zip-bomb DoS.

# 11 curated low-loss (<1.70), upright, non-ignored AIST++ v1.0 real human dance phrases
# spanning Pop, Locking, Waacking, Street Jazz, and LA Style Hip-Hop for the 3 built-in routines.
# Every phrase maps onto exact integer beats at 120 BPM with zero deep floor bends or arm glitches.
CURATED_SEQUENCES: List[Dict[str, object]] = [
    # Routine 1: Dance_Cozy_Pop_Groove (24.0s = 3 x 8.0s exact 4-bar phrases @ 120 BPM)
    {
        "seq_id": "gLO_sBM_cAll_d15_mLO2_ch03",
        "routine": "Dance_Cozy_Pop_Groove",
        "phrase_index": 0,
        "genre": "Lock",
        "native_bpm": 100.0,
        "role": "Upbeat Locking pop opener with expressive asymmetric camera-facing hits",
        "expected_pkl_sha256": "4D124D70F62B555522E1982396963AEFAED28D34A9BCC6098406030B43537282",
    },
    {
        "seq_id": "gPO_sBM_cAll_d12_mPO3_ch01",
        "routine": "Dance_Cozy_Pop_Groove",
        "phrase_index": 1,
        "genre": "Pop",
        "native_bpm": 110.0,
        "role": "Crisp musical Pop groove with dynamic bouncy weight shifts",
        "expected_pkl_sha256": "1883BD563E10E9F60C10B01E7E41F0C7E32FD5757502A7D8310C9C261B2BEDA8",
    },
    {
        "seq_id": "gLH_sBM_cAll_d18_mLH4_ch10",
        "routine": "Dance_Cozy_Pop_Groove",
        "phrase_index": 2,
        "genre": "LA Style Hip-Hop",
        "native_bpm": 120.0,
        "role": "Native 120-BPM upright K-pop street groove finale",
        "expected_pkl_sha256": "18E67D4FA7E60A9093393ADFFCCD862669BDC044A11735580973398077FA73CE",
    },
    # Routine 2: Dance_Crystal_Idol_Step (32.0s = 5 beat-exact Waacking idol phrases @ 120 BPM)
    {
        "seq_id": "gWA_sBM_cAll_d25_mWA0_ch06",
        "routine": "Dance_Crystal_Idol_Step",
        "phrase_index": 0,
        "genre": "Waack",
        "native_bpm": 80.0,
        "role": "Front-facing Waacking idol opener with expressive hero pose at t=2.40s",
        "expected_pkl_sha256": "A56D79C99A9F6AE0EB847396FF8818220A988B10F14BBF77FB4CFF72BC057642",
    },
    {
        "seq_id": "gWA_sBM_cAll_d26_mWA0_ch05",
        "routine": "Dance_Crystal_Idol_Step",
        "phrase_index": 1,
        "genre": "Waack",
        "native_bpm": 80.0,
        "role": "Beat-exact 120-BPM Waacking 360-deg runway turn peaking back-facing at t=5.45s",
        "expected_pkl_sha256": "03F02491F5D462089BBB245F1194F259692E34178A162E67C01FA33E32C47826",
    },
    {
        "seq_id": "gWA_sBM_cAll_d25_mWA0_ch05",
        "routine": "Dance_Crystal_Idol_Step",
        "phrase_index": 2,
        "genre": "Waack",
        "native_bpm": 80.0,
        "role": "Soaring overhead Waacking idol chorus returning to front anchor at t=16.0s",
        "expected_pkl_sha256": "BD34F9AD24B75D1872AC5321DCAEB02766CDC7C531C650CD82203515B5725C74",
    },
    {
        "seq_id": "gWA_sBM_cAll_d25_mWA0_ch07",
        "routine": "Dance_Crystal_Idol_Step",
        "phrase_index": 3,
        "genre": "Waack",
        "native_bpm": 80.0,
        "role": "High-energy Waacking dance break with soaring asymmetrical arm lines",
        "expected_pkl_sha256": "1D84D5539F10B2C779D3AC4E79733446BE8AEF8D661F06F62D07659DF8A0DACA",
    },
    {
        "seq_id": "gWA_sBM_cAll_d25_mWA0_ch08",
        "routine": "Dance_Crystal_Idol_Step",
        "phrase_index": 4,
        "genre": "Waack",
        "native_bpm": 80.0,
        "role": "Upright high-arms Starlight Waacking stage finale wrapping seamlessly to t=0",
        "expected_pkl_sha256": "6470CE3BF4CA59BFE3F224624B80C2158A513199D347C0F55B315184D0D4DEE5",
    },
    # Routine 3: Dance_Mellow_Sway (24.0s = 3 x 8.0s exact 4-bar phrases @ 120 BPM)
    {
        "seq_id": "gJS_sBM_cAll_d03_mJS3_ch07",
        "routine": "Dance_Mellow_Sway",
        "phrase_index": 0,
        "genre": "Street Jazz",
        "native_bpm": 110.0,
        "role": "Lyrical Street Jazz front-facing sway (compact footprint, strong showcase asymmetry)",
        "expected_pkl_sha256": "24DB42E1B9552C76A4772F4B76F9289D374BFA2CEE46B2AA2EB11ECFC65310DE",
    },
    {
        "seq_id": "gJS_sBM_cAll_d03_mJS3_ch09",
        "routine": "Dance_Mellow_Sway",
        "phrase_index": 1,
        "genre": "Street Jazz",
        "native_bpm": 110.0,
        "role": "Upright fluid side-to-side Street Jazz ribbon transfer (zero face-down bend)",
        "expected_pkl_sha256": "03B601EC1316A127B46661D33FB2BAE209AE8D07E02C2CB9F4900AE322EA602B",
    },
    {
        "seq_id": "gLO_sBM_cAll_d15_mLO2_ch05",
        "routine": "Dance_Mellow_Sway",
        "phrase_index": 2,
        "genre": "Lock",
        "native_bpm": 100.0,
        "role": "Graceful compact-footprint upper-body melodic flow wrapping cleanly to t=0",
        "expected_pkl_sha256": "0749BD9175BBEB2811868F1AA36EB2B2959B5E5D83628FD46699CDB3D932A0B8",
    },
]

def _safe_numpy_dtype(*args: object, **kwargs: object) -> np.dtype:
    dt = np.dtype(*args, **kwargs)
    if dt.hasobject:
        raise pickle.UnpicklingError(f"Disallowed object-bearing NumPy dtype: {dt!r}")
    return dt


_NP_CORE = getattr(np, "_core", None) or np.core
_ALLOWED_PICKLE_GLOBALS: Dict[Tuple[str, str], object] = {
    ("numpy.core.multiarray", "_reconstruct"): _NP_CORE.multiarray._reconstruct,
    ("numpy._core.multiarray", "_reconstruct"): _NP_CORE.multiarray._reconstruct,
    ("numpy.core.multiarray", "scalar"): _NP_CORE.multiarray.scalar,
    ("numpy._core.multiarray", "scalar"): _NP_CORE.multiarray.scalar,
    ("numpy", "ndarray"): np.ndarray,
    ("numpy", "dtype"): _safe_numpy_dtype,
}
if hasattr(_NP_CORE.numeric, "_frombuffer"):
    _ALLOWED_PICKLE_GLOBALS[("numpy.core.numeric", "_frombuffer")] = _NP_CORE.numeric._frombuffer
    _ALLOWED_PICKLE_GLOBALS[("numpy._core.numeric", "_frombuffer")] = _NP_CORE.numeric._frombuffer

# Explicit opcode allowlist: excludes EXT1/EXT2/EXT4 (copyreg._extension_cache bypass),
# PERSID/BINPERSID, INST/OBJ/NEWOBJ/NEWOBJ_EX, and out-of-band NEXT_BUFFER/READONLY_BUFFER.
_ALLOWED_PICKLE_OPCODES = frozenset({
    "INT", "BININT", "BININT1", "BININT2", "LONG", "LONG1", "LONG4",
    "FLOAT", "BINFLOAT", "NONE", "NEWTRUE", "NEWFALSE",
    "STRING", "BINSTRING", "SHORT_BINSTRING",
    "UNICODE", "SHORT_BINUNICODE", "BINUNICODE", "BINUNICODE8",
    "BINBYTES", "SHORT_BINBYTES", "BINBYTES8", "BYTEARRAY8",
    "EMPTY_LIST", "APPEND", "APPENDS", "LIST",
    "EMPTY_TUPLE", "TUPLE", "TUPLE1", "TUPLE2", "TUPLE3",
    "EMPTY_DICT", "DICT", "SETITEM", "SETITEMS",
    "EMPTY_SET", "ADDITEMS", "FROZENSET",
    "POP", "DUP", "MARK", "POP_MARK",
    "GET", "BINGET", "LONG_BINGET", "PUT", "BINPUT", "LONG_BINPUT", "MEMOIZE",
    "PROTO", "FRAME", "STOP",
    "GLOBAL", "STACK_GLOBAL", "REDUCE", "BUILD",
})


def _validate_pickle_stream(raw_pkl: bytes) -> None:
    """Validate pickle opcodes and framing before invoking C _pickle.Unpickler."""
    if not raw_pkl:
        raise pickle.UnpicklingError("Empty pickle stream")
    if len(raw_pkl) > MAX_UPSTREAM_PKL_BYTES:
        raise pickle.UnpicklingError(
            f"Pickle stream exceeds maximum allowed size ({len(raw_pkl)} > {MAX_UPSTREAM_PKL_BYTES} bytes)"
        )
    stop_pos: Optional[int] = None
    try:
        for op, _arg, pos in pickletools.genops(raw_pkl):
            if op.name not in _ALLOWED_PICKLE_OPCODES:
                raise pickle.UnpicklingError(f"Disallowed pickle opcode: {op.name}")
            if op.name == "STOP":
                stop_pos = pos
    except pickle.UnpicklingError:
        raise
    except Exception as exc:
        raise pickle.UnpicklingError(f"Malformed pickle stream: {exc}") from exc
    if stop_pos is None or stop_pos + 1 != len(raw_pkl):
        raise pickle.UnpicklingError("Pickle stream missing terminal STOP or contains trailing bytes")


def _reject_unsafe_numpy_objects(root: object) -> None:
    """Iteratively verify no object-dtype NumPy arrays/dtypes exist in the unpickled graph."""
    stack: List[object] = [root]
    seen: set[int] = set()
    while stack:
        obj = stack.pop()
        obj_id = id(obj)
        if obj_id in seen:
            continue
        seen.add(obj_id)
        if isinstance(obj, np.dtype):
            if obj.hasobject:
                raise pickle.UnpicklingError(f"Disallowed object-bearing NumPy dtype: {obj!r}")
        elif isinstance(obj, (np.ndarray, np.generic)):
            if obj.dtype.hasobject:
                raise pickle.UnpicklingError(f"Disallowed object-dtype NumPy payload: {obj.dtype!r}")
        elif isinstance(obj, dict):
            stack.extend(obj.keys())
            stack.extend(obj.values())
        elif isinstance(obj, (list, tuple, set, frozenset)):
            stack.extend(obj)


class RestrictedNumpyUnpickler(pickle.Unpickler):
    """Restricted Unpickler allowing ONLY safe numeric NumPy array/scalar reconstruction (CWE-502)."""

    def __init__(self, file: io.BufferedIOBase, **kwargs: object) -> None:
        self._source_stream = file
        self._validated_buf = io.BytesIO()
        super().__init__(self._validated_buf, **kwargs)

    def load(self) -> object:
        raw = self._source_stream.read(MAX_UPSTREAM_PKL_BYTES + 1)
        if not isinstance(raw, (bytes, bytearray)):
            raise pickle.UnpicklingError(f"Expected bytes from pickle stream, got {type(raw).__name__}")
        raw_bytes = bytes(raw)
        _validate_pickle_stream(raw_bytes)
        self._validated_buf.seek(0)
        self._validated_buf.truncate(0)
        self._validated_buf.write(raw_bytes)
        self._validated_buf.seek(0)
        result = super().load()
        _reject_unsafe_numpy_objects(result)
        return result

    def find_class(self, module: str, name: str) -> object:
        key = (module, name)
        if key in _ALLOWED_PICKLE_GLOBALS:
            return _ALLOWED_PICKLE_GLOBALS[key]
        raise pickle.UnpicklingError(f"Disallowed pickle global: {module}.{name}")

    def persistent_load(self, pid: object) -> object:
        raise pickle.UnpicklingError(f"Disallowed pickle persistent ID: {pid!r}")


def safe_loads_numpy_pickle(raw_pkl: bytes) -> object:
    """Deserialize an AIST++ SMPL pickle payload using only allow-listed opcodes and numeric NumPy primitives."""
    if not isinstance(raw_pkl, (bytes, bytearray)):
        raise pickle.UnpicklingError(f"Expected bytes payload, got {type(raw_pkl).__name__}")
    return RestrictedNumpyUnpickler(io.BytesIO(raw_pkl)).load()


def _sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest().upper()


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def _download_if_missing(url: str, dst: Path) -> Path:
    if not url.startswith("https://"):
        raise ValueError(f"Refusing non-HTTPS download URL: {url}")
    dst.parent.mkdir(parents=True, exist_ok=True)
    if dst.is_file() and dst.stat().st_size > 0:
        return dst
    print(f"[AIST++] Downloading {url} -> {dst}")
    req = urllib.request.Request(url, headers={"User-Agent": "JoyfulPascal-AIST-Fetcher/1.0"})
    part_dst = dst.with_suffix(dst.suffix + ".part")
    try:
        with urllib.request.urlopen(req, timeout=180) as resp, part_dst.open("wb") as out:
            while True:
                chunk = resp.read(1024 * 1024)
                if not chunk:
                    break
                out.write(chunk)
        os.replace(part_dst, dst)
    except Exception:
        part_dst.unlink(missing_ok=True)
        raise
    return dst


def _read_zip_member_bounded(zf: zipfile.ZipFile, member: str, max_bytes: int) -> bytes:
    info = zf.getinfo(member)
    if info.file_size > max_bytes:
        raise ValueError(
            f"Upstream AIST++ zip entry {member} exceeds max size cap "
            f"({info.file_size} > {max_bytes} bytes)"
        )
    with zf.open(info, "r") as stream:
        raw = stream.read(max_bytes + 1)
    if len(raw) > max_bytes:
        raise ValueError(
            f"Upstream AIST++ zip entry {member} decompressed past max size cap ({max_bytes} bytes)"
        )
    return raw


def extract_curated_clips(
    zip_path: Path,
    ignore_path: Optional[Path] = None,
    out_dir: Path = DEFAULT_OUT_DIR,
) -> Dict[str, object]:
    out_dir.mkdir(parents=True, exist_ok=True)
    ignored = set()
    if ignore_path is not None and ignore_path.is_file():
        ignored = {ln.strip() for ln in ignore_path.read_text(encoding="utf-8").splitlines() if ln.strip()}

    entries: List[Dict[str, object]] = []
    with zipfile.ZipFile(zip_path, "r") as zf:
        for meta in CURATED_SEQUENCES:
            seq_id = str(meta["seq_id"])
            if seq_id in ignored:
                raise RuntimeError(f"Curated sequence {seq_id} appears in AIST++ ignore_list.txt!")
            member = f"motions/{seq_id}.pkl"
            raw_pkl = _read_zip_member_bounded(zf, member, MAX_UPSTREAM_PKL_BYTES)
            pkl_sha = _sha256_bytes(raw_pkl)
            expected_pkl_sha = str(meta.get("expected_pkl_sha256", "")).upper()
            if not expected_pkl_sha:
                raise ValueError(f"Curated sequence {seq_id} is missing pinned expected_pkl_sha256")
            if pkl_sha != expected_pkl_sha:
                raise ValueError(
                    f"SHA-256 mismatch for upstream AIST++ entry {member}: "
                    f"got {pkl_sha}, expected {expected_pkl_sha}"
                )
            payload = safe_loads_numpy_pickle(raw_pkl)
            if not isinstance(payload, dict):
                raise ValueError(f"Unexpected AIST++ pickle root type for {seq_id}: {type(payload).__name__}")

            smpl_poses = np.asarray(payload["smpl_poses"], dtype=np.float32).reshape(-1, 24, 3)
            smpl_trans = np.asarray(payload["smpl_trans"], dtype=np.float32).reshape(-1, 3)
            smpl_scaling = np.asarray(payload["smpl_scaling"], dtype=np.float32).reshape(1)
            smpl_loss = float(payload.get("smpl_loss", 0.0))

            if smpl_poses.shape[0] < 60 or smpl_poses.shape[0] != smpl_trans.shape[0]:
                raise ValueError(f"Unexpected AIST++ shape for {seq_id}: poses={smpl_poses.shape}, trans={smpl_trans.shape}")
            if not (
                np.all(np.isfinite(smpl_poses))
                and np.all(np.isfinite(smpl_trans))
                and np.all(np.isfinite(smpl_scaling))
                and float(smpl_scaling[0]) > 0.0
            ):
                raise ValueError(f"Non-finite or invalid scaling values in AIST++ clip {seq_id}")

            npz_path = out_dir / f"{seq_id}.npz"
            np.savez_compressed(
                npz_path,
                smpl_poses=smpl_poses,
                smpl_trans=smpl_trans,
                smpl_scaling=smpl_scaling,
                smpl_loss=np.array([smpl_loss], dtype=np.float32),
                fps=np.array([AIST_FPS], dtype=np.float32),
                native_bpm=np.array([float(meta["native_bpm"])], dtype=np.float32),
            )

            entry = {k: v for k, v in meta.items() if k != "expected_pkl_sha256"}
            entry.update({
                "file": npz_path.name,
                "frame_count": int(smpl_poses.shape[0]),
                "duration_sec": round(float(smpl_poses.shape[0]) / AIST_FPS, 4),
                "smpl_loss": round(smpl_loss, 4),
                "smpl_scaling": round(float(smpl_scaling[0]), 4),
                "upstream_pkl_sha256": pkl_sha,
                "npz_sha256": _sha256_file(npz_path),
                "npz_bytes": int(npz_path.stat().st_size),
            })
            entries.append(entry)
            print(
                f"[AIST++] Packed {seq_id}.npz ({entry['frame_count']}f, {entry['duration_sec']:.2f}s, "
                f"bpm={meta['native_bpm']:.0f}, loss={entry['smpl_loss']:.2f}, {entry['npz_bytes']/1024:.1f} KB)"
            )

    manifest = {
        "schema_version": 1,
        "dataset": "AIST++ Dance Motion Dataset v1.0",
        "license": AIST_LICENSE,
        "source_release_url": AIST_MOTIONS_URL,
        "fps": AIST_FPS,
        "clip_count": len(entries),
        "clips": entries,
    }
    manifest_path = out_dir / "manifest.json"
    with manifest_path.open("w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")
    total_kb = sum(int(e["npz_bytes"]) for e in entries) / 1024.0
    print(f"[AIST++] Wrote {manifest_path} ({len(entries)} curated clips, total {total_kb:.1f} KB)")
    return manifest


def verify_curated_dir(out_dir: Path = DEFAULT_OUT_DIR) -> List[str]:
    errors: List[str] = []
    manifest_path = out_dir / "manifest.json"
    if not manifest_path.is_file():
        return [f"Missing manifest: {manifest_path}"]
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except Exception as exc:
        return [f"Malformed manifest JSON {manifest_path}: {exc}"]
    if not isinstance(manifest, dict):
        return [f"Manifest root must be a JSON object: {manifest_path}"]
    clips = manifest.get("clips")
    if not isinstance(clips, list):
        return [f"Manifest 'clips' must be a list: {manifest_path}"]
    if manifest.get("clip_count") != len(clips):
        errors.append(f"Manifest clip_count ({manifest.get('clip_count')}) != len(clips) ({len(clips)})")

    out_dir_resolved = out_dir.resolve()
    expected_ids = {str(c["seq_id"]) for c in CURATED_SEQUENCES}
    expected_pkl_by_id = {
        str(c["seq_id"]): str(c.get("expected_pkl_sha256", "")).upper() for c in CURATED_SEQUENCES
    }
    found_ids: set[str] = set()
    expected_files: set[str] = set()
    for entry in clips:
        if not isinstance(entry, dict):
            errors.append(f"Manifest clip entry must be an object, got {type(entry).__name__}")
            continue
        seq_id = str(entry.get("seq_id", ""))
        if seq_id in found_ids:
            errors.append(f"Duplicate curated sequence in manifest: {seq_id}")
            continue
        found_ids.add(seq_id)
        if seq_id in expected_pkl_by_id:
            expected_pkl = expected_pkl_by_id[seq_id]
            if not expected_pkl:
                errors.append(f"Missing pinned expected_pkl_sha256 for {seq_id}")
            elif str(entry.get("upstream_pkl_sha256", "")).upper() != expected_pkl:
                errors.append(
                    f"Upstream PKL SHA-256 mismatch for {seq_id}: "
                    f"{entry.get('upstream_pkl_sha256')} != {expected_pkl}"
                )
        file_name = str(entry.get("file", ""))
        canonical_name = f"{seq_id}.npz"
        if not file_name or Path(file_name).name != file_name or file_name != canonical_name:
            errors.append(f"Invalid or unsafe manifest filename for {seq_id}: {file_name!r} (expected {canonical_name!r})")
            continue
        npz_path = (out_dir / file_name).resolve()
        if npz_path.parent != out_dir_resolved:
            errors.append(f"Manifest filename escapes curated dir for {seq_id}: {file_name!r}")
            continue
        expected_files.add(file_name)
        if not npz_path.is_file():
            errors.append(f"Missing curated NPZ: {npz_path}")
            continue
        actual_sha = _sha256_file(npz_path)
        if actual_sha != str(entry.get("npz_sha256", "")).upper():
            errors.append(f"SHA-256 mismatch for {npz_path.name}: {actual_sha} != {entry.get('npz_sha256')}")
        with np.load(npz_path, allow_pickle=False) as data:
            poses = data["smpl_poses"]
            trans = data["smpl_trans"]
            scaling = data["smpl_scaling"]
            if poses.ndim != 3 or poses.shape[0] < 60 or poses.shape[1:] != (24, 3):
                errors.append(f"Bad smpl_poses shape in {npz_path.name}: {poses.shape}")
            if trans.ndim != 2 or trans.shape != (poses.shape[0], 3):
                errors.append(f"Bad smpl_trans shape in {npz_path.name}: {trans.shape}")
            if entry.get("frame_count") != int(poses.shape[0]):
                errors.append(f"Frame count mismatch for {npz_path.name}: {entry.get('frame_count')} != {poses.shape[0]}")
            if not (
                np.all(np.isfinite(poses))
                and np.all(np.isfinite(trans))
                and np.all(np.isfinite(scaling))
                and scaling.size == 1
                and float(scaling.reshape(-1)[0]) > 0.0
            ):
                errors.append(f"Non-finite or invalid scaling values in {npz_path.name}")
    missing = sorted(expected_ids - found_ids)
    if missing:
        errors.append(f"Manifest missing curated sequences: {', '.join(missing)}")
    extra_manifest = sorted(found_ids - expected_ids)
    if extra_manifest:
        errors.append(f"Manifest contains uncurated sequences: {', '.join(extra_manifest)}")
    actual_npz_files = {p.name for p in out_dir.glob("*.npz")}
    stray_npz = sorted(actual_npz_files - expected_files)
    if stray_npz:
        errors.append(f"Stray unmanifested .npz files in {out_dir}: {', '.join(stray_npz)}")
    return errors


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Fetch and verify curated AIST++ SMPL dance clips.")
    parser.add_argument("--zip-path", type=Path, default=None, help="Existing local motions.zip path.")
    parser.add_argument("--ignore-path", type=Path, default=None, help="Existing local ignore_list.txt path.")
    parser.add_argument("--out-dir", type=Path, default=DEFAULT_OUT_DIR, help="Output directory for curated .npz clips.")
    parser.add_argument("--verify-only", action="store_true", help="Only verify existing curated .npz files and manifest.")
    args = parser.parse_args(argv)

    if args.verify_only:
        errs = verify_curated_dir(args.out_dir)
        if errs:
            for e in errs:
                print(f"[AIST++] ERROR: {e}", file=sys.stderr)
            return 1
        print(f"[AIST++] VERIFIED: all {len(CURATED_SEQUENCES)} curated clips match manifest SHA-256.")
        return 0

    temp_cache = Path(os.environ.get("TEMP", ".")) / "aist_plusplus"
    zip_path = args.zip_path or (temp_cache / "motions.zip")
    ignore_path = args.ignore_path or (temp_cache / "ignore_list.txt")

    _download_if_missing(AIST_IGNORE_URL, ignore_path)
    _download_if_missing(AIST_MOTIONS_URL, zip_path)
    extract_curated_clips(zip_path=zip_path, ignore_path=ignore_path, out_dir=args.out_dir)

    errs = verify_curated_dir(args.out_dir)
    if errs:
        for e in errs:
            print(f"[AIST++] ERROR: {e}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
