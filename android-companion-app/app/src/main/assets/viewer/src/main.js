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
import { resetLipSyncCoarticulation } from './lipSyncCoarticulation.js';
import { installCompanionBridge } from './bridge.js';
import { animate, attachResizeListener } from './animationLoop.js';

const { renderer } = initScene();
viewerState.fadeToActionFn = fadeToAction;
registerArWalkHooks();
registerInteractivePlayHooks();
registerDeskPhotoWallHooks();
registerWardrobeStudioHooks();
viewerState.resetLipSyncCoarticulationFn = resetLipSyncCoarticulation;
installCompanionBridge();
attachPointerListeners(renderer);
attachResizeListener();

// Signal native Android WebView bridge readiness BEFORE starting loop & async asset loads
notifyAndroid('onBridgeReady', '');

animate();
loadStudioRoom();
loadFromURL(
  'https://appassets.androidplatform.net/assets/models/shiba_miyuki.vrm',
  'shiba_miyuki.vrm',
  null
);
