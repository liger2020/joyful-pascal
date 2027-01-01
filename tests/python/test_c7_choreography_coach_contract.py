import json
import math
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]
GOLDEN_PATH = REPO_ROOT / "tests" / "golden" / "c7_choreography_coach_vectors.json"


def _sanitize_quat(q):
    x, y, z, w = q
    if any(not math.isfinite(v) for v in (x, y, z, w)):
        return (0.0, 0.0, 0.0, 1.0)
    sq = x * x + y * y + z * z + w * w
    if not math.isfinite(sq) or sq < 1e-8:
        return (0.0, 0.0, 0.0, 1.0)
    inv = 1.0 / math.sqrt(sq)
    return (x * inv, y * inv, z * inv, w * inv)


def _angle_cosine(u, r):
    ux, uy, uz, uw = _sanitize_quat(u)
    rx, ry, rz, rw = _sanitize_quat(r)
    dot = min(1.0, abs(ux * rx + uy * ry + uz * rz + uw * rw))
    return max(0.0, min(1.0, 2.0 * dot * dot - 1.0))


def test_c7_golden_vectors_math_and_thresholds():
    data = json.loads(GOLDEN_PATH.read_text(encoding="utf-8"))
    assert data["schemaVersion"] == 1
    weights = data["upperBodyBoneWeights"]
    assert len(weights) == 9
    assert abs(sum(weights.values()) - 1.0) < 1e-6

    for vec in data["angleCosineVectors"]:
        sim = _angle_cosine(vec["userQuat"], vec["refQuat"])
        assert abs(sim - vec["expectedSimilarity"]) < 1e-3, f"Angle cosine mismatch for {vec['id']}: {sim}"

    groups = {
        "LeftUpperArm": "LeftArm", "LeftLowerArm": "LeftArm", "LeftHand": "LeftArm",
        "RightUpperArm": "RightArm", "RightLowerArm": "RightArm", "RightHand": "RightArm",
        "Spine": "Torso", "Chest": "Torso", "Head": "Head",
    }
    thresholds = data["thresholds"]
    for pv in data["poseEvaluationVectors"]:
        total_w = 0.0
        weighted_sum = 0.0
        limb_sums = {"LeftArm": [0.0, 0.0], "RightArm": [0.0, 0.0], "Torso": [0.0, 0.0], "Head": [0.0, 0.0]}
        for bone, w in weights.items():
            s = _angle_cosine(pv["userPose"][bone], pv["refPose"][bone])
            weighted_sum += s * w
            total_w += w
            grp = groups[bone]
            limb_sums[grp][0] += s * w
            limb_sums[grp][1] += w
        overall = weighted_sum / total_w
        assert pv["expectedSimilarityMin"] <= overall <= pv["expectedSimilarityMax"], f"{pv['id']}: {overall}"
        if overall >= thresholds["perfectMinSimilarity"]:
            judge = "Perfect"
        elif overall >= thresholds["greatMinSimilarity"]:
            judge = "Great"
        elif overall >= thresholds["goodMinSimilarity"]:
            judge = "Good"
        else:
            judge = "Miss"
        assert judge == pv["expectedJudgment"], f"{pv['id']}: {judge}"

        weakest = "None"
        weakest_val = 1.0
        for grp in ("LeftArm", "RightArm", "Torso", "Head"):
            s_sum, w_sum = limb_sums[grp]
            avg = s_sum / w_sum
            if avg < thresholds["limbHintThreshold"] and avg + 1e-5 < weakest_val:
                weakest_val = avg
                weakest = grp
        assert weakest == pv["expectedWeakestLimb"], f"{pv['id']}: {weakest}"

    for lv in data["latencyOffsetVectors"]:
        clamped = max(thresholds["minLatencyOffsetMs"], min(thresholds["maxLatencyOffsetMs"], lv["latencyOffsetMs"]))
        eff = max(0.0, lv["beatFloat"] - (clamped / 1000.0) * (lv["bpm"] / 60.0))
        assert abs(eff - lv["expectedEffectiveBeat"]) < 1e-4, f"{lv['id']}: {eff}"

    for bv in data["bondXpVectors"]:
        if bv["totalBeats"] <= 0:
            xp = 0
        else:
            combo_bonus = 16 if bv["maxCombo"] >= 20 else (10 if bv["maxCombo"] >= 10 else (5 if bv["maxCombo"] >= 5 else 0))
            acc_bonus = round(bv["accuracy01"] * 12.0)
            score_bonus = max(0, min(7, bv["totalScore"] // 800))
            xp = max(10, min(45, 10 + combo_bonus + acc_bonus + score_bonus))
        assert xp == bv["expectedXp"], f"{bv['id']}: {xp}"


def test_c7_guardrails_line_caps_privacy_and_zero_dllimport():
    caps = [
        ("unity-miyuki-desktop/Assets/Scripts/UI/DesktopCompanionUi.cs", 650),
        ("unity-miyuki-desktop/Assets/Scripts/UI/Controllers/CreativeStudioController.cs", 650),
        ("unity-miyuki-desktop/Assets/Scripts/UI/Controllers/CreativeChoreographyCoachSection.cs", 650),
        ("unity-miyuki-desktop/Assets/Scripts/UI/Controllers/DanceAndStudioController.cs", 650),
        ("unity-miyuki-desktop/Assets/Scripts/UI/Builders/StudioHudBuilder.cs", 700),
        ("unity-miyuki-desktop/Assets/Scripts/UI/Builders/StudioChoreographyCoachBuilder.cs", 700),
        ("unity-miyuki-desktop/Assets/Scripts/UI/DesktopUiView.cs", 700),
        ("android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt", 1380),
    ]
    for rel, cap in caps:
        text = (REPO_ROOT / rel).read_text(encoding="utf-8")
        lines = len(text.splitlines())
        assert lines < cap, f"{rel} exceeded cap: {lines} >= {cap}"
        if "/UI/" in rel:
            assert "DllImport" not in text, f"Forbidden DllImport in {rel}"

    # Android ChoreographyCoachEngine.kt must remain strictly RAM-only (zero File/disk/network APIs)
    kt_engine = (REPO_ROOT / "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/camera/ChoreographyCoachEngine.kt").read_text(encoding="utf-8")
    for forbidden in ("java.io.File", "FileOutputStream", "openFileOutput", "MediaStore", "HttpURLConnection", "OkHttp"):
        assert forbidden not in kt_engine, f"RAM-only privacy violation in ChoreographyCoachEngine.kt: {forbidden}"

    # Verify IMiyukiReferencePoseSampler parity across shared Core base & Desktop/Studio bridges
    base_bridge = (REPO_ROOT / "packages-shared/com.joyfulpascal.miyuki.core/Runtime/MiyukiUnityBridgeBase.cs").read_text(encoding="utf-8")
    assert "IMiyukiReferencePoseSampler" in base_bridge
    assert "TryCopyReferenceUpperBodyRotations" in base_bridge
    assert "HasActiveFeedback" in base_bridge
    for bridge_rel in (
        "unity-miyuki-desktop/Assets/Scripts/Avatar/MiyukiUnityBridge.cs",
        "unity-miyuki-studio/Assets/Scripts/MiyukiUnityBridge.cs",
    ):
        txt = (REPO_ROOT / bridge_rel).read_text(encoding="utf-8")
        assert "class MiyukiUnityBridge : MiyukiUnityBridgeBase" in txt
