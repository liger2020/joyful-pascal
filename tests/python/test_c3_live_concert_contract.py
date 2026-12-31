"""Feature #15 (C3) Autonomous Live Concert Broadcast & Room-Sync Stage contract verification."""

from __future__ import annotations

import json
import math
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = ROOT / "tests" / "golden" / "c3_live_concert_vectors.json"
CS_CONTRACTS = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "LiveConcertContracts.cs"
CS_GROUP_DIR = ROOT / "packages-shared" / "com.joyfulpascal.miyuki.core" / "Runtime" / "GroupDance" / "GroupDanceDirector.cs"
CS_LAN_PROTO = ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Sync" / "LanMeshProtocol.cs"
CS_LAN_SYNC = ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Sync" / "LanContinuousMeshSyncService.cs"
CS_HEARTH = ROOT / "unity-miyuki-desktop" / "Assets" / "Scripts" / "Services" / "Behavior" / "LocalAmbientHearthClient.cs"
KT_CONTRACTS = (
    ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "ai"
    / "LiveConcertContracts.kt"
)
KT_LAN_PROTO = (
    ROOT
    / "android-companion-app"
    / "app"
    / "src"
    / "main"
    / "kotlin"
    / "com"
    / "joyfulpascal"
    / "companion"
    / "sync"
    / "LanMeshProtocol.kt"
)

VALID_FORMATIONS = ("Duo", "Triangle", "VShape", "Diamond", "Line5")
VALID_SYNCS = ("Unison", "Mirror", "CanonWave")
VALID_VERBS = {
    "statuspoll", "status", "play", "start", "pause", "stop",
    "nexttrack", "next", "encore", "setformation", "setsyncpattern", "cameracut", "hypepulse",
}
SETLIST_SPOTS = [
    (0.38, 0.78, 1.00, 4200),
    (1.00, 0.56, 0.78, 3600),
    (0.58, 0.68, 1.00, 2900),
]
ENCORE_SPOT = (1.00, 0.78, 0.34, 4500)


def _f32(x: float) -> float:
    return struct.unpack("f", struct.pack("f", x))[0]


def _clamp(x: float, lo: float, hi: float) -> float:
    return max(lo, min(hi, x))


def _resolve_cap(profile: str, longevity: str) -> int:
    lon = longevity.strip().lower().replace("_", "").replace("-", "").replace(" ", "")
    if "survival" in lon or "coldhibernat" in lon:
        return 2
    norm = profile.strip().lower().replace("_", "").replace("-", "").replace(" ", "")
    if "12gb" in norm or "desktop12" in norm:
        return 5
    if "6gb" in norm or "longevity6" in norm or "survival" in norm:
        return 2
    if "8gb" in norm or "laptop8" in norm:
        return 3
    return 3


def _clamp_formation(req_form: str, req_count: int, max_dancers: int) -> tuple[str, int]:
    cap = int(_clamp(max_dancers, 2, 5))
    clean = req_form.strip().replace("-", "").replace("_", "").replace(" ", "")
    canonical = next((f for f in VALID_FORMATIONS if f.lower() == clean.lower()), "VShape")
    desired = int(_clamp(req_count, 2, 5))
    if canonical == "Duo":
        desired = 2
    elif canonical in ("Line5", "Diamond"):
        desired = max(desired, 5)
    elif canonical in ("VShape", "Triangle"):
        desired = max(desired, 3)
    cnt = int(_clamp(desired, 2, cap))
    if cnt <= 2:
        return ("Duo", cnt)
    if cnt == 3:
        return ("Triangle" if canonical in ("Line5", "Diamond") else canonical, cnt)
    return (canonical, cnt)


def _is_safe_ascii(val: str, max_len: int) -> bool:
    if len(val) > max_len or ".." in val:
        return False
    return all(c.isalnum() or c in "_-" for c in val)


def _validate_remote(verb: str, arg: str, byte_len: int) -> tuple[bool, str]:
    if byte_len < 0 or byte_len > 4096:
        return (False, "")
    if not verb.strip() or not _is_safe_ascii(verb, 32):
        return (False, "")
    clean_arg = arg.strip()
    if clean_arg and not _is_safe_ascii(clean_arg, 48):
        return (False, "")
    v = verb.strip().lower()
    if v not in VALID_VERBS:
        return (False, "")
    if v == "setformation":
        m = next((f for f in VALID_FORMATIONS if f.lower() == clean_arg.lower()), None)
        return (m is not None, m or "")
    if v == "setsyncpattern":
        m = next((s for s in VALID_SYNCS if s.lower() == clean_arg.lower()), None)
        return (m is not None, m or "")
    if v in ("play", "start", "nexttrack", "next") and clean_arg:
        valid_idx = clean_arg.isdigit() and 0 <= int(clean_arg) < 3
        valid_id = clean_arg.lower() in {"crystal_idol_opener", "cozy_pop_groove", "mellow_moonlight_sway"}
        return (valid_idx or valid_id, clean_arg if (valid_idx or valid_id) else "")
    return (len(clean_arg) <= 32, clean_arg)


def test_c3_golden_vectors_math_and_invariants() -> None:
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["featureId"] == "C3"
    inv = data["invariants"]
    assert inv["maxDmxRateHz"] == 10
    assert inv["minDmxIntervalSec"] == 0.10
    assert inv["maxRemoteCommandJsonBytes"] == 4096
    assert inv["maxRemoteCommandsPerSecond"] == 5
    assert inv["minPairwiseSeparationMeters"] == 0.78
    assert inv["mainSetlistCount"] == 3
    assert data["setlistTrackIds"] == ["idol_crystal_groove", "dance_cozy_pop_groove", "dance_mellow_sway"]

    for case in data["vramDancerCapCases"]:
        got = _resolve_cap(case["vramProfile"], case["longevityTier"])
        assert got == case["expectedMaxDancers"], f"VRAM cap mismatch: {case}"

    for case in data["formationClampCases"]:
        form, cnt = _clamp_formation(case["requestedFormation"], case["requestedCount"], case["maxDancers"])
        assert form == case["expectedFormation"], f"Formation clamp mismatch: {case}"
        assert cnt == case["expectedCount"], f"Squad count clamp mismatch: {case}"

    for case in data["dmxRateLimitCases"]:
        last_s = case["lastSentSec"]
        now_s = case["nowSec"]
        allowed = True if last_s < 0 else (now_s - last_s) >= (0.10 - 1e-6)
        assert allowed == case["expectedAllowed"], f"DMX rate-limit mismatch: {case}"

    for case in data["dmxGlobalGuardCases"]:
        allow = bool(case["canWriteGlobals"] and not case["baselineLocked"] and not case["extOverride"])
        assert allow == case["expectedAllowGlobalWrite"], f"DMX global guard mismatch: {case}"

    for case in data["dmxFrameParityCases"]:
        sr, sg, sb, bk = ENCORE_SPOT if case["isEncore"] else SETLIST_SPOTS[case["setlistIndex"]]
        allow = bool(case["canWriteGlobals"] and not case["baselineLocked"] and not case["extOverride"])
        bf = _f32(max(0.0, case["beatFloat"]))
        bp = _f32(_clamp(case["beatPulse01"], 0.0, 1.0))
        hp = _f32(_clamp(case["hypeBoost01"], 0.0, 1.0))
        bi = int(math.floor(bf))
        downbeat4 = (bi % 4 == 0) and (_f32(bf - bi) < 0.25)
        bass_drop = (downbeat4 and bp >= 0.65) or (hp >= 0.55)
        energy = _f32(_clamp(0.45 + 0.40 * bp + 0.25 * hp + (0.12 if case["isEncore"] else 0.0), 0.0, 1.0))
        r = _f32(_clamp(sr * (0.72 + 0.28 * energy) + (0.12 if bass_drop else 0.0), 0.0, 1.0))
        g = _f32(_clamp(sg * (0.72 + 0.28 * energy) + (0.08 if case["isEncore"] else 0.0), 0.0, 1.0))
        b = _f32(_clamp(sb * (0.72 + 0.28 * energy) + (0.10 if bass_drop else 0.0), 0.0, 1.0))
        assert allow == case["expectedAllowGlobalWrite"]
        assert bass_drop == case["expectedIsBassDrop"]
        assert int(_clamp(math.floor(_f32(r * 255.0) + 0.5), 0, 255)) == case["expectedRed255"]
        assert int(_clamp(math.floor(_f32(g * 255.0) + 0.5), 0, 255)) == case["expectedGreen255"]
        assert int(_clamp(math.floor(_f32(b * 255.0) + 0.5), 0, 255)) == case["expectedBlue255"]
        koff = int(math.floor(_f32((energy - 0.5) * 600.0 + (200.0 if case["isEncore"] else 0.0)) + 0.5))
        assert int(_clamp(bk + koff, 2200, 5000)) == case["expectedKelvin"]
        bri = _f32(_clamp(0.32 + 0.52 * energy + (0.16 if bass_drop else 0.0), 0.15, 1.0))
        assert abs(bri - case["expectedBrightness01"]) < 1e-3
        rim = _f32(_clamp(0.12 + 0.18 * energy + (0.05 if bass_drop else 0.0), 0.0, 0.35)) if allow else 0.0
        assert abs(rim - case["expectedRimPulseBoost01"]) < 1e-3

    for case in data["remoteCommandCases"]:
        ok, norm_arg = _validate_remote(case["verb"], case["arg"], case["bytes"])
        assert ok == case["expectedValid"], f"Remote command mismatch: {case}"
        if ok:
            assert norm_arg == case["expectedArg"]


def test_c3_shared_cs_and_desktop_security_contracts() -> None:
    cs = CS_CONTRACTS.read_text(encoding="utf-8")
    for symbol in (
        "enum LiveConcertPhase",
        "enum ConcertRemoteCommandVerb",
        "class LiveConcertCatalog",
        "struct LiveConcertDmxFrame",
        "class ConcertRemoteAckSnapshot",
        "class LiveConcertSolver",
        "ResolveMaxDancersForVramProfile",
        "ClampFormationAndSquadCount",
        "ComputeBeatDmxFrame",
        "TryValidateRemoteCommand",
        "idol_crystal_groove",
        "dance_cozy_pop_groove",
        "dance_mellow_sway",
    ):
        assert symbol in cs, f"LiveConcertContracts.cs missing symbol: {symbol}"

    gd = CS_GROUP_DIR.read_text(encoding="utf-8")
    assert "UpdateLiveFormationAndSync" in gd
    assert "GroupFormationLibrary.SolveFormation" in gd
    assert "SetGroupSoloistTarget" in gd

    hearth = CS_HEARTH.read_text(encoding="utf-8")
    assert "TrySendConcertDmxPulse" in hearth
    assert "redirectLimit = 0" in hearth

    lan_cs = CS_LAN_PROTO.read_text(encoding="utf-8")
    assert "WireKindConcertRemoteCmdReq" in lan_cs
    assert "WireKindConcertRemoteCmdRes" in lan_cs
    assert "MaxConcertRemoteJsonBytes" in lan_cs

    lan_sync = CS_LAN_SYNC.read_text(encoding="utf-8")
    assert "MaxConcertRemoteJsonBytes * 2" in lan_sync or "8192" in lan_sync


def test_c3_android_kotlin_parity_and_wire_names() -> None:
    assert KT_CONTRACTS.exists(), "Missing Android LiveConcertContracts.kt"
    kt = KT_CONTRACTS.read_text(encoding="utf-8")
    for symbol in (
        "enum class LiveConcertPhase",
        "enum class ConcertRemoteCommandVerb",
        "object LiveConcertCatalog",
        "data class LiveConcertDmxFrame",
        "data class ConcertRemoteAckSnapshot",
        "object LiveConcertSolver",
        "resolveMaxDancersForVramProfile",
        "clampFormationAndSquadCount",
        "computeBeatDmxFrame",
        "tryValidateRemoteCommand",
        "idol_crystal_groove",
        "dance_cozy_pop_groove",
        "dance_mellow_sway",
    ):
        assert symbol in kt, f"LiveConcertContracts.kt missing parity symbol: {symbol}"

    lan_kt = KT_LAN_PROTO.read_text(encoding="utf-8")
    assert 'KIND_CONCERT_REMOTE_REQ = "CONCERT_REMOTE_CMD_REQ"' in lan_kt
    assert 'KIND_CONCERT_REMOTE_RES = "CONCERT_REMOTE_CMD_RES"' in lan_kt
    assert "MAX_CONCERT_REMOTE_JSON_BYTES = 4 * 1024" in lan_kt
