"""Unit & headless Blender 5.3 integration tests for tools/mocap/fbx_to_vrma.py."""

from __future__ import annotations

import json
import os
import shutil
import struct
import subprocess
import sys
from pathlib import Path

import pytest


REPO_ROOT = Path(__file__).resolve().parents[2]
TOOLS_MOCAP = REPO_ROOT / "tools" / "mocap"
if str(TOOLS_MOCAP) not in sys.path:
    sys.path.insert(0, str(TOOLS_MOCAP))

import fbx_to_vrma as f2v  # noqa: E402


EXPECTED_52_MIYUKI_BONES = {
    "J_Bip_C_Hips", "J_Bip_C_Spine", "J_Bip_C_Chest", "J_Bip_C_UpperChest",
    "J_Bip_C_Neck", "J_Bip_C_Head",
    "J_Bip_L_Shoulder", "J_Bip_L_UpperArm", "J_Bip_L_LowerArm", "J_Bip_L_Hand",
    "J_Bip_R_Shoulder", "J_Bip_R_UpperArm", "J_Bip_R_LowerArm", "J_Bip_R_Hand",
    "J_Bip_L_UpperLeg", "J_Bip_L_LowerLeg", "J_Bip_L_Foot", "J_Bip_L_ToeBase",
    "J_Bip_R_UpperLeg", "J_Bip_R_LowerLeg", "J_Bip_R_Foot", "J_Bip_R_ToeBase",
    "J_Bip_L_Thumb1", "J_Bip_L_Thumb2", "J_Bip_L_Thumb3",
    "J_Bip_L_Index1", "J_Bip_L_Index2", "J_Bip_L_Index3",
    "J_Bip_L_Middle1", "J_Bip_L_Middle2", "J_Bip_L_Middle3",
    "J_Bip_L_Ring1", "J_Bip_L_Ring2", "J_Bip_L_Ring3",
    "J_Bip_L_Little1", "J_Bip_L_Little2", "J_Bip_L_Little3",
    "J_Bip_R_Thumb1", "J_Bip_R_Thumb2", "J_Bip_R_Thumb3",
    "J_Bip_R_Index1", "J_Bip_R_Index2", "J_Bip_R_Index3",
    "J_Bip_R_Middle1", "J_Bip_R_Middle2", "J_Bip_R_Middle3",
    "J_Bip_R_Ring1", "J_Bip_R_Ring2", "J_Bip_R_Ring3",
    "J_Bip_R_Little1", "J_Bip_R_Little2", "J_Bip_R_Little3",
}


def _find_blender_exe() -> Path | None:
    candidates = [
        os.environ.get("JP_BLENDER_EXE", ""),
        r"C:\Program Files\Blender Foundation\Blender 5.3\blender.exe",
        r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe",
    ]
    for cand in candidates:
        if cand and Path(cand).is_file():
            return Path(cand)
    which_blender = shutil.which("blender")
    return Path(which_blender) if which_blender else None


def _inspect_vrma_glb(vrma_path: Path) -> dict:
    raw = vrma_path.read_bytes()
    magic, version, _ = struct.unpack_from("<III", raw, 0)
    assert magic == 0x46546C67
    assert version == 2
    json_len, json_type = struct.unpack_from("<II", raw, 12)
    assert json_type == 0x4E4F534A
    gltf = json.loads(raw[20 : 20 + json_len].decode("utf-8").rstrip("\x00 "))
    ext = gltf["extensions"]["VRMC_vrm_animation"]
    anims = gltf.get("animations", [])
    channels = anims[0].get("channels", []) if anims else []
    samplers = anims[0].get("samplers", []) if anims else []
    accessors = gltf.get("accessors", [])
    max_time = 0.0
    for smp in samplers:
        inp = smp.get("input")
        if isinstance(inp, int) and 0 <= inp < len(accessors):
            mx = accessors[inp].get("max")
            if isinstance(mx, list) and mx:
                max_time = max(max_time, float(mx[0]))
    return {
        "spec_version": ext.get("specVersion"),
        "human_bones_count": len(ext.get("humanoid", {}).get("humanBones", {})),
        "animation_channels": len(channels),
        "duration_seconds": max_time,
    }


def test_mixamo_52_bone_map_complete():
    assert len(f2v.MIXAMO_TO_MIYUKI_BONE_MAP) == 52
    assert set(f2v.MIXAMO_TO_MIYUKI_BONE_MAP.values()) == EXPECTED_52_MIYUKI_BONES


@pytest.mark.parametrize(
    "raw,expected_norm,expected_miyuki",
    [
        ("mixamorig:Hips", "hips", "J_Bip_C_Hips"),
        ("mixamorig1:LeftHandIndex1", "lefthandindex1", "J_Bip_L_Index1"),
        ("Armature|mixamorig_RightFoot", "rightfoot", "J_Bip_R_Foot"),
        ("mixamorig.Spine2", "spine2", "J_Bip_C_UpperChest"),
        ("Left_Toe_Base", "lefttoebase", "J_Bip_L_ToeBase"),
        ("RightFootToeBase", "righttoebase", "J_Bip_R_ToeBase"),
    ],
)
def test_normalize_mixamo_bone_name_and_resolve(raw, expected_norm, expected_miyuki):
    assert f2v.normalize_mixamo_bone_name(raw) == expected_norm
    resolved = f2v.resolve_bone_mapping([raw])
    assert resolved == {raw: expected_miyuki}


def test_validate_fbx_file_cases(tmp_path: Path):
    bin_fbx = tmp_path / "binary_dance.fbx"
    bin_fbx.write_bytes(b"Kaydara FBX Binary  \x00\x1a\x00" + b"\x00" * 64)
    ok, fmt = f2v.validate_fbx_file(bin_fbx)
    assert ok and fmt == "binary"

    ascii_fbx = tmp_path / "ascii_dance.fbx"
    ascii_fbx.write_text("; FBX 7.4.0 project file\nFBXHeaderExtension:  {\n}\n", encoding="utf-8")
    ok, fmt = f2v.validate_fbx_file(ascii_fbx)
    assert ok and fmt == "ascii"

    bad_header = tmp_path / "corrupt.fbx"
    bad_header.write_bytes(b"NOT_AN_FBX_FILE_" + b"\x00" * 64)
    ok, err = f2v.validate_fbx_file(bad_header)
    assert not ok and "header" in err.lower()

    wrong_ext = tmp_path / "dance.obj"
    wrong_ext.write_bytes(b"Kaydara FBX Binary  \x00" + b"\x00" * 64)
    ok, err = f2v.validate_fbx_file(wrong_ext)
    assert not ok and ".fbx" in err.lower()

    ok, err = f2v.validate_fbx_file(tmp_path / "missing.fbx")
    assert not ok

    too_big = tmp_path / "huge.fbx"
    too_big.write_bytes(b"Kaydara FBX Binary  \x00" + b"\x00" * 64)
    ok, err = f2v.validate_fbx_file(too_big, max_bytes=40)
    assert not ok and "exceeds" in err.lower()


def test_headless_blender_mixamo_fbx_to_vrma_roundtrip(tmp_path: Path):
    blender_exe = _find_blender_exe()
    if blender_exe is None:
        pytest.skip("Blender 5.3 executable not found")

    vrm_path = REPO_ROOT / "unity-miyuki-desktop" / "Assets" / "Models" / "shiba_miyuki.vrm"
    if not vrm_path.is_file():
        vrm_path = REPO_ROOT / "shiba_miyuki.vrm"
    assert vrm_path.is_file(), f"Missing base VRM at {vrm_path}"

    sample_fbx = tmp_path / "mixamo_sample.fbx"
    out_vrma = tmp_path / "mixamo_sample.vrma"
    gen_script = tmp_path / "make_mixamo_fbx.py"

    gen_script.write_text(
        """
import math
import sys
import bpy
from mathutils import Euler, Vector

out_fbx = sys.argv[sys.argv.index("--") + 1]

for obj in list(bpy.data.objects):
    bpy.data.objects.remove(obj, do_unlink=True)

arm_data = bpy.data.armatures.new("MixamoRig")
arm_obj = bpy.data.objects.new("MixamoRig", arm_data)
bpy.context.scene.collection.objects.link(arm_obj)
bpy.context.view_layer.objects.active = arm_obj
bpy.ops.object.mode_set(mode="EDIT")

bones_spec = [
    ("mixamorig:Hips", None, (0.0, 0.0, 0.90), (0.0, 0.0, 1.02)),
    ("mixamorig:Spine", "mixamorig:Hips", (0.0, 0.0, 1.02), (0.0, 0.0, 1.15)),
    ("mixamorig:Spine1", "mixamorig:Spine", (0.0, 0.0, 1.15), (0.0, 0.0, 1.28)),
    ("mixamorig:Spine2", "mixamorig:Spine1", (0.0, 0.0, 1.28), (0.0, 0.0, 1.42)),
    ("mixamorig:Neck", "mixamorig:Spine2", (0.0, 0.0, 1.42), (0.0, 0.0, 1.50)),
    ("mixamorig:Head", "mixamorig:Neck", (0.0, 0.0, 1.50), (0.0, 0.0, 1.66)),
    ("mixamorig:LeftShoulder", "mixamorig:Spine2", (0.06, 0.0, 1.38), (0.16, 0.0, 1.38)),
    ("mixamorig:LeftArm", "mixamorig:LeftShoulder", (0.16, 0.0, 1.38), (0.38, 0.0, 1.38)),
    ("mixamorig:LeftForeArm", "mixamorig:LeftArm", (0.38, 0.0, 1.38), (0.58, 0.0, 1.38)),
    ("mixamorig:LeftHand", "mixamorig:LeftForeArm", (0.58, 0.0, 1.38), (0.68, 0.0, 1.38)),
    ("mixamorig:RightShoulder", "mixamorig:Spine2", (-0.06, 0.0, 1.38), (-0.16, 0.0, 1.38)),
    ("mixamorig:RightArm", "mixamorig:RightShoulder", (-0.16, 0.0, 1.38), (-0.38, 0.0, 1.38)),
    ("mixamorig:RightForeArm", "mixamorig:RightArm", (-0.38, 0.0, 1.38), (-0.58, 0.0, 1.38)),
    ("mixamorig:RightHand", "mixamorig:RightForeArm", (-0.58, 0.0, 1.38), (-0.68, 0.0, 1.38)),
    ("mixamorig:LeftUpLeg", "mixamorig:Hips", (0.10, 0.0, 0.90), (0.10, 0.0, 0.50)),
    ("mixamorig:LeftLeg", "mixamorig:LeftUpLeg", (0.10, 0.0, 0.50), (0.10, 0.0, 0.12)),
    ("mixamorig:LeftFoot", "mixamorig:LeftLeg", (0.10, 0.0, 0.12), (0.10, -0.10, 0.04)),
    ("mixamorig:LeftToeBase", "mixamorig:LeftFoot", (0.10, -0.10, 0.04), (0.10, -0.18, 0.02)),
    ("mixamorig:RightUpLeg", "mixamorig:Hips", (-0.10, 0.0, 0.90), (-0.10, 0.0, 0.50)),
    ("mixamorig:RightLeg", "mixamorig:RightUpLeg", (-0.10, 0.0, 0.50), (-0.10, 0.0, 0.12)),
    ("mixamorig:RightFoot", "mixamorig:RightLeg", (-0.10, 0.0, 0.12), (-0.10, -0.10, 0.04)),
    ("mixamorig:RightToeBase", "mixamorig:RightFoot", (-0.10, -0.10, 0.04), (-0.10, -0.18, 0.02)),
]
created = {}
for name, parent_name, head, tail in bones_spec:
    eb = arm_data.edit_bones.new(name)
    eb.head = Vector(head)
    eb.tail = Vector(tail)
    if parent_name:
        eb.parent = created[parent_name]
    created[name] = eb

bpy.ops.object.mode_set(mode="POSE")
scene = bpy.context.scene
scene.render.fps = 30
scene.frame_start = 0
scene.frame_end = 24
for f in range(25):
    scene.frame_set(f)
    phase = 2.0 * math.pi * (f / 24.0)
    hips = arm_obj.pose.bones["mixamorig:Hips"]
    hips.rotation_mode = "XYZ"
    hips.location = Vector((0.0, 0.0, 0.03 * math.sin(phase)))
    hips.keyframe_insert(data_path="location", frame=f)

    l_arm = arm_obj.pose.bones["mixamorig:LeftArm"]
    l_arm.rotation_mode = "XYZ"
    l_arm.rotation_euler = Euler((0.0, 0.0, 0.45 * math.sin(phase)), "XYZ")
    l_arm.keyframe_insert(data_path="rotation_euler", frame=f)

    r_arm = arm_obj.pose.bones["mixamorig:RightArm"]
    r_arm.rotation_mode = "XYZ"
    r_arm.rotation_euler = Euler((0.0, 0.0, -0.45 * math.sin(phase)), "XYZ")
    r_arm.keyframe_insert(data_path="rotation_euler", frame=f)

bpy.ops.object.mode_set(mode="OBJECT")
arm_obj.select_set(True)
bpy.ops.export_scene.fbx(filepath=out_fbx, use_selection=True, bake_anim=True)
""",
        encoding="utf-8",
    )

    gen_proc = subprocess.run(
        [
            str(blender_exe),
            "--background",
            "--factory-startup",
            "--python-exit-code",
            "1",
            "--python",
            str(gen_script),
            "--",
            str(sample_fbx),
        ],
        capture_output=True,
        text=True,
        timeout=120,
    )
    assert gen_proc.returncode == 0, f"FBX gen failed:\n{gen_proc.stdout}\n{gen_proc.stderr}"
    assert sample_fbx.is_file()

    conv_proc = subprocess.run(
        [
            str(blender_exe),
            "--background",
            "--python-exit-code",
            "1",
            "--python",
            str(TOOLS_MOCAP / "fbx_to_vrma.py"),
            "--",
            "--input",
            str(sample_fbx),
            "--output",
            str(out_vrma),
            "--vrm",
            str(vrm_path),
            "--fps",
            "30",
        ],
        capture_output=True,
        text=True,
        timeout=180,
    )
    assert conv_proc.returncode == 0, f"fbx_to_vrma failed:\n{conv_proc.stdout}\n{conv_proc.stderr}"
    assert out_vrma.is_file()

    info = _inspect_vrma_glb(out_vrma)
    assert info["spec_version"] == "1.0"
    assert info["human_bones_count"] >= 18
    assert info["animation_channels"] >= 15
    assert info["duration_seconds"] > 0.0
