using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;
using UniVRM10;
using UnityEngine;
using UnityEngine.Scripting;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// Owns modular wardrobe accessory slot routing, Live Fabric Studio profile parsing,
    /// Holo-Chalk debate board framing/pointing/visibility sync, and seated Desk &amp; Chair
    /// SpringBone stage colliders for MiyukiMobileBootstrap.
    /// </summary>
    internal sealed class MobileWardrobeAndColliderSubsystem
    {
        [Serializable]
        [Preserve]
        private sealed class MobileFabricStudioPayload
        {
            public string presetId = "HonorAcademy";
            public string weaveMode = "Smooth";
            public string primaryTintHex = "#FFFFFF";
            public string accentTintHex = "#FFFFFF";
            public float roughness01 = 0.72f;
            public float sheen01 = 0.0f;
            public float metallicTrim01 = 0.0f;
        }

        [Serializable]
        [Preserve]
        private sealed class MobileHoloChalkPayload
        {
            public string topic = "Socratic Debate";
            public string proSpeaker = "Miyuki";
            public string conSpeaker = "Hana";
            public string[] proBullets = Array.Empty<string>();
            public string[] conBullets = Array.Empty<string>();
            public string activeCitation = string.Empty;
            public string synthesisLine = string.Empty;
            public string highlightSide = "none";
            public int highlightBulletIndex = 0;
            public string statusBadge = "SOCRATIC DEBATE";
            public string proAccentHex = "#5CD6F2";
            public string conAccentHex = "#34D399";
            public bool isDuoLayout = false;
        }

        private readonly MiyukiMobileBootstrap _host;
        private readonly LiveFabricStudioController _fabricStudio;
        private readonly ModularWardrobeLayerManager _modularLayers;
        private readonly MiyukiHoloChalkBoardController _holoChalkBoard;

        private GameObject _holoChalkMobileAnchor;
        private float _holoChalkLookTimer;
        private bool _holoChalkOwnsLookAt;

        private bool _deskChairCollidersEnabled = true;
        private GameObject _mobileStageCollidersRoot;
        private VRM10SpringBoneColliderGroup _mobileDeskColliderGroup;
        private VRM10SpringBoneColliderGroup _mobileChairColliderGroup;

        public MobileWardrobeAndColliderSubsystem(
            MiyukiMobileBootstrap host,
            LiveFabricStudioController fabricStudio,
            ModularWardrobeLayerManager modularLayers,
            MiyukiHoloChalkBoardController holoChalkBoard)
        {
            _host = host;
            _fabricStudio = fabricStudio;
            _modularLayers = modularLayers;
            _holoChalkBoard = holoChalkBoard;
        }

        internal bool IsHoloChalkEffectivelyVisible => _holoChalkBoard != null && _holoChalkBoard.IsEffectivelyVisible;

        internal bool IsHoloChalkBlocked =>
            _host.IsAsmrHeadRest ||
            _host.ArWalkAndDepth.ArPassthrough ||
            _host.LivePoseAndVrma.IsVrmaActive;

        internal bool TryParseFabricProfile(string profileJson, out FabricStudioProfile profile)
        {
            profile = null;
            if (string.IsNullOrWhiteSpace(profileJson) || profileJson.Length > 2048) return false;
            try
            {
                var p = new MobileFabricStudioPayload();
                JsonUtility.FromJsonOverwrite(profileJson, p);
                profile = new FabricStudioProfile
                {
                    presetId = string.IsNullOrWhiteSpace(p.presetId) ? "HonorAcademy" : p.presetId.Trim(),
                    weaveMode = string.IsNullOrWhiteSpace(p.weaveMode) ? "Smooth" : p.weaveMode.Trim(),
                    primaryTintHex = WardrobeStudioCatalog.NormalizeHexColor(p.primaryTintHex, "#FFFFFF"),
                    accentTintHex = WardrobeStudioCatalog.NormalizeHexColor(p.accentTintHex, "#FFFFFF"),
                    roughness01 = Mathf.Clamp01(p.roughness01),
                    sheen01 = Mathf.Clamp01(p.sheen01),
                    metallicTrim01 = Mathf.Clamp01(p.metallicTrim01)
                };
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Invalid fabric profile JSON: {ex.Message}");
                return false;
            }
        }

        internal bool TryResolveAccessorySlot(string slotStr, string idOrPath, out WardrobeLayerSlot slot, out string trimmed)
        {
            trimmed = (idOrPath ?? string.Empty).Trim();
            if (!TryParseLayerSlot(slotStr, out slot)) return false;
            if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            {
                _modularLayers.ClearSlot(slot);
                return false;
            }
            return true;
        }

        internal void EquipAccessory(WardrobeLayerSlot slot, BuiltInAccessoryId builtInId, string trimmed)
        {
            if (builtInId != BuiltInAccessoryId.None)
            {
                if (_modularLayers.EquipBuiltInAccessory(slot, builtInId))
                {
                    _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
                }
                return;
            }
            string validated = MiyukiMobileBootstrap.ValidateLocalFilePath(trimmed, ".glb");
            if (validated != null)
            {
                _ = EquipCustomGlbAccessoryAsync(slot, validated);
            }
        }

        private async Task EquipCustomGlbAccessoryAsync(WardrobeLayerSlot slot, string glbPath)
        {
            try
            {
                ModularAccessoryLoadResult res = await _modularLayers.EquipCustomGlbAsync(slot, glbPath);
                if (_host != null && res.Success)
                {
                    _modularLayers.ApplyFabricToActiveLayers(_fabricStudio);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Modular .glb load failed: {ex.Message}");
            }
        }

        internal void ClearModularAccessory(string slotStr)
        {
            if (!TryParseLayerSlot(slotStr, out WardrobeLayerSlot slot)) return;
            _modularLayers.ClearSlot(slot);
        }

        internal void SetDeskChairCollidersEnabled(bool enabled)
        {
            _deskChairCollidersEnabled = enabled;
            UpdateMobileStageColliderPlacement();
        }

        internal bool TryPrepareHoloChalkState(
            string stateJson,
            Shader canvasShaderOverride,
            out HoloChalkBoardRenderData data,
            out Transform parentAnchor)
        {
            data = null;
            parentAnchor = null;
            if (string.IsNullOrWhiteSpace(stateJson) || stateJson.Length > 8192) return false;
            try
            {
                var p = new MobileHoloChalkPayload();
                JsonUtility.FromJsonOverwrite(stateJson, p);
                data = new HoloChalkBoardRenderData
                {
                    Topic = string.IsNullOrWhiteSpace(p.topic) ? "Socratic Debate" : p.topic.Trim(),
                    ProSpeakerName = string.IsNullOrWhiteSpace(p.proSpeaker) ? "Miyuki" : p.proSpeaker.Trim(),
                    ConSpeakerName = string.IsNullOrWhiteSpace(p.conSpeaker) ? "Hana" : p.conSpeaker.Trim(),
                    ProBullets = p.proBullets ?? Array.Empty<string>(),
                    ConBullets = p.conBullets ?? Array.Empty<string>(),
                    ActiveCitation = p.activeCitation ?? string.Empty,
                    SynthesisLine = p.synthesisLine ?? string.Empty,
                    HighlightSide = ParseMobileHighlightSide(p.highlightSide),
                    HighlightBulletIndex = Mathf.Clamp(p.highlightBulletIndex, 0, 2),
                    StatusBadge = string.IsNullOrWhiteSpace(p.statusBadge) ? "SOCRATIC DEBATE" : p.statusBadge.Trim(),
                    ProAccentColor = ParseMobileHexColor(p.proAccentHex, new Color(0.36f, 0.85f, 0.96f, 1f)),
                    ConAccentColor = ParseMobileHexColor(p.conAccentHex, new Color(0.20f, 0.83f, 0.60f, 1f)),
                    IsDuoLayout = p.isDuoLayout
                };
                if (canvasShaderOverride != null)
                {
                    _holoChalkBoard.SetCanvasShaderOverride(canvasShaderOverride);
                }
                parentAnchor = p.isDuoLayout ? null : EnsureMobileHoloChalkAnchor();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Invalid Holo-Chalk JSON: {ex.Message}");
                return false;
            }
        }

        internal void PointAtHoloChalk(string side, int bulletIndex, float durationSec)
        {
            if (!_holoChalkBoard.IsEffectivelyVisible || IsHoloChalkBlocked || _host.IsSevereThermalTier)
            {
                return;
            }
            HoloChalkHighlightSide parsed = ParseMobileHighlightSide(side);
            // In Unity left-handed coordinates, the solo board sits on +X (screen-left):
            // PRO is on the outer +X column (u=0.26 -> further +X), CON is closer to center (u=0.74).
            float glanceX = parsed == HoloChalkHighlightSide.Pro
                ? 0.42f
                : (parsed == HoloChalkHighlightSide.Con ? 0.22f : 0.32f);
            float glanceY = parsed == HoloChalkHighlightSide.Synthesis
                ? -0.08f
                : (0.06f - Mathf.Clamp(bulletIndex, 0, 2) * 0.04f);
            float dur = Mathf.Clamp(durationSec, 0.4f, 4.0f);
            _host.Facial.SetLookAtInternal(new Vector2(glanceX, glanceY), true);
            _holoChalkOwnsLookAt = true;
            _holoChalkLookTimer = dur;
            _host.SetGesture("Nod", dur);
        }

        internal void TickHoloChalk(float dt)
        {
            if (_holoChalkLookTimer > 0f)
            {
                _holoChalkLookTimer = Mathf.Max(0f, _holoChalkLookTimer - dt);
                if (_holoChalkLookTimer <= 0f)
                {
                    ReleaseHoloChalkLookAt();
                }
            }

            UpdateMobileHoloChalkAnchorFraming();
            _holoChalkBoard.SyncVisibility(
                IsHoloChalkBlocked,
                _host.ArWalkAndDepth.ArPassthrough,
                _host.LivePoseAndVrma.IsVrmaActive,
                null,
                dt);
            if (!_holoChalkBoard.IsEffectivelyVisible)
            {
                ReleaseHoloChalkLookAt();
            }
        }

        internal void SyncHoloChalkVisibilityImmediate()
        {
            _holoChalkBoard.SyncVisibility(
                IsHoloChalkBlocked,
                _host.ArWalkAndDepth.ArPassthrough,
                _host.LivePoseAndVrma.IsVrmaActive,
                null,
                0f);
        }

        internal void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                ReleaseHoloChalkLookAt();
                _holoChalkBoard.SyncVisibility(true, _host.ArWalkAndDepth.ArPassthrough, _host.LivePoseAndVrma.IsVrmaActive, null, 0f);
            }
            else
            {
                SyncHoloChalkVisibilityImmediate();
            }
        }

        internal void OnPerformanceTierChanged(bool isSevere)
        {
            if (isSevere)
            {
                ReleaseHoloChalkLookAt();
                _holoChalkBoard.ConfigureResolution(512, 320);
            }
            else
            {
                _holoChalkBoard.ConfigureResolution(ChalkBoardTextureRenderer.DefaultWidth, ChalkBoardTextureRenderer.DefaultHeight);
            }
        }

        internal void OnExternalLookAtTargetSet()
        {
            _holoChalkOwnsLookAt = false;
            _holoChalkLookTimer = 0f;
        }

        internal void ReleaseHoloChalkLookAt()
        {
            _holoChalkLookTimer = 0f;
            if (_holoChalkOwnsLookAt)
            {
                _holoChalkOwnsLookAt = false;
                _host.Facial.SetLookAtInternal(Vector2.zero, false);
            }
        }

        internal void AttachMobileStageCollidersToActiveVrm()
        {
            Vrm10Instance activeVrm = _host.ActiveVrm;
            if (activeVrm == null || activeVrm.SpringBone == null) return;
            EnsureMobileStageCollidersCreated();
            if (!activeVrm.SpringBone.ColliderGroups.Contains(_mobileDeskColliderGroup))
            {
                activeVrm.SpringBone.ColliderGroups.Add(_mobileDeskColliderGroup);
            }
            if (!activeVrm.SpringBone.ColliderGroups.Contains(_mobileChairColliderGroup))
            {
                activeVrm.SpringBone.ColliderGroups.Add(_mobileChairColliderGroup);
            }
            bool modified = false;
            var springs = activeVrm.SpringBone.Springs;
            for (int i = 0; i < springs.Count; i++)
            {
                var spring = springs[i];
                if (spring == null || spring.ColliderGroups == null) continue;
                string lower = (spring.Name ?? string.Empty).ToLowerInvariant();
                bool isBang = lower.Contains("bang") || lower.Contains("ahoge");
                bool isClothOrHair = lower.Contains("skirt") || lower.Contains("ribbon") || lower.Contains("tie") ||
                                     lower.Contains("cord") || lower.Contains("hair") || lower.Contains("cape") ||
                                     lower.Contains("scarf") || lower.Contains("cloth");
                if (!isClothOrHair) continue;
                if (!spring.ColliderGroups.Contains(_mobileDeskColliderGroup))
                {
                    spring.ColliderGroups.Add(_mobileDeskColliderGroup);
                    modified = true;
                }
                if (!isBang && !spring.ColliderGroups.Contains(_mobileChairColliderGroup))
                {
                    spring.ColliderGroups.Add(_mobileChairColliderGroup);
                    modified = true;
                }
            }
            if (modified)
            {
                try
                {
                    activeVrm.Runtime?.SpringBone?.ReconstructSpringBone();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[MiyukiMobileBootstrap] SpringBone reconstruct failed: {ex.Message}");
                }
            }
            UpdateMobileStageColliderPlacement();
        }

        internal void UpdateMobileStageColliderPlacement()
        {
            if (_mobileStageCollidersRoot == null) return;
            string activity = _host.Activity;
            bool seatedActivity =
                string.Equals(activity, "SeatedIdle", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activity, "WorkingFocus", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activity, "SippingTea", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activity, "ChatListening", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase);
            bool engaged = _deskChairCollidersEnabled &&
                           !_host.ArWalkAndDepth.ArPassthrough &&
                           !_host.LivePoseAndVrma.IsVrmaActive &&
                           string.Equals(_host.StageEnv.RoomStage, "Cozy Study Desk", StringComparison.OrdinalIgnoreCase) &&
                           seatedActivity;
            _mobileStageCollidersRoot.transform.position = engaged ? Vector3.zero : new Vector3(0f, -20f, 0f);
        }

        internal void Dispose()
        {
            if (_holoChalkMobileAnchor != null)
            {
                UnityEngine.Object.Destroy(_holoChalkMobileAnchor);
                _holoChalkMobileAnchor = null;
            }
            if (_mobileStageCollidersRoot != null)
            {
                UnityEngine.Object.Destroy(_mobileStageCollidersRoot);
                _mobileStageCollidersRoot = null;
            }
        }

        private Transform EnsureMobileHoloChalkAnchor()
        {
            if (_holoChalkMobileAnchor == null)
            {
                _holoChalkMobileAnchor = new GameObject("MobileHoloChalkAnchor");
            }
            UpdateMobileHoloChalkAnchorFraming();
            return _holoChalkMobileAnchor.transform;
        }

        private void UpdateMobileHoloChalkAnchorFraming()
        {
            if (_holoChalkMobileAnchor == null) return;
            // Lift board from Desktop seated desk height (0.99m) to standing mobile height (~1.28m)
            // and pull horizontally inward on portrait phone screens so it stays inside the viewport.
            Camera mainCamera = _host.MainCamera;
            float aspect = (mainCamera != null && mainCamera.aspect > 0.1f) ? mainCamera.aspect : 0.5f;
            bool portrait = aspect < 0.85f;
            float offsetX = portrait ? -0.22f : -0.04f;
            float offsetY = 0.29f;
            float offsetZ = portrait ? -0.05f : 0.0f;
            _holoChalkMobileAnchor.transform.position = new Vector3(offsetX, offsetY, offsetZ);
            _holoChalkMobileAnchor.transform.localScale = portrait ? new Vector3(0.76f, 0.76f, 0.76f) : Vector3.one;
        }

        private void EnsureMobileStageCollidersCreated()
        {
            if (_mobileStageCollidersRoot != null) return;
            _mobileStageCollidersRoot = new GameObject("MiyukiMobileStageColliders");
            _mobileStageCollidersRoot.transform.position = new Vector3(0f, -20f, 0f);

            var deskGroupGo = new GameObject("CG_StageDeskSurface");
            deskGroupGo.transform.SetParent(_mobileStageCollidersRoot.transform, false);
            _mobileDeskColliderGroup = deskGroupGo.AddComponent<VRM10SpringBoneColliderGroup>();
            _mobileDeskColliderGroup.Name = "CG_StageDeskSurface";
            _mobileDeskColliderGroup.Colliders ??= new List<VRM10SpringBoneCollider>();
            _mobileDeskColliderGroup.Colliders.Add(CreateMobileCapsule(deskGroupGo.transform, "DeskEdge", new Vector3(-0.72f, 0.675f, 0.255f), new Vector3(0.72f, 0.675f, 0.255f), 0.040f));

            var chairGroupGo = new GameObject("CG_StageChairBack");
            chairGroupGo.transform.SetParent(_mobileStageCollidersRoot.transform, false);
            _mobileChairColliderGroup = chairGroupGo.AddComponent<VRM10SpringBoneColliderGroup>();
            _mobileChairColliderGroup.Name = "CG_StageChairBack";
            _mobileChairColliderGroup.Colliders ??= new List<VRM10SpringBoneCollider>();
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairBackLow", new Vector3(-0.18f, 0.68f, -0.255f), new Vector3(0.18f, 0.68f, -0.255f), 0.068f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairBackHigh", new Vector3(-0.18f, 0.90f, -0.280f), new Vector3(0.18f, 0.90f, -0.280f), 0.068f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairSeat", new Vector3(-0.20f, 0.415f, -0.05f), new Vector3(0.20f, 0.415f, -0.05f), 0.035f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairArmL", new Vector3(0.265f, 0.640f, -0.24f), new Vector3(0.265f, 0.640f, 0.02f), 0.042f));
            _mobileChairColliderGroup.Colliders.Add(CreateMobileCapsule(chairGroupGo.transform, "ChairArmR", new Vector3(-0.265f, 0.640f, -0.24f), new Vector3(-0.265f, 0.640f, 0.02f), 0.042f));
        }

        private static VRM10SpringBoneCollider CreateMobileCapsule(Transform parent, string name, Vector3 offset, Vector3 tail, float radius)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var col = go.AddComponent<VRM10SpringBoneCollider>();
            col.ColliderType = VRM10SpringBoneColliderTypes.Capsule;
            col.Offset = offset;
            col.Tail = tail;
            col.Radius = radius;
            return col;
        }

        private static HoloChalkHighlightSide ParseMobileHighlightSide(string raw)
        {
            string norm = (raw ?? string.Empty).Trim().ToLowerInvariant();
            switch (norm)
            {
                case "pro": return HoloChalkHighlightSide.Pro;
                case "con": return HoloChalkHighlightSide.Con;
                case "synthesis": return HoloChalkHighlightSide.Synthesis;
                default: return HoloChalkHighlightSide.None;
            }
        }

        private static Color ParseMobileHexColor(string hex, Color fallback)
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorUtility.TryParseHtmlString(hex.Trim(), out Color parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private static bool TryParseLayerSlot(string raw, out WardrobeLayerSlot slot)
        {
            string norm = (raw ?? string.Empty).Trim().Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            switch (norm)
            {
                case "eyewear": slot = WardrobeLayerSlot.Eyewear; return true;
                case "headwear": slot = WardrobeLayerSlot.Headwear; return true;
                case "neckwear": slot = WardrobeLayerSlot.Neckwear; return true;
                case "shoulders": slot = WardrobeLayerSlot.Shoulders; return true;
                default: slot = WardrobeLayerSlot.Headwear; return false;
            }
        }
    }
}
