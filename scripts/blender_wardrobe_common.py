"""Shared Blender 5.x VRM wardrobe authoring, MToon1 material, armature binding,
procedural BMesh geometry, and analytical LBS bone-weight utilities.

Shared by `scripts/blender_wardrobe_3_0.py`, `scripts/blender_character_2_0.py`,
and `tools/comfy3d/blender_integrate_aaa_assets.py`.
"""

from __future__ import annotations

import math
import os
import sys

try:
    import bmesh
    import bpy
    from mathutils import Matrix, Vector
except ImportError:
    bmesh = None  # type: ignore[assignment]
    bpy = None  # type: ignore[assignment]
    Matrix = None  # type: ignore[assignment]
    Vector = None  # type: ignore[assignment]

_SCRIPTS_DIR = os.path.dirname(os.path.abspath(__file__))
if _SCRIPTS_DIR not in sys.path:
    sys.path.insert(0, _SCRIPTS_DIR)

from io_utils import clear_scene_keep_addons  # noqa: E402, F401


def make_mtoon_mat(
    name: str,
    base_rgba=(1.0, 1.0, 1.0, 1.0),
    shade_rgb=(0.74, 0.80, 0.88),
    alpha_mode: str = "OPAQUE",
    double_sided: bool = True,
    emissive_rgb=(0.0, 0.0, 0.0),
    *,
    outline_width_factor: float = 0.00085,
    reuse_existing: bool = False,
):
    """Creates (or optionally reuses) a VRM 1.0 MToon material with Miyuki cel defaults."""
    mat = (bpy.data.materials.get(name) or bpy.data.materials.new(name=name)) if reuse_existing else bpy.data.materials.new(name=name)
    mat.use_nodes = True
    ext = getattr(mat, "vrm_addon_extension", None)
    if ext is not None and hasattr(ext, "mtoon1"):
        m1 = ext.mtoon1
        m1.enabled = True
        m1.alpha_mode = alpha_mode
        m1.double_sided = double_sided
        m1.pbr_metallic_roughness.base_color_factor = base_rgba
        m1.emissive_factor = emissive_rgb
        mtoon = m1.extensions.vrmc_materials_mtoon
        mtoon.shade_color_factor = shade_rgb
        mtoon.shading_toony_factor = 0.88
        mtoon.shading_shift_factor = -0.05
        mtoon.gi_equalization_factor = 0.40
        mtoon.outline_width_mode = "none" if alpha_mode == "BLEND" else "worldCoordinates"
        mtoon.outline_width_factor = 0.0 if alpha_mode == "BLEND" else outline_width_factor
    return mat


def clone_mtoon_mat(
    src_mat,
    new_name: str,
    alpha_mode: str | None = None,
    double_sided: bool | None = None,
):
    """Duplicates an existing MToon1 material and optionally overrides alpha/double-sided flags."""
    mat = src_mat.copy()
    mat.name = new_name
    ext = getattr(mat, "vrm_addon_extension", None)
    if ext is not None and getattr(ext, "mtoon1", None) is not None:
        if alpha_mode is not None:
            ext.mtoon1.alpha_mode = alpha_mode
        if double_sided is not None:
            ext.mtoon1.double_sided = double_sided
    return mat


def bind_to_armature(obj, arm_obj) -> None:
    """Parents a mesh object to `arm_obj` with a single clean Armature modifier."""
    obj.parent = arm_obj
    for mod in list(obj.modifiers):
        if mod.type == "ARMATURE":
            obj.modifiers.remove(mod)
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = arm_obj


def _ellipse_ring(center: Vector, rx: float, ry: float, n_seg: int = 20, axis: str = "Z") -> list[Vector]:
    """Generates a closed ring of `n_seg` points around an ellipse in the XY (`axis='Z'`) or YZ (`axis='X'`) plane."""
    pts = []
    for s in range(n_seg):
        ang = 2.0 * math.pi * s / n_seg
        ca, sa = math.cos(ang), math.sin(ang)
        if axis == "Z":
            pts.append(center + Vector((ca * rx, sa * ry, 0.0)))
        else:  # X axis (along arms)
            pts.append(center + Vector((0.0, ca * ry, sa * rx)))
    return pts


ellipse_ring = _ellipse_ring


def build_lofted_tube_bm(
    bm,
    uv_layer,
    mat_idx: int,
    rings_pts: list[list[Vector]],
    u_range=(0.05, 0.95),
    v_range=(0.05, 0.95),
    closed_loop: bool = True,
    cap_start: bool = False,
    cap_end: bool = False,
):
    """Builds a smooth lofted quad tube from ordered vertex rings and assigns clean grid UVs."""
    n_rings = len(rings_pts)
    n_seg = len(rings_pts[0])
    ring_verts = [[bm.verts.new(p) for p in r] for r in rings_pts]

    created_faces = []
    cap_verts = []
    seg_count = n_seg if closed_loop else (n_seg - 1)
    for r in range(n_rings - 1):
        v0 = v_range[0] + (v_range[1] - v_range[0]) * (r / max(1, n_rings - 1))
        v1 = v_range[0] + (v_range[1] - v_range[0]) * ((r + 1) / max(1, n_rings - 1))
        for s in range(seg_count):
            sn = (s + 1) % n_seg
            u0 = u_range[0] + (u_range[1] - u_range[0]) * (s / max(1, seg_count))
            u1 = u_range[0] + (u_range[1] - u_range[0]) * ((s + 1) / max(1, seg_count))
            try:
                f = bm.faces.new((ring_verts[r][s], ring_verts[r][sn], ring_verts[r + 1][sn], ring_verts[r + 1][s]))
                f.material_index = mat_idx
                f.smooth = True
                for lp, uv_pt in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                    lp[uv_layer].uv = uv_pt
                created_faces.append(f)
            except ValueError:
                pass

    if cap_start and n_seg >= 3:
        cv = bm.verts.new(sum(rings_pts[0], Vector((0, 0, 0))) / n_seg)
        cap_verts.append(cv)
        for s in range(n_seg):
            sn = (s + 1) % n_seg
            try:
                f = bm.faces.new((ring_verts[0][sn], ring_verts[0][s], cv))
                f.material_index = mat_idx
                f.smooth = True
                for lp in f.loops:
                    lp[uv_layer].uv = (0.5 * (u_range[0] + u_range[1]), v_range[0])
                created_faces.append(f)
            except ValueError:
                pass

    if cap_end and n_seg >= 3:
        cv = bm.verts.new(sum(rings_pts[-1], Vector((0, 0, 0))) / n_seg)
        cap_verts.append(cv)
        for s in range(n_seg):
            sn = (s + 1) % n_seg
            try:
                f = bm.faces.new((ring_verts[-1][s], ring_verts[-1][sn], cv))
                f.material_index = mat_idx
                f.smooth = True
                for lp in f.loops:
                    lp[uv_layer].uv = (0.5 * (u_range[0] + u_range[1]), v_range[1])
                created_faces.append(f)
            except ValueError:
                pass

    if created_faces:
        bmesh.ops.recalc_face_normals(bm, faces=created_faces)
    return [v for rv in ring_verts for v in rv] + cap_verts


def build_box_plate(
    bm,
    uv_layer,
    mat_idx: int,
    center: Vector,
    size: Vector,
    u_range=(0.1, 0.9),
    v_range=(0.1, 0.9),
    rot_euler=None,
):
    """Builds a smooth small detail box (buckle, button, strap, brooch, gem)."""
    hx, hy, hz = size.x * 0.5, size.y * 0.5, size.z * 0.5
    local_corners = [
        Vector((-hx, -hy, -hz)), Vector((hx, -hy, -hz)), Vector((hx, hy, -hz)), Vector((-hx, hy, -hz)),
        Vector((-hx, -hy,  hz)), Vector((hx, -hy,  hz)), Vector((hx, hy,  hz)), Vector((-hx, hy,  hz)),
    ]
    rot_m = Matrix.Identity(4) if rot_euler is None else rot_euler.to_matrix().to_4x4()
    vs = [bm.verts.new(center + (rot_m @ c)) for c in local_corners]
    quads = (
        (0, 3, 2, 1), (4, 5, 6, 7),
        (0, 1, 5, 4), (1, 2, 6, 5),
        (2, 3, 7, 6), (3, 0, 4, 7),
    )
    uvs = (
        (u_range[0], v_range[0]),
        (u_range[1], v_range[0]),
        (u_range[1], v_range[1]),
        (u_range[0], v_range[1]),
    )
    faces = []
    for q in quads:
        try:
            f = bm.faces.new([vs[i] for i in q])
            f.material_index = mat_idx
            f.smooth = True
            for lp, uv_pt in zip(f.loops, uvs):
                lp[uv_layer].uv = uv_pt
            faces.append(f)
        except ValueError:
            pass
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    return vs


def arm_bone_weights(
    wco: Vector,
    side_sgn: float,
    *,
    wrist_x: float = 0.500,
    wrist_span: float = 0.032,
) -> dict[str, float]:
    """Smooth LBS weights along J_Bip_C_UpperChest -> Shoulder -> UpperArm -> LowerArm -> Hand."""
    px = "L" if side_sgn > 0 else "R"
    ax = wco.x * side_sgn
    if ax < 0.085:
        t = max(0.0, min(1.0, (ax - 0.055) / 0.030))
        return {"J_Bip_C_UpperChest": 1.0 - t * 0.65, f"J_Bip_{px}_Shoulder": t * 0.65}
    if ax < 0.140:
        t = (ax - 0.085) / 0.055
        return {f"J_Bip_{px}_Shoulder": 1.0 - t, f"J_Bip_{px}_UpperArm": t}
    if ax < 0.295:
        return {f"J_Bip_{px}_UpperArm": 1.0}
    if ax < 0.360:
        t = (ax - 0.295) / 0.065
        return {f"J_Bip_{px}_UpperArm": 1.0 - t, f"J_Bip_{px}_LowerArm": t}
    if ax < wrist_x:
        return {f"J_Bip_{px}_LowerArm": 1.0}
    t = max(0.0, min(1.0, (ax - wrist_x) / wrist_span))
    return {f"J_Bip_{px}_LowerArm": 1.0 - t * 0.85, f"J_Bip_{px}_Hand": t * 0.85}


def leg_bone_weights(wco: Vector) -> dict[str, float]:
    """Smooth LBS weights along Hips -> UpperLeg -> LowerLeg -> Foot -> ToeBase."""
    px = "L" if wco.x >= 0.0 else "R"
    z = wco.z
    if z > 0.88:
        t = max(0.0, min(1.0, (z - 0.88) / 0.07))
        return {"J_Bip_C_Hips": t * 0.85 + 0.15, f"J_Bip_{px}_UpperLeg": (1.0 - t) * 0.85}
    if z > 0.59:
        return {f"J_Bip_{px}_UpperLeg": 1.0}
    if z > 0.51:
        t = (0.59 - z) / 0.08
        return {f"J_Bip_{px}_UpperLeg": 1.0 - t, f"J_Bip_{px}_LowerLeg": t}
    if z > 0.155:
        return {f"J_Bip_{px}_LowerLeg": 1.0}
    if z > 0.115:
        t = (0.155 - z) / 0.04
        return {f"J_Bip_{px}_LowerLeg": 1.0 - t, f"J_Bip_{px}_Foot": t}
    if wco.y < -0.095:
        return {f"J_Bip_{px}_ToeBase": 0.75, f"J_Bip_{px}_Foot": 0.25}
    return {f"J_Bip_{px}_Foot": 1.0}


def torso_bone_weights(
    wco: Vector,
    *,
    arm_x_thresh: float = 0.112,
    arm_z_thresh: float = 1.21,
    wrist_x: float = 0.500,
    wrist_span: float = 0.032,
) -> dict[str, float]:
    """Smooth LBS weights along Hips -> Spine -> Chest -> UpperChest -> Neck (+ arm branch)."""
    z = wco.z
    ax = abs(wco.x)
    if ax > arm_x_thresh and z > arm_z_thresh:
        return arm_bone_weights(
            wco,
            1.0 if wco.x >= 0.0 else -1.0,
            wrist_x=wrist_x,
            wrist_span=wrist_span,
        )
    if z < 0.96:
        return {"J_Bip_C_Hips": 1.0}
    if z < 1.05:
        t = (z - 0.96) / 0.09
        return {"J_Bip_C_Hips": 1.0 - t, "J_Bip_C_Spine": t}
    if z < 1.17:
        t = (z - 1.05) / 0.12
        return {"J_Bip_C_Spine": 1.0 - t, "J_Bip_C_Chest": t}
    if z < 1.29:
        t = (z - 1.17) / 0.12
        return {"J_Bip_C_Chest": 1.0 - t, "J_Bip_C_UpperChest": t}
    if z < 1.37:
        t = (z - 1.29) / 0.08
        return {"J_Bip_C_UpperChest": 1.0 - t * 0.45, "J_Bip_C_Neck": t * 0.45}
    return {"J_Bip_C_Neck": 0.85, "J_Bip_C_UpperChest": 0.15}


def offshoulder_knit_weights(wco: Vector, *, profile: str = "wardrobe") -> dict[str, float]:
    """Continuous UpperChest -> Shoulder -> UpperArm blend for soft draped off-shoulder knitwear."""
    z = wco.z
    ax = abs(wco.x)
    if profile == "aaa":
        if z > 1.195 and ax > 0.080:
            px = "L" if wco.x >= 0.0 else "R"
            if ax < 0.112:
                t = (ax - 0.080) / 0.032
                return {
                    "J_Bip_C_UpperChest": 1.0 - t * 0.65,
                    f"J_Bip_{px}_Shoulder": t * 0.50,
                    f"J_Bip_{px}_UpperArm": t * 0.15,
                }
            if ax < 0.168:
                t = (ax - 0.112) / 0.056
                return {
                    "J_Bip_C_UpperChest": 0.35 * (1.0 - t),
                    f"J_Bip_{px}_Shoulder": 0.50 * (1.0 - t),
                    f"J_Bip_{px}_UpperArm": 0.15 + 0.85 * t,
                }
            return arm_bone_weights(wco, 1.0 if wco.x >= 0.0 else -1.0, wrist_x=0.524, wrist_span=0.028)
        return torso_bone_weights(wco, arm_x_thresh=0.118, arm_z_thresh=1.22, wrist_x=0.524, wrist_span=0.028)

    if z > 1.215 and ax > 0.095:
        px = "L" if wco.x >= 0.0 else "R"
        if ax < 0.165:
            t = (ax - 0.095) / 0.070
            return {"J_Bip_C_UpperChest": 1.0 - t * 0.72, f"J_Bip_{px}_Shoulder": t * 0.72}
        if ax < 0.220:
            t = (ax - 0.165) / 0.055
            return {
                "J_Bip_C_UpperChest": 0.28 * (1.0 - t),
                f"J_Bip_{px}_Shoulder": 0.72 * (1.0 - t) + 0.35 * t,
                f"J_Bip_{px}_UpperArm": 0.65 * t,
            }
        return arm_bone_weights(wco, 1.0 if wco.x >= 0.0 else -1.0)
    return torso_bone_weights(wco)


def skirt_bone_weights(wco: Vector, *, hip_z: float = 0.885) -> dict[str, float]:
    """Smooth hips/upper-leg blend so pleated skirts follow seated & dance leg swings naturally."""
    z = wco.z
    if z >= hip_z:
        return {"J_Bip_C_Hips": 1.0}
    leg_influence = max(0.0, min(0.72, (hip_z - z) / 0.34 * 0.72))
    if abs(wco.x) < 0.045:
        side_t = abs(wco.x) / 0.045
        hl = 0.5 * (1.0 - side_t) + side_t * (1.0 if wco.x >= 0 else 0.0)
        hr = 1.0 - hl
        return {
            "J_Bip_C_Hips": 1.0 - leg_influence,
            "J_Bip_L_UpperLeg": leg_influence * hl,
            "J_Bip_R_UpperLeg": leg_influence * hr,
        }
    px = "L" if wco.x >= 0.0 else "R"
    return {"J_Bip_C_Hips": 1.0 - leg_influence, f"J_Bip_{px}_UpperLeg": leg_influence}
