/**
 * Entry point for the offline Android 3D WebView Companion Viewer.
 * @module main
 */
import { viewerState } from './state.js';
import { initScene } from './scene.js';
import { notifyAndroid } from './expressions.js';
import { loadFromURL } from './loader.js';
import { fadeToAction, attachPointerListeners } from './vrmaPlayer.js';
import { loadStudioRoom } from './rooms.js';
import { registerArWalkHooks } from './arWalk.js';
import { registerInteractivePlayHooks } from './interactivePlay.js';
import { registerDeskPhotoWallHooks } from './deskPhotoWall.js';
import { registerWardrobeStudioHooks } from './wardrobeStudio.js';
import {
  registerHoloChalkHooks,
  disposeHoloChalkBoard,
  handleHoloChalkContextLost,
  handleHoloChalkContextRestored,
} from './holoChalkBoard.js';
import { resetLipSyncCoarticulation } from './lipSyncCoarticulation.js';
import {
  registerLookDevLabHooks,
  installVisualLabBridge,
  disposeBakedFaceSdfTexture,
} from './lookDevLab.js';
import {
  registerLumenMirrorHooks,
  disposeLumenMirrorLight,
} from './lumenMirrorLight.js';
import { installCompanionBridge } from './bridge.js';
import { animate, attachResizeListener } from './animationLoop.js';

const { renderer } = initScene();
viewerState.fadeToActionFn = fadeToAction;
registerArWalkHooks();
registerInteractivePlayHooks();
registerDeskPhotoWallHooks();
registerWardrobeStudioHooks();
registerHoloChalkHooks();
registerLookDevLabHooks();
registerLumenMirrorHooks();
viewerState.resetLipSyncCoarticulationFn = resetLipSyncCoarticulation;
installCompanionBridge();
installVisualLabBridge();
attachPointerListeners(renderer);
attachResizeListener();
if (renderer && renderer.domElement && typeof renderer.domElement.addEventListener === 'function') {
  renderer.domElement.addEventListener('webglcontextlost', handleHoloChalkContextLost, false);
  renderer.domElement.addEventListener('webglcontextrestored', handleHoloChalkContextRestored, false);
}
if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
  window.addEventListener('pagehide', disposeHoloChalkBoard, false);
  window.addEventListener('pagehide', disposeBakedFaceSdfTexture, false);
  window.addEventListener('pagehide', disposeLumenMirrorLight, false);
}

// Signal native Android WebView bridge readiness BEFORE starting loop & async asset loads
notifyAndroid('onBridgeReady', '');

animate();
loadStudioRoom();
loadFromURL(
  'https://appassets.androidplatform.net/assets/models/shiba_miyuki.vrm',
  'shiba_miyuki.vrm',
  null
);
