using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Frosted-Glass Squad &amp; Shared-Room Modal:
    /// Character Roster Vault CRUD/style cycling, 2-5 dancer Group Dance launcher, and Shared-Room Co-Presence.
    /// </summary>
    internal sealed class RosterAndGroupController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private readonly List<Action> _busUnsubs = new List<Action>(4);
        private RosterLiveConcertSection _liveConcertSection;

        public ActiveDrawer DrawerKind => ActiveDrawer.RosterAndGroup;
        public GameObject RootObject => _ctx?.View?.RosterGroupModalRoot;

        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            RosterGroupModalView v = _ctx?.View?.RosterGroupView;
            if (v == null) return;

            v.CloseButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.SetActiveDrawer(ActiveDrawer.None); });
            v.AddCloneButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); OnAddMixedCloneClicked(); });
            v.ImportVrmButton?.onClick.AddListener(() => OnImportVrmClickedAsync().SafeFireAndForget(nameof(OnImportVrmClickedAsync)));

            v.SquadMinusButton?.onClick.AddListener(() => AdjustSquadCount(-1));
            v.SquadPlusButton?.onClick.AddListener(() => AdjustSquadCount(1));
            v.CanonLagMinusButton?.onClick.AddListener(() => AdjustCanonLag(-0.25f));
            v.CanonLagPlusButton?.onClick.AddListener(() => AdjustCanonLag(0.25f));

            DesktopUiControllerContext.BindButtonDictionary(v.FormationButtons, OnSelectFormation);
            DesktopUiControllerContext.BindButtonDictionary(v.SyncButtons, OnSelectSyncPattern);
            DesktopUiControllerContext.BindButtonDictionary(v.CameraModeButtons, OnSelectCameraMode);

            v.GroupDanceToggleButton?.onClick.AddListener(() => OnToggleGroupDanceClickedAsync().SafeFireAndForget(nameof(OnToggleGroupDanceClickedAsync)));
            v.GroupChatToggleButton?.onClick.AddListener(OnToggleGroupBanterClicked);
            v.CoPresenceToggleButton?.onClick.AddListener(() => OnToggleCoPresenceClickedAsync().SafeFireAndForget(nameof(OnToggleCoPresenceClickedAsync)));

            if (_ctx.EventBus != null)
            {
                Action<CharacterRosterUpdatedEvent> onRoster = _ => SyncFromState();
                Action<GroupRoomStateChangedEvent> onRoom = _ => SyncFromState();
                _ctx.EventBus.Subscribe(onRoster);
                _ctx.EventBus.Subscribe(onRoom);
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onRoster));
                _busUnsubs.Add(() => _ctx.EventBus?.Unsubscribe(onRoom));
            }

            _liveConcertSection = new RosterLiveConcertSection(_ctx);
            _liveConcertSection.Bind(v);
        }

        public void OnActivated()
        {
            SyncFromState();
            _liveConcertSection?.SyncControls();
            _ctx?.View?.RosterGroupModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }
        public void Tick(float dt)
        {
            _liveConcertSection?.Tick();
        }

        public void SyncFromState()
        {
            RosterGroupModalView v = _ctx?.View?.RosterGroupView;
            CharacterRosterService roster = _ctx?.RosterService;
            if (v == null || roster == null) return;

            CharacterRosterStoreDto store = roster.GetSnapshot();
            GroupDanceConfigDto cfg = store.groupConfig ?? new GroupDanceConfigDto();
            bool danceActive = roster.IsGroupDanceActive;
            bool roomActive = roster.IsSharedRoomActive;

            if (v.StatusText != null)
            {
                string mode = danceActive ? $"Group Dance ({roster.ActiveSquadCount})" : (roomActive ? $"Co-Presence ({roster.ActiveSquadCount})" : "Solo");
                v.StatusText.text = $"Mode: {mode}  |  Squad: {cfg.squadCount}  |  {cfg.formation}";
            }
            if (v.SquadCountText != null) v.SquadCountText.text = cfg.squadCount.ToString();
            if (v.CanonLagText != null) v.CanonLagText.text = $"{cfg.canonBeatLag:0.00}b";

            SetDictHighlights(v.FormationButtons, cfg.formation);
            SetDictHighlights(v.SyncButtons, cfg.syncPattern);
            SetDictHighlights(v.CameraModeButtons, cfg.cameraMode);

            if (v.GroupDanceToggleLabel != null) v.GroupDanceToggleLabel.text = danceActive ? "Stop Group Dance" : "Start Group Dance";
            SetButtonHighlight(v.GroupDanceToggleButton, danceActive, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentEmerald);

            bool banterOn = cfg.groupBanterEnabled;
            if (v.GroupChatToggleLabel != null) v.GroupChatToggleLabel.text = banterOn ? "Group Chat: On" : "Group Chat: Off";
            SetButtonHighlight(v.GroupChatToggleButton, banterOn, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);

            if (v.CoPresenceToggleLabel != null) v.CoPresenceToggleLabel.text = roomActive ? "Stop Co-Presence" : "Start Co-Presence";
            SetButtonHighlight(v.CoPresenceToggleButton, roomActive, DesktopUiTheme.AccentDanger, DesktopUiTheme.AccentRose);

            RebuildRosterCards(v, store);
            if (_ctx.View.StudioSquadPillLabel != null)
            {
                _ctx.View.StudioSquadPillLabel.text = danceActive || roomActive ? $"Squad ({roster.ActiveSquadCount})" : "Squad";
            }
            _ctx.UpdateStudioPillDockHighlights();
        }

        private void RebuildRosterCards(RosterGroupModalView v, CharacterRosterStoreDto store)
        {
            if (v.RosterCardsContent == null || _ctx?.Theme == null) return;
            DesktopUiControllerContext.ClearChildren(v.RosterCardsContent);

            var memberSet = new HashSet<string>(store.groupConfig?.rosterMemberIds ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < store.characters.Count; i++)
            {
                CharacterRosterEntryDto c = store.characters[i];
                if (c == null) continue;
                bool isActive = string.Equals(c.characterId, store.activeCharacterId, StringComparison.OrdinalIgnoreCase);
                bool inSquad = memberSet.Contains(c.characterId);

                RectTransform card = DesktopUiTheme.CreateRow($"RosterCard_{i}", v.RosterCardsContent, 4f, 28f);
                HorizontalLayoutGroup cardHlg = card.GetComponent<HorizontalLayoutGroup>();
                if (cardHlg != null) cardHlg.padding = new RectOffset(6, 6, 3, 3);
                Image bg = card.gameObject.AddComponent<Image>();
                bg.sprite = _ctx.Theme.RoundedPanelSprite;
                bg.type = Image.Type.Sliced;
                bg.color = isActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.PanelCardBg;
                LayoutElement le = card.GetComponent<LayoutElement>() ?? card.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 28f;

                string styleTag = c.renderStyleMode == "SemiRealisticPBR" ? "PBR" : (c.renderStyleMode == "AnimeToon" ? "Toon" : "Auto");
                TextMeshProUGUI nameLbl = DesktopUiTheme.CreateText(
                    "Name", card, _ctx.Theme, $"{c.displayName} [{styleTag}]", 10f,
                    isActive ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
                nameLbl.overflowMode = TextOverflowModes.Truncate;
                nameLbl.textWrappingMode = TextWrappingModes.NoWrap;
                nameLbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                string cid = c.characterId;
                Button actBtn = DesktopUiTheme.CreateButton("Activate", card, _ctx.Theme, isActive ? "Active" : "Use", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9f, 44f, 22f, false, out _);
                actBtn.onClick.AddListener(() => OnActivateCharacterAsync(cid).SafeFireAndForget(nameof(OnActivateCharacterAsync)));

                Button styleBtn = DesktopUiTheme.CreateButton("Style", card, _ctx.Theme, "Style", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9f, 42f, 22f, false, out _);
                styleBtn.onClick.AddListener(() => { _ctx.RosterService?.CycleCharacterStyle(cid); SyncFromState(); });

                Button squadBtn = DesktopUiTheme.CreateButton("Squad", card, _ctx.Theme, inSquad ? "In" : "+", inSquad ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9f, 26f, 22f, false, out _);
                squadBtn.onClick.AddListener(() => ToggleSquadMember(cid));

                if (!c.isDefault && !string.Equals(cid, "miyuki_primary", StringComparison.OrdinalIgnoreCase))
                {
                    Button rmBtn = DesktopUiTheme.CreateButton("Del", card, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9f, 22f, 22f, false, out _);
                    rmBtn.onClick.AddListener(() => { _ctx.RosterService?.RemoveCharacter(cid); SyncFromState(); });
                }
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(v.RosterCardsContent);
        }

        private void OnAddMixedCloneClicked()
        {
            CharacterRosterEntryDto created = _ctx?.RosterService?.AddMixedStyleClone();
            SetFeedback(created != null ? $"Added {created.displayName} ({created.renderStyleMode})." : "Roster limit reached.");
            SyncFromState();
        }

        private async Task OnImportVrmClickedAsync()
        {
            if (_ctx?.WindowAdapter == null || _ctx.RosterService == null) return;
            string path = _ctx.WindowAdapter.OpenFileDialog("Import Companion .vrm", "VRM Models (*.vrm)|*.vrm|All Files (*.*)|*.*", "vrm");
            if (string.IsNullOrWhiteSpace(path)) return;
            SetFeedback("Importing .vrm to Roster Vault...");
            CharacterRosterEntryDto imported = await _ctx.RosterService.ImportExternalVrmEntryAsync(path, ct: _ctx.ShutdownToken);
            if (_ctx.IsShutdown) return;
            SetFeedback(imported != null ? $"Imported {imported.displayName}." : "Invalid or rejected .vrm file.");
            SyncFromState();
        }

        private async Task OnActivateCharacterAsync(string characterId)
        {
            if (_ctx?.RosterService == null) return;
            bool ok = await _ctx.RosterService.SetActiveSoloCompanionAsync(characterId, _ctx.ShutdownToken);
            if (_ctx.IsShutdown) return;
            SetFeedback(ok ? $"Switched active companion." : "Failed to switch companion.");
            SyncFromState();
        }

        private void ToggleSquadMember(string characterId)
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            GroupDanceConfigDto cfg = roster.GroupConfig.Clone();
            int idx = cfg.rosterMemberIds.FindIndex(id => string.Equals(id, characterId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && cfg.rosterMemberIds.Count > 1 && idx > 0) cfg.rosterMemberIds.RemoveAt(idx);
            else if (idx < 0 && cfg.rosterMemberIds.Count < 5) cfg.rosterMemberIds.Add(characterId);
            roster.UpdateGroupConfig(cfg);
            SyncFromState();
        }

        private void AdjustSquadCount(int delta)
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            GroupDanceConfigDto cfg = roster.GroupConfig.Clone();
            cfg.squadCount = Math.Clamp(cfg.squadCount + delta, 2, 5);
            if (cfg.squadCount >= 5 && cfg.formation == "Duo") cfg.formation = "VShape";
            else if (cfg.squadCount == 3 && cfg.formation == "Duo") cfg.formation = "Triangle";
            roster.UpdateGroupConfig(cfg);
            SyncFromState();
        }

        private void AdjustCanonLag(float delta)
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            GroupDanceConfigDto cfg = roster.GroupConfig.Clone();
            cfg.canonBeatLag = Mathf.Clamp(cfg.canonBeatLag + delta, 0f, 2.0f);
            roster.UpdateGroupConfig(cfg);
            SyncFromState();
        }

        private void OnSelectFormation(string formation)
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            GroupDanceConfigDto cfg = roster.GroupConfig.Clone();
            cfg.formation = formation;
            if ((formation == "Diamond" || formation == "Line5" || formation == "VShape") && cfg.squadCount < 5) cfg.squadCount = 5;
            else if (formation == "Triangle" && cfg.squadCount < 3) cfg.squadCount = 3;
            roster.UpdateGroupConfig(cfg);
            SyncFromState();
        }

        private void OnSelectSyncPattern(string pattern)
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            GroupDanceConfigDto cfg = roster.GroupConfig.Clone();
            cfg.syncPattern = pattern;
            roster.UpdateGroupConfig(cfg);
            SyncFromState();
        }

        private void OnSelectCameraMode(string cameraMode)
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            GroupDanceConfigDto cfg = roster.GroupConfig.Clone();
            cfg.cameraMode = cameraMode;
            roster.UpdateGroupConfig(cfg);
            SyncFromState();
        }

        private async Task OnToggleGroupDanceClickedAsync()
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            if (roster.IsGroupDanceActive)
            {
                roster.StopGroupDance();
                SetFeedback("Stopped Group Dance.");
            }
            else
            {
                SetFeedback("Launching Group Dance squad...");
                bool ok = await roster.StartGroupDanceAsync(ct: _ctx.ShutdownToken);
                if (_ctx.IsShutdown) return;
                SetFeedback(ok ? "Group Dance active!" : "Could not start Group Dance (check Studio/Avatar).");
            }
            SyncFromState();
        }

        private void OnToggleGroupBanterClicked()
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            bool next = !(roster.GroupConfig?.groupBanterEnabled ?? true);
            roster.SetGroupBanterEnabled(next);
            SetFeedback(next ? "Shared-room group banter enabled." : "Group banter paused.");
            SyncFromState();
        }

        private async Task OnToggleCoPresenceClickedAsync()
        {
            CharacterRosterService roster = _ctx?.RosterService;
            if (roster == null) return;
            if (roster.IsSharedRoomActive)
            {
                roster.StopSharedRoom();
                SetFeedback("Returned to solo study mode.");
            }
            else
            {
                SetFeedback("Spawning Shared-Room companions...");
                bool ok = await roster.StartSharedRoomAsync(_ctx.ShutdownToken);
                if (_ctx.IsShutdown) return;
                SetFeedback(ok ? "Shared-Room Co-Presence active! Open Chat to banter." : "Co-Presence unavailable.");
            }
            SyncFromState();
        }

        private void SetFeedback(string message)
        {
            if (_ctx?.View?.RosterGroupView?.FeedbackText != null)
                _ctx.View.RosterGroupView.FeedbackText.text = message ?? string.Empty;
        }

        private static void SetButtonHighlight(Button btn, bool active, Color activeText, Color inactiveText)
        {
            if (btn == null) return;
            if (btn.targetGraphic != null) btn.targetGraphic.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            TextMeshProUGUI lbl = btn.GetComponentInChildren<TextMeshProUGUI>();
            if (lbl != null) lbl.color = active ? activeText : inactiveText;
        }

        private static void SetDictHighlights(Dictionary<string, Button> buttons, string activeKey)
        {
            if (buttons == null) return;
            foreach (var kvp in buttons)
            {
                bool active = string.Equals(kvp.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                SetButtonHighlight(kvp.Value, active, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            }
        }

        public void Dispose()
        {
            _liveConcertSection?.Dispose();
            _liveConcertSection = null;
            for (int i = 0; i < _busUnsubs.Count; i++) _busUnsubs[i]?.Invoke();
            _busUnsubs.Clear();
        }
    }
}
