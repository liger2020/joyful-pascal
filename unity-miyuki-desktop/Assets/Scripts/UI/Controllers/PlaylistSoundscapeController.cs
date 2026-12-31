using System;
using System.Collections.Generic;
using System.Globalization;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Voice;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Studio Mini Music Bar, Expandable Playlist Modal, Singing / Karaoke Mode card,
    /// shuffle/loop/favorite state, and music volume slider.
    /// </summary>
    internal sealed class PlaylistSoundscapeController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private Action<SingingStateChangedEvent> _singingHandler;
        private PlaylistSleepSanctuarySection _sleepSanctuarySection;
        private PlaylistSingingV2Section _singingV2Section;

        public ActiveDrawer DrawerKind => ActiveDrawer.Playlist;
        public GameObject RootObject => _ctx?.View?.PlaylistModalRoot;

        /// <summary>
        /// Binds Mini Music Bar and Playlist Modal controls.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            // Mini Music Bar
            view.MiniMusicPrevButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.SoundscapeMixer?.PreviousTrack(autoPlay: true); });
            view.MiniMusicPlayPauseButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.SoundscapeMixer?.TogglePlayPause(); });
            view.MiniMusicNextButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.SoundscapeMixer?.NextTrack(autoPlay: true); });
            view.MiniMusicFavButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); OnToggleCurrentTrackFavorite(); });
            view.MiniMusicPlaylistButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.ToggleDrawer(ActiveDrawer.Playlist); });

            // Playlist Modal
            view.PlaylistCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.PlaylistShuffleButton?.onClick.AddListener(() =>
            {
                if (_ctx.SoundscapeMixer == null) return;
                _ctx.SoundscapeMixer.SetShuffle(!_ctx.SoundscapeMixer.IsShuffleEnabled);
                PersistSoundscapeSettings();
            });
            view.PlaylistLoopButton?.onClick.AddListener(() =>
            {
                if (_ctx.SoundscapeMixer == null) return;
                _ctx.SoundscapeMixer.CycleLoopMode();
                PersistSoundscapeSettings();
            });
            view.PlaylistRescanButton?.onClick.AddListener(() =>
            {
                _ctx.SoundscapeMixer?.RefreshLocalTracks();
                RebuildPlaylistTracks();
            });
            view.PlaylistVolumeSlider?.onValueChanged.AddListener(v =>
            {
                if (view.PlaylistVolumeValueText != null) view.PlaylistVolumeValueText.text = v.ToString("0.00");
                if (_ctx.SuppressUiEvents || _ctx.SoundscapeMixer == null) return;
                _ctx.SoundscapeMixer.SetMusicVolume(v);
                PersistSoundscapeSettings();
            });
            view.PlaylistDanceButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.OnToggleDanceMode?.Invoke(); });
            view.PlaylistDanceStageButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.OnToggleDanceStage?.Invoke(); });
            view.PlaylistDanceImportButton?.onClick.AddListener(() =>
            {
                if (_ctx.OnImportExternalDanceAsync != null)
                {
                    _ctx.OnImportExternalDanceAsync().SafeFireAndForget("ImportExternalDance");
                }
            });

            // Singing / Karaoke Mode Card
            Release30DUiView r30d = view.Release30DView;
            if (r30d != null)
            {
                DesktopUiControllerContext.BindButtonDictionary(r30d.SingingSongButtons, songId =>
                {
                    _ctx.ResetPointerIdle();
                    _ctx.SingingService?.SelectSong(songId);
                    UpdateSingingControls();
                });
                r30d.SingingImportLrcButton?.onClick.AddListener(OnImportLrcClicked);
                r30d.SingingToggleButton?.onClick.AddListener(OnToggleSingingClicked);
            }

            if (_ctx.EventBus != null)
            {
                _singingHandler = _ =>
                {
                    if (_ctx != null && !_ctx.IsShutdown) UpdateSingingControls();
                };
                _ctx.EventBus.Subscribe(_singingHandler);
            }

            _sleepSanctuarySection = new PlaylistSleepSanctuarySection(_ctx);
            _sleepSanctuarySection.Bind(view);

            _singingV2Section = new PlaylistSingingV2Section(_ctx);
            _singingV2Section.Bind(view);
        }

        public void OnActivated()
        {
            UpdateMusicControls();
            UpdateSingingControls();
            _singingV2Section?.SyncControls();
            _sleepSanctuarySection?.SyncControls();
            RebuildPlaylistTracks();
            _ctx?.View?.PlaylistModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncVolumeAndMusicControls()
        {
            DesktopUiView view = _ctx?.View;
            if (view != null && _ctx.DesktopSettings != null)
            {
                bool prevSuppress = _ctx.SuppressUiEvents;
                _ctx.SuppressUiEvents = true;
                try
                {
                    if (view.PlaylistVolumeSlider != null) view.PlaylistVolumeSlider.value = _ctx.DesktopSettings.musicVolume;
                    if (view.PlaylistVolumeValueText != null) view.PlaylistVolumeValueText.text = _ctx.DesktopSettings.musicVolume.ToString("0.00");
                }
                finally
                {
                    _ctx.SuppressUiEvents = prevSuppress;
                }
            }
            UpdateMusicControls();
        }

        public void SyncFromState()
        {
            SyncVolumeAndMusicControls();
            UpdateSingingControls();
            _singingV2Section?.SyncControls();
            _sleepSanctuarySection?.SyncControls();
            RebuildPlaylistTracks();
        }

        public void Tick(float dt)
        {
            _sleepSanctuarySection?.Tick();
            _singingV2Section?.Tick();
            if (_ctx?.SingingService != null && _ctx.SingingService.IsSinging &&
                _ctx.ActiveDrawer == ActiveDrawer.Playlist)
            {
                UpdateSingingControls();
            }
        }

        public void Dispose()
        {
            _singingV2Section?.Dispose();
            _singingV2Section = null;
            _sleepSanctuarySection?.Dispose();
            _sleepSanctuarySection = null;
            if (_singingHandler != null && _ctx?.EventBus != null)
            {
                _ctx.EventBus.Unsubscribe(_singingHandler);
            }
            _singingHandler = null;
        }

        public void HandleSoundscapeStateChanged(SoundscapeStateChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            UpdateMusicControls();
            RebuildPlaylistTracks();
        }

        public void UpdateMusicControls()
        {
            DesktopUiView view = _ctx?.View;
            MiyukiSoundscapeMixer mixer = _ctx?.SoundscapeMixer;
            if (view == null) return;

            SoundscapeTrackInfo track = mixer?.ActiveTrack;
            bool playing = mixer != null && mixer.IsPlaying;

            if (view.MiniMusicTitleText != null)
            {
                view.MiniMusicTitleText.text = track != null ? track.Title : "Moonlit Study Rhodes";
            }
            if (view.MiniMusicSubText != null)
            {
                string artist = track != null ? track.Artist : "Miyuki Lo-Fi";
                string status = playing ? (mixer.IsDucking ? "Ducked" : "Playing") : "Paused";
                view.MiniMusicSubText.text = $"{artist}  •  {status}";
            }
            if (view.MiniMusicPlayPauseLabel != null)
            {
                view.MiniMusicPlayPauseLabel.text = playing ? "Pause" : "Play";
                if (view.MiniMusicPlayPauseIcon != null)
                {
                    view.MiniMusicPlayPauseIcon.sprite = UiVectorIconFactory.GetIcon(playing ? "Pause" : "Play");
                }
            }
            if (view.MiniMusicFavLabel != null)
            {
                bool fav = track != null && track.IsFavorite;
                view.MiniMusicFavLabel.text = string.Empty;
                view.MiniMusicFavLabel.color = fav ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted;
                if (view.MiniMusicFavIcon != null)
                {
                    view.MiniMusicFavIcon.color = fav ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted;
                }
            }
            if (view.PlaylistShuffleLabel != null)
            {
                bool shuf = mixer != null && mixer.IsShuffleEnabled;
                view.PlaylistShuffleLabel.text = shuf ? "Shuffle: On" : "Shuffle: Off";
            }
            if (view.PlaylistLoopLabel != null)
            {
                SoundscapeLoopMode lm = mixer != null ? mixer.LoopMode : SoundscapeLoopMode.Playlist;
                view.PlaylistLoopLabel.text = $"Loop: {lm}";
            }
        }

        public void RebuildPlaylistTracks()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.PlaylistTracksContent == null || _ctx.Theme == null) return;
            DesktopUiControllerContext.ClearChildren(view.PlaylistTracksContent);
            if (_ctx.SoundscapeMixer == null) return;

            IReadOnlyList<SoundscapeTrackInfo> tracks = _ctx.SoundscapeMixer.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                int idx = i;
                SoundscapeTrackInfo t = tracks[i];
                bool isActive = i == _ctx.SoundscapeMixer.ActiveTrackIndex;

                RectTransform row = DesktopUiTheme.CreateRow($"TrackRow_{i}", view.PlaylistTracksContent, 4f, 26f);
                Button playBtn = DesktopUiTheme.CreateButton(
                    $"TrackBtn_{i}",
                    row,
                    _ctx.Theme,
                    t.Title,
                    isActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    isActive ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary,
                    11f,
                    null,
                    24f,
                    false,
                    out _);
                playBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                playBtn.onClick.AddListener(() => _ctx.SoundscapeMixer.SelectTrack(idx, autoPlay: true));

                string trackId = t.Id;
                Button favBtn = DesktopUiTheme.CreateButton(
                    $"Fav_{i}",
                    row,
                    _ctx.Theme,
                    string.Empty,
                    DesktopUiTheme.ButtonBg,
                    t.IsFavorite ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted,
                    12f,
                    26f,
                    24f,
                    true,
                    out _);
                UiVectorIconFactory.AttachIconToButton(favBtn, "Heart", t.IsFavorite ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted, 12f, iconOnly: true);
                favBtn.onClick.AddListener(() =>
                {
                    _ctx.SoundscapeMixer.ToggleFavorite(trackId);
                    PersistSoundscapeSettings();
                });
            }
        }

        private void OnToggleCurrentTrackFavorite()
        {
            if (_ctx?.SoundscapeMixer?.ActiveTrack == null) return;
            _ctx.SoundscapeMixer.ToggleFavorite(_ctx.SoundscapeMixer.ActiveTrack.Id);
            PersistSoundscapeSettings();
        }

        private void PersistSoundscapeSettings()
        {
            if (_ctx?.DesktopSettings == null || _ctx.SoundscapeMixer == null) return;
            _ctx.SoundscapeMixer.WriteToSettings(_ctx.DesktopSettings);
            _ctx.SaveDesktopSettings();
        }

        private void OnImportLrcClicked()
        {
            MiyukiSingingService singing = _ctx?.SingingService;
            if (singing == null) return;
            _ctx.ResetPointerIdle();
            string path = _ctx.WindowAdapter?.OpenFileDialog(
                "Import Karaoke Lyrics (.lrc / .json)",
                "Lyric & Timeline Files (*.lrc;*.json)|*.lrc;*.json|All Files (*.*)|*.*",
                "lrc");
            if (string.IsNullOrWhiteSpace(path)) return;

            bool ok = singing.LoadCustomLyricOrTimelineFile(path);
            if (!ok)
            {
                Release30DUiView r30d = _ctx?.View?.Release30DView;
                if (r30d?.SingingStatusText != null)
                {
                    r30d.SingingStatusText.text = "Could not import .lrc/.json lyric file.";
                    r30d.SingingStatusText.color = DesktopUiTheme.AccentDanger;
                }
                return;
            }
            UpdateSingingControls();
        }

        private void OnToggleSingingClicked()
        {
            MiyukiSingingService singing = _ctx?.SingingService;
            if (singing == null) return;
            _ctx.ResetPointerIdle();
            if (singing.IsSinging) singing.StopSinging();
            else singing.StartSinging(singing.State.ActiveSongId, syncBackingTrack: true);
            UpdateSingingControls();
        }

        public void UpdateSingingControls()
        {
            Release30DUiView r30d = _ctx?.View?.Release30DView;
            MiyukiSingingService singing = _ctx?.SingingService;
            if (r30d == null) return;

            SingingState st = singing?.State;
            bool active = st != null && st.IsSinging;
            string songId = st != null ? st.ActiveSongId : MiyukiSingingService.CrystalIdolChorusId;
            DesktopUiControllerContext.HighlightButtonDictionary(r30d.SingingSongButtons, songId);

            if (r30d.SingingToggleLabel != null)
            {
                r30d.SingingToggleLabel.text = active ? "Stop" : "Sing";
            }
            CreativeStudioController.SetButtonHighlight(
                r30d.SingingToggleButton,
                active,
                DesktopUiTheme.AccentDanger,
                DesktopUiTheme.AccentEmerald);

            if (r30d.SingingLyricLineText != null && st != null)
            {
                r30d.SingingLyricLineText.text = string.IsNullOrEmpty(st.CurrentLyricLine)
                    ? "♪ Ready for vocal showcase ♪"
                    : st.CurrentLyricLine;
                r30d.SingingLyricLineText.color = active ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
            }
            if (r30d.SingingNextLyricLineText != null && st != null)
            {
                bool hasNext = !string.IsNullOrWhiteSpace(st.NextLyricLine);
                r30d.SingingNextLyricLineText.gameObject.SetActive(hasNext);
                if (hasNext)
                {
                    r30d.SingingNextLyricLineText.text = $"Next: {st.NextLyricLine}";
                }
            }
            if (r30d.SingingStatusText != null && st != null)
            {
                string visemeInfo = active && !string.IsNullOrEmpty(st.ActiveViseme)
                    ? $" • Viseme: {st.ActiveViseme} ({st.ActiveVisemeWeight.ToString("0.00", CultureInfo.InvariantCulture)})"
                    : string.Empty;
                r30d.SingingStatusText.text = st.StatusMessage + visemeInfo;
                r30d.SingingStatusText.color = active ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextMuted;
            }
        }
    }
}
