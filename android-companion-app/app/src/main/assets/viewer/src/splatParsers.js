/**
 * Offline binary parsers (.splat, .ply, .spz v2/v3, KHR_gaussian_splatting GLB/glTF)
 * and deterministic procedural cozy lantern alcove splat builder.
 * @module splatParsers
 */
import * as THREE from 'three';
import { clamp } from './mathAndDisposeUtils.js';
import {
  SH_C0,
  MAX_SH_BAND_COEFF,
  packShL3Bytes48,
  normalizeQuat,
  computeOpacityWeightedRoomColor,
} from './splatShMath.js';

export const MAX_MOBILE_SPLATS = 200000;
export const MAX_SPLAT_FILE_BYTES = 64 * 1024 * 1024;

const SPLAT_RECORD_BYTES = 32;
const MAX_PLY_HEADER_BYTES = 65536;
const MIN_SCALE = 0.002;
const MAX_SCALE = 5.0;
const GLB_MAGIC = 0x46546c67;
const GLB_CHUNK_JSON = 0x4e4f534a;
const GLB_CHUNK_BIN = 0x004e4942;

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

    scales[o3] = clamp(view.getFloat32(off + 12, true), MIN_SCALE, MAX_SCALE, 0.04);
    scales[o3 + 1] = clamp(view.getFloat32(off + 16, true), MIN_SCALE, MAX_SCALE, 0.04);
    scales[o3 + 2] = clamp(view.getFloat32(off + 20, true), MIN_SCALE, MAX_SCALE, 0.04);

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

  // Detect optional channel-major SH f_rest_0..(3*K-1): L1=9, L2=24, L3=45
  let maxRestIdx = -1;
  let restPropCount = 0;
  for (const key in propMap) {
    if (key.startsWith('f_rest_')) {
      const idxNum = Number(key.slice(7));
      if (Number.isInteger(idxNum) && idxNum >= 0) {
        restPropCount++;
        if (idxNum > maxRestIdx) maxRestIdx = idxNum;
      }
    }
  }
  let shDegree = 0;
  let shBasisCount = 0;
  let shChStride = 0;
  let shProps = null;
  const totalRestSlots = maxRestIdx + 1;
  if (restPropCount >= 9 && totalRestSlots >= 9 && (totalRestSlots % 3) === 0) {
    shChStride = totalRestSlots / 3;
    shDegree = shChStride >= 15 ? 3 : (shChStride >= 8 ? 2 : 1);
    shBasisCount = shDegree === 3 ? 15 : (shDegree === 2 ? 8 : 3);
    shProps = new Array(shBasisCount * 3);
    let complete = true;
    for (let c = 0; c < 3 && complete; c++) {
      for (let k = 0; k < shBasisCount; k++) {
        const p = propMap[`f_rest_${c * shChStride + k}`];
        if (!p) { complete = false; break; }
        shProps[c * shBasisCount + k] = p;
      }
    }
    if (!complete) {
      shDegree = 0;
      shBasisCount = 0;
      shProps = null;
    }
  }
  const shL3Bytes = shDegree >= 1 ? new Uint8Array(maxKept * 48) : null;
  const shScratch = shDegree >= 1 ? new Float32Array(45) : null;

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
      const rawOp = clamp(readPlyScalar(view, recOff + propMap.opacity.offset, propMap.opacity.type), -20, 20, 0);
      alpha = 1.0 / (1.0 + Math.exp(-rawOp));
    }
    if (alpha <= 0.002) continue;

    const o3 = kept * 3;
    const o4 = kept * 4;
    positions[o3] = px;
    positions[o3 + 1] = py;
    positions[o3 + 2] = pz;

    if (hasScale) {
      const s0 = Math.exp(clamp(readPlyScalar(view, recOff + propMap.scale_0.offset, propMap.scale_0.type), -10, 3, -3));
      const s1 = Math.exp(clamp(readPlyScalar(view, recOff + propMap.scale_1.offset, propMap.scale_1.type), -10, 3, -3));
      const s2 = Math.exp(clamp(readPlyScalar(view, recOff + propMap.scale_2.offset, propMap.scale_2.type), -10, 3, -3));
      scales[o3] = clamp(s0, MIN_SCALE, MAX_SCALE, 0.04);
      scales[o3 + 1] = clamp(s1, MIN_SCALE, MAX_SCALE, 0.04);
      scales[o3 + 2] = clamp(s2, MIN_SCALE, MAX_SCALE, 0.04);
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
      r = clamp(0.5 + SH_C0 * readPlyScalar(view, recOff + propMap.f_dc_0.offset, propMap.f_dc_0.type), 0, 1, 0.5);
      g = clamp(0.5 + SH_C0 * readPlyScalar(view, recOff + propMap.f_dc_1.offset, propMap.f_dc_1.type), 0, 1, 0.5);
      b = clamp(0.5 + SH_C0 * readPlyScalar(view, recOff + propMap.f_dc_2.offset, propMap.f_dc_2.type), 0, 1, 0.5);
    } else if (hasRgb) {
      const scaleCol = (propMap.red.type === 'uchar' || propMap.red.type === 'uint8') ? (1.0 / 255.0) : 1.0;
      r = clamp(readPlyScalar(view, recOff + propMap.red.offset, propMap.red.type) * scaleCol, 0, 1, 0.5);
      g = clamp(readPlyScalar(view, recOff + propMap.green.offset, propMap.green.type) * scaleCol, 0, 1, 0.5);
      b = clamp(readPlyScalar(view, recOff + propMap.blue.offset, propMap.blue.type) * scaleCol, 0, 1, 0.5);
    }

    colors[o4] = r;
    colors[o4 + 1] = g;
    colors[o4 + 2] = b;
    colors[o4 + 3] = alpha;

    if (shDegree >= 1 && shProps) {
      shScratch.fill(0);
      for (let k = 0; k < shBasisCount; k++) {
        const pr = shProps[k];
        const pg = shProps[shBasisCount + k];
        const pb = shProps[shBasisCount * 2 + k];
        shScratch[k * 3] = readPlyScalar(view, recOff + pr.offset, pr.type);
        shScratch[k * 3 + 1] = readPlyScalar(view, recOff + pg.offset, pg.type);
        shScratch[k * 3 + 2] = readPlyScalar(view, recOff + pb.offset, pb.type);
      }
      packShL3Bytes48(shScratch, shL3Bytes, kept * 48);
    }
    kept++;
  }

  if (kept === 0) {
    throw new Error('No valid Gaussian splats found in .ply buffer');
  }

  const finalPos = kept === maxKept ? positions : positions.subarray(0, kept * 3);
  const finalScales = kept === maxKept ? scales : scales.subarray(0, kept * 3);
  const finalRot = kept === maxKept ? rotations : rotations.subarray(0, kept * 4);
  const finalColors = kept === maxKept ? colors : colors.subarray(0, kept * 4);
  const finalShL3 = shL3Bytes ? (kept === maxKept ? shL3Bytes : new Uint8Array(shL3Bytes.subarray(0, kept * 48))) : null;

  return {
    count: kept,
    positions: new Float32Array(finalPos),
    scales: new Float32Array(finalScales),
    rotations: new Float32Array(finalRot),
    colors: new Float32Array(finalColors),
    shDegree,
    shL3Bytes: finalShL3,
    antialiased: false,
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

/**
 * Parses an uncompressed Niantic Labs SPZ v2/v3 payload (NGSP 0x5053474E) including SH0..3 and antialias flag.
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
  const antialiased = (bytes[14] & 0x01) !== 0;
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
  const shOff = rotOff + numPoints * rotBytesPerPoint;
  const invPosScale = 1.0 / (1 << fracBits);
  const shC0 = SH_C0;

  const stride = Math.max(1, Math.ceil(numPoints / MAX_MOBILE_SPLATS));
  const outCount = Math.min(MAX_MOBILE_SPLATS, Math.ceil(numPoints / stride));
  const positions = new Float32Array(outCount * 3);
  const colors = new Float32Array(outCount * 4);
  const scales = new Float32Array(outCount * 3);
  const rotations = new Float32Array(outCount * 4);
  const shL3Bytes = shDegree >= 1 ? new Uint8Array(outCount * 48) : null;
  const shScratch = shDegree >= 1 ? new Float32Array(45) : null;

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

    if (shDegree >= 1 && shL3Bytes) {
      shScratch.fill(0);
      const ptShBase = shOff + i * shPerChan * 3;
      for (let k = 0; k < shPerChan; k++) {
        const kOff = ptShBase + k * 3;
        shScratch[k * 3] = (bytes[kOff] - 128) / 128;
        shScratch[k * 3 + 1] = (bytes[kOff + 1] - 128) / 128;
        shScratch[k * 3 + 2] = (bytes[kOff + 2] - 128) / 128;
      }
      packShL3Bytes48(shScratch, shL3Bytes, out * 48);
    }
    out++;
  }

  if (out === 0) {
    throw new Error('SPZ payload contained zero finite splats');
  }

  return {
    count: out,
    positions: out === outCount ? positions : new Float32Array(positions.subarray(0, out * 3)),
    colors: out === outCount ? colors : new Float32Array(colors.subarray(0, out * 4)),
    scales: out === outCount ? scales : new Float32Array(scales.subarray(0, out * 3)),
    rotations: out === outCount ? rotations : new Float32Array(rotations.subarray(0, out * 4)),
    shDegree,
    shL3Bytes: shL3Bytes ? (out === outCount ? shL3Bytes : new Uint8Array(shL3Bytes.subarray(0, out * 48))) : null,
    antialiased,
    roomColor: computeOpacityWeightedRoomColor(colors, out),
  };
}

function validateGltfNoExternalUris(node, depth = 0) {
  if (depth > 64) {
    throw new Error('glTF JSON nesting depth exceeds security cap');
  }
  if (!node || typeof node !== 'object') return;
  if (Array.isArray(node)) {
    for (let i = 0; i < node.length; i++) {
      validateGltfNoExternalUris(node[i], depth + 1);
    }
    return;
  }
  const keys = Object.keys(node);
  for (let i = 0; i < keys.length; i++) {
    const k = keys[i];
    if (k === '__proto__' || k === 'constructor' || k === 'prototype') {
      throw new Error(`Disallowed glTF key: ${k}`);
    }
    const v = node[k];
    if (k.toLowerCase() === 'uri') {
      if (typeof v !== 'string') {
        throw new Error('Non-string glTF uri field is forbidden');
      }
      if (v.length > 0) {
        if (/^\s/.test(v) || !v.startsWith('data:') || v.indexOf(',') < 5) {
          throw new Error(`External or malformed glTF URI '${v}' is forbidden`);
        }
      }
    }
    validateGltfNoExternalUris(v, depth + 1);
  }
}

function decodeBase64ToBytes(b64) {
  const binStr = atob(b64);
  const out = new Uint8Array(binStr.length);
  for (let i = 0; i < binStr.length; i++) {
    out[i] = binStr.charCodeAt(i);
  }
  return out;
}

function getGltfComponentByteSize(compType) {
  switch (compType) {
    case 5120:
    case 5121: return 1;
    case 5122:
    case 5123: return 2;
    case 5125:
    case 5126: return 4;
    default: return 0;
  }
}

function getGltfTypeCount(typeStr) {
  switch (typeStr) {
    case 'SCALAR': return 1;
    case 'VEC2': return 2;
    case 'VEC3': return 3;
    case 'VEC4': return 4;
    default: return 0;
  }
}

function readGltfComponent(acc, elemIdx, compIdx) {
  const off = acc.baseOffset + elemIdx * acc.stride + compIdx * acc.compBytes;
  const dv = acc.dataView;
  switch (acc.compType) {
    case 5126: return dv.getFloat32(off, true);
    case 5120: {
      const v = dv.getInt8(off);
      return acc.normalized ? Math.max(-1, v / 127) : v;
    }
    case 5121: {
      const v = dv.getUint8(off);
      return acc.normalized ? v / 255 : v;
    }
    case 5122: {
      const v = dv.getInt16(off, true);
      return acc.normalized ? Math.max(-1, v / 32767) : v;
    }
    case 5123: {
      const v = dv.getUint16(off, true);
      return acc.normalized ? v / 65535 : v;
    }
    case 5125: return dv.getUint32(off, true);
    default: return 0;
  }
}

/**
 * Decompresses a gzip-wrapped SPZ buffer with an upper byte cap.
 * @param {ArrayBuffer} gzBuf
 * @param {number} [maxBytes]
 * @returns {Promise<ArrayBuffer>}
 */
export async function gunzipSpzBounded(gzBuf, maxBytes = MAX_SPLAT_FILE_BYTES) {
  if (typeof DecompressionStream !== 'function') {
    throw new Error('DecompressionStream unavailable for .spz decoding');
  }
  const gzBytes = new Uint8Array(gzBuf);
  if (gzBytes.byteLength < 18 || gzBytes.byteLength > maxBytes || gzBytes[0] !== 0x1f || gzBytes[1] !== 0x8b) {
    throw new Error('SPZ payload missing required gzip magic header or out of bounds');
  }
  const ds = new DecompressionStream('gzip');
  const writer = ds.writable.getWriter();
  writer.write(gzBytes).then(() => writer.close()).catch(() => {});
  const reader = ds.readable.getReader();
  const chunks = [];
  let total = 0;
  while (true) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.byteLength;
    if (total > maxBytes) {
      try { await reader.cancel(); } catch (_) {}
      try { await writer.abort(); } catch (_) {}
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
 * Pure-JS Khronos KHR_gaussian_splatting & KHR_gaussian_splatting_compression_spz_2 glTF 2.0 (.glb) parser.
 * Rejects external URIs, non-splat meshes, out-of-bounds accessors, and >64 MB payloads.
 * @param {ArrayBuffer} arrayBuffer
 * @returns {Promise<object>}
 */
export async function parseGlbGaussianSplatBuffer(arrayBuffer) {
  if (!arrayBuffer || arrayBuffer.byteLength < 20 || arrayBuffer.byteLength > MAX_SPLAT_FILE_BYTES) {
    throw new Error('GLB Gaussian splat payload size out of bounds');
  }
  const dv = new DataView(arrayBuffer);
  const magic = dv.getUint32(0, true);
  const version = dv.getUint32(4, true);
  const declaredLen = dv.getUint32(8, true);
  if (magic !== GLB_MAGIC || version !== 2) {
    throw new Error('Invalid GLB v2 header');
  }
  if (declaredLen < 20 || declaredLen > arrayBuffer.byteLength) {
    throw new Error('GLB declared length out of bounds');
  }

  let offset = 12;
  let jsonText = null;
  let binChunk = null;
  let chunkIndex = 0;
  while (offset < declaredLen) {
    if (offset + 8 > declaredLen) throw new Error('Truncated GLB chunk header');
    const chunkLen = dv.getUint32(offset, true);
    const chunkType = dv.getUint32(offset + 4, true);
    offset += 8;
    if ((chunkLen & 3) !== 0 || chunkLen > declaredLen - offset) {
      throw new Error('Invalid GLB chunk alignment or bounds');
    }
    if (chunkIndex === 0) {
      if (chunkType !== GLB_CHUNK_JSON) throw new Error('First GLB chunk must be JSON');
      if (chunkLen > 8 * 1024 * 1024) throw new Error('GLB JSON chunk exceeds 8 MB safety cap');
      jsonText = new TextDecoder('utf-8', { fatal: true })
        .decode(new Uint8Array(arrayBuffer, offset, chunkLen))
        .replace(/[\0\s]+$/, '');
    } else if (chunkType === GLB_CHUNK_JSON) {
      throw new Error('Duplicate JSON chunk in GLB');
    } else if (chunkType === GLB_CHUNK_BIN && !binChunk) {
      binChunk = new Uint8Array(arrayBuffer, offset, chunkLen);
    }
    offset += chunkLen;
    chunkIndex++;
  }
  if (!jsonText) throw new Error('GLB missing JSON chunk');
  return parseGltfGaussianSplatDocument(JSON.parse(jsonText), binChunk);
}

/**
 * Pure-JS self-contained .gltf (embedded base64 buffers only; zero external URIs) KHR_gaussian_splatting parser.
 * @param {string} jsonText
 * @returns {Promise<object>}
 */
export async function parseGltfGaussianSplatJson(jsonText) {
  if (typeof jsonText !== 'string' || !jsonText.trim() || jsonText.length > MAX_SPLAT_FILE_BYTES) {
    throw new Error('.gltf JSON empty or exceeds 64 MB cap');
  }
  return parseGltfGaussianSplatDocument(JSON.parse(jsonText), null);
}

async function parseGltfGaussianSplatDocument(gltf, binChunk) {
  if (!gltf || typeof gltf !== 'object' || Array.isArray(gltf)) {
    throw new Error('glTF root must be an object');
  }
  validateGltfNoExternalUris(gltf, 0);

  const buffersMeta = Array.isArray(gltf.buffers) ? gltf.buffers : [];
  const buffers = [];
  let totalBufBytes = 0;
  for (let i = 0; i < buffersMeta.length; i++) {
    const bm = buffersMeta[i];
    const byteLength = bm && Number.isInteger(bm.byteLength) ? bm.byteLength : 0;
    if (byteLength <= 0 || byteLength > MAX_SPLAT_FILE_BYTES) {
      throw new Error(`Invalid glTF buffer[${i}] byteLength`);
    }
    totalBufBytes += byteLength;
    if (totalBufBytes > MAX_SPLAT_FILE_BYTES) throw new Error('glTF total buffers exceed 64 MB');
    if (typeof bm.uri === 'string' && bm.uri.length > 0) {
      const comma = bm.uri.indexOf(',');
      const meta = bm.uri.slice(5, comma).toLowerCase();
      if (!meta.endsWith(';base64')) throw new Error('glTF embedded URI must be base64');
      const decoded = decodeBase64ToBytes(bm.uri.slice(comma + 1));
      if (decoded.byteLength < byteLength) throw new Error('glTF embedded buffer shorter than byteLength');
      buffers.push(decoded);
    } else {
      if (i !== 0 || !binChunk || binChunk.byteLength < byteLength) {
        throw new Error(`glTF buffer[${i}] missing BIN chunk`);
      }
      buffers.push(binChunk);
    }
  }
  if (buffers.length === 0 && binChunk) buffers.push(binChunk);

  const bufferViews = Array.isArray(gltf.bufferViews) ? gltf.bufferViews : [];
  const accessors = Array.isArray(gltf.accessors) ? gltf.accessors : [];
  const meshes = Array.isArray(gltf.meshes) ? gltf.meshes : [];

  let splatPrim = null;
  let spzBvIdx = -1;
  for (let m = 0; m < meshes.length && !splatPrim; m++) {
    const prims = Array.isArray(meshes[m]?.primitives) ? meshes[m].primitives : [];
    for (let p = 0; p < prims.length; p++) {
      const prim = prims[p];
      const exts = prim && prim.extensions;
      const directSpz = exts && exts.KHR_gaussian_splatting_compression_spz_2;
      const khr = exts && exts.KHR_gaussian_splatting;
      const nestedSpz = khr && khr.extensions && khr.extensions.KHR_gaussian_splatting_compression_spz_2;
      if (directSpz && Number.isInteger(directSpz.bufferView)) {
        splatPrim = prim;
        spzBvIdx = directSpz.bufferView;
        break;
      }
      if (khr) {
        splatPrim = prim;
        if (nestedSpz && Number.isInteger(nestedSpz.bufferView)) {
          spzBvIdx = nestedSpz.bufferView;
        }
        break;
      }
      if (prim?.attributes?.['KHR_gaussian_splatting:SCALE'] !== undefined &&
          prim?.attributes?.['KHR_gaussian_splatting:ROTATION'] !== undefined) {
        splatPrim = prim;
        break;
      }
    }
  }

  if (!splatPrim) {
    throw new Error('glTF does not contain a KHR_gaussian_splatting primitive');
  }

  if (spzBvIdx >= 0) {
    const bv = bufferViews[spzBvIdx];
    if (!bv || typeof bv !== 'object' || !Number.isInteger(bv.buffer) || bv.buffer < 0 || bv.buffer >= buffers.length) {
      throw new Error('Invalid SPZ bufferView reference');
    }
    if (bv.byteOffset !== undefined && (!Number.isInteger(bv.byteOffset) || bv.byteOffset < 0)) {
      throw new Error('Invalid SPZ bufferView byteOffset');
    }
    const bo = bv.byteOffset !== undefined ? bv.byteOffset : 0;
    const bl = Number.isInteger(bv.byteLength) ? bv.byteLength : 0;
    const backing = buffers[bv.buffer];
    if (bo < 0 || bl <= 0 || bo + bl > backing.byteLength) {
      throw new Error('SPZ bufferView out of bounds');
    }
    const spzSlice = backing.slice(bo, bo + bl).buffer;
    const rawSpz = await gunzipSpzBounded(spzSlice);
    return parseSpzRawBuffer(rawSpz);
  }

  const attrs = splatPrim.attributes || {};
  const resolveAcc = (name, expectedComps, required, expectedCount = -1) => {
    const idx = attrs[name];
    if (idx === undefined) {
      if (required) throw new Error(`Missing required KHR_gaussian_splatting attribute ${name}`);
      return null;
    }
    if (!Number.isInteger(idx) || idx < 0 || idx >= accessors.length) {
      throw new Error(`Invalid accessor index for ${name}`);
    }
    const acc = accessors[idx];
    const bvIdx = acc?.bufferView;
    if (!Number.isInteger(bvIdx) || bvIdx < 0 || bvIdx >= bufferViews.length) {
      throw new Error(`Missing bufferView on accessor ${name}`);
    }
    const compBytes = getGltfComponentByteSize(acc.componentType);
    const compCount = getGltfTypeCount(acc.type);
    if (compBytes <= 0 || compCount !== expectedComps) {
      throw new Error(`Incompatible type/componentType on ${name}`);
    }
    const count = Number.isInteger(acc.count) ? acc.count : 0;
    if (count <= 0 || (expectedCount > 0 && count !== expectedCount)) {
      throw new Error(`Invalid or mismatched count on ${name}`);
    }
    const accOff = acc.byteOffset !== undefined ? acc.byteOffset : 0;
    if (!Number.isInteger(accOff) || accOff < 0) throw new Error(`Invalid byteOffset on ${name}`);

    const bv = bufferViews[bvIdx];
    if (!bv || typeof bv !== 'object' || !Number.isInteger(bv.buffer) || bv.buffer < 0 || bv.buffer >= buffers.length) {
      throw new Error(`Invalid bufferView[${bvIdx}] for ${name}`);
    }
    const backing = buffers[bv.buffer];
    const bvOff = bv.byteOffset !== undefined ? bv.byteOffset : 0;
    if (!Number.isInteger(bvOff) || bvOff < 0) throw new Error(`Invalid bufferView byteOffset for ${name}`);
    const bvLen = Number.isInteger(bv.byteLength) ? bv.byteLength : 0;
    if (bvLen <= 0 || bvOff + bvLen > backing.byteLength) {
      throw new Error(`bufferView bounds exceeded for ${name}`);
    }
    const elemBytes = compBytes * compCount;
    let stride = elemBytes;
    if (bv.byteStride !== undefined) {
      if (!Number.isInteger(bv.byteStride) || bv.byteStride < elemBytes || bv.byteStride > 4096) {
        throw new Error(`Invalid byteStride on ${name}`);
      }
      stride = bv.byteStride;
    }
    const span = accOff + (count - 1) * stride + elemBytes;
    if (!Number.isSafeInteger(span) || span > bvLen || bvOff + span > backing.byteLength) {
      throw new Error(`Accessor ${name} overflows bufferView`);
    }
    return {
      dataView: new DataView(backing.buffer, backing.byteOffset, backing.byteLength),
      baseOffset: bvOff + accOff,
      stride,
      compType: acc.componentType,
      compBytes,
      count,
      normalized: Boolean(acc.normalized),
    };
  };

  const posAcc = resolveAcc('POSITION', 3, true);
  const rawCount = posAcc.count;
  const scaleAcc = resolveAcc('KHR_gaussian_splatting:SCALE', 3, false, rawCount);
  const rotAcc = resolveAcc('KHR_gaussian_splatting:ROTATION', 4, false, rawCount);
  const opAcc = resolveAcc('KHR_gaussian_splatting:OPACITY', 1, false, rawCount);
  const dcAcc = resolveAcc('KHR_gaussian_splatting:SH_DEGREE_0_COEF_0', 3, false, rawCount);

  const shAccs = new Array(15).fill(null);
  let shDegree = 0;
  let l1Ok = true;
  for (let k = 0; k < 3; k++) {
    shAccs[k] = resolveAcc(`KHR_gaussian_splatting:SH_DEGREE_1_COEF_${k}`, 3, false, rawCount);
    if (!shAccs[k]) l1Ok = false;
  }
  if (l1Ok) {
    shDegree = 1;
    let l2Ok = true;
    for (let k = 0; k < 5; k++) {
      shAccs[3 + k] = resolveAcc(`KHR_gaussian_splatting:SH_DEGREE_2_COEF_${k}`, 3, false, rawCount);
      if (!shAccs[3 + k]) l2Ok = false;
    }
    if (l2Ok) {
      shDegree = 2;
      let l3Ok = true;
      for (let k = 0; k < 7; k++) {
        shAccs[8 + k] = resolveAcc(`KHR_gaussian_splatting:SH_DEGREE_3_COEF_${k}`, 3, false, rawCount);
        if (!shAccs[8 + k]) l3Ok = false;
      }
      if (l3Ok) shDegree = 3;
    }
  }

  let opacityIsLogit = false;
  if (opAcc) {
    const probe = Math.min(rawCount, 256);
    for (let i = 0; i < probe; i++) {
      const ov = readGltfComponent(opAcc, i, 0);
      if (Number.isFinite(ov) && (ov < -0.001 || ov > 1.001)) {
        opacityIsLogit = true;
        break;
      }
    }
  }

  const stride = Math.max(1, Math.ceil(rawCount / MAX_MOBILE_SPLATS));
  const outCap = Math.min(MAX_MOBILE_SPLATS, Math.ceil(rawCount / stride));
  const positions = new Float32Array(outCap * 3);
  const scales = new Float32Array(outCap * 3);
  const rotations = new Float32Array(outCap * 4);
  const colors = new Float32Array(outCap * 4);
  const shL3Bytes = shDegree >= 1 ? new Uint8Array(outCap * 48) : null;
  const shScratch = shDegree >= 1 ? new Float32Array(45) : null;
  const shBasisCount = shDegree === 3 ? 15 : (shDegree === 2 ? 8 : (shDegree === 1 ? 3 : 0));

  let kept = 0;
  for (let i = 0; i < rawCount && kept < outCap; i += stride) {
    const px = readGltfComponent(posAcc, i, 0);
    const py = readGltfComponent(posAcc, i, 1);
    const pz = readGltfComponent(posAcc, i, 2);
    if (!Number.isFinite(px) || !Number.isFinite(py) || !Number.isFinite(pz) ||
        Math.abs(px) > 1000 || Math.abs(py) > 1000 || Math.abs(pz) > 1000) {
      continue;
    }

    let alpha = 0.90;
    if (opAcc) {
      const rawOp = readGltfComponent(opAcc, i, 0);
      alpha = opacityIsLogit
        ? 1.0 / (1.0 + Math.exp(-clamp(rawOp, -20, 20, 0)))
        : clamp(rawOp, 0, 1, 0.5);
    }
    if (alpha <= 0.002) continue;

    const o3 = kept * 3;
    const o4 = kept * 4;
    positions[o3] = px;
    positions[o3 + 1] = py;
    positions[o3 + 2] = pz;

    if (scaleAcc) {
      scales[o3] = clamp(Math.exp(clamp(readGltfComponent(scaleAcc, i, 0), -10, 3, -3)), MIN_SCALE, MAX_SCALE, 0.04);
      scales[o3 + 1] = clamp(Math.exp(clamp(readGltfComponent(scaleAcc, i, 1), -10, 3, -3)), MIN_SCALE, MAX_SCALE, 0.04);
      scales[o3 + 2] = clamp(Math.exp(clamp(readGltfComponent(scaleAcc, i, 2), -10, 3, -3)), MIN_SCALE, MAX_SCALE, 0.04);
    } else {
      scales[o3] = 0.04; scales[o3 + 1] = 0.04; scales[o3 + 2] = 0.04;
    }

    if (rotAcc) {
      normalizeQuat(
        readGltfComponent(rotAcc, i, 0),
        readGltfComponent(rotAcc, i, 1),
        readGltfComponent(rotAcc, i, 2),
        readGltfComponent(rotAcc, i, 3),
        rotations,
        o4
      );
    } else {
      rotations[o4] = 0; rotations[o4 + 1] = 0; rotations[o4 + 2] = 0; rotations[o4 + 3] = 1;
    }

    if (dcAcc) {
      colors[o4] = clamp(0.5 + SH_C0 * readGltfComponent(dcAcc, i, 0), 0, 1, 0.5);
      colors[o4 + 1] = clamp(0.5 + SH_C0 * readGltfComponent(dcAcc, i, 1), 0, 1, 0.5);
      colors[o4 + 2] = clamp(0.5 + SH_C0 * readGltfComponent(dcAcc, i, 2), 0, 1, 0.5);
    } else {
      colors[o4] = 0.72; colors[o4 + 1] = 0.72; colors[o4 + 2] = 0.76;
    }
    colors[o4 + 3] = alpha;

    if (shDegree >= 1 && shL3Bytes) {
      shScratch.fill(0);
      for (let k = 0; k < shBasisCount; k++) {
        const sa = shAccs[k];
        if (!sa) continue;
        shScratch[k * 3] = clamp(readGltfComponent(sa, i, 0), -MAX_SH_BAND_COEFF, MAX_SH_BAND_COEFF, 0);
        shScratch[k * 3 + 1] = clamp(readGltfComponent(sa, i, 1), -MAX_SH_BAND_COEFF, MAX_SH_BAND_COEFF, 0);
        shScratch[k * 3 + 2] = clamp(readGltfComponent(sa, i, 2), -MAX_SH_BAND_COEFF, MAX_SH_BAND_COEFF, 0);
      }
      packShL3Bytes48(shScratch, shL3Bytes, kept * 48);
    }
    kept++;
  }

  if (kept === 0) {
    throw new Error('KHR_gaussian_splatting primitive contained zero valid splats');
  }

  const finalColors = kept === outCap ? colors : new Float32Array(colors.subarray(0, kept * 4));
  return {
    count: kept,
    positions: kept === outCap ? positions : new Float32Array(positions.subarray(0, kept * 3)),
    scales: kept === outCap ? scales : new Float32Array(scales.subarray(0, kept * 3)),
    rotations: kept === outCap ? rotations : new Float32Array(rotations.subarray(0, kept * 4)),
    colors: finalColors,
    shDegree,
    shL3Bytes: shL3Bytes ? (kept === outCap ? shL3Bytes : new Uint8Array(shL3Bytes.subarray(0, kept * 48))) : null,
    antialiased: false,
    roomColor: computeOpacityWeightedRoomColor(finalColors, kept),
  };
}
