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
import {
  registerDeskPhotoWallHooks,
  disposeDeskPhotoWallResources,
} from './deskPhotoWall.js';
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
import {
  registerMoodWeatherHooks,
  installMoodWeatherBridge,
  disposeMoodWeather,
} from './moodWeather.js';
import {
  registerArDepthHooks,
  installMotionDepthBridge,
  disposeArDepthOcclusion,
} from './arDepthOcclusion.js';
import {
  installCinemaBridge,
  disposeCinemaStudio,
} from './cinemaStudio.js';
import {
  installSleepSanctuaryBridge,
  disposeSleepSanctuary,
} from './sleepSanctuary.js';
import {
  installRealityLockBridge,
  disposeRealityLock,
} from './realityLock.js';
import {
  installDeskWindow3DBridge,
  disposeDeskWindow3D,
} from './deskWindowParallax.js';
import { disposePostFx } from './postfx.js';
import { clearGaussianSplat } from './gaussianSplat.js';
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
registerMoodWeatherHooks();
registerArDepthHooks();
viewerState.resetLipSyncCoarticulationFn = resetLipSyncCoarticulation;
installCompanionBridge();
installVisualLabBridge();
installMoodWeatherBridge();
installMotionDepthBridge();
installCinemaBridge();
installSleepSanctuaryBridge();
installRealityLockBridge();
installDeskWindow3DBridge();
attachPointerListeners(renderer);
attachResizeListener();
if (renderer && renderer.domElement && typeof renderer.domElement.addEventListener === 'function') {
  renderer.domElement.addEventListener('webglcontextlost', handleHoloChalkContextLost, false);
  renderer.domElement.addEventListener('webglcontextrestored', handleHoloChalkContextRestored, false);
}
if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
  window.addEventListener('pagehide', disposeDeskPhotoWallResources, false);
  window.addEventListener('pagehide', disposeHoloChalkBoard, false);
  window.addEventListener('pagehide', disposeBakedFaceSdfTexture, false);
  window.addEventListener('pagehide', disposeLumenMirrorLight, false);
  window.addEventListener('pagehide', disposeMoodWeather, false);
  window.addEventListener('pagehide', disposeArDepthOcclusion, false);
  window.addEventListener('pagehide', disposeCinemaStudio, false);
  window.addEventListener('pagehide', disposeSleepSanctuary, false);
  window.addEventListener('pagehide', disposeRealityLock, false);
  window.addEventListener('pagehide', disposeDeskWindow3D, false);
  window.addEventListener('pagehide', disposePostFx, false);
  window.addEventListener('pagehide', clearGaussianSplat, false);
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
