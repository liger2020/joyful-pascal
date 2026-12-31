/**
 * Three.js WebGLRenderer, PerspectiveCamera, OrbitControls, 3-point lights, grid, shadowcatcher, and SpringBone touch collider.
 * @module scene
 */
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { VRMSpringBoneCollider, VRMSpringBoneColliderShapeSphere } from '@pixiv/three-vrm';
import { viewerState } from './state.js';

/**
 * Lazily populated Three.js scene object handles.
 */
export const sceneContext = {
  container: null,
  vignetteOverlay: null,
  scene: null,
  camera: null,
  renderer: null,
  controls: null,
  hemiLight: null,
  keyLight: null,
  fillLight: null,
  rimLight: null,
  grid: null,
  shadowCatcherPlane: null,
  touchSpringCollider: null,
};

/**
 * Initializes the Three.js scene, camera, WebGLRenderer, OrbitControls, studio lighting rig, and touch collider.
 * Safe to invoke once from main.js.
 * @returns {typeof sceneContext}
 */
export function initScene() {
  if (sceneContext.renderer) return sceneContext;

  const container = document.getElementById('canvas-container');
  const vignetteOverlay = document.getElementById('vignette-overlay');
  const scene = new THREE.Scene();

  const width = window.innerWidth || 1280;
  const height = window.innerHeight || 720;
  const camera = new THREE.PerspectiveCamera(28, width / height, 0.05, 50);
  // Default Waist-Up ('upper') companion framing for Shiba Miyuki V9.1 (height ~1.645m)
  camera.position.set(0, 1.24, 1.58);

  const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, powerPreference: 'high-performance' });
  renderer.setSize(width, height);
  // Clamp DPR to 2.0 (~21% fillrate savings on 6.8" OLED) modulated by thermal governor scale
  const thermalDprScale = Number.isFinite(viewerState.thermalDprScale)
    ? THREE.MathUtils.clamp(viewerState.thermalDprScale, 0.5, 1.0)
    : 1.0;
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2.0) * thermalDprScale);
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.NeutralToneMapping;
  renderer.toneMappingExposure = 1.05;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  if (container) {
    container.appendChild(renderer.domElement);
  }

  const controls = new OrbitControls(camera, renderer.domElement);
  controls.target.set(0, 1.16, 0);
  controls.enableDamping = true;
  controls.dampingFactor = 0.08;
  controls.minDistance = 0.32;
  controls.maxDistance = 6.5;
  controls.maxPolarAngle = Math.PI * 0.62;
  controls.update();

  controls.addEventListener('start', () => {
    viewerState.cameraTransitionTimer = 0;
  });

  // Studio Lighting tuned for Shiba Miyuki V9.1 MToon & Clearcoat PBR Materials
  const hemiLight = new THREE.HemisphereLight(0xffffff, 0x334155, 1.25);
  hemiLight.position.set(0, 3, 0);
  scene.add(hemiLight);

  const keyLight = new THREE.DirectionalLight(0xfffaf5, 1.45);
  keyLight.position.set(1.2, 2.2, 2.6);
  keyLight.castShadow = true;
  keyLight.shadow.mapSize.width = 1024;
  keyLight.shadow.mapSize.height = 1024;
  keyLight.shadow.camera.near = 0.5;
  keyLight.shadow.camera.far = 8.0;
  keyLight.shadow.bias = -0.0005;
  scene.add(keyLight);

  const fillLight = new THREE.DirectionalLight(0xdbeafe, 0.75);
  fillLight.position.set(-1.6, 1.5, 2.0);
  scene.add(fillLight);

  const rimLight = new THREE.DirectionalLight(0x6ee7b7, 0.85);
  rimLight.position.set(0, 2.2, -2.4);
  scene.add(rimLight);

  const grid = new THREE.GridHelper(2.6, 16, 0x6ee7b7, 0x1e293b);
  grid.position.y = 0;
  scene.add(grid);

  // Subtle Ground Shadowcatcher Plane for AR Desk Mode
  const shadowPlaneGeo = new THREE.PlaneGeometry(3.0, 3.0);
  const shadowPlaneMat = new THREE.ShadowMaterial({ opacity: 0.35 });
  const shadowCatcherPlane = new THREE.Mesh(shadowPlaneGeo, shadowPlaneMat);
  shadowCatcherPlane.rotation.x = -Math.PI / 2;
  shadowCatcherPlane.position.y = 0.001;
  shadowCatcherPlane.receiveShadow = true;
  shadowCatcherPlane.visible = false;
  scene.add(shadowCatcherPlane);

  // Dynamic Touch SpringBone Collider for live hair/strand brushing physics
  const touchSpringCollider = new VRMSpringBoneCollider(
    new VRMSpringBoneColliderShapeSphere({ radius: 0.068, offset: new THREE.Vector3(0, 0, 0) })
  );
  touchSpringCollider.position.set(0, 10, 0);
  scene.add(touchSpringCollider);

  Object.assign(sceneContext, {
    container,
    vignetteOverlay,
    scene,
    camera,
    renderer,
    controls,
    hemiLight,
    keyLight,
    fillLight,
    rimLight,
    grid,
    shadowCatcherPlane,
    touchSpringCollider,
  });

  return sceneContext;
}

/**
 * Re-applies clamped device pixel ratio multiplied by the active thermal governor scale
 * and resizes HalfFloat PostFX targets if present.
 */
export function applyEffectivePixelRatio() {
  const { renderer } = sceneContext;
  if (!renderer || typeof renderer.setPixelRatio !== 'function') return;
  const thermalDprScale = Number.isFinite(viewerState.thermalDprScale)
    ? THREE.MathUtils.clamp(viewerState.thermalDprScale, 0.5, 1.0)
    : 1.0;
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2.0) * thermalDprScale);
  if (typeof viewerState.onResizePostFxFn === 'function') {
    viewerState.onResizePostFxFn();
  }
}

/**
 * Updates camera aspect and renderer dimensions on window resize.
 */
export function updateRendererSize() {
  const { camera, renderer } = sceneContext;
  if (!camera || !renderer) return;
  if (typeof viewerState.onBeforeResizeCameraFn === 'function') {
    viewerState.onBeforeResizeCameraFn();
  }
  const width = window.innerWidth || 1280;
  const height = window.innerHeight || 720;
  camera.aspect = width / height;
  camera.updateProjectionMatrix();
  applyEffectivePixelRatio();
  renderer.setSize(width, height);
  if (typeof viewerState.onResizePostFxFn === 'function') {
    viewerState.onResizePostFxFn();
  }
}
