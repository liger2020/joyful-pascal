/**
 * Alpha-safe 3-pass HalfFloat Dual-Kawase selective bloom and filmic composite pass.
 * Preserves transparent WebGL canvas alpha for AR Desk Mode and CSS gradient backdrops.
 * @module postfx
 */
import * as THREE from 'three';
import { viewerState } from './state.js';
import { sceneContext } from './scene.js';

const FULLSCREEN_VERT = /* glsl */ `
  varying vec2 vUv;
  void main() {
    vUv = uv;
    gl_Position = vec4(position.xy, 0.0, 1.0);
  }
`;

const PREFILTER_FRAG = /* glsl */ `
  precision highp float;
  uniform sampler2D tInput;
  uniform vec2 uTexelSize;
  uniform float uThreshold;
  uniform float uKnee;
  varying vec2 vUv;

  vec3 sampleWeighted(vec2 uv) {
    vec4 s = texture2D(tInput, uv);
    // Un-premultiply safely where alpha > 0, weight out empty alpha pixels
    float a = clamp(s.a, 0.0, 1.0);
    vec3 rgb = a > 0.001 ? (s.rgb / a) : vec3(0.0);
    rgb = clamp(rgb, vec3(0.0), vec3(8.0));
    return rgb * a;
  }

  void main() {
    // 4-tap box downsample + soft-knee luminance threshold
    vec3 c = 0.25 * (
      sampleWeighted(vUv + uTexelSize * vec2(-0.5, -0.5)) +
      sampleWeighted(vUv + uTexelSize * vec2( 0.5, -0.5)) +
      sampleWeighted(vUv + uTexelSize * vec2(-0.5,  0.5)) +
      sampleWeighted(vUv + uTexelSize * vec2( 0.5,  0.5))
    );
    float br = max(c.r, max(c.g, c.b));
    float rq = clamp(br - uThreshold + uKnee, 0.0, 2.0 * uKnee);
    rq = (rq * rq) / max(4.0 * uKnee, 1e-4);
    float contrib = max(rq, br - uThreshold) / max(br, 1e-4);
    gl_FragColor = vec4(c * max(contrib, 0.0), 1.0);
  }
`;

const KAWASE_DOWN_FRAG = /* glsl */ `
  precision highp float;
  uniform sampler2D tInput;
  uniform vec2 uHalfPixel;
  varying vec2 vUv;

  void main() {
    vec4 sum = texture2D(tInput, vUv) * 4.0;
    sum += texture2D(tInput, vUv - uHalfPixel.xy);
    sum += texture2D(tInput, vUv + uHalfPixel.xy);
    sum += texture2D(tInput, vUv + vec2(uHalfPixel.x, -uHalfPixel.y));
    sum += texture2D(tInput, vUv - vec2(uHalfPixel.x, -uHalfPixel.y));
    gl_FragColor = vec4(sum.rgb * 0.125, 1.0);
  }
`;

const KAWASE_UP_FRAG = /* glsl */ `
  precision highp float;
  uniform sampler2D tInput;
  uniform sampler2D tHigher;
  uniform vec2 uHalfPixel;
  uniform float uHigherWeight;
  varying vec2 vUv;

  void main() {
    vec4 sum = texture2D(tInput, vUv + vec2(-uHalfPixel.x * 2.0, 0.0));
    sum += texture2D(tInput, vUv + vec2(-uHalfPixel.x,  uHalfPixel.y)) * 2.0;
    sum += texture2D(tInput, vUv + vec2(0.0,  uHalfPixel.y * 2.0));
    sum += texture2D(tInput, vUv + vec2( uHalfPixel.x,  uHalfPixel.y)) * 2.0;
    sum += texture2D(tInput, vUv + vec2( uHalfPixel.x * 2.0, 0.0));
    sum += texture2D(tInput, vUv + vec2( uHalfPixel.x, -uHalfPixel.y)) * 2.0;
    sum += texture2D(tInput, vUv + vec2(0.0, -uHalfPixel.y * 2.0));
    sum += texture2D(tInput, vUv + vec2(-uHalfPixel.x, -uHalfPixel.y)) * 2.0;
    vec3 up = sum.rgb / 12.0;
    vec3 higher = texture2D(tHigher, vUv).rgb * uHigherWeight;
    gl_FragColor = vec4(up + higher, 1.0);
  }
`;

const COMPOSITE_FRAG = /* glsl */ `
  precision highp float;
  uniform sampler2D tScene;
  uniform sampler2D tBloom;
  uniform sampler2D tArDepth;
  uniform float uBloomIntensity;
  uniform float uExposure;
  uniform float uToneMappingMode;
  uniform float uVignetteStrength;
  uniform float uContrastBoost;
  uniform float uArDepthEnabled;
  uniform vec2 uArDepthRange;
  uniform float uArAvatarDepth;
  uniform vec2 uArDepthTexelSize;
  varying vec2 vUv;

  vec3 neutralToneMapping(vec3 color) {
    const float startCompression = 0.8 - 0.04;
    const float desaturation = 0.15;
    float x = min(color.r, min(color.g, color.b));
    float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
    color -= offset;
    float peak = max(color.r, max(color.g, color.b));
    if (peak < startCompression) return color;
    float d = 1.0 - startCompression;
    float newPeak = 1.0 - d * d / (peak + d - startCompression);
    color *= newPeak / peak;
    float g = 1.0 - 1.0 / (desaturation * (peak - newPeak) + 1.0);
    return mix(color, vec3(newPeak), g);
  }

  vec3 acesFilmicToneMapping(vec3 x) {
    const mat3 ACESInputMat = mat3(
      0.59719, 0.07600, 0.02840,
      0.35458, 0.90834, 0.13383,
      0.04823, 0.01566, 0.83777
    );
    const mat3 ACESOutputMat = mat3(
       1.60475, -0.10208, -0.00327,
      -0.53108,  1.10813, -0.07276,
      -0.07367, -0.00605,  1.07602
    );
    vec3 v = ACESInputMat * (x / 0.6);
    vec3 a = v * (v + 0.0245786) - 0.000090537;
    vec3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
    return clamp(ACESOutputMat * (a / b), 0.0, 1.0);
  }

  vec3 linearToSrgb(vec3 c) {
    vec3 lo = c * 12.92;
    vec3 hi = 1.055 * pow(max(c, vec3(0.0)), vec3(1.0 / 2.4)) - 0.055;
    return mix(lo, hi, step(vec3(0.0031308), c));
  }

  vec3 applyToneMap(vec3 hdr) {
    vec3 exposed = max(hdr * uExposure, vec3(0.0));
    vec3 mapped = uToneMappingMode > 0.5
      ? acesFilmicToneMapping(exposed)
      : neutralToneMapping(exposed);
    vec3 srgb = linearToSrgb(clamp(mapped, 0.0, 1.0));
    // Gentle S-curve micro-contrast polish
    vec3 sCurve = srgb * srgb * (3.0 - 2.0 * srgb);
    return mix(srgb, sCurve, uContrastBoost);
  }

  void main() {
    vec4 sceneTexel = texture2D(tScene, vUv);
    float sceneAlpha = clamp(sceneTexel.a, 0.0, 1.0);
    vec3 straightScene = sceneAlpha > 0.001 ? max(sceneTexel.rgb / sceneAlpha, vec3(0.0)) : vec3(0.0);
    vec3 bloomHdr = max(texture2D(tBloom, vUv).rgb, vec3(0.0)) * uBloomIntensity;

    vec3 mappedScene = applyToneMap(straightScene + bloomHdr);
    vec3 mappedHalo = applyToneMap(bloomHdr);

    if (uVignetteStrength > 0.001) {
      vec2 d = (vUv - 0.5) * vec2(1.15, 1.0);
      float vig = 1.0 - smoothstep(0.42, 0.96, length(d)) * uVignetteStrength;
      mappedScene *= vig;
    }

    // Premultiplied alpha composite preserving transparent AR passthrough and CSS backdrops
    float haloAlpha = clamp(max(mappedHalo.r, max(mappedHalo.g, mappedHalo.b)) * 0.72, 0.0, 0.85);
    vec3 premulRgb = mappedScene * sceneAlpha + mappedHalo * (1.0 - sceneAlpha);
    float outAlpha = clamp(sceneAlpha + haloAlpha * (1.0 - sceneAlpha), 0.0, 1.0);

    // U7: Edge-aware bilateral ARCore Depth occlusion (real tabletop objects closer than Miyuki occlude cleanly)
    if (uArDepthEnabled > 0.5 && outAlpha > 0.001) {
      float cRaw = texture2D(tArDepth, vUv).r;
      if (cRaw > 0.002) {
        vec2 ts = uArDepthTexelSize;
        float s0 = texture2D(tArDepth, vUv + vec2( ts.x, 0.0)).r;
        float s1 = texture2D(tArDepth, vUv + vec2(-ts.x, 0.0)).r;
        float s2 = texture2D(tArDepth, vUv + vec2(0.0,  ts.y)).r;
        float s3 = texture2D(tArDepth, vUv + vec2(0.0, -ts.y)).r;
        float wSum = 1.0;
        float dSum = cRaw;
        float w0 = step(0.002, s0) * exp(-abs(s0 - cRaw) * 24.0);
        float w1 = step(0.002, s1) * exp(-abs(s1 - cRaw) * 24.0);
        float w2 = step(0.002, s2) * exp(-abs(s2 - cRaw) * 24.0);
        float w3 = step(0.002, s3) * exp(-abs(s3 - cRaw) * 24.0);
        dSum += s0 * w0 + s1 * w1 + s2 * w2 + s3 * w3;
        wSum += w0 + w1 + w2 + w3;
        float normDepth = clamp((dSum / wSum) * (255.0 / 254.0) - (1.0 / 254.0), 0.0, 1.0);
        float realDepthM = mix(uArDepthRange.x, uArDepthRange.y, normDepth);
        float vis = smoothstep(uArAvatarDepth - 0.10, uArAvatarDepth - 0.02, realDepthM);
        premulRgb *= vis;
        outAlpha *= vis;
      }
    }

    gl_FragColor = vec4(premulRgb, outAlpha);
  }
`;

const postFxState = {
  initialized: false,
  supported: false,
  failed: false,
  width: 0,
  height: 0,
  sceneRT: null,
  down1RT: null,
  down2RT: null,
  down3RT: null,
  up2RT: null,
  up1RT: null,
  orthoCam: null,
  quadGeo: null,
  prefilterScene: null,
  prefilterMat: null,
  downScene: null,
  downMat: null,
  upScene: null,
  upMat: null,
  compositeScene: null,
  compositeMat: null,
  dummyDepthTex: null,
};

function canUsePostFx(renderer) {
  if (!renderer || !renderer.isWebGLRenderer) return false;
  if (typeof renderer.getContext !== 'function' || typeof renderer.setRenderTarget !== 'function') return false;
  if (typeof renderer.getDrawingBufferSize !== 'function') return false;
  const gl = renderer.getContext();
  if (!gl) return false;
  const isWebGL2 = Boolean(renderer.capabilities && renderer.capabilities.isWebGL2);
  if (isWebGL2) {
    const extFloat = gl.getExtension('EXT_color_buffer_float');
    const extHalf = gl.getExtension('EXT_color_buffer_half_float');
    return Boolean(extFloat || extHalf);
  }
  return Boolean(gl.getExtension('EXT_color_buffer_half_float'));
}

function createRT(w, h, withDepth = false, samples = 0) {
  const opts = {
    type: THREE.HalfFloatType,
    format: THREE.RGBAFormat,
    minFilter: THREE.LinearFilter,
    magFilter: THREE.LinearFilter,
    depthBuffer: withDepth,
    stencilBuffer: false,
  };
  if (samples > 0) {
    opts.samples = samples;
  }
  const rt = new THREE.WebGLRenderTarget(Math.max(2, w), Math.max(2, h), opts);
  rt.texture.generateMipmaps = false;
  rt.texture.colorSpace = THREE.LinearSRGBColorSpace;
  return rt;
}

function disposeTargets() {
  for (const key of ['sceneRT', 'down1RT', 'down2RT', 'down3RT', 'up2RT', 'up1RT']) {
    if (postFxState[key]) {
      postFxState[key].dispose();
      postFxState[key] = null;
    }
  }
}

/**
 * Releases all Dual-Kawase PostFX GPU resources (render targets, fullscreen quad, shader materials,
 * and dummy depth texture) cleanly on page teardown.
 */
export function disposePostFx() {
  disposeTargets();
  if (postFxState.dummyDepthTex) {
    postFxState.dummyDepthTex.dispose();
    postFxState.dummyDepthTex = null;
  }
  if (postFxState.quadGeo) {
    postFxState.quadGeo.dispose();
    postFxState.quadGeo = null;
  }
  for (const matKey of ['prefilterMat', 'downMat', 'upMat', 'compositeMat']) {
    if (postFxState[matKey]) {
      postFxState[matKey].dispose();
      postFxState[matKey] = null;
    }
  }
  postFxState.prefilterScene = null;
  postFxState.downScene = null;
  postFxState.upScene = null;
  postFxState.compositeScene = null;
  postFxState.orthoCam = null;
  postFxState.initialized = false;
  postFxState.supported = false;
  postFxState.failed = false;
  postFxState.width = 0;
  postFxState.height = 0;
}

function allocateTargets(renderer, width, height) {
  disposeTargets();
  const w = Math.max(4, Math.round(width));
  const h = Math.max(4, Math.round(height));
  const w2 = Math.max(2, w >> 1);
  const h2 = Math.max(2, h >> 1);
  const w4 = Math.max(2, w >> 2);
  const h4 = Math.max(2, h >> 2);
  const w8 = Math.max(2, w >> 3);
  const h8 = Math.max(2, h >> 3);

  const isWebGL2 = Boolean(renderer.capabilities && renderer.capabilities.isWebGL2);
  const maxSamples = isWebGL2 ? (renderer.capabilities.maxSamples || 0) : 0;
  // 2x MSAA on WebGL2 RGBA16F delivers crisp silhouettes with low TBDR tile bandwidth
  const sceneSamples = isWebGL2 && maxSamples >= 2 ? 2 : 0;

  postFxState.sceneRT = createRT(w, h, true, sceneSamples);
  postFxState.down1RT = createRT(w2, h2, false, 0);
  postFxState.down2RT = createRT(w4, h4, false, 0);
  postFxState.down3RT = createRT(w8, h8, false, 0);
  postFxState.up2RT = createRT(w4, h4, false, 0);
  postFxState.up1RT = createRT(w2, h2, false, 0);
  postFxState.width = w;
  postFxState.height = h;
}

function ensureInitialized(renderer) {
  if (postFxState.failed) return false;
  if (postFxState.initialized) return postFxState.supported;

  postFxState.initialized = true;
  postFxState.supported = canUsePostFx(renderer);
  if (!postFxState.supported) return false;

  try {
    const drawSize = new THREE.Vector2();
    renderer.getDrawingBufferSize(drawSize);
    const w = Math.max(4, Math.round(drawSize.x || window.innerWidth || 1280));
    const h = Math.max(4, Math.round(drawSize.y || window.innerHeight || 720));

    postFxState.orthoCam = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
    postFxState.quadGeo = new THREE.PlaneGeometry(2, 2);

    postFxState.prefilterMat = new THREE.ShaderMaterial({
      uniforms: {
        tInput: { value: null },
        uTexelSize: { value: new THREE.Vector2(1 / w, 1 / h) },
        uThreshold: { value: 0.88 },
        uKnee: { value: 0.45 },
      },
      vertexShader: FULLSCREEN_VERT,
      fragmentShader: PREFILTER_FRAG,
      depthTest: false,
      depthWrite: false,
      toneMapped: false,
    });
    postFxState.prefilterScene = new THREE.Scene();
    postFxState.prefilterScene.add(new THREE.Mesh(postFxState.quadGeo, postFxState.prefilterMat));

    postFxState.downMat = new THREE.ShaderMaterial({
      uniforms: {
        tInput: { value: null },
        uHalfPixel: { value: new THREE.Vector2(0.5 / w, 0.5 / h) },
      },
      vertexShader: FULLSCREEN_VERT,
      fragmentShader: KAWASE_DOWN_FRAG,
      depthTest: false,
      depthWrite: false,
      toneMapped: false,
    });
    postFxState.downScene = new THREE.Scene();
    postFxState.downScene.add(new THREE.Mesh(postFxState.quadGeo, postFxState.downMat));

    postFxState.upMat = new THREE.ShaderMaterial({
      uniforms: {
        tInput: { value: null },
        tHigher: { value: null },
        uHalfPixel: { value: new THREE.Vector2(0.5 / w, 0.5 / h) },
        uHigherWeight: { value: 0.65 },
      },
      vertexShader: FULLSCREEN_VERT,
      fragmentShader: KAWASE_UP_FRAG,
      depthTest: false,
      depthWrite: false,
      toneMapped: false,
    });
    postFxState.upScene = new THREE.Scene();
    postFxState.upScene.add(new THREE.Mesh(postFxState.quadGeo, postFxState.upMat));

    const isWebGL2 = Boolean(renderer.capabilities && renderer.capabilities.isWebGL2);
    postFxState.dummyDepthTex = new THREE.DataTexture(
      new Uint8Array([0]),
      1,
      1,
      isWebGL2 ? THREE.RedFormat : THREE.LuminanceFormat,
      THREE.UnsignedByteType
    );
    postFxState.dummyDepthTex.minFilter = THREE.NearestFilter;
    postFxState.dummyDepthTex.magFilter = THREE.NearestFilter;
    postFxState.dummyDepthTex.needsUpdate = true;
    postFxState.compositeMat = new THREE.ShaderMaterial({
      uniforms: {
        tScene: { value: null },
        tBloom: { value: null },
        tArDepth: { value: postFxState.dummyDepthTex },
        uBloomIntensity: { value: 0.22 },
        uExposure: { value: 1.05 },
        uToneMappingMode: { value: 0.0 },
        uVignetteStrength: { value: 0.14 },
        uContrastBoost: { value: 0.03 },
        uArDepthEnabled: { value: 0.0 },
        uArDepthRange: { value: new THREE.Vector2(0.15, 4.0) },
        uArAvatarDepth: { value: 1.45 },
        uArDepthTexelSize: { value: new THREE.Vector2(1 / 64, 1 / 48) },
      },
      vertexShader: FULLSCREEN_VERT,
      fragmentShader: COMPOSITE_FRAG,
      depthTest: false,
      depthWrite: false,
      transparent: false,
      toneMapped: false,
    });
    postFxState.compositeScene = new THREE.Scene();
    postFxState.compositeScene.add(new THREE.Mesh(postFxState.quadGeo, postFxState.compositeMat));

    allocateTargets(renderer, w, h);
    return true;
  } catch (err) {
    console.warn('[PostFX] HalfFloat Dual-Kawase initialization failed, falling back to direct render:', err);
    disposePostFx();
    postFxState.initialized = true;
    postFxState.failed = true;
    postFxState.supported = false;
    return false;
  }
}

const _drawSize = new THREE.Vector2();

/**
 * Resizes HalfFloat Dual-Kawase render targets when viewport dimensions change.
 */
export function resizePostFx() {
  const { renderer } = sceneContext;
  if (!postFxState.supported || !renderer || typeof renderer.getDrawingBufferSize !== 'function') return;
  renderer.getDrawingBufferSize(_drawSize);
  const w = Math.max(4, Math.round(_drawSize.x || 0));
  const h = Math.max(4, Math.round(_drawSize.y || 0));
  if (w > 0 && h > 0 && (w !== postFxState.width || h !== postFxState.height)) {
    allocateTargets(renderer, w, h);
  }
}

function getActiveBloomTuning() {
  const isAr = Boolean(viewerState.isArPassthrough || viewerState.currentEnvironmentPreset === 'AR Desk Mode');
  const scale = Number.isFinite(viewerState.postFxIntensityScale)
    ? THREE.MathUtils.clamp(viewerState.postFxIntensityScale, 0.0, 1.0)
    : 1.0;
  let base;
  if (isAr) {
    base = { threshold: 1.18, intensity: 0.12, vignette: 0.0, contrast: 0.02 };
  } else {
    const stage = viewerState.currentRoomStage || 'Cozy Study Desk';
    const env = viewerState.currentEnvironmentPreset || 'Studio Dark';
    if (stage === 'Night Balcony' || env === 'Midnight Neon') {
      base = { threshold: 1.02, intensity: 0.26, vignette: 0.18, contrast: 0.035 };
    } else if (stage === 'Cafe Window' || env === 'Sunset Warmth') {
      base = { threshold: 1.04, intensity: 0.22, vignette: 0.14, contrast: 0.03 };
    } else if (stage === 'Gaussian Splat Room') {
      base = { threshold: 1.08, intensity: 0.16, vignette: 0.12, contrast: 0.025 };
    } else {
      base = { threshold: 1.12, intensity: 0.18, vignette: 0.12, contrast: 0.025 };
    }
  }
  return {
    threshold: base.threshold,
    intensity: base.intensity * scale,
    vignette: base.vignette,
    contrast: base.contrast,
  };
}

/**
 * Renders the active scene through the alpha-safe 3-pass HalfFloat Dual-Kawase bloom pipeline,
 * falling back cleanly to `renderer.render(scene, camera)` on mock renderers or legacy GPUs.
 * @param {THREE.WebGLRenderer} renderer
 * @param {THREE.Scene} scene
 * @param {THREE.Camera} camera
 * @returns {boolean} true if rendered through Dual-Kawase post-process, false if direct fallback.
 */
export function renderSceneWithPostFx(renderer, scene, camera) {
  if (!renderer || !scene || !camera) return false;
  if (viewerState.postFxEnabled === false || !ensureInitialized(renderer)) {
    renderer.render(scene, camera);
    return false;
  }

  renderer.getDrawingBufferSize(_drawSize);
  const w = Math.max(4, Math.round(_drawSize.x || 0));
  const h = Math.max(4, Math.round(_drawSize.y || 0));
  if (w !== postFxState.width || h !== postFxState.height) {
    allocateTargets(renderer, w, h);
  }

  const tuning = getActiveBloomTuning();
  const prevTarget = renderer.getRenderTarget();
  const prevToneMapping = renderer.toneMapping;
  const prevExposure = renderer.toneMappingExposure;
  const prevAutoClear = renderer.autoClear;

  try {
    // Pass 0: Render scene into linear HDR HalfFloat RGBA target preserving alpha = 0 background
    renderer.toneMapping = THREE.NoToneMapping;
    renderer.setRenderTarget(postFxState.sceneRT);
    renderer.autoClear = true;
    renderer.setClearColor(0x000000, 0);
    renderer.clear(true, true, false);
    renderer.render(scene, camera);

    // Pass 1: Soft-knee bright prefilter -> 1/2 resolution
    postFxState.prefilterMat.uniforms.tInput.value = postFxState.sceneRT.texture;
    postFxState.prefilterMat.uniforms.uTexelSize.value.set(1 / postFxState.width, 1 / postFxState.height);
    postFxState.prefilterMat.uniforms.uThreshold.value = tuning.threshold;
    renderer.setRenderTarget(postFxState.down1RT);
    renderer.render(postFxState.prefilterScene, postFxState.orthoCam);

    // Pass 2a: Dual-Kawase Downsample 1/2 -> 1/4
    postFxState.downMat.uniforms.tInput.value = postFxState.down1RT.texture;
    postFxState.downMat.uniforms.uHalfPixel.value.set(
      0.5 / postFxState.down1RT.width,
      0.5 / postFxState.down1RT.height
    );
    renderer.setRenderTarget(postFxState.down2RT);
    renderer.render(postFxState.downScene, postFxState.orthoCam);

    // Pass 2b: Dual-Kawase Downsample 1/4 -> 1/8
    postFxState.downMat.uniforms.tInput.value = postFxState.down2RT.texture;
    postFxState.downMat.uniforms.uHalfPixel.value.set(
      0.5 / postFxState.down2RT.width,
      0.5 / postFxState.down2RT.height
    );
    renderer.setRenderTarget(postFxState.down3RT);
    renderer.render(postFxState.downScene, postFxState.orthoCam);

    // Pass 3a: Dual-Kawase Upsample 1/8 -> 1/4 + merge 1/4
    postFxState.upMat.uniforms.tInput.value = postFxState.down3RT.texture;
    postFxState.upMat.uniforms.tHigher.value = postFxState.down2RT.texture;
    postFxState.upMat.uniforms.uHalfPixel.value.set(
      0.5 / postFxState.down3RT.width,
      0.5 / postFxState.down3RT.height
    );
    postFxState.upMat.uniforms.uHigherWeight.value = 0.65;
    renderer.setRenderTarget(postFxState.up2RT);
    renderer.render(postFxState.upScene, postFxState.orthoCam);

    // Pass 3b: Dual-Kawase Upsample 1/4 -> 1/2 + merge 1/2
    postFxState.upMat.uniforms.tInput.value = postFxState.up2RT.texture;
    postFxState.upMat.uniforms.tHigher.value = postFxState.down1RT.texture;
    postFxState.upMat.uniforms.uHalfPixel.value.set(
      0.5 / postFxState.up2RT.width,
      0.5 / postFxState.up2RT.height
    );
    postFxState.upMat.uniforms.uHigherWeight.value = 0.50;
    renderer.setRenderTarget(postFxState.up1RT);
    renderer.render(postFxState.upScene, postFxState.orthoCam);

    // Pass 4: Alpha-safe filmic tone mapping + premultiplied composite to screen
    const cinemaEv = Number.isFinite(viewerState.cinemaExposureBiasEv)
      ? Math.max(-3.0, Math.min(3.0, viewerState.cinemaExposureBiasEv))
      : 0.0;
    const exposureMult = cinemaEv !== 0.0 ? Math.pow(2.0, cinemaEv) : 1.0;
    postFxState.compositeMat.uniforms.tScene.value = postFxState.sceneRT.texture;
    postFxState.compositeMat.uniforms.tBloom.value = postFxState.up1RT.texture;
    postFxState.compositeMat.uniforms.uBloomIntensity.value = tuning.intensity;
    postFxState.compositeMat.uniforms.uExposure.value = (prevExposure || 1.05) * exposureMult;
    postFxState.compositeMat.uniforms.uToneMappingMode.value =
      prevToneMapping === THREE.ACESFilmicToneMapping ? 1.0 : 0.0;
    postFxState.compositeMat.uniforms.uVignetteStrength.value = tuning.vignette;
    postFxState.compositeMat.uniforms.uContrastBoost.value = tuning.contrast;

    const arDepth = viewerState.arDepthOcclusion;
    const depthOn = Boolean(arDepth && arDepth.enabled && arDepth.texture);
    postFxState.compositeMat.uniforms.uArDepthEnabled.value = depthOn ? 1.0 : 0.0;
    postFxState.compositeMat.uniforms.tArDepth.value = depthOn ? arDepth.texture : postFxState.dummyDepthTex;
    if (depthOn) {
      postFxState.compositeMat.uniforms.uArDepthRange.value.set(arDepth.minRangeM || 0.15, arDepth.maxRangeM || 4.0);
      postFxState.compositeMat.uniforms.uArAvatarDepth.value = arDepth.avatarDepthM || 1.45;
      postFxState.compositeMat.uniforms.uArDepthTexelSize.value.set(
        1 / Math.max(1, arDepth.gridWidth || 64),
        1 / Math.max(1, arDepth.gridHeight || 48)
      );
    }

    renderer.setRenderTarget(prevTarget);
    renderer.setClearColor(0x000000, 0);
    renderer.clear(true, true, false);
    renderer.render(postFxState.compositeScene, postFxState.orthoCam);

    return true;
  } catch (err) {
    console.warn('[PostFX] Runtime error during Dual-Kawase bloom, disabling PostFX:', err);
    disposePostFx();
    postFxState.initialized = true;
    postFxState.failed = true;
    postFxState.supported = false;
    renderer.setRenderTarget(prevTarget);
    renderer.toneMapping = prevToneMapping;
    renderer.toneMappingExposure = prevExposure;
    renderer.autoClear = prevAutoClear;
    renderer.render(scene, camera);
    return false;
  } finally {
    renderer.toneMapping = prevToneMapping;
    renderer.toneMappingExposure = prevExposure;
    renderer.autoClear = prevAutoClear;
  }
}

/**
 * Exposes read-only diagnostic metadata for WebGL2 verification tests.
 */
export function getPostFxDiagnostics() {
  const tArDepthVal =
    postFxState.compositeMat &&
    postFxState.compositeMat.uniforms &&
    postFxState.compositeMat.uniforms.tArDepth
      ? postFxState.compositeMat.uniforms.tArDepth.value
      : null;
  return {
    initialized: postFxState.initialized,
    supported: postFxState.supported,
    failed: postFxState.failed,
    width: postFxState.width,
    height: postFxState.height,
    hasDummyDepthTex: Boolean(postFxState.dummyDepthTex),
    arDepthUniformNonNull: tArDepthVal != null,
    arDepthUniformIsDummy: Boolean(postFxState.dummyDepthTex && tArDepthVal === postFxState.dummyDepthTex),
  };
}
