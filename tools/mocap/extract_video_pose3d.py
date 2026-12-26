"""
Stage B2 — Streaming Local GPU Video Decode & 3D Whole-Body Pose Extraction
(tools/mocap/extract_video_pose3d.py)

Decodes local `.mp4` / `.mov` / `.webm` videos lazily via PyAV (`av`) without holding all
frames in memory, applies container/frame display-matrix rotation metadata before inference,
tracks the primary dancer via a ByteTrack-style IoU/centre-distance tracker (`min_iou=0.3`,
15-frame lost timeout + re-acquire), extracts paired PCM `.wav` audio aligned to the video's
first PTS and trimmed to `--start`/`--end`/`--max-frames`, optionally writes a streaming
`<out>_skeleton.mp4` + 4x4 1920x1080 `<out>_skeleton_contact.png`, and emits
`<out>_quality.json` flagging low-confidence spans.

Usage:
    & "C:\\Users\\super\\Documents\\ComfyUI_3D_env\\Scripts\\python.exe" tools/mocap/extract_video_pose3d.py ^
      --video input.mp4 --output work/raw_pose.npz --skeleton-mp4 out_skeleton.mp4
"""

from __future__ import annotations

import argparse
import json
import math
import sys
import time
import wave
from fractions import Fraction
from pathlib import Path
from typing import Dict, Iterator, List, Optional, Sequence, Tuple

SCRIPT_DIR = Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIR.parent.parent
SCRIPTS_DIR = REPO_ROOT / "scripts"
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

from setup_mocap_env import (  # noqa: E402
    assert_not_protected_venv,
    ensure_model_weights,
    register_cuda_dll_paths,
    resolve_mocap_paths,
)


BODY_INDICES = list(range(0, 17))
LEFT_HAND_INDICES = list(range(91, 112))
RIGHT_HAND_INDICES = list(range(112, 133))
FACE_INDICES = list(range(23, 91))

# Standard COCO-17 body edges for skeleton overlay
COCO_BODY_EDGES = (
    (0, 1), (0, 2), (1, 3), (2, 4),
    (5, 6), (5, 7), (7, 9), (6, 8), (8, 10),
    (5, 11), (6, 12), (11, 12),
    (11, 13), (13, 15), (12, 14), (14, 16),
)

HAND_EDGES = (
    (0, 1), (1, 2), (2, 3), (3, 4),
    (0, 5), (5, 6), (6, 7), (7, 8),
    (0, 9), (9, 10), (10, 11), (11, 12),
    (0, 13), (13, 14), (14, 15), (15, 16),
    (0, 17), (17, 18), (18, 19), (19, 20),
)


def _bbox_iou(a: Tuple[float, float, float, float], b: Tuple[float, float, float, float]) -> float:
    x1 = max(a[0], b[0])
    y1 = max(a[1], b[1])
    x2 = min(a[2], b[2])
    y2 = min(a[3], b[3])
    inter = max(0.0, x2 - x1) * max(0.0, y2 - y1)
    if inter <= 0.0:
        return 0.0
    area_a = max(1e-6, (a[2] - a[0]) * (a[3] - a[1]))
    area_b = max(1e-6, (b[2] - b[0]) * (b[3] - b[1]))
    return inter / (area_a + area_b - inter)


def _bbox_center(bb: Tuple[float, float, float, float]) -> Tuple[float, float]:
    return (0.5 * (bb[0] + bb[2]), 0.5 * (bb[1] + bb[3]))


def _bbox_area(bb: Tuple[float, float, float, float]) -> float:
    return max(1.0, (bb[2] - bb[0]) * (bb[3] - bb[1]))


def _clamp_bbox(bb: Tuple[float, float, float, float], w: int, h: int) -> Tuple[float, float, float, float]:
    x1 = max(0.0, min(float(w - 1), bb[0]))
    y1 = max(0.0, min(float(h - 1), bb[1]))
    x2 = max(x1 + 1.0, min(float(w), bb[2]))
    y2 = max(y1 + 1.0, min(float(h), bb[3]))
    return (x1, y1, x2, y2)


def parse_seed_bbox(seed_str: Optional[str]) -> Optional[Tuple[float, float, float, float]]:
    """Parses `x,y,w,h` into `(x1, y1, x2, y2)`."""
    if not seed_str:
        return None
    parts = [p.strip() for p in seed_str.split(",")]
    if len(parts) != 4:
        raise ValueError(f"Expected --seed-bbox x,y,w,h (4 numbers), got '{seed_str}'.")
    x, y, w, h = (float(p) for p in parts)
    if w <= 0.0 or h <= 0.0:
        raise ValueError(f"--seed-bbox width and height must be positive, got w={w}, h={h}.")
    return (x, y, x + w, y + h)


class PrimaryPersonTracker:
    """
    ByteTrack-style primary dancer tracker:
      - Ranks people on initialization by `area * centrality` (`--person-index N`),
        or snaps to `--seed-bbox x,y,w,h`.
      - Enforces minimum IoU >= 0.30 + center-distance gating with EMA velocity prediction
        so crossing dancers keep their identity.
      - Uses bounded stale-bbox fallback up to `max_lost_frames` (15), then re-acquires
        the candidate nearest the last known position.
    """

    def __init__(
        self,
        frame_w: int,
        frame_h: int,
        person_index: int = 0,
        seed_bbox_xyxy: Optional[Tuple[float, float, float, float]] = None,
        min_iou: float = 0.30,
        max_lost_frames: int = 15,
    ):
        if person_index < 0:
            raise ValueError(f"--person-index must be >= 0, got {person_index}.")
        self.frame_w = max(1, int(frame_w))
        self.frame_h = max(1, int(frame_h))
        self.person_index = int(person_index)
        self.seed_bbox = seed_bbox_xyxy
        self.min_iou = float(min_iou)
        self.max_lost_frames = int(max_lost_frames)
        self.diag = max(1.0, math.hypot(self.frame_w, self.frame_h))
        self.img_area = max(1.0, float(self.frame_w * self.frame_h))

        self.track_bbox: Optional[Tuple[float, float, float, float]] = None
        self.velocity: Tuple[float, float] = (0.0, 0.0)
        self.lost_frames: int = 0
        self._init_attempts: int = 0
        self._reacquire_from_cut: bool = False

    def notify_shot_cut(self) -> None:
        """Resets active track kinematics on a detected camera cut so the new shot re-acquires immediately."""
        self.track_bbox = None
        self.seed_bbox = None
        self.velocity = (0.0, 0.0)
        self.lost_frames = 0
        self._init_attempts = 0
        self._reacquire_from_cut = True

    def _filter_candidates(self, bboxes: Optional[Sequence]) -> List[Tuple[int, Tuple[float, float, float, float]]]:
        if bboxes is None or len(bboxes) == 0:
            return []
        cands: List[Tuple[int, Tuple[float, float, float, float]]] = []
        for idx, bb in enumerate(bboxes):
            x1, y1, x2, y2 = float(bb[0]), float(bb[1]), float(bb[2]), float(bb[3])
            area_frac = _bbox_area((x1, y1, x2, y2)) / self.img_area
            if area_frac >= 0.004:
                cands.append((idx, (x1, y1, x2, y2)))
        return cands

    def _rank_by_area_centrality(
        self, cands: List[Tuple[int, Tuple[float, float, float, float]]]
    ) -> List[Tuple[float, int, Tuple[float, float, float, float]]]:
        cx_img = 0.5 * self.frame_w
        cy_img = 0.5 * self.frame_h
        scored = []
        for idx, bb in cands:
            cx, cy = _bbox_center(bb)
            area_frac = _bbox_area(bb) / self.img_area
            dist_norm = math.hypot(cx - cx_img, cy - cy_img) / self.diag
            centrality = max(0.05, 1.0 - dist_norm)
            scored.append((area_frac * centrality, idx, bb))
        scored.sort(key=lambda item: item[0], reverse=True)
        return scored

    def update(self, bboxes: Optional[Sequence]) -> Tuple[Optional[Tuple[float, float, float, float]], str]:
        cands = self._filter_candidates(bboxes)

        # 1. Initialization on first confident frame
        if self.track_bbox is None:
            self._init_attempts += 1
            if self.seed_bbox is not None:
                if cands:
                    best_bb = max(
                        cands,
                        key=lambda item: (
                            _bbox_iou(item[1], self.seed_bbox),
                            -math.hypot(
                                _bbox_center(item[1])[0] - _bbox_center(self.seed_bbox)[0],
                                _bbox_center(item[1])[1] - _bbox_center(self.seed_bbox)[1],
                            ),
                        ),
                    )[1]
                    if _bbox_iou(best_bb, self.seed_bbox) >= 0.10 or len(cands) == 1:
                        self.track_bbox = best_bb
                        self._reacquire_from_cut = False
                        return best_bb, "seed_matched"
                self.track_bbox = _clamp_bbox(self.seed_bbox, self.frame_w, self.frame_h)
                self._reacquire_from_cut = False
                return self.track_bbox, "seed_exact"

            if not cands:
                return None, "uninitialized"

            ranked = self._rank_by_area_centrality(cands)
            if self.person_index < len(ranked):
                picked = ranked[self.person_index][2]
            elif self._init_attempts >= 5:
                picked = ranked[-1][2]
            else:
                return None, "waiting_person_index"

            self.track_bbox = picked
            self.velocity = (0.0, 0.0)
            self.lost_frames = 0
            status = "cut_reinitialized" if self._reacquire_from_cut else "initialized"
            self._reacquire_from_cut = False
            return picked, status

        # 2. If lost timeout exceeded, re-acquire nearest candidate directly
        if self.lost_frames >= self.max_lost_frames:
            if cands:
                tcx, tcy = _bbox_center(self.track_bbox)
                nearest_bb = min(
                    cands,
                    key=lambda item: math.hypot(_bbox_center(item[1])[0] - tcx, _bbox_center(item[1])[1] - tcy),
                )[1]
                self.track_bbox = nearest_bb
                self.velocity = (0.0, 0.0)
                self.lost_frames = 0
                return nearest_bb, "reacquired"
            self.lost_frames += 1
            return self.track_bbox, "lost_stale"

        # 3. Active tracking with velocity-predicted ByteTrack gating
        vx, vy = self.velocity
        damp = 0.85 ** self.lost_frames
        pred_bbox = _clamp_bbox(
            (
                self.track_bbox[0] + vx * damp,
                self.track_bbox[1] + vy * damp,
                self.track_bbox[2] + vx * damp,
                self.track_bbox[3] + vy * damp,
            ),
            self.frame_w,
            self.frame_h,
        )
        pcx, pcy = _bbox_center(pred_bbox)
        tcx, tcy = _bbox_center(self.track_bbox)
        prev_area = _bbox_area(self.track_bbox)

        best_cand: Optional[Tuple[float, float, float, float]] = None
        best_score = -1e9
        for _idx, bb in cands:
            iou_prev = _bbox_iou(bb, self.track_bbox)
            iou_pred = _bbox_iou(bb, pred_bbox)
            iou = max(iou_prev, iou_pred)
            if iou < self.min_iou:
                continue
            ccx, ccy = _bbox_center(bb)
            dist_pred = math.hypot(ccx - pcx, ccy - pcy) / self.diag
            dist_prev = math.hypot(ccx - tcx, ccy - tcy) / self.diag
            if min(dist_pred, dist_prev) > 0.30:
                continue
            area_pen = abs(math.log(max(1e-3, _bbox_area(bb) / prev_area)))
            score = iou * 2.4 - dist_pred * 3.2 - area_pen * 0.45
            if score > best_score:
                best_score = score
                best_cand = bb

        if best_cand is not None:
            ncx, ncy = _bbox_center(best_cand)
            if self.lost_frames == 0:
                dvx = ncx - tcx
                dvy = ncy - tcy
                self.velocity = (0.65 * self.velocity[0] + 0.35 * dvx, 0.65 * self.velocity[1] + 0.35 * dvy)
            else:
                self.velocity = (0.0, 0.0)
            self.track_bbox = best_cand
            self.lost_frames = 0
            return best_cand, "matched"

        # 4. Bounded stale-bbox fallback while within timeout
        self.lost_frames += 1
        return self.track_bbox, "lost_stale"


class DualPersonTracker:
    """
    2-Person Duet tracker wrapping two PrimaryPersonTracker instances (Dancer A & Dancer B)
    with cross-track IoU exclusion so crossing dancers keep separate, non-colliding identities.
    Initializes Dancer A on stage-left (smaller cx) and Dancer B on stage-right (larger cx)
    among the top-2 area*centrality candidates.
    """

    def __init__(
        self,
        frame_w: int,
        frame_h: int,
        min_iou: float = 0.30,
        exclusion_iou: float = 0.35,
        max_lost_frames: int = 15,
    ):
        self.frame_w = max(1, int(frame_w))
        self.frame_h = max(1, int(frame_h))
        self.exclusion_iou = float(exclusion_iou)
        self.tracker_a = PrimaryPersonTracker(
            frame_w=self.frame_w, frame_h=self.frame_h, person_index=0, min_iou=min_iou, max_lost_frames=max_lost_frames
        )
        self.tracker_b = PrimaryPersonTracker(
            frame_w=self.frame_w, frame_h=self.frame_h, person_index=1, min_iou=min_iou, max_lost_frames=max_lost_frames
        )
        self._seeded_pair = False

    def notify_shot_cut(self) -> None:
        self.tracker_a.notify_shot_cut()
        self.tracker_b.notify_shot_cut()
        self._seeded_pair = False

    def update(
        self, bboxes: Optional[Sequence]
    ) -> Tuple[Optional[Tuple[float, float, float, float]], str, Optional[Tuple[float, float, float, float]], str]:
        cands = self.tracker_a._filter_candidates(bboxes)

        # Deterministic left/right initialization when 2+ people first appear
        if not self._seeded_pair and len(cands) >= 2:
            ranked = self.tracker_a._rank_by_area_centrality(cands)[:2]
            top_two = sorted([item[2] for item in ranked], key=lambda bb: _bbox_center(bb)[0])
            self.tracker_a.track_bbox = top_two[0]
            self.tracker_a.velocity = (0.0, 0.0)
            self.tracker_a.lost_frames = 0
            self.tracker_b.track_bbox = top_two[1]
            self.tracker_b.velocity = (0.0, 0.0)
            self.tracker_b.lost_frames = 0
            self._seeded_pair = True
            return top_two[0], "initialized", top_two[1], "initialized"

        raw_list = [bb for _, bb in cands]
        active_states = ("initialized", "cut_reinitialized", "matched", "reacquired", "seed_matched")
        a_timed_out = self.tracker_a.track_bbox is not None and self.tracker_a.lost_frames >= self.tracker_a.max_lost_frames
        b_timed_out = self.tracker_b.track_bbox is not None and self.tracker_b.lost_frames >= self.tracker_b.max_lost_frames

        # Active tracks always match before a timed-out track re-acquires so a lost Track A
        # can never hijack an actively tracked Dancer B.
        if a_timed_out and not b_timed_out and self.tracker_b.track_bbox is not None:
            bb_b, st_b = self.tracker_b.update(raw_list)
            filtered_for_a = [
                bb for bb in raw_list
                if not (bb_b is not None and st_b in active_states and _bbox_iou(bb, bb_b) >= self.exclusion_iou)
            ]
            bb_a, st_a = self.tracker_a.update(filtered_for_a)
        else:
            bb_a, st_a = self.tracker_a.update(raw_list)
            # Exclude candidates heavily overlapping Dancer A's matched bbox so Track B never collapses onto Track A
            filtered_for_b = [
                bb for bb in raw_list
                if not (bb_a is not None and st_a in active_states and _bbox_iou(bb, bb_a) >= self.exclusion_iou)
            ]
            bb_b, st_b = self.tracker_b.update(filtered_for_b)
        if bb_a is not None and bb_b is not None:
            self._seeded_pair = True
        return bb_a, st_a, bb_b, st_b


def select_primary_bbox(
    bboxes,
    prev_bbox: Optional[Tuple[float, float, float, float]],
    frame_w: int,
    frame_h: int,
) -> Optional[Tuple[int, Tuple[float, float, float, float]]]:
    """Stateless compatibility helper delegating single-step selection."""
    tracker = PrimaryPersonTracker(frame_w=frame_w, frame_h=frame_h)
    tracker.track_bbox = prev_bbox
    bb, status = tracker.update(bboxes)
    if bb is None or status == "lost_stale":
        return None
    for i, raw in enumerate(bboxes or []):
        cand = (float(raw[0]), float(raw[1]), float(raw[2]), float(raw[3]))
        if cand == bb:
            return i, bb
    return 0, bb


class ShotCutDetector:
    """
    Lightweight streaming shot-cut / scene-cut detector for K-pop choreography MVs.
    Combines downsampled frame L1 MAD + HSV Hue/Value histogram L1 distance with a
    cooldown guard so stage strobe flashes do not cause cascading false resets.
    """

    def __init__(
        self,
        hist_thresh: float = 0.42,
        mad_thresh: float = 24.0,
        min_gap_frames: int = 6,
    ):
        self.hist_thresh = max(0.0, float(hist_thresh))
        self.mad_thresh = max(0.0, float(mad_thresh))
        self.min_gap_frames = max(1, int(min_gap_frames))
        self._prev_thumb = None
        self._prev_h = None
        self._prev_v = None
        self._last_cut_frame = -10_000

    def update(self, bgr, frame_idx: int) -> Tuple[bool, float, float]:
        import cv2
        import numpy as np

        small = cv2.resize(bgr, (64, 36), interpolation=cv2.INTER_AREA)
        thumb = small.astype(np.float32)
        hsv = cv2.cvtColor(small, cv2.COLOR_BGR2HSV)
        h_hist = cv2.calcHist([hsv], [0], None, [32], [0, 180]).ravel().astype(np.float32)
        v_hist = cv2.calcHist([hsv], [2], None, [32], [0, 256]).ravel().astype(np.float32)
        h_hist /= max(1.0, float(h_hist.sum()))
        v_hist /= max(1.0, float(v_hist.sum()))

        if self._prev_thumb is None:
            self._prev_thumb = thumb
            self._prev_h = h_hist
            self._prev_v = v_hist
            return False, 0.0, 0.0

        mad = float(np.mean(np.abs(thumb - self._prev_thumb)))
        h_diff = 0.5 * float(np.sum(np.abs(h_hist - self._prev_h)))
        v_diff = 0.5 * float(np.sum(np.abs(v_hist - self._prev_v)))
        hist_diff = 0.60 * h_diff + 0.40 * v_diff

        is_cut = False
        if self.hist_thresh > 0.0 and (frame_idx - self._last_cut_frame) >= self.min_gap_frames:
            strong_hist = hist_diff >= min(0.92, self.hist_thresh * 1.42) and mad >= (self.mad_thresh * 0.62)
            joint_cut = hist_diff >= self.hist_thresh and mad >= self.mad_thresh
            if joint_cut or strong_hist:
                is_cut = True
                self._last_cut_frame = int(frame_idx)

        self._prev_thumb = thumb
        self._prev_h = h_hist
        self._prev_v = v_hist
        return is_cut, hist_diff, mad


# ---------------------------------------------------------------------------
# Rotation Metadata & Lazy Streaming Video Decode
# ---------------------------------------------------------------------------

def normalize_rotation_deg(rot: int) -> int:
    r = int(round(rot)) % 360
    if r == 270:
        return -90
    if r == 180:
        return 180
    if r == 90:
        return 90
    return 0


def get_frame_rotation_deg(frame, stream=None) -> int:
    rot = getattr(frame, "rotation", 0)
    if rot:
        return normalize_rotation_deg(int(rot))
    if stream is not None and hasattr(stream, "metadata") and stream.metadata:
        meta_rot = stream.metadata.get("rotate")
        if meta_rot is not None:
            try:
                return normalize_rotation_deg(-int(float(meta_rot)))
            except (TypeError, ValueError):
                pass
    return 0


def rotate_bgr_frame(bgr, rotation_deg: int):
    import cv2

    rot = normalize_rotation_deg(rotation_deg)
    if rot == 90:
        return cv2.rotate(bgr, cv2.ROTATE_90_COUNTERCLOCKWISE)
    if rot == -90:
        return cv2.rotate(bgr, cv2.ROTATE_90_CLOCKWISE)
    if rot == 180:
        return cv2.rotate(bgr, cv2.ROTATE_180)
    return bgr


def iter_decoded_video_frames(
    video_path: Path,
    start_sec: float = 0.0,
    end_sec: float = 0.0,
    max_frames: int = 0,
    stream_info_out: Optional[Dict[str, object]] = None,
) -> Iterator[Dict[str, object]]:
    """
    Lazy streaming PyAV frame generator. Decodes one frame at a time without buffering
    the video in RAM, preserves true PTS timestamps (never duplicating frames), and
    rotates BGR frames according to container/frame display-matrix rotation metadata.
    """
    import av

    with av.open(str(video_path)) as container:
        if not container.streams.video:
            raise ValueError(f"Video file contains no video stream: {video_path}")
        stream = container.streams.video[0]
        stream.thread_type = "AUTO"
        cc_rate = getattr(getattr(stream, "codec_context", None), "framerate", None)
        base_rate = getattr(stream, "base_rate", None)
        avg_rate = getattr(stream, "average_rate", None)
        native_fps = 0.0
        for cand_rate in (cc_rate, base_rate, avg_rate):
            if cand_rate:
                val = float(cand_rate)
                if 1.0 <= val <= 240.0:
                    native_fps = val
                    break
        if native_fps <= 0.0:
            native_fps = 30.0

        first_pts_sec: Optional[float] = None
        last_pts_sec: Optional[float] = None
        pts_history: List[float] = []
        decoded_idx = 0
        yielded = 0

        if stream_info_out is not None:
            stream_info_out["native_fps"] = native_fps

        for frame in container.decode(stream):
            if frame.pts is not None and stream.time_base is not None:
                pts_sec = float(frame.pts * stream.time_base)
            else:
                pts_sec = decoded_idx / native_fps
            decoded_idx += 1

            if start_sec > 0.0 and pts_sec < start_sec - 1e-4:
                continue
            if end_sec > 0.0 and pts_sec > end_sec + 1e-4:
                break

            rot_deg = get_frame_rotation_deg(frame, stream)
            bgr = frame.to_ndarray(format="bgr24")
            if rot_deg != 0:
                bgr = rotate_bgr_frame(bgr, rot_deg)
            h, w = int(bgr.shape[0]), int(bgr.shape[1])

            if first_pts_sec is None:
                first_pts_sec = pts_sec
            last_pts_sec = pts_sec
            rel_sec = max(0.0, pts_sec - first_pts_sec)
            pts_history.append(rel_sec)

            if len(pts_history) >= 3:
                diffs = [pts_history[k + 1] - pts_history[k] for k in range(len(pts_history) - 1) if pts_history[k + 1] > pts_history[k] + 1e-6]
                if diffs:
                    diffs_sorted = sorted(diffs)
                    med_dt = diffs_sorted[len(diffs_sorted) // 2]
                    fps_pts = 1.0 / med_dt
                    if 1.0 <= fps_pts <= 240.0 and abs(fps_pts - native_fps) > 0.02:
                        native_fps = fps_pts

            if stream_info_out is not None:
                stream_info_out["native_fps"] = native_fps
                stream_info_out["first_pts_sec"] = first_pts_sec
                stream_info_out["last_pts_sec"] = last_pts_sec
                stream_info_out["width"] = w
                stream_info_out["height"] = h
                stream_info_out["rotation_deg"] = rot_deg
                stream_info_out["yielded_frames"] = yielded + 1

            yield {
                "index": yielded,
                "bgr": bgr,
                "pts_sec": pts_sec,
                "rel_sec": rel_sec,
                "native_fps": native_fps,
                "width": w,
                "height": h,
                "rotation_deg": rot_deg,
            }
            yielded += 1
            if max_frames > 0 and yielded >= max_frames:
                break


# ---------------------------------------------------------------------------
# PTS-Aligned & Trimmed Audio Extraction
# ---------------------------------------------------------------------------

def extract_audio_wav(
    video_path: Path,
    audio_out_path: Path,
    win_start_sec: float = 0.0,
    win_end_sec: Optional[float] = None,
) -> Optional[Path]:
    """
    Extracts the first audio stream via PyAV into 44.1kHz stereo 16-bit PCM .wav,
    aligned to `win_start_sec` (the video's first PTS / `--start`) and trimmed to `win_end_sec`.
    """
    import av
    import numpy as np

    if audio_out_path.exists():
        try:
            audio_out_path.unlink()
        except OSError:
            pass

    target_rate = 44100
    try:
        with av.open(str(video_path)) as container:
            if not container.streams.audio:
                return None
            audio_stream = container.streams.audio[0]
            resampler = av.AudioResampler(format="s16", layout="stereo", rate=target_rate)

            pcm_chunks: List[np.ndarray] = []
            running_sec = 0.0
            aligned_started = False

            def _consume_resampled(rf, fallback_start_sec: Optional[float] = None) -> None:
                nonlocal running_sec, aligned_started
                if rf is None or rf.samples <= 0:
                    return
                arr = np.ascontiguousarray(rf.to_ndarray(), dtype=np.int16)
                samples_flat = arr.reshape(-1, 2) if arr.shape[0] != 2 else arr.T
                if arr.ndim == 2 and arr.shape[0] == 1:
                    samples_flat = arr.reshape(-1, 2)
                n_samp = int(samples_flat.shape[0])
                dur = n_samp / float(target_rate)

                rf_tb = getattr(rf, "time_base", None) or audio_stream.time_base
                if rf.pts is not None and rf_tb is not None:
                    f_start = float(rf.pts * rf_tb)
                elif fallback_start_sec is not None:
                    f_start = fallback_start_sec
                else:
                    f_start = running_sec
                running_sec = f_start + dur
                f_end = f_start + dur

                if f_end <= win_start_sec:
                    return
                if win_end_sec is not None and f_start >= win_end_sec:
                    return

                if not aligned_started:
                    aligned_started = True
                    if f_start > win_start_sec + (1.0 / target_rate):
                        pad_samp = int(round((f_start - win_start_sec) * target_rate))
                        if pad_samp > 0:
                            pcm_chunks.append(np.zeros((pad_samp, 2), dtype=np.int16))

                lo_samp = 0
                hi_samp = n_samp
                if f_start < win_start_sec:
                    lo_samp = min(n_samp, int(round((win_start_sec - f_start) * target_rate)))
                if win_end_sec is not None and f_end > win_end_sec:
                    hi_samp = max(lo_samp, min(n_samp, int(round((win_end_sec - f_start) * target_rate))))

                if hi_samp > lo_samp:
                    pcm_chunks.append(np.ascontiguousarray(samples_flat[lo_samp:hi_samp], dtype=np.int16))

            for frame in container.decode(audio_stream):
                orig_pts_sec = (
                    float(frame.pts * audio_stream.time_base)
                    if frame.pts is not None and audio_stream.time_base is not None
                    else None
                )
                resampled_list = resampler.resample(frame)
                if not isinstance(resampled_list, list):
                    resampled_list = [resampled_list]
                for sub_idx, rf in enumerate(resampled_list):
                    fb = orig_pts_sec if sub_idx == 0 else None
                    _consume_resampled(rf, fallback_start_sec=fb)
                if win_end_sec is not None and running_sec >= win_end_sec + 0.25:
                    break

            flushed = resampler.resample(None)
            if flushed:
                if not isinstance(flushed, list):
                    flushed = [flushed]
                for rf in flushed:
                    _consume_resampled(rf)

            if not pcm_chunks:
                return None

            pcm_all = np.concatenate(pcm_chunks, axis=0)
            audio_out_path.parent.mkdir(parents=True, exist_ok=True)
            with wave.open(str(audio_out_path), "wb") as wf:
                wf.setnchannels(2)
                wf.setsampwidth(2)
                wf.setframerate(target_rate)
                wf.writeframes(np.ascontiguousarray(pcm_all, dtype=np.int16).tobytes())
            return audio_out_path
    except Exception as exc:
        print(f"[mocap-extract] Warning: audio extraction skipped ({exc})")
        return None


# ---------------------------------------------------------------------------
# Skeleton Overlay Drawing + Quality Span Analysis
# ---------------------------------------------------------------------------

def _draw_skeleton_overlay(
    bgr,
    kpts2d,
    scores,
    bbox,
    detected: bool,
    track_status: str,
    frame_idx: int,
    rel_sec: float,
    is_shot_cut: bool = False,
) -> "np.ndarray":
    import cv2
    import numpy as np

    canvas = bgr.copy()
    h, w = canvas.shape[:2]

    if bbox is not None and np.any(np.asarray(bbox) > 0):
        x1, y1, x2, y2 = (int(round(v)) for v in bbox)
        box_col = (70, 235, 130) if detected else (60, 185, 255)
        cv2.rectangle(canvas, (x1, y1), (x2, y2), box_col, 2)
        cv2.putText(
            canvas,
            f"track:{track_status}",
            (max(4, x1), max(18, y1 - 6)),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.5,
            box_col,
            1,
            cv2.LINE_AA,
        )

    # Body limbs
    for a, b in COCO_BODY_EDGES:
        sa, sb = float(scores[a]), float(scores[b])
        if sa < 0.15 or sb < 0.15:
            continue
        pa = (int(round(kpts2d[a, 0])), int(round(kpts2d[a, 1])))
        pb = (int(round(kpts2d[b, 0])), int(round(kpts2d[b, 1])))
        col = (255, 210, 80) if min(sa, sb) >= 0.45 else (70, 120, 255)
        cv2.line(canvas, pa, pb, col, 2, cv2.LINE_AA)

    for i in BODY_INDICES:
        sc = float(scores[i])
        if sc < 0.15:
            continue
        p = (int(round(kpts2d[i, 0])), int(round(kpts2d[i, 1])))
        col = (80, 240, 120) if sc >= 0.50 else ((60, 200, 255) if sc >= 0.30 else (60, 70, 245))
        cv2.circle(canvas, p, 3, col, -1, cv2.LINE_AA)

    # Hands
    for base, hand_col in ((91, (255, 160, 90)), (112, (160, 130, 255))):
        for a, b in HAND_EDGES:
            ia, ib = base + a, base + b
            if float(scores[ia]) < 0.20 or float(scores[ib]) < 0.20:
                continue
            pa = (int(round(kpts2d[ia, 0])), int(round(kpts2d[ia, 1])))
            pb = (int(round(kpts2d[ib, 0])), int(round(kpts2d[ib, 1])))
            cv2.line(canvas, pa, pb, hand_col, 1, cv2.LINE_AA)

    # Face eyes & mouth points
    for fi in range(23 + 36, 23 + 68):
        if float(scores[fi]) >= 0.25:
            p = (int(round(kpts2d[fi, 0])), int(round(kpts2d[fi, 1])))
            cv2.circle(canvas, p, 1, (220, 240, 255), -1, cv2.LINE_AA)

    mean_body = float(np.mean(scores[BODY_INDICES])) if detected else 0.0
    hud_col = (240, 248, 255) if mean_body >= 0.45 else (70, 90, 255)
    hud_w = min(w - 6, 420 if is_shot_cut else 330)
    cv2.rectangle(canvas, (6, 6), (hud_w, 32), (16, 20, 30), -1)
    cut_tag = " [CUT]" if is_shot_cut else ""
    cv2.putText(
        canvas,
        f"f={frame_idx:04d} t={rel_sec:5.2f}s body={mean_body:.2f}{cut_tag}",
        (12, 24),
        cv2.FONT_HERSHEY_SIMPLEX,
        0.52,
        (70, 175, 255) if is_shot_cut else hud_col,
        1,
        cv2.LINE_AA,
    )
    return canvas


def compute_quality_report(
    scores_all,
    detected_mask,
    timestamps,
    fps: float,
    video_path: Optional[Path] = None,
    low_conf_thresh: float = 0.45,
    min_span_sec: float = 0.5,
    shot_cut_mask=None,
    full_body_mask=None,
) -> Dict[str, object]:
    import numpy as np

    n_frames = len(detected_mask)
    body_means = np.where(detected_mask, np.mean(scores_all[:, BODY_INDICES], axis=-1), 0.0)
    is_low = body_means < float(low_conf_thresh)

    spans: List[Dict[str, object]] = []
    i = 0
    while i < n_frames:
        if is_low[i]:
            j = i
            while j < n_frames and is_low[j]:
                j += 1
            t0 = float(timestamps[i])
            t1 = float(timestamps[j - 1]) + (1.0 / max(1.0, fps))
            dur = t1 - t0
            if dur >= float(min_span_sec):
                spans.append({
                    "start_frame": int(i),
                    "end_frame": int(j - 1),
                    "start_sec": round(t0, 3),
                    "end_sec": round(t1, 3),
                    "duration_sec": round(dur, 3),
                    "mean_score": round(float(np.mean(body_means[i:j])), 4),
                })
            i = j
        else:
            i += 1

    valid = scores_all[detected_mask] if np.any(detected_mask) else scores_all
    mean_body = float(np.mean(valid[:, BODY_INDICES])) if len(valid) else 0.0
    mean_hand = float(np.mean(valid[:, LEFT_HAND_INDICES + RIGHT_HAND_INDICES])) if len(valid) else 0.0
    mean_face = float(np.mean(valid[:, FACE_INDICES])) if len(valid) else 0.0
    cut_frames = (
        [int(idx) for idx in np.where(np.asarray(shot_cut_mask, dtype=bool))[0]]
        if shot_cut_mask is not None and len(shot_cut_mask) == n_frames
        else []
    )
    if full_body_mask is not None and len(full_body_mask) == n_frames:
        full_body_rate = float(np.mean(np.asarray(full_body_mask, dtype=bool))) if n_frames else 0.0
    else:
        fb = detected_mask & (np.minimum(scores_all[:, 15], scores_all[:, 16]) >= 0.25) & (np.minimum(scores_all[:, 11], scores_all[:, 12]) >= 0.25)
        full_body_rate = float(np.mean(fb)) if n_frames else 0.0

    return {
        "video_path": str(video_path.resolve()) if video_path is not None else None,
        "frame_count": int(n_frames),
        "fps": round(float(fps), 4),
        "detection_rate": round(float(np.mean(detected_mask)) if n_frames else 0.0, 4),
        "full_body_visibility_rate": round(full_body_rate, 4),
        "mean_body_score": round(mean_body, 4),
        "mean_hand_score": round(mean_hand, 4),
        "mean_face_score": round(mean_face, 4),
        "shot_cut_count": len(cut_frames),
        "shot_cut_frames": cut_frames,
        "low_confidence_threshold": float(low_conf_thresh),
        "min_span_seconds": float(min_span_sec),
        "low_confidence_spans": spans,
    }


def generate_skeleton_contact_sheet(skeleton_mp4: Path, contact_png: Path) -> Path:
    from render_motion_previews import render_contact_sheet

    return render_contact_sheet(
        clip_key=skeleton_mp4.stem,
        mp4_path=skeleton_mp4,
        out_png=contact_png,
        metrics_by_clip=None,
    )


# ---------------------------------------------------------------------------
# Streaming Extraction Entrypoint
# ---------------------------------------------------------------------------

def run_extraction(
    video_path: Path,
    output_npz: Path,
    target_fps: float = 0.0,
    max_frames: int = 0,
    start_sec: float = 0.0,
    end_sec: float = 0.0,
    person_index: int = 0,
    seed_bbox: Optional[str] = None,
    cache_dir: Optional[Path] = None,
    device: str = "cuda",
    extract_audio: bool = True,
    audio_out: Optional[Path] = None,
    offline: bool = False,
    skeleton_mp4: Optional[Path] = None,
    quality_json: Optional[Path] = None,
    shot_cut_thresh: float = 0.42,
) -> dict:
    assert_not_protected_venv()
    register_cuda_dll_paths()

    import av
    import numpy as np
    from rtmlib import Wholebody3d

    t_start = time.perf_counter()
    if not video_path.exists():
        raise FileNotFoundError(f"Input video not found: {video_path}")
    if end_sec > 0.0 and end_sec <= start_sec:
        raise ValueError(f"--end ({end_sec}s) must be greater than --start ({start_sec}s).")

    resolved_cache = resolve_mocap_paths(cache_dir=cache_dir)["cache_dir"]
    models = ensure_model_weights(resolved_cache, offline=offline, verify_sha=True)
    seed_xyxy = parse_seed_bbox(seed_bbox)

    print(f"[mocap-extract] Loading Wholebody3d (RTMW3D-x) on device='{device}'...")
    wb = Wholebody3d(
        det=str(models["det"]["path"]),
        det_input_size=tuple(models["det"]["input_size"]),
        pose=str(models["pose"]["path"]),
        pose_input_size=tuple(models["pose"]["input_size"]),
        backend="onnxruntime",
        device=device,
    )
    det_providers = wb.det_model.session.get_providers()
    pose_providers = wb.pose_model.session.get_providers()
    if device.startswith("cuda") and "CUDAExecutionProvider" not in pose_providers:
        raise RuntimeError(f"Requested CUDA device but pose session fell back to {pose_providers}")

    stream_info: Dict[str, object] = {}
    kpts_3d_list: List[np.ndarray] = []
    kpts_2d_list: List[np.ndarray] = []
    scores_list: List[np.ndarray] = []
    bboxes_list: List[np.ndarray] = []
    detected_list: List[bool] = []
    timestamps_list: List[float] = []
    shot_cut_list: List[bool] = []
    full_body_list: List[bool] = []

    tracker: Optional[PrimaryPersonTracker] = None
    cut_detector = ShotCutDetector(hist_thresh=shot_cut_thresh)
    last_good_kpts3d: Optional[np.ndarray] = None
    last_good_kpts2d: Optional[np.ndarray] = None
    last_good_bbox: Optional[np.ndarray] = None
    vid_w = 0
    vid_h = 0
    native_fps = 30.0

    skel_container = None
    skel_stream = None
    skel_w = 0
    skel_h = 0

    try:
        for item in iter_decoded_video_frames(
            video_path,
            start_sec=start_sec,
            end_sec=end_sec,
            max_frames=max_frames,
            stream_info_out=stream_info,
        ):
            idx = int(item["index"])
            bgr = item["bgr"]
            rel_sec = float(item["rel_sec"])
            native_fps = float(item["native_fps"])
            w = int(item["width"])
            h = int(item["height"])

            if tracker is None:
                vid_w, vid_h = w, h
                tracker = PrimaryPersonTracker(
                    frame_w=vid_w,
                    frame_h=vid_h,
                    person_index=person_index,
                    seed_bbox_xyxy=seed_xyxy,
                )
                if skeleton_mp4 is not None:
                    skeleton_mp4.parent.mkdir(parents=True, exist_ok=True)
                    skel_w = vid_w - (vid_w % 2)
                    skel_h = vid_h - (vid_h % 2)
                    skel_container = av.open(str(skeleton_mp4), mode="w", format="mp4", options={"movflags": "+faststart"})
                    rate_frac = Fraction(native_fps).limit_denominator(1001)
                    skel_stream = skel_container.add_stream("libx264", rate=rate_frac)
                    skel_stream.width = max(2, skel_w)
                    skel_stream.height = max(2, skel_h)
                    skel_stream.pix_fmt = "yuv420p"
                    skel_stream.options = {"crf": "20", "preset": "fast"}

            is_cut, _cut_hist, _cut_mad = cut_detector.update(bgr, idx)
            if is_cut and tracker is not None:
                tracker.notify_shot_cut()

            bboxes = wb.det_model(bgr)
            picked_bb, track_status = tracker.update(bboxes)

            frame_k3 = np.zeros((133, 3), dtype=np.float32)
            frame_k2 = np.zeros((133, 2), dtype=np.float32)
            frame_sc = np.zeros((133,), dtype=np.float32)
            frame_bb = np.zeros((4,), dtype=np.float32)
            is_det = False

            if picked_bb is not None and track_status in ("initialized", "cut_reinitialized", "matched", "reacquired", "seed_matched", "seed_exact"):
                pose_kpts, pose_scores, _, pose_kpts2d = wb.pose_model(bgr, bboxes=[list(picked_bb)])
                frame_k3 = pose_kpts[0].astype(np.float32)
                frame_k2 = pose_kpts2d[0].astype(np.float32)
                frame_sc = pose_scores[0].astype(np.float32)
                frame_bb = np.array(picked_bb, dtype=np.float32)
                is_det = True
                last_good_kpts3d = frame_k3
                last_good_kpts2d = frame_k2
                last_good_bbox = frame_bb
            elif picked_bb is not None and track_status == "lost_stale":
                pose_kpts, pose_scores, _, pose_kpts2d = wb.pose_model(bgr, bboxes=[list(picked_bb)])
                mean_body = float(np.mean(pose_scores[0, BODY_INDICES]))
                if mean_body >= 0.30:
                    frame_k3 = pose_kpts[0].astype(np.float32)
                    frame_k2 = pose_kpts2d[0].astype(np.float32)
                    frame_sc = (pose_scores[0] * 0.85).astype(np.float32)
                    frame_bb = np.array(picked_bb, dtype=np.float32)
                    is_det = True
                    last_good_kpts3d = frame_k3
                    last_good_kpts2d = frame_k2
                    last_good_bbox = frame_bb
                elif last_good_kpts3d is not None and last_good_kpts2d is not None and last_good_bbox is not None:
                    frame_k3 = last_good_kpts3d.copy()
                    frame_k2 = last_good_kpts2d.copy()
                    frame_bb = last_good_bbox.copy()
            else:
                full_bb = [0.0, 0.0, float(vid_w), float(vid_h)]
                pose_kpts, pose_scores, _, pose_kpts2d = wb.pose_model(bgr, bboxes=[full_bb])
                mean_body = float(np.mean(pose_scores[0, BODY_INDICES]))
                if mean_body >= 0.35:
                    frame_k3 = pose_kpts[0].astype(np.float32)
                    frame_k2 = pose_kpts2d[0].astype(np.float32)
                    frame_sc = pose_scores[0].astype(np.float32)
                    frame_bb = np.array(full_bb, dtype=np.float32)
                    is_det = True
                    last_good_kpts3d = frame_k3
                    last_good_kpts2d = frame_k2
                    last_good_bbox = frame_bb

            is_full_body = bool(
                is_det
                and float(min(frame_sc[15], frame_sc[16])) >= 0.25
                and float(min(frame_sc[11], frame_sc[12])) >= 0.25
            )
            kpts_3d_list.append(frame_k3)
            kpts_2d_list.append(frame_k2)
            scores_list.append(frame_sc)
            bboxes_list.append(frame_bb)
            detected_list.append(is_det)
            timestamps_list.append(rel_sec)
            shot_cut_list.append(is_cut)
            full_body_list.append(is_full_body)

            if skel_container is not None and skel_stream is not None:
                ov = _draw_skeleton_overlay(
                    bgr, frame_k2, frame_sc, frame_bb, is_det, track_status, idx, rel_sec, is_shot_cut=is_cut
                )
                ov_crop = ov[:skel_h, :skel_w]
                vf = av.VideoFrame.from_ndarray(ov_crop, format="bgr24")
                vf.pts = idx
                vf.time_base = Fraction(1, rate_frac) if isinstance(rate_frac, int) else (1 / rate_frac)
                for pkt in skel_stream.encode(vf):
                    skel_container.mux(pkt)

            if (idx + 1) % 30 == 0:
                elapsed = time.perf_counter() - t_start
                fps_proc = (idx + 1) / max(1e-3, elapsed)
                print(f"  [frame {idx + 1:4d}] {fps_proc:.1f} fps (detected={sum(detected_list)})")

        if skel_container is not None and skel_stream is not None:
            for pkt in skel_stream.encode():
                skel_container.mux(pkt)
    finally:
        if skel_container is not None:
            skel_container.close()

    n_frames = len(detected_list)
    if n_frames == 0:
        raise RuntimeError(f"Decoded 0 video frames from {video_path}")

    kpts_3d = np.stack(kpts_3d_list, axis=0)
    kpts_2d = np.stack(kpts_2d_list, axis=0)
    scores_all = np.stack(scores_list, axis=0)
    bboxes_all = np.stack(bboxes_list, axis=0)
    detected_mask = np.array(detected_list, dtype=bool)
    timestamps = np.array(timestamps_list, dtype=np.float64)
    shot_cut_mask = np.array(shot_cut_list, dtype=bool)
    full_body_mask = np.array(full_body_list, dtype=bool)

    detected_count = int(detected_mask.sum())
    if detected_count == 0:
        raise RuntimeError(f"No human/character pose was detected in any frame of {video_path}")

    first_valid = int(np.argmax(detected_mask))
    if first_valid > 0:
        kpts_3d[:first_valid] = kpts_3d[first_valid]
        kpts_2d[:first_valid] = kpts_2d[first_valid]
        bboxes_all[:first_valid] = bboxes_all[first_valid]

    eff_fps = native_fps if target_fps <= 0.0 else float(target_fps)
    first_pts_sec = float(stream_info.get("first_pts_sec", 0.0))
    last_pts_sec = float(stream_info.get("last_pts_sec", first_pts_sec + timestamps[-1]))
    rot_deg = int(stream_info.get("rotation_deg", 0))

    saved_audio_path: Optional[Path] = None
    if extract_audio:
        target_audio = audio_out if audio_out is not None else output_npz.with_suffix(".wav")
        win_end = last_pts_sec + (1.0 / max(1.0, native_fps))
        saved_audio_path = extract_audio_wav(
            video_path,
            target_audio,
            win_start_sec=first_pts_sec,
            win_end_sec=win_end,
        )
        if saved_audio_path is not None:
            print(f"[mocap-extract] Extracted PTS-aligned audio -> {saved_audio_path.name}")

    output_npz.parent.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(
        output_npz,
        keypoints_3d=kpts_3d,
        keypoints_2d=kpts_2d,
        scores=scores_all,
        bboxes=bboxes_all,
        detected_mask=detected_mask,
        shot_cut_mask=shot_cut_mask,
        full_body_mask=full_body_mask,
        timestamps=timestamps.astype(np.float64),
        fps=np.float64(eff_fps),
        native_fps=np.float64(native_fps),
        target_fps=np.float64(eff_fps),
        first_pts_sec=np.float64(first_pts_sec),
        rotation_deg=np.int32(rot_deg),
        video_size=np.array([vid_w, vid_h], dtype=np.int32),
    )

    quality = compute_quality_report(
        scores_all=scores_all,
        detected_mask=detected_mask,
        timestamps=timestamps,
        fps=native_fps,
        video_path=video_path,
        shot_cut_mask=shot_cut_mask,
        full_body_mask=full_body_mask,
    )
    q_path = quality_json if quality_json is not None else output_npz.with_name(f"{output_npz.stem}_quality.json")
    q_path.parent.mkdir(parents=True, exist_ok=True)
    q_path.write_text(json.dumps(quality, indent=2), encoding="utf-8")
    if quality["low_confidence_spans"]:
        print(
            f"[mocap-extract] WARNING: Detected {len(quality['low_confidence_spans'])} low-confidence "
            f"span(s) (<0.45 for >=0.5s); inspect {q_path.name}"
        )

    skeleton_contact_out: Optional[Path] = None
    if skeleton_mp4 is not None and skeleton_mp4.exists():
        skeleton_contact_out = generate_skeleton_contact_sheet(
            skeleton_mp4,
            skeleton_mp4.with_name(f"{skeleton_mp4.stem}_contact.png"),
        )

    elapsed_total = time.perf_counter() - t_start
    meta = {
        "backend": "rtmw3d",
        "video_path": str(video_path.resolve()),
        "output_npz": str(output_npz.resolve()),
        "audio_path": str(saved_audio_path.resolve()) if saved_audio_path is not None else None,
        "skeleton_mp4": str(skeleton_mp4.resolve()) if skeleton_mp4 is not None and skeleton_mp4.exists() else None,
        "skeleton_contact": str(skeleton_contact_out.resolve()) if skeleton_contact_out is not None else None,
        "quality_json": str(q_path.resolve()),
        "fps": round(eff_fps, 4),
        "native_fps": round(native_fps, 4),
        "first_pts_sec": round(first_pts_sec, 6),
        "rotation_deg": rot_deg,
        "frame_count": n_frames,
        "duration_seconds": round(float(timestamps[-1]), 4),
        "detected_frames": detected_count,
        "detection_rate": quality["detection_rate"],
        "full_body_visibility_rate": quality["full_body_visibility_rate"],
        "shot_cut_count": quality["shot_cut_count"],
        "shot_cut_frames": quality["shot_cut_frames"],
        "mean_body_score": quality["mean_body_score"],
        "mean_hand_score": quality["mean_hand_score"],
        "mean_face_score": quality["mean_face_score"],
        "low_confidence_spans_count": len(quality["low_confidence_spans"]),
        "video_size": [vid_w, vid_h],
        "device": device,
        "det_providers": det_providers,
        "pose_providers": pose_providers,
        "elapsed_seconds": round(elapsed_total, 3),
    }
    meta_path = output_npz.with_suffix(".json")
    meta_path.write_text(json.dumps(meta, indent=2), encoding="utf-8")
    print(
        f"[mocap-extract] Saved {output_npz.name} + {meta_path.name} "
        f"(frames={n_frames}, native_fps={native_fps:.2f}, eff_fps={eff_fps:.2f}, "
        f"detected={detected_count}/{n_frames}, body={quality['mean_body_score']:.2f}, "
        f"hand={quality['mean_hand_score']:.2f}, {elapsed_total:.1f}s)"
    )
    return meta


def run_duet_extraction(
    video_path: Path,
    output_a_npz: Path,
    output_b_npz: Path,
    target_fps: float = 0.0,
    max_frames: int = 0,
    start_sec: float = 0.0,
    end_sec: float = 0.0,
    cache_dir: Optional[Path] = None,
    device: str = "cuda",
    extract_audio: bool = True,
    audio_out: Optional[Path] = None,
    offline: bool = False,
    shot_cut_thresh: float = 0.42,
) -> dict:
    """
    2-Person Duet extractor using DualPersonTracker (cross-track IoU exclusion) and a single
    batched RTMW3D-x pose_model(bgr, bboxes=[bbA, bbB]) pass per frame.
    Writes `<stem>_dancerA_raw_pose.npz`, `<stem>_dancerB_raw_pose.npz`, and `<stem>_duet_extract.json`.
    """
    assert_not_protected_venv()
    register_cuda_dll_paths()

    import numpy as np
    from rtmlib import Wholebody3d

    t_start = time.perf_counter()
    if not video_path.exists():
        raise FileNotFoundError(f"Input video not found: {video_path}")
    if end_sec > 0.0 and end_sec <= start_sec:
        raise ValueError(f"--end ({end_sec}s) must be greater than --start ({start_sec}s).")

    resolved_cache = resolve_mocap_paths(cache_dir=cache_dir)["cache_dir"]
    models = ensure_model_weights(resolved_cache, offline=offline, verify_sha=True)

    print(f"[mocap-extract-duet] Loading Wholebody3d (RTMW3D-x) on device='{device}'...")
    wb = Wholebody3d(
        det=str(models["det"]["path"]),
        det_input_size=tuple(models["det"]["input_size"]),
        pose=str(models["pose"]["path"]),
        pose_input_size=tuple(models["pose"]["input_size"]),
        backend="onnxruntime",
        device=device,
    )
    pose_providers = wb.pose_model.session.get_providers()
    if device.startswith("cuda") and "CUDAExecutionProvider" not in pose_providers:
        raise RuntimeError(f"Requested CUDA device but pose session fell back to {pose_providers}")

    stream_info: Dict[str, object] = {}
    buffers = {
        "a": {"k3": [], "k2": [], "sc": [], "bb": [], "det": [], "fb": [], "last_k3": None, "last_k2": None, "last_bb": None},
        "b": {"k3": [], "k2": [], "sc": [], "bb": [], "det": [], "fb": [], "last_k3": None, "last_k2": None, "last_bb": None},
    }
    timestamps_list: List[float] = []
    shot_cut_list: List[bool] = []
    duet_tracker: Optional[DualPersonTracker] = None
    cut_detector = ShotCutDetector(hist_thresh=shot_cut_thresh)
    vid_w = vid_h = 0
    native_fps = 30.0

    for item in iter_decoded_video_frames(
        video_path,
        start_sec=start_sec,
        end_sec=end_sec,
        max_frames=max_frames,
        stream_info_out=stream_info,
    ):
        idx = int(item["index"])
        bgr = item["bgr"]
        rel_sec = float(item["rel_sec"])
        native_fps = float(item["native_fps"])
        w, h = int(item["width"]), int(item["height"])

        if duet_tracker is None:
            vid_w, vid_h = w, h
            duet_tracker = DualPersonTracker(frame_w=vid_w, frame_h=vid_h)

        is_cut, _, _ = cut_detector.update(bgr, idx)
        if is_cut:
            duet_tracker.notify_shot_cut()

        bboxes = wb.det_model(bgr)
        bb_a, st_a, bb_b, st_b = duet_tracker.update(bboxes)

        batch_boxes: List[List[float]] = []
        slot_indices: Dict[str, int] = {}
        for slot_key, bb in (("a", bb_a), ("b", bb_b)):
            if bb is not None:
                slot_indices[slot_key] = len(batch_boxes)
                batch_boxes.append(list(bb))

        pose_k3_batch = pose_sc_batch = pose_k2_batch = None
        if batch_boxes:
            pose_k3_batch, pose_sc_batch, _, pose_k2_batch = wb.pose_model(bgr, bboxes=batch_boxes)

        for slot_key, bb, status in (("a", bb_a, st_a), ("b", bb_b, st_b)):
            buf = buffers[slot_key]
            frame_k3 = np.zeros((133, 3), dtype=np.float32)
            frame_k2 = np.zeros((133, 2), dtype=np.float32)
            frame_sc = np.zeros((133,), dtype=np.float32)
            frame_bb = np.zeros((4,), dtype=np.float32)
            is_det = False

            if slot_key in slot_indices and pose_k3_batch is not None:
                bi = slot_indices[slot_key]
                cand_k3 = pose_k3_batch[bi].astype(np.float32)
                cand_k2 = pose_k2_batch[bi].astype(np.float32)
                cand_sc = pose_sc_batch[bi].astype(np.float32)
                if status == "lost_stale":
                    if float(np.mean(cand_sc[BODY_INDICES])) >= 0.30:
                        frame_k3, frame_k2, frame_sc = cand_k3, cand_k2, (cand_sc * 0.85).astype(np.float32)
                        frame_bb = np.array(bb, dtype=np.float32)
                        is_det = True
                        buf["last_k3"], buf["last_k2"], buf["last_bb"] = frame_k3, frame_k2, frame_bb
                    elif buf["last_k3"] is not None:
                        frame_k3, frame_k2, frame_bb = buf["last_k3"].copy(), buf["last_k2"].copy(), buf["last_bb"].copy()
                else:
                    frame_k3, frame_k2, frame_sc = cand_k3, cand_k2, cand_sc
                    frame_bb = np.array(bb, dtype=np.float32)
                    is_det = True
                    buf["last_k3"], buf["last_k2"], buf["last_bb"] = frame_k3, frame_k2, frame_bb
            elif buf["last_k3"] is not None:
                frame_k3, frame_k2, frame_bb = buf["last_k3"].copy(), buf["last_k2"].copy(), buf["last_bb"].copy()

            is_fb = bool(is_det and float(min(frame_sc[15], frame_sc[16])) >= 0.25 and float(min(frame_sc[11], frame_sc[12])) >= 0.25)
            buf["k3"].append(frame_k3)
            buf["k2"].append(frame_k2)
            buf["sc"].append(frame_sc)
            buf["bb"].append(frame_bb)
            buf["det"].append(is_det)
            buf["fb"].append(is_fb)

        timestamps_list.append(rel_sec)
        shot_cut_list.append(is_cut)

    n_frames = len(timestamps_list)
    if n_frames == 0:
        raise RuntimeError(f"Decoded 0 video frames from {video_path}")

    timestamps = np.array(timestamps_list, dtype=np.float64)
    shot_cut_mask = np.array(shot_cut_list, dtype=bool)
    eff_fps = native_fps if target_fps <= 0.0 else float(target_fps)
    first_pts_sec = float(stream_info.get("first_pts_sec", 0.0))
    last_pts_sec = float(stream_info.get("last_pts_sec", first_pts_sec + timestamps[-1]))
    rot_deg = int(stream_info.get("rotation_deg", 0))

    saved_audio_path: Optional[Path] = None
    if extract_audio:
        target_audio = audio_out if audio_out is not None else output_a_npz.with_suffix(".wav")
        saved_audio_path = extract_audio_wav(
            video_path,
            target_audio,
            win_start_sec=first_pts_sec,
            win_end_sec=last_pts_sec + (1.0 / max(1.0, native_fps)),
        )

    out_metas: Dict[str, dict] = {}
    for slot_key, out_npz in (("a", output_a_npz), ("b", output_b_npz)):
        buf = buffers[slot_key]
        k3 = np.stack(buf["k3"], axis=0)
        k2 = np.stack(buf["k2"], axis=0)
        sc = np.stack(buf["sc"], axis=0)
        bb = np.stack(buf["bb"], axis=0)
        det = np.array(buf["det"], dtype=bool)
        fb = np.array(buf["fb"], dtype=bool)
        if int(det.sum()) == 0:
            raise RuntimeError(
                f"Duet extraction detected 0 frames for dancer '{slot_key.upper()}' in {video_path}. "
                "Verify two dancers are visible or use solo extraction."
            )
        first_v = int(np.argmax(det))
        if first_v > 0:
            k3[:first_v], k2[:first_v], bb[:first_v] = k3[first_v], k2[first_v], bb[first_v]
        out_npz.parent.mkdir(parents=True, exist_ok=True)
        np.savez_compressed(
            out_npz,
            keypoints_3d=k3,
            keypoints_2d=k2,
            scores=sc,
            bboxes=bb,
            detected_mask=det,
            shot_cut_mask=shot_cut_mask,
            full_body_mask=fb,
            timestamps=timestamps,
            fps=np.float64(eff_fps),
            native_fps=np.float64(native_fps),
            target_fps=np.float64(eff_fps),
            first_pts_sec=np.float64(first_pts_sec),
            rotation_deg=np.int32(rot_deg),
            video_size=np.array([vid_w, vid_h], dtype=np.int32),
        )
        qual = compute_quality_report(sc, det, timestamps, native_fps, video_path=video_path, shot_cut_mask=shot_cut_mask, full_body_mask=fb)
        out_metas[slot_key] = {
            "output_npz": str(out_npz.resolve()),
            "detected_frames": int(det.sum()),
            "detection_rate": qual["detection_rate"],
            "mean_body_score": qual["mean_body_score"],
            "mean_hand_score": qual["mean_hand_score"],
            "mean_face_score": qual["mean_face_score"],
        }

    duet_meta = {
        "mode": "duet",
        "video_path": str(video_path.resolve()),
        "audio_path": str(saved_audio_path.resolve()) if saved_audio_path is not None else None,
        "fps": round(eff_fps, 4),
        "native_fps": round(native_fps, 4),
        "frame_count": n_frames,
        "dancer_a": out_metas["a"],
        "dancer_b": out_metas["b"],
        "elapsed_seconds": round(time.perf_counter() - t_start, 3),
    }
    meta_path = output_a_npz.with_name(f"{output_a_npz.stem}_duet_extract.json")
    meta_path.write_text(json.dumps(duet_meta, indent=2), encoding="utf-8")
    return duet_meta


def main() -> int:
    parser = argparse.ArgumentParser(description="Extract 133 whole-body 3D keypoints from local video via RTMW3D-x CUDA.")
    parser.add_argument("--video", type=Path, required=True, help="Input local video (.mp4/.mov/.webm).")
    parser.add_argument("--output", type=Path, required=True, help="Output intermediate .npz path (or Dancer A path in --duet mode).")
    parser.add_argument("--duet", action="store_true", help="Extract two simultaneous dancers (Dancer A & Dancer B) in a single batched pass.")
    parser.add_argument("--output-b", type=Path, default=None, help="Output .npz path for Dancer B when using --duet.")
    parser.add_argument("--fps", type=float, default=0.0, help="Target output FPS (0 = keep true native video FPS).")
    parser.add_argument("--max-frames", type=int, default=0, help="Optional frame cap (0 = full video).")
    parser.add_argument("--start", type=float, default=0.0, help="Optional trim start time in seconds.")
    parser.add_argument("--end", type=float, default=0.0, help="Optional trim end time in seconds (0 = until end).")
    parser.add_argument("--person-index", type=int, default=0, help="Rank index of person to track (area * centrality).")
    parser.add_argument("--seed-bbox", type=str, default=None, help="Optional initial tracking bbox `x,y,w,h` in pixels.")
    parser.add_argument("--cache-dir", type=Path, default=None, help="Cached ONNX model directory.")
    parser.add_argument("--device", type=str, default="cuda", choices=["cuda", "cpu"], help="Inference device.")
    parser.add_argument("--no-audio", action="store_true", help="Disable paired audio extraction.")
    parser.add_argument("--audio-out", type=Path, default=None, help="Explicit path for extracted paired .wav.")
    parser.add_argument("--offline", action="store_true", help="Do not download weights; require cached ONNX files.")
    parser.add_argument("--skeleton-mp4", type=Path, default=None, help="Optional streaming skeleton overlay MP4 output.")
    parser.add_argument("--quality-json", type=Path, default=None, help="Optional explicit path for quality JSON report.")
    parser.add_argument("--shot-cut-thresh", type=float, default=0.42, help="Shot-cut histogram diff threshold (0 disables cut reset).")
    args = parser.parse_args()

    if args.duet:
        out_b = args.output_b if args.output_b is not None else args.output.with_name(f"{args.output.stem}_dancerB.npz")
        run_duet_extraction(
            video_path=args.video,
            output_a_npz=args.output,
            output_b_npz=out_b,
            target_fps=args.fps,
            max_frames=args.max_frames,
            start_sec=args.start,
            end_sec=args.end,
            cache_dir=args.cache_dir,
            device=args.device,
            extract_audio=not args.no_audio,
            audio_out=args.audio_out,
            offline=args.offline,
            shot_cut_thresh=args.shot_cut_thresh,
        )
        return 0

    run_extraction(
        video_path=args.video,
        output_npz=args.output,
        target_fps=args.fps,
        max_frames=args.max_frames,
        start_sec=args.start,
        end_sec=args.end,
        person_index=args.person_index,
        seed_bbox=args.seed_bbox,
        cache_dir=args.cache_dir,
        device=args.device,
        extract_audio=not args.no_audio,
        audio_out=args.audio_out,
        offline=args.offline,
        skeleton_mp4=args.skeleton_mp4,
        quality_json=args.quality_json,
        shot_cut_thresh=args.shot_cut_thresh,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
