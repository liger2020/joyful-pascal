using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
    /// <summary>
    /// Photo Mode (pose freeze, live expressions/gaze while frozen, 3-point relighting presets/sliders,
    /// clean UI-free 1080p/4K capture) and DPAPI-encrypted Photo Diary persistence service.
    /// </summary>
    public sealed class PhotoModeDiaryService : IDisposable
    {
        private static readonly List<PhotoModeLightingPreset> BuiltInLightingPresets = new List<PhotoModeLightingPreset>
        {
            new PhotoModeLightingPreset
            {
                PresetId = "StudioSoft",
                DisplayName = "Studio Soft",
                KeyIntensity = 1.05f,
                KeyYawDeg = 22f,
                KeyPitchDeg = 36f,
                RimIntensity = 0.65f,
                RimColor = new Color(0.78f, 0.90f, 1.0f, 1f),
                AmbientIntensity = 0.62f
            },
            new PhotoModeLightingPreset
            {
                PresetId = "GoldenBalcony",
                DisplayName = "Golden Balcony",
                KeyIntensity = 1.35f,
                KeyYawDeg = -34f,
                KeyPitchDeg = 28f,
                RimIntensity = 1.10f,
                RimColor = new Color(1.0f, 0.78f, 0.45f, 1f),
                AmbientIntensity = 0.70f
            },
            new PhotoModeLightingPreset
            {
                PresetId = "NeonRim",
                DisplayName = "Neon Rim",
                KeyIntensity = 0.95f,
                KeyYawDeg = 42f,
                KeyPitchDeg = 32f,
                RimIntensity = 1.65f,
                RimColor = new Color(0.35f, 0.85f, 1.0f, 1f),
                AmbientIntensity = 0.48f
            },
            new PhotoModeLightingPreset
            {
                PresetId = "MoonlitCool",
                DisplayName = "Moonlit Cool",
                KeyIntensity = 0.88f,
                KeyYawDeg = -18f,
                KeyPitchDeg = 44f,
                RimIntensity = 0.92f,
                RimColor = new Color(0.66f, 0.76f, 1.0f, 1f),
                AmbientIntensity = 0.54f
            }
        };

        private readonly MiyukiUnityBridge _bridge;
        private readonly ICompanionStorage _storage;
        private readonly CharacterRosterService _rosterService;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;

        private string _activeLightingPresetId = "StudioSoft";
        private float _keyIntensity = 1.05f;
        private float _keyYawDeg = 22f;
        private float _keyPitchDeg = 36f;
        private float _rimIntensity = 0.65f;
        private Color _rimColor = new Color(0.78f, 0.90f, 1.0f, 1f);
        private float _ambientIntensity = 0.62f;
        private bool _bokehDofEnabled;
        private bool _bokehAutoFocusEye = true;
        private float _bokehAperture = 2.4f;
        private float _bokehFocusDistance = 1.85f;
        private float _bokehFocalLengthMm = 58f;
        private PhotoAspectPreset _activeAspectPreset = PhotoAspectPreset.Ratio16x9;
        private int _hdrBracketCount = 3;
        private float _hdrEvStep = 1.5f;
        private bool _exportExrWithBurst;
        private float _frozenScrubTimeSec;
        private string _lastSavedExrPath = string.Empty;
        private bool _disposed;

        public PhotoModeDiaryService(
            MiyukiUnityBridge bridge,
            ICompanionStorage storage,
            CharacterRosterService rosterService = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null)
        {
            _bridge = bridge;
            _storage = storage;
            _rosterService = rosterService;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
        }

        public IReadOnlyList<PhotoModeLightingPreset> LightingPresets => BuiltInLightingPresets;
        public bool IsPoseFrozen => _bridge != null && _bridge.IsPoseFrozen;
        public bool HasLightingOverride => _bridge != null && _bridge.HasPhotoLightingOverride;
        public string ActiveLightingPresetId => _activeLightingPresetId;
        public float KeyIntensity => _keyIntensity;
        public float KeyYawDeg => _keyYawDeg;
        public float KeyPitchDeg => _keyPitchDeg;
        public float RimIntensity => _rimIntensity;
        public Color RimColor => _rimColor;
        public float AmbientIntensity => _ambientIntensity;
        public bool IsBokehDofEnabled => _bokehDofEnabled;
        public bool AutoFocusEyeLock => _bokehAutoFocusEye;
        public float BokehAperture => _bokehAperture;
        public float BokehFocusDistance => _bokehFocusDistance;
        public float BokehFocalLengthMm => _bokehFocalLengthMm;
        public PhotoAspectPreset ActiveAspectPreset => _activeAspectPreset;
        public int HdrBracketCount => _hdrBracketCount;
        public float HdrEvStep => _hdrEvStep;
        public bool ExportExrWithBurst => _exportExrWithBurst;
        public float FrozenScrubTimeSec => _frozenScrubTimeSec;
        public string LastSavedExrPath => _lastSavedExrPath;

        public void SetAspectPreset(PhotoAspectPreset preset)
        {
            _activeAspectPreset = preset;
            _eventBus?.Publish(new CreativeStudioStateChangedEvent($"Photo aspect: {preset}"));
        }

        public void SetHdrBurstSettings(int bracketCount, float evStep, bool exportExr16Bit)
        {
            _hdrBracketCount = bracketCount >= 5 ? 5 : 3;
            _hdrEvStep = (!float.IsNaN(evStep) && !float.IsInfinity(evStep)) ? Mathf.Clamp(evStep, 0.5f, 2.5f) : 1.5f;
            _exportExrWithBurst = exportExr16Bit;
        }

        public void ScrubFrozenDanceTime(float seconds)
        {
            if (_disposed || _bridge == null || _bridge.IsAsmrHeadRestActive) return;
            float safeSec = (!float.IsNaN(seconds) && !float.IsInfinity(seconds)) ? Mathf.Max(0f, seconds) : 0f;
            _frozenScrubTimeSec = safeSec;
            bool wasFrozen = _bridge.IsPoseFrozen;
            if (wasFrozen) _bridge.SetPoseFrozen(false);
            _bridge.DanceController?.EvaluateDanceFrameAtTime(safeSec);
            _bridge.SetPoseFrozen(true);
        }

        public async Task<PhotoDiaryEntrySummaryDto> CaptureHdrBurstAndSaveAsync(
            PhotoBurstOptions options = null,
            string exrExportPath = null,
            byte[] overridePngBytes = null,
            CancellationToken ct = default)
        {
            if (_disposed || _storage == null) return null;

            PhotoBurstOptions opts = options ?? new PhotoBurstOptions
            {
                width = 1920,
                height = 1080,
                bracketCount = _hdrBracketCount,
                evStep = _hdrEvStep,
                exportExr16Bit = _exportExrWithBurst || !string.IsNullOrWhiteSpace(exrExportPath),
                aspectPreset = _activeAspectPreset
            };

            byte[] fusedPng = overridePngBytes;
            byte[] exrBytes = Array.Empty<byte>();
            if ((fusedPng == null || fusedPng.Length == 0) && _bridge != null)
            {
                HdrBurstCaptureResult burst = _bridge.CaptureExposureBracketHdrBurst(opts);
                fusedPng = burst.PngBytes;
                exrBytes = burst.ExrBytes;
            }
            if (fusedPng == null || fusedPng.Length == 0) return null;

            _lastSavedExrPath = string.Empty;
            if (opts.exportExr16Bit && exrBytes != null && exrBytes.Length > 0 && !string.IsNullOrWhiteSpace(exrExportPath) &&
                !exrExportPath.Contains("..", StringComparison.Ordinal) &&
                string.Equals(Path.GetExtension(exrExportPath), ".exr", StringComparison.OrdinalIgnoreCase))
            {
                string tmp = exrExportPath + ".tmp";
                try
                {
                    string dir = Path.GetDirectoryName(exrExportPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(tmp, exrBytes);
                    if (File.Exists(exrExportPath)) File.Replace(tmp, exrExportPath, null);
                    else File.Move(tmp, exrExportPath);
                    _lastSavedExrPath = exrExportPath;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    Debug.LogWarning($"[PhotoModeDiaryService] Failed writing 16-bit EXR: {ex.Message}");
                }
            }

            string title = !string.IsNullOrWhiteSpace(opts.title)
                ? opts.title
                : $"{(_bridge != null ? _bridge.CurrentBackdropPreset : "Studio")} HDR Burst ({opts.bracketCount}EV)";
            return await CaptureAndSavePhotoAsync(
                title: title,
                caption: opts.caption,
                width: opts.width,
                height: opts.height,
                overridePngBytes: fusedPng,
                ct: ct);
        }

        public bool TogglePoseFreeze()
        {
            bool next = !IsPoseFrozen;
            SetPoseFrozen(next);
            return next;
        }

        public void SetPoseFrozen(bool frozen)
        {
            if (_disposed || _bridge == null) return;
            _bridge.SetPoseFrozen(frozen);
            _eventBus?.Publish(new CreativeStudioStateChangedEvent(frozen ? "Pose frozen." : "Pose resumed."));
        }

        public void PreviewExpression(string emotion)
        {
            if (_disposed || _bridge == null) return;
            _bridge.SetExpression(emotion);
        }

        public void PreviewEyeGaze(float normX, float normY, bool active)
        {
            if (_disposed || _bridge == null) return;
            _bridge.SetLookAtTarget(normX, normY, active);
        }

        public void ApplyLightingPreset(string presetId)
        {
            if (_disposed) return;
            for (int i = 0; i < BuiltInLightingPresets.Count; i++)
            {
                PhotoModeLightingPreset p = BuiltInLightingPresets[i];
                if (string.Equals(p.PresetId, presetId, StringComparison.OrdinalIgnoreCase))
                {
                    _activeLightingPresetId = p.PresetId;
                    _keyIntensity = p.KeyIntensity;
                    _keyYawDeg = p.KeyYawDeg;
                    _keyPitchDeg = p.KeyPitchDeg;
                    _rimIntensity = p.RimIntensity;
                    _rimColor = p.RimColor;
                    _ambientIntensity = p.AmbientIntensity;
                    _bridge?.SetPhotoLightingOverride(
                        _keyIntensity, _keyYawDeg, _keyPitchDeg, _rimIntensity, _rimColor, _ambientIntensity);
                    _eventBus?.Publish(new CreativeStudioStateChangedEvent($"Lighting: {p.DisplayName}"));
                    return;
                }
            }
        }

        public void SetCustomLighting(
            float keyIntensity,
            float keyYawDeg,
            float keyPitchDeg,
            float rimIntensity,
            Color rimColor,
            float ambientIntensity)
        {
            if (_disposed) return;
            _activeLightingPresetId = "Custom";
            _keyIntensity = Mathf.Clamp(keyIntensity, 0f, 8f);
            _keyYawDeg = Mathf.Clamp(keyYawDeg, -180f, 180f);
            _keyPitchDeg = Mathf.Clamp(keyPitchDeg, -89f, 89f);
            _rimIntensity = Mathf.Clamp(rimIntensity, 0f, 4f);
            _rimColor = rimColor;
            _ambientIntensity = Mathf.Clamp(ambientIntensity, 0f, 3f);
            _bridge?.SetPhotoLightingOverride(
                _keyIntensity, _keyYawDeg, _keyPitchDeg, _rimIntensity, _rimColor, _ambientIntensity);
        }

        public void ClearLightingOverride()
        {
            _bridge?.ClearPhotoLightingOverride();
            _eventBus?.Publish(new CreativeStudioStateChangedEvent("Photo lighting cleared."));
        }

        public void SetBokehDofEnabled(bool enabled)
        {
            if (_disposed) return;
            _bokehDofEnabled = enabled;
            ApplyBokehDofToCamera(immediate: !Application.isPlaying);
            _eventBus?.Publish(new CreativeStudioStateChangedEvent(enabled ? $"Photo Bokeh f/{_bokehAperture:0.0} active." : "Photo Bokeh disabled."));
        }

        public void SetBokehAutoFocusEye(bool enabled)
        {
            if (_disposed) return;
            _bokehAutoFocusEye = enabled;
            if (_bokehDofEnabled)
            {
                ApplyBokehDofToCamera(immediate: !Application.isPlaying);
            }
        }

        public void SetBokehParameters(float apertureFStop, float focusDistanceMeters, float focalLengthMm)
        {
            if (_disposed) return;
            _bokehAperture = (!float.IsNaN(apertureFStop) && !float.IsInfinity(apertureFStop))
                ? Mathf.Clamp(apertureFStop, 1.8f, 8.0f)
                : 2.4f;
            _bokehFocusDistance = (!float.IsNaN(focusDistanceMeters) && !float.IsInfinity(focusDistanceMeters))
                ? Mathf.Clamp(focusDistanceMeters, 0.35f, 8.0f)
                : 1.85f;
            _bokehFocalLengthMm = (!float.IsNaN(focalLengthMm) && !float.IsInfinity(focalLengthMm))
                ? Mathf.Clamp(focalLengthMm, 35f, 85f)
                : 58f;
            if (_bokehDofEnabled)
            {
                ApplyBokehDofToCamera(immediate: !Application.isPlaying);
            }
        }

        public void ResetBokehDof()
        {
            _bokehDofEnabled = false;
            _bokehAutoFocusEye = true;
            _bokehAperture = 2.4f;
            _bokehFocusDistance = 1.85f;
            _bokehFocalLengthMm = 58f;
            _bridge?.CameraDirector?.ClearBokehDofOverride(onlyIfOwnedByExternal: false);
            _eventBus?.Publish(new CreativeStudioStateChangedEvent("Photo Bokeh reset."));
        }

        private void ApplyBokehDofToCamera(bool immediate)
        {
            var camDir = _bridge?.CameraDirector;
            if (camDir == null) return;
            if (!_bokehDofEnabled)
            {
                camDir.ClearBokehDofOverride(onlyIfOwnedByExternal: false);
                return;
            }
            camDir.SetBokehDofOverride(
                autoFocusEye: _bokehAutoFocusEye,
                manualFocusDistanceMeters: _bokehFocusDistance,
                apertureFStop: _bokehAperture,
                focalLengthMm: _bokehFocalLengthMm,
                immediate: immediate,
                ownedByExternalOverride: false);
        }

        public byte[] CaptureCleanPhotoPng(int width = 1920, int height = 1080)
        {
            if (_disposed || _bridge == null) return Array.Empty<byte>();
            return _bridge.CaptureCleanPngBytes(width, height);
        }

        public async Task<PhotoDiaryEntrySummaryDto> CaptureAndSavePhotoAsync(
            string title = null,
            string caption = null,
            int width = 1920,
            int height = 1080,
            byte[] overridePngBytes = null,
            CancellationToken ct = default)
        {
            if (_disposed || _storage == null) return null;

            byte[] fullPng = overridePngBytes != null && overridePngBytes.Length > 0
                ? overridePngBytes
                : CaptureCleanPhotoPng(width, height);
            if (fullPng == null || fullPng.Length == 0)
            {
                return null;
            }

            byte[] thumbBytes = CreateThumbnailBytes(fullPng, 320, 180);
            string contentHash = ComputeSha256Hex(fullPng);
            string entryId = "photo_" + Guid.NewGuid().ToString("N").Substring(0, 12);

            bool blobSaved = await _storage.SavePhotoDiaryBlobsAsync(entryId, fullPng, thumbBytes, ct);
            if (!blobSaved || _disposed) return null;

            string stage = _bridge != null ? _bridge.CurrentBackdropPreset : "Cozy Study Desk";
            string weather = _bridge != null ? _bridge.CurrentWeatherPreset : "Clear";
            string mood = _bridge != null ? _bridge.CurrentEmotion : "neutral";
            string charNames = ResolveCharacterNames();

            var entry = new PhotoDiaryEntrySummaryDto
            {
                entryId = entryId,
                title = string.IsNullOrWhiteSpace(title) ? $"{stage} Snapshot" : title.Trim(),
                caption = caption != null ? caption.Trim() : string.Empty,
                mood = mood,
                stagePreset = stage,
                weather = weather,
                characterNames = charNames,
                contentHash = contentHash,
                capturedAtMs = _clock.UtcNowMs,
                sourceDevice = "Desktop"
            };

            List<PhotoDiaryEntrySummaryDto> current = new List<PhotoDiaryEntrySummaryDto>(_storage.LoadPhotoDiaryEntries());
            current.Insert(0, entry);
            List<PhotoDiaryEntrySummaryDto> sanitized = CompanionBackupSerializer.SanitizePhotoDiaryEntries(current);

            var keptIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sanitized.Count; i++) keptIds.Add(sanitized[i].entryId);
            for (int i = 0; i < current.Count; i++)
            {
                if (!keptIds.Contains(current[i].entryId))
                {
                    _storage.DeletePhotoDiaryBlobs(current[i].entryId);
                }
            }

            _storage.SavePhotoDiaryEntries(sanitized);
            _eventBus?.Publish(new PhotoDiaryUpdatedEvent(sanitized.Count, entry.entryId));
            return entry.Clone();
        }

        public IReadOnlyList<PhotoDiaryEntrySummaryDto> ListEntries()
        {
            return _storage != null ? _storage.LoadPhotoDiaryEntries() : Array.Empty<PhotoDiaryEntrySummaryDto>();
        }

        public Task<byte[]> LoadThumbnailBytesAsync(string entryId, CancellationToken ct = default)
        {
            return _storage != null
                ? _storage.LoadPhotoDiaryImageBytesAsync(entryId, thumbnail: true, ct)
                : Task.FromResult(Array.Empty<byte>());
        }

        public Task<byte[]> LoadFullPhotoBytesAsync(string entryId, CancellationToken ct = default)
        {
            return _storage != null
                ? _storage.LoadPhotoDiaryImageBytesAsync(entryId, thumbnail: false, ct)
                : Task.FromResult(Array.Empty<byte>());
        }

        public bool DeleteEntry(string entryId)
        {
            if (_storage == null || string.IsNullOrWhiteSpace(entryId)) return false;
            var current = new List<PhotoDiaryEntrySummaryDto>(_storage.LoadPhotoDiaryEntries());
            int removed = current.RemoveAll(e => e != null && string.Equals(e.entryId, entryId, StringComparison.OrdinalIgnoreCase));
            if (removed == 0) return false;

            _storage.SavePhotoDiaryEntries(current);
            _storage.DeletePhotoDiaryBlobs(entryId);
            _eventBus?.Publish(new PhotoDiaryUpdatedEvent(current.Count));
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_bridge != null)
            {
                if (_bokehDofEnabled)
                {
                    _bokehDofEnabled = false;
                    _bridge.CameraDirector?.ClearBokehDofOverride(onlyIfOwnedByExternal: false);
                }
                if (_bridge.HasPhotoLightingOverride) _bridge.ClearPhotoLightingOverride();
                if (_bridge.IsPoseFrozen) _bridge.SetPoseFrozen(false);
            }
        }

        private string ResolveCharacterNames()
        {
            if (_rosterService != null)
            {
                if (_rosterService.IsGroupDanceActive || _rosterService.IsSharedRoomActive)
                {
                    IReadOnlyList<string> squadIds = _rosterService.GroupConfig?.rosterMemberIds;
                    IReadOnlyList<CharacterRosterEntryDto> all = _rosterService.Characters;
                    if (squadIds != null && squadIds.Count > 0 && all != null)
                    {
                        var names = new List<string>(squadIds.Count);
                        for (int i = 0; i < squadIds.Count; i++)
                        {
                            for (int j = 0; j < all.Count; j++)
                            {
                                if (string.Equals(all[j].characterId, squadIds[i], StringComparison.OrdinalIgnoreCase))
                                {
                                    names.Add(all[j].displayName);
                                    break;
                                }
                            }
                        }
                        if (names.Count > 0) return string.Join(", ", names);
                    }
                }
                CharacterRosterEntryDto activeChar = _rosterService.GetCharacter(_rosterService.ActiveCharacterId);
                if (!string.IsNullOrWhiteSpace(activeChar?.displayName))
                {
                    return activeChar.displayName;
                }
            }
            return "Shiba Miyuki";
        }

        private static byte[] CreateThumbnailBytes(byte[] pngBytes, int thumbW, int thumbH)
        {
            Texture2D src = null;
            Texture2D dst = null;
            RenderTexture rt = null;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                src = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                if (!src.LoadImage(pngBytes, markNonReadable: false))
                {
                    return pngBytes;
                }
                if (src.width <= thumbW && src.height <= thumbH)
                {
                    return pngBytes;
                }

                // Preserve source aspect ratio (9:16, 1:1, 2.39:1, 16:9) inside thumbW x thumbH box
                float scale = Mathf.Min(thumbW / (float)src.width, thumbH / (float)src.height);
                int outW = Mathf.Max(2, Mathf.RoundToInt(src.width * scale));
                int outH = Mathf.Max(2, Mathf.RoundToInt(src.height * scale));
                rt = RenderTexture.GetTemporary(outW, outH, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                dst = new Texture2D(outW, outH, TextureFormat.RGB24, mipChain: false);
                dst.ReadPixels(new Rect(0, 0, outW, outH), 0, 0);
                dst.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                return dst.EncodeToJPG(84);
            }
            catch (Exception ex) when (ex is UnityException || ex is ArgumentException)
            {
                return pngBytes;
            }
            finally
            {
                RenderTexture.active = prevActive;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                DestroyTexSafe(dst);
                DestroyTexSafe(src);
            }
        }

        private static string ComputeSha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static void DestroyTexSafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
