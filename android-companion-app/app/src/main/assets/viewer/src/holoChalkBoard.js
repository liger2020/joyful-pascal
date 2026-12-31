/**
 * Roadmap #5 (C1): 3D Socratic Holo-Chalk Board & Pointing Arm IK for the Android Three.js WebView viewer.
 * Attaches directly to `sceneContext.scene` (never `studioRoomRoot` so it works across all room stages),
 * renders crisp 2-column PRO/CON chalk bullets via Canvas2D (`512x360` nominal/moderate, `256x180` severe)
 * with deterministic `THREE.Texture.dispose()`, reuses `interactivePlay.js` 2-bone arm IK (yielding to
 * held right-hand props, toys, touch reach, and AR walk), and auto-hides synchronously during AR passthrough,
 * VRMA/Solo/Group dance, and Option 1 Visible-Hands ASMR (`AsmrHeadRest`).
 * @module holoChalkBoard
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';
import { applyTwoBoneArmReach, getCharacterSpaceWorldPoint } from './interactivePlay.js';

export const VALID_HIGHLIGHT_SIDES = ['none', 'pro', 'con', 'synthesis'];

const NOMINAL_CANVAS_W = 512;
const NOMINAL_CANVAS_H = 360;
const SEVERE_CANVAS_W = 256;
const SEVERE_CANVAS_H = 180;

const RIGHT_HAND_CONFLICT_PROPS = new Set(['teacup', 'snack', 'umbrella']);
const UNSAFE_DISPLAY_CHARS_RE = /[\u0000-\u001F\u007F-\u009F\u00AD\u061C\u180E\u200B-\u200F\u2028-\u202E\u2060-\u206F\uFEFF]/g;

// In Three.js right-handed coordinates (camera at +Z looking at origin):
// -X is viewer screen-left (Miyuki's anatomical right arm side), +X is screen-right.
const SOLO_POS = new THREE.Vector3(-0.42, 1.28, 0.14);
const SOLO_ROT_Y = 0.24;
const SOLO_SIZE = { w: 0.56, h: 0.39 };

const DUO_POS = new THREE.Vector3(0.0, 1.62, -0.18);
const DUO_ROT_Y = 0.0;
const DUO_SIZE = { w: 0.72, h: 0.44 };

const _pointTargetWorld = new THREE.Vector3();

let boardRoot = null;
let canvasMesh = null;
let backplateMesh = null;
let rimMeshes = [];
let ownedGeometries = [];
let ownedMaterials = [];
let canvasMat = null;
let rimMat = null;

let canvasEl = null;
let canvasCtx = null;
let canvasTexture = null;
let canvasWidth = NOMINAL_CANVAS_W;
let canvasHeight = NOMINAL_CANVAS_H;
let textureDisposeCount = 0;

let isRequestedVisible = false;
let isEffectivelyVisible = false;
let currentState = createDefaultState();

let pointSide = 'none';
let pointBulletIndex = 0;
let pointTimerSec = 0.0;
let pointBlend = 0.0;

function createDefaultState() {
  return {
    topic: 'Socratic Debate',
    proSpeaker: 'Miyuki',
    conSpeaker: 'Hana',
    proBullets: [],
    conBullets: [],
    activeCitation: '',
    synthesisLine: '',
    highlightSide: 'none',
    highlightBulletIndex: 0,
    statusBadge: 'SOCRATIC CHALKBOARD',
    proAccentHex: '#5CD6F2',
    conAccentHex: '#34D399',
    isDuoLayout: false,
  };
}

function sanitizeText(raw, maxLen) {
  const cleaned = String(raw || '')
    .replace(/[\r\n\t]+/g, ' ')
    .replace(UNSAFE_DISPLAY_CHARS_RE, '')
    .replace(/\s{2,}/g, ' ')
    .trim();
  if (cleaned.length <= maxLen) return cleaned;
  return `${cleaned.slice(0, Math.max(1, maxLen - 3)).trimEnd()}...`;
}

function sanitizeHexColor(raw, fallback) {
  const s = String(raw || '').trim();
  if (/^#[0-9a-fA-F]{6}$/.test(s)) return s.toUpperCase();
  return fallback;
}

export function sanitizeHighlightSide(raw) {
  const clean = String(raw || 'none').trim().toLowerCase();
  return VALID_HIGHLIGHT_SIDES.includes(clean) ? clean : 'none';
}

function resolveTargetCanvasDims() {
  if (viewerState.performanceTier === 'severe') {
    return { w: SEVERE_CANVAS_W, h: SEVERE_CANVAS_H };
  }
  return { w: NOMINAL_CANVAS_W, h: NOMINAL_CANVAS_H };
}

function disposeCanvasTextureOnly() {
  if (canvasTexture) {
    if (typeof canvasTexture.dispose === 'function') {
      canvasTexture.dispose();
    }
    textureDisposeCount++;
    canvasTexture = null;
  }
  if (canvasMat) {
    canvasMat.map = null;
    canvasMat.needsUpdate = true;
  }
}

function ensureCanvasTexture(forceRecreate = false) {
  const { w, h } = resolveTargetCanvasDims();
  if (!forceRecreate && canvasTexture && canvasEl && canvasCtx && canvasWidth === w && canvasHeight === h) {
    return true;
  }

  disposeCanvasTextureOnly();
  canvasWidth = w;
  canvasHeight = h;

  if (typeof document !== 'undefined' && typeof document.createElement === 'function') {
    const nextEl = document.createElement('canvas');
    nextEl.width = w;
    nextEl.height = h;
    const nextCtx = nextEl.getContext ? nextEl.getContext('2d') : null;
    if (!nextCtx) {
      canvasEl = null;
      canvasCtx = null;
      return false;
    }
    canvasEl = nextEl;
    canvasCtx = nextCtx;
    canvasTexture = new THREE.CanvasTexture(canvasEl);
    canvasTexture.colorSpace = THREE.SRGBColorSpace;
    canvasTexture.minFilter = THREE.LinearFilter;
    canvasTexture.magFilter = THREE.LinearFilter;
    canvasTexture.wrapS = THREE.ClampToEdgeWrapping;
    canvasTexture.wrapT = THREE.ClampToEdgeWrapping;
    if (canvasMat) {
      canvasMat.map = canvasTexture;
      canvasMat.needsUpdate = true;
    }
    return true;
  }
  return false;
}

function ensureBoardMesh() {
  if (boardRoot) {
    if (sceneContext.scene && boardRoot.parent !== sceneContext.scene) {
      sceneContext.scene.add(boardRoot);
    }
    return true;
  }
  if (!sceneContext.scene) return false;

  boardRoot = new THREE.Group();
  boardRoot.name = 'HoloChalkBoardRoot';

  ensureCanvasTexture(false);

  const canvasGeo = new THREE.PlaneGeometry(1, 1);
  canvasMat = new THREE.MeshBasicMaterial({
    color: 0xf2f2f2,
    map: canvasTexture || null,
    transparent: false,
    toneMapped: false,
  });
  canvasMesh = new THREE.Mesh(canvasGeo, canvasMat);
  canvasMesh.name = 'HoloChalkBoardCanvas';
  canvasMesh.position.set(0, 0, 0.008);
  boardRoot.add(canvasMesh);

  const backGeo = new THREE.BoxGeometry(1, 1, 0.012);
  const backMat = new THREE.MeshBasicMaterial({ color: 0x101c2c });
  backplateMesh = new THREE.Mesh(backGeo, backMat);
  backplateMesh.name = 'HoloChalkBoardBackplate';
  backplateMesh.position.set(0, 0, -0.002);
  boardRoot.add(backplateMesh);

  const rimGeo = new THREE.BoxGeometry(1, 1, 1);
  rimMat = new THREE.MeshBasicMaterial({ color: 0x52c8e8 });
  rimMeshes = [];
  for (const rimName of ['RimTop', 'RimBottom', 'RimLeft', 'RimRight']) {
    const rim = new THREE.Mesh(rimGeo, rimMat);
    rim.name = `HoloChalkBoard_${rimName}`;
    boardRoot.add(rim);
    rimMeshes.push(rim);
  }

  ownedGeometries = [canvasGeo, backGeo, rimGeo];
  ownedMaterials = [canvasMat, backMat, rimMat];

  sceneContext.scene.add(boardRoot);
  applyBoardLayout();
  return true;
}

function applyBoardLayout() {
  if (!boardRoot) return;
  const duo = Boolean(currentState.isDuoLayout);
  const pos = duo ? DUO_POS : SOLO_POS;
  const size = duo ? DUO_SIZE : SOLO_SIZE;
  const rimThick = duo ? 0.013 : 0.010;
  const rimDepth = 0.016;

  boardRoot.position.copy(pos);
  boardRoot.rotation.set(0, duo ? DUO_ROT_Y : SOLO_ROT_Y, 0);

  if (canvasMesh) {
    canvasMesh.scale.set(size.w, size.h, 1);
  }
  if (backplateMesh) {
    backplateMesh.scale.set(size.w + rimThick * 1.5, size.h + rimThick * 1.5, 1);
  }
  if (rimMeshes.length === 4) {
    rimMeshes[0].position.set(0, size.h * 0.5 + rimThick * 0.5, 0.002);
    rimMeshes[0].scale.set(size.w + rimThick * 2, rimThick, rimDepth);
    rimMeshes[1].position.set(0, -(size.h * 0.5 + rimThick * 0.5), 0.002);
    rimMeshes[1].scale.set(size.w + rimThick * 2, rimThick, rimDepth);
    rimMeshes[2].position.set(-(size.w * 0.5 + rimThick * 0.5), 0, 0.002);
    rimMeshes[2].scale.set(rimThick, size.h, rimDepth);
    rimMeshes[3].position.set(size.w * 0.5 + rimThick * 0.5, 0, 0.002);
    rimMeshes[3].scale.set(rimThick, size.h, rimDepth);
  }
  if (rimMat) {
    const accentHex = currentState.highlightSide === 'con'
      ? currentState.conAccentHex
      : currentState.proAccentHex;
    rimMat.color.set(accentHex);
  }
}

function wrapCanvasText(ctx, text, maxWidth, maxLines) {
  const tokens = String(text || '').split(' ').filter(Boolean);
  const lines = [];
  let current = '';

  const pushEllipsized = (line) => {
    const safe = line.length > 3 ? `${line.slice(0, -3).trimEnd()}...` : line;
    lines[maxLines - 1] = safe;
  };

  for (let i = 0; i < tokens.length; i++) {
    const tok = tokens[i];
    const candidate = current ? `${current} ${tok}` : tok;
    if (ctx.measureText(candidate).width <= maxWidth) {
      current = candidate;
      continue;
    }

    if (current) {
      lines.push(current);
      if (lines.length >= maxLines) {
        pushEllipsized(lines[maxLines - 1]);
        return lines;
      }
      current = '';
    }

    // Character-level fallback wrap for CJK text or unbroken long identifiers
    if (ctx.measureText(tok).width > maxWidth) {
      let chunk = '';
      for (const ch of tok) {
        const nextChunk = chunk + ch;
        if (chunk && ctx.measureText(nextChunk).width > maxWidth) {
          lines.push(chunk);
          if (lines.length >= maxLines) {
            pushEllipsized(lines[maxLines - 1]);
            return lines;
          }
          chunk = ch;
        } else {
          chunk = nextChunk;
        }
      }
      current = chunk;
    } else {
      current = tok;
    }
  }

  if (current && lines.length < maxLines) lines.push(current);
  return lines;
}

function renderChalkBoardCanvas(forceRecreate = false) {
  if (!ensureCanvasTexture(forceRecreate) || !canvasCtx || !canvasTexture) return;
  const ctx = canvasCtx;
  const w = canvasWidth;
  const h = canvasHeight;
  const s = w / NOMINAL_CANVAS_W;

  const grad = ctx.createLinearGradient(0, 0, 0, h);
  grad.addColorStop(0, '#0F1A28');
  grad.addColorStop(1, '#0B131E');
  ctx.fillStyle = grad;
  ctx.fillRect(0, 0, w, h);

  ctx.strokeStyle = 'rgba(66, 128, 174, 0.14)';
  ctx.lineWidth = Math.max(1, Math.round(1 * s));
  const step = Math.round(32 * s);
  for (let x = step; x < w; x += step) {
    ctx.beginPath();
    ctx.moveTo(x, 6 * s);
    ctx.lineTo(x, h - 6 * s);
    ctx.stroke();
  }
  for (let y = step; y < h; y += step) {
    ctx.beginPath();
    ctx.moveTo(6 * s, y);
    ctx.lineTo(w - 6 * s, y);
    ctx.stroke();
  }

  const pad = Math.round(14 * s);
  const proCol = currentState.proAccentHex;
  const conCol = currentState.conAccentHex;
  const borderCol = currentState.highlightSide === 'con' ? conCol : proCol;

  const hdrH = Math.round(40 * s);
  ctx.fillStyle = 'rgba(18, 32, 48, 0.96)';
  ctx.fillRect(pad, pad, w - pad * 2, hdrH);
  ctx.strokeStyle = borderCol;
  ctx.lineWidth = Math.max(1, Math.round(1.5 * s));
  ctx.strokeRect(pad, pad, w - pad * 2, hdrH);

  ctx.font = `bold ${Math.max(8, Math.round(10 * s))}px monospace`;
  const badgeText = sanitizeText(currentState.statusBadge, 18).toUpperCase();
  const badgeW = Math.min(Math.round(150 * s), Math.round(ctx.measureText(badgeText).width + 16 * s));
  const badgeH = Math.round(20 * s);
  const badgeX = w - pad - badgeW - Math.round(8 * s);
  const badgeY = pad + Math.round((hdrH - badgeH) * 0.5);
  ctx.fillStyle = 'rgba(28, 52, 74, 0.95)';
  ctx.fillRect(badgeX, badgeY, badgeW, badgeH);
  ctx.strokeStyle = borderCol;
  ctx.strokeRect(badgeX, badgeY, badgeW, badgeH);
  ctx.fillStyle = borderCol;
  ctx.textBaseline = 'middle';
  ctx.fillText(badgeText, badgeX + Math.round(7 * s), badgeY + badgeH * 0.5, badgeW - Math.round(10 * s));

  ctx.font = `bold ${Math.max(10, Math.round(13 * s))}px monospace`;
  ctx.fillStyle = '#E6F0F6';
  const titleMaxW = Math.max(60, badgeX - (pad + Math.round(18 * s)));
  ctx.fillText(
    sanitizeText(currentState.topic, 42).toUpperCase(),
    pad + Math.round(10 * s),
    pad + hdrH * 0.5,
    titleMaxW
  );

  const contentTop = pad + hdrH + Math.round(10 * s);
  const footerH = Math.round(50 * s);
  const contentH = Math.max(80, h - contentTop - footerH - Math.round(18 * s));
  const colGap = Math.round(12 * s);
  const colW = Math.floor((w - pad * 2 - colGap) * 0.5);

  drawColumn(
    ctx, pad, contentTop, colW, contentH, s,
    `PRO | ${sanitizeText(currentState.proSpeaker, 14).toUpperCase()}`,
    currentState.proBullets,
    proCol,
    currentState.highlightSide === 'pro',
    currentState.highlightBulletIndex
  );
  drawColumn(
    ctx, pad + colW + colGap, contentTop, colW, contentH, s,
    `CON | ${sanitizeText(currentState.conSpeaker, 14).toUpperCase()}`,
    currentState.conBullets,
    conCol,
    currentState.highlightSide === 'con',
    currentState.highlightBulletIndex
  );

  const footerY = h - footerH - pad;
  const synthHi = currentState.highlightSide === 'synthesis';
  ctx.fillStyle = synthHi ? 'rgba(34, 58, 82, 0.96)' : 'rgba(17, 29, 44, 0.96)';
  ctx.fillRect(pad, footerY, w - pad * 2, footerH);
  ctx.strokeStyle = synthHi ? '#FCD34D' : 'rgba(236, 200, 96, 0.65)';
  ctx.lineWidth = Math.max(1, Math.round((synthHi ? 2 : 1.2) * s));
  ctx.strokeRect(pad, footerY, w - pad * 2, footerH);

  ctx.textBaseline = 'top';
  ctx.font = `bold ${Math.max(8, Math.round(10 * s))}px monospace`;
  ctx.fillStyle = '#ECC860';
  const citeLabel = currentState.activeCitation
    ? `EVIDENCE: ${sanitizeText(currentState.activeCitation, 52)}`
    : 'EVIDENCE: [STUDY VAULT]';
  ctx.fillText(citeLabel, pad + Math.round(8 * s), footerY + Math.round(7 * s), w - pad * 2 - Math.round(16 * s));

  ctx.font = `${Math.max(8, Math.round(10 * s))}px monospace`;
  ctx.fillStyle = '#DCE8F0';
  const synthLabel = currentState.synthesisLine
    ? `SYNTHESIS: ${sanitizeText(currentState.synthesisLine, 68)}`
    : 'ASK PROOF, CHALLENGE CLAIM, OR VOTE WINNER.';
  ctx.fillText(synthLabel, pad + Math.round(8 * s), footerY + Math.round(25 * s), w - pad * 2 - Math.round(16 * s));

  canvasTexture.needsUpdate = true;
}

function drawColumn(ctx, x, y, w, h, s, header, bullets, accent, isHighlighted, hiIndex) {
  const hdrH = Math.round(22 * s);
  ctx.fillStyle = isHighlighted ? 'rgba(32, 58, 82, 0.95)' : 'rgba(18, 30, 44, 0.92)';
  ctx.fillRect(x, y, w, hdrH);
  ctx.strokeStyle = accent;
  ctx.lineWidth = Math.max(1, Math.round((isHighlighted ? 2 : 1) * s));
  ctx.strokeRect(x, y, w, hdrH);
  ctx.fillStyle = accent;
  ctx.fillRect(x + Math.round(4 * s), y + Math.round(4 * s), Math.round(4 * s), hdrH - Math.round(8 * s));
  ctx.textBaseline = 'middle';
  ctx.font = `bold ${Math.max(8, Math.round(10 * s))}px monospace`;
  ctx.fillText(header, x + Math.round(13 * s), y + hdrH * 0.5, w - Math.round(18 * s));

  const cardsTop = y + hdrH + Math.round(6 * s);
  const availH = Math.max(40, h - hdrH - Math.round(6 * s));
  const gap = Math.round(5 * s);
  const cardH = Math.floor((availH - gap * 2) / 3);
  const safeBullets = Array.isArray(bullets) ? bullets : [];
  const activeIdx = hiIndex >= 0
    ? Math.min(2, Math.max(0, hiIndex))
    : Math.max(0, Math.min(2, safeBullets.length - 1));

  ctx.textBaseline = 'top';
  ctx.font = `${Math.max(8, Math.round(9.5 * s))}px monospace`;
  const lineH = Math.round(12 * s);

  for (let i = 0; i < 3; i++) {
    const cy = cardsTop + i * (cardH + gap);
    const txt = i < safeBullets.length ? sanitizeText(safeBullets[i], 110) : '';
    const hl = isHighlighted && i === activeIdx;
    ctx.fillStyle = hl ? 'rgba(36, 62, 88, 0.96)' : (txt ? 'rgba(20, 34, 52, 0.92)' : 'rgba(15, 25, 38, 0.65)');
    ctx.fillRect(x, cy, w, cardH);
    ctx.strokeStyle = hl ? accent : 'rgba(92, 134, 172, 0.35)';
    ctx.lineWidth = Math.max(1, Math.round((hl ? 2 : 1) * s));
    ctx.strokeRect(x, cy, w, cardH);

    if (txt) {
      ctx.fillStyle = hl ? '#F2F8FC' : '#C8DCEB';
      const lines = wrapCanvasText(ctx, txt, w - Math.round(14 * s), 3);
      for (let l = 0; l < lines.length; l++) {
        ctx.fillText(lines[l], x + Math.round(7 * s), cy + Math.round(6 * s) + l * lineH, w - Math.round(14 * s));
      }
    }
  }
}

function isBlockedByHigherPriority() {
  const isAsmr = (viewerState.hasExplicitActivity && viewerState.currentActivity === 'AsmrHeadRest') ||
    viewerState.currentActionName === 'Desk_HeadRest_ASMR_Loop';
  const isAr = Boolean(viewerState.isArPassthrough) || viewerState.currentEnvironmentPreset === 'AR Desk Mode';
  if (isAsmr || isAr) return true;
  if (viewerState.isVrmaDanceActive || viewerState.isSoloPracticeDanceActive) return true;
  if (viewerState.groupDance?.isActive) return true;
  return false;
}

function isRightArmBusyWithInteractivePlay() {
  if (viewerState.arWalk?.isWalking) return true;
  const play = viewerState.interactivePlay;
  if (!play) return false;
  if (play.activeToy && play.activeToy !== 'none') return true;
  if (play.activeTouchZone === 'handRight') return true;
  if (play.activeProp && RIGHT_HAND_CONFLICT_PROPS.has(play.activeProp)) return true;
  return false;
}

/**
 * Synchronously aligns 3D Holo-Chalk Board visibility and scene parenting with active companion modes.
 */
export function syncHoloChalkBoardVisibility() {
  if (boardRoot && sceneContext.scene && boardRoot.parent !== sceneContext.scene) {
    sceneContext.scene.add(boardRoot);
  }
  const blocked = isBlockedByHigherPriority();
  isEffectivelyVisible = isRequestedVisible && !blocked;
  viewerState.holoChalkVisible = isEffectivelyVisible;
  if (boardRoot) {
    boardRoot.visible = isEffectivelyVisible;
  }
  if (!isEffectivelyVisible) {
    clearHoloChalkPointing();
  }
  return isEffectivelyVisible;
}

/**
 * Updates and displays the 3D Holo-Chalk Board from a JSON string or state object.
 * @param {string|object} stateJsonOrObj
 * @returns {boolean}
 */
export function setHoloChalkBoard(stateJsonOrObj) {
  let payload = stateJsonOrObj;
  if (typeof stateJsonOrObj === 'string') {
    const trimmed = stateJsonOrObj.trim();
    if (!trimmed) return false;
    try {
      payload = JSON.parse(trimmed);
    } catch (_err) {
      return false;
    }
  }
  if (!payload || typeof payload !== 'object') return false;

  const proArr = Array.isArray(payload.proBullets)
    ? payload.proBullets.slice(0, 3).map((b) => sanitizeText(b, 140)).filter(Boolean)
    : [];
  const conArr = Array.isArray(payload.conBullets)
    ? payload.conBullets.slice(0, 3).map((b) => sanitizeText(b, 140)).filter(Boolean)
    : [];

  currentState = {
    topic: sanitizeText(payload.topic || 'Socratic Debate', 96),
    proSpeaker: sanitizeText(payload.proSpeaker || 'Miyuki', 24),
    conSpeaker: sanitizeText(payload.conSpeaker || 'Hana', 24),
    proBullets: proArr,
    conBullets: conArr,
    activeCitation: sanitizeText(payload.activeCitation || '', 96),
    synthesisLine: sanitizeText(payload.synthesisLine || '', 140),
    highlightSide: sanitizeHighlightSide(payload.highlightSide),
    highlightBulletIndex: Number.isFinite(Number(payload.highlightBulletIndex))
      ? Math.max(0, Math.min(2, Math.trunc(Number(payload.highlightBulletIndex))))
      : 0,
    statusBadge: sanitizeText(payload.statusBadge || 'SOCRATIC DEBATE', 24),
    proAccentHex: sanitizeHexColor(payload.proAccentHex, '#5CD6F2'),
    conAccentHex: sanitizeHexColor(payload.conAccentHex, '#34D399'),
    isDuoLayout: Boolean(payload.isDuoLayout),
  };

  isRequestedVisible = true;
  ensureBoardMesh();
  applyBoardLayout();
  renderChalkBoardCanvas(false);
  return syncHoloChalkBoardVisibility();
}

/**
 * Hides the 3D Holo-Chalk Board and releases pointing IK cleanly.
 */
export function clearHoloChalkBoard() {
  isRequestedVisible = false;
  isEffectivelyVisible = false;
  viewerState.holoChalkVisible = false;
  clearHoloChalkPointing();
  if (boardRoot) {
    boardRoot.visible = false;
  }
}

/**
 * Triggers a smooth 2-bone arm IK pointing gesture toward the highlighted chalkboard column.
 * Honors `viewerState.interactiveIkEnabled` and yields to active right-hand props/toys/walk.
 * @param {string} side
 * @param {number} [bulletIndex=0]
 * @param {number} [durationSec=2.8]
 * @returns {boolean}
 */
export function pointAtHoloChalk(side, bulletIndex = 0, durationSec = 2.8) {
  if (!syncHoloChalkBoardVisibility() || isRightArmBusyWithInteractivePlay()) return false;
  const cleanSide = sanitizeHighlightSide(side);
  pointSide = cleanSide === 'none' ? 'pro' : cleanSide;
  pointBulletIndex = Number.isFinite(Number(bulletIndex))
    ? Math.max(0, Math.min(2, Math.trunc(Number(bulletIndex))))
    : 0;
  const dur = Number(durationSec);
  pointTimerSec = Number.isFinite(dur) ? THREE.MathUtils.clamp(dur, 0.4, 8.0) : 2.8;
  return true;
}

export function clearHoloChalkPointing() {
  pointSide = 'none';
  pointTimerSec = 0.0;
  pointBlend = 0.0;
}

export function registerHoloChalkHooks() {
  viewerState.clearHoloChalkPointingFn = clearHoloChalkPointing;
}

/**
 * Thermal tier callback invoked from `bridge.setPerformanceTier`.
 * Re-allocates the CanvasTexture (`512x360` <-> `256x180`) with deterministic prior disposal.
 */
export function applyHoloChalkThermalProfile() {
  const { w, h } = resolveTargetCanvasDims();
  if (canvasWidth !== w || canvasHeight !== h) {
    ensureCanvasTexture(true);
    if (isRequestedVisible) {
      renderChalkBoardCanvas(false);
    }
  }
  if (!viewerState.interactiveIkEnabled) {
    clearHoloChalkPointing();
  }
}

export function handleHoloChalkContextLost() {
  clearHoloChalkPointing();
  disposeCanvasTextureOnly();
}

export function handleHoloChalkContextRestored() {
  if (isRequestedVisible) {
    ensureBoardMesh();
    renderChalkBoardCanvas(true);
    syncHoloChalkBoardVisibility();
  }
}

/**
 * Per-frame Holo-Chalk Board visibility sync, gentle hover motion, and 2-bone arm pointing IK step.
 * @param {number} dt
 * @param {number} elapsedTime
 */
export function updateHoloChalkBoard(dt, elapsedTime) {
  syncHoloChalkBoardVisibility();
  if (!isEffectivelyVisible || !boardRoot) return;

  const basePos = currentState.isDuoLayout ? DUO_POS : SOLO_POS;
  boardRoot.position.y = basePos.y + Math.sin(elapsedTime * 1.8) * 0.004;

  if (pointTimerSec > 0) {
    pointTimerSec = Math.max(0, pointTimerSec - dt);
  }
  if (isRightArmBusyWithInteractivePlay()) {
    pointBlend = 0.0;
    return;
  }

  const goalBlend = (pointTimerSec > 0 && viewerState.interactiveIkEnabled) ? 1.0 : 0.0;
  pointBlend = THREE.MathUtils.lerp(pointBlend, goalBlend, Math.min(1.0, dt * 10.0));
  if (pointBlend < 0.008 && goalBlend === 0.0) {
    pointBlend = 0.0;
    return;
  }

  let localX;
  let localY;
  let localZ;
  if (currentState.isDuoLayout) {
    localX = pointSide === 'pro' ? -0.26 : (pointSide === 'con' ? -0.14 : -0.20);
    localY = pointSide === 'synthesis' ? 1.40 : (1.50 - pointBulletIndex * 0.05);
    localZ = 0.12;
  } else {
    // Solo board sits on screen-left (-X): PRO is left column (further -X), CON is right column (closer to center)
    localX = pointSide === 'pro' ? -0.31 : (pointSide === 'con' ? -0.19 : -0.25);
    localY = pointSide === 'synthesis' ? 1.12 : (1.30 - pointBulletIndex * 0.06);
    localZ = 0.28;
  }
  getCharacterSpaceWorldPoint(localX, localY, localZ, _pointTargetWorld);
  applyTwoBoneArmReach('right', _pointTargetWorld, pointBlend);
}

/**
 * Releases all runtime Three.js geometries, materials, and CanvasTexture cleanly.
 */
export function disposeHoloChalkBoard() {
  clearHoloChalkBoard();
  disposeCanvasTextureOnly();
  for (const geo of ownedGeometries) {
    if (geo && typeof geo.dispose === 'function') geo.dispose();
  }
  for (const mat of ownedMaterials) {
    if (mat && typeof mat.dispose === 'function') mat.dispose();
  }
  ownedGeometries = [];
  ownedMaterials = [];
  if (boardRoot && boardRoot.parent) {
    boardRoot.parent.remove(boardRoot);
  }
  boardRoot = null;
  canvasMesh = null;
  backplateMesh = null;
  rimMeshes = [];
  canvasMat = null;
  rimMat = null;
  canvasEl = null;
  canvasCtx = null;
}

export function getHoloChalkBoardDiagnostics() {
  const size = currentState.isDuoLayout ? DUO_SIZE : SOLO_SIZE;
  return {
    isRequestedVisible,
    isEffectivelyVisible,
    isDuoLayout: Boolean(currentState.isDuoLayout),
    canvasWidth,
    canvasHeight,
    highlightSide: currentState.highlightSide,
    pointSide,
    pointTimerSec,
    pointBlend,
    textureDisposeCount,
    boardPosition: boardRoot
      ? { x: boardRoot.position.x, y: boardRoot.position.y, z: boardRoot.position.z }
      : { x: SOLO_POS.x, y: SOLO_POS.y, z: SOLO_POS.z },
    boardSize: { w: size.w, h: size.h },
  };
}
