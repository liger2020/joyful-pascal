using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Handable 3D props that can be offered to Shiba Miyuki with 2-bone IK reach-out,
    /// calibrated hand-socket attachment (&lt; 2 cm grip drift), and distinct use animations.
    /// </summary>
    public enum InteractivePropKind
    {
        None = 0,
        TeaCup = 1,
        Snack = 2,
        Plushie = 3,
        Notebook = 4,
        Umbrella = 5
    }

    /// <summary>
    /// Lifecycle phase of a handable 3D prop interaction.
    /// </summary>
    public enum InteractivePropPhase
    {
        Idle = 0,
        Approaching = 1,
        ReachOut = 2,
        AttachedUse = 3,
        Releasing = 4
    }

    /// <summary>
    /// Manages the 5 handable 3D props (<see cref="InteractivePropKind"/>: TeaCup, Snack,
    /// Plushie, Notebook, Umbrella) across CozyStudyDesk and multi-stage environments.
    /// Reuses existing desk teacup / Shiba plushie visual assets when present and generates
    /// sharp-facet unshared-vertex URP procedural meshes (strictly unit-length normals) for
    /// Snack, Plushie fallback, Notebook, and Umbrella.
    /// </summary>
    public sealed class MiyukiInteractivePropController : IDisposable
    {
        public const float MaxAllowedGripDriftMeters = 0.02f;
        public const float ReachTriggerDistanceMeters = 0.56f;
        public const float ApproachDurationSeconds = 0.24f;
        public const float ReachOutDurationSeconds = 0.28f;
        public const float ReleaseDurationSeconds = 0.32f;

        private readonly List<UnityEngine.Object> _ownedObjects = new List<UnityEngine.Object>(64);
        private readonly Dictionary<InteractivePropKind, GameObject> _propVisuals = new Dictionary<InteractivePropKind, GameObject>(5);
        private readonly Dictionary<InteractivePropKind, Mesh> _proceduralMeshes = new Dictionary<InteractivePropKind, Mesh>(5);

        private GameObject _propContainerRoot;
        private GameObject _starlightLanternAccentVisual;
        private bool _starlightLanternVariantEnabled;
        private GameObject _clonedDeskTeacupVisual;
        private GameObject _clonedDeskPlushieVisual;
        private GameObject _hiddenDeskOriginalProp;
        private bool _hiddenDeskOriginalWasActive;
        private Transform _umbrellaCanopyPivot;
        private Transform _notebookLeftPagePivot;
        private Transform _notebookRightPagePivot;

        private InteractivePropKind _activeProp = InteractivePropKind.None;
        private InteractivePropPhase _phase = InteractivePropPhase.Idle;
        private bool _isDraggedByUser;
        private bool _isPausedForActivity;
        private bool _wasDrivingLookAt;
        private float _phaseElapsed;
        private float _useElapsed;
        private float _autoReleaseAfterUseSec;
        private float _ikWeight;
        private float _umbrellaOpen01;

        private Vector3 _approachStartWorld;
        private Vector3 _approachTargetWorld;
        private Vector3 _currentPropWorldPos;
        private Quaternion _currentPropWorldRot = Quaternion.identity;
        private Vector3 _expectedSocketWorldPos;
        private float _lastMeasuredGripDriftMeters;
        private Vector3 _activeHeadAdditiveEulerDeg;
        private TactileFacialOverlay _currentFacialOverlay;
        private bool _hasEmittedHandOff;

        private Transform _cachedRightHand;
        private Transform _cachedLeftHand;
        private MiyukiBackdropController _lastBackdrop;

        public event Action<InteractivePropKind, InteractivePropPhase> OnPropPhaseChanged;
        public event Action<InteractivePropKind> OnPropHandedOff;
        public event Action<MiyukiFoleyKind, float> OnFoleyRequested;

        public InteractivePropKind ActiveProp => _activeProp;
        public InteractivePropPhase CurrentPhase => _phase;
        public bool IsActive => _activeProp != InteractivePropKind.None && _phase != InteractivePropPhase.Idle && !_isPausedForActivity;
        public bool IsHoldingProp => _activeProp != InteractivePropKind.None && _phase == InteractivePropPhase.AttachedUse && !_isPausedForActivity;
        public bool IsPropVisualVisible => _propContainerRoot != null && _propContainerRoot.activeSelf;
        public float CurrentIkWeight => _ikWeight;
        public float UmbrellaOpenProgress01 => _umbrellaOpen01;
        public Vector3 CurrentPropWorldPosition => _currentPropWorldPos;
        public Vector3 ExpectedSocketWorldPosition => _expectedSocketWorldPos;
        public float LastMeasuredGripDriftMeters => _lastMeasuredGripDriftMeters;
        public Vector3 ActiveHeadAdditiveEulerDeg => _activeHeadAdditiveEulerDeg;
        public TactileFacialOverlay CurrentFacialOverlay => _currentFacialOverlay;
        public bool StarlightLanternVariantEnabled => _starlightLanternVariantEnabled;

        /// <summary>
        /// Toggles the additive Lv.2 Bond reward visual (Starlight Lantern golden glow charm)
        /// on held interactive props without restricting any of the 5 base Level-1 props.
        /// </summary>
        public void SetStarlightLanternVariantEnabled(bool enabled)
        {
            _starlightLanternVariantEnabled = enabled;
            SyncActivePropVisualVisibility();
        }

        public static InteractivePropKind ParsePropKind(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return InteractivePropKind.None;
            string n = raw.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            return n switch
            {
                "teacup" or "tea" or "cup" => InteractivePropKind.TeaCup,
                "snack" or "cookie" or "biscuit" or "pastry" or "taiyaki" => InteractivePropKind.Snack,
                "plushie" or "plush" or "shiba" or "shibaplushie" => InteractivePropKind.Plushie,
                "notebook" or "book" or "diary" => InteractivePropKind.Notebook,
                "umbrella" or "umb" or "parasol" => InteractivePropKind.Umbrella,
                _ => InteractivePropKind.None
            };
        }

        public static string ToDisplayName(InteractivePropKind kind) => kind switch
        {
            InteractivePropKind.TeaCup => "Tea",
            InteractivePropKind.Snack => "Snack",
            InteractivePropKind.Plushie => "Plush",
            InteractivePropKind.Notebook => "Book",
            InteractivePropKind.Umbrella => "Umbrella",
            _ => "None"
        };

        /// <summary>
        /// Starts a one-click prop hand-off where the prop smoothly approaches Miyuki,
        /// triggers 2-bone IK ReachOut, attaches cleanly to her hand socket, and enters its themed use pose.
        /// </summary>
        public bool BeginPropHandOff(
            InteractivePropKind kind,
            Transform rootTf,
            bool isSeatedMode,
            bool isBlockedByActivity = false,
            MiyukiIkController ikController = null,
            MiyukiBackdropController backdropController = null,
            float autoReleaseAfterUseSec = 0f)
        {
            if (kind == InteractivePropKind.None)
            {
                ReleaseToRest(ikController);
                return false;
            }
            if (isBlockedByActivity)
            {
                NotifyBlockedByActivity(ikController);
                return false;
            }

            Vector3 startLocal = isSeatedMode
                ? new Vector3(0.24f, 1.02f, 0.62f)
                : new Vector3(0.26f, 1.28f, 0.68f);
            Vector3 startWorld = rootTf != null ? rootTf.TransformPoint(startLocal) : startLocal;

            bool started = PickUpProp(kind, startWorld, rootTf, isSeatedMode, isBlockedByActivity, ikController, backdropController);
            if (started)
            {
                _isDraggedByUser = false;
                _autoReleaseAfterUseSec = Mathf.Max(0f, autoReleaseAfterUseSec);
            }
            return started;
        }

        /// <summary>
        /// Picks up a handable prop for user dragging toward Miyuki (or initial hand-off approach).
        /// </summary>
        public bool PickUpProp(
            InteractivePropKind kind,
            Vector3 startWorldPos,
            Transform rootTf,
            bool isSeatedMode,
            bool isBlockedByActivity = false,
            MiyukiIkController ikController = null,
            MiyukiBackdropController backdropController = null)
        {
            if (kind == InteractivePropKind.None)
            {
                ReleaseToRest(ikController);
                return false;
            }
            if (isBlockedByActivity)
            {
                NotifyBlockedByActivity(ikController);
                return false;
            }

            RestoreHiddenDeskOriginal();
            _isPausedForActivity = false;
            _lastBackdrop = backdropController;
            _activeProp = kind;
            _isDraggedByUser = true;
            _autoReleaseAfterUseSec = 0f;
            _hasEmittedHandOff = false;
            _phaseElapsed = 0f;
            _useElapsed = 0f;
            _umbrellaOpen01 = 0f;
            _lastMeasuredGripDriftMeters = 0f;

            Vector3 safeStart = IsFinite(startWorldPos)
                ? startWorldPos
                : (rootTf != null ? rootTf.TransformPoint(new Vector3(0.22f, isSeatedMode ? 1.02f : 1.28f, 0.60f)) : new Vector3(0.22f, 1.15f, 0.60f));

            _approachStartWorld = safeStart;
            _currentPropWorldPos = safeStart;
            _expectedSocketWorldPos = safeStart;
            _approachTargetWorld = ComputeDefaultReachPointWorld(kind, rootTf, isSeatedMode);
            _currentPropWorldRot = rootTf != null ? rootTf.rotation : Quaternion.identity;

            EnsureVisualForProp(kind, backdropController);
            HideMatchingDeskOriginalIfApplicable(kind, backdropController);
            SyncActivePropVisualVisibility();
            ApplyPropWorldTransform(_currentPropWorldPos, _currentPropWorldRot);

            SetPhase(InteractivePropPhase.Approaching);
            return true;
        }

        /// <summary>
        /// Updates the world position of a user-dragged prop; once dragged inside Miyuki's reachable
        /// envelope, automatically advances to ReachOut and hand-socket attachment.
        /// </summary>
        public void UpdateDraggedPropPosition(Vector3 worldPos, Transform rootTf, bool isSeatedMode)
        {
            if (_activeProp == InteractivePropKind.None || _isPausedForActivity || !IsFinite(worldPos)) return;
            if (_phase != InteractivePropPhase.Approaching && _phase != InteractivePropPhase.ReachOut) return;

            _isDraggedByUser = true;
            _currentPropWorldPos = worldPos;
            _approachTargetWorld = worldPos;

            Vector3 chestRef = rootTf != null
                ? rootTf.TransformPoint(new Vector3(0f, isSeatedMode ? 0.96f : 1.24f, 0.14f))
                : new Vector3(0f, 1.18f, 0.14f);
            float dist = Vector3.Distance(worldPos, chestRef);
            if (_phase == InteractivePropPhase.Approaching && dist <= ReachTriggerDistanceMeters)
            {
                SetPhase(InteractivePropPhase.ReachOut);
            }
            ApplyPropWorldTransform(_currentPropWorldPos, _currentPropWorldRot);
        }

        /// <summary>
        /// Immediately snaps the active prop into Miyuki's calibrated hand socket and enters AttachedUse.
        /// </summary>
        public bool AttachToHandSocket(
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isSeatedMode = false)
        {
            if (_activeProp == InteractivePropKind.None || _isPausedForActivity) return false;
            _isDraggedByUser = false;
            _ikWeight = 1f;
            if (_activeProp == InteractivePropKind.Umbrella)
            {
                _umbrellaOpen01 = 1f;
            }
            SetPhase(InteractivePropPhase.AttachedUse);
            EmitHandOffIfNeeded();
            StepPropPoseAndArmIk(0.016f, rootTf, null, poseCompositor, animator, vrmInstance, isSeatedMode, isAsmrHeadRest: false, isBlockedByActivity: false);
            return true;
        }

        /// <summary>
        /// Releases any active prop back to rest, restoring borrowed desk originals and blending IK cleanly to zero.
        /// </summary>
        public void ReleaseToRest(MiyukiIkController ikController = null, bool immediate = false)
        {
            RestoreHiddenDeskOriginal();
            _isDraggedByUser = false;
            _hasEmittedHandOff = false;
            _currentFacialOverlay = default;
            _activeHeadAdditiveEulerDeg = Vector3.zero;
            _lastMeasuredGripDriftMeters = 0f;

            if (_wasDrivingLookAt)
            {
                _wasDrivingLookAt = false;
                ikController?.SetLookAtPosition(_currentPropWorldPos, false);
            }

            if (immediate || _activeProp == InteractivePropKind.None || _ikWeight <= 0.01f)
            {
                _activeProp = InteractivePropKind.None;
                _ikWeight = 0f;
                _umbrellaOpen01 = 0f;
                _phaseElapsed = 0f;
                _useElapsed = 0f;
                if (_propContainerRoot != null) _propContainerRoot.SetActive(false);
                SetPhase(InteractivePropPhase.Idle);
                return;
            }

            if (_propContainerRoot != null) _propContainerRoot.SetActive(false);
            SetPhase(InteractivePropPhase.Releasing);
        }

        /// <summary>
        /// Immediately cancels and hides any active prop when entering Dance, GroupDance,
        /// LivePoseOverride, or Option 1 Visible-Hands ASMR (<see cref="MiyukiActivityState.AsmrHeadRest"/>).
        /// </summary>
        public void NotifyBlockedByActivity(MiyukiIkController ikController = null)
        {
            _isPausedForActivity = true;
            ReleaseToRest(ikController, immediate: true);
        }

        /// <summary>
        /// Measures exact Euclidean drift (meters) between the active held prop anchor and Miyuki's
        /// calibrated hand socket. Strictly &lt; 0.02 m when attached.
        /// </summary>
        public float MeasureGripDriftMeters()
        {
            if (_activeProp == InteractivePropKind.None || _phase != InteractivePropPhase.AttachedUse)
            {
                return 0f;
            }
            if (_propContainerRoot == null)
            {
                return _lastMeasuredGripDriftMeters;
            }
            _lastMeasuredGripDriftMeters = Vector3.Distance(_propContainerRoot.transform.position, _expectedSocketWorldPos);
            return _lastMeasuredGripDriftMeters;
        }

        /// <summary>
        /// Returns the procedural Mesh generated for a prop kind (for EditMode normal &amp; geometry QA).
        /// </summary>
        public Mesh GetProceduralPropMesh(InteractivePropKind kind)
        {
            if (_proceduralMeshes.TryGetValue(kind, out Mesh existing) && existing != null)
            {
                return existing;
            }
            Mesh created = kind switch
            {
                InteractivePropKind.TeaCup => BuildProceduralTeacupMesh(),
                InteractivePropKind.Snack => BuildSnackPastryMesh(),
                InteractivePropKind.Plushie => BuildProceduralPlushieHeadMesh(),
                InteractivePropKind.Notebook => BuildOpenNotebookPagesMesh(),
                InteractivePropKind.Umbrella => BuildUmbrellaCanopyMesh(),
                _ => null
            };
            if (created != null)
            {
                _proceduralMeshes[kind] = created;
                _ownedObjects.Add(created);
            }
            return created;
        }

        /// <summary>
        /// Pre-LookAt tick: advances approach flight and feeds the incoming/held prop target into Look-At.
        /// </summary>
        public void StepPropLookAt(
            float dt,
            Transform rootTf,
            MiyukiIkController ikController,
            bool isSeatedMode,
            bool isBlockedByActivity)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (isBlockedByActivity)
            {
                if (_activeProp != InteractivePropKind.None || _wasDrivingLookAt)
                {
                    NotifyBlockedByActivity(ikController);
                }
                return;
            }

            _isPausedForActivity = false;
            if (_activeProp == InteractivePropKind.None || _phase == InteractivePropPhase.Idle)
            {
                if (_wasDrivingLookAt && ikController != null)
                {
                    _wasDrivingLookAt = false;
                    ikController.SetLookAtPosition(_currentPropWorldPos, false);
                }
                return;
            }

            if (_phase == InteractivePropPhase.Approaching)
            {
                _phaseElapsed += safeDt;
                if (!_isDraggedByUser)
                {
                    _approachTargetWorld = ComputeDefaultReachPointWorld(_activeProp, rootTf, isSeatedMode);
                    float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_phaseElapsed / ApproachDurationSeconds));
                    _currentPropWorldPos = Vector3.Lerp(_approachStartWorld, _approachTargetWorld, u);
                    if (_phaseElapsed >= ApproachDurationSeconds)
                    {
                        SetPhase(InteractivePropPhase.ReachOut);
                    }
                }
                if (ikController != null)
                {
                    ikController.SetLookAtPosition(_currentPropWorldPos, true);
                    _wasDrivingLookAt = true;
                }
            }
            else if (_phase == InteractivePropPhase.ReachOut)
            {
                _phaseElapsed += safeDt;
                if (!_isDraggedByUser)
                {
                    _approachTargetWorld = ComputeDefaultReachPointWorld(_activeProp, rootTf, isSeatedMode);
                    _currentPropWorldPos = Vector3.Lerp(_currentPropWorldPos, _approachTargetWorld, 1f - Mathf.Exp(-14f * safeDt));
                }
                if (ikController != null)
                {
                    ikController.SetLookAtPosition(_currentPropWorldPos, true);
                    _wasDrivingLookAt = true;
                }
            }
            else if (_phase == InteractivePropPhase.AttachedUse)
            {
                if (_activeProp == InteractivePropKind.Notebook && ikController != null)
                {
                    ikController.SetLookAtPosition(_currentPropWorldPos, true);
                    _wasDrivingLookAt = true;
                }
                else if (_wasDrivingLookAt && ikController != null)
                {
                    _wasDrivingLookAt = false;
                    ikController.SetLookAtPosition(_currentPropWorldPos, false);
                }
            }
        }

        /// <summary>
        /// Post-LookAt skeletal IK &amp; prop socket update: drives 2-bone arm IK (reusing
        /// bone-derived rest palm basis + forearm twist distribution so wrists never twist),
        /// attaches the prop cleanly to the hand socket, and applies distinct use motions &amp; facial overlays.
        /// </summary>
        public void StepPropPoseAndArmIk(
            float dt,
            Transform rootTf,
            MiyukiIkController ikController,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isSeatedMode,
            bool isAsmrHeadRest,
            bool isBlockedByActivity)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (isBlockedByActivity || isAsmrHeadRest)
            {
                if (_activeProp != InteractivePropKind.None || _ikWeight > 0f)
                {
                    NotifyBlockedByActivity(ikController);
                }
                return;
            }

            if (_phase == InteractivePropPhase.Idle || _activeProp == InteractivePropKind.None)
            {
                _ikWeight = 0f;
                _activeHeadAdditiveEulerDeg = Vector3.zero;
                _currentFacialOverlay = default;
                return;
            }

            if (_phase == InteractivePropPhase.Releasing)
            {
                _phaseElapsed += safeDt;
                _ikWeight = Mathf.MoveTowards(_ikWeight, 0f, safeDt / ReleaseDurationSeconds);
                if (_ikWeight <= 0.005f || _phaseElapsed >= ReleaseDurationSeconds)
                {
                    _activeProp = InteractivePropKind.None;
                    _ikWeight = 0f;
                    _umbrellaOpen01 = 0f;
                    SetPhase(InteractivePropPhase.Idle);
                }
                _activeHeadAdditiveEulerDeg = Vector3.zero;
                _currentFacialOverlay = default;
                return;
            }

            Transform lUpper = ResolveBone(HumanBodyBones.LeftUpperArm, poseCompositor, animator, vrmInstance);
            Transform lLower = ResolveBone(HumanBodyBones.LeftLowerArm, poseCompositor, animator, vrmInstance);
            Transform lHand = ResolveBone(HumanBodyBones.LeftHand, poseCompositor, animator, vrmInstance);
            Transform rUpper = ResolveBone(HumanBodyBones.RightUpperArm, poseCompositor, animator, vrmInstance);
            Transform rLower = ResolveBone(HumanBodyBones.RightLowerArm, poseCompositor, animator, vrmInstance);
            Transform rHand = ResolveBone(HumanBodyBones.RightHand, poseCompositor, animator, vrmInstance);
            Transform chest = ResolveBone(HumanBodyBones.UpperChest, poseCompositor, animator, vrmInstance)
                           ?? ResolveBone(HumanBodyBones.Chest, poseCompositor, animator, vrmInstance);
            Transform head = poseCompositor?.HeadBone ?? ResolveBone(HumanBodyBones.Head, poseCompositor, animator, vrmInstance);

            _cachedLeftHand = lHand;
            _cachedRightHand = rHand;

            Vector3 charForward = rootTf != null ? rootTf.forward : Vector3.forward;
            Vector3 charUp = rootTf != null ? rootTf.up : Vector3.up;
            Vector3 charRight = ResolveAnatomicalRightDir(rootTf, lUpper, rUpper);

            // Advance IK weight smoothly
            float goalWeight = _phase == InteractivePropPhase.Approaching ? 0.35f : 1.0f;
            float blendRate = _phase == InteractivePropPhase.AttachedUse ? 15f : 11f;
            _ikWeight = Mathf.Lerp(_ikWeight, goalWeight, 1f - Mathf.Exp(-blendRate * safeDt));
            if (_phase == InteractivePropPhase.AttachedUse && _ikWeight > 0.96f) _ikWeight = 1f;

            if (_phase == InteractivePropPhase.Approaching || _phase == InteractivePropPhase.ReachOut)
            {
                // Reach out toward the incoming prop with right hand (and left hand for 2-handed props)
                bool twoHanded = _activeProp == InteractivePropKind.Plushie || _activeProp == InteractivePropKind.Notebook;
                if (rUpper != null && rLower != null && rHand != null)
                {
                    Vector3 reachGoal = ClampToArmEnvelope(rUpper, rLower, rHand, _currentPropWorldPos + charRight * (twoHanded ? 0.06f : 0f), isSeatedMode);
                    Vector3 elbowPole = 0.5f * (rUpper.position + reachGoal) + charRight * 0.28f - charUp * 0.24f - charForward * 0.10f;
                    Quaternion handRot = ComputeAnatomicalHandWorldRot(
                        rootTf, rHand, poseCompositor, animator, vrmInstance, isLeft: false,
                        desiredFingersChar: new Vector3(0f, 0.32f, 0.94f),
                        desiredPalmChar: new Vector3(-0.78f, 0.50f, 0.36f));
                    MiyukiIkController.SolveTwoBoneArmIkWorld(rUpper, rLower, rHand, reachGoal, elbowPole, handRot, _ikWeight);
                    MiyukiTactilePlayController.DistributeForearmTwist(rLower, rHand, poseCompositor, _ikWeight);
                    MiyukiTactilePlayController.RelaxFingersForOpenPalm(poseCompositor, animator, vrmInstance, isLeft: false, _ikWeight * 0.70f);
                }
                if (twoHanded && lUpper != null && lLower != null && lHand != null)
                {
                    Vector3 reachGoalL = ClampToArmEnvelope(lUpper, lLower, lHand, _currentPropWorldPos - charRight * 0.06f, isSeatedMode);
                    Vector3 elbowPoleL = 0.5f * (lUpper.position + reachGoalL) - charRight * 0.28f - charUp * 0.24f - charForward * 0.10f;
                    Quaternion handRotL = ComputeAnatomicalHandWorldRot(
                        rootTf, lHand, poseCompositor, animator, vrmInstance, isLeft: true,
                        desiredFingersChar: new Vector3(0f, 0.32f, 0.94f),
                        desiredPalmChar: new Vector3(0.78f, 0.50f, 0.36f));
                    MiyukiIkController.SolveTwoBoneArmIkWorld(lUpper, lLower, lHand, reachGoalL, elbowPoleL, handRotL, _ikWeight);
                    MiyukiTactilePlayController.DistributeForearmTwist(lLower, lHand, poseCompositor, _ikWeight);
                    MiyukiTactilePlayController.RelaxFingersForOpenPalm(poseCompositor, animator, vrmInstance, isLeft: true, _ikWeight * 0.70f);
                }

                if (_activeProp == InteractivePropKind.Umbrella)
                {
                    _umbrellaOpen01 = Mathf.Lerp(_umbrellaOpen01, 0.25f, 1f - Mathf.Exp(-8f * safeDt));
                    UpdateUmbrellaCanopyScale();
                }

                ApplyPropWorldTransform(_currentPropWorldPos, _currentPropWorldRot);
                _currentFacialOverlay = new TactileFacialOverlay(0.22f * _ikWeight, 0f, 0.44f * _ikWeight, 0f, 0.20f * _ikWeight);

                if (_phase == InteractivePropPhase.ReachOut)
                {
                    float handDist = rHand != null ? Vector3.Distance(rHand.position, _currentPropWorldPos) : 0f;
                    if (_phaseElapsed >= ReachOutDurationSeconds || (!_isDraggedByUser && handDist <= 0.08f))
                    {
                        _isDraggedByUser = false;
                        _ikWeight = 1f;
                        SetPhase(InteractivePropPhase.AttachedUse);
                        EmitHandOffIfNeeded();
                    }
                }
                if (_phase != InteractivePropPhase.AttachedUse)
                {
                    return;
                }
            }

            // Phase == AttachedUse: execute distinct charming use pose, calibrated socket attachment, and micro-expressions
            _useElapsed += safeDt;
            Vector3 headAdditive = Vector3.zero;
            float blush = 0.32f;
            float catSmile = 0.62f;
            float happyBoost = 0.42f;

            Vector3 chestAnchor = chest != null
                ? chest.position
                : (rootTf != null ? rootTf.TransformPoint(new Vector3(0f, isSeatedMode ? 0.96f : 1.24f, 0.02f)) : new Vector3(0f, 1.18f, 0.02f));
            Vector3 headAnchor = head != null
                ? head.position
                : chestAnchor + charUp * 0.22f;

            switch (_activeProp)
            {
                case InteractivePropKind.TeaCup:
                    SolveTeaCupSipPose(
                        safeDt, rootTf, poseCompositor, animator, vrmInstance, isSeatedMode,
                        rUpper, rLower, rHand, headAnchor, charRight, charUp, charForward,
                        out headAdditive, out blush, out catSmile, out happyBoost);
                    break;

                case InteractivePropKind.Snack:
                    SolveSnackNibblePose(
                        safeDt, rootTf, poseCompositor, animator, vrmInstance, isSeatedMode,
                        rUpper, rLower, rHand, headAnchor, charRight, charUp, charForward,
                        out headAdditive, out blush, out catSmile, out happyBoost);
                    break;

                case InteractivePropKind.Plushie:
                    SolvePlushieTwoHandedHugPose(
                        safeDt, rootTf, poseCompositor, animator, vrmInstance, isSeatedMode,
                        lUpper, lLower, lHand, rUpper, rLower, rHand, chestAnchor, charRight, charUp, charForward,
                        out headAdditive, out blush, out catSmile, out happyBoost);
                    break;

                case InteractivePropKind.Notebook:
                    SolveNotebookOpenReadPose(
                        safeDt, rootTf, poseCompositor, animator, vrmInstance, isSeatedMode,
                        lUpper, lLower, lHand, rUpper, rLower, rHand, chestAnchor, charRight, charUp, charForward,
                        out headAdditive, out blush, out catSmile, out happyBoost);
                    break;

                case InteractivePropKind.Umbrella:
                    SolveUmbrellaOpenOverheadPose(
                        safeDt, rootTf, poseCompositor, animator, vrmInstance, isSeatedMode,
                        rUpper, rLower, rHand, headAnchor, charRight, charUp, charForward,
                        out headAdditive, out blush, out catSmile, out happyBoost);
                    break;
            }

            _activeHeadAdditiveEulerDeg = headAdditive;
            if (rootTf != null && poseCompositor != null && headAdditive.sqrMagnitude > 1e-4f)
            {
                if (poseCompositor.NeckBone != null)
                {
                    poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.NeckBone, headAdditive.x * 0.35f, headAdditive.y * 0.35f, headAdditive.z * 0.35f);
                }
                if (poseCompositor.HeadBone != null)
                {
                    poseCompositor.ApplyCharacterSpaceDeltaOnCurrentPose(rootTf, poseCompositor.HeadBone, headAdditive.x, headAdditive.y, headAdditive.z);
                }
            }

            _currentFacialOverlay = new TactileFacialOverlay(blush, 0f, catSmile, 0f, happyBoost);
            _lastMeasuredGripDriftMeters = MeasureGripDriftMeters();

            if (_autoReleaseAfterUseSec > 0.01f && _useElapsed >= _autoReleaseAfterUseSec)
            {
                ReleaseToRest(ikController, immediate: false);
            }
        }

        // ---------------------------------------------------------------------
        // Distinct Anatomically-Clean Use Poses (Zero Wrist Twist / Zero Clip)
        // ---------------------------------------------------------------------

        private void SolveTeaCupSipPose(
            float dt, Transform rootTf, MiyukiAvatarPoseCompositor poseCompositor, Animator animator, Vrm10Instance vrmInstance,
            bool isSeatedMode, Transform rUpper, Transform rLower, Transform rHand,
            Vector3 headAnchor, Vector3 charRight, Vector3 charUp, Vector3 charForward,
            out Vector3 headAdditive, out float blush, out float catSmile, out float happyBoost)
        {
            float sipCycle = 0.5f + 0.5f * Mathf.Sin(_useElapsed * 1.85f);
            Vector3 desiredHandPos = headAnchor
                + charRight * 0.098f
                - charUp * Mathf.Lerp(0.165f, 0.115f, sipCycle)
                + charForward * Mathf.Lerp(0.245f, 0.205f, sipCycle);

            if (rUpper != null && rLower != null && rHand != null)
            {
                Vector3 goal = ClampToArmEnvelope(rUpper, rLower, rHand, desiredHandPos, isSeatedMode);
                Vector3 elbowPole = 0.5f * (rUpper.position + goal) + charRight * 0.28f - charUp * 0.25f - charForward * 0.06f;
                Quaternion handRot = ComputeAnatomicalHandWorldRot(
                    rootTf, rHand, poseCompositor, animator, vrmInstance, isLeft: false,
                    desiredFingersChar: new Vector3(-0.42f, 0.08f, 0.90f),
                    desiredPalmChar: new Vector3(-0.90f, 0.10f, -0.42f));

                MiyukiIkController.SolveTwoBoneArmIkWorld(rUpper, rLower, rHand, goal, elbowPole, handRot, _ikWeight);
                MiyukiTactilePlayController.DistributeForearmTwist(rLower, rHand, poseCompositor, _ikWeight);
                ApplyAnatomicalFingerCurl(poseCompositor, animator, vrmInstance, isLeft: false, curlDeg: 46f * _ikWeight, thumbCurlDeg: 0f);

                // Calibrated right-hand palm grip socket cradling the cup outside wall & handle (zero finger/thumb clip into tea)
                Vector3 socketPos = ComputeHandPalmWorldPos(
                    rHand, rootTf, poseCompositor, animator, vrmInstance, isLeft: false,
                    alongFingersMeters: 0.038f, alongPalmMeters: 0.052f) + charUp * 0.016f;
                float sipTilt = Mathf.Lerp(0f, 10f, sipCycle);
                Quaternion socketRot = (rootTf != null ? rootTf.rotation : Quaternion.identity) * Quaternion.Euler(sipTilt, 14f, 0f);
                AttachPropExactlyToSocket(socketPos, socketRot);
            }

            headAdditive = new Vector3(4.5f * sipCycle, 2.0f, -3.5f * sipCycle);
            blush = 0.42f + 0.18f * sipCycle;
            catSmile = 0.68f;
            happyBoost = 0.45f;
        }

        private void SolveSnackNibblePose(
            float dt, Transform rootTf, MiyukiAvatarPoseCompositor poseCompositor, Animator animator, Vrm10Instance vrmInstance,
            bool isSeatedMode, Transform rUpper, Transform rLower, Transform rHand,
            Vector3 headAnchor, Vector3 charRight, Vector3 charUp, Vector3 charForward,
            out Vector3 headAdditive, out float blush, out float catSmile, out float happyBoost)
        {
            float nibbleWave = 0.5f + 0.5f * Mathf.Sin(_useElapsed * 3.6f);
            float happyBob = Mathf.Sin(_useElapsed * 5.2f) * 2.0f;
            Vector3 desiredHandPos = headAnchor
                + charRight * 0.078f
                - charUp * Mathf.Lerp(0.185f, 0.148f, nibbleWave)
                + charForward * Mathf.Lerp(0.255f, 0.220f, nibbleWave);

            if (rUpper != null && rLower != null && rHand != null)
            {
                Vector3 goal = ClampToArmEnvelope(rUpper, rLower, rHand, desiredHandPos, isSeatedMode);
                Vector3 elbowPole = 0.5f * (rUpper.position + goal) + charRight * 0.28f - charUp * 0.24f - charForward * 0.08f;
                Quaternion handRot = ComputeAnatomicalHandWorldRot(
                    rootTf, rHand, poseCompositor, animator, vrmInstance, isLeft: false,
                    desiredFingersChar: new Vector3(-0.24f, 0.12f, 0.96f),
                    desiredPalmChar: new Vector3(-0.28f, 0.94f, -0.18f));

                MiyukiIkController.SolveTwoBoneArmIkWorld(rUpper, rLower, rHand, goal, elbowPole, handRot, _ikWeight);
                MiyukiTactilePlayController.DistributeForearmTwist(rLower, rHand, poseCompositor, _ikWeight);
                ApplyAnatomicalFingerCurl(poseCompositor, animator, vrmInstance, isLeft: false, curlDeg: 18f * _ikWeight, thumbCurlDeg: 12f * _ikWeight);

                // Folded parchment napkin rests cleanly ON TOP of Miyuki's cupped palm (zero fingers piercing biscuit)
                Vector3 socketPos = ComputeHandPalmWorldPos(
                    rHand, rootTf, poseCompositor, animator, vrmInstance, isLeft: false,
                    alongFingersMeters: 0.048f, alongPalmMeters: 0.044f);
                Quaternion socketRot = (rootTf != null ? rootTf.rotation : Quaternion.identity) * Quaternion.Euler(-8f + nibbleWave * 6f, -14f, 4f);
                AttachPropExactlyToSocket(socketPos, socketRot);
            }

            headAdditive = new Vector3(4.5f + happyBob, 3.0f, -4.0f);
            blush = 0.54f;
            catSmile = 0.78f;
            happyBoost = 0.68f;
        }

        private void SolvePlushieTwoHandedHugPose(
            float dt, Transform rootTf, MiyukiAvatarPoseCompositor poseCompositor, Animator animator, Vrm10Instance vrmInstance,
            bool isSeatedMode,
            Transform lUpper, Transform lLower, Transform lHand,
            Transform rUpper, Transform rLower, Transform rHand,
            Vector3 chestAnchor, Vector3 charRight, Vector3 charUp, Vector3 charForward,
            out Vector3 headAdditive, out float blush, out float catSmile, out float happyBoost)
        {
            // Gentle cozy hug rock
            float sway = Mathf.Sin(_useElapsed * 2.1f);
            // Positioned cleanly in front of Miyuki's chest (zero blazer/chest clipping!)
            Vector3 plushCenter = chestAnchor
                + charForward * 0.230f
                - charUp * (isSeatedMode ? 0.056f : 0.066f)
                + charRight * (sway * 0.012f);

            if (rUpper != null && rLower != null && rHand != null)
            {
                Vector3 rightHugTarget = plushCenter + charRight * 0.098f + charForward * 0.014f - charUp * 0.022f;
                Vector3 goalR = ClampToArmEnvelope(rUpper, rLower, rHand, rightHugTarget, isSeatedMode);
                Vector3 elbowPoleR = 0.5f * (rUpper.position + goalR) + charRight * 0.30f - charUp * 0.24f - charForward * 0.06f;
                Quaternion handRotR = ComputeAnatomicalHandWorldRot(
                    rootTf, rHand, poseCompositor, animator, vrmInstance, isLeft: false,
                    desiredFingersChar: new Vector3(-0.56f, 0.06f, 0.82f),
                    desiredPalmChar: new Vector3(-0.82f, 0.08f, -0.56f));

                MiyukiIkController.SolveTwoBoneArmIkWorld(rUpper, rLower, rHand, goalR, elbowPoleR, handRotR, _ikWeight);
                MiyukiTactilePlayController.DistributeForearmTwist(rLower, rHand, poseCompositor, _ikWeight);
                ApplyAnatomicalFingerCurl(poseCompositor, animator, vrmInstance, isLeft: false, curlDeg: 28f * _ikWeight);
            }

            if (lUpper != null && lLower != null && lHand != null)
            {
                Vector3 leftHugTarget = plushCenter - charRight * 0.098f + charForward * 0.014f - charUp * 0.022f;
                Vector3 goalL = ClampToArmEnvelope(lUpper, lLower, lHand, leftHugTarget, isSeatedMode);
                Vector3 elbowPoleL = 0.5f * (lUpper.position + goalL) - charRight * 0.30f - charUp * 0.24f - charForward * 0.06f;
                Quaternion handRotL = ComputeAnatomicalHandWorldRot(
                    rootTf, lHand, poseCompositor, animator, vrmInstance, isLeft: true,
                    desiredFingersChar: new Vector3(0.56f, 0.06f, 0.82f),
                    desiredPalmChar: new Vector3(0.82f, 0.08f, -0.56f));

                MiyukiIkController.SolveTwoBoneArmIkWorld(lUpper, lLower, lHand, goalL, elbowPoleL, handRotL, _ikWeight);
                MiyukiTactilePlayController.DistributeForearmTwist(lLower, lHand, poseCompositor, _ikWeight);
                ApplyAnatomicalFingerCurl(poseCompositor, animator, vrmInstance, isLeft: true, curlDeg: 28f * _ikWeight);
            }

            // Anchor plushie strictly to midpoint between both solved hands (zero grip drift!)
            // Offset slightly upward (+2.2cm) so the Shiba plushie's smiling face & bow peek above her hugging hands.
            Vector3 socketPos = (lHand != null && rHand != null)
                ? 0.5f * (lHand.position + rHand.position) + charUp * 0.022f - charForward * 0.012f
                : plushCenter;
            Quaternion socketRot = (rootTf != null ? rootTf.rotation : Quaternion.identity) * Quaternion.Euler(-4f, sway * 4f, sway * 3.5f);
            AttachPropExactlyToSocket(socketPos, socketRot);

            headAdditive = new Vector3(7.5f, sway * 3.5f, -7.0f + sway * 2.5f);
            blush = 0.74f;
            catSmile = 0.88f;
            happyBoost = 0.76f;
        }

        private void SolveNotebookOpenReadPose(
            float dt, Transform rootTf, MiyukiAvatarPoseCompositor poseCompositor, Animator animator, Vrm10Instance vrmInstance,
            bool isSeatedMode,
            Transform lUpper, Transform lLower, Transform lHand,
            Transform rUpper, Transform rLower, Transform rHand,
            Vector3 chestAnchor, Vector3 charRight, Vector3 charUp, Vector3 charForward,
            out Vector3 headAdditive, out float blush, out float catSmile, out float happyBoost)
        {
            Vector3 bookCenter = chestAnchor
                + charForward * 0.305f
                - charUp * (isSeatedMode ? 0.125f : 0.135f);

            if (lUpper != null && lLower != null && lHand != null)
            {
                Vector3 leftTarget = bookCenter - charRight * 0.118f - charUp * 0.026f;
                Vector3 goalL = ClampToArmEnvelope(lUpper, lLower, lHand, leftTarget, isSeatedMode);
                Vector3 elbowPoleL = 0.5f * (lUpper.position + goalL) - charRight * 0.28f - charUp * 0.28f - charForward * 0.08f;
                Quaternion handRotL = ComputeAnatomicalHandWorldRot(
                    rootTf, lHand, poseCompositor, animator, vrmInstance, isLeft: true,
                    desiredFingersChar: new Vector3(0.14f, 0.20f, 0.97f),
                    desiredPalmChar: new Vector3(0.32f, 0.93f, -0.16f));

                MiyukiIkController.SolveTwoBoneArmIkWorld(lUpper, lLower, lHand, goalL, elbowPoleL, handRotL, _ikWeight);
                MiyukiTactilePlayController.DistributeForearmTwist(lLower, lHand, poseCompositor, _ikWeight);
                ApplyAnatomicalFingerCurl(poseCompositor, animator, vrmInstance, isLeft: true, curlDeg: 16f * _ikWeight);
            }

            if (rUpper != null && rLower != null && rHand != null)
            {
                Vector3 rightTarget = bookCenter + charRight * 0.118f - charUp * 0.026f;
                Vector3 goalR = ClampToArmEnvelope(rUpper, rLower, rHand, rightTarget, isSeatedMode);
                Vector3 elbowPoleR = 0.5f * (rUpper.position + goalR) + charRight * 0.28f - charUp * 0.28f - charForward * 0.08f;
                Quaternion handRotR = ComputeAnatomicalHandWorldRot(
                    rootTf, rHand, poseCompositor, animator, vrmInstance, isLeft: false,
                    desiredFingersChar: new Vector3(-0.14f, 0.20f, 0.97f),
                    desiredPalmChar: new Vector3(-0.32f, 0.93f, -0.16f));

                MiyukiIkController.SolveTwoBoneArmIkWorld(rUpper, rLower, rHand, goalR, elbowPoleR, handRotR, _ikWeight);
                MiyukiTactilePlayController.DistributeForearmTwist(rLower, rHand, poseCompositor, _ikWeight);
                ApplyAnatomicalFingerCurl(poseCompositor, animator, vrmInstance, isLeft: false, curlDeg: 16f * _ikWeight);
            }

            // Gentle open-book page breath (negative Z tilts left cover UP, positive Z tilts right cover UP -> V-open book!)
            float pageOpen = 22f + Mathf.Sin(_useElapsed * 1.4f) * 2.2f;
            if (_notebookLeftPagePivot != null) _notebookLeftPagePivot.localRotation = Quaternion.Euler(0f, 0f, -pageOpen);
            if (_notebookRightPagePivot != null) _notebookRightPagePivot.localRotation = Quaternion.Euler(0f, 0f, pageOpen);

            // Anchor open notebook spine cleanly ABOVE both palms so her hands cradle the back covers with zero page clipping!
            Vector3 socketPos;
            if (lHand != null && rHand != null)
            {
                Vector3 palmL = ComputeHandPalmWorldPos(lHand, rootTf, poseCompositor, animator, vrmInstance, isLeft: true, alongFingersMeters: 0.044f, alongPalmMeters: 0.018f);
                Vector3 palmR = ComputeHandPalmWorldPos(rHand, rootTf, poseCompositor, animator, vrmInstance, isLeft: false, alongFingersMeters: 0.044f, alongPalmMeters: 0.018f);
                socketPos = 0.5f * (palmL + palmR) + charUp * 0.036f + charForward * 0.012f;
            }
            else
            {
                socketPos = bookCenter;
            }
            Quaternion socketRot = (rootTf != null ? rootTf.rotation : Quaternion.identity) * Quaternion.Euler(16f, 0f, 0f);
            AttachPropExactlyToSocket(socketPos, socketRot);

            headAdditive = new Vector3(13.5f, Mathf.Sin(_useElapsed * 0.9f) * 3.5f, 1.5f);
            blush = 0.24f;
            catSmile = 0.52f;
            happyBoost = 0.28f;
        }

        private void SolveUmbrellaOpenOverheadPose(
            float dt, Transform rootTf, MiyukiAvatarPoseCompositor poseCompositor, Animator animator, Vrm10Instance vrmInstance,
            bool isSeatedMode, Transform rUpper, Transform rLower, Transform rHand,
            Vector3 headAnchor, Vector3 charRight, Vector3 charUp, Vector3 charForward,
            out Vector3 headAdditive, out float blush, out float catSmile, out float happyBoost)
        {
            _umbrellaOpen01 = Mathf.Lerp(_umbrellaOpen01, 1f, 1f - Mathf.Exp(-7.5f * dt));
            UpdateUmbrellaCanopyScale();

            float gentleSway = Mathf.Sin(_useElapsed * 1.35f) * 1.8f;
            // Right hand grips the wooden handle cleanly to the side-front of her shoulder
            Vector3 shoulderRef = rUpper != null ? rUpper.position : headAnchor + charRight * 0.14f - charUp * 0.16f;
            Vector3 gripTarget = shoulderRef
                + charRight * 0.135f
                + charUp * 0.072f
                + charForward * 0.215f;

            if (rUpper != null && rLower != null && rHand != null)
            {
                Vector3 goal = ClampToArmEnvelope(rUpper, rLower, rHand, gripTarget, isSeatedMode);
                Vector3 elbowPole = 0.5f * (rUpper.position + goal) + charRight * 0.26f - charUp * 0.28f - charForward * 0.08f;
                // Natural anime umbrella grip: fingers wrap forward-inward around vertical shaft, palm faces inward-back
                Quaternion handRot = ComputeAnatomicalHandWorldRot(
                    rootTf, rHand, poseCompositor, animator, vrmInstance, isLeft: false,
                    desiredFingersChar: new Vector3(-0.76f, 0.04f, 0.65f),
                    desiredPalmChar: new Vector3(-0.65f, 0.05f, -0.76f));

                MiyukiIkController.SolveTwoBoneArmIkWorld(rUpper, rLower, rHand, goal, elbowPole, handRot, _ikWeight);
                MiyukiTactilePlayController.DistributeForearmTwist(rLower, rHand, poseCompositor, _ikWeight);
                ApplyAnatomicalFingerCurl(poseCompositor, animator, vrmInstance, isLeft: false, curlDeg: 76f * _ikWeight, thumbCurlDeg: 44f * _ikWeight);

                // Calibrated right-hand PALM grip center so the wooden handle sits cleanly inside her curled fingers
                // (never behind her wrist!), with dome tilted gently inward (+6 deg Z) to shelter Miyuki cleanly above hair/ahoge.
                Vector3 socketPos = ComputeHandPalmWorldPos(
                    rHand, rootTf, poseCompositor, animator, vrmInstance, isLeft: false,
                    alongFingersMeters: 0.054f, alongPalmMeters: 0.022f);
                Quaternion socketRot = (rootTf != null ? rootTf.rotation : Quaternion.identity)
                    * Quaternion.Euler(-6f, 0f, 6f + gentleSway);
                AttachPropExactlyToSocket(socketPos, socketRot);
            }

            headAdditive = new Vector3(-4.0f, -4.5f, 3.0f + gentleSway * 0.5f);
            blush = 0.36f;
            catSmile = 0.68f;
            happyBoost = 0.52f;
        }

        private void AttachPropExactlyToSocket(Vector3 socketPos, Quaternion socketRot)
        {
            _expectedSocketWorldPos = socketPos;
            _currentPropWorldPos = socketPos;
            _currentPropWorldRot = socketRot;
            ApplyPropWorldTransform(socketPos, socketRot);
        }

        private void ApplyPropWorldTransform(Vector3 worldPos, Quaternion worldRot)
        {
            if (_propContainerRoot == null) return;
            _propContainerRoot.transform.position = worldPos;
            _propContainerRoot.transform.rotation = worldRot;
        }

        private void EmitHandOffIfNeeded()
        {
            if (_hasEmittedHandOff || _activeProp == InteractivePropKind.None) return;
            _hasEmittedHandOff = true;
            MiyukiFoleyKind foley = _activeProp == InteractivePropKind.TeaCup
                ? MiyukiFoleyKind.TeacupClink
                : MiyukiFoleyKind.SleeveRustle;
            OnFoleyRequested?.Invoke(foley, 0.72f);
            OnPropHandedOff?.Invoke(_activeProp);
        }

        private void SetPhase(InteractivePropPhase next)
        {
            if (_phase == next) return;
            _phase = next;
            _phaseElapsed = 0f;
            OnPropPhaseChanged?.Invoke(_activeProp, _phase);
        }

        // ---------------------------------------------------------------------
        // Visual Builders & Existing Desk Prop Reuse
        // ---------------------------------------------------------------------

        private void EnsureVisualForProp(InteractivePropKind kind, MiyukiBackdropController backdrop)
        {
            if (_propContainerRoot == null)
            {
                _propContainerRoot = new GameObject("MiyukiInteractivePropRoot");
                _ownedObjects.Add(_propContainerRoot);
            }

            if (kind == InteractivePropKind.TeaCup)
            {
                TryRefreshClonedDeskAsset(kind, backdrop, "Prop_Teacup", ref _clonedDeskTeacupVisual, new Vector3(0f, -0.028f, 0f), Vector3.one);
                if (_clonedDeskTeacupVisual != null) return;
            }
            else if (kind == InteractivePropKind.Plushie)
            {
                TryRefreshClonedDeskAsset(kind, backdrop, "Prop_Plushie", ref _clonedDeskPlushieVisual, new Vector3(0f, -0.095f, 0f), Vector3.one * 1.12f);
                if (_clonedDeskPlushieVisual != null) return;
            }

            if (_propVisuals.TryGetValue(kind, out GameObject existing) && existing != null) return;

            GameObject built = kind switch
            {
                InteractivePropKind.TeaCup => BuildFallbackTeacupVisual(_propContainerRoot.transform),
                InteractivePropKind.Snack => BuildSnackVisual(_propContainerRoot.transform),
                InteractivePropKind.Plushie => BuildFallbackPlushieVisual(_propContainerRoot.transform),
                InteractivePropKind.Notebook => BuildNotebookVisual(_propContainerRoot.transform),
                InteractivePropKind.Umbrella => BuildUmbrellaVisual(_propContainerRoot.transform),
                _ => null
            };
            if (built != null)
            {
                _propVisuals[kind] = built;
            }
        }

        private void TryRefreshClonedDeskAsset(
            InteractivePropKind kind,
            MiyukiBackdropController backdrop,
            string propName,
            ref GameObject cachedClone,
            Vector3 localOffset,
            Vector3 localScale)
        {
            if (cachedClone != null) return;
            Transform deskRoot = backdrop != null && backdrop.CozyStudyDeskRoot != null
                ? backdrop.CozyStudyDeskRoot.transform
                : (backdrop != null ? backdrop.transform : null);
            if (deskRoot == null) return;

            Transform src = StageBuilderUtilities.FindDescendantRecursive(deskRoot, propName);
            if (src == null) return;

            GameObject clone = UnityEngine.Object.Instantiate(src.gameObject, _propContainerRoot.transform);
            clone.name = $"Held_{propName}_Clone";
            clone.transform.localPosition = localOffset;
            // Desk Prop_Plushie already faces +Z toward the viewer in miyuki_cozy_study_desk.glb!
            clone.transform.localRotation = Quaternion.identity;
            clone.transform.localScale = localScale;
            Collider[] cols = clone.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(cols[i]);
                else UnityEngine.Object.DestroyImmediate(cols[i]);
            }
            clone.SetActive(false);
            cachedClone = clone;
            _ownedObjects.Add(clone);
        }

        private void HideMatchingDeskOriginalIfApplicable(InteractivePropKind kind, MiyukiBackdropController backdrop)
        {
            if (backdrop == null || backdrop.CozyStudyDeskRoot == null || !backdrop.CozyStudyDeskRoot.activeInHierarchy) return;
            string propName = kind switch
            {
                InteractivePropKind.TeaCup => "Prop_Teacup",
                InteractivePropKind.Plushie => "Prop_Plushie",
                InteractivePropKind.Notebook => "Prop_Notebook",
                _ => null
            };
            if (string.IsNullOrEmpty(propName)) return;
            Transform orig = StageBuilderUtilities.FindDescendantRecursive(backdrop.CozyStudyDeskRoot.transform, propName);
            if (orig == null) return;
            _hiddenDeskOriginalProp = orig.gameObject;
            _hiddenDeskOriginalWasActive = orig.gameObject.activeSelf;
            orig.gameObject.SetActive(false);
        }

        private void RestoreHiddenDeskOriginal()
        {
            if (_hiddenDeskOriginalProp != null)
            {
                _hiddenDeskOriginalProp.SetActive(_hiddenDeskOriginalWasActive);
                _hiddenDeskOriginalProp = null;
                _hiddenDeskOriginalWasActive = false;
            }
        }

        private void SyncActivePropVisualVisibility()
        {
            if (_propContainerRoot == null) return;
            bool showAny = _activeProp != InteractivePropKind.None && !_isPausedForActivity;
            _propContainerRoot.SetActive(showAny);

            foreach (var kv in _propVisuals)
            {
                if (kv.Value == null) continue;
                bool useClone = (kv.Key == InteractivePropKind.TeaCup && _clonedDeskTeacupVisual != null) ||
                                (kv.Key == InteractivePropKind.Plushie && _clonedDeskPlushieVisual != null);
                kv.Value.SetActive(showAny && kv.Key == _activeProp && !useClone);
            }
            if (_clonedDeskTeacupVisual != null) _clonedDeskTeacupVisual.SetActive(showAny && _activeProp == InteractivePropKind.TeaCup);
            if (_clonedDeskPlushieVisual != null) _clonedDeskPlushieVisual.SetActive(showAny && _activeProp == InteractivePropKind.Plushie);
            if (_starlightLanternVariantEnabled && _starlightLanternAccentVisual == null && _propContainerRoot != null)
            {
                _starlightLanternAccentVisual = BuildStarlightLanternAccentVisual(_propContainerRoot.transform);
                if (_starlightLanternAccentVisual != null) _ownedObjects.Add(_starlightLanternAccentVisual);
            }
            if (_starlightLanternAccentVisual != null)
            {
                _starlightLanternAccentVisual.SetActive(showAny && _starlightLanternVariantEnabled);
            }
        }

        private GameObject BuildStarlightLanternAccentVisual(Transform parent)
        {
            var root = new GameObject("BondAccent_StarlightLantern");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = new Vector3(0.048f, 0.010f, 0.020f);

            GameObject lanternCore = CreatePrimitiveNoCol(PrimitiveType.Sphere, "StarlightCore", root.transform, Vector3.zero, new Vector3(0.016f, 0.022f, 0.016f));
            ApplyStylizedPropMaterial(
                lanternCore,
                new Color(1.00f, 0.90f, 0.56f, 1f),
                new Color(0.92f, 0.72f, 0.28f, 1f),
                new Color(0.58f, 0.44f, 0.14f, 1f),
                0.85f);

            GameObject capTop = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "StarlightCapTop", root.transform, new Vector3(0f, 0.012f, 0f), new Vector3(0.013f, 0.003f, 0.013f));
            ApplyStylizedPropMaterial(
                capTop,
                new Color(0.96f, 0.80f, 0.34f, 1f),
                new Color(0.70f, 0.54f, 0.18f, 1f),
                new Color(0.20f, 0.14f, 0.04f, 1f),
                0.88f);

            GameObject capBot = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "StarlightCapBot", root.transform, new Vector3(0f, -0.012f, 0f), new Vector3(0.012f, 0.003f, 0.012f));
            ApplyStylizedPropMaterial(
                capBot,
                new Color(0.96f, 0.80f, 0.34f, 1f),
                new Color(0.70f, 0.54f, 0.18f, 1f),
                new Color(0.20f, 0.14f, 0.04f, 1f),
                0.88f);

            root.SetActive(false);
            return root;
        }

        private GameObject BuildFallbackTeacupVisual(Transform parent)
        {
            var root = new GameObject("PropVisual_TeaCup");
            root.transform.SetParent(parent, false);

            var cupGo = new GameObject("TeaCupBody");
            cupGo.transform.SetParent(root.transform, false);
            var mf = cupGo.AddComponent<MeshFilter>();
            cupGo.AddComponent<MeshRenderer>();
            Mesh cupMesh = GetProceduralPropMesh(InteractivePropKind.TeaCup);
            mf.sharedMesh = cupMesh;
            ApplyStylizedPropMaterial(cupGo, new Color(0.95f, 0.97f, 1.0f, 1f), new Color(0.70f, 0.78f, 0.90f, 1f), new Color(0.08f, 0.14f, 0.20f, 1f), 0.72f);

            GameObject tea = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "TeaSurface", root.transform, new Vector3(0f, 0.026f, 0f), new Vector3(0.068f, 0.004f, 0.068f));
            ApplyStylizedPropMaterial(tea, new Color(0.76f, 0.44f, 0.14f, 1f), new Color(0.48f, 0.24f, 0.06f, 1f), new Color(0.18f, 0.09f, 0.02f, 1f), 0.85f);

            GameObject handle = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "CupHandle", root.transform, new Vector3(0.044f, 0.004f, 0f), new Vector3(0.026f, 0.008f, 0.032f));
            handle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ApplyStylizedPropMaterial(handle, new Color(0.94f, 0.80f, 0.36f, 1f), new Color(0.68f, 0.52f, 0.18f, 1f), Color.black, 0.82f);

            return root;
        }

        private GameObject BuildSnackVisual(Transform parent)
        {
            var root = new GameObject("PropVisual_Snack");
            root.transform.SetParent(parent, false);

            // Folded parchment pastry napkin (unshared per-face vertices!)
            var pastryGo = new GameObject("MatchaBiscuitPastry");
            pastryGo.transform.SetParent(root.transform, false);
            pastryGo.AddComponent<MeshFilter>().sharedMesh = GetProceduralPropMesh(InteractivePropKind.Snack);
            pastryGo.AddComponent<MeshRenderer>();
            ApplyStylizedPropMaterial(pastryGo, new Color(0.98f, 0.95f, 0.88f, 1f), new Color(0.84f, 0.79f, 0.70f, 1f), Color.black, 0.18f);

            // Cozy golden biscuit + matcha cream glaze + choc chips
            GameObject biscuit = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "GoldenBiscuit", root.transform, new Vector3(0f, 0.018f, 0f), new Vector3(0.078f, 0.014f, 0.078f));
            ApplyStylizedPropMaterial(biscuit, new Color(0.88f, 0.64f, 0.34f, 1f), new Color(0.62f, 0.38f, 0.16f, 1f), Color.black, 0.25f);

            GameObject glaze = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "MatchaGlaze", root.transform, new Vector3(0f, 0.029f, 0f), new Vector3(0.072f, 0.006f, 0.072f));
            ApplyStylizedPropMaterial(glaze, new Color(0.56f, 0.78f, 0.44f, 1f), new Color(0.36f, 0.58f, 0.28f, 1f), new Color(0.04f, 0.08f, 0.03f, 1f), 0.65f);

            Vector3[] chipOffsets = { new Vector3(0.018f, 0.034f, 0.012f), new Vector3(-0.016f, 0.034f, 0.016f), new Vector3(0.004f, 0.034f, -0.018f) };
            for (int i = 0; i < chipOffsets.Length; i++)
            {
                GameObject chip = CreatePrimitiveNoCol(PrimitiveType.Sphere, $"ChocChip_{i}", root.transform, chipOffsets[i], new Vector3(0.011f, 0.007f, 0.011f));
                ApplyStylizedPropMaterial(chip, new Color(0.24f, 0.13f, 0.08f, 1f), new Color(0.12f, 0.06f, 0.03f, 1f), Color.black, 0.45f);
            }
            return root;
        }

        private GameObject BuildFallbackPlushieVisual(Transform parent)
        {
            var root = new GameObject("PropVisual_Plushie");
            root.transform.SetParent(parent, false);

            // Stylized Shiba Inu plushie matching Miyuki's cozy desk plushie
            GameObject body = CreatePrimitiveNoCol(PrimitiveType.Sphere, "PlushBody", root.transform, new Vector3(0f, -0.028f, 0f), new Vector3(0.145f, 0.145f, 0.125f));
            ApplyStylizedPropMaterial(body, new Color(0.92f, 0.56f, 0.22f, 1f), new Color(0.68f, 0.36f, 0.12f, 1f), Color.black, 0.12f);

            GameObject belly = CreatePrimitiveNoCol(PrimitiveType.Sphere, "PlushBelly", root.transform, new Vector3(0f, -0.032f, 0.042f), new Vector3(0.095f, 0.102f, 0.068f));
            ApplyStylizedPropMaterial(belly, new Color(0.99f, 0.94f, 0.85f, 1f), new Color(0.84f, 0.76f, 0.64f, 1f), Color.black, 0.08f);

            GameObject head = CreatePrimitiveNoCol(PrimitiveType.Sphere, "PlushHead", root.transform, new Vector3(0f, 0.072f, 0.005f), new Vector3(0.140f, 0.126f, 0.126f));
            ApplyStylizedPropMaterial(head, new Color(0.93f, 0.58f, 0.24f, 1f), new Color(0.70f, 0.38f, 0.13f, 1f), Color.black, 0.12f);

            // Unshared-vertex crisp triangular Shiba ears
            var earsGo = new GameObject("PlushEars");
            earsGo.transform.SetParent(root.transform, false);
            earsGo.transform.localPosition = new Vector3(0f, 0.118f, 0.004f);
            earsGo.AddComponent<MeshFilter>().sharedMesh = GetProceduralPropMesh(InteractivePropKind.Plushie);
            earsGo.AddComponent<MeshRenderer>();
            ApplyStylizedPropMaterial(earsGo, new Color(0.92f, 0.54f, 0.20f, 1f), new Color(0.68f, 0.36f, 0.12f, 1f), Color.black, 0.12f);

            GameObject muzzle = CreatePrimitiveNoCol(PrimitiveType.Sphere, "PlushMuzzle", root.transform, new Vector3(0f, 0.056f, 0.056f), new Vector3(0.068f, 0.046f, 0.045f));
            ApplyStylizedPropMaterial(muzzle, new Color(0.99f, 0.95f, 0.88f, 1f), new Color(0.85f, 0.78f, 0.68f, 1f), Color.black, 0.08f);

            GameObject nose = CreatePrimitiveNoCol(PrimitiveType.Sphere, "PlushNose", root.transform, new Vector3(0f, 0.064f, 0.078f), new Vector3(0.017f, 0.012f, 0.012f));
            ApplyStylizedPropMaterial(nose, new Color(0.12f, 0.09f, 0.08f, 1f), Color.black, Color.black, 0.55f);

            GameObject eyeL = CreatePrimitiveNoCol(PrimitiveType.Sphere, "PlushEyeL", root.transform, new Vector3(-0.028f, 0.082f, 0.062f), Vector3.one * 0.015f);
            GameObject eyeR = CreatePrimitiveNoCol(PrimitiveType.Sphere, "PlushEyeR", root.transform, new Vector3(0.028f, 0.082f, 0.062f), Vector3.one * 0.015f);
            ApplyStylizedPropMaterial(eyeL, new Color(0.09f, 0.08f, 0.10f, 1f), Color.black, Color.black, 0.85f);
            ApplyStylizedPropMaterial(eyeR, new Color(0.09f, 0.08f, 0.10f, 1f), Color.black, Color.black, 0.85f);

            // First-High emerald ribbon bow around plushie collar
            GameObject ribbon = CreatePrimitiveNoCol(PrimitiveType.Cube, "PlushRibbon", root.transform, new Vector3(0f, 0.015f, 0.058f), new Vector3(0.058f, 0.022f, 0.016f));
            ApplyStylizedPropMaterial(ribbon, new Color(0.14f, 0.68f, 0.52f, 1f), new Color(0.06f, 0.44f, 0.34f, 1f), new Color(0.02f, 0.12f, 0.09f, 1f), 0.35f);

            return root;
        }

        private GameObject BuildNotebookVisual(Transform parent)
        {
            var root = new GameObject("PropVisual_Notebook");
            root.transform.SetParent(parent, false);

            // Spine + left/right openable hard covers + cream pages + gold bookmark
            GameObject spine = CreatePrimitiveNoCol(PrimitiveType.Cube, "NotebookSpine", root.transform, Vector3.zero, new Vector3(0.018f, 0.016f, 0.205f));
            ApplyStylizedPropMaterial(spine, new Color(0.10f, 0.36f, 0.38f, 1f), new Color(0.05f, 0.20f, 0.24f, 1f), Color.black, 0.35f);

            var leftPivot = new GameObject("NotebookLeftPivot");
            leftPivot.transform.SetParent(root.transform, false);
            leftPivot.transform.localPosition = new Vector3(-0.008f, 0f, 0f);
            leftPivot.transform.localRotation = Quaternion.Euler(0f, 0f, -22f);
            _notebookLeftPagePivot = leftPivot.transform;

            GameObject coverL = CreatePrimitiveNoCol(PrimitiveType.Cube, "CoverLeft", leftPivot.transform, new Vector3(-0.072f, -0.005f, 0f), new Vector3(0.144f, 0.007f, 0.205f));
            ApplyStylizedPropMaterial(coverL, new Color(0.11f, 0.42f, 0.44f, 1f), new Color(0.06f, 0.24f, 0.28f, 1f), Color.black, 0.35f);
            GameObject pageL = CreatePrimitiveNoCol(PrimitiveType.Cube, "PagesLeft", leftPivot.transform, new Vector3(-0.068f, 0.004f, 0f), new Vector3(0.134f, 0.010f, 0.192f));
            ApplyStylizedPropMaterial(pageL, new Color(0.99f, 0.97f, 0.92f, 1f), new Color(0.91f, 0.88f, 0.80f, 1f), new Color(0.05f, 0.05f, 0.04f, 1f), 0.06f);
            for (int ln = 0; ln < 4; ln++)
            {
                GameObject ruleL = CreatePrimitiveNoCol(PrimitiveType.Cube, $"RuleL_{ln}", leftPivot.transform, new Vector3(-0.068f, 0.0105f, 0.052f - ln * 0.032f), new Vector3(0.098f, 0.0012f, 0.0045f));
                ApplyStylizedPropMaterial(ruleL, new Color(0.38f, 0.48f, 0.56f, 1f), new Color(0.32f, 0.40f, 0.48f, 1f), Color.black, 0.05f);
            }

            var rightPivot = new GameObject("NotebookRightPivot");
            rightPivot.transform.SetParent(root.transform, false);
            rightPivot.transform.localPosition = new Vector3(0.008f, 0f, 0f);
            rightPivot.transform.localRotation = Quaternion.Euler(0f, 0f, 22f);
            _notebookRightPagePivot = rightPivot.transform;

            GameObject coverR = CreatePrimitiveNoCol(PrimitiveType.Cube, "CoverRight", rightPivot.transform, new Vector3(0.072f, -0.005f, 0f), new Vector3(0.144f, 0.007f, 0.205f));
            ApplyStylizedPropMaterial(coverR, new Color(0.11f, 0.42f, 0.44f, 1f), new Color(0.06f, 0.24f, 0.28f, 1f), Color.black, 0.35f);
            GameObject pageR = CreatePrimitiveNoCol(PrimitiveType.Cube, "PagesRight", rightPivot.transform, new Vector3(0.068f, 0.004f, 0f), new Vector3(0.134f, 0.010f, 0.192f));
            ApplyStylizedPropMaterial(pageR, new Color(0.99f, 0.97f, 0.92f, 1f), new Color(0.91f, 0.88f, 0.80f, 1f), new Color(0.05f, 0.05f, 0.04f, 1f), 0.06f);
            for (int ln = 0; ln < 4; ln++)
            {
                GameObject ruleR = CreatePrimitiveNoCol(PrimitiveType.Cube, $"RuleR_{ln}", rightPivot.transform, new Vector3(0.068f, 0.0105f, 0.052f - ln * 0.032f), new Vector3(0.098f, 0.0012f, 0.0045f));
                ApplyStylizedPropMaterial(ruleR, new Color(0.38f, 0.48f, 0.56f, 1f), new Color(0.32f, 0.40f, 0.48f, 1f), Color.black, 0.05f);
            }

            // Unshared-vertex fanned page crest seated flush along spine on top of pages
            var fanGo = new GameObject("NotebookOpenPagesMesh");
            fanGo.transform.SetParent(root.transform, false);
            fanGo.transform.localPosition = new Vector3(0f, 0.009f, 0f);
            fanGo.AddComponent<MeshFilter>().sharedMesh = GetProceduralPropMesh(InteractivePropKind.Notebook);
            fanGo.AddComponent<MeshRenderer>();
            ApplyStylizedPropMaterial(fanGo, new Color(0.99f, 0.97f, 0.92f, 1f), new Color(0.93f, 0.90f, 0.83f, 1f), new Color(0.06f, 0.06f, 0.05f, 1f), 0.06f);

            GameObject bookmark = CreatePrimitiveNoCol(PrimitiveType.Cube, "GoldBookmark", root.transform, new Vector3(0.005f, 0.010f, -0.108f), new Vector3(0.010f, 0.002f, 0.055f));
            ApplyStylizedPropMaterial(bookmark, new Color(0.95f, 0.78f, 0.30f, 1f), new Color(0.72f, 0.54f, 0.14f, 1f), new Color(0.15f, 0.10f, 0.02f, 1f), 0.60f);

            return root;
        }

        private GameObject BuildUmbrellaVisual(Transform parent)
        {
            var root = new GameObject("PropVisual_Umbrella");
            root.transform.SetParent(parent, false);

            // Origin (0,0,0) = exact hand grip center on wooden shaft handle!
            // Smooth curved wooden handle grip + brass collar + rounded J-hook
            GameObject handleGrip = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "UmbrellaHandle", root.transform, new Vector3(0f, -0.018f, 0f), new Vector3(0.022f, 0.064f, 0.022f));
            ApplyStylizedPropMaterial(handleGrip, new Color(0.48f, 0.28f, 0.14f, 1f), new Color(0.28f, 0.15f, 0.07f, 1f), Color.black, 0.45f);

            GameObject collar = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "UmbrellaBrassCollar", root.transform, new Vector3(0f, 0.048f, 0f), new Vector3(0.024f, 0.010f, 0.024f));
            ApplyStylizedPropMaterial(collar, new Color(0.92f, 0.80f, 0.42f, 1f), new Color(0.64f, 0.50f, 0.20f, 1f), Color.black, 0.82f);

            GameObject jBendA = CreatePrimitiveNoCol(PrimitiveType.Sphere, "UmbrellaJBendA", root.transform, new Vector3(-0.006f, -0.082f, 0f), new Vector3(0.021f, 0.021f, 0.021f));
            ApplyStylizedPropMaterial(jBendA, new Color(0.48f, 0.28f, 0.14f, 1f), new Color(0.28f, 0.15f, 0.07f, 1f), Color.black, 0.45f);

            GameObject jHook = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "UmbrellaJHook", root.transform, new Vector3(-0.020f, -0.090f, 0f), new Vector3(0.019f, 0.018f, 0.019f));
            jHook.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            ApplyStylizedPropMaterial(jHook, new Color(0.48f, 0.28f, 0.14f, 1f), new Color(0.28f, 0.15f, 0.07f, 1f), Color.black, 0.45f);

            GameObject jTip = CreatePrimitiveNoCol(PrimitiveType.Capsule, "UmbrellaJTip", root.transform, new Vector3(-0.036f, -0.078f, 0f), new Vector3(0.018f, 0.018f, 0.018f));
            ApplyStylizedPropMaterial(jTip, new Color(0.48f, 0.28f, 0.14f, 1f), new Color(0.28f, 0.15f, 0.07f, 1f), Color.black, 0.45f);

            // Tall slender metal shaft extending cleanly overhead (rim at y ~ +0.46m, apex at y ~ +0.62m)
            GameObject shaft = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "UmbrellaShaft", root.transform, new Vector3(0f, 0.33f, 0f), new Vector3(0.011f, 0.31f, 0.011f));
            ApplyStylizedPropMaterial(shaft, new Color(0.84f, 0.87f, 0.92f, 1f), new Color(0.54f, 0.58f, 0.66f, 1f), Color.black, 0.78f);

            GameObject ferrule = CreatePrimitiveNoCol(PrimitiveType.Cylinder, "UmbrellaFerruleTip", root.transform, new Vector3(0f, 0.665f, 0f), new Vector3(0.012f, 0.045f, 0.012f));
            ApplyStylizedPropMaterial(ferrule, new Color(0.92f, 0.82f, 0.46f, 1f), new Color(0.64f, 0.54f, 0.24f, 1f), Color.black, 0.82f);

            var canopyPivot = new GameObject("UmbrellaCanopyPivot");
            canopyPivot.transform.SetParent(root.transform, false);
            canopyPivot.transform.localPosition = new Vector3(0f, 0.62f, 0f);
            _umbrellaCanopyPivot = canopyPivot.transform;

            // Unshared per-face 8-panel curved dome canopy (zero degenerate normals!)
            var canopyGo = new GameObject("UmbrellaCanopyMesh");
            canopyGo.transform.SetParent(canopyPivot.transform, false);
            canopyGo.AddComponent<MeshFilter>().sharedMesh = GetProceduralPropMesh(InteractivePropKind.Umbrella);
            canopyGo.AddComponent<MeshRenderer>();
            ApplyStylizedPropMaterial(
                canopyGo,
                new Color(0.72f, 0.90f, 1.0f, 1f),
                new Color(0.42f, 0.66f, 0.86f, 1f),
                new Color(0.10f, 0.20f, 0.30f, 1f),
                0.55f);

            // 8 dark-silver interior ribs for crisp anime umbrella silhouette
            for (int i = 0; i < 8; i++)
            {
                float ang = i * 45f;
                var ribHolder = new GameObject($"UmbrellaRib_{i}");
                ribHolder.transform.SetParent(canopyPivot.transform, false);
                ribHolder.transform.localRotation = Quaternion.Euler(0f, ang, 0f);
                GameObject rib = CreatePrimitiveNoCol(PrimitiveType.Cube, $"RibBar_{i}", ribHolder.transform, new Vector3(0.22f, -0.085f, 0f), new Vector3(0.46f, 0.007f, 0.007f));
                rib.transform.localRotation = Quaternion.Euler(0f, 0f, -21f);
                ApplyStylizedPropMaterial(rib, new Color(0.24f, 0.28f, 0.36f, 1f), new Color(0.12f, 0.14f, 0.20f, 1f), Color.black, 0.60f);
            }

            UpdateUmbrellaCanopyScale();
            return root;
        }

        private void UpdateUmbrellaCanopyScale()
        {
            if (_umbrellaCanopyPivot == null) return;
            float r = Mathf.Lerp(0.22f, 1.0f, Mathf.Clamp01(_umbrellaOpen01));
            float y = Mathf.Lerp(1.25f, 1.0f, Mathf.Clamp01(_umbrellaOpen01));
            _umbrellaCanopyPivot.localScale = new Vector3(r, y, r);
        }

        // ---------------------------------------------------------------------
        // Unshared Per-Face Procedural Mesh Builders (Guaranteed Unit Normals)
        // ---------------------------------------------------------------------

        public static Mesh BuildProceduralTeacupMesh()
        {
            var mesh = new Mesh { name = "ProceduralTeaCupBody" };
            var verts = new List<Vector3>(192);
            var uvs = new List<Vector2>(192);
            var tris = new List<int>(192);
            const int segs = 12;
            const float rBot = 0.025f;
            const float rTop = 0.039f;
            const float yBot = -0.026f;
            const float yTop = 0.036f;

            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                Vector3 b0 = new Vector3(Mathf.Cos(a0) * rBot, yBot, Mathf.Sin(a0) * rBot);
                Vector3 b1 = new Vector3(Mathf.Cos(a1) * rBot, yBot, Mathf.Sin(a1) * rBot);
                Vector3 t0 = new Vector3(Mathf.Cos(a0) * rTop, yTop, Mathf.Sin(a0) * rTop);
                Vector3 t1 = new Vector3(Mathf.Cos(a1) * rTop, yTop, Mathf.Sin(a1) * rTop);

                AddUnsharedQuad(verts, uvs, tris, b0, t0, t1, b1);
                AddUnsharedQuad(verts, uvs, tris, b1, t1, t0, b0);
                AddUnsharedTri(verts, uvs, tris, new Vector3(0f, yBot, 0f), b1, b0);
            }
            FinalizeMesh(mesh, verts, uvs, tris);
            return mesh;
        }

        public static Mesh BuildSnackPastryMesh()
        {
            var mesh = new Mesh { name = "ProceduralSnackNapkin" };
            var verts = new List<Vector3>(48);
            var uvs = new List<Vector2>(48);
            var tris = new List<int>(48);

            // Folded parchment pastry cone/napkin under the matcha biscuit (unshared facets)
            Vector3 cBot = new Vector3(0f, -0.024f, 0f);
            Vector3 fL = new Vector3(-0.048f, 0.014f, 0.048f);
            Vector3 fR = new Vector3(0.048f, 0.014f, 0.048f);
            Vector3 bR = new Vector3(0.048f, 0.024f, -0.048f);
            Vector3 bL = new Vector3(-0.048f, 0.024f, -0.048f);

            AddDoubleSidedUnsharedTri(verts, uvs, tris, cBot, fL, fR);
            AddDoubleSidedUnsharedTri(verts, uvs, tris, cBot, fR, bR);
            AddDoubleSidedUnsharedTri(verts, uvs, tris, cBot, bR, bL);
            AddDoubleSidedUnsharedTri(verts, uvs, tris, cBot, bL, fL);

            FinalizeMesh(mesh, verts, uvs, tris);
            return mesh;
        }

        public static Mesh BuildProceduralPlushieHeadMesh()
        {
            var mesh = new Mesh { name = "ProceduralShibaPlushieEars" };
            var verts = new List<Vector3>(48);
            var uvs = new List<Vector2>(48);
            var tris = new List<int>(48);

            // Left & right crisp pyramid Shiba ears (all unshared per-face triangles)
            for (int side = -1; side <= 1; side += 2)
            {
                float sx = side * 0.042f;
                Vector3 tip = new Vector3(sx * 1.48f, 0.056f, 0.004f);
                Vector3 fl = new Vector3(sx - 0.020f, 0f, 0.018f);
                Vector3 fr = new Vector3(sx + 0.020f, 0f, 0.018f);
                Vector3 br = new Vector3(sx + 0.018f, 0f, -0.018f);
                Vector3 bl = new Vector3(sx - 0.018f, 0f, -0.018f);

                AddUnsharedTri(verts, uvs, tris, tip, fr, fl);
                AddUnsharedTri(verts, uvs, tris, tip, br, fr);
                AddUnsharedTri(verts, uvs, tris, tip, bl, br);
                AddUnsharedTri(verts, uvs, tris, tip, fl, bl);
                AddUnsharedQuad(verts, uvs, tris, fl, fr, br, bl);
            }

            FinalizeMesh(mesh, verts, uvs, tris);
            return mesh;
        }

        public static Mesh BuildOpenNotebookPagesMesh()
        {
            var mesh = new Mesh { name = "ProceduralOpenNotebookPages" };
            var verts = new List<Vector3>(48);
            var uvs = new List<Vector2>(48);
            var tris = new List<int>(48);

            const float halfLen = 0.094f;
            Vector3 spF = new Vector3(0f, 0f, halfLen);
            Vector3 spB = new Vector3(0f, 0f, -halfLen);
            Vector3 midLF = new Vector3(-0.060f, 0.024f, halfLen);
            Vector3 midLB = new Vector3(-0.060f, 0.024f, -halfLen);
            Vector3 outerLF = new Vector3(-0.118f, 0.048f, halfLen);
            Vector3 outerLB = new Vector3(-0.118f, 0.048f, -halfLen);
            Vector3 midRF = new Vector3(0.060f, 0.024f, halfLen);
            Vector3 midRB = new Vector3(0.060f, 0.024f, -halfLen);
            Vector3 outerRF = new Vector3(0.118f, 0.048f, halfLen);
            Vector3 outerRB = new Vector3(0.118f, 0.048f, -halfLen);

            AddDoubleSidedUnsharedQuad(verts, uvs, tris, spF, spB, midLB, midLF);
            AddDoubleSidedUnsharedQuad(verts, uvs, tris, midLF, midLB, outerLB, outerLF);
            AddDoubleSidedUnsharedQuad(verts, uvs, tris, spF, midRF, midRB, spB);
            AddDoubleSidedUnsharedQuad(verts, uvs, tris, midRF, outerRF, outerRB, midRB);

            FinalizeMesh(mesh, verts, uvs, tris);
            return mesh;
        }

        public static Mesh BuildUmbrellaCanopyMesh()
        {
            var mesh = new Mesh { name = "ProceduralUmbrellaCanopy" };
            var verts = new List<Vector3>(256);
            var uvs = new List<Vector2>(256);
            var tris = new List<int>(256);

            const int panels = 8;
            const int rings = 3;
            float[] ringRadii = { 0f, 0.18f, 0.36f, 0.48f };
            float[] ringDrops = { 0f, -0.025f, -0.095f, -0.185f };

            for (int p = 0; p < panels; p++)
            {
                float a0 = (p / (float)panels) * Mathf.PI * 2f;
                float a1 = ((p + 1) / (float)panels) * Mathf.PI * 2f;

                for (int r = 0; r < rings; r++)
                {
                    float rIn = ringRadii[r];
                    float yIn = ringDrops[r];
                    float rOut = ringRadii[r + 1];
                    float yOut = ringDrops[r + 1];

                    Vector3 o0 = new Vector3(Mathf.Cos(a0) * rOut, yOut, Mathf.Sin(a0) * rOut);
                    Vector3 o1 = new Vector3(Mathf.Cos(a1) * rOut, yOut, Mathf.Sin(a1) * rOut);

                    if (r == 0)
                    {
                        Vector3 apex = new Vector3(0f, yIn, 0f);
                        AddDoubleSidedUnsharedTri(verts, uvs, tris, apex, o1, o0);
                    }
                    else
                    {
                        Vector3 i0 = new Vector3(Mathf.Cos(a0) * rIn, yIn, Mathf.Sin(a0) * rIn);
                        Vector3 i1 = new Vector3(Mathf.Cos(a1) * rIn, yIn, Mathf.Sin(a1) * rIn);
                        AddDoubleSidedUnsharedQuad(verts, uvs, tris, i0, i1, o1, o0);
                    }
                }
            }

            FinalizeMesh(mesh, verts, uvs, tris);
            return mesh;
        }

        private static void AddUnsharedTri(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
        {
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            uvs.Add(new Vector2(0.5f, 1f)); uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f));
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        }

        private static void AddDoubleSidedUnsharedTri(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
        {
            AddUnsharedTri(verts, uvs, tris, a, b, c);
            AddUnsharedTri(verts, uvs, tris, a, c, b);
        }

        private static void AddUnsharedQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            AddUnsharedTri(verts, uvs, tris, a, b, c);
            AddUnsharedTri(verts, uvs, tris, a, c, d);
        }

        private static void AddDoubleSidedUnsharedQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            AddUnsharedQuad(verts, uvs, tris, a, b, c, d);
            AddUnsharedQuad(verts, uvs, tris, a, d, c, b);
        }

        private static void FinalizeMesh(Mesh mesh, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private static GameObject CreatePrimitiveNoCol(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale)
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
            return go;
        }

        private void ApplyStylizedPropMaterial(GameObject go, Color baseCol, Color shadeCol, Color emissionCol, float smoothness)
        {
            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) return;
            Shader sh = Shader.Find("JoyfulPascal/AnimeCelToon")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard");
            if (sh == null) return;
            var mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseCol);
            if (mat.HasProperty("_ShadeColor")) mat.SetColor("_ShadeColor", shadeCol);
            if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", Color.Lerp(baseCol, Color.white, 0.35f));
            if (mat.HasProperty("_RimIntensity")) mat.SetFloat("_RimIntensity", 0.35f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_EmissionColor"))
            {
                if (emissionCol.maxColorComponent > 0.001f) mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionCol);
            }
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
            _ownedObjects.Add(mat);
        }

        // ---------------------------------------------------------------------
        // Anatomical Hand & Arm Helpers (Bone-Derived Rest Basis + Palm Curl)
        // ---------------------------------------------------------------------

        private static Vector3 ComputeDefaultReachPointWorld(InteractivePropKind kind, Transform rootTf, bool isSeatedMode)
        {
            Vector3 local = kind switch
            {
                InteractivePropKind.Plushie => new Vector3(0f, isSeatedMode ? 0.96f : 1.24f, 0.34f),
                InteractivePropKind.Notebook => new Vector3(0f, isSeatedMode ? 0.94f : 1.20f, 0.36f),
                InteractivePropKind.Umbrella => new Vector3(0.24f, isSeatedMode ? 1.06f : 1.32f, 0.34f),
                _ => new Vector3(0.18f, isSeatedMode ? 0.98f : 1.26f, 0.34f)
            };
            return rootTf != null ? rootTf.TransformPoint(local) : local;
        }

        private static Vector3 ResolveAnatomicalRightDir(Transform rootTf, Transform leftUpperArm, Transform rightUpperArm)
        {
            if (leftUpperArm != null && rightUpperArm != null)
            {
                Vector3 span = rightUpperArm.position - leftUpperArm.position;
                if (span.sqrMagnitude > 1e-5f) return span.normalized;
            }
            return rootTf != null ? rootTf.right : Vector3.right;
        }

        private static Vector3 ClampToArmEnvelope(Transform upper, Transform lower, Transform hand, Vector3 goalWorld, bool isSeatedMode)
        {
            Vector3 sPos = upper.position;
            float l1 = Vector3.Distance(sPos, lower.position);
            float l2 = Vector3.Distance(lower.position, hand.position);
            float maxReach = Mathf.Max(0.18f, (l1 + l2) * 0.96f);
            float minReach = Mathf.Max(0.09f, Mathf.Abs(l1 - l2) + 0.035f);
            Vector3 delta = goalWorld - sPos;
            float dist = delta.magnitude;
            Vector3 clamped = dist > 1e-4f
                ? sPos + (delta / dist) * Mathf.Clamp(dist, minReach, maxReach)
                : hand.position;
            if (isSeatedMode && clamped.y < 0.745f)
            {
                clamped.y = 0.745f;
            }
            return clamped;
        }

        private static Quaternion ComputeAnatomicalHandWorldRot(
            Transform rootTf,
            Transform handBone,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft,
            Vector3 desiredFingersChar,
            Vector3 desiredPalmChar)
        {
            Quaternion rootRot = rootTf != null ? rootTf.rotation : Quaternion.identity;
            MiyukiTactilePlayController.ResolveRestHandBasisCharSpace(
                isLeft, handBone, poseCompositor, animator, vrmInstance,
                out Vector3 restFingers, out Vector3 restPalm);
            Quaternion charDelta = MiyukiTactilePlayController.BuildHandCharSpaceRotation(
                isLeft, desiredFingersChar, desiredPalmChar, restFingers, restPalm);
            if (poseCompositor != null && poseCompositor.TryGetRestPose(handBone, out MiyukiBoneRestPose rest))
            {
                return Quaternion.Normalize(rootRot * charDelta * rest.initWorldRotation);
            }
            return Quaternion.Normalize(rootRot * charDelta);
        }

        private static Vector3 ComputeHandPalmWorldPos(
            Transform handBone,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft,
            float alongFingersMeters,
            float alongPalmMeters)
        {
            if (handBone == null) return rootTf != null ? rootTf.position : Vector3.zero;
            Transform mid = ResolveBone(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal, poseCompositor, animator, vrmInstance);
            Transform idx = ResolveBone(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal, poseCompositor, animator, vrmInstance);
            Transform lit = ResolveBone(isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal, poseCompositor, animator, vrmInstance);

            if (mid != null && idx != null && lit != null)
            {
                Vector3 fVec = mid.position - handBone.position;
                Vector3 pVec = lit.position - idx.position;
                if (fVec.sqrMagnitude > 1e-6f && pVec.sqrMagnitude > 1e-6f)
                {
                    Vector3 fDir = fVec.normalized;
                    Vector3 pinkyOrtho = pVec - Vector3.Dot(pVec, fDir) * fDir;
                    if (pinkyOrtho.sqrMagnitude > 1e-6f)
                    {
                        Vector3 palmDir = ((isLeft ? 1f : -1f) * Vector3.Cross(fDir, pinkyOrtho.normalized)).normalized;
                        return handBone.position + fDir * alongFingersMeters + palmDir * alongPalmMeters;
                    }
                }
            }

            MiyukiTactilePlayController.ResolveRestHandBasisCharSpace(
                isLeft, handBone, poseCompositor, animator, vrmInstance,
                out Vector3 restF, out Vector3 restP);
            Quaternion handDeltaWorld = handBone.rotation;
            if (poseCompositor != null && poseCompositor.TryGetRestPose(handBone, out MiyukiBoneRestPose handRest))
            {
                handDeltaWorld = handBone.rotation * Quaternion.Inverse(handRest.initWorldRotation);
            }
            Vector3 fw = (handDeltaWorld * restF).normalized;
            Vector3 pw = (handDeltaWorld * restP).normalized;
            return handBone.position + fw * alongFingersMeters + pw * alongPalmMeters;
        }

        private static void ApplyAnatomicalFingerCurl(
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isLeft,
            float curlDeg,
            float thumbCurlDeg = 0f)
        {
            if (poseCompositor == null || (curlDeg <= 0.5f && thumbCurlDeg <= 0.5f)) return;
            Transform handBone = ResolveBone(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, poseCompositor, animator, vrmInstance);
            MiyukiTactilePlayController.ResolveRestHandBasisCharSpace(
                isLeft, handBone, poseCompositor, animator, vrmInstance,
                out Vector3 restFingers, out Vector3 restPalm);
            Vector3 bendAxis = Vector3.Cross(restFingers, restPalm);
            if (bendAxis.sqrMagnitude < 1e-6f) return;
            bendAxis.Normalize();

            if (curlDeg > 0.5f)
            {
                HumanBodyBones[] prox = isLeft ? LeftProximalFingers : RightProximalFingers;
                HumanBodyBones[] inter = isLeft ? LeftIntermediateFingers : RightIntermediateFingers;
                HumanBodyBones[] dist = isLeft ? LeftDistalFingers : RightDistalFingers;
                Quaternion qProxChar = Quaternion.AngleAxis(curlDeg, bendAxis);
                Quaternion qInterChar = Quaternion.AngleAxis(curlDeg * 0.90f, bendAxis);
                Quaternion qDistChar = Quaternion.AngleAxis(curlDeg * 0.65f, bendAxis);

                for (int i = 0; i < prox.Length; i++)
                {
                    ApplyFingerCharDelta(ResolveBone(prox[i], poseCompositor, animator, vrmInstance), poseCompositor, qProxChar);
                    ApplyFingerCharDelta(ResolveBone(inter[i], poseCompositor, animator, vrmInstance), poseCompositor, qInterChar);
                    ApplyFingerCharDelta(ResolveBone(dist[i], poseCompositor, animator, vrmInstance), poseCompositor, qDistChar);
                }
            }

            if (thumbCurlDeg > 0.5f)
            {
                // Curl thumb inward into the palm/around shaft: in Unity left-handed coordinates,
                // Cross(restFingers * (+1 right / -1 left) + bendAxis, thumbDir) points cleanly into restPalm.
                Vector3 thumbAxis = (restFingers * (isLeft ? -0.72f : 0.72f) + bendAxis * 0.69f).normalized;
                Quaternion qThumbP = Quaternion.AngleAxis(thumbCurlDeg, thumbAxis);
                Quaternion qThumbI = Quaternion.AngleAxis(thumbCurlDeg * 0.80f, thumbAxis);
                Quaternion qThumbD = Quaternion.AngleAxis(thumbCurlDeg * 0.55f, thumbAxis);
                ApplyFingerCharDelta(ResolveBone(isLeft ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal, poseCompositor, animator, vrmInstance), poseCompositor, qThumbP);
                ApplyFingerCharDelta(ResolveBone(isLeft ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate, poseCompositor, animator, vrmInstance), poseCompositor, qThumbI);
                ApplyFingerCharDelta(ResolveBone(isLeft ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal, poseCompositor, animator, vrmInstance), poseCompositor, qThumbD);
            }
        }

        private static void ApplyFingerCharDelta(Transform fb, MiyukiAvatarPoseCompositor poseCompositor, Quaternion qChar)
        {
            if (fb == null || !poseCompositor.TryGetRestPose(fb, out MiyukiBoneRestPose rest)) return;
            Quaternion invWorld = Quaternion.Inverse(rest.initWorldRotation);
            Quaternion localDelta = invWorld * qChar * rest.initWorldRotation;
            fb.localRotation = Quaternion.Normalize(rest.localRotation * localDelta);
        }

        private static readonly HumanBodyBones[] LeftProximalFingers =
        {
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal
        };

        private static readonly HumanBodyBones[] LeftIntermediateFingers =
        {
            HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftMiddleIntermediate,
            HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftLittleIntermediate
        };

        private static readonly HumanBodyBones[] RightProximalFingers =
        {
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal
        };

        private static readonly HumanBodyBones[] RightIntermediateFingers =
        {
            HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightMiddleIntermediate,
            HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightLittleIntermediate
        };

        private static readonly HumanBodyBones[] LeftDistalFingers =
        {
            HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal
        };

        private static readonly HumanBodyBones[] RightDistalFingers =
        {
            HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal
        };

        private static Transform ResolveBone(
            HumanBodyBones boneId,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance)
        {
            if (poseCompositor != null)
            {
                Transform b = poseCompositor.GetHumanoidBoneTransform(boneId, animator, vrmInstance);
                if (b != null) return b;
            }
            if (animator != null && animator.isHuman)
            {
                Transform b = animator.GetBoneTransform(boneId);
                if (b != null) return b;
            }
            if (vrmInstance != null && vrmInstance.TryGetBoneTransform(boneId, out Transform vb))
            {
                return vb;
            }
            return null;
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        public void Dispose()
        {
            RestoreHiddenDeskOriginal();
            _activeProp = InteractivePropKind.None;
            _phase = InteractivePropPhase.Idle;
            _propVisuals.Clear();
            _proceduralMeshes.Clear();
            for (int i = _ownedObjects.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object obj = _ownedObjects[i];
                if (obj == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
                else UnityEngine.Object.DestroyImmediate(obj);
            }
            _ownedObjects.Clear();
            _propContainerRoot = null;
            _clonedDeskTeacupVisual = null;
            _clonedDeskPlushieVisual = null;
            _umbrellaCanopyPivot = null;
            _notebookLeftPagePivot = null;
            _notebookRightPagePivot = null;
            _cachedLeftHand = null;
            _cachedRightHand = null;
            _lastBackdrop = null;
        }
    }
}
