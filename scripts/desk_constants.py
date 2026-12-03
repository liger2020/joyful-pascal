"""
Single source of truth for Cozy Study Desk prop coordinates and avatar rest constants
in Unity character/world space (meters, +Y up, +Z toward camera).

Shared by:
  - scripts/author_cozy_study_desk.py
  - scripts/author_mellow_animations.py
  - scripts/author_dance_animations.py
  - scripts/anime_motion_core.py
"""

from __future__ import annotations

from typing import Dict, Tuple

# Avatar rest constants (shiba_miyuki.vrm, boot soles at y=0.0004m)
REST_ANKLE_Y: float = 0.1363
REST_HIPS_Y: float = 0.9440
REST_HIP_Z: float = -0.0058

# Chair & desk surfaces
CHAIR_CUSHION_Y: float = 0.45
CHAIR_Z: float = -0.10
DESK_TOP_Y: float = 0.710
DESK_MAT_TOP_Y: float = 0.715

# Desk props in Unity coordinates
HOLO_KEYBOARD_POS_U: Tuple[float, float, float] = (0.0, 0.715, 0.33)
HOLO_KEYBOARD_CENTER_U: Tuple[float, float, float] = (0.0, 0.724, 0.33)
SAUCER_POS_U: Tuple[float, float, float] = (0.26, 0.715, 0.35)
TEACUP_POS_U: Tuple[float, float, float] = (0.26, 0.722, 0.35)
TEACUP_BASE_U: Tuple[float, float, float] = (0.26, 0.724, 0.35)
TEACUP_HANDLE_U: Tuple[float, float, float] = (0.31, 0.760, 0.35)
PLUSHIE_POS_U: Tuple[float, float, float] = (-0.46, 0.710, 0.62)

PROP_CONSTANTS: Dict[str, Tuple[float, float, float]] = {
    "HOLO_KEYBOARD_POS_U": HOLO_KEYBOARD_POS_U,
    "HOLO_KEYBOARD_CENTER_U": HOLO_KEYBOARD_CENTER_U,
    "SAUCER_POS_U": SAUCER_POS_U,
    "TEACUP_POS_U": TEACUP_POS_U,
    "TEACUP_BASE_U": TEACUP_BASE_U,
    "TEACUP_HANDLE_U": TEACUP_HANDLE_U,
    "PLUSHIE_POS_U": PLUSHIE_POS_U,
}
