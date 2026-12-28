"""Round 4 (#12 / U18) golden vectors, schema, SPZ parser, and cross-platform contract tests."""

import base64
import gzip
import hashlib
import hmac
import json
import struct
from pathlib import Path

import jsonschema

REPO_ROOT = Path(__file__).resolve().parents[2]
VECTORS_PATH = REPO_ROOT / "tests" / "golden" / "u18_lan_mesh_binary_vectors.json"
SCHEMA_PATH = REPO_ROOT / "schemas" / "companion_dto_v2.schema.json"


def _load_vectors():
    return json.loads(VECTORS_PATH.read_text(encoding="utf-8"))


def _load_schema():
    return json.loads(SCHEMA_PATH.read_text(encoding="utf-8"))


def test_u18_v3_ephemeral_session_key_and_chunk_mac_vectors():
    vec = _load_vectors()
    sk = vec["v3SessionKeyVector"]
    ltk = bytes.fromhex(sk["longTermKeyHex"])
    assert len(ltk) == 32

    hello_msg = f"hello|v3|{sk['peerId']}|{sk['clientNonceHex']}|{sk['clientTimestampMs']}".encode("utf-8")
    assert hmac.new(ltk, hello_msg, hashlib.sha256).hexdigest() == sk["expectedHelloMacHex"]

    ack_msg = (
        f"ack|v3|{sk['peerId']}|{sk['clientNonceHex']}|{sk['serverNonceHex']}|{sk['serverTimestampMs']}"
    ).encode("utf-8")
    assert hmac.new(ltk, ack_msg, hashlib.sha256).hexdigest() == sk["expectedAckMacHex"]

    session_info = f"miyuki-lan-mesh-v3-session|{sk['peerId']}|{sk['clientNonceHex']}|{sk['serverNonceHex']}".encode(
        "utf-8"
    )
    session_key = hmac.new(ltk, session_info, hashlib.sha256).digest()
    assert session_key.hex() == sk["expectedSessionKeyHex"]

    enc_key = hmac.new(session_key, b"miyuki-lan-mesh-enc-v3", hashlib.sha256).digest()
    mac_key = hmac.new(session_key, b"miyuki-lan-mesh-mac-v3", hashlib.sha256).digest()
    assert enc_key.hex() == sk["expectedEncKeyHex"]
    assert mac_key.hex() == sk["expectedMacKeyHex"]

    cv = vec["binaryChunkMacVector"]
    payload = base64.b64decode(cv["payloadB64"])
    assert hashlib.sha256(payload).hexdigest() == cv["assetSha256"]
    chunk_hdr = (
        f"chunk|v3|{cv['peerId']}|{cv['assetKind']}|{cv['assetId']}|{cv['fileName']}|"
        f"{cv['assetSha256']}|{cv['offset']}|{cv['totalBytes']}|{cv['chunkIndex']}|"
    ).encode("utf-8")
    assert hmac.new(mac_key, chunk_hdr + payload, hashlib.sha256).hexdigest() == cv["expectedChunkMacHex"]


def test_u18_spz_golden_header_and_rejection_vectors():
    vec = _load_vectors()
    caps = vec["caps"]
    spz = vec["spzVectors"]

    valid_gz = base64.b64decode(spz["validSpzV2Base64"])
    assert valid_gz[:2] == b"\x1f\x8b"
    raw = gzip.decompress(valid_gz)
    assert len(raw) == spz["validSpzV2UncompressedBytes"]
    magic, version, num_points, sh_degree, frac_bits, flags, reserved = struct.unpack("<IIIBBBB", raw[:16])
    assert magic == 0x5053474E
    assert version == 2
    assert num_points == spz["validSpzV2Points"]
    assert sh_degree == 0
    assert frac_bits == 12
    assert flags == 0 and reserved == 0

    bad_raw = gzip.decompress(base64.b64decode(spz["invalidMagicSpzBase64"]))
    bad_magic = struct.unpack("<I", bad_raw[:4])[0]
    assert bad_magic != 0x5053474E

    bomb_raw = gzip.decompress(base64.b64decode(spz["overPointCapSpzBase64"]))
    _, _, bomb_points = struct.unpack("<III", bomb_raw[:12])
    assert bomb_points > caps["maxSpzPoints"]


def test_u18_schema_validates_crdt_sync_meta_and_rejects_unknown_fields():
    schema = _load_schema()
    defs = schema["$defs"]
    assert "crdtSyncMeta" in schema["properties"]
    assert "CrdtSyncMeta" in defs
    assert "CrdtDomainWatermark" in defs
    assert "CrdtTombstone" in defs
    assert defs["CrdtSyncMeta"]["additionalProperties"] is False
    assert defs["CrdtDomainWatermark"]["additionalProperties"] is False
    assert defs["CrdtTombstone"]["additionalProperties"] is False

    vec = _load_vectors()["crdtMergeVector"]
    validator = jsonschema.Draft202012Validator(
        {"$ref": "#/$defs/CrdtSyncMeta", "$defs": defs}
    )
    validator.validate(vec["local"])
    validator.validate(vec["remote"])

    # Reject additionalProperties
    bad = dict(vec["local"])
    bad["unexpectedField"] = 123
    errors = list(validator.iter_errors(bad))
    assert errors, "CrdtSyncMeta must reject unknown properties"


def test_u18_android_backup_rules_and_proguard_cover_glance_and_staging():
    android_root = REPO_ROOT / "android-companion-app" / "app"
    backup_xml = (android_root / "src" / "main" / "res" / "xml" / "backup_rules.xml").read_text(encoding="utf-8")
    extract_xml = (android_root / "src" / "main" / "res" / "xml" / "data_extraction_rules.xml").read_text(
        encoding="utf-8"
    )
    for required in ('path="datastore"', 'path="lan_sync_staging"'):
        assert required in backup_xml, f"Missing {required} in backup_rules.xml"
        assert extract_xml.count(required) >= 2, f"Missing {required} in both cloud-backup & device-transfer"

    proguard = (android_root / "proguard-rules.pro").read_text(encoding="utf-8")
    for keep_hint in ("LanMeshSyncWorker", "MiyukiGlanceWidget", "MiyukiGlanceWidgetReceiver"):
        assert keep_hint in proguard, f"Missing ProGuard keep rule for {keep_hint}"
