/**
 * Spherical Harmonics (SH L0..L3) 48-byte packing, evaluation math, quaternion normalization,
 * and opacity-weighted room tint helpers for 3D Gaussian Splatting.
 * Matches C# SplatShL3Packed, HLSL MiyukiGaussianSplat.shader, and Python golden vectors.
 * @module splatShMath
 */
import * as THREE from 'three';

export const SH_C0 = 0.28209479177387814;
export const SH_C1 = 0.4886025119029199;
export const SH_C2_0 = 1.0925484305920792;
export const SH_C2_1 = -1.0925484305920792;
export const SH_C2_2 = 0.31539156525252005;
export const SH_C2_3 = -1.0925484305920792;
export const SH_C2_4 = 0.5462742152960396;
export const SH_C3_0 = -0.5900435899266435;
export const SH_C3_1 = 2.890611442640554;
export const SH_C3_2 = -0.4570457994644658;
export const SH_C3_3 = 0.3731763325901154;
export const SH_C3_4 = -0.4570457994644658;
export const SH_C3_5 = 1.445305721320277;
export const SH_C3_6 = -0.5900435899266435;
export const MAX_SH_BAND_COEFF = 2.5;

export function roundToEven(val) {
  const f = Math.floor(val);
  const diff = val - f;
  if (diff < 0.5) return f;
  if (diff > 0.5) return f + 1;
  return (f % 2 === 0) ? f : f + 1;
}

/**
 * Packs 45 interleaved floats [basis0_R, basis0_G, basis0_B, ..., basis14_B] into 48 bytes
 * matching C# SplatShL3Packed and HLSL MiyukiGaussianSplat.shader byte-for-byte.
 * @param {Float32Array|number[]} interleaved45
 * @param {Uint8Array} [outBytes]
 * @param {number} [outOffset]
 * @returns {Uint8Array}
 */
export function packShL3Bytes48(interleaved45, outBytes = null, outOffset = 0) {
  const dst = outBytes || new Uint8Array(48);
  const bandMax = (start, end) => {
    let m = 0;
    for (let k = start; k < end; k++) {
      for (let c = 0; c < 3; c++) {
        const v = interleaved45[k * 3 + c];
        if (!Number.isFinite(v)) continue;
        const a = Math.abs(v);
        if (a > m) m = a;
      }
    }
    return Math.min(MAX_SH_BAND_COEFF, m);
  };

  const m1 = bandMax(0, 3);
  const m2 = bandMax(3, 8);
  const m3 = bandMax(8, 15);
  const s1U8 = m1 > 1e-6 ? Math.min(255, Math.max(1, Math.ceil((m1 / MAX_SH_BAND_COEFF) * 255))) : 0;
  const s2U8 = m2 > 1e-6 ? Math.min(255, Math.max(1, Math.ceil((m2 / MAX_SH_BAND_COEFF) * 255))) : 0;
  const s3U8 = m3 > 1e-6 ? Math.min(255, Math.max(1, Math.ceil((m3 / MAX_SH_BAND_COEFF) * 255))) : 0;
  const s1 = (s1U8 / 255) * MAX_SH_BAND_COEFF;
  const s2 = (s2U8 / 255) * MAX_SH_BAND_COEFF;
  const s3 = (s3U8 / 255) * MAX_SH_BAND_COEFF;

  for (let k = 0; k < 15; k++) {
    const sc = k < 3 ? s1 : (k < 8 ? s2 : s3);
    for (let c = 0; c < 3; c++) {
      const raw = interleaved45[k * 3 + c];
      const safe = Number.isFinite(raw) ? raw : 0;
      const q = sc > 1e-6 ? roundToEven(Math.max(-1, Math.min(1, safe / sc)) * 127) : 0;
      dst[outOffset + k * 3 + c] = Math.max(1, Math.min(255, q + 128));
    }
  }
  dst[outOffset + 45] = s1U8;
  dst[outOffset + 46] = s2U8;
  dst[outOffset + 47] = s3U8;
  return dst;
}

/**
 * Evaluates SH degree 0..3 RGB from DC color and packed 48-byte SplatShL3 record (matches C#/HLSL/Python).
 * @param {number[]} dcRgb
 * @param {Uint8Array} shBytes48
 * @param {number[]} viewDir
 * @param {number} shDegree
 * @returns {number[]}
 */
export function evaluateShL3Rgb(dcRgb, shBytes48, viewDir, shDegree) {
  if (!shBytes48 || shBytes48.length < 48 || shDegree <= 0) {
    return [
      Math.max(0, Math.min(1, dcRgb[0])),
      Math.max(0, Math.min(1, dcRgb[1])),
      Math.max(0, Math.min(1, dcRgb[2])),
    ];
  }
  const len = Math.hypot(viewDir[0], viewDir[1], viewDir[2]);
  const x = len > 1e-6 ? viewDir[0] / len : 0;
  const y = len > 1e-6 ? viewDir[1] / len : 0;
  const z = len > 1e-6 ? viewDir[2] / len : 1;
  const xx = x * x, yy = y * y, zz = z * z;
  const xy = x * y, yz = y * z, xz = x * z;
  const basis = [
    -SH_C1 * y,
    SH_C1 * z,
    -SH_C1 * x,
    SH_C2_0 * xy,
    SH_C2_1 * yz,
    SH_C2_2 * (2 * zz - xx - yy),
    SH_C2_3 * xz,
    SH_C2_4 * (xx - yy),
    SH_C3_0 * y * (3 * xx - yy),
    SH_C3_1 * (xy * z),
    SH_C3_2 * y * (4 * zz - xx - yy),
    SH_C3_3 * z * (2 * zz - 3 * xx - 3 * yy),
    SH_C3_4 * x * (4 * zz - xx - yy),
    SH_C3_5 * z * (xx - yy),
    SH_C3_6 * x * (xx - 3 * yy),
  ];
  const s1 = (shBytes48[45] / 255) * MAX_SH_BAND_COEFF;
  const s2 = (shBytes48[46] / 255) * MAX_SH_BAND_COEFF;
  const s3 = (shBytes48[47] / 255) * MAX_SH_BAND_COEFF;
  const count = shDegree === 1 ? 3 : (shDegree === 2 ? 8 : 15);
  let r = dcRgb[0], g = dcRgb[1], b = dcRgb[2];
  for (let k = 0; k < count; k++) {
    const sc = k < 3 ? s1 : (k < 8 ? s2 : s3);
    const bk = basis[k];
    r += bk * (((shBytes48[k * 3] - 128) / 127) * sc);
    g += bk * (((shBytes48[k * 3 + 1] - 128) / 127) * sc);
    b += bk * (((shBytes48[k * 3 + 2] - 128) / 127) * sc);
  }
  return [
    Math.max(0, Math.min(1, r)),
    Math.max(0, Math.min(1, g)),
    Math.max(0, Math.min(1, b)),
  ];
}

export function normalizeQuat(rx, ry, rz, rw, out, offset) {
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

export function computeOpacityWeightedRoomColor(colors, count) {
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
