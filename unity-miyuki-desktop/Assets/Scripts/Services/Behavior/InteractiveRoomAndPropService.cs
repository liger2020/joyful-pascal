using System;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Bridges Phase 1B interactive 3D props, clickable room objects, and anchor navigation events
    /// from <see cref="MiyukiUnityBridge"/> to <see cref="MiyukiSoundscapeMixer"/> (foley + radio track control),
    /// <see cref="TactileReactionService"/> (debounced live LLM + bilingual offline reactions), and
    /// <see cref="CompanionEventBus"/>.
    /// </summary>
    public sealed class InteractiveRoomAndPropService : IDisposable
    {
        private readonly MiyukiUnityBridge _bridge;
        private readonly MiyukiSoundscapeMixer _soundscapeMixer;
        private readonly TactileReactionService _reactionService;
        private readonly CompanionEventBus _eventBus;
        private bool _subscribed;
        private bool _disposed;

        public int PropHandOffCount { get; private set; }
        public int RoomObjectClickCount { get; private set; }
        public int RoomAnchorArrivalCount { get; private set; }
        public int RadioToggleCount { get; private set; }
        public int FoleyPlayCount { get; private set; }

        public InteractiveRoomAndPropService(
            MiyukiUnityBridge bridge,
            MiyukiSoundscapeMixer soundscapeMixer,
            TactileReactionService reactionService,
            CompanionEventBus eventBus)
        {
            _bridge = bridge;
            _soundscapeMixer = soundscapeMixer;
            _reactionService = reactionService;
            _eventBus = eventBus;

            if (_bridge != null)
            {
                _bridge.OnInteractivePropHandedOff += HandlePropHandedOff;
                _bridge.OnRoomObjectInteracted += HandleRoomObjectInteracted;
                _bridge.OnRoomAnchorArrived += HandleRoomAnchorArrived;
                _bridge.OnRadioRoomObjectToggled += HandleRadioToggled;
                _bridge.OnInteractiveFoleyRequested += HandleFoleyRequested;
                _bridge.RefreshClickableRoomObjects();
                _subscribed = true;
            }
        }

        /// <summary>
        /// Attempts to raycast and interact with one of the 5 clickable 3D room objects when the user
        /// clicks in the 3D scene outside Miyuki's avatar colliders (strictly ignored in Overlay mode).
        /// </summary>
        public bool TryHandleRoomObjectClick(Ray ray)
        {
            if (_disposed || _bridge == null || _bridge.IsDesktopOverlayMode) return false;
            if (!_bridge.TryRaycastClickableRoomObject(ray, out ClickableRoomObjectKind kind, out Vector3 hitPoint))
            {
                return false;
            }
            return _bridge.InteractWithRoomObject(kind, hitPoint);
        }

        private void HandlePropHandedOff(InteractivePropKind propKind)
        {
            if (_disposed || propKind == InteractivePropKind.None) return;
            PropHandOffCount++;
            _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.PropHandOff));
            _reactionService?.TriggerPropReaction(propKind);
        }

        private void HandleRoomObjectInteracted(ClickableRoomObjectKind kind, string detail)
        {
            if (_disposed || kind == ClickableRoomObjectKind.None) return;
            RoomObjectClickCount++;
            _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.RoomObjectClick));
            _reactionService?.TriggerRoomObjectReaction(kind, detail);
        }

        private void HandleRoomAnchorArrived(RoomAnchorKind anchor)
        {
            if (_disposed) return;
            RoomAnchorArrivalCount++;
            _eventBus?.Publish(new AvatarInteractionEvent(AvatarInteractionKind.RoomAnchorWalk));
            _reactionService?.TriggerRoomAnchorReaction(anchor);
        }

        private void HandleRadioToggled()
        {
            if (_disposed) return;
            RadioToggleCount++;
            if (_soundscapeMixer == null) return;
            if (!_soundscapeMixer.IsPlaying)
            {
                _soundscapeMixer.Play();
            }
            else
            {
                _soundscapeMixer.NextTrack(autoPlay: true);
            }
        }

        private void HandleFoleyRequested(MiyukiFoleyKind foleyKind, float intensity)
        {
            if (_disposed) return;
            FoleyPlayCount++;
            if (foleyKind == MiyukiFoleyKind.RoomSwitchClick)
            {
                if (_soundscapeMixer != null) _soundscapeMixer.PlayFoley("roomswitchclick", intensity);
                else _eventBus?.Publish(new FoleyRequestedEvent(FoleyCategory.UiHoverTick, intensity));
                return;
            }
            FoleyCategory mapped = foleyKind switch
            {
                MiyukiFoleyKind.TeacupClink => FoleyCategory.TeacupClink,
                MiyukiFoleyKind.Keystroke => FoleyCategory.Keystroke,
                MiyukiFoleyKind.WardrobeShimmer => FoleyCategory.WardrobeShimmer,
                _ => FoleyCategory.SleeveRustle
            };
            if (_soundscapeMixer != null)
            {
                _soundscapeMixer.PlayFoley(mapped, intensity);
            }
            else
            {
                _eventBus?.Publish(new FoleyRequestedEvent(mapped, intensity));
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed && _bridge != null)
            {
                _bridge.OnInteractivePropHandedOff -= HandlePropHandedOff;
                _bridge.OnRoomObjectInteracted -= HandleRoomObjectInteracted;
                _bridge.OnRoomAnchorArrived -= HandleRoomAnchorArrived;
                _bridge.OnRadioRoomObjectToggled -= HandleRadioToggled;
                _bridge.OnInteractiveFoleyRequested -= HandleFoleyRequested;
                _subscribed = false;
            }
        }
    }
}
