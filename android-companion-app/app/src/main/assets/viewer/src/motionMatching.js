/**
 * Round 2 (#40 / U7): Lightweight JS CPU Motion Matching (24D static KD-tree),
 * exact SO(3) critically-damped spring inertializer, and per-foot Surface Contact IK
 * matching `tests/golden/u7_motion_matching_depth_ik_vectors.json` & Shared Core C#.
 * Zero circular ES imports (imports only 'three' and './state.js').
 * @module motionMatching
 */
import * as THREE from 'three';
import { viewerState } from './state.js';

export const FEATURE_DIM = 24;
export const FEATURE_WEIGHTS = Object.freeze([
  1.4, 1.4, 1.8, 1.8, 1.5, 1.5,
  1.2, 1.2, 1.5, 1.5, 1.3, 1.3,
  1.6, 1.6,
  1.0, 1.0, 1.2, 1.0, 1.0, 1.2,
  0.9, 0.9,
  1.8, 1.8,
]);
export const CONTINUATION_BIAS = 0.08;
export const DEFAULT_HALF_LIFE_SEC = 0.22;
export const MAX_ANKLE_SLOPE_DEG = 22.0;
export const MAX_PELVIS_DROP_M = 0.18;
const FOUR_LN2 = 4.0 * Math.LN2;
const LEAF_SIZE = 16;

export const LOCOMOTION_BONES = Object.freeze([
  'hips',
  'spine',
  'chest',
  'leftUpperLeg',
  'leftLowerLeg',
  'leftFoot',
  'rightUpperLeg',
  'rightLowerLeg',
  'rightFoot',
  'leftUpperArm',
  'leftLowerArm',
  'rightUpperArm',
  'rightLowerArm',
  'head',
]);

function sanitizeFinite(v, fallback = 0) {
  const n = Number(v);
  return Number.isFinite(n) ? n : fallback;
}

/**
 * Exact scalar critically-damped spring step toward zero matching u7_motion_matching_depth_ik_vectors.json.
 * @returns {[number, number]} [xNew, vNew]
 */
export function dampSpringExact(x, v, halfLife = DEFAULT_HALF_LIFE_SEC, dt = 1 / 60) {
  const sx = sanitizeFinite(x, 0);
  const sv = sanitizeFinite(v, 0);
  const sdt = sanitizeFinite(dt, 0);
  const shl = sanitizeFinite(halfLife, DEFAULT_HALF_LIFE_SEC);
  if (sdt <= 0) return [sx, sv];
  if (shl <= 1e-6) return [0, 0];
  const y = FOUR_LN2 / shl;
  const eydt = Math.exp(-y * sdt);
  const j1 = sv + sx * y;
  return [eydt * (sx + j1 * sdt), eydt * (sv - j1 * y * sdt)];
}

export function clampSurfaceContactMetrics(rootY, leftSurfaceY, rightSurfaceY, normal, weight = 1.0) {
  let nx = sanitizeFinite(normal && normal[0], 0);
  let ny = sanitizeFinite(normal && normal[1], 1);
  let nz = sanitizeFinite(normal && normal[2], 0);
  const mag = Math.hypot(nx, ny, nz);
  if (mag < 1e-6) { nx = 0; ny = 1; nz = 0; } else { nx /= mag; ny /= mag; nz /= mag; }
  if (ny < 0) { nx = -nx; ny = -ny; nz = -nz; }
  const w = THREE.MathUtils.clamp(sanitizeFinite(weight, 1), 0, 1);
  const minDelta = Math.min(sanitizeFinite(leftSurfaceY, rootY) - rootY, sanitizeFinite(rightSurfaceY, rootY) - rootY);
  const pelvisDrop = THREE.MathUtils.clamp(minDelta, -MAX_PELVIS_DROP_M, 0) * w;
  const safeNy = Math.max(ny, 1e-5);
  const pitchDeg = THREE.MathUtils.clamp(THREE.MathUtils.radToDeg(Math.atan2(nz, safeNy)), -MAX_ANKLE_SLOPE_DEG, MAX_ANKLE_SLOPE_DEG);
  const rollDeg = THREE.MathUtils.clamp(THREE.MathUtils.radToDeg(Math.atan2(-nx, safeNy)), -MAX_ANKLE_SLOPE_DEG, MAX_ANKLE_SLOPE_DEG);
  return { pelvisDrop, pitchDeg, rollDeg };
}

/**
 * Pure JS static KD-tree over weighted 24-dim feature vectors (leaf size 16).
 */
export class MotionFeatureKdTreeJs {
  constructor(weights = FEATURE_WEIGHTS) {
    this.dim = weights.length;
    this.weights = Float32Array.from(weights);
    this.weighted = new Float32Array(0);
    this.indices = new Int32Array(0);
    this.nodes = [];
    this.frameCount = 0;
    this.weightedQuery = new Float32Array(this.dim);
    this._stackNode = new Int32Array(64);
    this._stackLb = new Float32Array(64);
  }

  build(rawFeatureRows) {
    const n = Array.isArray(rawFeatureRows) ? rawFeatureRows.length : 0;
    this.frameCount = n;
    this.nodes = [];
    if (n <= 0) {
      this.weighted = new Float32Array(0);
      this.indices = new Int32Array(0);
      return;
    }
    this.weighted = new Float32Array(n * this.dim);
    const idxArr = new Array(n);
    for (let i = 0; i < n; i++) {
      idxArr[i] = i;
      const row = rawFeatureRows[i];
      const base = i * this.dim;
      for (let d = 0; d < this.dim; d++) {
        this.weighted[base + d] = sanitizeFinite(row[d], 0) * this.weights[d];
      }
    }
    const buildRec = (start, count) => {
      const myIdx = this.nodes.length;
      this.nodes.push(null);
      if (count <= LEAF_SIZE) {
        this.nodes[myIdx] = { splitDim: -1, splitVal: 0, left: start, right: count };
        return myIdx;
      }
      let bestDim = 0;
      let bestSpread = -1;
      for (let d = 0; d < this.dim; d++) {
        let mn = Infinity;
        let mx = -Infinity;
        for (let i = start; i < start + count; i++) {
          const v = this.weighted[idxArr[i] * this.dim + d];
          if (v < mn) mn = v;
          if (v > mx) mx = v;
        }
        if (mx - mn > bestSpread) { bestSpread = mx - mn; bestDim = d; }
      }
      if (bestSpread <= 1e-6) {
        this.nodes[myIdx] = { splitDim: -1, splitVal: 0, left: start, right: count };
        return myIdx;
      }
      const slice = idxArr.slice(start, start + count).sort(
        (a, b) => this.weighted[a * this.dim + bestDim] - this.weighted[b * this.dim + bestDim]
      );
      for (let i = 0; i < count; i++) idxArr[start + i] = slice[i];
      const mid = start + (count >> 1);
      const splitVal = this.weighted[idxArr[mid] * this.dim + bestDim];
      const left = buildRec(start, mid - start);
      const right = buildRec(mid, start + count - mid);
      this.nodes[myIdx] = { splitDim: bestDim, splitVal, left, right };
      return myIdx;
    };
    buildRec(0, n);
    this.indices = Int32Array.from(idxArr);
  }

  _sqDist(frameIdx) {
    const base = frameIdx * this.dim;
    let sum = 0;
    for (let d = 0; d < this.dim; d++) {
      const diff = this.weighted[base + d] - this.weightedQuery[d];
      sum += diff * diff;
    }
    return sum;
  }

  queryNearest(rawQuery, preferredIdx = -1, continuationBias = CONTINUATION_BIAS) {
    if (this.frameCount <= 0 || this.nodes.length === 0) {
      return { index: -1, cost: Infinity, nodesVisited: 0 };
    }
    for (let d = 0; d < this.dim; d++) {
      this.weightedQuery[d] = sanitizeFinite(rawQuery[d], 0) * this.weights[d];
    }
    const bias = Math.max(0, sanitizeFinite(continuationBias, 0));
    let bestIdx = -1;
    let bestDistSq = Infinity;
    if (preferredIdx >= 0 && preferredIdx < this.frameCount) {
      const prefDist = Math.sqrt(this._sqDist(preferredIdx));
      const biased = Math.max(0, prefDist - bias);
      bestIdx = preferredIdx;
      bestDistSq = biased * biased;
    }

    let sp = 0;
    this._stackNode[sp] = 0;
    this._stackLb[sp] = 0;
    sp++;
    let nodesVisited = 0;
    while (sp > 0) {
      sp--;
      const nodeIdx = this._stackNode[sp];
      const lb = this._stackLb[sp];
      if (lb > bestDistSq) continue;
      nodesVisited++;
      const node = this.nodes[nodeIdx];
      if (node.splitDim < 0) {
        const end = node.left + node.right;
        for (let k = node.left; k < end; k++) {
          const cand = this.indices[k];
          if (cand === preferredIdx) continue;
          const dSq = this._sqDist(cand);
          if (dSq < bestDistSq) {
            bestDistSq = dSq;
            bestIdx = cand;
          }
        }
        continue;
      }
      const diff = this.weightedQuery[node.splitDim] - node.splitVal;
      const planeSq = diff * diff;
      const farLb = Math.max(lb, planeSq);
      const nearChild = diff <= 0 ? node.left : node.right;
      const farChild = diff <= 0 ? node.right : node.left;
      if (farLb <= bestDistSq && sp + 1 < this._stackNode.length) {
        this._stackNode[sp] = farChild;
        this._stackLb[sp] = farLb;
        sp++;
      }
      if (sp < this._stackNode.length) {
        this._stackNode[sp] = nearChild;
        this._stackLb[sp] = lb;
        sp++;
      }
    }
    return { index: bestIdx, cost: Math.sqrt(Math.max(0, bestDistSq)), nodesVisited };
  }
}

function predictLocalTrajPos(speed, yawRateRad, horizon) {
  if (Math.abs(yawRateRad) < 1e-4) return [0, speed * horizon];
  const th = yawRateRad * horizon;
  const r = speed / yawRateRad;
  return [r * (1 - Math.cos(th)), r * Math.sin(th)];
}

function predictLocalFacing(yawRateRad, horizon) {
  const th = yawRateRad * horizon;
  return [Math.sin(th), Math.cos(th)];
}

function buildDefaultJsBank() {
  const specs = [
    ['Idle', 1.2, true, 0.0, 0.0, 0.0, 0.0],
    ['WalkStart', 0.65, false, 0.08, 0.68, 0.0, 0.78],
    ['WalkSlow', 1.45, true, 0.40, 0.40, 0.0, 0.58],
    ['WalkNormal', 1.18, true, 0.68, 0.68, 0.0, 0.96],
    ['WalkBrisk', 0.96, true, 1.05, 1.05, 0.0, 1.15],
    ['TurnLeft', 0.90, true, 0.04, 0.04, -140.0, 0.24],
    ['TurnRight', 0.90, true, 0.04, 0.04, 140.0, 0.24],
    ['Pivot90', 0.80, false, 0.50, 0.60, 110.0, 0.72],
    ['StopLeft', 0.55, false, 0.65, 0.0, 0.0, 0.45],
  ];

  const frames = [];
  const features = [];
  for (let c = 0; c < specs.length; c++) {
    const [tag, dur, loop, sp0, sp1, yawDeg, strScale] = specs[c];
    const startIdx = frames.length;
    const count = Math.max(8, Math.round(dur * 30));
    const yawRad = THREE.MathUtils.degToRad(yawDeg);
    for (let f = 0; f < count; f++) {
      const u = count > 1 ? f / (loop ? count : (count - 1)) : 0;
      const speed = THREE.MathUtils.lerp(sp0, sp1, u);
      const phase = u * Math.PI * 2;
      const s = Math.sin(phase);
      const cs = Math.cos(phase);
      const w = THREE.MathUtils.clamp(strScale * (tag === 'StopLeft' ? (1 - u) : 1), 0, 1.25);
      const lKneeEnv = Math.pow(0.5 + 0.5 * cs, 2);
      const rKneeEnv = Math.pow(0.5 - 0.5 * cs, 2);
      const turnBank = THREE.MathUtils.clamp(yawDeg / 180, -1, 1);

      // 14 bone Euler triplets [rx, ry, rz] in radians (matching applyCharacterWorldDelta sign conventions)
      const thighAmp = 0.34 * w;
      const kneeAmp = 0.48 * w;
      const eulers = [
        [0.02 * w, s * 0.06 * w + turnBank * 0.06, cs * 0.022 * w], // hips
        [0.03 * w, -s * 0.05 * w + turnBank * 0.07, -cs * 0.018 * w], // spine
        [0.015 * w, -s * 0.04 * w + turnBank * 0.08, 0], // chest
        [-s * thighAmp, turnBank * 0.08 * lKneeEnv, 0], // leftUpperLeg
        [lKneeEnv * kneeAmp + 0.05 * w, 0, 0], // leftLowerLeg
        [-lKneeEnv * 0.16 * w, 0, 0], // leftFoot
        [s * thighAmp, turnBank * 0.08 * rKneeEnv, 0], // rightUpperLeg
        [rKneeEnv * kneeAmp + 0.05 * w, 0, 0], // rightLowerLeg
        [-rKneeEnv * 0.16 * w, 0, 0], // rightFoot
        [s * 0.22 * w, 0, 0], // leftUpperArm
        [-Math.pow(0.5 - 0.5 * s, 2) * 0.22 * w, 0, 0], // leftLowerArm
        [-s * 0.22 * w, 0, 0], // rightUpperArm
        [-Math.pow(0.5 + 0.5 * s, 2) * 0.22 * w, 0, 0], // rightLowerArm
        [-0.01 * w, turnBank * 0.14, -turnBank * 0.04], // head
      ];

      const lowSpd = speed < 0.06 && Math.abs(yawDeg) < 15;
      const lContact = lowSpd ? 1.0 : THREE.MathUtils.clamp(1.0 - Math.max(0, cs) * 2.4, 0, 1);
      const rContact = lowSpd ? 1.0 : THREE.MathUtils.clamp(1.0 - Math.max(0, -cs) * 2.4, 0, 1);
      const lfPos = [-0.088, lowSpd ? 0 : Math.max(0, cs) * 0.06 * w, s * 0.20 * w];
      const rfPos = [0.088, lowSpd ? 0 : Math.max(0, -cs) * 0.06 * w, -s * 0.20 * w];
      const lfVz = lowSpd ? 0 : cs * speed * 1.1;
      const rfVz = lowSpd ? 0 : -cs * speed * 1.1;

      const p0 = predictLocalTrajPos(speed, yawRad, 0.20);
      const p1 = predictLocalTrajPos(speed, yawRad, 0.40);
      const p2 = predictLocalTrajPos(speed, yawRad, 0.60);
      const d0 = predictLocalFacing(yawRad, 0.20);
      const d1 = predictLocalFacing(yawRad, 0.40);
      const d2 = predictLocalFacing(yawRad, 0.60);

      frames.push({
        tag,
        nextIndex: (f + 1 < count) ? (startIdx + f + 1) : (loop ? startIdx : startIdx + f),
        hipsBobY: Math.abs(cs) * 0.012 * w,
        eulers,
        lfPos,
        rfPos,
        lfVz,
        rfVz,
        lContact,
        rContact,
      });
      features.push([
        p0[0], p0[1], p1[0], p1[1], p2[0], p2[1],
        d0[0], d0[1], d1[0], d1[1], d2[0], d2[1],
        0, speed,
        lfPos[0], lfPos[1], lfPos[2], rfPos[0], rfPos[1], rfPos[2],
        lfVz, rfVz,
        lContact, rContact,
      ]);
    }
  }

  const tree = new MotionFeatureKdTreeJs(FEATURE_WEIGHTS);
  tree.build(features);
  return { frames, tree };
}

const matcherState = {
  bank: null,
  activeIndex: 0,
  frameAccumSec: 0,
  searchCooldownSec: 0.10,
  hasStarted: false,
  hasLastOutput: false,
  transitionCount: 0,
  lastCost: 0,
  lastNodesVisited: 0,
  lastPelvisDrop: 0,
  lastSlopeDeg: 0,
  queryBuf: new Float32Array(FEATURE_DIM),
  offEuler: Array.from({ length: LOCOMOTION_BONES.length }, () => new Float32Array(3)),
  velEuler: Array.from({ length: LOCOMOTION_BONES.length }, () => new Float32Array(3)),
  lastOutEuler: Array.from({ length: LOCOMOTION_BONES.length }, () => new Float32Array(3)),
  prevOutEuler: Array.from({ length: LOCOMOTION_BONES.length }, () => new Float32Array(3)),
  hasPrev: false,
  lastDt: 1 / 60,
};

function ensureBank() {
  if (!matcherState.bank) {
    matcherState.bank = buildDefaultJsBank();
  }
  return matcherState.bank;
}

export function resetMotionMatcher() {
  matcherState.activeIndex = 0;
  matcherState.frameAccumSec = 0;
  matcherState.searchCooldownSec = 0.10;
  matcherState.hasStarted = false;
  matcherState.hasLastOutput = false;
  matcherState.transitionCount = 0;
  matcherState.lastCost = 0;
  matcherState.lastNodesVisited = 0;
  matcherState.lastPelvisDrop = 0;
  matcherState.lastSlopeDeg = 0;
  matcherState.hasPrev = false;
  for (let i = 0; i < LOCOMOTION_BONES.length; i++) {
    matcherState.offEuler[i].fill(0);
    matcherState.velEuler[i].fill(0);
    matcherState.lastOutEuler[i].fill(0);
    matcherState.prevOutEuler[i].fill(0);
  }
}

/**
 * Steps JS CPU Motion Matching + critically-damped inertializer (sub-frame interpolated for 60-120Hz)
 * + character-local rotated Surface Contact IK with zero per-frame array allocations.
 */
export function stepMotionMatchedArPose(
  dt,
  desiredSpeedMps,
  desiredYawRateRad,
  blendWeight,
  boneMap,
  boneInitPositions,
  leftSurfaceSample,
  applyCharacterWorldDeltaFn,
  rootYawRad = 0.0,
  rightSurfaceSample = null
) {
  const bank = ensureBank();
  const safeDt = THREE.MathUtils.clamp(sanitizeFinite(dt, 0.016), 0, 0.08);
  const w = THREE.MathUtils.clamp(sanitizeFinite(blendWeight, 1), 0, 1);
  if (w <= 0.001) return;

  const speed = Math.max(0, sanitizeFinite(desiredSpeedMps, 0));
  const yawRate = THREE.MathUtils.clamp(sanitizeFinite(desiredYawRateRad, 0), -6.5, 6.5);

  let curFrame = bank.frames[matcherState.activeIndex];
  if (matcherState.hasStarted && curFrame) {
    matcherState.frameAccumSec += safeDt;
    while (matcherState.frameAccumSec >= 1 / 30) {
      matcherState.frameAccumSec -= 1 / 30;
      matcherState.activeIndex = curFrame.nextIndex;
      curFrame = bank.frames[matcherState.activeIndex];
    }
  }

  matcherState.searchCooldownSec += safeDt;
  if (!matcherState.hasStarted || matcherState.searchCooldownSec >= 0.10) {
    matcherState.searchCooldownSec = 0;
    const p0 = predictLocalTrajPos(speed, yawRate, 0.20);
    const p1 = predictLocalTrajPos(speed, yawRate, 0.40);
    const p2 = predictLocalTrajPos(speed, yawRate, 0.60);
    const d0 = predictLocalFacing(yawRate, 0.20);
    const d1 = predictLocalFacing(yawRate, 0.40);
    const d2 = predictLocalFacing(yawRate, 0.60);
    const q = matcherState.queryBuf;
    q[0] = p0[0]; q[1] = p0[1]; q[2] = p1[0]; q[3] = p1[1]; q[4] = p2[0]; q[5] = p2[1];
    q[6] = d0[0]; q[7] = d0[1]; q[8] = d1[0]; q[9] = d1[1]; q[10] = d2[0]; q[11] = d2[1];
    q[12] = 0; q[13] = speed;
    q[14] = curFrame.lfPos[0]; q[15] = curFrame.lfPos[1]; q[16] = curFrame.lfPos[2];
    q[17] = curFrame.rfPos[0]; q[18] = curFrame.rfPos[1]; q[19] = curFrame.rfPos[2];
    q[20] = curFrame.lfVz; q[21] = curFrame.rfVz;
    q[22] = curFrame.lContact; q[23] = curFrame.rContact;

    const match = bank.tree.queryNearest(q, matcherState.hasStarted ? matcherState.activeIndex : -1, CONTINUATION_BIAS);
    matcherState.lastCost = match.cost;
    matcherState.lastNodesVisited = match.nodesVisited;
    if (match.index >= 0 && match.index !== matcherState.activeIndex) {
      const nextF = bank.frames[match.index];
      const followF = bank.frames[nextF.nextIndex];
      if (matcherState.hasLastOutput) {
        const invDt = matcherState.hasPrev && matcherState.lastDt > 1e-4 ? (1 / matcherState.lastDt) : 0;
        for (let b = 0; b < LOCOMOTION_BONES.length; b++) {
          for (let a = 0; a < 3; a++) {
            const srcV = invDt > 0 ? THREE.MathUtils.clamp((matcherState.lastOutEuler[b][a] - matcherState.prevOutEuler[b][a]) * invDt, -6, 6) : 0;
            const dstV = THREE.MathUtils.clamp((followF.eulers[b][a] - nextF.eulers[b][a]) * 30, -6, 6);
            matcherState.offEuler[b][a] = matcherState.lastOutEuler[b][a] - nextF.eulers[b][a];
            matcherState.velEuler[b][a] = srcV - dstV;
          }
        }
        matcherState.transitionCount++;
      }
      matcherState.activeIndex = match.index;
      matcherState.frameAccumSec = 0;
      curFrame = nextF;
    }
    matcherState.hasStarted = true;
  }

  // Sub-frame interpolation between curFrame and curFrame.nextIndex for silky 60-120Hz animation
  const nextFrame = bank.frames[curFrame.nextIndex] || curFrame;
  const subAlpha = THREE.MathUtils.clamp(matcherState.frameAccumSec * 30, 0, 1);

  // Rotate world surface normal into character-local frame by -rootYawRad & radially clamp total 3D tilt <= 22 deg
  const rSample = rightSurfaceSample || leftSurfaceSample;
  const lSurfY = leftSurfaceSample && leftSurfaceSample.isValid ? sanitizeFinite(leftSurfaceSample.heightY, 0) : 0;
  const rSurfY = rSample && rSample.isValid ? sanitizeFinite(rSample.heightY, 0) : lSurfY;
  const rawN = leftSurfaceSample && leftSurfaceSample.isValid && Array.isArray(leftSurfaceSample.normal)
    ? leftSurfaceSample.normal
    : [0, 1, 0];
  const cy = Math.cos(sanitizeFinite(rootYawRad, 0));
  const sy = Math.sin(sanitizeFinite(rootYawRad, 0));
  const localNormal = [cy * rawN[0] - sy * rawN[2], rawN[1], sy * rawN[0] + cy * rawN[2]];
  const contact = clampSurfaceContactMetrics(0, lSurfY, rSurfY, localNormal, w);
  let pitchDeg = contact.pitchDeg;
  let rollDeg = contact.rollDeg;
  const slopeMag = Math.hypot(pitchDeg, rollDeg);
  if (slopeMag > MAX_ANKLE_SLOPE_DEG) {
    const scale = MAX_ANKLE_SLOPE_DEG / slopeMag;
    pitchDeg *= scale;
    rollDeg *= scale;
  }
  matcherState.lastPelvisDrop = contact.pelvisDrop;
  matcherState.lastSlopeDeg = Math.min(MAX_ANKLE_SLOPE_DEG, slopeMag);

  const interpHipsBobY = THREE.MathUtils.lerp(curFrame.hipsBobY, nextFrame.hipsBobY, subAlpha);
  const interpLContact = THREE.MathUtils.lerp(curFrame.lContact, nextFrame.lContact, subAlpha);
  const interpRContact = THREE.MathUtils.lerp(curFrame.rContact, nextFrame.rContact, subAlpha);

  if (boneMap && boneMap['hips'] && boneInitPositions && boneInitPositions['hips']) {
    boneMap['hips'].position.y = Math.max(
      0.35,
      boneInitPositions['hips'].y + interpHipsBobY * w + contact.pelvisDrop
    );
  }

  // Subtle knee-bend compensation matching pelvis drop so feet remain grounded on downhill ramps
  const dropKneeCompRad = Math.min(0.45, Math.abs(contact.pelvisDrop) * 2.2);
  const anklePitchRad = THREE.MathUtils.degToRad(pitchDeg);
  const ankleRollRad = THREE.MathUtils.degToRad(rollDeg);

  for (let b = 0; b < LOCOMOTION_BONES.length; b++) {
    const offArr = matcherState.offEuler[b];
    const velArr = matcherState.velEuler[b];
    const lastArr = matcherState.lastOutEuler[b];
    const prevArr = matcherState.prevOutEuler[b];
    const tgtA = curFrame.eulers[b];
    const tgtB = nextFrame.eulers[b];

    if (matcherState.hasLastOutput) {
      prevArr[0] = lastArr[0];
      prevArr[1] = lastArr[1];
      prevArr[2] = lastArr[2];
    }

    for (let a = 0; a < 3; a++) {
      const [nx, nv] = dampSpringExact(offArr[a], velArr[a], DEFAULT_HALF_LIFE_SEC, safeDt);
      offArr[a] = nx;
      velArr[a] = nv;
      lastArr[a] = THREE.MathUtils.lerp(tgtA[a], tgtB[a], subAlpha) + nx;
    }

    const boneName = LOCOMOTION_BONES[b];
    let rx = lastArr[0] * w;
    let ry = lastArr[1] * w;
    let rz = lastArr[2] * w;
    if (boneName === 'leftUpperLeg' || boneName === 'rightUpperLeg') {
      rx -= dropKneeCompRad * 0.45;
    } else if (boneName === 'leftLowerLeg' || boneName === 'rightLowerLeg') {
      rx += dropKneeCompRad;
    } else if (boneName === 'leftFoot') {
      rx += anklePitchRad * interpLContact * w;
      rz += ankleRollRad * interpLContact * w;
    } else if (boneName === 'rightFoot') {
      rx += anklePitchRad * interpRContact * w;
      rz += ankleRollRad * interpRContact * w;
    }
    if (typeof applyCharacterWorldDeltaFn === 'function') {
      applyCharacterWorldDeltaFn(boneName, rx, ry, rz);
    }
  }
  if (matcherState.hasLastOutput) matcherState.hasPrev = true;
  matcherState.hasLastOutput = true;
  if (safeDt > 1e-4) matcherState.lastDt = safeDt;
}

export function getMotionMatchingDiagnostics() {
  const bank = ensureBank();
  const active = bank.frames[matcherState.activeIndex] || bank.frames[0];
  return {
    frameCount: bank.frames.length,
    activeIndex: matcherState.activeIndex,
    activeTag: active ? active.tag : 'Idle',
    lastCost: matcherState.lastCost,
    lastNodesVisited: matcherState.lastNodesVisited,
    transitionCount: matcherState.transitionCount,
    pelvisDrop: matcherState.lastPelvisDrop,
    slopeDeg: matcherState.lastSlopeDeg,
  };
}
