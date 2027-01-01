/**
 * Offline Three.js 3D Gaussian Splatting renderer facade: static RGBA32F/RGBA8 DataTexture
 * packer (NearestFilter), same-origin Web Worker back-to-front index sorter, and public lifecycle.
 * Re-exports SH L3 math from `./splatShMath.js` and format parsers from `./splatParsers.js`.
 * @module gaussianSplat
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';
import { notifyAndroid } from './expressions.js';
import { clamp } from './mathAndDisposeUtils.js';
import {
  packShL3Bytes48,
  evaluateShL3Rgb,
  computeOpacityWeightedRoomColor,
} from './splatShMath.js';
import {
  MAX_MOBILE_SPLATS,
  MAX_SPLAT_FILE_BYTES,
  parseSplatBuffer,
  parsePlyBuffer,
  generateProceduralAlcoveSplats,
  parseSpzRawBuffer,
  parseGlbGaussianSplatBuffer,
  parseGltfGaussianSplatJson,
  gunzipSpzBounded,
} from './splatParsers.js';

export {
  MAX_MOBILE_SPLATS,
  packShL3Bytes48,
  evaluateShL3Rgb,
  parseSplatBuffer,
  parsePlyBuffer,
  generateProceduralAlcoveSplats,
  parseSpzRawBuffer,
  parseGlbGaussianSplatBuffer,
  parseGltfGaussianSplatJson,
};

const SORT_BUCKETS = 65536;
const SPLATS_PER_TEX_ROW = 256;
const SPLAT_TEX_WIDTH = SPLATS_PER_TEX_ROW * 4; // 1024 RGBA32F texels wide (4 texels/splat)
const SPLAT_SH_TEX_WIDTH = SPLATS_PER_TEX_ROW * 12; // 3072 RGBA8 texels wide (12 texels = 48B/splat)
const WORKER_SORT_THRESHOLD = 2048;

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
  shTexture: null,
  shTexHeight: 1,
  dummyDepthTexture: null,
  shDegree: 0,
  antialiased: false,
  depthOcclusionEnabled: true,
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
uniform sampler2D uShTex;
uniform vec2 uShTexSize;
uniform float uShDegree;

varying vec4 vColor;
varying vec2 vLocalUv;
varying float vEyeDepth;
varying float vHalfThickness;

vec3 rotateByQuat(vec3 v, vec4 q) {
  vec3 t = 2.0 * cross(q.xyz, v);
  return v + q.w * t + cross(q.xyz, t);
}

vec4 sampleShTexel(float colBase, float v, float tIdx) {
  return texture2D(uShTex, vec2((colBase + tIdx + 0.5) / uShTexSize.x, v));
}

vec3 decodeSh3(vec3 v01) {
  return (v01 * 255.0 - 128.0) / 127.0;
}

vec3 evaluateShL3(float row, float splatInRow, vec3 viewDirLocal, float degree) {
  float colShBase = splatInRow * 12.0;
  float vSh = (row + 0.5) / uShTexSize.y;
  vec4 t11 = sampleShTexel(colShBase, vSh, 11.0);
  float s1 = t11.g * 2.5;
  float s2 = t11.b * 2.5;
  float s3 = t11.a * 2.5;

  float x = viewDirLocal.x;
  float y = viewDirLocal.y;
  float z = viewDirLocal.z;
  vec3 acc = vec3(0.0);

  if (s1 > 1e-5) {
    vec4 t0 = sampleShTexel(colShBase, vSh, 0.0);
    vec4 t1 = sampleShTexel(colShBase, vSh, 1.0);
    vec4 t2 = sampleShTexel(colShBase, vSh, 2.0);
    const float kC1 = 0.4886025119029199;
    acc += (-kC1 * y) * (decodeSh3(t0.rgb) * s1);
    acc += ( kC1 * z) * (decodeSh3(vec3(t0.a, t1.r, t1.g)) * s1);
    acc += (-kC1 * x) * (decodeSh3(vec3(t1.b, t1.a, t2.r)) * s1);
  }

  if (degree >= 1.5 && s2 > 1e-5) {
    vec4 t2 = sampleShTexel(colShBase, vSh, 2.0);
    vec4 t3 = sampleShTexel(colShBase, vSh, 3.0);
    vec4 t4 = sampleShTexel(colShBase, vSh, 4.0);
    vec4 t5 = sampleShTexel(colShBase, vSh, 5.0);
    float xx = x * x, yy = y * y, zz = z * z;
    float xy = x * y, yz = y * z, xz = x * z;
    acc += ( 1.0925484305920792 * xy) * (decodeSh3(t2.gba) * s2);
    acc += (-1.0925484305920792 * yz) * (decodeSh3(t3.rgb) * s2);
    acc += ( 0.31539156525252005 * (2.0 * zz - xx - yy)) * (decodeSh3(vec3(t3.a, t4.r, t4.g)) * s2);
    acc += (-1.0925484305920792 * xz) * (decodeSh3(vec3(t4.b, t4.a, t5.r)) * s2);
    acc += ( 0.5462742152960396 * (xx - yy)) * (decodeSh3(t5.gba) * s2);
  }

  if (degree >= 2.5 && s3 > 1e-5) {
    vec4 t6 = sampleShTexel(colShBase, vSh, 6.0);
    vec4 t7 = sampleShTexel(colShBase, vSh, 7.0);
    vec4 t8 = sampleShTexel(colShBase, vSh, 8.0);
    vec4 t9 = sampleShTexel(colShBase, vSh, 9.0);
    vec4 t10 = sampleShTexel(colShBase, vSh, 10.0);
    float xx = x * x, yy = y * y, zz = z * z;
    float xy = x * y;
    acc += (-0.5900435899266435 * y * (3.0 * xx - yy)) * (decodeSh3(t6.rgb) * s3);
    acc += ( 2.890611442640554 * (xy * z)) * (decodeSh3(vec3(t6.a, t7.r, t7.g)) * s3);
    acc += (-0.4570457994644658 * y * (4.0 * zz - xx - yy)) * (decodeSh3(vec3(t7.b, t7.a, t8.r)) * s3);
    acc += ( 0.3731763325901154 * z * (2.0 * zz - 3.0 * xx - 3.0 * yy)) * (decodeSh3(t8.gba) * s3);
    acc += (-0.4570457994644658 * x * (4.0 * zz - xx - yy)) * (decodeSh3(t9.rgb) * s3);
    acc += ( 1.445305721320277 * z * (xx - yy)) * (decodeSh3(vec3(t9.a, t10.r, t10.g)) * s3);
    acc += (-0.5900435899266435 * x * (xx - 3.0 * yy)) * (decodeSh3(vec3(t10.b, t10.a, t11.r)) * s3);
  }

  return acc;
}

void main() {
  float idx = floor(aSplatIndex + 0.5);
  float row = floor(idx / 256.0);
  float splatInRow = idx - row * 256.0;
  float colBase = splatInRow * 4.0;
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
    vEyeDepth = 0.0;
    vHalfThickness = 0.05;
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
  float halfThick = clamp(sqrt(max(1e-6, ax.z * ax.z + ay.z * ay.z + az.z * az.z)) * 1.5, 0.015, 0.35);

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

  vec3 colRgb = aColor.rgb;
  if (uShDegree >= 0.5) {
    vec3 worldPos = (modelMatrix * vec4(aCenter, 1.0)).xyz;
    vec3 viewVec = worldPos - cameraPosition;
    mat3 mRot = mat3(modelMatrix);
    // Exact inverse under orthogonal rotation + non-uniform scale: (R*S)^-1 = S^-1 * R^T
    vec3 viewLocal = vec3(
      dot(mRot[0], viewVec) / max(dot(mRot[0], mRot[0]), 1e-6),
      dot(mRot[1], viewVec) / max(dot(mRot[1], mRot[1]), 1e-6),
      dot(mRot[2], viewVec) / max(dot(mRot[2], mRot[2]), 1e-6)
    );
    float vLen = length(viewLocal);
    vec3 viewDir = vLen > 1e-5 ? (viewLocal / vLen) : vec3(0.0, 0.0, 1.0);
    colRgb = clamp(colRgb + evaluateShL3(row, splatInRow, viewDir, uShDegree), 0.0, 1.0);
  }

  vLocalUv = position.xy * 2.5;
  vEyeDepth = -mvCenter.z;
  vHalfThickness = halfThick;
  vColor = vec4(colRgb, aColor.a);
}
`;

const SPLAT_FRAGMENT_SHADER = `
precision mediump float;

uniform sampler2D uSceneDepthTex;
uniform float uHasSceneDepthTex;
uniform float uDepthOcclusionEnabled;
uniform float uDepthOcclusionSoftness;
uniform vec2 uViewportSize;
uniform vec2 uCameraNearFar;

varying vec4 vColor;
varying vec2 vLocalUv;
varying float vEyeDepth;
varying float vHalfThickness;

float linearizeWebGlDepth(float depth01, float nearP, float farP) {
  float zNdc = depth01 * 2.0 - 1.0;
  return (2.0 * nearP * farP) / max(1e-5, (farP + nearP - zNdc * (farP - nearP)));
}

void main() {
  float r2 = dot(vLocalUv, vLocalUv);
  if (r2 > 6.25) discard;
  float alpha = vColor.a * exp(-0.5 * r2);
  if (alpha < 0.004) discard;

  if (uDepthOcclusionEnabled > 0.5 && uHasSceneDepthTex > 0.5) {
    vec2 screenUv = gl_FragCoord.xy / max(uViewportSize, vec2(1.0));
    float rawDepth = texture2D(uSceneDepthTex, screenUv).r;
    if (rawDepth < 0.9999) {
      float sceneEyeZ = linearizeWebGlDepth(rawDepth, uCameraNearFar.x, uCameraNearFar.y);
      float softRange = max(uDepthOcclusionSoftness, vHalfThickness);
      float occFade = smoothstep(0.0, softRange, sceneEyeZ - vEyeDepth);
      alpha *= occFade;
      if (alpha < 0.004) discard;
    }
  }

  gl_FragColor = vec4(vColor.rgb, alpha);
}
`;

export function setGaussianSplatDepthOcclusion(enabled, softness = 0.06) {
  sortState.depthOcclusionEnabled = Boolean(enabled);
  const safeSoft = clamp(Number(softness), 0.005, 0.5, 0.06);
  if (sortState.material) {
    sortState.material.depthTest = sortState.depthOcclusionEnabled;
    sortState.material.uniforms.uDepthOcclusionEnabled.value = sortState.depthOcclusionEnabled ? 1.0 : 0.0;
    sortState.material.uniforms.uDepthOcclusionSoftness.value = safeSoft;
  }
}

function ensureSortWorker() {
  if (sortState.workerFailed || typeof Worker === 'undefined') return null;
  if (sortState.worker) return sortState.worker;
  try {
    const workerUrl = new URL('./splatSortWorker.js', import.meta.url).href;
    const worker = new Worker(workerUrl);
    worker.onmessage = (e) => {
      const msg = e.data;
      if (!msg || (msg.type !== 'sorted' && msg.type !== 'stale')) return;
      sortState.workerBusy = false;

      if (msg.type === 'sorted' && msg.generation === sortState.generation && msg.indices instanceof Float32Array && sortState.attrIndex) {
        // Ping-pong transferable buffer ownership for zero GC allocations
        const prevArray = sortState.sortedIndices;
        sortState.sortedIndices = msg.indices;
        if (prevArray && prevArray.length === msg.indices.length) {
          sortState.spareIndices = prevArray;
        }
        sortState.attrIndex.array = sortState.sortedIndices;
        sortState.attrIndex.needsUpdate = true;
        sortState.workerCompletedSorts++;
      } else if (msg.indices instanceof Float32Array && msg.indices.length === sortState.capacity && !sortState.spareIndices) {
        sortState.spareIndices = msg.indices;
      }

      if (sortState.workerPendingPose) {
        const nextPose = sortState.workerPendingPose;
        sortState.workerPendingPose = null;
        if (sortState.count > WORKER_SORT_THRESHOLD && sortState.worker === worker) {
          dispatchWorkerSort(nextPose.cx, nextPose.cy, nextPose.cz, nextPose.dx, nextPose.dy, nextPose.dz);
        }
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

  // Pack optional 48B/splat RGBA8 SH1..3 DataTexture (3072 x texHeight <= 9.6 MB @ 200K splats)
  const shDegree = (data.shDegree && data.shL3Bytes && data.shL3Bytes.length >= count * 48)
    ? Math.max(0, Math.min(3, data.shDegree | 0))
    : 0;
  const shTexHeight = shDegree >= 1 ? texHeight : 1;
  const shTexData = shDegree >= 1
    ? new Uint8Array(SPLAT_SH_TEX_WIDTH * shTexHeight * 4)
    : new Uint8Array(12 * 4);
  if (shDegree >= 1) {
    shTexData.set(data.shL3Bytes.subarray(0, count * 48), 0);
  }
  if (sortState.shTexture) {
    sortState.shTexture.dispose();
  }
  const shTex = new THREE.DataTexture(
    shTexData,
    shDegree >= 1 ? SPLAT_SH_TEX_WIDTH : 12,
    shTexHeight,
    THREE.RGBAFormat,
    THREE.UnsignedByteType
  );
  shTex.minFilter = THREE.NearestFilter;
  shTex.magFilter = THREE.NearestFilter;
  shTex.generateMipmaps = false;
  shTex.wrapS = THREE.ClampToEdgeWrapping;
  shTex.wrapT = THREE.ClampToEdgeWrapping;
  shTex.needsUpdate = true;

  sortState.shTexture = shTex;
  sortState.shTexHeight = shTexHeight;
  sortState.shDegree = shDegree;
  sortState.antialiased = Boolean(data.antialiased);

  if (sortState.material) {
    sortState.material.uniforms.uSplatTex.value = tex;
    sortState.material.uniforms.uTexSize.value.set(SPLAT_TEX_WIDTH, texHeight);
    sortState.material.uniforms.uShTex.value = shTex;
    sortState.material.uniforms.uShTexSize.value.set(shDegree >= 1 ? SPLAT_SH_TEX_WIDTH : 12, shTexHeight);
    sortState.material.uniforms.uShDegree.value = shDegree;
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
    if (!sortState.dummyDepthTexture) {
      const dummyDepth = new THREE.DataTexture(new Uint8Array([255, 255, 255, 255]), 1, 1, THREE.RGBAFormat, THREE.UnsignedByteType);
      dummyDepth.minFilter = THREE.NearestFilter;
      dummyDepth.magFilter = THREE.NearestFilter;
      dummyDepth.generateMipmaps = false;
      dummyDepth.needsUpdate = true;
      sortState.dummyDepthTexture = dummyDepth;
    }
    sortState.material = new THREE.ShaderMaterial({
      uniforms: {
        uSplatTex: { value: sortState.splatTexture },
        uTexSize: { value: new THREE.Vector2(SPLAT_TEX_WIDTH, sortState.splatTexHeight) },
        uShTex: { value: sortState.shTexture || sortState.dummyDepthTexture },
        uShTexSize: { value: new THREE.Vector2(SPLAT_SH_TEX_WIDTH, sortState.shTexHeight) },
        uShDegree: { value: sortState.shDegree },
        uSceneDepthTex: { value: sortState.dummyDepthTexture },
        uHasSceneDepthTex: { value: 0.0 },
        uDepthOcclusionEnabled: { value: sortState.depthOcclusionEnabled ? 1.0 : 0.0 },
        uDepthOcclusionSoftness: { value: 0.06 },
        uViewportSize: { value: new THREE.Vector2(1, 1) },
        uCameraNearFar: { value: new THREE.Vector2(0.1, 100.0) },
      },
      vertexShader: SPLAT_VERTEX_SHADER,
      fragmentShader: SPLAT_FRAGMENT_SHADER,
      transparent: true,
      depthWrite: false,
      depthTest: sortState.depthOcclusionEnabled,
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
      // BP-18: Clear stale busy latch when posting a fresh init generation (stale in-flight replies
      // are also ignored safely by generation check, preventing permanent workerBusy freezes).
      sortState.workerBusy = false;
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
  if (data.positions && data.positions.length >= 3) {
    let minX = Infinity, minY = Infinity, minZ = Infinity;
    let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
    const stride = Math.max(1, Math.floor(count / 512));
    for (let i = 0; i < count; i += stride) {
      const px = data.positions[i * 3];
      const py = data.positions[i * 3 + 1];
      const pz = data.positions[i * 3 + 2];
      if (!Number.isFinite(px) || !Number.isFinite(py) || !Number.isFinite(pz)) continue;
      if (px < minX) minX = px;
      if (py < minY) minY = py;
      if (pz < minZ) minZ = pz;
      if (px > maxX) maxX = px;
      if (py > maxY) maxY = py;
      if (pz > maxZ) maxZ = pz;
    }
    if (Number.isFinite(minX) && maxX > minX) {
      viewerState.gaussianSplatBoundsSize = [
        Math.max(1.5, Math.min(30.0, maxX - minX)),
        Math.max(1.8, Math.min(12.0, maxY - minY)),
        Math.max(1.5, Math.min(30.0, maxZ - minZ)),
      ];
    }
  }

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
    capacity: sortState.capacity,
    generation: sortState.generation,
    maxMobileSplats: MAX_MOBILE_SPLATS,
    texWidth: SPLAT_TEX_WIDTH,
    texHeight: sortState.splatTexHeight,
    shDegree: sortState.shDegree,
    hasShL3: sortState.shDegree >= 1 && Boolean(sortState.shTexture),
    shTexWidth: sortState.shDegree >= 1 ? SPLAT_SH_TEX_WIDTH : 12,
    shTexHeight: sortState.shTexHeight,
    antialiased: sortState.antialiased,
    depthOcclusionEnabled: sortState.depthOcclusionEnabled,
    minFilter: sortState.splatTexture ? sortState.splatTexture.minFilter : null,
    magFilter: sortState.splatTexture ? sortState.splatTexture.magFilter : null,
    shMinFilter: sortState.shTexture ? sortState.shTexture.minFilter : null,
    shMagFilter: sortState.shTexture ? sortState.shTexture.magFilter : null,
    workerActive: Boolean(sortState.worker),
    workerBusy: Boolean(sortState.workerBusy),
    workerCompletedSorts: sortState.workerCompletedSorts,
  };
}

/**
 * Fetches and parses a .splat, .spz, .glb/.gltf, or binary little-endian .ply file into the Gaussian Splat stage.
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
    if (buf.byteLength > MAX_SPLAT_FILE_BYTES) {
      throw new Error('Gaussian splat payload exceeds 64 MB cap');
    }
    if (token !== viewerState.gaussianSplatLoadToken) return false;

    const headBytes = new Uint8Array(buf, 0, Math.min(4, buf.byteLength));
    const lowerCleanUrl = cleanUrl.split('?')[0].toLowerCase();
    const isGlbMagic =
      headBytes.length >= 4 &&
      headBytes[0] === 0x67 &&
      headBytes[1] === 0x6c &&
      headBytes[2] === 0x54 &&
      headBytes[3] === 0x46;
    const isGlbExt = lowerCleanUrl.endsWith('.glb');
    const isGltfExt = lowerCleanUrl.endsWith('.gltf');
    const isGzipMagic = headBytes.length >= 2 && headBytes[0] === 0x1f && headBytes[1] === 0x8b;
    const isSpzExt = lowerCleanUrl.endsWith('.spz');
    const isPlyMagic =
      headBytes.length >= 3 &&
      headBytes[0] === 0x70 &&
      headBytes[1] === 0x6c &&
      headBytes[2] === 0x79;
    const isPlyExt = lowerCleanUrl.endsWith('.ply');
    let parsed;
    if (isGlbMagic || isGlbExt) {
      if (!isGlbMagic) {
        throw new Error('GLB Gaussian splat payload missing glTF magic header');
      }
      parsed = await parseGlbGaussianSplatBuffer(buf);
    } else if (isGltfExt) {
      const text = new TextDecoder('utf-8', { fatal: true }).decode(new Uint8Array(buf));
      parsed = await parseGltfGaussianSplatJson(text);
    } else if (isGzipMagic || isSpzExt) {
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

function releaseSortWorkerAndPeakBuffers() {
  if (sortState.worker) {
    try {
      sortState.worker.terminate();
    } catch (_) {
      /* ignore */
    }
    sortState.worker = null;
  }
  sortState.workerBusy = false;
  sortState.workerPendingPose = null;
  sortState.capacity = 0;
  sortState.count = 0;
  sortState.srcPos = null;
  sortState.srcScale = null;
  sortState.srcRot = null;
  sortState.srcColor = null;
  sortState.sortedIndices = null;
  sortState.spareIndices = null;
  sortState.depths = null;
  sortState.buckets = null;
  if (sortState.geometry) {
    sortState.geometry.dispose();
    sortState.geometry = null;
  }
  sortState.attrIndex = null;
  if (sortState.splatTexture) {
    sortState.splatTexture.dispose();
    sortState.splatTexture = null;
  }
  if (sortState.shTexture) {
    sortState.shTexture.dispose();
    sortState.shTexture = null;
  }
}

/**
 * Terminates the sort worker, releases peak 200K-splat typed-array/GPU buffers, and
 * restores the lightweight procedural cozy lantern alcove fallback splat scene.
 */
export function clearGaussianSplat() {
  viewerState.gaussianSplatLoadToken++;
  releaseSortWorkerAndPeakBuffers();
  ensureGaussianSplatGroup();
  applySplatData(generateProceduralAlcoveSplats(600));
  if (sceneContext.camera) {
    updateGaussianSplatSort(sceneContext.camera);
  }
}
