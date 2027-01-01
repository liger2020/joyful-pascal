"""Compatibility re-export facade & zero-test-loss guard for the split Android 3D WebView V8 suites.

The original monolithic V8 suite was split into four feature-grouped modules sharing `_viewer_v8_harness.py`:
- `test_android_viewer_core_and_bridge.py`
- `test_android_viewer_stages_and_splats.py`
- `test_android_viewer_avatar_and_wardrobe.py`
- `test_android_viewer_immersion_and_audio.py`

Re-exports `_run_headless_dom`, `_extract_pre_json`, and shared constants so callers such as
`test_supply_chain_and_golden.py` continue working without modification.
"""

from __future__ import annotations

import ast
import sys
from pathlib import Path

_TESTS_PY_DIR = Path(__file__).resolve().parent
if str(_TESTS_PY_DIR) not in sys.path:
    sys.path.insert(0, str(_TESTS_PY_DIR))

from _viewer_v8_harness import (  # noqa: E402, F401
    CHROME_CANDIDATES,
    EXPECTED_BRIDGE_METHODS,
    IMPORT_RE,
    LIB_DIR,
    REPO_ROOT,
    SRC_DIR,
    URL_RE,
    VIEWER_DIR,
    _QuietViewerHandler,
    _ThreadingServer,
    _build_minimal_test_accessory_glb,
    _build_minimal_test_splat,
    _build_minimal_test_vrma_glb,
    _extract_pre_json,
    _find_browser,
    _run_headless_dom,
)

SPLIT_VIEWER_TEST_FILES = (
    "test_android_viewer_core_and_bridge.py",
    "test_android_viewer_stages_and_splats.py",
    "test_android_viewer_avatar_and_wardrobe.py",
    "test_android_viewer_immersion_and_audio.py",
)

EXPECTED_MIGRATED_VIEWER_TESTS = frozenset(
    {
        "test_static_es_import_graph_and_offline_hygiene",
        "test_v8_es_module_unit_contracts",
        "test_live_index_html_swiftshader_webgl2_boot",
        "test_f8_longevity_stride_and_eco_tiers_v8",
        "test_v8_bp11_postfx_dummy_depth_survives_init_resize_and_pagehide_disposes",
        "test_gaussian_splat_js_rejects_prototype_property_and_duplicate_vertex",
        "test_round5_android_visual_leap_webgl2_contracts",
        "test_v8_living_photo_wall_c4_contracts",
        "test_u3_spz_sh3_khr_glb_and_depth_occlusion_v8",
        "test_u4_lookdev_shader_lab_and_sdf_baker_v8",
        "test_f6_lumen_mirror_light_sh3_probe_and_cel_quantizer_v8",
        "test_v8_bp18_splat_worker_stale_ack_and_clear_releases_worker_and_buffers",
        "test_v8_u8_arkit52_lipsync_coarticulation_3tier_and_golden_vectors",
        "test_v8_u1_wardrobe20_fabric_studio_modular_layers_and_colliders",
        "test_u5_live_pose_mirror_30_fingers_arkit52_and_u8_speech_arbiter_v8",
        "test_u7_motion_matching_and_ar_depth_v8",
        "test_v8_bp17_mtoon_v1_factor_rim_tuning_and_bp18_wardrobe_midload_swap",
        "test_phase3a_interactive_play_and_ar_walk_contracts",
        "test_c1_socratic_holo_chalk_board_in_real_v8",
        "test_c14_mood_weather_engine_v8",
        "test_u16_cinema_mv_photo2_v8",
    }
)


def test_split_android_viewer_suites_preserve_all_tests_and_bridge_lock() -> None:
    """Guarantees zero test loss across the 4 feature-grouped V8 test files and 60-method bridge lock."""
    assert len(EXPECTED_BRIDGE_METHODS) == 60
    discovered: list[str] = []
    for fname in SPLIT_VIEWER_TEST_FILES:
        fpath = _TESTS_PY_DIR / fname
        assert fpath.is_file(), f"Missing split viewer test file: {fname}"
        tree = ast.parse(fpath.read_text(encoding="utf-8"), filename=str(fpath))
        discovered.extend(
            node.name
            for node in tree.body
            if isinstance(node, ast.FunctionDef) and node.name.startswith("test_")
        )
    assert len(discovered) == len(set(discovered)), f"Duplicate viewer test names found: {discovered}"
    assert set(discovered) == EXPECTED_MIGRATED_VIEWER_TESTS
