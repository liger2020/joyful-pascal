using System.Collections.Generic;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Voice;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Studio Mini Music Bar, Expandable Playlist Modal, shuffle/loop/favorite state,
    /// and music volume slider.
    /// </summary>
    internal sealed class PlaylistSoundscapeController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;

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
        }

        public void OnActivated()
        {
            UpdateMusicControls();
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
            RebuildPlaylistTracks();
        }

        public void Tick(float dt) { }
        public void Dispose() { }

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
    }
}
