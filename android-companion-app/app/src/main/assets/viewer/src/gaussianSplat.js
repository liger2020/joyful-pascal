/**
 * Offline Three.js 3D Gaussian Splatting (.splat / binary little-endian .ply) parser,
 * procedural cozy lantern alcove fallback, static RGBA32F DataTexture (NearestFilter)
 * and 14x-faster same-origin Web Worker back-to-front index sorter.
 * @module gaussianSplat
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';
import { notifyAndroid } from './expressions.js';

export const MAX_MOBILE_SPLATS = 200000;
const SPLAT_RECORD_BYTES = 32;
const SH_C0 = 0.28209479177387814;
const MAX_PLY_HEADER_BYTES = 65536;
const SORT_BUCKETS = 65536;
const MIN_SCALE = 0.002;
const MAX_SCALE = 5.0;
const SPLATS_PER_TEX_ROW = 256;
const SPLAT_TEX_WIDTH = SPLATS_PER_TEX_ROW * 4; // 1024 RGBA32F texels wide (4 texels/splat)
const WORKER_SORT_THRESHOLD = 2048;

const PLY_TYPE_SIZES = Object.freeze(Object.assign(Object.create(null), {
  float: 4,
  float32: 4,
  double: 8,
  float64: 8,
  uchar: 1,
  uint8: 1,
  char: 1,
  int8: 1,
  ushort: 2,
  uint16: 2,
  short: 2,
  int16: 2,
  uint: 4,
  uint32: 4,
  int: 4,
  int32: 4,
}));

// Module-owned persistent buffers for zero per-frame GC during camera sorting
const sortState = {
  count: 0,
  capacity: 0,
  generation: 0,
  srcPos: null,
  srcScale: null,
  srcRot: null,
  srcColor: null,
  sortedIndices: null,
  spareIndices: null,
  splatTexture: null,
  splatTexHeight: 1,
  depths: null,
  buckets: null,
  counts: new Uint32Array(SORT_BUCKETS),
  offsets: new Uint32Array(SORT_BUCKETS),
  mesh: null,
  geometry: null,
  material: null,
  attrIndex: null,
  worker: null,
  workerFailed: false,
  workerBusy: false,
  workerPendingPose: null,
  workerCompletedSorts: 0,
  lastCamPos: new THREE.Vector3(NaN, NaN, NaN),
  lastCamDir: new THREE.Vector3(NaN, NaN, NaN),
  dirtySort: true,
};

const _camDir = new THREE.Vector3();
const _camPos = new THREE.Vector3();

const SPLAT_VERTEX_SHADER = `
attribute float aSplatIndex;

uniform sampler2D uSplatTex;
uniform vec2 uTexSize;

varying vec4 vColor;
varying vec2 vLocalUv;

vec3 rotateByQuat(vec3 v, vec4 q) {
  vec3 t = 2.0 * cross(q.xyz, v);
  return v + q.w * t + cross(q.xyz, t);
}

void main() {
  float idx = floor(aSplatIndex + 0.5);
  float row = floor(idx / 256.0);
  float colBase = (idx - row * 256.0) * 4.0;
  float v = (row + 0.5) / uTexSize.y;

  vec3 aCenter = texture2D(uSplatTex, vec2((colBase + 0.5) / uTexSize.x, v)).xyz;
  vec3 aScale  = texture2D(uSplatTex, vec2((colBase + 1.5) / uTexSize.x, v)).xyz;
  vec4 aRot    = texture2D(uSplatTex, vec2((colBase + 2.5) / uTexSize.x, v));
  vec4 aColor  = texture2D(uSplatTex, vec2((colBase + 3.5) / uTexSize.x, v));

  vec4 mvCenter = modelViewMatrix * vec4(aCenter, 1.0);
  if (mvCenter.z > -0.05) {
    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
    vColor = vec4(0.0);
    vLocalUv = vec2(4.0);
    return;
  }

  // Rotate ellipsoid principal axes into view space and project a conservative billboard basis
  mat3 viewRot = mat3(modelViewMatrix);
  vec3 ax = viewRot * rotateByQuat(vec3(aScale.x, 0.0, 0.0), aRot);
  vec3 ay = viewRot * rotateByQuat(vec3(0.0, aScale.y, 0.0), aRot);
  vec3 az = viewRot * rotateByQuat(vec3(0.0, 0.0, aScale.z), aRot);

  float covXX = ax.x * ax.x + ay.x * ay.x + az.x * az.x + 1e-6;
  float covYY = ax.y * ax.y + ay.y * ay.y + az.y * az.y + 1e-6;
  float covXY = ax.x * ax.y + ay.x * ay.y + az.x * az.y;

  float trace = covXX + covYY;
  float detTerm = sqrt(max(0.0, (covXX - covYY) * (covXX - covYY) * 0.25 + covXY * covXY));
  float lambda1 = max(1e-6, 0.5 * trace + detTerm);
  float lambda2 = max(1e-6, 0.5 * trace - detTerm);

  vec2 majorAxis = abs(covXY) > 1e-6
    ? normalize(vec2(lambda1 - covYY, covXY))
    : (covXX >= covYY ? vec2(1.0, 0.0) : vec2(0.0, 1.0));
  vec2 minorAxis = vec2(-majorAxis.y, majorAxis.x);

  float r1 = clamp(sqrt(lambda1) * 2.5, 0.004, 1.6);
  float r2 = clamp(sqrt(lambda2) * 2.5, 0.004, 1.6);

  vec2 viewOffset = majorAxis * (position.x * r1) + minorAxis * (position.y * r2);
  vec4 mvPos = mvCenter + vec4(viewOffset, 0.0, 0.0);
  gl_Position = projectionMatrix * mvPos;

  vLocalUv = position.xy * 2.5;
  vColor = aColor;
}
`;

const SPLAT_FRAGMENT_SHADER = `
precision mediump float;

varying vec4 vColor;
varying vec2 vLocalUv;

void main() {
  float r2 = dot(vLocalUv, vLocalUv);
  if (r2 > 6.25) discard;
  float alpha = vColor.a * exp(-0.5 * r2);
  if (alpha < 0.004) discard;
  gl_FragColor = vec4(vColor.rgb, alpha);
}
`;

function clampFinite(v, minV, maxV, fallback) {
  if (!Number.isFinite(v)) return fallback;
  return v < minV ? minV : (v > maxV ? maxV : v);
}

function normalizeQuat(rx, ry, rz, rw, out, offset) {
  const len = Math.hypot(rx, ry, rz, rw);
  if (!Number.isFinite(len) || len < 1e-6) {
    out[offset] = 0;
    out[offset + 1] = 0;
    out[offset + 2] = 0;
    out[offset + 3] = 1;
    return;
  }
  const inv = 1.0 / len;
  out[offset] = rx * inv;
  out[offset + 1] = ry * inv;
  out[offset + 2] = rz * inv;
  out[offset + 3] = rw * inv;
}

function computeOpacityWeightedRoomColor(colors, count) {
  let sumR = 0;
  let sumG = 0;
  let sumB = 0;
  let sumW = 0;
  for (let i = 0; i < count; i++) {
    const o = i * 4;
    const a = colors[o + 3];
    if (a <= 0.002) continue;
    sumR += colors[o] * a;
    sumG += colors[o + 1] * a;
    sumB += colors[o + 2] * a;
    sumW += a;
  }
  if (sumW <= 1e-4) {
    return new THREE.Color(0.55, 0.48, 0.62);
  }
  return new THREE.Color(
    THREE.MathUtils.clamp(sumR / sumW, 0.0, 1.0),
    THREE.MathUtils.clamp(sumG / sumW, 0.0, 1.0),
    THREE.MathUtils.clamp(sumB / sumW, 0.0, 1.0)
  );
}

function readPlyScalar(view, offset, typeName) {
  switch (typeName) {
    case 'float':
    case 'float32':
      return view.getFloat32(offset, true);
    case 'double':
    case 'float64':
      return view.getFloat64(offset, true);
    case 'uchar':
    case 'uint8':
      return view.getUint8(offset);
    case 'char':
    case 'int8':
      return view.getInt8(offset);
    case 'ushort':
    case 'uint16':
      return view.getUint16(offset, true);
    case 'short':
    case 'int16':
      return view.getInt16(offset, true);
    case 'uint':
    case 'uint32':
      return view.getUint32(offset, true);
    case 'int':
    case 'int32':
      return view.getInt32(offset, true);
    default:
      return 0;
  }
}

/**
 * Parses standard Antimatter15 binary .splat payload (32 bytes/splat) with mobile stride decimation.
 * @param {ArrayBuffer} arrayBuffer
 * @returns {{count: number, positions: Float32Array, scales: Float32Array, rotations: Float32Array, colors: Float32Array, roomColor: THREE.Color}}
 */
export function parseSplatBuffer(arrayBuffer) {
  if (!arrayBuffer || arrayBuffer.byteLength < SPLAT_RECORD_BYTES) {
    throw new Error('Empty or truncated .splat buffer');
  }
  if ((arrayBuffer.byteLength % SPLAT_RECORD_BYTES) !== 0) {
    throw new Error(`Invalid .splat byte length (${arrayBuffer.byteLength})`);
  }

  const rawCount = Math.floor(arrayBuffer.byteLength / SPLAT_RECORD_BYTES);
  const stride = Math.max(1, Math.ceil(rawCount / MAX_MOBILE_SPLATS));
  const maxKept = Math.min(MAX_MOBILE_SPLATS, Math.ceil(rawCount / stride));

  const positions = new Float32Array(maxKept * 3);
  const scales = new Float32Array(maxKept * 3);
  const rotations = new Float32Array(maxKept * 4);
  const colors = new Float32Array(maxKept * 4);

  const view = new DataView(arrayBuffer);
  const bytes = new Uint8Array(arrayBuffer);
  let kept = 0;

  for (let i = 0; i < rawCount && kept < MAX_MOBILE_SPLATS; i += stride) {
    const off = i * SPLAT_RECORD_BYTES;
    const px = view.getFloat32(off, true);
    const py = view.getFloat32(off + 4, true);
    const pz = view.getFloat32(off + 8, true);
    if (!Number.isFinite(px) || !Number.isFinite(py) || !Number.isFinite(pz)) continue;
    if (Math.abs(px) > 1000 || Math.abs(py) > 1000 || Math.abs(pz) > 1000) continue;

    const a = bytes[off + 27] / 255.0;
    if (a <= 0.002) continue;

    const o3 = kept * 3;
    const o4 = kept * 4;
    positions[o3] = px;
    positions[o3 + 1] = py;
    positions[o3 + 2] = pz;

    scales[o3] = clampFinite(view.getFloat32(off + 12, true), MIN_SCALE, MAX_SCALE, 0.04);
    scales[o3 + 1] = clampFinite(view.getFloat32(off + 16, true), MIN_SCALE, MAX_SCALE, 0.04);
    scales[o3 + 2] = clampFinite(view.getFloat32(off + 20, true), MIN_SCALE, MAX_SCALE, 0.04);

    colors[o4] = bytes[off + 24] / 255.0;
    colors[o4 + 1] = bytes[off + 25] / 255.0;
    colors[o4 + 2] = bytes[off + 26] / 255.0;
    colors[o4 + 3] = a;

    const rw = (bytes[off + 28] - 128.0) / 128.0;
    const rx = (bytes[off + 29] - 128.0) / 128.0;
    const ry = (bytes[off + 30] - 128.0) / 128.0;
    const rz = (bytes[off + 31] - 128.0) / 128.0;
    normalizeQuat(rx, ry, rz, rw, rotations, o4);
    kept++;
  }

  if (kept === 0) {
    throw new Error('No valid Gaussian splats found in .splat buffer');
  }

  const finalPos = kept === maxKept ? positions : positions.subarray(0, kept * 3);
  const finalScales = kept === maxKept ? scales : scales.subarray(0, kept * 3);
  const finalRot = kept === maxKept ? rotations : rotations.subarray(0, kept * 4);
  const finalColors = kept === maxKept ? colors : colors.subarray(0, kept * 4);

  return {
    count: kept,
    positions: new Float32Array(finalPos),
    scales: new Float32Array(finalScales),
    rotations: new Float32Array(finalRot),
    colors: new Float32Array(finalColors),
    roomColor: computeOpacityWeightedRoomColor(finalColors, kept),
  };
}

/**
 * Parses a binary little-endian 3DGS .ply payload with mobile stride decimation.
 * @param {ArrayBuffer} arrayBuffer
 * @returns {{count: number, positions: Float32Array, scales: Float32Array, rotations: Float32Array, colors: Float32Array, roomColor: THREE.Color}}
 */
export function parsePlyBuffer(arrayBuffer) {
  if (!arrayBuffer || arrayBuffer.byteLength < 32) {
    throw new Error('Empty or truncated .ply buffer');
  }
  const bytes = new Uint8Array(arrayBuffer);
  const headerScanLimit = Math.min(bytes.length, MAX_PLY_HEADER_BYTES);
  const decoder = new TextDecoder('ascii');
  const headerSlice = decoder.decode(bytes.subarray(0, headerScanLimit));
  const endMatch = /(?:^|\r?\n)end_header(?:\r?\n|$)/.exec(headerSlice);
  if (!endMatch) {
    throw new Error('Invalid .ply header: missing end_header');
  }

  const endMarker = endMatch.index + (endMatch[0].startsWith('\r') ? 2 : (endMatch[0].startsWith('\n') ? 1 : 0));
  const dataOffset = endMatch.index + endMatch[0].length;

  const lines = headerSlice.slice(0, endMarker).split(/\r?\n/);
  if (lines.length === 0 || lines[0].trim() !== 'ply') {
    throw new Error('Invalid .ply magic header');
  }

  let isBinaryLE = false;
  let inVertexElement = false;
  let seenVertexElement = false;
  let currentElementCount = 0;
  let currentElementStride = 0;
  let precedingBytes = 0;
  let vertexCount = 0;
  let vertexStride = 0;
  const propMap = Object.create(null);

  for (let i = 1; i < lines.length; i++) {
    const line = lines[i].trim();
    if (!line || line.startsWith('comment')) continue;
    const parts = line.split(/\s+/);
    if (parts[0] === 'format') {
      if (parts[1] === 'binary_little_endian') {
        isBinaryLE = true;
      }
    } else if (parts[0] === 'element' && parts.length >= 3) {
      if (!seenVertexElement && currentElementCount > 0 && currentElementStride > 0) {
        precedingBytes += currentElementCount * currentElementStride;
        if (!Number.isSafeInteger(precedingBytes) || precedingBytes < 0) {
          throw new Error('Invalid .ply element byte offset');
        }
      }
      const elName = parts[1];
      if (!/^\d+$/.test(parts[2])) {
        throw new Error('Invalid element count in .ply header');
      }
      const elCount = Number(parts[2]);
      if (!Number.isSafeInteger(elCount) || elCount < 0) {
        throw new Error('Invalid element count in .ply header');
      }
      if (elName === 'vertex') {
        if (seenVertexElement) {
          throw new Error('Duplicate vertex element in .ply header');
        }
        inVertexElement = true;
        seenVertexElement = true;
        vertexCount = elCount;
        vertexStride = 0;
      } else {
        inVertexElement = false;
        currentElementCount = elCount;
        currentElementStride = 0;
      }
    } else if (parts[0] === 'property' && parts.length >= 3) {
      if (parts[1] === 'list') {
        if (!seenVertexElement || inVertexElement) {
          throw new Error('Unsupported list property before or inside vertex element in .ply');
        }
        continue;
      }
      const typeName = parts[1].toLowerCase();
      const propName = parts[2];
      if (propName === '__proto__' || propName === 'constructor' || propName === 'prototype') {
        throw new Error(`Disallowed .ply property name: ${propName}`);
      }
      if (!Object.prototype.hasOwnProperty.call(PLY_TYPE_SIZES, typeName)) {
        throw new Error(`Unsupported .ply property type: ${typeName}`);
      }
      const byteSize = PLY_TYPE_SIZES[typeName];
      if (inVertexElement) {
        propMap[propName] = { type: typeName, offset: vertexStride, size: byteSize };
        vertexStride += byteSize;
      } else if (!seenVertexElement) {
        currentElementStride += byteSize;
      }
    }
  }

  if (!isBinaryLE) {
    throw new Error('Only binary_little_endian .ply files are supported');
  }
  if (!seenVertexElement || vertexCount <= 0 || vertexStride <= 0) {
    throw new Error('Missing vertex element in .ply header');
  }
  if (!propMap.x || !propMap.y || !propMap.z) {
    throw new Error('Vertex element must define x, y, z properties');
  }

  const vertexStart = dataOffset + precedingBytes;
  const requiredBytes = vertexStart + vertexCount * vertexStride;
  if (!Number.isSafeInteger(vertexStart) || !Number.isSafeInteger(requiredBytes) || requiredBytes > arrayBuffer.byteLength) {
    throw new Error('Truncated .ply binary vertex section');
  }

  const stride = Math.max(1, Math.ceil(vertexCount / MAX_MOBILE_SPLATS));
  const maxKept = Math.min(MAX_MOBILE_SPLATS, Math.ceil(vertexCount / stride));

  const positions = new Float32Array(maxKept * 3);
  const scales = new Float32Array(maxKept * 3);
  const rotations = new Float32Array(maxKept * 4);
  const colors = new Float32Array(maxKept * 4);
  const view = new DataView(arrayBuffer);

  const hasScale = Boolean(propMap.scale_0 && propMap.scale_1 && propMap.scale_2);
  const hasRot = Boolean(propMap.rot_0 && propMap.rot_1 && propMap.rot_2 && propMap.rot_3);
  const hasShDc = Boolean(propMap.f_dc_0 && propMap.f_dc_1 && propMap.f_dc_2);
  const hasRgb = Boolean(propMap.red && propMap.green && propMap.blue);
  const hasOpacity = Boolean(propMap.opacity);

  let kept = 0;
  for (let i = 0; i < vertexCount && kept < MAX_MOBILE_SPLATS; i += stride) {
    const recOff = vertexStart + i * vertexStride;
    const px = readPlyScalar(view, recOff + propMap.x.offset, propMap.x.type);
    const py = readPlyScalar(view, recOff + propMap.y.offset, propMap.y.type);
    const pz = readPlyScalar(view, recOff + propMap.z.offset, propMap.z.type);
    if (!Number.isFinite(px) || !Number.isFinite(py) || !Number.isFinite(pz)) continue;
    if (Math.abs(px) > 1000 || Math.abs(py) > 1000 || Math.abs(pz) > 1000) continue;

    let alpha = 0.90;
    if (hasOpacity) {
      const rawOp = clampFinite(readPlyScalar(view, recOff + propMap.opacity.offset, propMap.opacity.type), -20, 20, 0);
      alpha = 1.0 / (1.0 + Math.exp(-rawOp));
    }
    if (alpha <= 0.002) continue;

    const o3 = kept * 3;
    const o4 = kept * 4;
    positions[o3] = px;
    positions[o3 + 1] = py;
    positions[o3 + 2] = pz;

    if (hasScale) {
      const s0 = Math.exp(clampFinite(readPlyScalar(view, recOff + propMap.scale_0.offset, propMap.scale_0.type), -10, 3, -3));
      const s1 = Math.exp(clampFinite(readPlyScalar(view, recOff + propMap.scale_1.offset, propMap.scale_1.type), -10, 3, -3));
      const s2 = Math.exp(clampFinite(readPlyScalar(view, recOff + propMap.scale_2.offset, propMap.scale_2.type), -10, 3, -3));
      scales[o3] = clampFinite(s0, MIN_SCALE, MAX_SCALE, 0.04);
      scales[o3 + 1] = clampFinite(s1, MIN_SCALE, MAX_SCALE, 0.04);
      scales[o3 + 2] = clampFinite(s2, MIN_SCALE, MAX_SCALE, 0.04);
    } else {
      scales[o3] = 0.04;
      scales[o3 + 1] = 0.04;
      scales[o3 + 2] = 0.04;
    }

    if (hasRot) {
      const rw = readPlyScalar(view, recOff + propMap.rot_0.offset, propMap.rot_0.type);
      const rx = readPlyScalar(view, recOff + propMap.rot_1.offset, propMap.rot_1.type);
      const ry = readPlyScalar(view, recOff + propMap.rot_2.offset, propMap.rot_2.type);
      const rz = readPlyScalar(view, recOff + propMap.rot_3.offset, propMap.rot_3.type);
      normalizeQuat(rx, ry, rz, rw, rotations, o4);
    } else {
      rotations[o4] = 0;
      rotations[o4 + 1] = 0;
      rotations[o4 + 2] = 0;
      rotations[o4 + 3] = 1;
    }

    let r = 0.72;
    let g = 0.72;
    let b = 0.76;
    if (hasShDc) {
      r = clampFinite(0.5 + SH_C0 * readPlyScalar(view, recOff + propMap.f_dc_0.offset, propMap.f_dc_0.type), 0, 1, 0.5);
      g = clampFinite(0.5 + SH_C0 * readPlyScalar(view, recOff + propMap.f_dc_1.offset, propMap.f_dc_1.type), 0, 1, 0.5);
      b = clampFinite(0.5 + SH_C0 * readPlyScalar(view, recOff + propMap.f_dc_2.offset, propMap.f_dc_2.type), 0, 1, 0.5);
    } else if (hasRgb) {
      const scaleCol = (propMap.red.type === 'uchar' || propMap.red.type === 'uint8') ? (1.0 / 255.0) : 1.0;
      r = clampFinite(readPlyScalar(view, recOff + propMap.red.offset, propMap.red.type) * scaleCol, 0, 1, 0.5);
      g = clampFinite(readPlyScalar(view, recOff + propMap.green.offset, propMap.green.type) * scaleCol, 0, 1, 0.5);
      b = clampFinite(readPlyScalar(view, recOff + propMap.blue.offset, propMap.blue.type) * scaleCol, 0, 1, 0.5);
    }

    colors[o4] = r;
    colors[o4 + 1] = g;
    colors[o4 + 2] = b;
    colors[o4 + 3] = alpha;
    kept++;
  }

  if (kept === 0) {
    throw new Error('No valid Gaussian splats found in .ply buffer');
  }

  const finalPos = kept === maxKept ? positions : positions.subarray(0, kept * 3);
  const finalScales = kept === maxKept ? scales : scales.subarray(0, kept * 3);
  const finalRot = kept === maxKept ? rotations : rotations.subarray(0, kept * 4);
  const finalColors = kept === maxKept ? colors : colors.subarray(0, kept * 4);

  return {
    count: kept,
    positions: new Float32Array(finalPos),
    scales: new Float32Array(finalScales),
    rotations: new Float32Array(finalRot),
    colors: new Float32Array(finalColors),
    roomColor: computeOpacityWeightedRoomColor(finalColors, kept),
  };
}

/**
 * Generates a lightweight deterministic ~600-splat procedural Cozy Pastel Lantern Alcove fallback.
 * @param {number} targetCount
 */
export function generateProceduralAlcoveSplats(targetCount = 600) {
  const count = Math.max(64, Math.min(2048, Math.floor(targetCount)));
  const positions = new Float32Array(count * 3);
  const scales = new Float32Array(count * 3);
  const rotations = new Float32Array(count * 4);
  const colors = new Float32Array(count * 4);

  let seed = 0x5EED3D65;
  const rand = () => {
    seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
    return seed / 4294967296;
  };

  for (let i = 0; i < count; i++) {
    const o3 = i * 3;
    const o4 = i * 4;
    let px = 0;
    let py = 0;
    let pz = -2.2;
    let sx = 0.18;
    let sy = 0.14;
    let sz = 0.18;
    let r = 0.55;
    let g = 0.45;
    let b = 0.68;
    let a = 0.72;

    if (i < count * 0.30) {
      // Warm timber & pastel rug floor
      const angle = rand() * Math.PI * 2;
      const rad = 0.45 + Math.sqrt(rand()) * 2.8;
      px = Math.cos(angle) * rad;
      pz = Math.sin(angle) * rad * 0.75 - 0.75;
      py = -0.02 + (rand() - 0.5) * 0.03;
      sx = 0.28 + rand() * 0.16;
      sy = 0.035;
      sz = 0.28 + rand() * 0.16;
      const isRug = rad < 1.5;
      r = isRug ? 0.68 + rand() * 0.10 : 0.44 + rand() * 0.08;
      g = isRug ? 0.60 + rand() * 0.08 : 0.31 + rand() * 0.06;
      b = isRug ? 0.74 + rand() * 0.08 : 0.25 + rand() * 0.06;
      a = 0.78;
    } else if (i < count * 0.72) {
      // Curved cozy alcove rear walls in twilight lavender-blue & warm plaster
      const u = rand();
      const theta = THREE.MathUtils.lerp(-Math.PI * 0.68, Math.PI * 0.68, u);
      const radius = 2.65 + (rand() - 0.5) * 0.24;
      px = Math.sin(theta) * radius;
      pz = -Math.cos(theta) * radius - 0.35;
      py = 0.12 + rand() * 2.85;
      sx = 0.26 + rand() * 0.18;
      sy = 0.24 + rand() * 0.16;
      sz = 0.12 + rand() * 0.08;
      const warmBlend = Math.max(0, 1.0 - Math.abs(px) / 2.6) * (1.0 - py / 3.2);
      r = THREE.MathUtils.lerp(0.24, 0.76, warmBlend) + (rand() - 0.5) * 0.05;
      g = THREE.MathUtils.lerp(0.27, 0.58, warmBlend) + (rand() - 0.5) * 0.05;
      b = THREE.MathUtils.lerp(0.46, 0.64, warmBlend) + (rand() - 0.5) * 0.06;
      a = 0.68;
    } else if (i < count * 0.90) {
      // Paper lanterns & warm amber fairy bokeh clusters
      const cluster = i % 5;
      const cx = (cluster - 2) * 0.92;
      const cy = 1.65 + (cluster % 2) * 0.42;
      const cz = -1.95 - (cluster % 3) * 0.28;
      px = cx + (rand() - 0.5) * 0.28;
      py = cy + (rand() - 0.5) * 0.24;
      pz = cz + (rand() - 0.5) * 0.22;
      sx = 0.08 + rand() * 0.09;
      sy = 0.10 + rand() * 0.09;
      sz = 0.08 + rand() * 0.09;
      r = 0.98;
      g = 0.76 + rand() * 0.14;
      b = 0.44 + rand() * 0.16;
      a = 0.85;
    } else {
      // Soft floating blossom & starlight accents in the upper alcove
      px = (rand() - 0.5) * 4.4;
      py = 1.85 + rand() * 1.45;
      pz = -1.4 - rand() * 1.9;
      sx = 0.06 + rand() * 0.06;
      sy = 0.06 + rand() * 0.06;
      sz = 0.06 + rand() * 0.06;
      const isMint = i % 2 === 0;
      r = isMint ? 0.55 : 0.96;
      g = isMint ? 0.92 : 0.72;
      b = isMint ? 0.82 : 0.86;
      a = 0.64;
    }

    positions[o3] = px;
    positions[o3 + 1] = py;
    positions[o3 + 2] = pz;
    scales[o3] = sx;
    scales[o3 + 1] = sy;
    scales[o3 + 2] = sz;
    rotations[o4] = 0;
    rotations[o4 + 1] = 0;
    rotations[o4 + 2] = 0;
    rotations[o4 + 3] = 1;
    colors[o4] = THREE.MathUtils.clamp(r, 0, 1);
    colors[o4 + 1] = THREE.MathUtils.clamp(g, 0, 1);
    colors[o4 + 2] = THREE.MathUtils.clamp(b, 0, 1);
    colors[o4 + 3] = THREE.MathUtils.clamp(a, 0, 1);
  }

  return {
    count,
    positions,
    scales,
    rotations,
    colors,
    roomColor: computeOpacityWeightedRoomColor(colors, count),
  };
}

function ensureSortWorker() {
  if (sortState.workerFailed || typeof Worker === 'undefined') return null;
  if (sortState.worker) return sortState.worker;
  try {
    const workerUrl = new URL('./splatSortWorker.js', import.meta.url).href;
    const worker = new Worker(workerUrl);
    worker.onmessage = (e) => {
      const msg = e.data;
      if (!msg || msg.type !== 'sorted') return;
      sortState.workerBusy = false;

      if (msg.generation === sortState.generation && msg.indices instanceof Float32Array && sortState.attrIndex) {
        // Ping-pong transferable buffer ownership for zero GC allocations
        const prevArray = sortState.sortedIndices;
        sortState.sortedIndices = msg.indices;
        if (prevArray && prevArray.length === msg.indices.length) {
          sortState.spareIndices = prevArray;
        }
        sortState.attrIndex.array = sortState.sortedIndices;
        sortState.attrIndex.needsUpdate = true;
        sortState.workerCompletedSorts++;
      }

      if (sortState.workerPendingPose) {
        const nextPose = sortState.workerPendingPose;
        sortState.workerPendingPose = null;
        dispatchWorkerSort(nextPose.cx, nextPose.cy, nextPose.cz, nextPose.dx, nextPose.dy, nextPose.dz);
      }
    };
    worker.onerror = (err) => {
      console.warn('[GaussianSplat] Worker sort unavailable, using inline fallback:', err?.message || err);
      sortState.workerFailed = true;
      sortState.workerBusy = false;
      sortState.workerPendingPose = null;
      try { worker.terminate(); } catch (_) { /* ignore */ }
      sortState.worker = null;
    };
    sortState.worker = worker;
    return worker;
  } catch (err) {
    console.warn('[GaussianSplat] Could not spawn same-origin splatSortWorker.js:', err?.message || err);
    sortState.workerFailed = true;
    return null;
  }
}

function dispatchWorkerSort(cx, cy, cz, dx, dy, dz) {
  const worker = ensureSortWorker();
  if (!worker) return false;
  if (sortState.workerBusy) {
    sortState.workerPendingPose = { cx, cy, cz, dx, dy, dz };
    return true;
  }
  sortState.workerBusy = true;
  let outBuffer = sortState.spareIndices;
  if (!outBuffer || outBuffer.length !== sortState.capacity) {
    outBuffer = new Float32Array(sortState.capacity);
  }
  sortState.spareIndices = null;
  worker.postMessage(
    {
      type: 'sort',
      generation: sortState.generation,
      cx, cy, cz, dx, dy, dz,
      outBuffer,
    },
    [outBuffer.buffer]
  );
  return true;
}

function packSplatDataTexture(data, count) {
  const texHeight = Math.max(1, Math.ceil(count / SPLATS_PER_TEX_ROW));
  const texData = new Float32Array(SPLAT_TEX_WIDTH * texHeight * 4);
  const pos = data.positions;
  const scale = data.scales;
  const rot = data.rotations;
  const col = data.colors;

  for (let i = 0; i < count; i++) {
    const i3 = i * 3;
    const i4 = i * 4;
    const base = i * 16; // 4 RGBA32F texels * 4 floats

    texData[base] = pos[i3];
    texData[base + 1] = pos[i3 + 1];
    texData[base + 2] = pos[i3 + 2];
    texData[base + 3] = 1.0;

    texData[base + 4] = scale[i3];
    texData[base + 5] = scale[i3 + 1];
    texData[base + 6] = scale[i3 + 2];
    texData[base + 7] = 0.0;

    texData[base + 8] = rot[i4];
    texData[base + 9] = rot[i4 + 1];
    texData[base + 10] = rot[i4 + 2];
    texData[base + 11] = rot[i4 + 3];

    texData[base + 12] = col[i4];
    texData[base + 13] = col[i4 + 1];
    texData[base + 14] = col[i4 + 2];
    texData[base + 15] = col[i4 + 3];
  }

  if (sortState.splatTexture) {
    sortState.splatTexture.dispose();
  }
  const tex = new THREE.DataTexture(texData, SPLAT_TEX_WIDTH, texHeight, THREE.RGBAFormat, THREE.FloatType);
  // Strict NearestFilter on RGBA32F for WebGL2 / SwiftShader safety (no OES_texture_float_linear required)
  tex.minFilter = THREE.NearestFilter;
  tex.magFilter = THREE.NearestFilter;
  tex.generateMipmaps = false;
  tex.wrapS = THREE.ClampToEdgeWrapping;
  tex.wrapT = THREE.ClampToEdgeWrapping;
  tex.needsUpdate = true;

  sortState.splatTexture = tex;
  sortState.splatTexHeight = texHeight;
  if (sortState.material) {
    sortState.material.uniforms.uSplatTex.value = tex;
    sortState.material.uniforms.uTexSize.value.set(SPLAT_TEX_WIDTH, texHeight);
  }
}

function ensureSortedBuffers(count) {
  if (sortState.capacity >= count && sortState.sortedIndices && sortState.attrIndex) {
    return;
  }
  sortState.capacity = count;
  sortState.sortedIndices = new Float32Array(count);
  sortState.spareIndices = new Float32Array(count);
  sortState.depths = new Float32Array(count);
  sortState.buckets = new Uint16Array(count);

  if (sortState.geometry) {
    sortState.geometry.dispose();
  }

  const baseQuad = new THREE.InstancedBufferGeometry();
  baseQuad.setAttribute(
    'position',
    new THREE.BufferAttribute(
      new Float32Array([
        -1, -1, 0,
        1, -1, 0,
        1, 1, 0,
        -1, 1, 0,
      ]),
      3
    )
  );
  baseQuad.setIndex([0, 1, 2, 0, 2, 3]);

  // Single 4-byte/splat index attribute (14x smaller than copying 56 bytes/splat of center+scale+rot+color)
  const attrIndex = new THREE.InstancedBufferAttribute(sortState.sortedIndices, 1);
  attrIndex.setUsage(THREE.DynamicDrawUsage);
  baseQuad.setAttribute('aSplatIndex', attrIndex);
  baseQuad.instanceCount = count;

  sortState.geometry = baseQuad;
  sortState.attrIndex = attrIndex;

  if (!sortState.material) {
    sortState.material = new THREE.ShaderMaterial({
      uniforms: {
        uSplatTex: { value: sortState.splatTexture },
        uTexSize: { value: new THREE.Vector2(SPLAT_TEX_WIDTH, sortState.splatTexHeight) },
      },
      vertexShader: SPLAT_VERTEX_SHADER,
      fragmentShader: SPLAT_FRAGMENT_SHADER,
      transparent: true,
      depthWrite: false,
      depthTest: true,
      side: THREE.DoubleSide,
      blending: THREE.NormalBlending,
    });
  }

  if (sortState.mesh) {
    sortState.mesh.geometry = baseQuad;
  } else {
    const mesh = new THREE.Mesh(baseQuad, sortState.material);
    mesh.name = 'GaussianSplatInstancedMesh';
    mesh.frustumCulled = false;
    mesh.renderOrder = -1;
    sortState.mesh = mesh;
  }
}

/**
 * Applies parsed or procedural splat data into the RGBA32F DataTexture renderer and syncs the Web Worker.
 * @param {{count: number, positions: Float32Array, scales: Float32Array, rotations: Float32Array, colors: Float32Array, roomColor?: THREE.Color}} data
 */
export function applySplatData(data) {
  const count = Math.min(MAX_MOBILE_SPLATS, data.count || 0);
  if (count <= 0) return;

  ensureSortedBuffers(count);

  sortState.generation++;
  sortState.count = count;
  sortState.srcPos = data.positions;
  sortState.srcScale = data.scales;
  sortState.srcRot = data.rotations;
  sortState.srcColor = data.colors;
  sortState.geometry.instanceCount = count;

  packSplatDataTexture(data, count);

  // Initialize identity draw order immediately so first frame renders cleanly before first sort
  for (let i = 0; i < count; i++) {
    sortState.sortedIndices[i] = i;
  }
  sortState.attrIndex.array = sortState.sortedIndices;
  sortState.attrIndex.needsUpdate = true;
  sortState.dirtySort = true;
  sortState.workerPendingPose = null;

  if (count > WORKER_SORT_THRESHOLD) {
    const worker = ensureSortWorker();
    if (worker) {
      worker.postMessage({
        type: 'init',
        generation: sortState.generation,
        count,
        positions: data.positions.subarray(0, count * 3),
      });
    }
  }

  viewerState.gaussianSplatCount = count;
  viewerState.gaussianSplatRoomColor = data.roomColor
    ? data.roomColor.clone()
    : computeOpacityWeightedRoomColor(data.colors, count);

  if (viewerState.gaussianSplatGroup && sortState.mesh && sortState.mesh.parent !== viewerState.gaussianSplatGroup) {
    viewerState.gaussianSplatGroup.add(sortState.mesh);
  }
}

/**
 * Lazily builds and caches the Gaussian Splat Room group initialized with the cozy procedural alcove fallback.
 * @returns {THREE.Group}
 */
export function ensureGaussianSplatGroup() {
  if (viewerState.gaussianSplatGroup) {
    if (sortState.count === 0) {
      applySplatData(generateProceduralAlcoveSplats(600));
    }
    if (sceneContext.scene && viewerState.gaussianSplatGroup.parent !== sceneContext.scene) {
      sceneContext.scene.add(viewerState.gaussianSplatGroup);
    }
    return viewerState.gaussianSplatGroup;
  }

  const group = new THREE.Group();
  group.name = 'GaussianSplatRoomStage';
  group.visible = false;
  viewerState.gaussianSplatGroup = group;

  applySplatData(generateProceduralAlcoveSplats(600));
  if (sortState.mesh) {
    group.add(sortState.mesh);
  }
  if (sceneContext.scene) {
    sceneContext.scene.add(group);
  }
  return group;
}

function runInlineIndexSort(cx, cy, cz, dx, dy, dz) {
  const n = sortState.count;
  const srcPos = sortState.srcPos;
  const depths = sortState.depths;
  let minD = Infinity;
  let maxD = -Infinity;

  for (let i = 0; i < n; i++) {
    const o3 = i * 3;
    const d = (srcPos[o3] - cx) * dx + (srcPos[o3 + 1] - cy) * dy + (srcPos[o3 + 2] - cz) * dz;
    depths[i] = d;
    if (d < minD) minD = d;
    if (d > maxD) maxD = d;
  }

  const span = maxD - minD;
  const invSpan = span > 1e-6 ? ((SORT_BUCKETS - 1) / span) : 0;
  const counts = sortState.counts;
  const offsets = sortState.offsets;
  const buckets = sortState.buckets;
  const sortedIndices = sortState.sortedIndices;

  counts.fill(0);
  for (let i = 0; i < n; i++) {
    const b = (SORT_BUCKETS - 1) - Math.round((depths[i] - minD) * invSpan);
    const clampedB = b < 0 ? 0 : (b >= SORT_BUCKETS ? SORT_BUCKETS - 1 : b);
    buckets[i] = clampedB;
    counts[clampedB]++;
  }

  let running = 0;
  for (let b = 0; b < SORT_BUCKETS; b++) {
    offsets[b] = running;
    running += counts[b];
  }

  for (let i = 0; i < n; i++) {
    const b = buckets[i];
    const dest = offsets[b]++;
    sortedIndices[dest] = i;
  }

  sortState.attrIndex.array = sortedIndices;
  sortState.attrIndex.needsUpdate = true;
}

/**
 * Performs O(N) 16-bit counting sort back-to-front relative to the active camera.
 * Uses inline 4B-index sort for small scenes (<= 2048 splats) and dispatches larger clouds
 * asynchronously to same-origin `./src/splatSortWorker.js` for silky 60 FPS mobile orbiting.
 * @param {THREE.Camera|null} camera
 * @param {boolean} forceSync
 * @returns {boolean} True if a sort pass executed or was dispatched
 */
export function updateGaussianSplatSort(camera, forceSync = false) {
  if (!camera || !viewerState.gaussianSplatGroup || !viewerState.gaussianSplatGroup.visible) {
    return false;
  }
  const n = sortState.count;
  if (n <= 1 || !sortState.srcPos || !sortState.sortedIndices) {
    return false;
  }

  _camPos.copy(camera.position);
  if (typeof camera.getWorldDirection === 'function') {
    camera.getWorldDirection(_camDir);
  } else {
    _camDir.set(0, 0, -1);
  }

  if (!sortState.dirtySort) {
    const posDelta = _camPos.distanceToSquared(sortState.lastCamPos);
    const dirDelta = _camDir.distanceToSquared(sortState.lastCamDir);
    if (posDelta < 1e-6 && dirDelta < 1e-6) {
      return false;
    }
  }

  sortState.lastCamPos.copy(_camPos);
  sortState.lastCamDir.copy(_camDir);
  sortState.dirtySort = false;

  if (!forceSync && n > WORKER_SORT_THRESHOLD && dispatchWorkerSort(_camPos.x, _camPos.y, _camPos.z, _camDir.x, _camDir.y, _camDir.z)) {
    return true;
  }

  runInlineIndexSort(_camPos.x, _camPos.y, _camPos.z, _camDir.x, _camDir.y, _camDir.z);
  return true;
}

/**
 * Returns read-only diagnostics for 3DGS texture & worker verification tests.
 */
export function getGaussianSplatDiagnostics() {
  return {
    count: sortState.count,
    maxMobileSplats: MAX_MOBILE_SPLATS,
    texWidth: SPLAT_TEX_WIDTH,
    texHeight: sortState.splatTexHeight,
    minFilter: sortState.splatTexture ? sortState.splatTexture.minFilter : null,
    magFilter: sortState.splatTexture ? sortState.splatTexture.magFilter : null,
    workerActive: Boolean(sortState.worker),
    workerCompletedSorts: sortState.workerCompletedSorts,
  };
}

/**
 * Parses an uncompressed Niantic Labs SPZ v2/v3 payload (NGSP 0x5053474E) into mobile-decimated splat arrays.
 * @param {ArrayBuffer} rawBuf
 */
export function parseSpzRawBuffer(rawBuf) {
  const bytes = new Uint8Array(rawBuf);
  if (bytes.byteLength < 16) {
    throw new Error('SPZ header truncated');
  }
  const view = new DataView(rawBuf, bytes.byteOffset, bytes.byteLength);
  const magic = view.getUint32(0, true);
  if (magic !== 0x5053474e) {
    throw new Error('Invalid SPZ magic (expected NGSP)');
  }
  const version = view.getUint32(4, true);
  if (version !== 2 && version !== 3) {
    throw new Error(`Unsupported SPZ version ${version}`);
  }
  const numPoints = view.getUint32(8, true);
  if (numPoints <= 0 || numPoints > 250000) {
    throw new Error(`SPZ point count ${numPoints} out of bounds`);
  }
  const shDegree = bytes[12];
  const fracBits = bytes[13];
  if (shDegree > 3 || fracBits > 24) {
    throw new Error('Invalid SPZ header flags');
  }
  const rotBytesPerPoint = version === 3 ? 4 : 3;
  const shPerChan = shDegree === 1 ? 3 : (shDegree === 2 ? 8 : (shDegree === 3 ? 15 : 0));
  const minExpected = 16 + numPoints * (9 + 1 + 3 + 3 + rotBytesPerPoint + shPerChan * 3);
  if (bytes.byteLength < minExpected) {
    throw new Error('SPZ payload truncated');
  }

  const posOff = 16;
  const alphaOff = posOff + numPoints * 9;
  const colorOff = alphaOff + numPoints;
  const scaleOff = colorOff + numPoints * 3;
  const rotOff = scaleOff + numPoints * 3;
  const invPosScale = 1.0 / (1 << fracBits);
  const shC0 = 0.28209479177387814;

  const stride = Math.max(1, Math.ceil(numPoints / MAX_MOBILE_SPLATS));
  const outCount = Math.min(MAX_MOBILE_SPLATS, Math.ceil(numPoints / stride));
  const positions = new Float32Array(outCount * 3);
  const colors = new Float32Array(outCount * 4);
  const scales = new Float32Array(outCount * 3);
  const rotations = new Float32Array(outCount * 4);

  const readS24 = (o) => {
    let v = bytes[o] | (bytes[o + 1] << 8) | (bytes[o + 2] << 16);
    if (v & 0x800000) v |= 0xff000000;
    return v;
  };

  let out = 0;
  for (let i = 0; i < numPoints && out < outCount; i += stride) {
    const pIdx = posOff + i * 9;
    const px = readS24(pIdx) * invPosScale;
    const py = readS24(pIdx + 3) * invPosScale;
    const pz = readS24(pIdx + 6) * invPosScale;
    if (!Number.isFinite(px) || !Number.isFinite(py) || !Number.isFinite(pz) ||
        Math.abs(px) > 1000 || Math.abs(py) > 1000 || Math.abs(pz) > 1000) {
      continue;
    }
    positions[out * 3] = px;
    positions[out * 3 + 1] = py;
    positions[out * 3 + 2] = pz;

    const alpha = Math.max(0, Math.min(1, bytes[alphaOff + i] / 255));
    const cIdx = colorOff + i * 3;
    colors[out * 4] = Math.max(0, Math.min(1, 0.5 + shC0 * ((bytes[cIdx] - 128) / (0.15 * 255))));
    colors[out * 4 + 1] = Math.max(0, Math.min(1, 0.5 + shC0 * ((bytes[cIdx + 1] - 128) / (0.15 * 255))));
    colors[out * 4 + 2] = Math.max(0, Math.min(1, 0.5 + shC0 * ((bytes[cIdx + 2] - 128) / (0.15 * 255))));
    colors[out * 4 + 3] = alpha;

    const sIdx = scaleOff + i * 3;
    scales[out * 3] = Math.max(0.001, Math.min(5.0, Math.exp(bytes[sIdx] / 16 - 10)));
    scales[out * 3 + 1] = Math.max(0.001, Math.min(5.0, Math.exp(bytes[sIdx + 1] / 16 - 10)));
    scales[out * 3 + 2] = Math.max(0.001, Math.min(5.0, Math.exp(bytes[sIdx + 2] / 16 - 10)));

    if (version === 3) {
      // H5: Official nianticlabs/spz v3 smallest-three packs non-largest axes in DESCENDING order (3 -> 0)
      const rIdx = rotOff + i * 4;
      const packed = view.getUint32(rIdx, true);
      const largest = (packed >>> 30) & 3;
      const comps = [0, 0, 0, 0];
      let sumSq = 0;
      let comp = packed;
      for (let c = 3; c >= 0; c--) {
        if (c === largest) continue;
        const mag = comp & 0x1ff;
        const neg = (comp & 0x200) !== 0;
        comp >>>= 10;
        let v = (mag / 511) * 0.70710678;
        if (neg) v = -v;
        comps[c] = v;
        sumSq += v * v;
      }
      comps[largest] = Math.sqrt(Math.max(0, 1 - sumSq));
      const invLen3 = 1 / Math.max(1e-6, Math.hypot(comps[0], comps[1], comps[2], comps[3]));
      rotations[out * 4] = comps[0] * invLen3;
      rotations[out * 4 + 1] = comps[1] * invLen3;
      rotations[out * 4 + 2] = comps[2] * invLen3;
      rotations[out * 4 + 3] = comps[3] * invLen3;
    } else {
      const rIdx = rotOff + i * 3;
      const rx = bytes[rIdx] / 127.5 - 1;
      const ry = bytes[rIdx + 1] / 127.5 - 1;
      const rz = bytes[rIdx + 2] / 127.5 - 1;
      const rw = Math.sqrt(Math.max(0, 1 - (rx * rx + ry * ry + rz * rz)));
      const invLen = 1 / Math.max(1e-6, Math.hypot(rx, ry, rz, rw));
      rotations[out * 4] = rx * invLen;
      rotations[out * 4 + 1] = ry * invLen;
      rotations[out * 4 + 2] = rz * invLen;
      rotations[out * 4 + 3] = rw * invLen;
    }
    out++;
  }

  return { count: out, positions, colors, scales, rotations };
}

async function gunzipSpzBounded(gzBuf, maxBytes = 64 * 1024 * 1024) {
  if (typeof DecompressionStream !== 'function') {
    throw new Error('DecompressionStream unavailable for .spz decoding');
  }
  const ds = new DecompressionStream('gzip');
  const writer = ds.writable.getWriter();
  writer.write(new Uint8Array(gzBuf)).catch(() => {});
  writer.close().catch(() => {});
  const reader = ds.readable.getReader();
  const chunks = [];
  let total = 0;
  while (true) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.byteLength;
    if (total > maxBytes) {
      try { await reader.cancel(); } catch (_) {}
      throw new Error('SPZ decompressed stream exceeded 64 MB cap');
    }
    chunks.push(value);
  }
  const merged = new Uint8Array(total);
  let off = 0;
  for (const c of chunks) {
    merged.set(c, off);
    off += c.byteLength;
  }
  return merged.buffer;
}

/**
 * Fetches and parses a .splat, .spz, or binary little-endian .ply file into the Gaussian Splat stage.
 * @param {string} url
 * @returns {Promise<boolean>}
 */
export async function loadGaussianSplatFromUrl(url) {
  const cleanUrl = String(url || '').trim();
  if (!cleanUrl) return false;
  const token = ++viewerState.gaussianSplatLoadToken;
  try {
    const res = await fetch(cleanUrl);
    if (!res.ok) {
      throw new Error(`HTTP ${res.status}`);
    }
    const buf = await res.arrayBuffer();
    if (buf.byteLength > 64 * 1024 * 1024) {
      throw new Error('Gaussian splat payload exceeds 64 MB cap');
    }
    if (token !== viewerState.gaussianSplatLoadToken) return false;

    const headBytes = new Uint8Array(buf, 0, Math.min(4, buf.byteLength));
    const lowerCleanUrl = cleanUrl.split('?')[0].toLowerCase();
    const isGzipMagic = headBytes.length >= 2 && headBytes[0] === 0x1f && headBytes[1] === 0x8b;
    const isSpzExt = lowerCleanUrl.endsWith('.spz');
    const isPlyMagic =
      headBytes.length >= 3 &&
      headBytes[0] === 0x70 &&
      headBytes[1] === 0x6c &&
      headBytes[2] === 0x79;
    const isPlyExt = lowerCleanUrl.endsWith('.ply');
    let parsed;
    if (isGzipMagic || isSpzExt) {
      if (!isGzipMagic) {
        throw new Error('SPZ payload missing required gzip magic header');
      }
      const rawSpz = await gunzipSpzBounded(buf);
      parsed = parseSpzRawBuffer(rawSpz);
    } else if (isPlyMagic || isPlyExt) {
      parsed = parsePlyBuffer(buf);
    } else {
      parsed = parseSplatBuffer(buf);
    }

    if (token !== viewerState.gaussianSplatLoadToken) return false;
    ensureGaussianSplatGroup();
    applySplatData(parsed);
    if (sceneContext.camera) {
      updateGaussianSplatSort(sceneContext.camera);
    }
    return true;
  } catch (err) {
    console.warn('[GaussianSplat] Failed to load splat room:', err);
    notifyAndroid('onModelError', `Gaussian Splat load failed: ${err && err.message ? err.message : String(err)}`);
    return false;
  }
}

/**
 * Restores the procedural cozy lantern alcove fallback splat scene.
 */
export function clearGaussianSplat() {
  viewerState.gaussianSplatLoadToken++;
  ensureGaussianSplatGroup();
  applySplatData(generateProceduralAlcoveSplats(600));
  if (sceneContext.camera) {
    updateGaussianSplatSort(sceneContext.camera);
  }
}
