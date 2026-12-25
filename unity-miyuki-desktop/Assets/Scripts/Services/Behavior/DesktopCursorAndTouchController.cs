using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Handles global desktop cursor Look-At tracking, multi-zone avatar tactile play
    /// (Headpat, Cheek poke, Nose boop, Hand high-five/hold, Hair/ribbon brushing, BodyTap),
    /// interactive 3D cursor toy dragging, overlay window dragging, and scroll-wheel scaling.
    /// </summary>
    public sealed class DesktopCursorAndTouchController : ICompanionModule
    {
        private const int DragThresholdPixelsSq = 36; // 6px radius
        private const float MaxRaycastDistance = 50f;
        private const float WheelScaleStep = 0.08f;

        private readonly DesktopWindowController _injectedWindowController;
        private readonly Func<bool> _focusChecker;
        private readonly List<RaycastResult> _uiRaycastResults = new List<RaycastResult>(8);
        private readonly RaycastHit[] _physicsHitsBuffer = new RaycastHit[16];
        private EventSystem _cachedEventSystem;
        private PointerEventData _cachedPointerEventData;

        private IWindowNativeAdapter _native;
        private MiyukiUnityBridge _bridge;
        private CompanionEventBus _eventBus;
        private DesktopWindowController _windowController;
        private CharacterRosterService _rosterService;
        private TactileReactionService _tactileReactions;
        private InteractiveRoomAndPropService _interactiveRoomService;
        private bool _initialized;

        private bool _pointerDown, _hasDraggedBeyondThreshold, _isHeadpatStroking, _isHairBrushing, _isHandHolding;
        private bool _strokeRewarded, _sawFocusedDuringDrag, _wasLookAtActive, _acquiredWindowDrag;
        private float _strokeElapsed, _cursorIdleSeconds;
        private float _lastStrokeRewardRealtime = -10f;
        private Vector2Int _downScreenPos, _lastDragScreenPos;
        private Vector2Int _lastGazeCursorPos = new Vector2Int(int.MinValue, int.MinValue);
        private WindowRect _initialWindowRect;
        private string _hitColliderName;
        private TouchZoneKind _hitTouchZone;
        private Vector3 _hitWorldPoint;
        private int _fallbackLineIndex;

        public string ModuleId => nameof(DesktopCursorAndTouchController);
        public bool IsDragging => _hasDraggedBeyondThreshold;
        public bool IsHeadpatStroking => _isHeadpatStroking;
        public bool IsHairBrushing => _isHairBrushing;
        public bool IsHandHolding => _isHandHolding;

        public DesktopCursorAndTouchController(DesktopWindowController windowController = null, Func<bool> focusChecker = null)
        {
            _injectedWindowController = windowController;
            _focusChecker = focusChecker ?? (() => Application.isFocused);
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            _native = context.WindowAdapter ?? (context.TryGetService(out IWindowNativeAdapter adapter) ? adapter : null);
            _bridge = context.Bridge ?? (context.TryGetService(out MiyukiUnityBridge bridge) ? bridge : null);
            _eventBus = context.EventBus;
            _windowController = _injectedWindowController ?? (context.TryGetService(out DesktopWindowController winCtrl) ? winCtrl : null);
            context.TryGetService(out _rosterService);
            context.TryGetService(out _tactileReactions);
            context.TryGetService(out _interactiveRoomService);

            if (_bridge != null)
            {
                _bridge.OnCursorToyCaught -= HandleCursorToyCaught;
                _bridge.OnCursorToyCaught += HandleCursorToyCaught;
            }
            ResetPointerState();
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _native == null || _bridge == null) return;

            bool isVisible = _windowController == null || _windowController.IsWindowVisible;
            if (!isVisible)
            {
                CancelActiveDrag();
                ClearLookAtIfActive();
                return;
            }

            if (_bridge.IsCursorToyActive)
            {
                if (_pointerDown) CancelActiveDrag();
                _wasLookAtActive = false;
                UpdateActiveCursorToyPointer();
            }
            else
            {
                UpdateCursorLookAt(deltaTime);
            }

            if (_pointerDown)
            {
                bool isFocused = _focusChecker();
                if (isFocused) _sawFocusedDuringDrag = true;
                bool isTactileDrag = _isHeadpatStroking || _isHairBrushing || _isHandHolding;
                bool invalid = _windowController != null &&
                    (_windowController.ClickThroughLocked ||
                     (_hasDraggedBeyondThreshold && !isTactileDrag && _windowController.CurrentMode != DesktopWindowMode.Overlay));
                if (invalid || (_sawFocusedDuringDrag && !isFocused)) CancelActiveDrag();
            }

            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            if (!_bridge.IsCursorToyActive)
            {
                HandlePointerDragAndTap(mouse, deltaTime);
                HandleHoverSpringTouch();
            }
            HandleScrollWheelZoom(mouse);
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;
            CancelActiveDrag();
            if (_bridge == null) return;
            _bridge.OnCursorToyCaught -= HandleCursorToyCaught;
            _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
            _bridge.SetHeadpatStrokeState(false, Vector2.zero);
            _bridge.SetHandReachTarget(Vector3.zero, false);
            _bridge.ClearCursorToy();
            ClearLookAtIfActive();
        }

        private void ClearLookAtIfActive()
        {
            if (!_wasLookAtActive) return;
            _bridge?.SetLookAtTarget(0f, 0f, false);
            _wasLookAtActive = false;
        }

        private void HandleCursorToyCaught(CursorToyKind toy, Vector3 catchPos, int catchCount)
        {
            _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.ToyCatch));
            if (_tactileReactions != null) { _tactileReactions.TriggerToyCatchReaction(toy, catchCount); return; }
            IReadOnlyList<(string En, string Ja)> pool = TactileReactionService.GetToyCatchFallbackPool();
            (string en, string ja) = pool[Math.Abs(_fallbackLineIndex++) % pool.Count];
            _eventBus?.Publish(new CompanionSpeechRequestedEvent(en, emotion: "happy", gesture: "Idle", speakVoice: true, isAmbient: false, spokenJapaneseText: ja));
        }

        private void UpdateActiveCursorToyPointer()
        {
            // Only suppress toy pointer tracking when click-through is explicitly locked (allow hover tracking in Overlay mode).
            if (_windowController != null && _windowController.ClickThroughLocked) return;
            if (!TryGetClientCursorInBounds(out float clientX, out float clientY, out int clientW, out int clientH, out Vector2 unityPos)) return;
            if (IsPointerOverInteractiveUi(unityPos)) return;
            _bridge.UpdateCursorToyPointer(new Vector2(
                Mathf.Clamp01(clientX / Mathf.Max(1f, clientW)),
                Mathf.Clamp01(1f - (clientY / Mathf.Max(1f, clientH)))));
        }

        private void UpdateCursorLookAt(float dt)
        {
            bool danceActive = _bridge.IsGroupDanceActive || (_bridge.DanceController != null && _bridge.DanceController.IsDanceActive);
            if (danceActive || (_rosterService != null && (_rosterService.IsSharedRoomActive || _rosterService.IsGroupDanceActive)))
            {
                ClearLookAtIfActive();
                return;
            }
            if (!TryGetRelativeCursor(out float clientX, out float clientY, out int clientW, out int clientH))
            {
                ClearLookAtIfActive();
                return;
            }

            int ix = Mathf.RoundToInt(clientX), iy = Mathf.RoundToInt(clientY);
            if (_lastGazeCursorPos.x == int.MinValue ||
                (ix - _lastGazeCursorPos.x) * (ix - _lastGazeCursorPos.x) + (iy - _lastGazeCursorPos.y) * (iy - _lastGazeCursorPos.y) >= 4)
            {
                _lastGazeCursorPos = new Vector2Int(ix, iy);
                _cursorIdleSeconds = 0f;
            }
            else _cursorIdleSeconds += Mathf.Max(0f, dt);

            float normX = ResolveCharacterHorizontalLookSign() * Mathf.Clamp((clientX - clientW * 0.5f) / Math.Max(clientW * 0.75f, 1f), -1f, 1f);
            float normY = Mathf.Clamp((clientH * 0.38f - clientY) / Math.Max(clientH * 0.65f, 1f), -1f, 1f);
            InteractionLivelinessProfile liveliness = InteractionLivelinessProfile.ForPreset(_bridge.CurrentLiveliness);
            bool farOutside = clientX < -clientW * 0.6f || clientX > clientW * 1.6f || clientY < -clientH * 0.6f || clientY > clientH * 1.6f;

            if (!_pointerDown && _cursorIdleSeconds >= liveliness.CursorReturnSeconds && (farOutside || _bridge.IsSpeaking))
            {
                ClearLookAtIfActive();
                return;
            }
            _bridge.SetLookAtTarget(normX, normY, true);
            _wasLookAtActive = true;
        }

        private float ResolveCharacterHorizontalLookSign()
        {
            Camera cam = ResolveActiveCamera();
            Transform avatarTf = _bridge != null && _bridge.AvatarRoot != null ? _bridge.AvatarRoot.transform : null;
            if (cam == null || avatarTf == null) return -1f;
            float dot = Vector3.Dot(cam.transform.right, avatarTf.right);
            return Mathf.Abs(dot) < 0.1f ? -1f : (dot < 0f ? -1f : 1f);
        }

        private void HandlePointerDragAndTap(Mouse mouse, float dt)
        {
            if (mouse.leftButton.wasPressedThisFrame) TryBeginPointerInteraction();
            if (_pointerDown && mouse.leftButton.isPressed) UpdateActiveDrag(dt);
            if (_pointerDown && (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed)) CompletePointerInteraction();
        }

        private void HandleHoverSpringTouch()
        {
            if (_pointerDown && !_isHeadpatStroking && !_isHairBrushing) return;
            if (_bridge.IsGroupDanceActive || (_bridge.DanceController != null && _bridge.DanceController.IsDanceActive) ||
                _bridge.IsRhythmCheerActive || _bridge.IsAsmrHeadRestActive)
            {
                _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
                return;
            }
            bool preserveBrush = _isHeadpatStroking || _isHairBrushing || _bridge.TactilePlayController.IsHairBrushingActive;
            if ((_windowController != null && _windowController.CurrentClickThrough) ||
                !TryGetClientCursorInBounds(out _, out _, out int clientW, out int clientH, out Vector2 unityPos) ||
                (!preserveBrush && IsPointerOverInteractiveUi(unityPos)))
            {
                if (!preserveBrush) _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
                return;
            }

            if (TryRaycastAvatarHit(unityPos, clientW, clientH, out _, out Vector3 hitPoint, resolveColliderName: false))
                _bridge.SetTouchSpringWorldPoint(hitPoint, true);
            else if (TryResolveProximityHit(unityPos, clientW, clientH, out TouchZoneKind proxZone, out Vector3 proxPoint) && proxZone == TouchZoneKind.HairRibbon)
                _bridge.SetTouchSpringWorldPoint(proxPoint, true);
            else if (!preserveBrush)
                _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
        }

        private void TryBeginPointerInteraction()
        {
            if (_windowController != null && _windowController.CurrentClickThrough) return;
            if (!TryGetClientCursorInBounds(out _, out _, out int clientW, out int clientH, out Vector2 unityPos)) return;
            if (IsPointerOverInteractiveUi(unityPos)) return;

            TouchZoneKind zone;
            string colliderName;
            Vector3 hitPoint;
            if (TryRaycastAvatarHit(unityPos, clientW, clientH, out colliderName, out hitPoint))
                zone = _bridge.ClassifyTouchZone(hitPoint, colliderName);
            else if (TryResolveProximityHit(unityPos, clientW, clientH, out zone, out hitPoint))
                colliderName = zone.ToString();
            else
            {
                TryClickRoomObject(unityPos, clientW, clientH);
                return;
            }

            _pointerDown = true;
            _hasDraggedBeyondThreshold = _isHeadpatStroking = _isHairBrushing = _isHandHolding = _strokeRewarded = _acquiredWindowDrag = false;
            _strokeElapsed = 0f;
            _sawFocusedDuringDrag = _focusChecker();
            _downScreenPos = _lastDragScreenPos = _native.GetCursorScreenPos();
            _initialWindowRect = _native.GetWindowRect();
            _hitColliderName = colliderName;
            _hitTouchZone = zone;
            _hitWorldPoint = hitPoint;

            if (zone == TouchZoneKind.HandLeft || zone == TouchZoneKind.HandRight)
                _bridge.SetHandReachTarget(hitPoint, active: true, holdHand: false, preferredHand: zone);
        }

        private void UpdateActiveDrag(float dt)
        {
            Vector2Int cur = _native.GetCursorScreenPos();
            int dx = cur.x - _downScreenPos.x, dy = cur.y - _downScreenPos.y;
            int frameDx = cur.x - _lastDragScreenPos.x, frameDy = cur.y - _lastDragScreenPos.y;
            _lastDragScreenPos = cur;

            bool isHeadpat = _hitTouchZone == TouchZoneKind.Headpat ||
                             (_hitTouchZone == TouchZoneKind.None && string.Equals(_hitColliderName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase));
            bool isHair = _hitTouchZone == TouchZoneKind.HairRibbon;
            bool isHand = _hitTouchZone == TouchZoneKind.HandLeft || _hitTouchZone == TouchZoneKind.HandRight;

            if (!_hasDraggedBeyondThreshold)
            {
                if (dx * dx + dy * dy < DragThresholdPixelsSq) return;
                if (isHeadpat || isHair || isHand)
                {
                    _hasDraggedBeyondThreshold = true;
                    _isHeadpatStroking = isHeadpat;
                    _isHairBrushing = isHair;
                    _isHandHolding = isHand;
                    _strokeElapsed = 0f;
                    if (_windowController != null && _windowController.CurrentMode == DesktopWindowMode.Overlay)
                    {
                        _windowController.SetDragging(true);
                        _acquiredWindowDrag = true;
                    }
                    if (isHeadpat) _bridge.TransitionExpression("relaxed");
                }
                else
                {
                    if (_windowController != null && _windowController.CurrentMode != DesktopWindowMode.Overlay) return;
                    _hasDraggedBeyondThreshold = true;
                    if (_windowController != null) { _windowController.SetDragging(true); _acquiredWindowDrag = true; }
                }
            }

            var strokeNorm = new Vector2(Mathf.Clamp(frameDx / 12f, -1f, 1f), Mathf.Clamp(frameDy / 12f, -1f, 1f));
            if (_isHeadpatStroking)
            {
                _strokeElapsed += Math.Max(0f, dt);
                _bridge.SetHeadpatStrokeState(true, strokeNorm);
                if (TryRaycastCurrentCursor(out Vector3 hitPt)) _bridge.SetTouchSpringWorldPoint(hitPt, true);
                if (TryConsumeStrokeReward(0.55f)) TriggerHeadpatReaction();
                return;
            }
            if (_isHairBrushing)
            {
                _strokeElapsed += Math.Max(0f, dt);
                _hitWorldPoint = TryRaycastCurrentCursor(out Vector3 hitPt) ? hitPt : ProjectCursorOntoPlane(_hitWorldPoint);
                _bridge.TriggerTouchZone(TouchZoneKind.HairRibbon, _hitWorldPoint, strokeNorm, isDragging: true);
                if (TryConsumeStrokeReward(0.50f)) EmitZoneInteractionAndReaction(TouchZoneKind.HairRibbon, AvatarInteractionKind.HairBrush);
                return;
            }
            if (_isHandHolding)
            {
                _strokeElapsed += Math.Max(0f, dt);
                _hitWorldPoint = ProjectCursorOntoPlane(_hitWorldPoint);
                _bridge.SetHandReachTarget(_hitWorldPoint, active: true, holdHand: true, preferredHand: _hitTouchZone);
                if (TryConsumeStrokeReward(0.45f)) EmitZoneInteractionAndReaction(_hitTouchZone, AvatarInteractionKind.HandHighFive);
                return;
            }

            if (_windowController != null && _windowController.CurrentMode != DesktopWindowMode.Overlay) return;
            _bridge.SetWindowDragVelocity(new Vector2(frameDx / Math.Max(0.008f, dt), frameDy / Math.Max(0.008f, dt)));
            if (_initialWindowRect.IsValid)
                _native.SetWindowRect(_initialWindowRect.X + dx, _initialWindowRect.Y + dy, _initialWindowRect.Width, _initialWindowRect.Height);
        }

        private bool TryConsumeStrokeReward(float minSeconds)
        {
            float now = Time.realtimeSinceStartup;
            if (_strokeRewarded || _strokeElapsed < minSeconds || (now - _lastStrokeRewardRealtime) < 2.5f) return false;
            _strokeRewarded = true;
            _lastStrokeRewardRealtime = now;
            return true;
        }

        private void CompletePointerInteraction()
        {
            bool wasDragged = _hasDraggedBeyondThreshold, wasHeadpat = _isHeadpatStroking, wasHair = _isHairBrushing;
            bool wasHand = _isHandHolding, wasRewarded = _strokeRewarded, releaseWinDrag = _acquiredWindowDrag;
            string colliderName = _hitColliderName;
            TouchZoneKind zone = _hitTouchZone;
            Vector3 hitPoint = _hitWorldPoint;
            ResetPointerState();

            _bridge.SetHeadpatStrokeState(false, Vector2.zero);
            if (releaseWinDrag) _windowController?.SetDragging(false);

            if (wasHeadpat)
            {
                if (!wasRewarded && (Time.realtimeSinceStartup - _lastStrokeRewardRealtime) >= 2.5f)
                {
                    _lastStrokeRewardRealtime = Time.realtimeSinceStartup;
                    TriggerHeadpatReaction();
                }
                else _bridge.TransitionExpression("happy");
                return;
            }
            if (wasHair)
            {
                if (!wasRewarded) EmitZoneInteractionAndReaction(TouchZoneKind.HairRibbon, AvatarInteractionKind.HairBrush);
                return;
            }
            if (wasHand)
            {
                _bridge.SetHandReachTarget(Vector3.zero, active: false);
                if (!wasRewarded) EmitZoneInteractionAndReaction(zone, AvatarInteractionKind.HandHighFive);
                return;
            }
            if (wasDragged)
            {
                _windowController?.EnsureWindowOnVisibleMonitor();
                _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.Dragged));
                return;
            }

            if (zone == TouchZoneKind.None && string.Equals(colliderName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase))
                zone = TouchZoneKind.Headpat;

            switch (zone)
            {
                case TouchZoneKind.Headpat:
                    _bridge.TriggerTouchZone(TouchZoneKind.Headpat, hitPoint);
                    TriggerHeadpatReaction();
                    break;
                case TouchZoneKind.CheekLeft:
                case TouchZoneKind.CheekRight:
                    _bridge.TriggerTouchZone(zone, hitPoint);
                    EmitZoneInteractionAndReaction(zone, AvatarInteractionKind.CheekPoke);
                    break;
                case TouchZoneKind.NoseBoop:
                    _bridge.TriggerTouchZone(TouchZoneKind.NoseBoop, hitPoint);
                    EmitZoneInteractionAndReaction(TouchZoneKind.NoseBoop, AvatarInteractionKind.NoseBoop);
                    break;
                case TouchZoneKind.HandLeft:
                case TouchZoneKind.HandRight:
                    _bridge.TriggerTouchZone(zone, hitPoint);
                    EmitZoneInteractionAndReaction(zone, AvatarInteractionKind.HandHighFive);
                    break;
                case TouchZoneKind.HairRibbon:
                    _bridge.TriggerTouchZone(TouchZoneKind.HairRibbon, hitPoint);
                    EmitZoneInteractionAndReaction(TouchZoneKind.HairRibbon, AvatarInteractionKind.HairBrush);
                    break;
                default:
                    _bridge.TriggerTouchZone(TouchZoneKind.BodyTap, hitPoint);
                    _bridge.SetGesture("Wave", 2.5f);
                    EmitZoneInteractionAndReaction(TouchZoneKind.BodyTap, AvatarInteractionKind.BodyTap);
                    break;
            }
        }

        private void TriggerHeadpatReaction()
        {
            _bridge.SetExpression("happy");
            _bridge.SetGesture("Headpat_React", 2.8f);
            EmitZoneInteractionAndReaction(TouchZoneKind.Headpat, AvatarInteractionKind.Headpat);
        }

        private void EmitZoneInteractionAndReaction(TouchZoneKind zone, AvatarInteractionKind interactionKind)
        {
            _eventBus?.Publish(new AvatarInteractionEvent(interactionKind));
            if (_tactileReactions != null)
            {
                _tactileReactions.TriggerZoneReaction(zone, _bridge != null ? _bridge.ActiveCursorToy : CursorToyKind.None);
                return;
            }
            (string en, string ja) = TactileReactionService.PickFallbackLine(zone, ref _fallbackLineIndex);
            (string emotion, string gesture) = TactileReactionService.GetDefaultMoodForZone(zone);
            _eventBus?.Publish(new CompanionSpeechRequestedEvent(en, emotion: emotion, gesture: gesture, speakVoice: true, isAmbient: false, spokenJapaneseText: ja));
        }

        private void HandleScrollWheelZoom(Mouse mouse)
        {
            if (_windowController == null || _windowController.CurrentMode != DesktopWindowMode.Overlay || _windowController.CurrentClickThrough) return;
            float scrollY = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) < 0.01f) return;
            if (!TryGetClientCursorInBounds(out _, out _, out _, out _, out Vector2 unityPos) || IsPointerOverInteractiveUi(unityPos)) return;
            float step = Mathf.Abs(scrollY) >= 10f ? Mathf.Sign(scrollY) * WheelScaleStep : Mathf.Clamp(scrollY * 0.02f, -WheelScaleStep, WheelScaleStep);
            _windowController.SetScale(_windowController.CurrentScale + step);
        }

        private Camera ResolveActiveCamera() => _bridge != null && _bridge.MainCamera != null ? _bridge.MainCamera : Camera.main;

        private bool TryRaycastCurrentCursor(out Vector3 hitPoint)
        {
            hitPoint = Vector3.zero;
            return TryGetRelativeCursor(out float cx, out float cy, out int cw, out int ch) &&
                   TryRaycastAvatarHit(new Vector2(cx, ch - 1f - cy), cw, ch, out _, out hitPoint, resolveColliderName: false);
        }

        private Vector3 ProjectCursorOntoPlane(Vector3 fallbackWorld)
        {
            Camera cam = ResolveActiveCamera();
            if (cam == null || !TryGetRelativeCursor(out float cx, out float cy, out int cw, out int ch)) return fallbackWorld;
            Ray ray = BuildCameraRay(cam, new Vector2(cx, ch - 1f - cy), cw, ch);
            var plane = new Plane(-cam.transform.forward, fallbackWorld);
            return plane.Raycast(ray, out float enter) && enter > 0.05f && enter < 10f ? ray.GetPoint(enter) : fallbackWorld;
        }

        private bool TryResolveProximityHit(Vector2 unityPos, int cw, int ch, out TouchZoneKind zone, out Vector3 hitPoint)
        {
            zone = TouchZoneKind.None;
            hitPoint = Vector3.zero;
            Camera cam = ResolveActiveCamera();
            return cam != null && _bridge.TryResolveBoneProximityTouch(BuildCameraRay(cam, unityPos, cw, ch), out zone, out hitPoint);
        }

        private bool TryGetClientCursorInBounds(out float clientX, out float clientY, out int clientW, out int clientH, out Vector2 unityPos)
        {
            unityPos = Vector2.zero;
            if (!TryGetRelativeCursor(out clientX, out clientY, out clientW, out clientH) ||
                clientX < 0f || clientX >= clientW || clientY < 0f || clientY >= clientH) return false;
            unityPos = new Vector2(clientX, clientH - 1f - clientY);
            return true;
        }

        private bool TryGetRelativeCursor(out float clientX, out float clientY, out int clientWidth, out int clientHeight)
        {
            if (_native.TryGetCursorClientPoint(out int cx, out int cy, out clientWidth, out clientHeight) && clientWidth > 0 && clientHeight > 0)
            {
                clientX = cx; clientY = cy;
                return true;
            }
            WindowRect rect = _native.GetWindowRect();
            if (!rect.IsValid) { clientX = clientY = 0f; clientWidth = clientHeight = 0; return false; }
            Vector2Int screenCursor = _native.GetCursorScreenPos();
            clientX = screenCursor.x - rect.X; clientY = screenCursor.y - rect.Y;
            clientWidth = rect.Width; clientHeight = rect.Height;
            return true;
        }

        private bool IsPointerOverInteractiveUi(Vector2 unityPos)
        {
            EventSystem es = EventSystem.current;
            if (es == null) return false;
            if (_cachedPointerEventData == null || _cachedEventSystem != es)
            {
                _cachedEventSystem = es;
                _cachedPointerEventData = new PointerEventData(es);
            }
            _cachedPointerEventData.position = unityPos;
            _uiRaycastResults.Clear();
            es.RaycastAll(_cachedPointerEventData, _uiRaycastResults);
            for (int i = 0; i < _uiRaycastResults.Count; i++)
            {
                RaycastResult r = _uiRaycastResults[i];
                if (!r.isValid || r.gameObject == null) continue;
                Selectable sel = r.gameObject.GetComponentInParent<Selectable>();
                if ((sel != null && sel.IsInteractable()) || r.gameObject.GetComponentInParent<ScrollRect>() != null) return true;
            }
            return false;
        }

        private void TryClickRoomObject(Vector2 unityPos, int cw, int ch)
        {
            if (_bridge == null || _bridge.IsDesktopOverlayMode) return;
            Camera cam = ResolveActiveCamera();
            if (cam == null) return;
            Ray ray = BuildCameraRay(cam, unityPos, cw, ch);
            if (_bridge.TryRaycastDeskMemorySlot(ray, out DeskMemorySlotKind slotKind, out Vector3 slotHitPt) &&
                _bridge.InteractWithDeskMemorySlot(slotKind, slotHitPt))
            {
                return;
            }
            if (_interactiveRoomService != null) _interactiveRoomService.TryHandleRoomObjectClick(ray);
            else if (_bridge.TryRaycastClickableRoomObject(ray, out ClickableRoomObjectKind kind, out Vector3 hitPt)) _bridge.InteractWithRoomObject(kind, hitPt);
        }

        private bool TryRaycastAvatarHit(Vector2 unityPos, int cw, int ch, out string colliderName, out Vector3 hitPoint, bool resolveColliderName = true)
        {
            colliderName = string.Empty;
            hitPoint = Vector3.zero;
            Camera cam = ResolveActiveCamera();
            if (cam == null) return false;
            int hitCount = Physics.RaycastNonAlloc(BuildCameraRay(cam, unityPos, cw, ch), _physicsHitsBuffer, MaxRaycastDistance);
            if (hitCount <= 0) return false;
            Transform avatarTf = _bridge.AvatarRoot != null ? _bridge.AvatarRoot.transform : null;
            float bestDist = float.MaxValue;
            Collider bestCol = null;
            bool found = false;
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _physicsHitsBuffer[i].collider;
                if (col == null) continue;
                if (col.GetComponent<MiyukiRoomInteractableMarker>() != null ||
                    col.GetComponentInParent<MiyukiRoomInteractableMarker>() != null ||
                    col.GetComponent<DeskMemorySlotColliderMarker>() != null ||
                    col.GetComponentInParent<DeskMemorySlotColliderMarker>() != null) continue;
                bool isAvatar = (avatarTf != null && _physicsHitsBuffer[i].transform != null && _physicsHitsBuffer[i].transform.IsChildOf(avatarTf));
                if (!isAvatar)
                {
                    string cName = col.name;
                    isAvatar = string.Equals(cName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(cName, "BodyHitCollider", StringComparison.OrdinalIgnoreCase);
                }
                if (!isAvatar) continue;
                if (_physicsHitsBuffer[i].distance < bestDist)
                {
                    bestDist = _physicsHitsBuffer[i].distance;
                    hitPoint = _physicsHitsBuffer[i].point;
                    bestCol = col;
                    found = true;
                }
            }
            if (found && resolveColliderName && bestCol != null) colliderName = bestCol.name;
            return found;
        }

        private static Ray BuildCameraRay(Camera cam, Vector2 unityPos, int cw, int ch)
        {
            Vector2 px = (cam.pixelWidth > 0 && cam.pixelHeight > 0 && (cam.pixelWidth != cw || cam.pixelHeight != ch))
                ? new Vector2(unityPos.x * (cam.pixelWidth / (float)cw), unityPos.y * (cam.pixelHeight / (float)ch))
                : unityPos;
            return cam.ScreenPointToRay(px);
        }

        private void CancelActiveDrag()
        {
            if (_acquiredWindowDrag) _windowController?.SetDragging(false);
            if (_isHeadpatStroking) _bridge?.SetHeadpatStrokeState(false, Vector2.zero);
            if (_isHairBrushing) _bridge?.SetTouchSpringWorldPoint(Vector3.zero, false);
            if (_isHandHolding || _hitTouchZone == TouchZoneKind.HandLeft || _hitTouchZone == TouchZoneKind.HandRight)
                _bridge?.SetHandReachTarget(Vector3.zero, false);
            ResetPointerState();
        }

        private void ResetPointerState()
        {
            _pointerDown = _hasDraggedBeyondThreshold = _isHeadpatStroking = _isHairBrushing = _isHandHolding = _acquiredWindowDrag = false;
            _sawFocusedDuringDrag = false;
            _hitColliderName = string.Empty;
            _hitTouchZone = TouchZoneKind.None;
            _hitWorldPoint = Vector3.zero;
        }
    }
}
