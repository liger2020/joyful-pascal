using System;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Avatar
{
    public readonly struct WardrobeChangedEvent
    {
        public readonly MiyukiOutfitId OutfitId;
        public readonly bool GlassesEnabled;
        public readonly bool HeadphonesEnabled;
        public readonly bool SmartAutoAttireEnabled;

        public WardrobeChangedEvent(
            MiyukiOutfitId outfitId,
            bool glassesEnabled,
            bool headphonesEnabled,
            bool smartAutoAttireEnabled)
        {
            OutfitId = outfitId;
            GlassesEnabled = glassesEnabled;
            HeadphonesEnabled = headphonesEnabled;
            SmartAutoAttireEnabled = smartAutoAttireEnabled;
        }
    }

    public static class DesktopCompanionEventAdapters
    {
        public static void BindEventBus(this MiyukiActivityController controller, CompanionEventBus eventBus)
        {
            if (controller == null) return;
            var relay = controller.GetComponent<DesktopActivityEventBusRelay>();
            if (relay == null)
            {
                relay = controller.gameObject.AddComponent<DesktopActivityEventBusRelay>();
                relay.hideFlags = HideFlags.HideAndDontSave;
            }
            relay.Bind(controller, eventBus);
        }

        public static void UnbindEventBus(this MiyukiActivityController controller)
        {
            if (controller == null) return;
            var relay = controller.GetComponent<DesktopActivityEventBusRelay>();
            relay?.Unbind();
        }

        public static void BindEventBus(this MiyukiWardrobeController controller, CompanionEventBus eventBus)
        {
            if (controller == null) return;
            var relay = controller.GetComponent<DesktopWardrobeEventBusRelay>();
            if (relay == null)
            {
                relay = controller.gameObject.AddComponent<DesktopWardrobeEventBusRelay>();
                relay.hideFlags = HideFlags.HideAndDontSave;
            }
            relay.Bind(controller, eventBus);
        }

        public static void UnbindEventBus(this MiyukiWardrobeController controller)
        {
            if (controller == null) return;
            var relay = controller.GetComponent<DesktopWardrobeEventBusRelay>();
            relay?.Unbind();
        }

        public static void ApplyFromSettings(this MiyukiWardrobeController controller, DesktopSettingsDto settings)
        {
            if (controller == null || settings == null) return;
            controller.ApplySettingsState(
                settings.activeOutfitId,
                settings.accessoryGlassesEnabled,
                settings.accessoryHeadphonesEnabled,
                settings.smartAutoAttireEnabled);
        }

        public static void WriteToSettings(this MiyukiWardrobeController controller, DesktopSettingsDto settings)
        {
            if (controller == null || settings == null) return;
            settings.activeOutfitId = controller.CurrentOutfitKey;
            settings.accessoryGlassesEnabled = controller.GlassesEnabled;
            settings.accessoryHeadphonesEnabled = controller.HeadphonesEnabled;
            settings.smartAutoAttireEnabled = controller.SmartAutoAttireEnabled;
        }

        [DisallowMultipleComponent]
        private sealed class DesktopActivityEventBusRelay : MonoBehaviour
        {
            private MiyukiActivityController _owner;
            private CompanionEventBus _eventBus;

            public void Bind(MiyukiActivityController owner, CompanionEventBus eventBus)
            {
                Unbind();
                _owner = owner;
                _eventBus = eventBus;
                if (_owner == null) return;

                _owner.OnFoleyRequested += HandleFoleyRequested;
                if (_eventBus != null)
                {
                    _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                }
            }

            public void Unbind()
            {
                if (_eventBus != null)
                {
                    _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                    _eventBus = null;
                }
                if (_owner != null)
                {
                    _owner.OnFoleyRequested -= HandleFoleyRequested;
                }
            }

            private void OnDestroy()
            {
                Unbind();
                _owner = null;
            }

            private void HandleFoleyRequested(MiyukiFoleyKind kind, float volume)
            {
                if (_eventBus == null) return;
                FoleyCategory category = kind switch
                {
                    MiyukiFoleyKind.Keystroke => FoleyCategory.Keystroke,
                    MiyukiFoleyKind.TeacupClink => FoleyCategory.TeacupClink,
                    MiyukiFoleyKind.WardrobeShimmer => FoleyCategory.WardrobeShimmer,
                    _ => FoleyCategory.SleeveRustle
                };
                _eventBus.Publish(new FoleyRequestedEvent(category, volume));
            }

            private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
            {
                if (_owner == null) return;
                switch (evt.Phase)
                {
                    case PomodoroPhase.FocusWork:
                        _owner.SetActivity(evt.IsPaused ? MiyukiActivityState.SeatedIdle : MiyukiActivityState.WorkingFocus);
                        break;
                    case PomodoroPhase.ShortBreak:
                    case PomodoroPhase.LongBreak:
                        _owner.SetActivity(MiyukiActivityState.BreakStretch);
                        break;
                    default:
                        _owner.SetActivity(MiyukiActivityState.SeatedIdle);
                        break;
                }
            }
        }

        [DisallowMultipleComponent]
        private sealed class DesktopWardrobeEventBusRelay : MonoBehaviour
        {
            private MiyukiWardrobeController _owner;
            private CompanionEventBus _eventBus;
            private MiyukiEnvironmentDirector _envDirector;

            public void Bind(MiyukiWardrobeController owner, CompanionEventBus eventBus)
            {
                Unbind();
                _owner = owner;
                _eventBus = eventBus;
                if (_owner == null) return;

                _owner.OnWardrobeChanged += HandleWardrobeChanged;
                _owner.OnShimmerFoleyRequested += HandleShimmerFoleyRequested;

                if (_eventBus != null)
                {
                    _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                    _eventBus.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
                    _eventBus.Subscribe<SoundscapeStateChangedEvent>(HandleSoundscapeStateChanged);
                }

                var bridge = _owner.GetComponent<MiyukiUnityBridge>()
                    ?? _owner.GetComponentInParent<MiyukiUnityBridge>()
                    ?? FindAnyObjectByType<MiyukiUnityBridge>();
                _envDirector = bridge?.EnvironmentDirector ?? FindAnyObjectByType<MiyukiEnvironmentDirector>();
                if (_envDirector != null)
                {
                    _envDirector.OnWorkPeriodChanged += HandleWorkPeriodChanged;
                    _owner.UpdateExternalAutoAttireContext(
                        isNightPeriod: _envDirector.ResolvedWorkPeriod == WorkPeriod.Night,
                        evaluateNow: false);
                }
            }

            public void Unbind()
            {
                if (_eventBus != null)
                {
                    _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                    _eventBus.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
                    _eventBus.Unsubscribe<SoundscapeStateChangedEvent>(HandleSoundscapeStateChanged);
                    _eventBus = null;
                }
                if (_envDirector != null)
                {
                    _envDirector.OnWorkPeriodChanged -= HandleWorkPeriodChanged;
                    _envDirector = null;
                }
                if (_owner != null)
                {
                    _owner.OnWardrobeChanged -= HandleWardrobeChanged;
                    _owner.OnShimmerFoleyRequested -= HandleShimmerFoleyRequested;
                }
            }

            private void OnDestroy()
            {
                Unbind();
                _owner = null;
            }

            private void HandleWardrobeChanged(
                MiyukiOutfitId outfitId,
                bool glassesEnabled,
                bool headphonesEnabled,
                bool smartAutoAttireEnabled)
            {
                _eventBus?.Publish(new WardrobeChangedEvent(
                    outfitId,
                    glassesEnabled,
                    headphonesEnabled,
                    smartAutoAttireEnabled));
            }

            private void HandleShimmerFoleyRequested(MiyukiFoleyKind kind, float volume)
            {
                if (_eventBus == null) return;
                _eventBus.Publish(new FoleyRequestedEvent(FoleyCategory.WardrobeShimmer, volume));
            }

            private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
            {
                bool focusActive = evt.Phase == PomodoroPhase.FocusWork && !evt.IsPaused;
                _owner?.UpdateExternalAutoAttireContext(
                    isPomodoroFocusActive: focusActive,
                    evaluateNow: focusActive,
                    playShimmerFx: false);
            }

            private void HandleAsmrSpatialModeChanged(AsmrSpatialModeChangedEvent evt)
            {
                _owner?.UpdateExternalAutoAttireContext(
                    isSpatialAsmrActive: evt.Enabled,
                    evaluateNow: evt.Enabled,
                    playShimmerFx: false);
            }

            private void HandleSoundscapeStateChanged(SoundscapeStateChangedEvent evt)
            {
                _owner?.UpdateExternalAutoAttireContext(
                    isMusicPlaying: evt.IsPlaying,
                    evaluateNow: evt.IsPlaying,
                    playShimmerFx: false);
            }

            private void HandleWorkPeriodChanged(WorkPeriod period)
            {
                WorkPeriod resolved = _envDirector != null ? _envDirector.ResolvedWorkPeriod : period;
                _owner?.UpdateExternalAutoAttireContext(
                    isNightPeriod: resolved == WorkPeriod.Night,
                    evaluateNow: true,
                    playShimmerFx: true);
            }
        }
    }
}
