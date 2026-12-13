using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Handles global desktop cursor Look-At tracking, avatar headpat/body-tap raycasts,
    /// overlay window dragging, and scroll-wheel scaling via Unity 6 InputSystem.
    /// </summary>
    public sealed class DesktopCursorAndTouchController : ICompanionModule
    {
        private const int DragThresholdPixelsSq = 36; // 6px radius
        private const float MaxRaycastDistance = 50f;
        private const float WheelScaleStep = 0.08f;

        private static readonly (string En, string Ja)[] HeadpatLines =
        {
            ("Hehe, thank you for the gentle headpat. Let's do our best today!", "ふふっ、優しく撫でてくださってありがとうございます。今日も頑張りましょうね。"),
            ("Mmm... that feels very comforting. I'm right here whenever you need me.", "んっ……とても落ち着きますわ。いつでもお側にいますからね。"),
            ("Headpats always lift my spirits. Ready to tackle the next task together?", "撫でていただくと元気が出ますわ。次の作業もご一緒しましょうか？")
        };

        private static readonly (string En, string Ja)[] BodyTapLines =
        {
            ("Yes? I'm listening! Let me know if there's anything I can help you with.", "はい、伺っておりますわ。何かお手伝いできることはございますか？"),
            ("Hello there! Everything is running smoothly on your desktop.", "こんにちは。デスクトップはすべて順調に動いておりますわ。"),
            ("Oh! Did you need a quick study break or a reminder?", "あら、少し休憩にされますか？それともリマインダーのご用でしょうか？")
        };

        private readonly DesktopWindowController _injectedWindowController;
        private readonly Func<bool> _focusChecker;
        private readonly List<RaycastResult> _uiRaycastResults = new List<RaycastResult>(8);

        private IWindowNativeAdapter _native;
        private MiyukiUnityBridge _bridge;
        private CompanionEventBus _eventBus;
        private DesktopWindowController _windowController;
        private CharacterRosterService _rosterService;
        private bool _initialized;

        private bool _pointerDown;
        private bool _hasDraggedBeyondThreshold;
        private bool _isHeadpatStroking;
        private bool _headpatStrokeRewarded;
        private float _headpatStrokeElapsed;
        private float _lastHeadpatRewardRealtime = -10f;
        private bool _sawFocusedDuringDrag;
        private Vector2Int _downScreenPos;
        private Vector2Int _lastDragScreenPos;
        private Vector2Int _lastGazeCursorPos = new Vector2Int(int.MinValue, int.MinValue);
        private float _cursorIdleSeconds;
        private WindowRect _initialWindowRect;
        private string _hitColliderName;
        private int _headpatLineIndex;
        private int _bodyTapLineIndex;
        private bool _wasLookAtActive;

        public string ModuleId => nameof(DesktopCursorAndTouchController);
        public bool IsDragging => _hasDraggedBeyondThreshold;
        public bool IsHeadpatStroking => _isHeadpatStroking;

        public DesktopCursorAndTouchController(
            DesktopWindowController windowController = null,
            Func<bool> focusChecker = null)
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
            _windowController = _injectedWindowController
                ?? (context.TryGetService(out DesktopWindowController winCtrl) ? winCtrl : null);
            context.TryGetService(out _rosterService);

            ResetPointerState();
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _native == null || _bridge == null)
            {
                return;
            }

            bool isVisible = _windowController == null || _windowController.IsWindowVisible;
            if (!isVisible)
            {
                CancelActiveDrag();
                if (_wasLookAtActive)
                {
                    _bridge.SetLookAtTarget(0f, 0f, false);
                    _wasLookAtActive = false;
                }
                return;
            }

            UpdateCursorLookAt(deltaTime);

            if (_pointerDown)
            {
                bool isFocused = _focusChecker();
                if (isFocused)
                {
                    _sawFocusedDuringDrag = true;
                }

                bool invalidForInteraction = _windowController != null &&
                    (_windowController.ClickThroughLocked ||
                     (_hasDraggedBeyondThreshold && !_isHeadpatStroking && _windowController.CurrentMode != DesktopWindowMode.Overlay));
                bool lostFocusDuringDrag = _sawFocusedDuringDrag && !isFocused;

                if (invalidForInteraction || lostFocusDuringDrag)
                {
                    CancelActiveDrag();
                }
            }

            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return;
            }

            HandlePointerDragAndTap(mouse, deltaTime);
            HandleHoverSpringTouch();
            HandleScrollWheelZoom(mouse);
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;

            CancelActiveDrag();
            if (_bridge != null)
            {
                _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
                _bridge.SetHeadpatStrokeState(false, Vector2.zero);
            }
            if (_wasLookAtActive && _bridge != null)
            {
                _bridge.SetLookAtTarget(0f, 0f, false);
                _wasLookAtActive = false;
            }
        }

        private void UpdateCursorLookAt(float dt)
        {
            if (_rosterService != null && (_rosterService.IsSharedRoomActive || _rosterService.IsGroupDanceActive))
            {
                if (_wasLookAtActive)
                {
                    _bridge.SetLookAtTarget(0f, 0f, false);
                    _wasLookAtActive = false;
                }
                return;
            }

            if (!TryGetRelativeCursor(out float clientX, out float clientY, out int clientW, out int clientH))
            {
                if (_wasLookAtActive)
                {
                    _bridge.SetLookAtTarget(0f, 0f, false);
                    _wasLookAtActive = false;
                }
                return;
            }

            int ix = Mathf.RoundToInt(clientX);
            int iy = Mathf.RoundToInt(clientY);
            if (_lastGazeCursorPos.x == int.MinValue ||
                (ix - _lastGazeCursorPos.x) * (ix - _lastGazeCursorPos.x) + (iy - _lastGazeCursorPos.y) * (iy - _lastGazeCursorPos.y) >= 4)
            {
                _lastGazeCursorPos = new Vector2Int(ix, iy);
                _cursorIdleSeconds = 0f;
            }
            else
            {
                _cursorIdleSeconds += Mathf.Max(0f, dt);
            }

            float halfW = Math.Max(clientW * 0.75f, 1f);
            float halfH = Math.Max(clientH * 0.65f, 1f);
            float screenRightNorm = Mathf.Clamp((clientX - clientW * 0.5f) / halfW, -1f, 1f);
            float normX = ResolveCharacterHorizontalLookSign() * screenRightNorm;
            float normY = Mathf.Clamp((clientH * 0.38f - clientY) / halfH, -1f, 1f);

            InteractionLivelinessProfile liveliness = InteractionLivelinessProfile.ForPreset(_bridge.CurrentLiveliness);
            bool farOutside = clientX < -clientW * 0.6f || clientX > clientW * 1.6f ||
                              clientY < -clientH * 0.6f || clientY > clientH * 1.6f;

            // Keep warm camera eye-contact if Miyuki is speaking or cursor parked far/idle past timeout
            if (!_pointerDown && _cursorIdleSeconds >= liveliness.CursorReturnSeconds && (farOutside || _bridge.IsSpeaking))
            {
                if (_wasLookAtActive)
                {
                    _bridge.SetLookAtTarget(0f, 0f, false);
                    _wasLookAtActive = false;
                }
                return;
            }

            _bridge.SetLookAtTarget(normX, normY, true);
            _wasLookAtActive = true;
        }

        private float ResolveCharacterHorizontalLookSign()
        {
            Camera cam = _bridge != null && _bridge.MainCamera != null ? _bridge.MainCamera : Camera.main;
            Transform avatarTf = _bridge != null && _bridge.AvatarRoot != null ? _bridge.AvatarRoot.transform : null;
            if (cam == null || avatarTf == null)
            {
                return -1f;
            }

            float dot = Vector3.Dot(cam.transform.right, avatarTf.right);
            if (Mathf.Abs(dot) < 0.1f)
            {
                return -1f;
            }

            return dot < 0f ? -1f : 1f;
        }

        private void HandlePointerDragAndTap(Mouse mouse, float dt)
        {
            if (mouse.leftButton.wasPressedThisFrame)
            {
                TryBeginPointerInteraction();
            }

            if (_pointerDown && mouse.leftButton.isPressed)
            {
                UpdateActiveDrag(dt);
            }

            if (_pointerDown && (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed))
            {
                CompletePointerInteraction();
            }
        }

        private void HandleHoverSpringTouch()
        {
            if (_pointerDown && !_isHeadpatStroking)
            {
                return;
            }
            if (_windowController != null && _windowController.CurrentClickThrough)
            {
                _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
                return;
            }
            if (!TryGetRelativeCursor(out float clientX, out float clientY, out int clientW, out int clientH) ||
                clientX < 0f || clientX >= clientW || clientY < 0f || clientY >= clientH)
            {
                if (!_isHeadpatStroking)
                {
                    _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
                }
                return;
            }

            var unityClientPos = new Vector2(clientX, clientH - 1f - clientY);
            if (!_isHeadpatStroking && IsPointerOverInteractiveUi(unityClientPos))
            {
                _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
                return;
            }

            if (TryRaycastAvatarHit(unityClientPos, clientW, clientH, out string _, out Vector3 hitPoint))
            {
                _bridge.SetTouchSpringWorldPoint(hitPoint, true);
            }
            else if (!_isHeadpatStroking)
            {
                _bridge.SetTouchSpringWorldPoint(Vector3.zero, false);
            }
        }

        private void TryBeginPointerInteraction()
        {
            if (_windowController != null && _windowController.CurrentClickThrough)
            {
                return;
            }

            if (!TryGetRelativeCursor(out float clientX, out float clientY, out int clientW, out int clientH))
            {
                return;
            }

            if (clientX < 0f || clientX >= clientW || clientY < 0f || clientY >= clientH)
            {
                return;
            }

            var unityClientPos = new Vector2(clientX, clientH - 1f - clientY);
            if (IsPointerOverInteractiveUi(unityClientPos))
            {
                return;
            }

            if (!TryRaycastAvatarHit(unityClientPos, clientW, clientH, out string colliderName, out Vector3 _))
            {
                return;
            }

            _pointerDown = true;
            _hasDraggedBeyondThreshold = false;
            _isHeadpatStroking = false;
            _headpatStrokeRewarded = false;
            _headpatStrokeElapsed = 0f;
            _sawFocusedDuringDrag = _focusChecker();
            _downScreenPos = _native.GetCursorScreenPos();
            _lastDragScreenPos = _downScreenPos;
            _initialWindowRect = _native.GetWindowRect();
            _hitColliderName = colliderName;
        }

        private void UpdateActiveDrag(float dt)
        {
            Vector2Int currentScreenPos = _native.GetCursorScreenPos();
            int dx = currentScreenPos.x - _downScreenPos.x;
            int dy = currentScreenPos.y - _downScreenPos.y;
            int frameDx = currentScreenPos.x - _lastDragScreenPos.x;
            int frameDy = currentScreenPos.y - _lastDragScreenPos.y;
            _lastDragScreenPos = currentScreenPos;

            bool isHeadZone = string.Equals(_hitColliderName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase);

            if (!_hasDraggedBeyondThreshold)
            {
                if (dx * dx + dy * dy < DragThresholdPixelsSq)
                {
                    return;
                }

                if (isHeadZone)
                {
                    _hasDraggedBeyondThreshold = true;
                    _isHeadpatStroking = true;
                    _headpatStrokeElapsed = 0f;
                    _bridge.TransitionExpression("relaxed");
                }
                else
                {
                    if (_windowController != null && _windowController.CurrentMode != DesktopWindowMode.Overlay)
                    {
                        return;
                    }
                    _hasDraggedBeyondThreshold = true;
                    _windowController?.SetDragging(true);
                }
            }

            if (_isHeadpatStroking)
            {
                _headpatStrokeElapsed += Math.Max(0f, dt);
                var strokeNorm = new Vector2(
                    Mathf.Clamp(frameDx / 12f, -1f, 1f),
                    Mathf.Clamp(frameDy / 12f, -1f, 1f));
                _bridge.SetHeadpatStrokeState(true, strokeNorm);

                if (TryGetRelativeCursor(out float cx, out float cy, out int cw, out int ch))
                {
                    var unityPos = new Vector2(cx, ch - 1f - cy);
                    if (TryRaycastAvatarHit(unityPos, cw, ch, out string _, out Vector3 hitPt))
                    {
                        _bridge.SetTouchSpringWorldPoint(hitPt, true);
                    }
                }

                float now = Time.realtimeSinceStartup;
                if (!_headpatStrokeRewarded && _headpatStrokeElapsed >= 0.55f && (now - _lastHeadpatRewardRealtime) >= 2.5f)
                {
                    _headpatStrokeRewarded = true;
                    _lastHeadpatRewardRealtime = now;
                    TriggerHeadpatReaction();
                }
                return;
            }

            if (_windowController != null && _windowController.CurrentMode != DesktopWindowMode.Overlay)
            {
                return;
            }

            float safeDt = Math.Max(0.008f, dt);
            _bridge.SetWindowDragVelocity(new Vector2(frameDx / safeDt, frameDy / safeDt));

            if (_initialWindowRect.IsValid)
            {
                _native.SetWindowRect(
                    _initialWindowRect.X + dx,
                    _initialWindowRect.Y + dy,
                    _initialWindowRect.Width,
                    _initialWindowRect.Height);
            }
        }

        private void CompletePointerInteraction()
        {
            bool wasDragged = _hasDraggedBeyondThreshold;
            bool wasHeadpatStroke = _isHeadpatStroking;
            string colliderName = _hitColliderName;
            ResetPointerState();

            _bridge.SetHeadpatStrokeState(false, Vector2.zero);

            if (wasHeadpatStroke)
            {
                if (!_headpatStrokeRewarded && (Time.realtimeSinceStartup - _lastHeadpatRewardRealtime) >= 2.5f)
                {
                    _lastHeadpatRewardRealtime = Time.realtimeSinceStartup;
                    TriggerHeadpatReaction();
                }
                else
                {
                    _bridge.TransitionExpression("happy");
                }
                return;
            }

            if (wasDragged)
            {
                _windowController?.SetDragging(false);
                _windowController?.EnsureWindowOnVisibleMonitor();
                _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.Dragged));
                return;
            }

            if (string.Equals(colliderName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase))
            {
                TriggerHeadpatReaction();
                return;
            }

            _bridge.SetGesture("Wave", 2.5f);
            _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.BodyTap));

            (string en, string ja) tapLine = BodyTapLines[_bodyTapLineIndex % BodyTapLines.Length];
            _bodyTapLineIndex++;
            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                tapLine.en,
                emotion: "happy",
                gesture: "Wave",
                speakVoice: true,
                isAmbient: false,
                spokenJapaneseText: tapLine.ja));
        }

        private void TriggerHeadpatReaction()
        {
            _bridge.SetExpression("happy");
            _bridge.SetGesture("Headpat_React", 2.8f);
            _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.Headpat));

            (string en, string ja) line = HeadpatLines[_headpatLineIndex % HeadpatLines.Length];
            _headpatLineIndex++;
            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                line.en,
                emotion: "happy",
                gesture: "Headpat_React",
                speakVoice: true,
                isAmbient: false,
                spokenJapaneseText: line.ja));
        }

        private void HandleScrollWheelZoom(Mouse mouse)
        {
            if (_windowController == null || _windowController.CurrentMode != DesktopWindowMode.Overlay)
            {
                return;
            }

            if (_windowController.CurrentClickThrough)
            {
                return;
            }

            float scrollY = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) < 0.01f)
            {
                return;
            }

            if (!TryGetRelativeCursor(out float clientX, out float clientY, out int clientW, out int clientH))
            {
                return;
            }

            if (clientX < 0f || clientX >= clientW || clientY < 0f || clientY >= clientH)
            {
                return;
            }

            var unityClientPos = new Vector2(clientX, clientH - 1f - clientY);
            if (IsPointerOverInteractiveUi(unityClientPos))
            {
                return;
            }

            float step = Mathf.Abs(scrollY) >= 10f
                ? Mathf.Sign(scrollY) * WheelScaleStep
                : Mathf.Clamp(scrollY * 0.02f, -WheelScaleStep, WheelScaleStep);
            _windowController.SetScale(_windowController.CurrentScale + step);
        }

        private bool TryGetRelativeCursor(out float clientX, out float clientY, out int clientWidth, out int clientHeight)
        {
            if (_native.TryGetCursorClientPoint(out int cx, out int cy, out clientWidth, out clientHeight) &&
                clientWidth > 0 && clientHeight > 0)
            {
                clientX = cx;
                clientY = cy;
                return true;
            }

            WindowRect rect = _native.GetWindowRect();
            if (!rect.IsValid)
            {
                clientX = 0f;
                clientY = 0f;
                clientWidth = 0;
                clientHeight = 0;
                return false;
            }

            Vector2Int screenCursor = _native.GetCursorScreenPos();
            clientX = screenCursor.x - rect.X;
            clientY = screenCursor.y - rect.Y;
            clientWidth = rect.Width;
            clientHeight = rect.Height;
            return true;
        }

        private bool IsPointerOverInteractiveUi(Vector2 unityClientPos)
        {
            if (EventSystem.current == null)
            {
                return false;
            }

            _uiRaycastResults.Clear();
            var pointerData = new PointerEventData(EventSystem.current) { position = unityClientPos };
            EventSystem.current.RaycastAll(pointerData, _uiRaycastResults);

            for (int i = 0; i < _uiRaycastResults.Count; i++)
            {
                RaycastResult result = _uiRaycastResults[i];
                if (!result.isValid || result.gameObject == null) continue;

                Selectable selectable = result.gameObject.GetComponentInParent<Selectable>();
                if (selectable != null && selectable.IsInteractable())
                {
                    return true;
                }

                if (result.gameObject.GetComponentInParent<ScrollRect>() != null)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryRaycastAvatarHit(Vector2 unityClientPos, int clientWidth, int clientHeight, out string colliderName, out Vector3 hitPoint)
        {
            colliderName = string.Empty;
            hitPoint = Vector3.zero;
            Camera cam = _bridge.MainCamera != null ? _bridge.MainCamera : Camera.main;
            if (cam == null)
            {
                return false;
            }

            Vector2 camPixelPos = unityClientPos;
            if (cam.pixelWidth > 0 && cam.pixelHeight > 0 && (cam.pixelWidth != clientWidth || cam.pixelHeight != clientHeight))
            {
                camPixelPos = new Vector2(
                    unityClientPos.x * (cam.pixelWidth / (float)clientWidth),
                    unityClientPos.y * (cam.pixelHeight / (float)clientHeight));
            }

            Ray ray = cam.ScreenPointToRay(camPixelPos);
            if (!Physics.Raycast(ray, out RaycastHit hit, MaxRaycastDistance))
            {
                return false;
            }

            hitPoint = hit.point;
            colliderName = hit.collider != null ? hit.collider.name : string.Empty;
            if (string.Equals(colliderName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(colliderName, "BodyHitCollider", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return hit.transform != null &&
                   _bridge.AvatarRoot != null &&
                   hit.transform.IsChildOf(_bridge.AvatarRoot.transform);
        }

        private void CancelActiveDrag()
        {
            if (_hasDraggedBeyondThreshold && !_isHeadpatStroking)
            {
                _windowController?.SetDragging(false);
            }
            if (_isHeadpatStroking)
            {
                _bridge?.SetHeadpatStrokeState(false, Vector2.zero);
            }
            ResetPointerState();
        }

        private void ResetPointerState()
        {
            _pointerDown = false;
            _hasDraggedBeyondThreshold = false;
            _isHeadpatStroking = false;
            _sawFocusedDuringDrag = false;
            _hitColliderName = string.Empty;
        }
    }
}
