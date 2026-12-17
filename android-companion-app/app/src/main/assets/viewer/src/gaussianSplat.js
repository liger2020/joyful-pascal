/**
 * Offline Three.js 3D Gaussian Splatting (.splat / binary little-endian .ply) parser,
 * procedural cozy lantern alcove fallback, and zero-GC 16-bit counting-sort instanced renderer.
 * @module gaussianSplat
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';
import { notifyAndroid } from './expressions.js';

export const MAX_MOBILE_SPLATS = 65536;
const SPLAT_RECORD_BYTES = 32;
const SH_C0 = 0.28209479177387814;
const MAX_PLY_HEADER_BYTES = 65536;
const SORT_BUCKETS = 65536;
const MIN_SCALE = 0.002;
const MAX_SCALE = 5.0;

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
  srcPos: null,
  srcScale: null,
  srcRot: null,
  srcColor: null,
  dstPos: null,
  dstScale: null,
  dstRot: null,
  dstColor: null,
  depths: null,
  buckets: null,
  counts: new Uint32Array(SORT_BUCKETS),
  offsets: new Uint32Array(SORT_BUCKETS),
  sortedOrder: null,
  mesh: null,
  geometry: null,
  material: null,
  attrCenter: null,
  attrScale: null,
  attrRot: null,
  attrColor: null,
  lastCamPos: new THREE.Vector3(NaN, NaN, NaN),
  lastCamDir: new THREE.Vector3(NaN, NaN, NaN),
  dirtySort: true,
};

const _camDir = new THREE.Vector3();
const _camPos = new THREE.Vector3();

const SPLAT_VERTEX_SHADER = `
attribute vec3 aCenter;
attribute vec3 aScale;
attribute vec4 aRot;
attribute vec4 aColor;

varying vec4 vColor;
varying vec2 vLocalUv;

vec3 rotateByQuat(vec3 v, vec4 q) {
  vec3 t = 2.0 * cross(q.xyz, v);
  return v + q.w * t + cross(q.xyz, t);
}

void main() {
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

function ensureSortedBuffers(count) {
  if (sortState.capacity >= count && sortState.dstPos) {
    return;
  }
  sortState.capacity = count;
  sortState.dstPos = new Float32Array(count * 3);
  sortState.dstScale = new Float32Array(count * 3);
  sortState.dstRot = new Float32Array(count * 4);
  sortState.dstColor = new Float32Array(count * 4);
  sortState.depths = new Float32Array(count);
  sortState.buckets = new Uint16Array(count);
  sortState.sortedOrder = new Uint32Array(count);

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

  const attrCenter = new THREE.InstancedBufferAttribute(sortState.dstPos, 3);
  attrCenter.setUsage(THREE.DynamicDrawUsage);
  const attrScale = new THREE.InstancedBufferAttribute(sortState.dstScale, 3);
  attrScale.setUsage(THREE.DynamicDrawUsage);
  const attrRot = new THREE.InstancedBufferAttribute(sortState.dstRot, 4);
  attrRot.setUsage(THREE.DynamicDrawUsage);
  const attrColor = new THREE.InstancedBufferAttribute(sortState.dstColor, 4);
  attrColor.setUsage(THREE.DynamicDrawUsage);

  baseQuad.setAttribute('aCenter', attrCenter);
  baseQuad.setAttribute('aScale', attrScale);
  baseQuad.setAttribute('aRot', attrRot);
  baseQuad.setAttribute('aColor', attrColor);
  baseQuad.instanceCount = count;

  sortState.geometry = baseQuad;
  sortState.attrCenter = attrCenter;
  sortState.attrScale = attrScale;
  sortState.attrRot = attrRot;
  sortState.attrColor = attrColor;

  if (!sortState.material) {
    sortState.material = new THREE.ShaderMaterial({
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
 * Applies parsed or procedural splat data into the instanced renderer and extracts room tint color.
 * @param {{count: number, positions: Float32Array, scales: Float32Array, rotations: Float32Array, colors: Float32Array, roomColor?: THREE.Color}} data
 */
export function applySplatData(data) {
  const count = Math.min(MAX_MOBILE_SPLATS, data.count || 0);
  if (count <= 0) return;

  ensureSortedBuffers(count);

  sortState.count = count;
  sortState.srcPos = data.positions;
  sortState.srcScale = data.scales;
  sortState.srcRot = data.rotations;
  sortState.srcColor = data.colors;
  sortState.geometry.instanceCount = count;

  // Populate initial unsorted order immediately so first frame renders before any camera move
  sortState.dstPos.set(data.positions.subarray(0, count * 3));
  sortState.dstScale.set(data.scales.subarray(0, count * 3));
  sortState.dstRot.set(data.rotations.subarray(0, count * 4));
  sortState.dstColor.set(data.colors.subarray(0, count * 4));
  sortState.attrCenter.needsUpdate = true;
  sortState.attrScale.needsUpdate = true;
  sortState.attrRot.needsUpdate = true;
  sortState.attrColor.needsUpdate = true;
  sortState.dirtySort = true;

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

/**
 * Performs an O(N) zero-GC 16-bit bucket counting sort back-to-front relative to the active camera.
 * @param {THREE.Camera|null} camera
 * @returns {boolean} True if a sort pass executed
 */
export function updateGaussianSplatSort(camera) {
  if (!camera || !viewerState.gaussianSplatGroup || !viewerState.gaussianSplatGroup.visible) {
    return false;
  }
  const n = sortState.count;
  if (n <= 1 || !sortState.srcPos || !sortState.dstPos) {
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

  const cx = _camPos.x;
  const cy = _camPos.y;
  const cz = _camPos.z;
  const dx = _camDir.x;
  const dy = _camDir.y;
  const dz = _camDir.z;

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
  const sortedOrder = sortState.sortedOrder;

  counts.fill(0);
  for (let i = 0; i < n; i++) {
    // Invert so farthest splats (largest depth) land in bucket 0 and draw first (back-to-front)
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
    sortedOrder[dest] = i;
  }

  const srcScale = sortState.srcScale;
  const srcRot = sortState.srcRot;
  const srcColor = sortState.srcColor;
  const dstPos = sortState.dstPos;
  const dstScale = sortState.dstScale;
  const dstRot = sortState.dstRot;
  const dstColor = sortState.dstColor;

  for (let i = 0; i < n; i++) {
    const srcIdx = sortedOrder[i];
    const s3 = srcIdx * 3;
    const d3 = i * 3;
    dstPos[d3] = srcPos[s3];
    dstPos[d3 + 1] = srcPos[s3 + 1];
    dstPos[d3 + 2] = srcPos[s3 + 2];
    dstScale[d3] = srcScale[s3];
    dstScale[d3 + 1] = srcScale[s3 + 1];
    dstScale[d3 + 2] = srcScale[s3 + 2];

    const s4 = srcIdx * 4;
    const d4 = i * 4;
    dstRot[d4] = srcRot[s4];
    dstRot[d4 + 1] = srcRot[s4 + 1];
    dstRot[d4 + 2] = srcRot[s4 + 2];
    dstRot[d4 + 3] = srcRot[s4 + 3];
    dstColor[d4] = srcColor[s4];
    dstColor[d4 + 1] = srcColor[s4 + 1];
    dstColor[d4 + 2] = srcColor[s4 + 2];
    dstColor[d4 + 3] = srcColor[s4 + 3];
  }

  sortState.attrCenter.needsUpdate = true;
  sortState.attrScale.needsUpdate = true;
  sortState.attrRot.needsUpdate = true;
  sortState.attrColor.needsUpdate = true;
  return true;
}

/**
 * Fetches and parses a .splat or binary little-endian .ply file into the Gaussian Splat stage.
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
    if (token !== viewerState.gaussianSplatLoadToken) return false;

    const headBytes = new Uint8Array(buf, 0, Math.min(4, buf.byteLength));
    const isPlyMagic =
      headBytes.length >= 3 &&
      headBytes[0] === 0x70 &&
      headBytes[1] === 0x6c &&
      headBytes[2] === 0x79;
    const isPlyExt = cleanUrl.split('?')[0].toLowerCase().endsWith('.ply');
    const parsed = (isPlyMagic || isPlyExt) ? parsePlyBuffer(buf) : parseSplatBuffer(buf);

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
