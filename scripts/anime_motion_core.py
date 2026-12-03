"""
Shared Anime Motion 2.0 Core Library (scripts/anime_motion_core.py).

Provides reusable Hermite/keyframe spline evaluators, Graceful HSR/ZZZ Hybrid
easing curves, velocity-driven wrist drag & follow-through, dynamic elbow pole
trajectories, world-space stance-foot locking, cascading 30-finger ripple poses,
and Blender VRM humanoid IK/rig helpers shared across:
    - scripts/author_mellow_animations.py
    - scripts/author_dance_animations.py
"""

from __future__ import annotations

import hashlib
import json
import math
import random
import shutil
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Callable, Dict, Iterable, List, Optional, Sequence, Tuple

_CORE_DIR = Path(__file__).resolve().parent
if str(_CORE_DIR) not in sys.path:
    sys.path.insert(0, str(_CORE_DIR))
import desk_constants as dc  # noqa: E402

try:
    import addon_utils
    import bpy
    from mathutils import Euler, Matrix, Quaternion, Vector

    HAS_BLENDER = True
except ImportError:  # Allow standalone Python unit tests outside Blender
    HAS_BLENDER = False
    addon_utils = None
    bpy = None

    class Vector:  # Minimal 3D vector fallback for standalone math unit tests
        __slots__ = ("x", "y", "z")

        def __init__(self, seq=(0.0, 0.0, 0.0)):
            if isinstance(seq, Vector):
                self.x, self.y, self.z = seq.x, seq.y, seq.z
            else:
                self.x, self.y, self.z = float(seq[0]), float(seq[1]), float(seq[2])

        def copy(self) -> "Vector":
            return Vector((self.x, self.y, self.z))

        def __iter__(self):
            yield self.x
            yield self.y
            yield self.z

        def __getitem__(self, idx: int) -> float:
            return (self.x, self.y, self.z)[idx]

        @property
        def length(self) -> float:
            return math.sqrt(self.x * self.x + self.y * self.y + self.z * self.z)

        def normalized(self) -> "Vector":
            n = self.length
            if n < 1e-9:
                return Vector((0.0, 0.0, 0.0))
            return Vector((self.x / n, self.y / n, self.z / n))

        def normalize(self) -> None:
            n = self.length
            if n >= 1e-9:
                self.x /= n
                self.y /= n
                self.z /= n

        def dot(self, other: "Vector") -> float:
            return self.x * other.x + self.y * other.y + self.z * other.z

        def cross(self, other: "Vector") -> "Vector":
            return Vector((
                self.y * other.z - self.z * other.y,
                self.z * other.x - self.x * other.z,
                self.x * other.y - self.y * other.x,
            ))

        def lerp(self, other: "Vector", t: float) -> "Vector":
            return Vector((
                self.x + (other.x - self.x) * t,
                self.y + (other.y - self.y) * t,
                self.z + (other.z - self.z) * t,
            ))

        def __add__(self, o: "Vector") -> "Vector":
            return Vector((self.x + o.x, self.y + o.y, self.z + o.z))

        def __sub__(self, o: "Vector") -> "Vector":
            return Vector((self.x - o.x, self.y - o.y, self.z - o.z))

        def __neg__(self) -> "Vector":
            return Vector((-self.x, -self.y, -self.z))

        def __mul__(self, s: float) -> "Vector":
            return Vector((self.x * s, self.y * s, self.z * s))

        def __rmul__(self, s: float) -> "Vector":
            return self.__mul__(s)

        def __truediv__(self, s: float) -> "Vector":
            return Vector((self.x / s, self.y / s, self.z / s))

        def __repr__(self) -> str:
            return f"Vector(({self.x:.4f}, {self.y:.4f}, {self.z:.4f}))"

    class Quaternion:  # Blender mathutils-compatible (w, x, y, z) quaternion fallback
        __slots__ = ("w", "x", "y", "z")

        def __init__(self, first=(1.0, 0.0, 0.0, 0.0), angle: Optional[float] = None):
            if angle is not None:
                axis = Vector(first).normalized()
                half = 0.5 * float(angle)
                s = math.sin(half)
                self.w = math.cos(half)
                self.x = axis.x * s
                self.y = axis.y * s
                self.z = axis.z * s
            elif isinstance(first, Quaternion):
                self.w, self.x, self.y, self.z = first.w, first.x, first.y, first.z
            else:
                self.w, self.x, self.y, self.z = (
                    float(first[0]),
                    float(first[1]),
                    float(first[2]),
                    float(first[3]),
                )

        def copy(self) -> "Quaternion":
            return Quaternion((self.w, self.x, self.y, self.z))

        def __iter__(self):
            yield self.w
            yield self.x
            yield self.y
            yield self.z

        def __neg__(self) -> "Quaternion":
            return Quaternion((-self.w, -self.x, -self.y, -self.z))

        def dot(self, other: "Quaternion") -> float:
            return self.w * other.w + self.x * other.x + self.y * other.y + self.z * other.z

        def normalized(self) -> "Quaternion":
            n = math.sqrt(self.w * self.w + self.x * self.x + self.y * self.y + self.z * self.z)
            if n < 1e-12:
                return Quaternion((1.0, 0.0, 0.0, 0.0))
            return Quaternion((self.w / n, self.x / n, self.y / n, self.z / n))

        def inverted(self) -> "Quaternion":
            n2 = self.w * self.w + self.x * self.x + self.y * self.y + self.z * self.z
            if n2 < 1e-12:
                return Quaternion((1.0, 0.0, 0.0, 0.0))
            return Quaternion((self.w / n2, -self.x / n2, -self.y / n2, -self.z / n2))

        @property
        def angle(self) -> float:
            q = self.normalized()
            return 2.0 * math.acos(max(-1.0, min(1.0, abs(q.w))))

        def rotation_difference(self, other: "Quaternion") -> "Quaternion":
            return self.inverted() @ other

        def slerp(self, other: "Quaternion", factor: float) -> "Quaternion":
            t = 0.0 if factor <= 0.0 else (1.0 if factor >= 1.0 else float(factor))
            q0 = self.normalized()
            q1 = other.normalized()
            dot = q0.dot(q1)
            if dot < 0.0:
                q1 = -q1
                dot = -dot
            if dot > 0.9995:
                return Quaternion((
                    q0.w + t * (q1.w - q0.w),
                    q0.x + t * (q1.x - q0.x),
                    q0.y + t * (q1.y - q0.y),
                    q0.z + t * (q1.z - q0.z),
                )).normalized()
            theta0 = math.acos(max(-1.0, min(1.0, dot)))
            sin0 = math.sin(theta0)
            theta = theta0 * t
            sin_t = math.sin(theta)
            s0 = math.cos(theta) - dot * sin_t / sin0
            s1 = sin_t / sin0
            return Quaternion((
                s0 * q0.w + s1 * q1.w,
                s0 * q0.x + s1 * q1.x,
                s0 * q0.y + s1 * q1.y,
                s0 * q0.z + s1 * q1.z,
            )).normalized()

        def __matmul__(self, other):
            if isinstance(other, Quaternion):
                w1, x1, y1, z1 = self.w, self.x, self.y, self.z
                w2, x2, y2, z2 = other.w, other.x, other.y, other.z
                return Quaternion((
                    w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2,
                    w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
                    w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2,
                    w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2,
                ))
            if isinstance(other, Vector):
                q = self.normalized()
                qv = Quaternion((0.0, other.x, other.y, other.z))
                res = q @ qv @ q.inverted()
                return Vector((res.x, res.y, res.z))
            raise TypeError(f"Unsupported @ operand for Quaternion: {type(other)}")

        def to_matrix(self) -> "Matrix":
            q = self.normalized()
            w, x, y, z = q.w, q.x, q.y, q.z
            xx, yy, zz = x * x, y * y, z * z
            xy, xz, yz = x * y, x * z, y * z
            wx, wy, wz = w * x, w * y, w * z
            return Matrix([
                [1.0 - 2.0 * (yy + zz), 2.0 * (xy - wz),       2.0 * (xz + wy)],
                [2.0 * (xy + wz),       1.0 - 2.0 * (xx + zz), 2.0 * (yz - wx)],
                [2.0 * (xz - wy),       2.0 * (yz + wx),       1.0 - 2.0 * (xx + yy)],
            ])

        def __repr__(self) -> str:
            return f"Quaternion(({self.w:.4f}, {self.x:.4f}, {self.y:.4f}, {self.z:.4f}))"

    class _MatrixCols:
        def __init__(self, rows: List[List[float]]):
            self._rows = rows

        def __getitem__(self, c: int) -> Vector:
            return Vector((self._rows[0][c], self._rows[1][c], self._rows[2][c]))

    class Matrix:  # 3x3 matrix fallback
        __slots__ = ("_r",)

        def __init__(self, rows: Sequence[Sequence[float]]):
            self._r = [[float(rows[i][j]) for j in range(3)] for i in range(3)]

        @property
        def col(self) -> _MatrixCols:
            return _MatrixCols(self._r)

        def copy(self) -> "Matrix":
            return Matrix(self._r)

        def to_3x3(self) -> "Matrix":
            return self.copy()

        def transposed(self) -> "Matrix":
            return Matrix([[self._r[j][i] for j in range(3)] for i in range(3)])

        def inverted(self) -> "Matrix":
            a = self._r
            det = (
                a[0][0] * (a[1][1] * a[2][2] - a[1][2] * a[2][1])
                - a[0][1] * (a[1][0] * a[2][2] - a[1][2] * a[2][0])
                + a[0][2] * (a[1][0] * a[2][1] - a[1][1] * a[2][0])
            )
            if abs(det) < 1e-12:
                return Matrix([[1, 0, 0], [0, 1, 0], [0, 0, 1]])
            inv_det = 1.0 / det
            return Matrix([
                [
                    (a[1][1] * a[2][2] - a[1][2] * a[2][1]) * inv_det,
                    (a[0][2] * a[2][1] - a[0][1] * a[2][2]) * inv_det,
                    (a[0][1] * a[1][2] - a[0][2] * a[1][1]) * inv_det,
                ],
                [
                    (a[1][2] * a[2][0] - a[1][0] * a[2][2]) * inv_det,
                    (a[0][0] * a[2][2] - a[0][2] * a[2][0]) * inv_det,
                    (a[0][2] * a[1][0] - a[0][0] * a[1][2]) * inv_det,
                ],
                [
                    (a[1][0] * a[2][1] - a[1][1] * a[2][0]) * inv_det,
                    (a[0][1] * a[2][0] - a[0][0] * a[2][1]) * inv_det,
                    (a[0][0] * a[1][1] - a[0][1] * a[1][0]) * inv_det,
                ],
            ])

        def to_quaternion(self) -> Quaternion:
            m = self._r
            tr = m[0][0] + m[1][1] + m[2][2]
            if tr > 0.0:
                s = math.sqrt(tr + 1.0) * 2.0
                w = 0.25 * s
                x = (m[2][1] - m[1][2]) / s
                y = (m[0][2] - m[2][0]) / s
                z = (m[1][0] - m[0][1]) / s
            elif m[0][0] > m[1][1] and m[0][0] > m[2][2]:
                s = math.sqrt(1.0 + m[0][0] - m[1][1] - m[2][2]) * 2.0
                w = (m[2][1] - m[1][2]) / s
                x = 0.25 * s
                y = (m[0][1] + m[1][0]) / s
                z = (m[0][2] + m[2][0]) / s
            elif m[1][1] > m[2][2]:
                s = math.sqrt(1.0 + m[1][1] - m[0][0] - m[2][2]) * 2.0
                w = (m[0][2] - m[2][0]) / s
                x = (m[0][1] + m[1][0]) / s
                y = 0.25 * s
                z = (m[1][2] + m[2][1]) / s
            else:
                s = math.sqrt(1.0 + m[2][2] - m[0][0] - m[1][1]) * 2.0
                w = (m[1][0] - m[0][1]) / s
                x = (m[0][2] + m[2][0]) / s
                y = (m[1][2] + m[2][1]) / s
                z = 0.25 * s
            return Quaternion((w, x, y, z)).normalized()

        def __matmul__(self, other):
            if isinstance(other, Matrix):
                a, b = self._r, other._r
                return Matrix([
                    [sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)]
                    for i in range(3)
                ])
            if isinstance(other, Vector):
                a = self._r
                return Vector((
                    a[0][0] * other.x + a[0][1] * other.y + a[0][2] * other.z,
                    a[1][0] * other.x + a[1][1] * other.y + a[1][2] * other.z,
                    a[2][0] * other.x + a[2][1] * other.y + a[2][2] * other.z,
                ))
            raise TypeError(f"Unsupported @ operand for Matrix: {type(other)}")

    class Euler:  # XYZ Euler fallback
        __slots__ = ("x", "y", "z", "order")

        def __init__(self, seq=(0.0, 0.0, 0.0), order: str = "XYZ"):
            self.x, self.y, self.z = float(seq[0]), float(seq[1]), float(seq[2])
            self.order = order

        def to_quaternion(self) -> Quaternion:
            qx = Quaternion((1.0, 0.0, 0.0), self.x)
            qy = Quaternion((0.0, 1.0, 0.0), self.y)
            qz = Quaternion((0.0, 0.0, 1.0), self.z)
            if self.order == "YXZ":
                return (qz @ qx @ qy).normalized()
            return (qz @ qy @ qx).normalized()

        def to_matrix(self) -> Matrix:
            return self.to_quaternion().to_matrix()


# ---------------------------------------------------------------------------
# Coordinate Conversion (Unity character space <-> Blender world space)
# ---------------------------------------------------------------------------

def u2b_pos(v_u: Vector) -> Vector:
    return Vector((-v_u.x, -v_u.z, v_u.y))


def u2b_dir(v_u: Vector) -> Vector:
    return Vector((-v_u.x, -v_u.z, v_u.y)).normalized()


def b2u_pos(v_b: Vector) -> Vector:
    return Vector((-v_b.x, v_b.z, -v_b.y))


def b2u_dir(v_b: Vector) -> Vector:
    return Vector((-v_b.x, v_b.z, -v_b.y))


def rot_y_unity(v: Vector, yaw_deg: float) -> Vector:
    """Rotate a Unity-space vector around +Y by yaw_deg (left-handed Unity convention)."""
    a = math.radians(yaw_deg)
    c = math.cos(a)
    s = math.sin(a)
    return Vector((v.x * c + v.z * s, v.y, -v.x * s + v.z * c))


# ---------------------------------------------------------------------------
# Easing Functions (Graceful HSR / ZZZ Hybrid motion curves)
# ---------------------------------------------------------------------------

def clamp01(u: float) -> float:
    return 0.0 if u <= 0.0 else (1.0 if u >= 1.0 else u)


def ease_linear(u: float) -> float:
    return clamp01(u)


def quintic(u: float) -> float:
    u = clamp01(u)
    return u * u * u * (10.0 + u * (-15.0 + 6.0 * u))


def ease_out_cubic(u: float) -> float:
    u = clamp01(u)
    inv = 1.0 - u
    return 1.0 - inv * inv * inv


def ease_in_cubic(u: float) -> float:
    u = clamp01(u)
    return u * u * u


def ease_overshoot(u: float, strength: float = 1.35) -> float:
    """Graceful cubic overshoot that crosses slightly past 1.0 (~105-107%) and settles cleanly."""
    u = clamp01(u)
    # Blend gentle launch at u=0 with back-out arrival at u=1 so velocity starts smoothly too
    if u <= 0.0:
        return 0.0
    if u >= 1.0:
        return 1.0
    t = u - 1.0
    back_out = 1.0 + (strength + 1.0) * (t * t * t) + strength * (t * t)
    # Soft quintic gate near u=0 to avoid sudden acceleration snap on start
    q = quintic(u)
    blend = clamp01(u / 0.25)
    blend_s = blend * blend * (3.0 - 2.0 * blend)
    return q * (1.0 - blend_s) + back_out * blend_s


def ease_anticipation(u: float, pullback: float = 0.55) -> float:
    """Subtle anime wind-up dip before launching cleanly to 1.0 (zero C0 kinks at 0 and 1)."""
    u = clamp01(u)
    q = quintic(u)
    dip = 0.42 * pullback * math.sin(math.pi * u) * (max(0.0, 1.0 - u) ** 2.2)
    return q - dip


def ease_snappy_hit(u: float) -> float:
    """Crisp anime pose-to-pose hit: swift travel into a cushioned, held silhouette."""
    u = clamp01(u)
    q = clamp01(quintic(u))
    return 1.0 - (max(0.0, 1.0 - q) ** 1.85)


def ease_hit(u: float) -> float:
    """Fast-in, decelerating-out hit curve."""
    u = clamp01(u)
    inv = 1.0 - u
    return 1.0 - inv * inv * inv


def _ease_linear_deriv(u: float) -> float:
    return 1.0 if 0.0 <= u <= 1.0 else 0.0


def _quintic_deriv(u: float) -> float:
    if u <= 0.0 or u >= 1.0:
        return 0.0
    return 30.0 * u * u * (1.0 - u) * (1.0 - u)


def _ease_out_cubic_deriv(u: float) -> float:
    if u < 0.0 or u > 1.0:
        return 0.0
    inv = 1.0 - u
    return 3.0 * inv * inv


def _ease_in_cubic_deriv(u: float) -> float:
    if u < 0.0 or u > 1.0:
        return 0.0
    return 3.0 * u * u


def _ease_overshoot_deriv(u: float, strength: float = 1.35) -> float:
    if u <= 0.0 or u >= 1.0:
        return 0.0
    t = u - 1.0
    back_out = 1.0 + (strength + 1.0) * (t * t * t) + strength * (t * t)
    d_back = 3.0 * (strength + 1.0) * (t * t) + 2.0 * strength * t
    q = quintic(u)
    dq = _quintic_deriv(u)
    if u >= 0.25:
        return d_back
    b = u / 0.25
    db = 4.0
    blend_s = b * b * (3.0 - 2.0 * b)
    d_blend_s = 6.0 * b * (1.0 - b) * db
    return dq * (1.0 - blend_s) + d_back * blend_s + (back_out - q) * d_blend_s


def _ease_anticipation_deriv(u: float, pullback: float = 0.55) -> float:
    if u <= 0.0 or u >= 1.0:
        return 0.0
    dq = _quintic_deriv(u)
    inv = max(1e-9, 1.0 - u)
    s_pi = math.sin(math.pi * u)
    c_pi = math.cos(math.pi * u)
    d_dip = 0.42 * pullback * (
        math.pi * c_pi * (inv ** 2.2) - 2.2 * s_pi * (inv ** 1.2)
    )
    return dq - d_dip


def _ease_snappy_hit_deriv(u: float) -> float:
    if u <= 0.0 or u >= 1.0:
        return 0.0
    q = clamp01(quintic(u))
    dq = _quintic_deriv(u)
    rem = max(1e-9, 1.0 - q)
    return 1.85 * (rem ** 0.85) * dq


EASINGS = {
    "linear": ease_linear,
    "quintic": quintic,
    "hold": quintic,
    "hit": ease_hit,
    "ease_out_cubic": ease_out_cubic,
    "ease_in_cubic": ease_in_cubic,
    "overshoot": ease_overshoot,
    "anticipation": ease_anticipation,
    "snappy_hit": ease_snappy_hit,
}

EASING_DERIVS = {
    "linear": _ease_linear_deriv,
    "quintic": _quintic_deriv,
    "hold": _quintic_deriv,
    "hit": _ease_out_cubic_deriv,
    "ease_out_cubic": _ease_out_cubic_deriv,
    "ease_in_cubic": _ease_in_cubic_deriv,
    "overshoot": _ease_overshoot_deriv,
    "anticipation": _ease_anticipation_deriv,
    "snappy_hit": _ease_snappy_hit_deriv,
}

LEGACY_SEGMENT_MODES = frozenset(
    {"linear", "quintic", "ease_out_cubic", "ease_in_cubic", "overshoot", "anticipation", "snappy_hit"}
)


def eval_ease(ease_name: str, u: float) -> float:
    fn = EASINGS.get(ease_name, quintic)
    return fn(u)


def eval_ease_deriv(ease_name: str, u: float) -> float:
    fn = EASING_DERIVS.get(ease_name, _quintic_deriv)
    return fn(u)


def smooth_step_range(p: float, a: float, b: float) -> float:
    if b <= a:
        return 1.0 if p >= b else 0.0
    return quintic((p - a) / (b - a))


def smooth_max(a: float, b: float, k: float = 0.015) -> float:
    """C-infinity smooth maximum >= max(a, b) with transition scale k."""
    if k <= 1e-9:
        return a if a >= b else b
    diff = (a - b) / k
    if diff > 40.0:
        return a
    if diff < -40.0:
        return b
    return b + k * math.log1p(math.exp(diff))


def envelope(p: float, rise_a: float, rise_b: float, fall_a: float, fall_b: float) -> float:
    return smooth_step_range(p, rise_a, rise_b) * (1.0 - smooth_step_range(p, fall_a, fall_b))


# ---------------------------------------------------------------------------
# Keyframe Spline Evaluators (ScalarTrack, Vec3Track, AngleTrack)
# ---------------------------------------------------------------------------

def _pchip_interior_slope(h_prev: float, d_prev: float, h_next: float, d_next: float) -> float:
    if d_prev * d_next <= 0.0:
        return 0.0
    w1 = 2.0 * h_next + h_prev
    w2 = h_next + 2.0 * h_prev
    return (w1 + w2) / (w1 / d_prev + w2 / d_next)


def _pchip_endpoint_slope(h0: float, h1: float, d0: float, d1: float) -> float:
    m = ((2.0 * h0 + h1) * d0 - h0 * d1) / max(1e-9, h0 + h1)
    if m * d0 <= 0.0:
        return 0.0
    if (d0 * d1 <= 0.0) and abs(m) > 3.0 * abs(d0):
        return 3.0 * d0
    return m


def _tcb_slopes(
    d_prev: float,
    d_next: float,
    tension: float,
    continuity: float,
    bias: float,
) -> Tuple[float, float]:
    t = float(tension)
    c = float(continuity)
    b = float(bias)
    m_in = 0.5 * (1.0 - t) * (1.0 - c) * (1.0 + b) * d_prev + 0.5 * (1.0 - t) * (1.0 + c) * (1.0 - b) * d_next
    m_out = 0.5 * (1.0 - t) * (1.0 + c) * (1.0 + b) * d_prev + 0.5 * (1.0 - t) * (1.0 - c) * (1.0 - b) * d_next
    return m_in, m_out


def _parse_scalar_key(k: Any) -> Tuple[float, float, str, Tuple[float, float, float]]:
    if isinstance(k, dict):
        t_val = float(k["t"])
        v_val = float(k["v"])
        mode = str(k.get("mode", "auto"))
        tcb = (
            float(k.get("tension", 0.0)),
            float(k.get("continuity", 0.0)),
            float(k.get("bias", 0.0)),
        )
        return (t_val, v_val, mode, tcb)
    t_val = float(k[0])
    v_val = float(k[1])
    mode = str(k[2]) if len(k) >= 3 and k[2] is not None else "auto"
    tcb = (
        (float(k[3][0]), float(k[3][1]), float(k[3][2]))
        if len(k) >= 4 and k[3] is not None
        else (0.0, 0.0, 0.0)
    )
    return (t_val, v_val, mode, tcb)


class ScalarTrack:
    """
    Piece-wise cubic Hermite / PCHIP / TCB / hold / hit scalar keyframe evaluator
    with cyclic seam tangent wrapping and exact analytic derivatives.
    """

    def __init__(
        self,
        keys: Sequence[Any],
        loop: bool = False,
        duration: Optional[float] = None,
        wrap_offset: float = 0.0,
    ):
        if not keys:
            raise ValueError("ScalarTrack requires at least one keyframe.")
        parsed = [_parse_scalar_key(k) for k in keys]
        parsed.sort(key=lambda item: item[0])
        self.keys: List[Tuple[float, float, str, Tuple[float, float, float]]] = parsed
        self.loop = bool(loop)
        self.duration = float(duration) if duration is not None else float(parsed[-1][0])
        self.wrap_offset = float(wrap_offset)
        self._m_in: List[float] = []
        self._m_out: List[float] = []
        self._wrap_span: float = 0.0
        self._wrap_m_start: float = 0.0
        self._wrap_m_end: float = 0.0
        self._compute_tangents()

    def _compute_tangents(self) -> None:
        n = len(self.keys)
        if n == 1:
            self._m_in = [0.0]
            self._m_out = [0.0]
            return

        h_seg = [max(0.0, self.keys[i + 1][0] - self.keys[i][0]) for i in range(n - 1)]
        d_seg = [
            (self.keys[i + 1][1] - self.keys[i][1]) / h_seg[i] if h_seg[i] > 1e-7 else 0.0
            for i in range(n - 1)
        ]

        # Collapse zero-span duplicate keys when searching for adjacent nonzero chords
        def _prev_chord(idx: int) -> Optional[Tuple[float, float]]:
            j = idx - 1
            while j >= 0:
                if h_seg[j] > 1e-7:
                    return h_seg[j], d_seg[j]
                j -= 1
            return None

        def _next_chord(idx: int) -> Optional[Tuple[float, float]]:
            j = idx
            while j < n - 1:
                if h_seg[j] > 1e-7:
                    return h_seg[j], d_seg[j]
                j += 1
            return None

        first_t, first_v, _, _ = self.keys[0]
        last_t, last_v, _, _ = self.keys[-1]
        explicit_seam_key = self.loop and self.duration > 1e-6 and abs((last_t - first_t) - self.duration) <= 1e-5
        self._wrap_span = (self.duration - last_t) + first_t if (self.loop and not explicit_seam_key) else 0.0
        wrap_chord: Optional[Tuple[float, float]] = None
        if self.loop and not explicit_seam_key and self._wrap_span > 1e-7:
            wrap_chord = (self._wrap_span, (first_v + self.wrap_offset - last_v) / self._wrap_span)

        self._m_in = [0.0] * n
        self._m_out = [0.0] * n

        for i in range(n):
            _, _, mode, tcb = self.keys[i]
            if mode == "hold":
                self._m_in[i] = 0.0
                self._m_out[i] = 0.0
                continue

            if self.loop:
                if explicit_seam_key and (i == 0 or i == n - 1):
                    p_ch = _prev_chord(n - 1)
                    n_ch = _next_chord(0)
                elif i == 0 and wrap_chord is not None:
                    p_ch = wrap_chord
                    n_ch = _next_chord(0)
                elif i == n - 1 and wrap_chord is not None:
                    p_ch = _prev_chord(n - 1)
                    n_ch = wrap_chord
                else:
                    p_ch = _prev_chord(i)
                    n_ch = _next_chord(i)
            else:
                p_ch = _prev_chord(i)
                n_ch = _next_chord(i)

            if mode == "tcb":
                if p_ch is not None and n_ch is not None:
                    mi, mo = _tcb_slopes(p_ch[1], n_ch[1], tcb[0], tcb[1], tcb[2])
                    self._m_in[i] = mi
                    self._m_out[i] = mo
                elif n_ch is not None:
                    self._m_in[i] = n_ch[1] * (1.0 - tcb[0])
                    self._m_out[i] = self._m_in[i]
                elif p_ch is not None:
                    self._m_in[i] = p_ch[1] * (1.0 - tcb[0])
                    self._m_out[i] = self._m_in[i]
                continue

            # "auto" (Fritsch-Carlson monotone PCHIP) or "hit" (smooth entry, fast 3*d launch out)
            if p_ch is not None and n_ch is not None:
                m = _pchip_interior_slope(p_ch[0], p_ch[1], n_ch[0], n_ch[1])
                self._m_in[i] = m
                self._m_out[i] = (3.0 * n_ch[1]) if mode == "hit" else m
            elif p_ch is None and n_ch is not None:
                # Start boundary (non-loop)
                next_idx = 0
                while next_idx < n - 1 and h_seg[next_idx] <= 1e-7:
                    next_idx += 1
                n2_ch = _next_chord(next_idx + 1) if next_idx + 1 < n - 1 else None
                if n2_ch is not None:
                    m = _pchip_endpoint_slope(n_ch[0], n2_ch[0], n_ch[1], n2_ch[1])
                else:
                    m = n_ch[1]
                self._m_in[i] = m
                self._m_out[i] = (3.0 * n_ch[1]) if mode == "hit" else m
            elif n_ch is None and p_ch is not None:
                # End boundary (non-loop)
                prev_idx = n - 2
                while prev_idx >= 0 and h_seg[prev_idx] <= 1e-7:
                    prev_idx -= 1
                p2_ch = _prev_chord(prev_idx) if prev_idx > 0 else None
                if p2_ch is not None:
                    m = _pchip_endpoint_slope(p_ch[0], p2_ch[0], p_ch[1], p2_ch[1])
                else:
                    m = p_ch[1]
                self._m_in[i] = m
                self._m_out[i] = m

        if self.loop and explicit_seam_key:
            # Enforce exact seam tangent equality even if key 0 / key n-1 differed
            if self.keys[0][2] == "hold" or self.keys[-1][2] == "hold":
                self._m_out[0] = 0.0
                self._m_in[-1] = 0.0
            self._m_in[0] = self._m_in[-1]
            self._m_out[-1] = self._m_out[0]

    def _wrap_time(self, t: float) -> float:
        if self.loop and self.duration > 1e-6:
            return t % self.duration
        return t

    @staticmethod
    def _eval_seg(
        v0: float,
        v1: float,
        h: float,
        mode0: str,
        mode1: str,
        m0_out: float,
        m1_in: float,
        u: float,
    ) -> float:
        if mode0 in LEGACY_SEGMENT_MODES:
            return v0 + (v1 - v0) * eval_ease(mode0, u)
        if mode0 == "hold" and mode1 == "hold":
            return v0 + (v1 - v0) * quintic(u)
        u = clamp01(u)
        u2 = u * u
        u3 = u2 * u
        h00 = 2.0 * u3 - 3.0 * u2 + 1.0
        h10 = u3 - 2.0 * u2 + u
        h01 = -2.0 * u3 + 3.0 * u2
        h11 = u3 - u2
        return h00 * v0 + h10 * (h * m0_out) + h01 * v1 + h11 * (h * m1_in)

    @staticmethod
    def _deriv_seg(
        v0: float,
        v1: float,
        h: float,
        mode0: str,
        mode1: str,
        m0_out: float,
        m1_in: float,
        u: float,
    ) -> float:
        if h <= 1e-9:
            return 0.0
        if mode0 in LEGACY_SEGMENT_MODES:
            return (v1 - v0) * eval_ease_deriv(mode0, u) / h
        if mode0 == "hold" and mode1 == "hold":
            return (v1 - v0) * _quintic_deriv(u) / h
        u = clamp01(u)
        u2 = u * u
        dh00 = 6.0 * u2 - 6.0 * u
        dh10 = 3.0 * u2 - 4.0 * u + 1.0
        dh01 = -6.0 * u2 + 6.0 * u
        dh11 = 3.0 * u2 - 2.0 * u
        return (dh00 * v0 + dh10 * (h * m0_out) + dh01 * v1 + dh11 * (h * m1_in)) / h

    def _find_segment(self, tw: float) -> Tuple[int, int, float, float, float]:
        n = len(self.keys)
        lo, hi = 0, n - 1
        while hi - lo > 1:
            mid = (lo + hi) // 2
            if self.keys[mid][0] <= tw:
                lo = mid
            else:
                hi = mid
        t0 = self.keys[lo][0]
        t1 = self.keys[hi][0]
        h = t1 - t0
        u = clamp01((tw - t0) / h) if h > 1e-7 else 1.0
        return lo, hi, t0, t1, u

    def evaluate(self, t: float) -> float:
        if len(self.keys) == 1:
            return self.keys[0][1]

        tw = self._wrap_time(t)
        first_t, first_v, first_mode, _ = self.keys[0]
        last_t, last_v, last_mode, _ = self.keys[-1]

        if not self.loop:
            if tw <= first_t:
                return first_v
            if tw >= last_t:
                return last_v
        else:
            if tw < first_t:
                span = (self.duration - last_t) + first_t
                if span <= 1e-6:
                    return first_v
                u = (tw + (self.duration - last_t)) / span
                return self._eval_seg(
                    last_v - self.wrap_offset, first_v, span,
                    last_mode, first_mode, self._m_out[-1], self._m_in[0], u,
                )
            if tw >= last_t:
                span = (self.duration - last_t) + first_t
                if span <= 1e-6:
                    return last_v
                u = (tw - last_t) / span
                return self._eval_seg(
                    last_v, first_v + self.wrap_offset, span,
                    last_mode, first_mode, self._m_out[-1], self._m_in[0], u,
                )

        lo, hi, t0, t1, u = self._find_segment(tw)
        h = t1 - t0
        if h <= 1e-7:
            return self.keys[hi][1]
        return self._eval_seg(
            self.keys[lo][1], self.keys[hi][1], h,
            self.keys[lo][2], self.keys[hi][2],
            self._m_out[lo], self._m_in[hi], u,
        )

    def derivative(self, t: float) -> float:
        if len(self.keys) == 1:
            return 0.0

        tw = self._wrap_time(t)
        first_t, first_v, first_mode, _ = self.keys[0]
        last_t, last_v, last_mode, _ = self.keys[-1]

        if not self.loop:
            if tw <= first_t or tw >= last_t:
                return 0.0
        else:
            if tw < first_t:
                span = (self.duration - last_t) + first_t
                if span <= 1e-6:
                    return self._m_in[0]
                u = (tw + (self.duration - last_t)) / span
                return self._deriv_seg(
                    last_v - self.wrap_offset, first_v, span,
                    last_mode, first_mode, self._m_out[-1], self._m_in[0], u,
                )
            if tw >= last_t:
                span = (self.duration - last_t) + first_t
                if span <= 1e-6:
                    return self._m_out[0] if abs((last_t - first_t) - self.duration) <= 1e-5 else self._m_in[-1]
                u = (tw - last_t) / span
                return self._deriv_seg(
                    last_v, first_v + self.wrap_offset, span,
                    last_mode, first_mode, self._m_out[-1], self._m_in[0], u,
                )

        lo, hi, t0, t1, u = self._find_segment(tw)
        h = t1 - t0
        if h <= 1e-7:
            return 0.0
        return self._deriv_seg(
            self.keys[lo][1], self.keys[hi][1], h,
            self.keys[lo][2], self.keys[hi][2],
            self._m_out[lo], self._m_in[hi], u,
        )


def _parse_vec3_key(k: Any) -> Tuple[float, Vector, str, Vector, Tuple[float, float, float]]:
    if isinstance(k, dict):
        t_val = float(k["t"])
        pos = Vector(k["v"]) if not isinstance(k["v"], Vector) else k["v"].copy()
        mode = str(k.get("mode", "auto"))
        arc_raw = k.get("arc")
        arc = Vector(arc_raw) if arc_raw is not None else Vector((0.0, 0.0, 0.0))
        tcb = (
            float(k.get("tension", 0.0)),
            float(k.get("continuity", 0.0)),
            float(k.get("bias", 0.0)),
        )
        return (t_val, pos, mode, arc, tcb)
    t_val = float(k[0])
    pos = Vector(k[1]) if not isinstance(k[1], Vector) else k[1].copy()
    mode = str(k[2]) if len(k) >= 3 and k[2] is not None else "auto"
    arc = (
        (Vector(k[3]) if not isinstance(k[3], Vector) else k[3].copy())
        if len(k) >= 4 and k[3] is not None
        else Vector((0.0, 0.0, 0.0))
    )
    tcb = (
        (float(k[4][0]), float(k[4][1]), float(k[4][2]))
        if len(k) >= 5 and k[4] is not None
        else (0.0, 0.0, 0.0)
    )
    return (t_val, pos, mode, arc, tcb)


class Vec3Track:
    """
    Component-wise PCHIP / TCB / hold / hit 3D trajectory with optional smooth
    arc bulge (sin^2(pi*u), zero endpoint slope) and exact analytic velocity.
    """

    def __init__(
        self,
        keys: Sequence[Any],
        loop: bool = False,
        duration: Optional[float] = None,
    ):
        if not keys:
            raise ValueError("Vec3Track requires at least one keyframe.")
        parsed = [_parse_vec3_key(k) for k in keys]
        parsed.sort(key=lambda item: item[0])
        self.keys: List[Tuple[float, Vector, str, Vector, Tuple[float, float, float]]] = parsed
        self.loop = bool(loop)
        self.duration = float(duration) if duration is not None else float(parsed[-1][0])

        self._tx = ScalarTrack([(t, p.x, m, tcb) for t, p, m, _, tcb in parsed], loop=self.loop, duration=self.duration)
        self._ty = ScalarTrack([(t, p.y, m, tcb) for t, p, m, _, tcb in parsed], loop=self.loop, duration=self.duration)
        self._tz = ScalarTrack([(t, p.z, m, tcb) for t, p, m, _, tcb in parsed], loop=self.loop, duration=self.duration)
        self._has_arcs = any(arc.length > 1e-7 for _, _, _, arc, _ in parsed)

    def _wrap_time(self, t: float) -> float:
        if self.loop and self.duration > 1e-6:
            return t % self.duration
        return t

    def _active_arc(self, tw: float) -> Tuple[Vector, float, float]:
        n = len(self.keys)
        if n < 2 or not self._has_arcs:
            return Vector((0.0, 0.0, 0.0)), 0.0, 1.0
        first_t = self.keys[0][0]
        last_t = self.keys[-1][0]
        if not self.loop:
            if tw <= first_t or tw >= last_t:
                return Vector((0.0, 0.0, 0.0)), 0.0, 1.0
        else:
            if tw < first_t or tw >= last_t:
                span = (self.duration - last_t) + first_t
                if span <= 1e-6:
                    return Vector((0.0, 0.0, 0.0)), 0.0, 1.0
                u = ((tw + (self.duration - last_t)) if tw < first_t else (tw - last_t)) / span
                return self.keys[-1][3], u, span
        lo, hi = 0, n - 1
        while hi - lo > 1:
            mid = (lo + hi) // 2
            if self.keys[mid][0] <= tw:
                lo = mid
            else:
                hi = mid
        span = self.keys[hi][0] - self.keys[lo][0]
        if span <= 1e-7:
            return Vector((0.0, 0.0, 0.0)), 0.0, 1.0
        u = clamp01((tw - self.keys[lo][0]) / span)
        return self.keys[lo][3], u, span

    def evaluate(self, t: float) -> Vector:
        base = Vector((self._tx.evaluate(t), self._ty.evaluate(t), self._tz.evaluate(t)))
        if self._has_arcs:
            arc, u, _ = self._active_arc(self._wrap_time(t))
            if arc.length > 1e-7:
                s = math.sin(math.pi * u)
                base = base + arc * (s * s)
        return base

    def velocity(self, t: float) -> Vector:
        vel = Vector((self._tx.derivative(t), self._ty.derivative(t), self._tz.derivative(t)))
        if self._has_arcs:
            arc, u, span = self._active_arc(self._wrap_time(t))
            if arc.length > 1e-7 and span > 1e-7:
                # d/dt [sin^2(pi*u)] = (pi / span) * sin(2*pi*u)
                vel = vel + arc * ((math.pi / span) * math.sin(2.0 * math.pi * u))
        return vel


class AngleTrack:
    """
    Continuous unwrapped degree track supporting multi-turn loops (e.g., 0 -> 360 deg)
    with C1 seam wrapping and analytic angular velocity.
    """

    def __init__(
        self,
        keys: Sequence[Any],
        loop: bool = False,
        duration: Optional[float] = None,
        wrap_turn_deg: float = 0.0,
    ):
        self.loop = bool(loop)
        self.wrap_turn_deg = float(wrap_turn_deg)
        self._scalar = ScalarTrack(
            keys,
            loop=self.loop,
            duration=duration,
            wrap_offset=self.wrap_turn_deg if self.loop else 0.0,
        )
        self.duration = self._scalar.duration

    def evaluate(self, t: float) -> float:
        if self.loop and self.duration > 1e-6:
            cycles = math.floor(t / self.duration)
            local_t = t - cycles * self.duration
            return self._scalar.evaluate(local_t) + cycles * self.wrap_turn_deg
        return self._scalar.evaluate(t)

    def angular_velocity(self, t: float) -> float:
        if self.loop and self.duration > 1e-6:
            cycles = math.floor(t / self.duration)
            local_t = t - cycles * self.duration
            return self._scalar.derivative(local_t)
        return self._scalar.derivative(t)


# ---------------------------------------------------------------------------
# Phase 2A: Secondary Motion Springs, Micro-Noise, Beat Bounce, & Overlap
# ---------------------------------------------------------------------------

SECONDARY_BONE_ORDER: Tuple[str, ...] = (
    "J_Bip_C_Spine",
    "J_Bip_C_Chest",
    "J_Bip_C_Neck",
    "J_Bip_C_Head",
    "J_Bip_L_Shoulder",
    "J_Bip_R_Shoulder",
    "J_Bip_L_Hand",
    "J_Bip_R_Hand",
)

# (freq_hz, damping_zeta, output_gain, max_deflection_deg)
DEFAULT_SECONDARY_PARAMS: Dict[str, Tuple[float, float, float, float]] = {
    "J_Bip_C_Spine": (3.0, 0.70, 0.35, 4.0),
    "J_Bip_C_Chest": (2.6, 0.65, 0.45, 5.0),
    "J_Bip_C_Neck": (2.2, 0.60, 0.50, 6.0),
    "J_Bip_C_Head": (2.0, 0.55, 0.55, 7.0),
    "J_Bip_L_Shoulder": (2.8, 0.70, 0.40, 4.0),
    "J_Bip_R_Shoulder": (2.8, 0.70, 0.40, 4.0),
    "J_Bip_L_Hand": (3.5, 0.50, 0.60, 10.0),
    "J_Bip_R_Hand": (3.5, 0.50, 0.60, 10.0),
}

MICRO_NOISE_AMPLITUDES_DEG: Dict[str, float] = {
    "J_Bip_C_Spine": 0.25,
    "J_Bip_C_Neck": 0.15,
    "J_Bip_C_Head": 0.08,
}


def _quat_to_rotvec(q: Quaternion) -> Vector:
    qn = q.normalized()
    w, x, y, z = qn.w, qn.x, qn.y, qn.z
    if w < 0.0:
        w, x, y, z = -w, -x, -y, -z
    v_norm = math.sqrt(x * x + y * y + z * z)
    if v_norm < 1e-10:
        return Vector((2.0 * x, 2.0 * y, 2.0 * z))
    theta = 2.0 * math.atan2(v_norm, max(-1.0, min(1.0, w)))
    scale = theta / v_norm
    return Vector((x * scale, y * scale, z * scale))


def _rotvec_to_quat(v: Vector) -> Quaternion:
    theta = v.length
    if not math.isfinite(theta) or theta < 1e-10:
        return Quaternion((1.0, 0.5 * v.x, 0.5 * v.y, 0.5 * v.z)).normalized()
    half = 0.5 * theta
    s = math.sin(half) / theta
    return Quaternion((math.cos(half), v.x * s, v.y * s, v.z * s)).normalized()


def _char_euler_delta_quat(pitch_u_deg: float, yaw_u_deg: float, roll_u_deg: float) -> Quaternion:
    q_y = Quaternion(Vector((0.0, 0.0, 1.0)), -math.radians(yaw_u_deg))
    q_x = Quaternion(Vector((-1.0, 0.0, 0.0)), -math.radians(pitch_u_deg))
    q_z = Quaternion(Vector((0.0, -1.0, 0.0)), -math.radians(roll_u_deg))
    return (q_z @ q_x @ q_y).normalized()


def _parse_secondary_param(val: Any) -> Tuple[float, float, float, float]:
    if isinstance(val, dict):
        return (
            float(val.get("freq_hz", 3.0)),
            float(val.get("zeta", 0.65)),
            float(val.get("gain", 0.45)),
            float(val.get("max_deg", 5.0)),
        )
    return (float(val[0]), float(val[1]), float(val[2]), float(val[3]))


def build_contact_mask(
    frame_count: int,
    duration: float,
    windows_by_bone: Optional[Dict[str, Sequence[Sequence[float]]]],
    blend_sec: float = 0.1,
    is_loop: bool = False,
) -> Dict[str, List[float]]:
    """
    Builds per-bone contact masks in [0, 1] with smooth blend_sec ramps (default 0.1 s),
    where 1.0 indicates full contact (secondary hand spring deflection zeroed).
    """
    if frame_count <= 0 or not windows_by_bone:
        return {}
    masks: Dict[str, List[float]] = {}
    b_sec = max(1e-4, float(blend_sec))
    for bn, intervals in windows_by_bone.items():
        vals: List[float] = []
        for k in range(frame_count):
            t = 0.0 if (is_loop and k == frame_count - 1) else (
                k * duration / max(1, frame_count - 1)
            )
            w_best = 0.0
            for iv in intervals:
                t0 = float(iv[0])
                t1 = float(iv[1])
                shifts = (0.0, -duration, duration) if (is_loop and duration > 1e-5) else (0.0,)
                for sh in shifts:
                    ts = t + sh
                    if t1 - t0 >= duration - 1e-4 and sh == 0.0 and t0 <= 1e-4 and t1 >= duration - 1e-4:
                        w_best = 1.0
                        break
                    ramp_in = smooth_step_range(ts, t0 - b_sec, t0)
                    ramp_out = 1.0 - smooth_step_range(ts, t1, t1 + b_sec)
                    w = max(0.0, min(1.0, min(ramp_in, ramp_out)))
                    if w > w_best:
                        w_best = w
            vals.append(w_best)
        masks[bn] = vals
    return masks


def apply_secondary_motion(
    frames: Sequence[Dict[str, Quaternion]],
    params: Optional[Dict[str, Any]] = None,
    contact_mask: Optional[Any] = None,
    loop: bool = False,
    fps: float = 30.0,
) -> List[Dict[str, Quaternion]]:
    """
    Post-bake 2nd-order damped quaternion spring pass in character space.

    Each spring tracks the baked character-space rotation q_driver and outputs:
        q_out = exp(clamp(gain * (1 - contact) * log(q_spring * q_driver^-1), max_deg)) * q_driver
    For loop clips, one full cycle is pre-rolled and the second cycle is returned
    so the loop seam stays continuous.
    """
    n = len(frames)
    if n == 0:
        return []
    out: List[Dict[str, Quaternion]] = [
        {bn: q.normalized() for bn, q in frame.items()} for frame in frames
    ]
    if n < 2:
        return out

    active_params = dict(DEFAULT_SECONDARY_PARAMS) if params is None else dict(params)
    ordered_bones = [bn for bn in SECONDARY_BONE_ORDER if bn in active_params]
    for bn in active_params:
        if bn not in ordered_bones:
            ordered_bones.append(bn)

    dt = 1.0 / max(1.0, float(fps))

    def _mask_at(bn: str, idx: int) -> float:
        if contact_mask is None:
            return 0.0
        if isinstance(contact_mask, dict):
            arr = contact_mask.get(bn)
            if arr is None or idx >= len(arr):
                return 0.0
            return max(0.0, min(1.0, float(arr[idx])))
        if ("Hand" in bn or "hand" in bn) and idx < len(contact_mask):
            return max(0.0, min(1.0, float(contact_mask[idx])))
        return 0.0

    for bn in ordered_bones:
        if not all(bn in f for f in frames):
            continue
        freq_hz, zeta, gain, max_deg = _parse_secondary_param(active_params[bn])
        if gain <= 1e-6 or max_deg <= 1e-6 or freq_hz <= 1e-6:
            continue

        w0 = 2.0 * math.pi * freq_hz
        zeta_c = max(0.05, float(zeta))
        max_rad = math.radians(max_deg)
        substeps = max(4, int(math.ceil(4.0 * freq_hz * dt)))
        h = dt / float(substeps)

        if loop:
            seam_diff = frames[0][bn].rotation_difference(frames[-1][bn]).angle
            pre_len = (n - 1) if (seam_diff < 1e-3 and n > 2) else n
            sim_indices = list(range(pre_len)) + list(range(n))
        else:
            pre_len = 0
            sim_indices = list(range(n))

        q_s = frames[sim_indices[0]][bn].normalized()
        q_d_prev = q_s.copy()
        vel = Vector((0.0, 0.0, 0.0))

        for step_pos, src_idx in enumerate(sim_indices):
            q_d = frames[src_idx][bn].normalized()
            if q_d_prev.dot(q_d) < 0.0:
                q_d = -q_d

            if step_pos > 0:
                for sub in range(substeps):
                    frac = float(sub + 1) / float(substeps)
                    q_d_sub = q_d_prev.slerp(q_d, frac)
                    q_err = q_d_sub @ q_s.inverted()
                    err_vec = _quat_to_rotvec(q_err)
                    acc = err_vec * (w0 * w0) - vel * (2.0 * zeta_c * w0)
                    vel = vel + acc * h
                    q_step = _rotvec_to_quat(vel * h)
                    q_s = (q_step @ q_s).normalized()
                    if not (
                        math.isfinite(q_s.w)
                        and math.isfinite(q_s.x)
                        and math.isfinite(q_s.y)
                        and math.isfinite(q_s.z)
                    ):
                        q_s = q_d_sub.copy()
                        vel = Vector((0.0, 0.0, 0.0))

            q_d_prev = q_d

            if step_pos >= pre_len:
                out_idx = step_pos - pre_len
                mask_w = _mask_at(bn, out_idx)
                eff_gain = max(0.0, gain * (1.0 - mask_w))
                if eff_gain > 1e-6:
                    delta_q = q_s @ q_d.inverted()
                    delta_vec = _quat_to_rotvec(delta_q) * eff_gain
                    ang = delta_vec.length
                    if ang > max_rad and ang > 1e-9:
                        delta_vec = delta_vec * (max_rad / ang)
                    out[out_idx][bn] = (_rotvec_to_quat(delta_vec) @ q_d).normalized()
                else:
                    out[out_idx][bn] = q_d.copy()

    return out


def eval_micro_noise_euler_deg(
    clip_name: str,
    t: float,
    duration: float,
    bone_name: str,
    disabled: bool = False,
) -> Tuple[float, float, float]:
    """
    Deterministic loop-periodic micro-noise as a sum of 3 integer-cycle sines
    seeded via SHA-256 of clip_name + bone_name (never Python hash()).
    """
    if disabled or clip_name == "Desk_HeadRest_ASMR_Loop" or duration <= 1e-5:
        return (0.0, 0.0, 0.0)
    amp = MICRO_NOISE_AMPLITUDES_DEG.get(bone_name, 0.0)
    if amp <= 0.0:
        return (0.0, 0.0, 0.0)

    digest = hashlib.sha256(f"micro:{clip_name}:{bone_name}".encode("utf-8")).digest()
    c1 = max(1, round(duration * 0.45))
    c2 = max(c1 + 1, round(duration * 0.90))
    c3 = max(c2 + 1, round(duration * 1.45))
    cycles = (c1, c2, c3)
    weights = (0.50, 0.32, 0.18)

    u = (t / duration) % 1.0
    axes: List[float] = []
    for ax_idx in range(3):
        val = 0.0
        for h_idx in range(3):
            byte_val = digest[(ax_idx * 3 + h_idx) % len(digest)]
            phase = (float(byte_val) / 256.0) * 2.0 * math.pi
            val += weights[h_idx] * math.sin(2.0 * math.pi * float(cycles[h_idx]) * u + phase)
        axes.append(amp * val)
    return (axes[0], axes[1], axes[2])


def apply_loop_periodic_micro_noise(
    frames: Sequence[Dict[str, Quaternion]],
    clip_name: str,
    duration: float,
    fps: float = 30.0,
    disabled: bool = False,
) -> List[Dict[str, Quaternion]]:
    n = len(frames)
    if n == 0:
        return []
    out: List[Dict[str, Quaternion]] = [
        {bn: q.normalized() for bn, q in frame.items()} for frame in frames
    ]
    if disabled or clip_name == "Desk_HeadRest_ASMR_Loop" or duration <= 1e-5:
        return out

    for k in range(n):
        t = 0.0 if (n > 1 and k == n - 1) else (k * duration / max(1, n - 1))
        for bn in ("J_Bip_C_Spine", "J_Bip_C_Neck", "J_Bip_C_Head"):
            if bn not in out[k]:
                continue
            dp, dy, dr = eval_micro_noise_euler_deg(clip_name, t, duration, bn, disabled=False)
            q_noise = _char_euler_delta_quat(dp, dy, dr)
            out[k][bn] = (q_noise @ out[k][bn]).normalized()
    return out


def eval_beat_bounce(t: float, beat_sec: float = 0.5, down_frac: float = 0.30) -> float:
    """
    Asymmetric beat bounce in [0, 1]:
    - 0.0 at lowest point on the beat (phi == 0.0 / 1.0)
    - slow recovery from 0.0 -> 1.0 over [0.0, 1.0 - down_frac]
    - crisp down-hit from 1.0 -> 0.0 within the final down_frac (30%) before the next beat.
    """
    period = max(1e-5, float(beat_sec))
    df = max(0.05, min(0.50, float(down_frac)))
    phi = (t / period) % 1.0
    split = 1.0 - df
    if phi < split:
        u = max(0.0, min(1.0, phi / split))
        return 0.5 * (1.0 - math.cos(math.pi * u))
    u = max(0.0, min(1.0, (phi - split) / df))
    return 0.5 * (1.0 + math.cos(math.pi * u))


def apply_chest_follow(
    arm,
    base_target_u: Vector,
    factor: float = 0.30,
    base_yaw_deg: float = 0.0,
) -> Vector:
    """
    Drives an arm IK target in Unity character space to follow `factor` (default 30%)
    of J_Bip_C_Chest's current translation and rotation relative to the body_yaw frame.
    """
    if abs(factor) < 1e-6 or not HAS_BLENDER:
        return Vector(base_target_u)
    pb_ch = arm.pose.bones.get("J_Bip_C_Chest")
    b_ch = arm.data.bones.get("J_Bip_C_Chest")
    if pb_ch is None or b_ch is None:
        return Vector(base_target_u)

    chest_rest_b = b_ch.head_local
    chest_rest_u = b2u_pos(chest_rest_b)
    if abs(base_yaw_deg) > 1e-4:
        q_face = Quaternion(Vector((0.0, 0.0, 1.0)), -math.radians(base_yaw_deg))
        base_rot_b = q_face.to_matrix() @ b_ch.matrix_local.to_3x3()
        pivot_u = rot_y_unity(chest_rest_u, base_yaw_deg)
    else:
        base_rot_b = b_ch.matrix_local.to_3x3()
        pivot_u = chest_rest_u

    chest_pos_u = b2u_pos(pb_ch.head)
    delta_trans_u = chest_pos_u - pivot_u

    rot_delta_b = pb_ch.matrix.to_3x3() @ base_rot_b.inverted()
    q_rot = rot_delta_b.to_quaternion().normalized()
    rv = _quat_to_rotvec(q_rot) * float(factor)
    q_partial = _rotvec_to_quat(rv)

    rel_u = Vector(base_target_u) - pivot_u
    rel_rot_u = b2u_pos(q_partial @ u2b_pos(rel_u))
    return pivot_u + rel_rot_u + delta_trans_u * float(factor)


def seated_leg_life_offsets(
    t: float,
    duration: float,
    loop: bool,
    clip_name: str,
) -> Tuple[float, float, float, float]:
    """
    Subtle +-1.5 deg knee lateral roll and ankle yaw shift on 6-9s (or clip-period if looping)
    cadence with zero foot lift / ankle slide.
    Returns (l_knee_pole_dx, r_knee_pole_dx, l_ankle_yaw_deg, r_ankle_yaw_deg).
    """
    digest = hashlib.sha256(f"leglife:{clip_name}".encode("utf-8")).digest()
    ph_l = (float(digest[0]) / 256.0) * 2.0 * math.pi
    ph_r = (float(digest[1]) / 256.0) * 2.0 * math.pi
    if loop:
        period_l = max(4.0, float(duration))
        period_r = max(4.0, float(duration))
        ang_l = 2.0 * math.pi * (t / period_l) + ph_l
        ang_r = 2.0 * math.pi * (t / period_r) + ph_r
    else:
        period_l = 6.2 + 1.8 * (float(digest[2]) / 255.0)
        period_r = 6.6 + 2.2 * (float(digest[3]) / 255.0)
        ang_l = 2.0 * math.pi * (t / period_l) + ph_l
        ang_r = 2.0 * math.pi * (t / period_r) + ph_r

    # ~1.5 deg knee roll -> 0.36m * sin(1.5 deg) ~= 0.0094 m pole lateral shift
    l_pole_dx = 0.0085 * math.sin(ang_l)
    r_pole_dx = 0.0085 * math.sin(ang_r)
    l_yaw_deg = 1.45 * math.sin(ang_l + 0.35)
    r_yaw_deg = 1.45 * math.sin(ang_r + 0.35)
    return l_pole_dx, r_pole_dx, l_yaw_deg, r_yaw_deg


TYPING_PRESS_SEC = 0.04
TYPING_RELEASE_SEC = 0.07
TYPING_FINGERS: Tuple[str, ...] = ("index", "middle", "ring", "little")
TYPING_FINGER_PROBS: Tuple[float, ...] = (0.35, 0.30, 0.22, 0.13)
TYPING_BASE_CURL: Dict[str, float] = {
    "index": 0.22,
    "middle": 0.28,
    "ring": 0.34,
    "little": 0.40,
}


def build_typing_keystroke_schedule(
    duration: float = 4.0,
    seed: str = "Seated_Typing_CAD",
) -> List[Dict[str, Any]]:
    """
    Deterministic seeded keystroke schedule with burst/rest structure at >= 5 keystrokes/s
    per hand during bursts (0.04s press, 0.07s release).
    """
    digest = hashlib.sha256(f"typing:{seed}".encode("utf-8")).digest()
    rng = random.Random(int.from_bytes(digest[:8], "big"))

    burst_windows = (
        (0.08, 1.00),
        (1.80, 3.38),
    )
    pinned: Dict[str, List[Tuple[float, str, float]]] = {
        "L": [(0.34, "index", 0.56)],   # peaks near t=0.37s for fingertip motion check
        "R": [(1.80, "index", 0.58)],   # Enter-tap peaks near t=1.83s
    }

    events: List[Dict[str, Any]] = []
    for hand in ("L", "R"):
        last_by_finger: Dict[str, float] = {f: -1.0 for f in TYPING_FINGERS}
        for pt, pf, pamp in pinned[hand]:
            events.append({"t": pt, "hand": hand, "finger": pf, "amp": pamp})

        for b_start, b_end in burst_windows:
            t_cur = b_start + (0.01 if hand == "L" else 0.05)
            while t_cur <= b_end - 0.11:
                if any(abs(t_cur - pt) < 0.095 for pt, _, _ in pinned[hand]):
                    t_cur += rng.uniform(0.115, 0.145)
                    continue
                candidates = [
                    f for f in TYPING_FINGERS
                    if (t_cur - last_by_finger[f]) >= 0.15
                    and not any(
                        pf == f and abs(t_cur - pt) < 0.16
                        for pt, pf, _ in pinned[hand]
                    )
                ]
                if not candidates:
                    candidates = ["middle" if hand == "L" else "ring"]
                weights = [TYPING_FINGER_PROBS[TYPING_FINGERS.index(c)] for c in candidates]
                finger = rng.choices(candidates, weights=weights, k=1)[0]
                amp = rng.uniform(0.42, 0.54)
                events.append({"t": round(t_cur, 4), "hand": hand, "finger": finger, "amp": amp})
                last_by_finger[finger] = t_cur
                t_cur += rng.uniform(0.140, 0.170)

    events.sort(key=lambda e: (e["t"], e["hand"]))
    return events


def _typing_stroke_envelope(dt: float, press_sec: float = TYPING_PRESS_SEC, release_sec: float = TYPING_RELEASE_SEC) -> float:
    if dt < 0.0 or dt >= (press_sec + release_sec):
        return 0.0
    if dt <= press_sec:
        u = dt / press_sec
        return u * u * (3.0 - 2.0 * u)
    u = (dt - press_sec) / release_sec
    return 1.0 - u * u * (3.0 - 2.0 * u)


def eval_typing_keystrokes(
    schedule: Sequence[Dict[str, Any]],
    t: float,
    duration: float,
    hand: str,
) -> Dict[str, float]:
    curls = dict(TYPING_BASE_CURL)
    dur = max(1e-5, float(duration))
    for ev in schedule:
        if ev["hand"] != hand:
            continue
        dt = (t - float(ev["t"])) % dur
        env = _typing_stroke_envelope(dt)
        if env > 0.0:
            fg = ev["finger"]
            curls[fg] = max(curls[fg], TYPING_BASE_CURL[fg] + float(ev["amp"]) * env)
    return curls


def get_typing_hit_windows(
    duration: float = 4.0,
    seed: str = "Seated_Typing_CAD",
) -> Dict[str, List[Tuple[float, float]]]:
    """
    Returns per-bone hit intervals [t_hit - pad, t_hit + 0.11 + pad] exclusively
    for the specific finger bones actively executing press/release keystrokes.
    """
    schedule = build_typing_keystroke_schedule(duration=duration, seed=seed)
    pad = 0.036  # covers 30fps central-difference stencil (0.0333s) around press/release
    out: Dict[str, List[Tuple[float, float]]] = {}
    for ev in schedule:
        hand = ev["hand"]
        fg_cap = ev["finger"].capitalize()
        t0 = float(ev["t"]) - pad
        t1 = float(ev["t"]) + TYPING_PRESS_SEC + TYPING_RELEASE_SEC + pad
        for seg in (1, 2, 3):
            bn = f"J_Bip_{hand}_{fg_cap}{seg}"
            out.setdefault(bn, []).append((t0, t1))
    return out


# ---------------------------------------------------------------------------
# Dynamic Elbow Pole Trajectory Solver
# ---------------------------------------------------------------------------

def compute_dynamic_elbow_pole(
    shoulder_u: Vector,
    wrist_u: Vector,
    is_right: bool,
    body_yaw_deg: float = 0.0,
    flare: float = 0.34,
    back_bias: float = 0.22,
    drop_bias: float = 0.26,
) -> Vector:
    """
    Computes a natural anatomical elbow pole target in Unity world space that tracks
    shoulder-to-wrist elevation, cross-body reach, and torso rotation so elbows trace
    organic 3D arcs without flat 90-degree robotic hinges or ribcage clipping.
    """
    sign = 1.0 if is_right else -1.0
    rel_local = rot_y_unity(wrist_u - shoulder_u, -body_yaw_deg)

    # 0 when arm is down near waist/desk, 1 when raised above shoulder
    high_factor = clamp01((rel_local.y + 0.16) / 0.44)
    # 0 when arm is outward, 1 when hand crosses toward chest/centerline
    cross_factor = clamp01((-rel_local.x * sign + 0.04) / 0.28)
    # Slight forward swing when arm reaches far forward
    fwd_factor = clamp01((rel_local.z - 0.14) / 0.25)

    out_x = sign * (flare + 0.11 * high_factor - 0.06 * cross_factor)
    down_y = -(drop_bias * (1.0 - 0.32 * high_factor) + 0.05 * cross_factor)
    back_z = -(back_bias * (1.0 - 0.60 * cross_factor) * (1.0 - 0.40 * high_factor) + 0.04 * (1.0 - fwd_factor))

    mid_u = shoulder_u.lerp(wrist_u, 0.5)
    return mid_u + rot_y_unity(Vector((out_x, down_y, back_z)), body_yaw_deg)


# ---------------------------------------------------------------------------
# World-Space Stance-Foot Locking Solver
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class FootPhase:
    t0: float
    t1: float
    kind: str  # "stance" or "swing"
    xz_start: Tuple[float, float]
    xz_end: Tuple[float, float]
    yaw_start: float = 0.0
    yaw_end: float = 0.0
    lift_height: float = 0.0
    toe_pitch_peak: float = 0.0
    heel_lift_peak: float = 0.0
    peak_u: float = 0.46


def solve_grounded_footstep(
    phases: Sequence[FootPhase],
    t: float,
    duration: float,
    rest_ankle_y: float,
    is_loop: bool = True,
) -> Tuple[Vector, float, float, bool]:
    """
    Evaluates world-space footstep schedule with exact stance-foot locking:
      - Stance phases hold world (x, z) rigidly fixed (0.0mm foot sliding!) and keep
        ankle Y >= rest_ankle_y.
      - Swing phases interpolate XZ with quintic ease (zero lift-off/landing velocity)
        and smooth heel-off / toe-down lift arcs.

    Returns: (ankle_pos_u, foot_yaw_deg, toe_pitch_deg, is_stance)
    """
    if not phases:
        raise ValueError("solve_grounded_footstep requires at least one FootPhase.")

    tw = (t % duration) if (is_loop and duration > 1e-6) else max(0.0, min(duration, t))

    active = phases[-1]
    for ph in phases:
        if ph.t0 <= tw <= ph.t1 + 1e-7:
            active = ph
            break

    span = max(1e-6, active.t1 - active.t0)
    u = clamp01((tw - active.t0) / span)

    if active.kind == "stance":
        # Strictly lock world XZ (zero skating!)
        x = active.xz_start[0]
        z = active.xz_start[1]
        yaw = active.yaw_start + (active.yaw_end - active.yaw_start) * quintic(u)
        heel_lift = max(0.0, active.heel_lift_peak * math.sin(math.pi * u))
        toe_pitch = active.toe_pitch_peak * math.sin(math.pi * u)
        return Vector((x, rest_ankle_y + heel_lift, z)), yaw, toe_pitch, True

    # Swing phase: quintic horizontal travel + skewed smooth lift bell
    s = quintic(u)
    x = active.xz_start[0] + (active.xz_end[0] - active.xz_start[0]) * s
    z = active.xz_start[1] + (active.xz_end[1] - active.xz_start[1]) * s
    yaw = active.yaw_start + (active.yaw_end - active.yaw_start) * s

    # Skewed C1-smooth bell peaking at peak_u (sin^2 gives 0 lift/land velocity and finite curvature)
    if u <= active.peak_u:
        u_bell = 0.5 * (u / max(1e-4, active.peak_u))
    else:
        u_bell = 0.5 + 0.5 * ((u - active.peak_u) / max(1e-4, 1.0 - active.peak_u))
    s_bell = math.sin(math.pi * clamp01(u_bell))
    lift_bell = s_bell * s_bell
    y = rest_ankle_y + max(0.0, active.lift_height * lift_bell)
    toe_pitch = active.toe_pitch_peak * (max(0.0, math.sin(math.pi * u)) ** 1.6)
    return Vector((x, y, z)), yaw, toe_pitch, False


# ---------------------------------------------------------------------------
# Hand Pose Library & Quaternion SLERP (1B.4)
# ---------------------------------------------------------------------------

HAND_POSES_PATH = Path(__file__).resolve().parent / "clip_specs" / "hand_poses.json"
_HAND_POSES_CACHE: Optional[Dict[str, Quaternion]] = None


def _hand_frame_quat(palm_normal_u: Vector, finger_dir_u: Vector) -> Quaternion:
    """Builds an orthonormal hand orientation quaternion in Unity space from (palm, finger)."""
    f = finger_dir_u.normalized()
    if f.length < 1e-6:
        f = Vector((0.0, 1.0, 0.0))
    back = -palm_normal_u
    b_proj = back - f * back.dot(f)
    if b_proj.length < 1e-5:
        fallback = Vector((0.0, 0.0, 1.0)) if abs(f.z) < 0.9 else Vector((1.0, 0.0, 0.0))
        b_proj = fallback - f * fallback.dot(f)
    b = b_proj.normalized()
    return build_bone_frame_from_yz(f, b).to_quaternion().normalized()


def _quat_to_hand_frame(q: Quaternion) -> Tuple[Vector, Vector]:
    m = q.normalized().to_matrix()
    finger_u = m.col[1].normalized()
    palm_u = (-m.col[2]).normalized()
    return palm_u, finger_u


def load_hand_poses(path: Path = HAND_POSES_PATH, force_reload: bool = False) -> Dict[str, Quaternion]:
    global _HAND_POSES_CACHE
    if _HAND_POSES_CACHE is not None and not force_reload and path == HAND_POSES_PATH:
        return _HAND_POSES_CACHE
    raw = json.loads(path.read_text(encoding="utf-8"))
    poses: Dict[str, Quaternion] = {}
    for name, entry in raw.items():
        if "quat_wxyz" in entry:
            qw, qx, qy, qz = entry["quat_wxyz"]
            poses[name] = Quaternion((float(qw), float(qx), float(qy), float(qz))).normalized()
        else:
            poses[name] = _hand_frame_quat(Vector(entry["palm_u"]), Vector(entry["finger_u"]))
    if path == HAND_POSES_PATH:
        _HAND_POSES_CACHE = poses
    return poses


def eval_hand_pose(
    pose_a: str,
    pose_b: Optional[str] = None,
    blend: float = 0.0,
    pose_c: Optional[str] = None,
    blend_c: float = 0.0,
) -> Tuple[Vector, Vector]:
    """
    Evaluates a named hand pose (or shortest-arc quaternion SLERP blend between poses)
    from `scripts/clip_specs/hand_poses.json`, returning `(palm_normal_u, finger_dir_u)`.
    """
    poses = load_hand_poses()
    qa = poses[pose_a]
    q = qa
    if pose_b is not None:
        qb = poses[pose_b]
        if q.dot(qb) < 0.0:
            qb = -qb
        q = q.slerp(qb, clamp01(blend))
    if pose_c is not None and blend_c > 1e-6:
        qc = poses[pose_c]
        if q.dot(qc) < 0.0:
            qc = -qc
        q = q.slerp(qc, clamp01(blend_c))
    return _quat_to_hand_frame(q)


# ---------------------------------------------------------------------------
# Cascading 30-Finger Ripple Choreography
# ---------------------------------------------------------------------------

# (thumb, index, middle, ring, little, thumb_opp, splay)
FINGER_PRESETS: Dict[str, Tuple[float, float, float, float, float, float, float]] = {
    "relaxed": (0.16, 0.20, 0.28, 0.36, 0.44, 0.18, 0.030),
    "desk_rest": (0.13, 0.16, 0.20, 0.25, 0.30, 0.15, 0.025),
    "idol_open": (0.10, 0.09, 0.13, 0.20, 0.26, 0.20, 0.072),
    "wave_soft": (0.12, 0.11, 0.15, 0.22, 0.29, 0.18, 0.068),
    "peace": (0.64, 0.04, 0.06, 0.94, 0.98, 0.38, 0.115),
    "delicate_point": (0.44, 0.07, 0.48, 0.62, 0.70, 0.30, 0.042),
    "tea_pinch": (0.44, 0.64, 0.66, 0.58, 0.30, 0.38, 0.038),
    "heart_curl": (0.24, 0.30, 0.40, 0.52, 0.60, 0.22, 0.035),
    "stretch_cup": (0.40, 0.54, 0.60, 0.66, 0.70, 0.34, 0.055),
    "skirt_poise": (0.18, 0.22, 0.32, 0.44, 0.52, 0.20, 0.045),
}


def _thumb_bend_axes_local(arm, is_right: bool, seg_name: str) -> Tuple[Vector, Vector]:
    """
    Determines the VRM thumb's own curl bend axis and opposition axis from the rest
    bone matrices (`J_Bip_{side}_Hand` and `J_Bip_{side}_Thumb{seg}`) instead of assuming shared local X.
    """
    side = "R" if is_right else "L"
    b_hand = arm.data.bones.get(f"J_Bip_{side}_Hand")
    b_thumb = arm.data.bones.get(seg_name)
    if b_hand is None or b_thumb is None:
        return Vector((-1.0, 0.0, 0.0)), Vector((0.0, 0.0, -1.0 if is_right else 1.0))

    h_mat3 = b_hand.matrix_local.to_3x3()
    t_mat3 = b_thumb.matrix_local.to_3x3()

    t_dir_b = t_mat3.col[1].normalized()
    hand_x = h_mat3.col[0].normalized()
    palm_b = (-h_mat3.col[2]).normalized()

    # Thumb lies on +hand_x or -hand_x side of the hand; opposite edge is pinky side
    thumb_side_sign = 1.0 if t_dir_b.dot(hand_x) >= 0.0 else -1.0
    pinky_edge_b = (-thumb_side_sign) * hand_x
    curl_target_b = (palm_b * 0.55 + pinky_edge_b * 0.835).normalized()

    bend_axis_b = t_dir_b.cross(curl_target_b)
    if bend_axis_b.length < 1e-5:
        return Vector((-1.0, 0.0, 0.0)), Vector((0.0, 0.0, -1.0 if is_right else 1.0))
    bend_axis_b.normalize()

    t_inv = t_mat3.inverted()
    bend_local = (t_inv @ bend_axis_b).normalized()
    opp_axis_b = t_dir_b.cross(pinky_edge_b).normalized()
    opp_local = (t_inv @ opp_axis_b).normalized()
    return bend_local, opp_local


def set_finger_curls_raw(
    arm,
    is_right: bool,
    thumb_curl: float,
    index_curl: float,
    middle_curl: float,
    ring_curl: float,
    little_curl: float,
    thumb_opp: float = 0.20,
    splay: float = 0.03,
    peace_v_split: float = 0.0,
    finger_splays: Optional[Tuple[float, float, float, float]] = None,
):
    side = "R" if is_right else "L"

    t_specs = [
        (f"J_Bip_{side}_Thumb1", thumb_curl * 0.45, thumb_opp),
        (f"J_Bip_{side}_Thumb2", thumb_curl * 0.65, 0.0),
        (f"J_Bip_{side}_Thumb3", thumb_curl * 0.75, 0.0),
    ]
    for bname, curl_ang, opp_ang in t_specs:
        pb = arm.pose.bones.get(bname)
        if pb:
            bend_axis, opp_axis = _thumb_bend_axes_local(arm, is_right, bname)
            q_curl = Quaternion(bend_axis, curl_ang)
            if abs(opp_ang) > 1e-6:
                q_opp = Quaternion(opp_axis, opp_ang)
                pb.rotation_quaternion = (q_opp @ q_curl).normalized()
            else:
                pb.rotation_quaternion = q_curl.normalized()

    if finger_splays is not None and len(finger_splays) == 4:
        s_idx, s_mid, s_rng, s_lit = (float(v) for v in finger_splays)
        if is_right:
            s_idx, s_mid, s_rng, s_lit = -s_idx, -s_mid, -s_rng, -s_lit
    else:
        s_idx = -splay - peace_v_split * 0.09
        s_mid = peace_v_split * 0.09
        s_rng = splay * 0.75
        s_lit = splay * 1.45

    fingers = [
        ("Index", index_curl, s_idx),
        ("Middle", middle_curl, s_mid),
        ("Ring", ring_curl, s_rng),
        ("Little", little_curl, s_lit),
    ]
    for fname, curl, z_sp in fingers:
        for seg, mult in (("1", 0.55), ("2", 0.75), ("3", 0.52)):
            pb = arm.pose.bones.get(f"J_Bip_{side}_{fname}{seg}")
            if pb:
                rz = z_sp if seg == "1" else 0.0
                pb.rotation_quaternion = Euler((-curl * mult, 0.0, rz), "XYZ").to_quaternion()


def set_cascading_finger_curls(
    arm,
    is_right: bool,
    preset: str = "relaxed",
    ripple_phase: float = 0.0,
    ripple_amp: float = 0.0,
    preset_b: Optional[str] = None,
    blend_b: float = 0.0,
    preset_c: Optional[str] = None,
    blend_c: float = 0.0,
    curl_scale: float = 1.0,
    splay_override: Optional[float] = None,
):
    """
    Drives all 15 finger bones on one hand with named HSR/ZZZ presets, smooth 2-way or 3-way
    preset blending, and wave-delayed index -> middle -> ring -> pinky cascading ripple.
    """
    a = FINGER_PRESETS.get(preset, FINGER_PRESETS["relaxed"])
    b = FINGER_PRESETS.get(preset_b, a) if preset_b else a
    w = clamp01(blend_b)
    vals = [a[i] + (b[i] - a[i]) * w for i in range(7)]

    wc = 0.0
    if preset_c is not None:
        c = FINGER_PRESETS.get(preset_c, a)
        wc = clamp01(blend_c)
        vals = [vals[i] + (c[i] - vals[i]) * wc for i in range(7)]

    thumb, idx, mid, rng, lit, thumb_opp, splay = vals

    if abs(ripple_amp) > 1e-6:
        idx += ripple_amp * math.sin(ripple_phase)
        mid += ripple_amp * math.sin(ripple_phase - 0.55)
        rng += ripple_amp * math.sin(ripple_phase - 1.10)
        lit += ripple_amp * math.sin(ripple_phase - 1.65)
        thumb += ripple_amp * 0.45 * math.sin(ripple_phase + 0.35)

    thumb = max(0.0, min(1.25, thumb * curl_scale))
    idx = max(0.0, min(1.25, idx * curl_scale))
    mid = max(0.0, min(1.25, mid * curl_scale))
    rng = max(0.0, min(1.25, rng * curl_scale))
    lit = max(0.0, min(1.25, lit * curl_scale))
    if splay_override is not None:
        splay = splay_override

    peace_ab = (1.0 - w if preset == "peace" else 0.0) + (w if preset_b == "peace" else 0.0)
    peace_w = peace_ab * (1.0 - wc) + (wc if preset_c == "peace" else 0.0)
    set_finger_curls_raw(
        arm,
        is_right=is_right,
        thumb_curl=thumb,
        index_curl=idx,
        middle_curl=mid,
        ring_curl=rng,
        little_curl=lit,
        thumb_opp=thumb_opp,
        splay=splay,
        peace_v_split=clamp01(peace_w),
    )


# ---------------------------------------------------------------------------
# Shared Export Bone List, Scene Utilities, Spec Loader & Bake Pipeline
# ---------------------------------------------------------------------------

EXPORT_BONES: List[str] = [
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
]

CLIP_SPECS_DIR = Path(__file__).resolve().parent / "clip_specs"


def _sync_view_layer(arm=None) -> None:
    if HAS_BLENDER:
        bpy.context.view_layer.update()
    elif arm is not None and hasattr(arm, "update_fk"):
        arm.update_fk()


def clear_scene() -> None:
    if not HAS_BLENDER:
        return
    addon_utils.enable("bl_ext.blender_org.vrm", default_set=True)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        if m.users == 0:
            bpy.data.meshes.remove(m)
    for mat in list(bpy.data.materials):
        if mat.users == 0:
            bpy.data.materials.remove(mat)
    for arm in list(bpy.data.armatures):
        if arm.users == 0:
            bpy.data.armatures.remove(arm)
    for act in list(bpy.data.actions):
        bpy.data.actions.remove(act)


def seg_time(
    t: float,
    seg_idx: int,
    duration: float,
    is_loop: bool = True,
    lag_sec: float = 0.068,
) -> float:
    """Applies per-segment spinal phase-lag (hips=0 -> spine=1 -> chest=2 -> upperChest=3 -> neck=4 -> head=5)."""
    shifted = t - seg_idx * lag_sec
    if is_loop:
        return shifted % max(duration, 1e-5)
    return max(0.0, min(duration, shifted))


def resolve_time(val: Any, bpm: float = 120.0) -> float:
    """Resolves a keyframe time specified either in seconds (float/int) or beats ({'beat': x})."""
    if isinstance(val, dict):
        if "beat" in val:
            return float(val["beat"]) * (60.0 / float(bpm))
        if "sec" in val:
            return float(val["sec"])
        raise ValueError(f"Unsupported time spec dict: {val}")
    return float(val)


def _resolve_vec3_spec(val: Any) -> Tuple[float, float, float]:
    if isinstance(val, dict) and "ref" in val:
        ref_name = val["ref"]
        if ref_name not in dc.PROP_CONSTANTS:
            raise KeyError(f"Unknown prop constant reference '{ref_name}' in clip spec.")
        base = dc.PROP_CONSTANTS[ref_name]
        off = val.get("offset", (0.0, 0.0, 0.0))
        return (
            float(base[0]) + float(off[0]),
            float(base[1]) + float(off[1]),
            float(base[2]) + float(off[2]),
        )
    return (float(val[0]), float(val[1]), float(val[2]))


def load_clip_spec(
    clip_name_or_path: str | Path,
    specs_dir: Path = CLIP_SPECS_DIR,
) -> Dict[str, Any]:
    """
    Loads a clip JSON specification from `scripts/clip_specs/<clip>.json`, resolving beat times,
    prop coordinate references, ScalarTrack/Vec3Track/AngleTrack instances, and FootPhase schedules.
    """
    p = Path(clip_name_or_path)
    if not p.suffix:
        p = specs_dir / f"{clip_name_or_path}.json"
    elif not p.is_absolute():
        p = specs_dir / p
    raw = json.loads(p.read_text(encoding="utf-8"))

    bpm = float(raw.get("bpm", 120.0))
    duration = resolve_time(raw["duration"], bpm)
    is_loop = bool(raw.get("loop", True))
    fps = float(raw.get("fps", 30.0))
    lag_sec = float(raw.get("lag_sec", 0.068))

    tracks: Dict[str, Any] = {}
    for tname, tdef in raw.get("tracks", {}).items():
        ttype = tdef["type"]
        t_loop = bool(tdef.get("loop", is_loop))
        t_dur = resolve_time(tdef["duration"], bpm) if "duration" in tdef else duration
        raw_keys = tdef["keys"]

        if ttype == "scalar":
            tuples = []
            for k in raw_keys:
                kt = resolve_time(k["t"], bpm)
                kv = float(k["v"])
                mode = k.get("mode", "auto")
                tcb = (float(k.get("tension", 0.0)), float(k.get("continuity", 0.0)), float(k.get("bias", 0.0)))
                tuples.append((kt, kv, mode, tcb))
            tracks[tname] = ScalarTrack(tuples, loop=t_loop, duration=t_dur)
        elif ttype == "vec3":
            tuples = []
            for k in raw_keys:
                kt = resolve_time(k["t"], bpm)
                kv = _resolve_vec3_spec(k["v"])
                mode = k.get("mode", "auto")
                arc = k.get("arc")
                arc_t = (float(arc[0]), float(arc[1]), float(arc[2])) if arc is not None else None
                tcb = (float(k.get("tension", 0.0)), float(k.get("continuity", 0.0)), float(k.get("bias", 0.0)))
                tuples.append((kt, kv, mode, arc_t, tcb))
            tracks[tname] = Vec3Track(tuples, loop=t_loop, duration=t_dur)
        elif ttype == "angle":
            tuples = []
            for k in raw_keys:
                kt = resolve_time(k["t"], bpm)
                kv = float(k["v"])
                mode = k.get("mode", "auto")
                tcb = (float(k.get("tension", 0.0)), float(k.get("continuity", 0.0)), float(k.get("bias", 0.0)))
                tuples.append((kt, kv, mode, tcb))
            wrap_deg = float(tdef.get("wrap_turn_deg", 0.0))
            tracks[tname] = AngleTrack(tuples, loop=t_loop, duration=t_dur, wrap_turn_deg=wrap_deg)
        else:
            raise ValueError(f"Unknown track type '{ttype}' in {p}")

    foot_phases: Dict[str, List[FootPhase]] = {}
    for side, plist in raw.get("foot_phases", {}).items():
        foot_phases[side] = [
            FootPhase(
                t0=resolve_time(ph["t0"], bpm),
                t1=resolve_time(ph["t1"], bpm),
                kind=str(ph["kind"]),
                xz_start=(float(ph["xz_start"][0]), float(ph["xz_start"][1])),
                xz_end=(float(ph["xz_end"][0]), float(ph["xz_end"][1])),
                yaw_start=float(ph.get("yaw_start", 0.0)),
                yaw_end=float(ph.get("yaw_end", 0.0)),
                lift_height=float(ph.get("lift_height", 0.0)),
                toe_pitch_peak=float(ph.get("toe_pitch_peak", 0.0)),
                heel_lift_peak=float(ph.get("heel_lift_peak", 0.0)),
                peak_u=float(ph.get("peak_u", 0.46)),
            )
            for ph in plist
        ]

    constants: Dict[str, Any] = {}
    for ck, cv in raw.get("constants", {}).items():
        if isinstance(cv, (list, dict)):
            constants[ck] = Vector(_resolve_vec3_spec(cv))
        else:
            constants[ck] = cv

    contact_windows: Dict[str, List[Tuple[float, float]]] = {}
    for bn, ivs in raw.get("contact_windows", {}).items():
        contact_windows[bn] = [
            (resolve_time(iv[0], bpm), resolve_time(iv[1], bpm))
            for iv in ivs
        ]

    return {
        "name": str(raw.get("name", p.stem)),
        "duration": duration,
        "bpm": bpm,
        "loop": is_loop,
        "fps": fps,
        "lag_sec": lag_sec,
        "bone_lag_gain": raw.get("bone_lag_gain", {}),
        "finger_presets": raw.get("finger_presets", {}),
        "tracks": tracks,
        "foot_phases": foot_phases,
        "constants": constants,
        "contact_windows": contact_windows,
        "secondary_params": raw.get("secondary_params", None),
        "showcase_t": resolve_time(raw["showcase_t"], bpm) if "showcase_t" in raw else None,
        "raw": raw,
    }


def bake_clips(
    registry: Dict[str, Dict[str, Any]],
    vrm_path: Path,
    out_paths: Sequence[Path],
    metrics_path: Optional[Path] = None,
    fps: float = 30.0,
    min_frames: int = 12,
    export_bones: Sequence[str] = EXPORT_BONES,
) -> Dict[str, Any]:
    """
    Shared Blender VRM import, hips disconnect, clip baking, metrics capture, and single-export-then-copy
    GLB writer used by both author_mellow_animations.py and author_dance_animations.py.
    """
    if not HAS_BLENDER:
        raise RuntimeError("bake_clips requires Blender bpy environment.")

    clear_scene()
    bpy.ops.import_scene.vrm(filepath=str(vrm_path))
    arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")

    for o in list(bpy.data.objects):
        if o != arm:
            bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        bpy.data.meshes.remove(m)

    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    hips_eb = arm.data.edit_bones.get("J_Bip_C_Hips")
    if hips_eb is not None:
        hips_eb.use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")

    arm.animation_data_create()
    bpy.context.scene.render.fps = int(fps)

    metrics: Dict[str, Any] = {}

    for clip_name, entry in registry.items():
        spec = entry.get("spec")
        duration = float(entry["duration"]) if "duration" in entry else float(spec["duration"])
        is_loop = bool(entry["is_loop"]) if "is_loop" in entry else bool(spec["loop"])
        eval_fn: Callable = entry["eval"]
        on_frame_fn: Optional[Callable] = entry.get("on_frame")
        post_clip_fn: Optional[Callable] = entry.get("post_clip")
        clip_min_frames = int(entry.get("min_frames", min_frames))

        action = bpy.data.actions.new(name=clip_name)
        arm.animation_data.action = action
        frame_count = max(clip_min_frames, round(duration * fps) + 1)
        prev_quats: Dict[str, Quaternion] = {}
        clip_state: Dict[str, Any] = {}
        reset_ik_state()

        saved_hips_locs: List[Vector] = []
        saved_local_quats: List[Dict[str, Quaternion]] = []
        char_frames: List[Dict[str, Quaternion]] = []

        for k in range(frame_count):
            t = 0.0 if (is_loop and k == frame_count - 1) else (k * duration / (frame_count - 1))
            frame_num = k + 1
            bpy.context.scene.frame_set(frame_num)
            reset_pose(arm)
            eval_fn(arm, t, duration, spec)
            _sync_view_layer(arm)
            pb_hips = arm.pose.bones.get("J_Bip_C_Hips")
            saved_hips_locs.append(pb_hips.location.copy() if pb_hips is not None else Vector((0.0, 0.0, 0.0)))
            saved_local_quats.append({
                bn: arm.pose.bones[bn].rotation_quaternion.copy()
                for bn in export_bones if bn in arm.pose.bones
            })
            char_frames.append({
                bn: arm.pose.bones[bn].matrix.to_3x3().to_quaternion().normalized()
                for bn in SECONDARY_BONE_ORDER if bn in arm.pose.bones
            })

        sec_params = dict(DEFAULT_SECONDARY_PARAMS)
        if spec and spec.get("secondary_params"):
            sec_params.update(spec["secondary_params"])
        sec_mask = (
            build_contact_mask(
                frame_count, duration, spec.get("contact_windows"), blend_sec=0.1, is_loop=is_loop
            )
            if spec else {}
        )
        char_frames = apply_secondary_motion(
            char_frames, params=sec_params, contact_mask=sec_mask, loop=is_loop, fps=fps
        )
        char_frames = apply_loop_periodic_micro_noise(
            char_frames,
            clip_name,
            duration,
            fps=fps,
            disabled=(clip_name == "Desk_HeadRest_ASMR_Loop"),
        )

        for k in range(frame_count):
            t = 0.0 if (is_loop and k == frame_count - 1) else (k * duration / (frame_count - 1))
            frame_num = k + 1
            bpy.context.scene.frame_set(frame_num)
            reset_pose(arm)
            pb_hips = arm.pose.bones.get("J_Bip_C_Hips")
            if pb_hips is not None:
                pb_hips.location = saved_hips_locs[k]
            for bn, lq in saved_local_quats[k].items():
                pb = arm.pose.bones.get(bn)
                if pb is not None:
                    pb.rotation_quaternion = lq
            _sync_view_layer(arm)
            for bn in SECONDARY_BONE_ORDER:
                if bn in char_frames[k]:
                    set_pose_bone_world_rot(arm, bn, char_frames[k][bn].to_matrix())
                    _sync_view_layer(arm)
            keyframe_pose_with_continuity(arm, export_bones, frame_num, prev_quats)
            if on_frame_fn is not None:
                on_frame_fn(arm, k, t, frame_count, spec, clip_state)

        track = arm.animation_data.nla_tracks.new()
        track.name = clip_name
        strip = track.strips.new(clip_name, 1, action)
        strip.name = clip_name

        if post_clip_fn is not None:
            clip_metric = post_clip_fn(arm, clip_name, duration, spec, frame_count, clip_state)
            if clip_metric is not None:
                metrics[clip_name] = clip_metric

    arm.animation_data.action = None

    if metrics_path is not None:
        metrics_path.parent.mkdir(parents=True, exist_ok=True)
        metrics_path.write_text(json.dumps(metrics, indent=2), encoding="utf-8")

    primary_out = Path(out_paths[0])
    primary_out.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(
        filepath=str(primary_out),
        export_format="GLB",
        export_yup=True,
        export_animations=True,
        export_animation_mode="NLA_TRACKS",
        export_nla_strips_merged_animation_name="Animation",
        export_force_sampling=True,
        export_bake_animation=True,
    )
    for out_path in out_paths[1:]:
        p = Path(out_path)
        p.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(primary_out, p)

    return metrics


# ---------------------------------------------------------------------------
# Shared Blender Humanoid Rig, Analytic 2-Bone IK & Shortest-Arc Baking
# ---------------------------------------------------------------------------

def reset_pose(arm):
    for pb in arm.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.location = Vector((0.0, 0.0, 0.0))
        pb.rotation_quaternion = Quaternion((1.0, 0.0, 0.0, 0.0))
        pb.scale = Vector((1.0, 1.0, 1.0))
    _sync_view_layer(arm)


def set_pose_bone_world_rot(arm, bone_name: str, desired_world_rot3: Matrix):
    pb = arm.pose.bones.get(bone_name)
    if pb is None:
        return
    bone = arm.data.bones[bone_name]
    if pb.parent is not None:
        parent_mat3 = pb.parent.matrix.to_3x3()
        rest_rel3 = (bone.parent.matrix_local.inverted() @ bone.matrix_local).to_3x3()
        no_basis_rot3 = parent_mat3 @ rest_rel3
    else:
        no_basis_rot3 = bone.matrix_local.to_3x3()
    pb.rotation_quaternion = (no_basis_rot3.inverted() @ desired_world_rot3).to_quaternion()


def apply_char_euler(
    arm,
    bone_name: str,
    pitch_u_deg: float,
    yaw_u_deg: float,
    roll_u_deg: float,
    yaw_world_outer: bool = False,
    facing_yaw_deg: float = 0.0,
):
    """Applies Unity-character-space Euler rotation (pitch +X_u, yaw +Y_u, roll +Z_u) on top of bone's rest orientation."""
    pb = arm.pose.bones.get(bone_name)
    if pb is None:
        return
    bone = arm.data.bones[bone_name]
    q_y = Quaternion(Vector((0.0, 0.0, 1.0)), -math.radians(yaw_u_deg))
    q_x = Quaternion(Vector((-1.0, 0.0, 0.0)), -math.radians(pitch_u_deg))
    q_z = Quaternion(Vector((0.0, -1.0, 0.0)), -math.radians(roll_u_deg))
    # Default q_z @ q_x @ q_y matches Blender Euler(..., 'YXZ') to 0.0000 deg;
    # yaw_world_outer=True keeps hips pitch/roll aligned with facing during 360-deg spins.
    q_delta = (q_y @ q_x @ q_z) if yaw_world_outer else (q_z @ q_x @ q_y)
    if abs(facing_yaw_deg) > 1e-4:
        q_face = Quaternion(Vector((0.0, 0.0, 1.0)), -math.radians(facing_yaw_deg))
        q_delta_world = q_face @ q_delta @ q_face.inverted()
    else:
        q_delta_world = q_delta

    if pb.parent is not None:
        parent_mat3 = pb.parent.matrix.to_3x3()
        rest_rel3 = (bone.parent.matrix_local.inverted() @ bone.matrix_local).to_3x3()
        base_world3 = parent_mat3 @ rest_rel3
    else:
        base_world3 = bone.matrix_local.to_3x3()
    desired = q_delta_world.to_matrix() @ base_world3
    set_pose_bone_world_rot(arm, bone_name, desired)


def set_hips_offset_unity(
    arm,
    offset_u: Vector,
    pitch_deg: float = 0.0,
    yaw_deg: float = 0.0,
    roll_deg: float = 0.0,
    yaw_world_outer: bool = False,
):
    pb = arm.pose.bones["J_Bip_C_Hips"]
    bone = arm.data.bones["J_Bip_C_Hips"]
    off_b = u2b_pos(offset_u)
    pb.location = bone.matrix_local.to_3x3().inverted() @ off_b
    apply_char_euler(arm, "J_Bip_C_Hips", pitch_deg, yaw_deg, roll_deg, yaw_world_outer=yaw_world_outer)


def build_bone_frame_from_yz(y_dir: Vector, z_hint: Vector) -> Matrix:
    y_ax = y_dir.normalized()
    x_ax = y_ax.cross(z_hint)
    if x_ax.length < 1e-5:
        x_ax = y_ax.cross(Vector((0.0, 1.0, 0.0)))
    x_ax.normalize()
    z_ax = x_ax.cross(y_ax).normalized()
    return Matrix((x_ax, y_ax, z_ax)).transposed()


_IK_PREV_STATE: Dict[Tuple[int, str], Dict[str, Vector]] = {}


def reset_ik_state() -> None:
    _IK_PREV_STATE.clear()


def _soft_ik_distance(d_raw: float, l1: float, l2: float, d_min: float) -> float:
    """
    Soft IK distance compression (1B.5): when target distance d exceeds L - s (s = 0.03 * L),
    use d_soft = (L - s) + s * (1 - exp(-(d - (L - s)) / s)) to eliminate near-extension jitter.
    """
    L = l1 + l2
    s = 0.03 * L
    d_start = L - s
    if d_raw > d_start and s > 1e-6:
        d_soft = d_start + s * (1.0 - math.exp(-(d_raw - d_start) / s))
    else:
        d_soft = d_raw
    return max(d_min, min(L - 1e-4, d_soft))


def solve_arm_ik_world(
    arm,
    is_right: bool,
    wrist_target_u: Vector,
    palm_normal_u: Vector,
    finger_dir_u: Vector,
    elbow_pole_u: Optional[Vector] = None,
    shoulder_lift_deg: float = 0.0,
    shoulder_fwd_deg: float = 0.0,
    body_yaw_deg: float = 0.0,
    elbow_flare: float = 0.34,
    elbow_back_bias: float = 0.22,
    elbow_drop_bias: float = 0.26,
):
    side = "R" if is_right else "L"
    sign = 1.0 if is_right else -1.0
    state_key = (id(arm), side)
    prev_state = _IK_PREV_STATE.setdefault(state_key, {})

    # Clavicle lift + subtle protraction/retraction
    apply_char_euler(
        arm,
        f"J_Bip_{side}_Shoulder",
        0.0,
        -sign * shoulder_fwd_deg,
        sign * shoulder_lift_deg,
        facing_yaw_deg=body_yaw_deg,
    )
    _sync_view_layer(arm)

    pb_up = arm.pose.bones[f"J_Bip_{side}_UpperArm"]
    b_up = arm.data.bones[f"J_Bip_{side}_UpperArm"]
    b_lo = arm.data.bones[f"J_Bip_{side}_LowerArm"]
    b_ha = arm.data.bones[f"J_Bip_{side}_Hand"]

    l1 = (b_lo.head_local - b_up.head_local).length
    l2 = (b_ha.head_local - b_lo.head_local).length

    s_pos = pb_up.head.copy()
    if elbow_pole_u is None:
        shoulder_u = b2u_pos(s_pos)
        elbow_pole_u = compute_dynamic_elbow_pole(
            shoulder_u,
            wrist_target_u,
            is_right=is_right,
            body_yaw_deg=body_yaw_deg,
            flare=elbow_flare,
            back_bias=elbow_back_bias,
            drop_bias=elbow_drop_bias,
        )

    t_pos = u2b_pos(wrist_target_u)
    p_pos = u2b_pos(elbow_pole_u)

    st = t_pos - s_pos
    dist = _soft_ik_distance(st.length, l1, l2, abs(l1 - l2) + 0.015)
    u_st = st.normalized() if st.length > 1e-6 else Vector((0.0, -1.0, 0.0))

    pole_proj = (p_pos - s_pos) - u_st * (p_pos - s_pos).dot(u_st)
    if pole_proj.length < 1e-3:
        prev_pole = prev_state.get("u_pole")
        if prev_pole is not None:
            pole_proj = prev_pole - u_st * prev_pole.dot(u_st)
        if pole_proj.length < 1e-4:
            pole_proj = Vector((-sign, 0.4, -0.5)) - u_st * Vector((-sign, 0.4, -0.5)).dot(u_st)
            if pole_proj.length < 1e-4:
                pole_proj = Vector((-sign, 0.4, -0.5))
    u_pole = pole_proj.normalized()
    prev_state["u_pole"] = u_pole.copy()

    cos_a = max(-1.0, min(1.0, (l1 * l1 + dist * dist - l2 * l2) / (2.0 * l1 * dist)))
    sin_a = math.sqrt(max(0.0, 1.0 - cos_a * cos_a))
    e_pos = s_pos + u_st * (l1 * cos_a) + u_pole * (l1 * sin_a)

    d1 = (e_pos - s_pos).normalized()
    d2 = (t_pos - e_pos).normalized()

    palm_b = u2b_dir(palm_normal_u)
    finger_b = u2b_dir(finger_dir_u)
    back_hand_b = -palm_b

    # Prevent upper-arm and forearm roll-hint flips when bone axis is nearly parallel to hint
    up_z_raw = (Vector((0.0, 0.0, 1.0)) * 0.72 - u_pole * 0.28).normalized()
    up_perp = up_z_raw - d1 * up_z_raw.dot(d1)
    prev_up_z = prev_state.get("up_z_hint")
    if up_perp.length < 0.25 and prev_up_z is not None:
        prev_perp = prev_up_z - d1 * prev_up_z.dot(d1)
        if prev_perp.length >= 1e-4:
            blend_prev = smooth_step_range(0.25 - up_perp.length, 0.0, 0.19)
            if up_perp.length >= 1e-4:
                up_n = up_perp.normalized()
                prev_n = prev_perp.normalized()
                if up_n.dot(prev_n) < 0.0:
                    up_n = -up_n
                up_z_hint = up_n.lerp(prev_n, blend_prev).normalized()
            else:
                up_z_hint = prev_perp.normalized()
        else:
            up_z_hint = up_z_raw
    else:
        up_z_hint = up_z_raw
    up_rot3 = build_bone_frame_from_yz(d1, up_z_hint)
    prev_state["up_z_hint"] = up_rot3.col[2].copy()
    set_pose_bone_world_rot(arm, f"J_Bip_{side}_UpperArm", up_rot3)
    _sync_view_layer(arm)

    lo_z_raw = (up_rot3.col[2] * 0.35 + back_hand_b * 0.65).normalized()
    lo_perp = lo_z_raw - d2 * lo_z_raw.dot(d2)
    prev_lo_z = prev_state.get("lo_z_hint")
    if lo_perp.length < 0.22 and prev_lo_z is not None:
        prev_lo_perp = prev_lo_z - d2 * prev_lo_z.dot(d2)
        if prev_lo_perp.length >= 1e-4:
            blend_lo = smooth_step_range(0.22 - lo_perp.length, 0.0, 0.16)
            if lo_perp.length >= 1e-4:
                lo_n = lo_perp.normalized()
                prev_lo_n = prev_lo_perp.normalized()
                if lo_n.dot(prev_lo_n) < 0.0:
                    lo_n = -lo_n
                lo_z_hint = lo_n.lerp(prev_lo_n, blend_lo).normalized()
            else:
                lo_z_hint = prev_lo_perp.normalized()
        else:
            lo_z_hint = lo_z_raw
    else:
        lo_z_hint = lo_z_raw
    lo_rot3 = build_bone_frame_from_yz(d2, lo_z_hint)
    prev_state["lo_z_hint"] = lo_rot3.col[2].copy()
    set_pose_bone_world_rot(arm, f"J_Bip_{side}_LowerArm", lo_rot3)
    _sync_view_layer(arm)

    ha_rot3 = build_bone_frame_from_yz(finger_b, back_hand_b)
    set_pose_bone_world_rot(arm, f"J_Bip_{side}_Hand", ha_rot3)
    _sync_view_layer(arm)


def solve_leg_ik_world(
    arm,
    is_right: bool,
    ankle_target_u: Vector,
    foot_forward_u: Vector,
    knee_pole_u: Vector,
    rest_ankle_y: float = 0.1363,
    toe_pitch_deg: float = 0.0,
):
    """Analytic 2-bone leg IK with Soft IK keeping standing/stepping boots cleanly grounded >= rest_ankle_y."""
    side = "R" if is_right else "L"
    sign = 1.0 if is_right else -1.0

    pb_up = arm.pose.bones[f"J_Bip_{side}_UpperLeg"]
    b_up = arm.data.bones[f"J_Bip_{side}_UpperLeg"]
    b_lo = arm.data.bones[f"J_Bip_{side}_LowerLeg"]
    b_ft = arm.data.bones[f"J_Bip_{side}_Foot"]

    l1 = (b_lo.head_local - b_up.head_local).length
    l2 = (b_ft.head_local - b_lo.head_local).length

    clamped_u = Vector((ankle_target_u.x, max(rest_ankle_y, ankle_target_u.y), ankle_target_u.z))
    s_pos = pb_up.head.copy()
    t_pos = u2b_pos(clamped_u)
    p_pos = u2b_pos(knee_pole_u)

    st = t_pos - s_pos
    dist = _soft_ik_distance(st.length, l1, l2, abs(l1 - l2) + 0.02)
    u_st = st.normalized() if st.length > 1e-6 else Vector((0.0, 0.0, -1.0))

    pole_proj = (p_pos - s_pos) - u_st * (p_pos - s_pos).dot(u_st)
    if pole_proj.length < 1e-5:
        pole_proj = Vector((-sign * 0.1, -1.0, 0.0))
    u_pole = pole_proj.normalized()

    cos_a = max(-1.0, min(1.0, (l1 * l1 + dist * dist - l2 * l2) / (2.0 * l1 * dist)))
    sin_a = math.sqrt(max(0.0, 1.0 - cos_a * cos_a))
    k_pos = s_pos + u_st * (l1 * cos_a) + u_pole * (l1 * sin_a)

    d1 = (k_pos - s_pos).normalized()
    d2 = (t_pos - k_pos).normalized()

    up_rot3 = build_bone_frame_from_yz(d1, -u_pole)
    set_pose_bone_world_rot(arm, f"J_Bip_{side}_UpperLeg", up_rot3)
    _sync_view_layer(arm)

    lo_rot3 = build_bone_frame_from_yz(d2, -u_pole)
    set_pose_bone_world_rot(arm, f"J_Bip_{side}_LowerLeg", lo_rot3)
    _sync_view_layer(arm)

    side_u = foot_forward_u.cross(Vector((0.0, 1.0, 0.0)))
    if side_u.length < 1e-4:
        side_u = Vector((1.0, 0.0, 0.0))
    else:
        side_u.normalize()
    foot_up_u = side_u.cross(foot_forward_u).normalized()
    # Apply subtle ankle plantarflexion proportional to toe_pitch_deg when foot is lifted
    pitch_rad = math.radians(max(-12.0, min(28.0, toe_pitch_deg * 0.55)))
    base_dir_u = (foot_forward_u * 0.86 - foot_up_u * 0.50).normalized()
    foot_dir_u = (base_dir_u * math.cos(pitch_rad) - foot_up_u * math.sin(pitch_rad)).normalized()
    foot_b = u2b_dir(foot_dir_u)
    foot_z_hint = -u2b_dir(foot_up_u)
    ft_rot3 = build_bone_frame_from_yz(foot_b, foot_z_hint)
    set_pose_bone_world_rot(arm, f"J_Bip_{side}_Foot", ft_rot3)
    _sync_view_layer(arm)

    if abs(toe_pitch_deg) > 0.05:
        foot_yaw = math.degrees(math.atan2(foot_forward_u.x, foot_forward_u.z))
        apply_char_euler(arm, f"J_Bip_{side}_ToeBase", toe_pitch_deg * 0.45, 0.0, 0.0, facing_yaw_deg=foot_yaw)
        _sync_view_layer(arm)


def keyframe_pose_with_continuity(
    arm,
    export_bones: Sequence[str],
    frame_num: int,
    prev_quats: Dict[str, Quaternion],
):
    """
    Inserts bone keyframes while enforcing shortest-arc quaternion hemisphere continuity
    relative to the previous frame so GLB/Unity sampling never suffers 360-deg sign flips.
    """
    for bn in export_bones:
        pb = arm.pose.bones.get(bn)
        if pb is None:
            continue
        q = pb.rotation_quaternion.normalized()
        prev = prev_quats.get(bn)
        if prev is not None and prev.dot(q) < 0.0:
            q = -q
        pb.rotation_quaternion = q
        prev_quats[bn] = q.copy()
        if bn == "J_Bip_C_Hips":
            pb.keyframe_insert(data_path="location", frame=frame_num)
        pb.keyframe_insert(data_path="rotation_quaternion", frame=frame_num)
