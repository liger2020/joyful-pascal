using System;
using System.Globalization;
using System.Threading;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator controller owned by <see cref="WatchAlongRagController"/> binding
    /// Feature #20 (C9) Bilingual EN-JA Roleplay &amp; Lyric-Shadowing Theater (Tab 4).
    /// Resolves <see cref="BilingualTheaterService"/> via <c>CompanionContext.TryGetService</c>
    /// so DesktopCompanionUi, DesktopUiControllerContext, and WatchAlongRagController stay under all ceilings.
    /// </summary>
    internal sealed class BilingualTheaterController : IDisposable
    {
        private DesktopUiControllerContext _ctx;
        private BilingualTheaterUiView _ui;
        private int _dirtyFlag;
        private bool _drawerShifted;
        private bool _subscribed;
        private bool _disposed;

        private BilingualTheaterService ResolveService()
        {
            BilingualTheaterService svc = null;
            _ctx?.CompanionContext?.TryGetService(out svc);
            return svc;
        }

        public void Bind(DesktopUiControllerContext ctx, BilingualTheaterUiView ui)
        {
            _ctx = ctx;
            _ui = ui;
            if (ctx == null || ui == null) return;

            ui.ModeRoleplayButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.SetMode(BilingualTheaterMode.Roleplay);
                SyncFromState();
            });
            ui.ModeLyricButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.SetMode(BilingualTheaterMode.LyricShadow);
                SyncFromState();
            });
            ui.CycleScenarioButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.CycleScenarioInActiveMode();
                SyncFromState();
            });

            foreach (var kvp in ui.SpeedButtons)
            {
                float speed = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    _ctx.ResetPointerIdle();
                    ResolveService()?.SetReplaySpeed(speed);
                    SyncFromState();
                });
            }

            ui.ListenButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.PlayCurrentLine(slowReplay: false);
                SyncFromState();
            });
            ui.SlowReplayButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.PlayCurrentLine(slowReplay: true);
                SyncFromState();
            });
            ui.ShadowMicButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.ArmShadowMic();
                SyncFromState();
            });
            ui.NextTurnButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.NextLine();
                SyncFromState();
            });

            ui.ToggleFuriganaButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                BilingualTheaterService svc = ResolveService();
                if (svc != null) svc.SetDisplayOptions(showFurigana: !svc.GetStateSnapshot().showFurigana);
                SyncFromState();
            });
            ui.ToggleRomajiButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                BilingualTheaterService svc = ResolveService();
                if (svc != null) svc.SetDisplayOptions(showRomaji: !svc.GetStateSnapshot().showRomaji);
                SyncFromState();
            });
            ui.ToggleHoloChalkButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                BilingualTheaterService svc = ResolveService();
                if (svc != null) svc.SetDisplayOptions(showHoloChalk: !svc.GetStateSnapshot().showHoloChalk);
                SyncFromState();
            });

            ui.ExportFsrsButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.ExportCurrentPhraseToFsrs();
                SyncFromState();
            });
            ui.DrillDueButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                ResolveService()?.DrillNextDueFsrsPhrase();
                SyncFromState();
            });

            if (!_subscribed && _ctx.EventBus != null)
            {
                _ctx.EventBus.Subscribe<BilingualTheaterStateChangedEvent>(OnTheaterStateChanged);
                _subscribed = true;
            }
        }

        public void OnTabActivated()
        {
            BilingualTheaterService svc = ResolveService();
            if (svc != null && !svc.IsActive)
            {
                svc.OpenScenario();
            }
            if (svc != null)
            {
                svc.SetDrawerOpen(true);
                _drawerShifted = true;
            }
            SyncFromState();
        }

        public void Tick()
        {
            if (_drawerShifted && (_ctx == null || _ctx.ActiveDrawer != ActiveDrawer.WatchAlongAndRag))
            {
                _drawerShifted = false;
                ResolveService()?.SetDrawerOpen(false);
            }
            if (Interlocked.Exchange(ref _dirtyFlag, 0) != 0)
            {
                SyncFromState();
            }
        }

        public void SyncFromState()
        {
            if (_disposed || _ui == null) return;
            BilingualTheaterService svc = ResolveService();
            if (svc == null) return;

            BilingualTheaterStateDto prefs = svc.GetStateSnapshot();
            BilingualTheaterScenario scen = svc.ActiveScenario ?? BilingualTheaterCatalog.Scenarios[0];
            BilingualTheaterLine line = svc.CurrentLine;
            int turnNum = Math.Clamp(svc.LineIndex, 0, Math.Max(0, scen.Lines.Length - 1)) + 1;

            CreativeStudioController.SetButtonHighlight(_ui.ModeRoleplayButton, scen.Mode == BilingualTheaterMode.Roleplay, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            CreativeStudioController.SetButtonHighlight(_ui.ModeLyricButton, scen.Mode == BilingualTheaterMode.LyricShadow, DesktopUiTheme.AccentRose, DesktopUiTheme.TextPrimary);

            if (_ui.CycleScenarioLabel != null)
                _ui.CycleScenarioLabel.text = $"Scene: {scen.Title} ({scen.DifficultyTag})  >";

            if (_ui.TurnHeaderText != null)
                _ui.TurnHeaderText.text = $"TURN {turnNum}/{scen.Lines.Length} · {line.SpeakerRole} · {line.DifficultyTag} · {line.AccentPattern}";

            if (_ui.FuriganaText != null)
            {
                _ui.FuriganaText.gameObject.SetActive(prefs.showFurigana);
                _ui.FuriganaText.text = line.JaFurigana;
            }
            if (_ui.KanjiText != null) _ui.KanjiText.text = line.JaKanji;

            if (_ui.RomajiAndRibbonText != null)
            {
                _ui.RomajiAndRibbonText.text = prefs.showRomaji
                    ? $"{line.Romaji}  {line.FormatTargetPitchRibbon()}"
                    : $"Pitch Ribbon: {line.FormatTargetPitchRibbon()}";
            }
            if (_ui.EnglishGlossText != null) _ui.EnglishGlossText.text = $"EN: {line.EnText}";

            foreach (var kvp in _ui.SpeedButtons)
            {
                bool active = Mathf.Abs(kvp.Key - prefs.replaySpeed) < 0.04f;
                CreativeStudioController.SetButtonHighlight(kvp.Value, active, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextPrimary);
            }

            bool armed = svc.IsShadowMicArmed;
            CreativeStudioController.SetButtonHighlight(_ui.ShadowMicButton, armed, DesktopUiTheme.AccentRose, DesktopUiTheme.TextPrimary);

            if (_ui.ToggleFuriganaLabel != null) _ui.ToggleFuriganaLabel.text = prefs.showFurigana ? "Furigana: On" : "Furigana: Off";
            CreativeStudioController.SetButtonHighlight(_ui.ToggleFuriganaButton, prefs.showFurigana, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);

            if (_ui.ToggleRomajiLabel != null) _ui.ToggleRomajiLabel.text = prefs.showRomaji ? "Romaji: On" : "Romaji: Off";
            CreativeStudioController.SetButtonHighlight(_ui.ToggleRomajiButton, prefs.showRomaji, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);

            if (_ui.ToggleHoloChalkLabel != null) _ui.ToggleHoloChalkLabel.text = prefs.showHoloChalk ? "3D Chalk: On" : "3D Chalk: Off";
            CreativeStudioController.SetButtonHighlight(_ui.ToggleHoloChalkButton, prefs.showHoloChalk, DesktopUiTheme.AccentEmerald, DesktopUiTheme.TextMuted);

            BilingualShadowingScore? score = svc.LastScore;
            if (_ui.ScoreSummaryText != null)
            {
                if (score.HasValue)
                {
                    _ui.ScoreSummaryText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "Score {0}% · Pitch {1}% {2} · Timing {3}%",
                        score.Value.OverallScore0100,
                        score.Value.PitchContourScore0100,
                        score.Value.DetectedContour,
                        score.Value.TimingScore0100);
                    _ui.ScoreSummaryText.color = score.Value.OverallScore0100 >= 80
                        ? DesktopUiTheme.AccentEmerald
                        : DesktopUiTheme.AccentAmber;
                }
                else
                {
                    _ui.ScoreSummaryText.text = $"Phase: {svc.Phase} · RAM-Only Pitch Accent & Timing Ready";
                    _ui.ScoreSummaryText.color = DesktopUiTheme.AccentCyan;
                }
            }

            if (_ui.CoachingAndEchoText != null)
            {
                if (score.HasValue && score.Value.EchoRiskDetected)
                {
                    _ui.CoachingAndEchoText.text = $"{score.Value.EchoAdvisory} — {score.Value.CoachingFeedback}";
                    _ui.CoachingAndEchoText.color = DesktopUiTheme.AccentAmber;
                }
                else if (score.HasValue)
                {
                    _ui.CoachingAndEchoText.text = score.Value.CoachingFeedback;
                    _ui.CoachingAndEchoText.color = DesktopUiTheme.TextPrimary;
                }
                else
                {
                    _ui.CoachingAndEchoText.text = svc.StatusMessage;
                    _ui.CoachingAndEchoText.color = DesktopUiTheme.TextMuted;
                }
            }
        }

        private void OnTheaterStateChanged(BilingualTheaterStateChangedEvent _)
        {
            if (!_disposed) Interlocked.Exchange(ref _dirtyFlag, 1);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_drawerShifted)
            {
                _drawerShifted = false;
                ResolveService()?.SetDrawerOpen(false);
            }
            if (_subscribed && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe<BilingualTheaterStateChangedEvent>(OnTheaterStateChanged);
            }
            _subscribed = false;
        }
    }
}
