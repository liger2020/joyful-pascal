using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Interactive clickable 3D objects placed across Miyuki's room and stage presets.
    /// </summary>
    public enum ClickableRoomObjectKind
    {
        None = 0,
        DeskLamp = 1,
        WindowCurtains = 2,
        Radio = 3,
        Chair = 4,
        BalconyRail = 5
    }

    /// <summary>
    /// Visual drape state for clickable room window curtains.
    /// </summary>
    public enum WindowCurtainState
    {
        Open = 0,
        Sheer = 1,
        Closed = 2
    }

    /// <summary>
    /// Lightweight runtime raycast marker attached to clickable 3D room objects and stage collider proxies.
    /// </summary>
    public sealed class MiyukiRoomInteractableMarker : MonoBehaviour
    {
        public ClickableRoomObjectKind ObjectKind = ClickableRoomObjectKind.None;
        public string DisplayLabel = string.Empty;

        public Vector3 GetFocusWorldPosition()
        {
            Collider col = GetComponent<Collider>();
            return col != null ? col.bounds.center : transform.position;
        }
    }

    /// <summary>
    /// Tags, raycasts, and executes interactive visual, lighting, audio-foley, and anchor-walk
    /// feedback for all 5 clickable 3D room objects (<see cref="ClickableRoomObjectKind"/>:
    /// DeskLamp, WindowCurtains, Radio, Chair, BalconyRail) across CozyStudyDesk and multi-stage
    /// presets while respecting Transparent Overlay hiding and existing Studio lighting baselines.
    /// </summary>
    public sealed class MiyukiClickableRoomObjectController : IDisposable
    {
        private readonly struct LampRendererBinding
        {
            public readonly MeshRenderer Renderer;
            public readonly int MaterialIndex;
            public readonly Color BaselineEmission;
            public readonly bool IsWarmShade;

            public LampRendererBinding(MeshRenderer renderer, int materialIndex, Color baselineEmission, bool isWarmShade)
            {
                Renderer = renderer;
                MaterialIndex = materialIndex;
                BaselineEmission = baselineEmission;
                IsWarmShade = isWarmShade;
            }
        }

        private const float GlanceDurationSeconds = 1.45f;
        private static readonly int ShaderIdEmissionColor = Shader.PropertyToID("_EmissionColor");

        private readonly RaycastHit[] _raycastBuffer = new RaycastHit[16];
        private readonly List<UnityEngine.Object> _ownedObjects = new List<UnityEngine.Object>(64);
        private readonly Dictionary<ClickableRoomObjectKind, MiyukiRoomInteractableMarker> _markers =
            new Dictionary<ClickableRoomObjectKind, MiyukiRoomInteractableMarker>(5);
        private readonly Dictionary<Light, float> _baselineLightIntensities = new Dictionary<Light, float>(8);
        private readonly List<Light> _boundLampLights = new List<Light>(4);
        private readonly List<LampRendererBinding> _boundLampRenderers = new List<LampRendererBinding>(4);
        private MaterialPropertyBlock _lampMpb;

        private GameObject _runtimeInteractablesRoot;
        private GameObject _deskRadioVisualRoot;
        private Material _radioDialGlowMat;
        private Material _radioSpeakerRingMat;
        private Light _radioAccentLight;
        private GameObject _curtainVeilLeft;
        private GameObject _curtainVeilRight;
        private GameObject _curtainCenterSeam;
        private Material _curtainVeilMat;

        private StudioBackdropPreset _boundPreset = (StudioBackdropPreset)(-1);
        private GameObject _boundStageRoot;
        private Light _boundWindowBounceLight;
        private MiyukiEnvironmentDirector _boundEnvironmentDirector;
        private GameObject _boundWindowShafts;
        private GameObject _boundStageSheerCurtains;

        private bool _hasSavedFallbackAmbient;
        private Color _baselineAmbientSky;
        private Color _baselineAmbientEquator;
        private Color _baselineAmbientGround;

        private bool _isOverlayHidden;
        private bool _isModeHidden;
        private bool _isDeskLampOn = true;
        private bool _hasUserToggledLamp;
        private WindowCurtainState _curtainState = WindowCurtainState.Open;
        private bool _isRadioActive;
        private int _radioInteractionCount;
        private float _radioPulseElapsed;
        private float _radioPulseDuration;
        private float _glanceRemaining;
        private Vector3 _glanceTargetWorld;
        private bool _wasDrivingGlanceLookAt;
        private ClickableRoomObjectKind _lastInteractedObject = ClickableRoomObjectKind.None;

        public event Action<ClickableRoomObjectKind, string> OnRoomObjectInteracted;
        public event Action OnRadioToggleOrSkipRequested;
        public event Action<MiyukiFoleyKind, float> OnFoleyRequested;

        public bool IsDeskLampOn => _isDeskLampOn;
        public WindowCurtainState CurtainState => _curtainState;
        public float CurrentAmbientScale => _curtainState switch
        {
            WindowCurtainState.Sheer => 0.84f,
            WindowCurtainState.Closed => 0.62f,
            _ => 1.0f
        };
        public bool IsRadioActive => _isRadioActive;
        public int RadioInteractionCount => _radioInteractionCount;
        public bool IsRadioPulsing => _radioPulseDuration > 0f && _radioPulseElapsed < _radioPulseDuration;
        public bool IsGlanceActive => _glanceRemaining > 0f;
        public bool IsOverlayHidden => _isOverlayHidden;
        public bool IsModeHidden => _isModeHidden;
        public bool IsInteractablesVisible => _runtimeInteractablesRoot != null && _runtimeInteractablesRoot.activeSelf;
        public ClickableRoomObjectKind LastInteractedObject => _lastInteractedObject;
        public int RegisteredInteractableCount => _markers.Count;
        public GameObject DeskRadioVisualRoot => _deskRadioVisualRoot;

        public static ClickableRoomObjectKind ParseObjectKind(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return ClickableRoomObjectKind.None;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            return n switch
            {
                "desklamp" or "lamp" or "light" => ClickableRoomObjectKind.DeskLamp,
                "windowcurtains" or "curtains" or "curtain" or "window" => ClickableRoomObjectKind.WindowCurtains,
                "radio" or "speaker" or "stereo" => ClickableRoomObjectKind.Radio,
                "chair" or "deskchair" or "seat" => ClickableRoomObjectKind.Chair,
                "balconyrail" or "balcony" or "rail" or "railing" => ClickableRoomObjectKind.BalconyRail,
                _ => ClickableRoomObjectKind.None
            };
        }

        public bool HasInteractable(ClickableRoomObjectKind kind) =>
            _markers.TryGetValue(kind, out MiyukiRoomInteractableMarker marker) && marker != null;

        public Vector3 GetInteractableWorldPosition(ClickableRoomObjectKind kind)
        {
            return _markers.TryGetValue(kind, out MiyukiRoomInteractableMarker marker) && marker != null
                ? marker.GetFocusWorldPosition()
                : Vector3.zero;
        }

        /// <summary>
        /// Ensures all 5 clickable room objects have clean raycastable colliders and stage-specific
        /// visual bindings for the currently active backdrop preset.
        /// </summary>
        public void EnsureInteractablesForActiveStage(MiyukiBackdropController backdrop)
        {
            StudioBackdropPreset preset = backdrop != null ? backdrop.ActivePreset : StudioBackdropPreset.CozyStudyDesk;
            GameObject stageRoot = backdrop != null ? backdrop.GetActiveStageRoot() : null;

            if (_runtimeInteractablesRoot != null &&
                _boundPreset == preset &&
                ReferenceEquals(_boundStageRoot, stageRoot) &&
                _markers.Count == 5)
            {
                SyncOverlayVisibility();
                return;
            }

            RebuildInteractablesForStage(preset, stageRoot, backdrop);
        }

        public void SetOverlayHidden(bool overlayHidden)
        {
            _isOverlayHidden = overlayHidden;
            SyncOverlayVisibility();
        }

        public void SetModeHidden(bool modeHidden)
        {
            if (_isModeHidden == modeHidden) return;
            _isModeHidden = modeHidden;
            SyncOverlayVisibility();
        }

        public void NotifyBlockedByActivity(MiyukiIkController ikController = null)
        {
            _glanceRemaining = 0f;
            if (_wasDrivingGlanceLookAt)
            {
                _wasDrivingGlanceLookAt = false;
                ikController?.SetLookAtPosition(_glanceTargetWorld, false);
            }
        }

        /// <summary>
        /// Raycasts against registered clickable 3D room object colliders (strictly disabled in Overlay or Dance mode).
        /// </summary>
        public bool TryRaycastRoomObject(Ray ray, float maxDistance, out ClickableRoomObjectKind kind, out Vector3 hitPoint)
        {
            kind = ClickableRoomObjectKind.None;
            hitPoint = Vector3.zero;
            if (_isOverlayHidden || _isModeHidden || _markers.Count == 0) return false;

            int hitCount = Physics.RaycastNonAlloc(ray, _raycastBuffer, Mathf.Max(1f, maxDistance), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            if (hitCount <= 0) return false;

            float bestDist = float.MaxValue;
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _raycastBuffer[i].collider;
                if (col == null) continue;
                MiyukiRoomInteractableMarker marker = col.GetComponent<MiyukiRoomInteractableMarker>()
                    ?? col.GetComponentInParent<MiyukiRoomInteractableMarker>();
                if (marker == null || marker.ObjectKind == ClickableRoomObjectKind.None) continue;
                if (_raycastBuffer[i].distance < bestDist)
                {
                    bestDist = _raycastBuffer[i].distance;
                    kind = marker.ObjectKind;
                    hitPoint = _raycastBuffer[i].point;
                }
            }
            return kind != ClickableRoomObjectKind.None;
        }

        /// <summary>
        /// Executes concrete visual, lighting, foley, glance, and navigation feedback for a clicked room object.
        /// </summary>
        public bool InteractWithRoomObject(
            ClickableRoomObjectKind kind,
            Vector3? hitWorldPos,
            Transform rootTf,
            MiyukiIkController ikController,
            MiyukiBackdropController backdrop,
            MiyukiRoomNavigationController roomNav,
            bool isOverlayMode,
            bool isBlockedByActivity,
            MiyukiCameraDirector cameraDirector = null,
            Action<bool> setSeatedModeCallback = null,
            MiyukiEnvironmentDirector environmentDirector = null)
        {
            if (kind == ClickableRoomObjectKind.None || isOverlayMode) return false;

            if (environmentDirector != null) _boundEnvironmentDirector = environmentDirector;
            EnsureInteractablesForActiveStage(backdrop);
            _lastInteractedObject = kind;
            Vector3 focusWorld = hitWorldPos.HasValue && IsFinite(hitWorldPos.Value)
                ? hitWorldPos.Value
                : GetInteractableWorldPosition(kind);

            if (!isBlockedByActivity && ikController != null && focusWorld.sqrMagnitude > 1e-4f)
            {
                // Keep tabletop glance targets at comfortable eye/chest height so Miyuki gives a natural side-glance
                Vector3 glancePos = new Vector3(focusWorld.x, Mathf.Max(focusWorld.y, 0.98f), focusWorld.z);
                _glanceTargetWorld = glancePos;
                _glanceRemaining = GlanceDurationSeconds;
                ikController.SetLookAtPosition(glancePos, true);
                _wasDrivingGlanceLookAt = true;
            }

            string detail = string.Empty;
            switch (kind)
            {
                case ClickableRoomObjectKind.DeskLamp:
                    _isDeskLampOn = !_isDeskLampOn;
                    _hasUserToggledLamp = true;
                    ApplyDeskLampVisualState();
                    detail = _isDeskLampOn ? "On" : "Off";
                    OnFoleyRequested?.Invoke(MiyukiFoleyKind.RoomSwitchClick, 0.80f);
                    break;

                case ClickableRoomObjectKind.WindowCurtains:
                    _curtainState = _curtainState switch
                    {
                        WindowCurtainState.Open => WindowCurtainState.Sheer,
                        WindowCurtainState.Sheer => WindowCurtainState.Closed,
                        _ => WindowCurtainState.Open
                    };
                    ApplyCurtainVisualState();
                    detail = _curtainState.ToString();
                    OnFoleyRequested?.Invoke(MiyukiFoleyKind.SleeveRustle, 0.78f);
                    break;

                case ClickableRoomObjectKind.Radio:
                    _radioInteractionCount++;
                    _isRadioActive = true;
                    _radioPulseElapsed = 0f;
                    _radioPulseDuration = 2.6f;
                    ApplyRadioVisualGlow(1f);
                    detail = _radioInteractionCount == 1 ? "Play" : "NextTrack";
                    OnFoleyRequested?.Invoke(MiyukiFoleyKind.RoomSwitchClick, 0.76f);
                    OnRadioToggleOrSkipRequested?.Invoke();
                    break;

                case ClickableRoomObjectKind.Chair:
                    detail = RoomAnchorKind.Desk.ToString();
                    OnFoleyRequested?.Invoke(MiyukiFoleyKind.SleeveRustle, 0.65f);
                    if (!isBlockedByActivity && roomNav != null)
                    {
                        roomNav.TryWalkToAnchor(
                            RoomAnchorKind.Desk,
                            backdrop != null ? backdrop.ActivePreset : StudioBackdropPreset.CozyStudyDesk,
                            rootTf,
                            isOverlayMode: false,
                            isBlockedByActivity: false,
                            immediate: false,
                            cameraDirector: cameraDirector,
                            setSeatedModeCallback: setSeatedModeCallback);
                    }
                    break;

                case ClickableRoomObjectKind.BalconyRail:
                    StudioBackdropPreset preset = backdrop != null ? backdrop.ActivePreset : StudioBackdropPreset.CozyStudyDesk;
                    RoomAnchorKind vistaAnchor = preset == StudioBackdropPreset.NightBalcony
                        ? RoomAnchorKind.Balcony
                        : RoomAnchorKind.Window;
                    detail = vistaAnchor.ToString();
                    OnFoleyRequested?.Invoke(MiyukiFoleyKind.SleeveRustle, 0.68f);
                    if (!isBlockedByActivity && roomNav != null)
                    {
                        roomNav.TryWalkToAnchor(
                            vistaAnchor,
                            preset,
                            rootTf,
                            isOverlayMode: false,
                            isBlockedByActivity: false,
                            immediate: false,
                            cameraDirector: cameraDirector,
                            setSeatedModeCallback: setSeatedModeCallback);
                    }
                    break;
            }

            OnRoomObjectInteracted?.Invoke(kind, detail);
            return true;
        }

        /// <summary>
        /// Pre-LookAt tick: keeps Miyuki's natural glance toward a clicked room object alive for
        /// <see cref="GlanceDurationSeconds"/> without being immediately overwritten by cursor Look-At.
        /// </summary>
        public void StepGlanceLookAt(float dt, MiyukiIkController ikController, bool suppressLookAt)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (_glanceRemaining <= 0f)
            {
                if (_wasDrivingGlanceLookAt && ikController != null)
                {
                    _wasDrivingGlanceLookAt = false;
                    if (!suppressLookAt)
                    {
                        ikController.SetLookAtPosition(_glanceTargetWorld, false);
                    }
                }
                return;
            }

            _glanceRemaining -= safeDt;
            if (suppressLookAt || _glanceRemaining <= 0f)
            {
                _glanceRemaining = 0f;
                if (_wasDrivingGlanceLookAt && ikController != null)
                {
                    _wasDrivingGlanceLookAt = false;
                    if (!suppressLookAt)
                    {
                        ikController.SetLookAtPosition(_glanceTargetWorld, false);
                    }
                }
                return;
            }

            if (ikController != null)
            {
                ikController.SetLookAtPosition(_glanceTargetWorld, true);
                _wasDrivingGlanceLookAt = true;
            }
        }

        /// <summary>
        /// Steps transient radio speaker glow pulse (and clears glance if Look-At became suppressed post-click).
        /// </summary>
        public void StepVisualFeedback(float dt, MiyukiIkController ikController, bool suppressLookAt)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (suppressLookAt && _glanceRemaining > 0f)
            {
                _glanceRemaining = 0f;
                _wasDrivingGlanceLookAt = false;
            }

            if (_radioPulseDuration > 0f && _radioPulseElapsed < _radioPulseDuration)
            {
                _radioPulseElapsed += safeDt;
                float u = Mathf.Clamp01(_radioPulseElapsed / _radioPulseDuration);
                float pulse = (0.55f + 0.45f * Mathf.Sin(_radioPulseElapsed * 12f)) * (1f - 0.55f * u);
                ApplyRadioVisualGlow(Mathf.Max(0.35f, pulse));
            }
            else if (_isRadioActive)
            {
                float gentleIdle = 0.42f + 0.18f * Mathf.Sin(Time.time * 3.2f);
                ApplyRadioVisualGlow(gentleIdle);
            }
        }

        private void RebuildInteractablesForStage(
            StudioBackdropPreset preset,
            GameObject stageRoot,
            MiyukiBackdropController backdrop)
        {
            ReleaseRuntimeObjects();
            _boundPreset = preset;
            _boundStageRoot = stageRoot;
            _boundLampLights.Clear();
            _boundLampRenderers.Clear();
            _boundWindowBounceLight = null;
            _boundWindowShafts = null;
            _boundStageSheerCurtains = null;
            if (_boundEnvironmentDirector == null && backdrop != null && backdrop.AvatarContext != null)
            {
                _boundEnvironmentDirector = backdrop.AvatarContext.EnvironmentDirector;
            }

            _runtimeInteractablesRoot = new GameObject("MiyukiClickableRoomInteractables")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            if (backdrop != null)
            {
                _runtimeInteractablesRoot.transform.SetParent(backdrop.transform, false);
            }
            _ownedObjects.Add(_runtimeInteractablesRoot);

            Transform stageTf = stageRoot != null ? stageRoot.transform : null;

            // 1. Bind stage lights & lamp shade/glow renderers (strictly read-only on sharedMaterials; MPB overrides only!)
            if (preset == StudioBackdropPreset.CozyStudyDesk)
            {
                Light deskLight = backdrop != null ? backdrop.DeskLampLight : null;
                if (deskLight == null && stageTf != null)
                {
                    deskLight = stageTf.GetComponentInChildren<Light>(true);
                }
                if (deskLight != null) _boundLampLights.Add(deskLight);
                if (stageTf != null)
                {
                    Transform lampObj = StageBuilderUtilities.FindDescendantRecursive(stageTf, "Prop_DeskLamp");
                    CollectLampRendererBindings(lampObj, includeWarmShadeFallback: true);
                    Transform shafts = StageBuilderUtilities.FindDescendantRecursive(stageTf, "WindowLightShafts_Desk");
                    if (shafts != null) _boundWindowShafts = shafts.gameObject;
                }
            }
            else if (stageTf != null)
            {
                Light[] lights = stageTf.GetComponentsInChildren<Light>(true);
                Light fallbackLight = null;
                if (lights != null)
                {
                    for (int i = 0; i < lights.Length; i++)
                    {
                        Light l = lights[i];
                        if (l == null) continue;
                        string ln = l.name ?? string.Empty;
                        if (ln.IndexOf("WindowBounce", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _boundWindowBounceLight = l;
                            continue;
                        }
                        if (ln.IndexOf("Moon", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (fallbackLight == null) fallbackLight = l;
                        if (ln.IndexOf("Lamp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            ln.IndexOf("Pendant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            ln.IndexOf("Lantern", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            ln.IndexOf("Fairy", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _boundLampLights.Add(l);
                        }
                    }
                    if (_boundLampLights.Count == 0 && fallbackLight != null) _boundLampLights.Add(fallbackLight);
                }

                CollectLampRendererBindings(stageTf, includeWarmShadeFallback: false);
                Transform sheer = StageBuilderUtilities.FindDescendantRecursive(stageTf, "Loft_SheerCurtains")
                    ?? StageBuilderUtilities.FindDescendantRecursive(stageTf, "Cafe_SheerCurtains");
                if (sheer != null) _boundStageSheerCurtains = sheer.gameObject;
            }

            for (int i = 0; i < _boundLampLights.Count; i++)
            {
                Light l = _boundLampLights[i];
                if (l != null && !_baselineLightIntensities.ContainsKey(l))
                {
                    _baselineLightIntensities[l] = l.intensity;
                }
            }
            if (_boundWindowBounceLight != null && !_baselineLightIntensities.ContainsKey(_boundWindowBounceLight))
            {
                _baselineLightIntensities[_boundWindowBounceLight] = _boundWindowBounceLight.intensity;
            }

            // 2. Register all 5 clickable room object collider proxies + Cozy Radio / Curtain visuals
            Vector3 lampPos = ResolveStageObjectPosition(preset, stageTf, ClickableRoomObjectKind.DeskLamp);
            Vector3 curtainPos = ResolveStageObjectPosition(preset, stageTf, ClickableRoomObjectKind.WindowCurtains);
            Vector3 radioPos = ResolveStageObjectPosition(preset, stageTf, ClickableRoomObjectKind.Radio);
            Vector3 chairPos = ResolveStageObjectPosition(preset, stageTf, ClickableRoomObjectKind.Chair);
            Vector3 balconyPos = ResolveStageObjectPosition(preset, stageTf, ClickableRoomObjectKind.BalconyRail);

            Vector3 lampBoxSize = preset == StudioBackdropPreset.CozyStudyDesk
                ? new Vector3(0.40f, 0.44f, 0.34f)
                : new Vector3(0.54f, 0.56f, 0.54f);
            Vector3 curtainBoxSize = preset == StudioBackdropPreset.CozyStudyDesk
                ? new Vector3(2.24f, 1.24f, 0.28f)
                : (preset == StudioBackdropPreset.ModernLoft
                    ? new Vector3(3.80f, 2.30f, 0.32f)
                    : new Vector3(3.60f, 1.75f, 0.32f));
            Vector3 chairBoxSize = preset == StudioBackdropPreset.CozyStudyDesk
                ? new Vector3(0.58f, 0.84f, 0.20f)
                : new Vector3(0.76f, 0.90f, 0.62f);
            Vector3 balconyBoxSize = preset == StudioBackdropPreset.CozyStudyDesk
                ? new Vector3(2.20f, 0.32f, 0.28f)
                : new Vector3(2.80f, 0.58f, 0.36f);

            RegisterColliderProxy(ClickableRoomObjectKind.DeskLamp, "Interactable_DeskLamp", lampPos, lampBoxSize);
            RegisterColliderProxy(ClickableRoomObjectKind.WindowCurtains, "Interactable_WindowCurtains", curtainPos, curtainBoxSize);
            BuildDeskRadioVisualAndCollider(radioPos, preset);
            RegisterColliderProxy(ClickableRoomObjectKind.Chair, "Interactable_Chair", chairPos, chairBoxSize);
            RegisterColliderProxy(ClickableRoomObjectKind.BalconyRail, "Interactable_BalconyRail", balconyPos, balconyBoxSize);

            BuildCurtainVeilPanels(preset, curtainPos);

            // Preserve baseline visuals on initial bind unless user has explicitly toggled state
            if (!_isDeskLampOn || _hasUserToggledLamp) ApplyDeskLampVisualState();
            if (_curtainState != WindowCurtainState.Open) ApplyCurtainVisualState();
            if (_isRadioActive) ApplyRadioVisualGlow(0.48f);

            SyncOverlayVisibility();
        }

        private void RegisterColliderProxy(ClickableRoomObjectKind kind, string name, Vector3 localPos, Vector3 boxSize)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(_runtimeInteractablesRoot.transform, false);
            go.transform.localPosition = localPos;
            var box = go.AddComponent<BoxCollider>();
            box.size = boxSize;
            box.isTrigger = true;
            var marker = go.AddComponent<MiyukiRoomInteractableMarker>();
            marker.ObjectKind = kind;
            marker.DisplayLabel = kind.ToString();
            _markers[kind] = marker;
            _ownedObjects.Add(go);
        }

        private void BuildDeskRadioVisualAndCollider(Vector3 localPos, StudioBackdropPreset preset)
        {
            // Compact stylized retro cozy tabletop radio (placed neatly beside Shiba plushie on CozyStudyDesk)
            var radioGo = new GameObject("Prop_InteractiveRadio") { hideFlags = HideFlags.HideAndDontSave };
            radioGo.transform.SetParent(_runtimeInteractablesRoot.transform, false);
            radioGo.transform.localPosition = localPos;
            radioGo.transform.localRotation = Quaternion.Euler(0f, preset == StudioBackdropPreset.CozyStudyDesk ? -16f : 0f, 0f);

            var box = radioGo.AddComponent<BoxCollider>();
            box.size = new Vector3(0.20f, 0.14f, 0.14f);
            box.center = new Vector3(0f, 0.048f, 0f);
            box.isTrigger = true;
            var marker = radioGo.AddComponent<MiyukiRoomInteractableMarker>();
            marker.ObjectKind = ClickableRoomObjectKind.Radio;
            marker.DisplayLabel = "Radio";
            _markers[ClickableRoomObjectKind.Radio] = marker;

            if (preset == StudioBackdropPreset.CozyStudyDesk)
            {
                // Retro walnut & cream pastel lo-fi mini radio matching CozyStudyDesk aesthetic
                GameObject cabinet = CreateRadioPart(PrimitiveType.Cube, "RadioCabinet", radioGo.transform, new Vector3(0f, 0.044f, 0f), new Vector3(0.146f, 0.084f, 0.070f));
                ApplyRadioMaterial(cabinet, new Color(0.36f, 0.21f, 0.12f, 1f), Color.black, 0.35f);

                GameObject face = CreateRadioPart(PrimitiveType.Cube, "RadioFaceplate", radioGo.transform, new Vector3(0f, 0.044f, 0.033f), new Vector3(0.130f, 0.068f, 0.008f));
                ApplyRadioMaterial(face, new Color(0.64f, 0.58f, 0.50f, 1f), Color.black, 0.14f);

                GameObject speakerRing = CreateRadioPart(PrimitiveType.Cylinder, "RadioSpeakerRing", radioGo.transform, new Vector3(-0.028f, 0.044f, 0.0365f), new Vector3(0.052f, 0.003f, 0.052f));
                speakerRing.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                _radioSpeakerRingMat = ApplyRadioMaterial(speakerRing, new Color(0.16f, 0.19f, 0.24f, 1f), new Color(0.08f, 0.22f, 0.28f, 1f), 0.42f);

                // Crisp walnut grille slats across speaker circle so it reads unmistakably as a retro radio
                for (int sl = -1; sl <= 1; sl++)
                {
                    GameObject slat = CreateRadioPart(PrimitiveType.Cube, $"RadioGrilleSlat_{sl + 1}", radioGo.transform, new Vector3(-0.028f, 0.044f + sl * 0.011f, 0.039f), new Vector3(0.044f, 0.003f, 0.002f));
                    ApplyRadioMaterial(slat, new Color(0.28f, 0.16f, 0.09f, 1f), Color.black, 0.25f);
                }

                GameObject dialFrame = CreateRadioPart(PrimitiveType.Cube, "RadioDialFrame", radioGo.transform, new Vector3(0.030f, 0.056f, 0.0365f), new Vector3(0.048f, 0.023f, 0.005f));
                ApplyRadioMaterial(dialFrame, new Color(0.12f, 0.14f, 0.18f, 1f), Color.black, 0.55f);

                GameObject dial = CreateRadioPart(PrimitiveType.Cube, "RadioTuningDial", radioGo.transform, new Vector3(0.030f, 0.056f, 0.0385f), new Vector3(0.042f, 0.016f, 0.003f));
                _radioDialGlowMat = ApplyRadioMaterial(dial, new Color(0.14f, 0.54f, 0.68f, 1f), new Color(0.12f, 0.48f, 0.64f, 1f), 0.65f);

                GameObject dialNeedle = CreateRadioPart(PrimitiveType.Cube, "RadioDialNeedle", radioGo.transform, new Vector3(0.036f, 0.056f, 0.0405f), new Vector3(0.003f, 0.014f, 0.002f));
                ApplyRadioMaterial(dialNeedle, new Color(0.96f, 0.40f, 0.22f, 1f), new Color(0.48f, 0.16f, 0.06f, 1f), 0.38f);

                GameObject knob = CreateRadioPart(PrimitiveType.Cylinder, "RadioKnob", radioGo.transform, new Vector3(0.022f, 0.027f, 0.038f), new Vector3(0.016f, 0.006f, 0.016f));
                knob.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                ApplyRadioMaterial(knob, new Color(0.84f, 0.64f, 0.26f, 1f), Color.black, 0.72f);

                GameObject knob2 = CreateRadioPart(PrimitiveType.Cylinder, "RadioKnob2", radioGo.transform, new Vector3(0.042f, 0.027f, 0.038f), new Vector3(0.012f, 0.005f, 0.012f));
                knob2.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                ApplyRadioMaterial(knob2, new Color(0.84f, 0.64f, 0.26f, 1f), Color.black, 0.72f);

                GameObject antenna = CreateRadioPart(PrimitiveType.Cylinder, "RadioAntenna", radioGo.transform, new Vector3(-0.054f, 0.116f, -0.016f), new Vector3(0.004f, 0.046f, 0.004f));
                antenna.transform.localRotation = Quaternion.Euler(0f, 0f, 16f);
                ApplyRadioMaterial(antenna, new Color(0.80f, 0.83f, 0.88f, 1f), Color.black, 0.85f);

                var glowGo = new GameObject("RadioGlowLight") { hideFlags = HideFlags.HideAndDontSave };
                glowGo.transform.SetParent(radioGo.transform, false);
                // Placed above-forward of the radio (never point-blank on the faceplate) so the face stays crisp, never bleached!
                glowGo.transform.localPosition = new Vector3(0f, 0.14f, 0.18f);
                _radioAccentLight = glowGo.AddComponent<Light>();
                _radioAccentLight.type = LightType.Point;
                _radioAccentLight.color = new Color(0.42f, 0.84f, 0.96f, 1f);
                _radioAccentLight.range = 0.44f;
                _radioAccentLight.intensity = 0f;
                _radioAccentLight.shadows = LightShadows.None;
            }

            _deskRadioVisualRoot = radioGo;
            _ownedObjects.Add(radioGo);
        }

        private void BuildCurtainVeilPanels(StudioBackdropPreset preset, Vector3 curtainCenter)
        {
            if (preset == StudioBackdropPreset.NightBalcony || preset == StudioBackdropPreset.StudioStage) return;

            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) return;
            _curtainVeilMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            if (_curtainVeilMat.HasProperty("_Color")) _curtainVeilMat.SetColor("_Color", new Color(0.18f, 0.22f, 0.34f, 0.42f));
            if (_curtainVeilMat.HasProperty("_BaseColor")) _curtainVeilMat.SetColor("_BaseColor", new Color(0.18f, 0.22f, 0.34f, 0.42f));
            _curtainVeilMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            _ownedObjects.Add(_curtainVeilMat);

            float centerX;
            float yCenter;
            float zPlane;
            float halfW;
            float panelW;
            float panelH;
            if (preset == StudioBackdropPreset.CozyStudyDesk)
            {
                centerX = 0f; yCenter = 1.60f; zPlane = -2.08f; halfW = 0.62f; panelW = 1.24f; panelH = 1.64f;
            }
            else if (preset == StudioBackdropPreset.ModernLoft)
            {
                // Matches Loft_Window_Glass X=[-1.96..1.96], Y=[0.28..2.94], Z=-2.30
                centerX = 0f; yCenter = 1.61f; zPlane = -2.18f; halfW = 0.98f; panelW = 1.98f; panelH = 2.68f;
            }
            else if (preset == StudioBackdropPreset.CafeWindow)
            {
                // Matches Cafe_Window_Glass X=[-1.92..1.92], Y=[0.86..2.74], Z=-2.06
                centerX = 0f; yCenter = 1.80f; zPlane = -1.95f; halfW = 0.96f; panelW = 1.94f; panelH = 1.90f;
            }
            else
            {
                centerX = curtainCenter.x; yCenter = curtainCenter.y; zPlane = curtainCenter.z + 0.08f;
                halfW = 0.90f; panelW = 1.82f; panelH = 1.80f;
            }

            _curtainVeilLeft = CreateRadioPart(PrimitiveType.Quad, "InteractiveCurtainVeil_L", _runtimeInteractablesRoot.transform, new Vector3(centerX - halfW, yCenter, zPlane), new Vector3(panelW, panelH, 1f));
            _curtainVeilLeft.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            _curtainVeilLeft.GetComponent<MeshRenderer>().sharedMaterial = _curtainVeilMat;

            _curtainVeilRight = CreateRadioPart(PrimitiveType.Quad, "InteractiveCurtainVeil_R", _runtimeInteractablesRoot.transform, new Vector3(centerX + halfW, yCenter, zPlane), new Vector3(panelW, panelH, 1f));
            _curtainVeilRight.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            _curtainVeilRight.GetComponent<MeshRenderer>().sharedMaterial = _curtainVeilMat;

            _curtainCenterSeam = CreateRadioPart(PrimitiveType.Cube, "InteractiveCurtainCenterSeam", _runtimeInteractablesRoot.transform, new Vector3(centerX, yCenter, zPlane + 0.01f), new Vector3(0.032f, panelH, 0.012f));
            ApplyRadioMaterial(_curtainCenterSeam, new Color(0.07f, 0.09f, 0.16f, 1f), Color.black, 0.08f);

            _curtainVeilLeft.SetActive(false);
            _curtainVeilRight.SetActive(false);
            _curtainCenterSeam.SetActive(false);
        }

        private void ApplyDeskLampVisualState()
        {
            for (int i = 0; i < _boundLampLights.Count; i++)
            {
                Light l = _boundLampLights[i];
                if (l == null) continue;
                if (!_baselineLightIntensities.TryGetValue(l, out float baseInt))
                {
                    baseInt = Mathf.Max(0.8f, l.intensity);
                    _baselineLightIntensities[l] = baseInt;
                }
                l.enabled = _isDeskLampOn;
                l.intensity = _isDeskLampOn ? baseInt : 0f;
            }

            if (_boundEnvironmentDirector != null)
            {
                _boundEnvironmentDirector.IsDeskLampUserOff = !_isDeskLampOn;
                if (!_isOverlayHidden) _boundEnvironmentDirector.ApplyImmediate();
            }

            // Strictly use MaterialPropertyBlock per (MeshRenderer, MaterialIndex) — NEVER mutate project .mat assets!
            _lampMpb ??= new MaterialPropertyBlock();
            for (int i = 0; i < _boundLampRenderers.Count; i++)
            {
                LampRendererBinding b = _boundLampRenderers[i];
                if (b.Renderer == null) continue;
                b.Renderer.GetPropertyBlock(_lampMpb, b.MaterialIndex);
                if (!_isDeskLampOn)
                {
                    _lampMpb.SetColor(ShaderIdEmissionColor, Color.black);
                }
                else
                {
                    Color onEm = b.IsWarmShade
                        ? new Color(
                            Mathf.Max(b.BaselineEmission.r, 0.56f),
                            Mathf.Max(b.BaselineEmission.g, 0.34f),
                            Mathf.Max(b.BaselineEmission.b, 0.14f),
                            1f)
                        : (b.BaselineEmission.maxColorComponent > 0.05f ? b.BaselineEmission : new Color(0.95f, 0.72f, 0.36f, 1f));
                    _lampMpb.SetColor(ShaderIdEmissionColor, onEm);
                }
                b.Renderer.SetPropertyBlock(_lampMpb, b.MaterialIndex);
            }
        }

        private void ApplyCurtainVisualState()
        {
            if (_boundWindowShafts != null)
            {
                _boundWindowShafts.SetActive(_curtainState != WindowCurtainState.Closed);
            }
            if (_boundStageSheerCurtains != null)
            {
                _boundStageSheerCurtains.SetActive(_curtainState != WindowCurtainState.Open);
            }

            if (_curtainVeilLeft != null && _curtainVeilRight != null && _curtainVeilMat != null)
            {
                if (_curtainState == WindowCurtainState.Open)
                {
                    _curtainVeilLeft.SetActive(false);
                    _curtainVeilRight.SetActive(false);
                    if (_curtainCenterSeam != null) _curtainCenterSeam.SetActive(false);
                }
                else if (_curtainState == WindowCurtainState.Sheer)
                {
                    _curtainVeilLeft.SetActive(true);
                    _curtainVeilRight.SetActive(true);
                    if (_curtainCenterSeam != null) _curtainCenterSeam.SetActive(false);
                    Color sheerCol = new Color(0.84f, 0.90f, 0.98f, 0.34f);
                    if (_curtainVeilMat.HasProperty("_Color")) _curtainVeilMat.SetColor("_Color", sheerCol);
                    if (_curtainVeilMat.HasProperty("_BaseColor")) _curtainVeilMat.SetColor("_BaseColor", sheerCol);
                }
                else
                {
                    _curtainVeilLeft.SetActive(true);
                    _curtainVeilRight.SetActive(true);
                    if (_curtainCenterSeam != null) _curtainCenterSeam.SetActive(true);
                    Color closedCol = new Color(0.10f, 0.14f, 0.24f, 0.97f);
                    if (_curtainVeilMat.HasProperty("_Color")) _curtainVeilMat.SetColor("_Color", closedCol);
                    if (_curtainVeilMat.HasProperty("_BaseColor")) _curtainVeilMat.SetColor("_BaseColor", closedCol);
                }
            }

            // Reversible ambient light shift (Open = 1.0x, Sheer = 0.84x, Closed = 0.62x)
            float ambScale = CurrentAmbientScale;
            if (_boundWindowBounceLight != null && _baselineLightIntensities.TryGetValue(_boundWindowBounceLight, out float baseBounce))
            {
                float bounceMul = _curtainState == WindowCurtainState.Closed ? 0.15f : (_curtainState == WindowCurtainState.Sheer ? 0.65f : 1.0f);
                _boundWindowBounceLight.intensity = baseBounce * bounceMul;
            }

            if (_boundEnvironmentDirector != null)
            {
                _boundEnvironmentDirector.CurtainAmbientScale = ambScale;
                if (!_isOverlayHidden) _boundEnvironmentDirector.ApplyImmediate();
            }
            else if (!_isOverlayHidden)
            {
                if (!_hasSavedFallbackAmbient)
                {
                    _baselineAmbientSky = RenderSettings.ambientSkyColor;
                    _baselineAmbientEquator = RenderSettings.ambientEquatorColor;
                    _baselineAmbientGround = RenderSettings.ambientGroundColor;
                    _hasSavedFallbackAmbient = true;
                }
                RenderSettings.ambientSkyColor = _baselineAmbientSky * ambScale;
                RenderSettings.ambientEquatorColor = _baselineAmbientEquator * ambScale;
                RenderSettings.ambientGroundColor = _baselineAmbientGround * Mathf.Lerp(1f, ambScale, 0.55f);
            }
        }

        private void ApplyRadioVisualGlow(float intensity01)
        {
            float clamped = Mathf.Clamp01(intensity01);
            if (_radioDialGlowMat != null && _radioDialGlowMat.HasProperty(ShaderIdEmissionColor))
            {
                _radioDialGlowMat.SetColor(ShaderIdEmissionColor, new Color(0.14f, 0.68f, 0.90f, 1f) * (0.38f + clamped * 0.62f));
            }
            if (_radioSpeakerRingMat != null && _radioSpeakerRingMat.HasProperty(ShaderIdEmissionColor))
            {
                _radioSpeakerRingMat.SetColor(ShaderIdEmissionColor, new Color(0.76f, 0.36f, 0.58f, 1f) * (clamped * 0.44f));
            }
            if (_radioAccentLight != null)
            {
                _radioAccentLight.intensity = clamped * 0.07f;
            }
        }

        private void SyncOverlayVisibility()
        {
            if (_runtimeInteractablesRoot != null)
            {
                _runtimeInteractablesRoot.SetActive(!_isOverlayHidden && !_isModeHidden);
            }
        }

        private static Vector3 ResolveStageObjectPosition(
            StudioBackdropPreset preset,
            Transform stageTf,
            ClickableRoomObjectKind kind)
        {
            if (preset == StudioBackdropPreset.CozyStudyDesk)
            {
                if (stageTf != null)
                {
                    if (kind == ClickableRoomObjectKind.DeskLamp)
                    {
                        Transform t = StageBuilderUtilities.FindDescendantRecursive(stageTf, "Prop_DeskLamp");
                        if (t != null) return t.position + new Vector3(0f, 0.18f, 0f);
                    }
                    else if (kind == ClickableRoomObjectKind.Chair)
                    {
                        Transform t = StageBuilderUtilities.FindDescendantRecursive(stageTf, "Desk_Chair");
                        if (t != null) return t.position + new Vector3(0f, 0.68f, -0.26f);
                    }
                }
                return kind switch
                {
                    ClickableRoomObjectKind.DeskLamp => new Vector3(0.76f, 0.90f, 0.56f),
                    ClickableRoomObjectKind.WindowCurtains => new Vector3(0f, 1.66f, -2.06f),
                    ClickableRoomObjectKind.Radio => new Vector3(-0.32f, 0.712f, 0.47f),
                    ClickableRoomObjectKind.Chair => new Vector3(0f, 0.68f, -0.26f),
                    ClickableRoomObjectKind.BalconyRail => new Vector3(0f, 0.84f, -2.02f),
                    _ => Vector3.zero
                };
            }

            if (preset == StudioBackdropPreset.ModernLoft)
            {
                if (stageTf != null && kind == ClickableRoomObjectKind.DeskLamp)
                {
                    Transform t = StageBuilderUtilities.FindDescendantRecursive(stageTf, "ModernLoftFloorLampLight")
                               ?? StageBuilderUtilities.FindDescendantRecursive(stageTf, "LoftLampShade");
                    if (t != null) return t.position;
                }
                // Grounded to miyuki_modern_loft.glb AABBs: Lamp(+1.62,1.98,-1.08), Window(0,1.61,-2.20), Credenza(+1.25), Sofa(-1.12)
                return kind switch
                {
                    ClickableRoomObjectKind.DeskLamp => new Vector3(1.62f, 1.98f, -1.08f),
                    ClickableRoomObjectKind.WindowCurtains => new Vector3(0f, 1.61f, -2.20f),
                    ClickableRoomObjectKind.Radio => new Vector3(1.25f, 0.85f, -1.35f),
                    ClickableRoomObjectKind.Chair => new Vector3(-1.12f, 0.55f, -1.45f),
                    ClickableRoomObjectKind.BalconyRail => new Vector3(0f, 0.92f, -2.18f),
                    _ => Vector3.zero
                };
            }

            if (preset == StudioBackdropPreset.CafeWindow)
            {
                if (stageTf != null && kind == ClickableRoomObjectKind.DeskLamp)
                {
                    Transform t = StageBuilderUtilities.FindDescendantRecursive(stageTf, "CafePendantAmberLight")
                               ?? StageBuilderUtilities.FindDescendantRecursive(stageTf, "CafePendantAmberDome");
                    if (t != null) return t.position;
                }
                // Grounded to miyuki_cafe_window.glb AABBs: Pendant(0,2.15,-1.24), Window(0,1.80,-1.98), Bistro tables X=±1.15
                return kind switch
                {
                    ClickableRoomObjectKind.DeskLamp => new Vector3(0f, 2.15f, -1.24f),
                    ClickableRoomObjectKind.WindowCurtains => new Vector3(0f, 1.80f, -1.98f),
                    ClickableRoomObjectKind.Radio => new Vector3(-1.15f, 0.78f, -1.25f),
                    ClickableRoomObjectKind.Chair => new Vector3(0.76f, 0.52f, -1.28f),
                    ClickableRoomObjectKind.BalconyRail => new Vector3(0f, 0.92f, -1.96f),
                    _ => Vector3.zero
                };
            }

            if (preset == StudioBackdropPreset.NightBalcony)
            {
                if (stageTf != null && kind == ClickableRoomObjectKind.DeskLamp)
                {
                    Transform t = StageBuilderUtilities.FindDescendantRecursive(stageTf, "NightBalconyLanternLight")
                               ?? StageBuilderUtilities.FindDescendantRecursive(stageTf, "BalconyLanternBody");
                    if (t != null) return t.position;
                }
                // Grounded to miyuki_night_balcony.glb AABBs: Lantern(+2.15,0.30,-0.88), Bench(-2.20,0.55,-0.45), GlassRail(0,0.86,-2.32)
                return kind switch
                {
                    ClickableRoomObjectKind.DeskLamp => new Vector3(2.15f, 0.30f, -0.88f),
                    ClickableRoomObjectKind.WindowCurtains => new Vector3(0f, 2.15f, -2.14f),
                    ClickableRoomObjectKind.Radio => new Vector3(-2.12f, 0.52f, -0.55f),
                    ClickableRoomObjectKind.Chair => new Vector3(-2.20f, 0.55f, -0.45f),
                    ClickableRoomObjectKind.BalconyRail => new Vector3(0f, 0.86f, -2.32f),
                    _ => Vector3.zero
                };
            }

            return kind switch
            {
                ClickableRoomObjectKind.DeskLamp => new Vector3(-1.12f, 1.68f, -1.32f),
                ClickableRoomObjectKind.WindowCurtains => new Vector3(0f, 1.78f, -2.14f),
                ClickableRoomObjectKind.Radio => new Vector3(0.95f, 0.78f, -1.16f),
                ClickableRoomObjectKind.Chair => new Vector3(0.30f, 0.52f, -0.45f),
                ClickableRoomObjectKind.BalconyRail => new Vector3(0f, 0.92f, -2.06f),
                _ => Vector3.zero
            };
        }

        private void CollectLampRendererBindings(Transform root, bool includeWarmShadeFallback)
        {
            if (root == null) return;
            MeshRenderer[] mrs = root.GetComponentsInChildren<MeshRenderer>(true);
            LampRendererBinding? fallback = null;

            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                if (mr == null) continue;
                Material[] mats = mr.sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || !mat.HasProperty(ShaderIdEmissionColor)) continue;
                    string n = mat.name ?? string.Empty;
                    bool isWarmShade = n.IndexOf("WarmShade", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       n.IndexOf("LampShade", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isNamedLampGlow = isWarmShade ||
                                           n.IndexOf("LampGlow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           n.IndexOf("PendantGlow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           n.IndexOf("PendantAmber", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           n.IndexOf("LanternGlow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           n.IndexOf("LanternPaper", StringComparison.OrdinalIgnoreCase) >= 0;
                    Color baseEm = mat.GetColor(ShaderIdEmissionColor);
                    if (isNamedLampGlow)
                    {
                        _boundLampRenderers.Add(new LampRendererBinding(mr, m, baseEm, isWarmShade));
                    }
                    else if (includeWarmShadeFallback && !fallback.HasValue && baseEm.maxColorComponent > 0.05f)
                    {
                        fallback = new LampRendererBinding(mr, m, baseEm, isWarmShade: false);
                    }
                }
            }

            if (_boundLampRenderers.Count == 0 && fallback.HasValue)
            {
                _boundLampRenderers.Add(fallback.Value);
            }
        }

        private static GameObject CreateRadioPart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                else UnityEngine.Object.DestroyImmediate(col);
            }
            StageBuilderUtilities.ExcludeFromGpuResidentDrawer(go.GetComponent<MeshRenderer>());
            return go;
        }

        private Material ApplyRadioMaterial(GameObject go, Color baseCol, Color emissionCol, float smoothness)
        {
            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) return null;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (sh == null) return null;
            var mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseCol);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty(ShaderIdEmissionColor))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor(ShaderIdEmissionColor, emissionCol);
            }
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _ownedObjects.Add(mat);
            return mat;
        }

        private void RestoreBaselineLightsAndMaterials()
        {
            foreach (var kv in _baselineLightIntensities)
            {
                if (kv.Key != null)
                {
                    kv.Key.enabled = true;
                    kv.Key.intensity = kv.Value;
                }
            }
            _baselineLightIntensities.Clear();

            for (int i = 0; i < _boundLampRenderers.Count; i++)
            {
                LampRendererBinding b = _boundLampRenderers[i];
                if (b.Renderer != null)
                {
                    b.Renderer.SetPropertyBlock(null, b.MaterialIndex);
                }
            }
            _boundLampRenderers.Clear();
            _boundLampLights.Clear();
            _boundWindowBounceLight = null;

            if (_boundEnvironmentDirector != null)
            {
                _boundEnvironmentDirector.CurtainAmbientScale = 1f;
                _boundEnvironmentDirector.IsDeskLampUserOff = false;
            }
            if (_hasSavedFallbackAmbient)
            {
                RenderSettings.ambientSkyColor = _baselineAmbientSky;
                RenderSettings.ambientEquatorColor = _baselineAmbientEquator;
                RenderSettings.ambientGroundColor = _baselineAmbientGround;
                _hasSavedFallbackAmbient = false;
            }

            if (_boundWindowShafts != null) _boundWindowShafts.SetActive(true);
            if (_boundStageSheerCurtains != null) _boundStageSheerCurtains.SetActive(true);
        }

        private void ReleaseRuntimeObjects()
        {
            RestoreBaselineLightsAndMaterials();
            _markers.Clear();
            for (int i = _ownedObjects.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object obj = _ownedObjects[i];
                if (obj == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
                else UnityEngine.Object.DestroyImmediate(obj);
            }
            _ownedObjects.Clear();
            _runtimeInteractablesRoot = null;
            _deskRadioVisualRoot = null;
            _radioDialGlowMat = null;
            _radioSpeakerRingMat = null;
            _radioAccentLight = null;
            _curtainVeilLeft = null;
            _curtainVeilRight = null;
            _curtainCenterSeam = null;
            _curtainVeilMat = null;
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        public void Dispose()
        {
            ReleaseRuntimeObjects();
        }
    }
}
