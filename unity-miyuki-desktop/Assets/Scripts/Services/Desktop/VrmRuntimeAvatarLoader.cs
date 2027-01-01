using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UniGLTF;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Desktop.Desktop
{
    [Serializable]
    public sealed class WardrobeSlotEntry
    {
        public string slotId = string.Empty;
        public string displayName = string.Empty;
        public string vrmFileName = string.Empty;
        public string thumbnailFileName = string.Empty;
        public string addedAtIso = string.Empty;
    }

    [Serializable]
    internal sealed class WardrobeSlotsIndexDto
    {
        public List<WardrobeSlotEntry> slots = new List<WardrobeSlotEntry>();
    }

    /// <summary>
    /// Validates, stages, and loads custom .vrm avatars at runtime via UniVRM 1.0,
    /// retargeting character-space gesture tracks onto the target rig's rest orientation
    /// and committing cache replacement only after load and humanoid validation succeed.
    /// Also manages 1-click saved external .vrm outfit slots in wardrobe_slots\.
    /// </summary>
    public sealed class VrmRuntimeAvatarLoader : IAvatarRuntimeLoader
    {
        public const string CachedModelFileName = "user_loaded_model.vrm";
        public const string WardrobeSlotsFolderName = "wardrobe_slots";
        public const string WardrobeIndexFileName = "slots.json";

        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionEventBus _eventBus;
        private readonly string _storageDirectory;
        private readonly string _wardrobeSlotsDirectory;
        private readonly GameObject _defaultAvatarRoot;
        private readonly Vrm10Instance _defaultVrmInstance;
        private readonly Func<string, CancellationToken, Task<Vrm10Instance>> _vrmLoadFunc;
        private readonly bool _usesDefaultVrmLoader;
        private readonly List<WardrobeSlotEntry> _wardrobeSlots = new List<WardrobeSlotEntry>();

        private GameObject _activeCustomRoot;
        private bool _isLoading;

        public bool IsCustomAvatarActive { get; private set; }
        public string ActiveModelPath { get; private set; } = string.Empty;
        public string ActiveWardrobeSlotId { get; private set; } = string.Empty;
        public string CachedCustomModelPath => Path.Combine(_storageDirectory, CachedModelFileName);
        public string WardrobeSlotsDirectory => _wardrobeSlotsDirectory;
        public IReadOnlyList<WardrobeSlotEntry> WardrobeSlots => _wardrobeSlots;

        public VrmRuntimeAvatarLoader(
            MiyukiUnityBridge bridge,
            CompanionEventBus eventBus = null,
            string customStorageDirectory = null,
            GameObject defaultAvatarRoot = null,
            Func<string, CancellationToken, Task<Vrm10Instance>> customVrmLoader = null)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _eventBus = eventBus;
            _defaultAvatarRoot = defaultAvatarRoot != null ? defaultAvatarRoot : bridge.AvatarRoot;
            _defaultVrmInstance = _defaultAvatarRoot != null
                ? _defaultAvatarRoot.GetComponentInChildren<Vrm10Instance>(true)
                : bridge.ActiveVrmInstance;
            _vrmLoadFunc = customVrmLoader ?? DefaultLoadVrmAsync;
            _usesDefaultVrmLoader = customVrmLoader == null;

            _storageDirectory = !string.IsNullOrWhiteSpace(customStorageDirectory)
                ? customStorageDirectory
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "JoyfulPascal",
                    "MiyukiDesktop",
                    "custom_models");

            string parentDir = Path.GetDirectoryName(_storageDirectory);
            _wardrobeSlotsDirectory = !string.IsNullOrWhiteSpace(parentDir)
                ? Path.Combine(parentDir, WardrobeSlotsFolderName)
                : Path.Combine(_storageDirectory, WardrobeSlotsFolderName);

            LoadWardrobeSlotsIndex();
        }

        public Task<AvatarLoadResult> LoadCustomVrmAsync(string sourceFilePath, CancellationToken cancellationToken = default)
        {
            return LoadCustomVrmInternalAsync(sourceFilePath, wardrobeSlotId: string.Empty, displayNameOverride: null, cancellationToken);
        }

        private async Task<AvatarLoadResult> LoadCustomVrmInternalAsync(
            string sourceFilePath,
            string wardrobeSlotId,
            string displayNameOverride,
            CancellationToken cancellationToken)
        {
            if (_isLoading)
            {
                return new AvatarLoadResult(false, ActiveModelPath, "Another VRM load operation is already in progress.");
            }

            VrmValidationResult validation = VrmModelValidator.ValidateFileAndReadBytes(sourceFilePath, out byte[] validatedBytes);
            if (!validation.IsValid || validatedBytes == null)
            {
                return new AvatarLoadResult(false, ActiveModelPath, validation.ErrorMessage);
            }

            _isLoading = true;
            string stagingPath = null;
            GameObject pendingRoot = null;
            bool committedToBridge = false;

            try
            {
                Directory.CreateDirectory(_storageDirectory);

                string fullSrc = Path.GetFullPath(sourceFilePath);
                string fullCache = Path.GetFullPath(CachedCustomModelPath);
                bool loadingFromCached = string.Equals(fullSrc, fullCache, StringComparison.OrdinalIgnoreCase);

                string pathToLoad;
                if (loadingFromCached)
                {
                    pathToLoad = fullCache;
                }
                else
                {
                    stagingPath = Path.Combine(_storageDirectory, $"staging_{Guid.NewGuid():N}.vrm");
                    File.WriteAllBytes(stagingPath, validatedBytes);
                    pathToLoad = stagingPath;
                }

                cancellationToken.ThrowIfCancellationRequested();

                Vrm10Instance loadedVrm = _usesDefaultVrmLoader
                    ? await DefaultLoadVrmBytesAsync(validatedBytes, cancellationToken)
                    : await _vrmLoadFunc(pathToLoad, cancellationToken);
                if (loadedVrm == null || loadedVrm.gameObject == null)
                {
                    return new AvatarLoadResult(false, ActiveModelPath, "UniVRM returned a null Vrm10Instance.");
                }

                pendingRoot = loadedVrm.gameObject;
                ConfigureLoadedRig(pendingRoot, loadedVrm);
                StudioUrpSidecarIngestUtility.AttachFromVrmPath(pendingRoot, fullSrc);

                Animator newAnimator = pendingRoot.GetComponentInChildren<Animator>(true);
                if (!IsValidHumanoidRig(pendingRoot.transform, newAnimator, loadedVrm))
                {
                    return new AvatarLoadResult(false, ActiveModelPath, "Loaded VRM is missing required Humanoid rig or Head/Hips bones.");
                }

                // Auto-bake runtime Face SDF for custom VRMs when neither Sidecar nor Embedded FaceSDF is present
                FaceSdfSourceKind detectedSdfKind = RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(pendingRoot, out _);
                if (detectedSdfKind == FaceSdfSourceKind.Default)
                {
                    string trimmedDir = (_storageDirectory ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string parentDir = Path.GetDirectoryName(trimmedDir);
                    string sdfCacheRoot = !string.IsNullOrWhiteSpace(parentDir) ? parentDir : _storageDirectory;
                    RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                        pendingRoot,
                        fullSrc,
                        sdfCacheRoot,
                        out _,
                        out _,
                        RuntimeFaceSdfBaker.DefaultResolution,
                        forceRebake: false);
                }

                Vector3? sourceHipsRestLocalPos = ResolveSourceTemplateHipsRestPosition();
                List<MiyukiUnityBridge.GestureClipData> retargetedClips = RetargetGestureClips(
                    _bridge.GestureClipTemplates,
                    pendingRoot.transform,
                    newAnimator,
                    loadedVrm,
                    retargetFromCharacterSpace: true,
                    sourceRestHipsLocalPos: sourceHipsRestLocalPos);

                AttachHitColliders(pendingRoot.transform, newAnimator, loadedVrm);

                string finalCachedPath = loadingFromCached
                    ? fullCache
                    : CommitStagingToCache(stagingPath, fullCache);
                stagingPath = null;
                if (!loadingFromCached)
                {
                    StudioUrpSidecarIngestUtility.CopySidecarAlongsideVrm(fullSrc, finalCachedPath);
                }

                GameObject previousCustom = _activeCustomRoot;
                _activeCustomRoot = pendingRoot;
                committedToBridge = true;

                if (_defaultAvatarRoot != null && _defaultAvatarRoot != pendingRoot)
                {
                    _defaultAvatarRoot.SetActive(false);
                }

                _bridge.RebindAvatarRoot(pendingRoot, loadedVrm, retargetedClips);
                _bridge.SetAvatarRenderStyle(_bridge.CurrentRenderStyle);

                if (previousCustom != null && previousCustom != pendingRoot)
                {
                    DestroyGameObjectSafe(previousCustom);
                }

                IsCustomAvatarActive = true;
                ActiveModelPath = finalCachedPath;
                ActiveWardrobeSlotId = wardrobeSlotId ?? string.Empty;

                string displayName = !string.IsNullOrWhiteSpace(displayNameOverride)
                    ? displayNameOverride.Trim()
                    : Path.GetFileNameWithoutExtension(sourceFilePath);
                _eventBus?.Publish(new AvatarChangedEvent(true, finalCachedPath, displayName));
                return new AvatarLoadResult(true, finalCachedPath);
            }
            catch (OperationCanceledException)
            {
                return new AvatarLoadResult(false, ActiveModelPath, "VRM load was cancelled.");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VrmRuntimeAvatarLoader] Failed to load custom VRM: {ex.Message}");
                return new AvatarLoadResult(false, ActiveModelPath, ex.Message);
            }
            finally
            {
                if (!committedToBridge && pendingRoot != null)
                {
                    pendingRoot.GetComponent<RuntimeBakedFaceSdfBinding>()?.ClearOwnedTexture();
                    DestroyGameObjectSafe(pendingRoot);
                }

                TryDeleteFile(stagingPath);
                _isLoading = false;
            }
        }

        public void ResetToDefaultAvatar()
        {
            if (_defaultAvatarRoot == null) return;

            GameObject customToRemove = _activeCustomRoot;
            _activeCustomRoot = null;

            _defaultAvatarRoot.SetActive(true);

            Animator defaultAnimator = _defaultAvatarRoot.GetComponentInChildren<Animator>(true);
            List<MiyukiUnityBridge.GestureClipData> defaultClips = RetargetGestureClips(
                _bridge.GestureClipTemplates,
                _defaultAvatarRoot.transform,
                defaultAnimator,
                _defaultVrmInstance,
                retargetFromCharacterSpace: false);

            _bridge.RebindAvatarRoot(_defaultAvatarRoot, _defaultVrmInstance, defaultClips);
            _bridge.SetAvatarRenderStyle(_bridge.CurrentRenderStyle);

            if (customToRemove != null && customToRemove != _defaultAvatarRoot)
            {
                DestroyGameObjectSafe(customToRemove);
            }

            IsCustomAvatarActive = false;
            ActiveModelPath = string.Empty;
            ActiveWardrobeSlotId = string.Empty;
            _eventBus?.Publish(new AvatarChangedEvent(false, string.Empty, "Shiba Miyuki"));
        }

        // ---------------------------------------------------------------------
        // Saved External .vrm Wardrobe Outfit Slots
        // ---------------------------------------------------------------------

        public async Task<AvatarLoadResult> ImportWardrobeSlotAsync(
            string sourceFilePath,
            string displayName = null,
            bool activateImmediately = true,
            CancellationToken cancellationToken = default)
        {
            VrmValidationResult validation = VrmModelValidator.ValidateFileAndReadBytes(sourceFilePath, out byte[] validatedBytes);
            if (!validation.IsValid || validatedBytes == null)
            {
                return new AvatarLoadResult(false, ActiveModelPath, validation.ErrorMessage);
            }

            Directory.CreateDirectory(_wardrobeSlotsDirectory);
            string slotId = "slot_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            string vrmFileName = slotId + ".vrm";
            string thumbFileName = slotId + ".png";
            string destVrmPath = Path.Combine(_wardrobeSlotsDirectory, vrmFileName);
            string destThumbPath = Path.Combine(_wardrobeSlotsDirectory, thumbFileName);

            AtomicFileHelper.WriteAllBytesAtomic(destVrmPath, validatedBytes, writeThrough: false);
            StudioUrpSidecarIngestUtility.CopySidecarAlongsideVrm(sourceFilePath, destVrmPath);
            WriteSlotThumbnailFile(destVrmPath, destThumbPath);

            string cleanName = string.IsNullOrWhiteSpace(displayName)
                ? Path.GetFileNameWithoutExtension(sourceFilePath)
                : displayName.Trim();

            var entry = new WardrobeSlotEntry
            {
                slotId = slotId,
                displayName = cleanName,
                vrmFileName = vrmFileName,
                thumbnailFileName = thumbFileName,
                addedAtIso = DateTime.UtcNow.ToString("O")
            };
            _wardrobeSlots.Add(entry);
            SaveWardrobeSlotsIndex();

            if (!activateImmediately)
            {
                return new AvatarLoadResult(true, destVrmPath);
            }

            AvatarLoadResult loadResult = await ActivateWardrobeSlotAsync(slotId, cancellationToken);
            if (!loadResult.Success)
            {
                _wardrobeSlots.RemoveAll(s => string.Equals(s.slotId, slotId, StringComparison.OrdinalIgnoreCase));
                SaveWardrobeSlotsIndex();
                TryDeleteFile(destVrmPath);
                TryDeleteFile(destThumbPath);
            }
            return loadResult;
        }

        /// <summary>
        /// SEC-10: Validates a filename stored in slots.json as a single safe path segment strictly
        /// contained inside <paramref name="slotsDirectory"/> with expected extension and zero reparse points.
        /// </summary>
        public static bool TryResolveSafeWardrobeSlotFilePath(
            string slotsDirectory,
            string fileName,
            string expectedExtension,
            out string canonicalPath)
        {
            canonicalPath = string.Empty;
            if (string.IsNullOrWhiteSpace(slotsDirectory) || string.IsNullOrWhiteSpace(fileName))
            {
                return false;
            }

            string trimmedName = fileName.Trim();
            if (trimmedName.Length > 255 ||
                Path.IsPathRooted(trimmedName) ||
                trimmedName.Contains("..", StringComparison.Ordinal) ||
                trimmedName.IndexOf('/') >= 0 ||
                trimmedName.IndexOf('\\') >= 0 ||
                trimmedName.IndexOf(':') >= 0 ||
                trimmedName.IndexOf('\0') >= 0)
            {
                return false;
            }

            for (int i = 0; i < trimmedName.Length; i++)
            {
                if (char.IsControl(trimmedName[i])) return false;
            }

            if (!string.Equals(Path.GetFileName(trimmedName), trimmedName, StringComparison.Ordinal))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(expectedExtension) &&
                !string.Equals(Path.GetExtension(trimmedName), expectedExtension, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string canonicalRoot;
            string candidate;
            try
            {
                canonicalRoot = Path.GetFullPath(slotsDirectory.Trim())
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                candidate = Path.GetFullPath(Path.Combine(canonicalRoot, trimmedName));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException)
            {
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(canonicalRoot) ||
                PathSecurityHelper.IsUncOrDevicePath(candidate) ||
                PathSecurityHelper.HasReparsePointInPath(canonicalRoot) ||
                PathSecurityHelper.HasReparsePointInPath(candidate))
            {
                return false;
            }

            string rootPrefix = canonicalRoot + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            canonicalPath = candidate;
            return true;
        }

        public async Task<AvatarLoadResult> ActivateWardrobeSlotAsync(string slotId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(slotId))
            {
                return new AvatarLoadResult(false, ActiveModelPath, "Invalid wardrobe slot ID.");
            }

            WardrobeSlotEntry entry = FindSlot(slotId);
            if (entry == null)
            {
                return new AvatarLoadResult(false, ActiveModelPath, $"Wardrobe slot '{slotId}' was not found.");
            }

            if (!TryResolveSafeWardrobeSlotFilePath(_wardrobeSlotsDirectory, entry.vrmFileName, ".vrm", out string slotVrmPath) ||
                !File.Exists(slotVrmPath))
            {
                return new AvatarLoadResult(false, ActiveModelPath, $"Missing or invalid .vrm file for slot '{entry.displayName}'.");
            }

            return await LoadCustomVrmInternalAsync(slotVrmPath, entry.slotId, entry.displayName, cancellationToken);
        }

        public bool RenameWardrobeSlot(string slotId, string newDisplayName)
        {
            if (string.IsNullOrWhiteSpace(slotId) || string.IsNullOrWhiteSpace(newDisplayName)) return false;
            WardrobeSlotEntry entry = FindSlot(slotId);
            if (entry == null) return false;
            entry.displayName = newDisplayName.Trim();
            SaveWardrobeSlotsIndex();
            return true;
        }

        public bool DeleteWardrobeSlot(string slotId)
        {
            if (string.IsNullOrWhiteSpace(slotId)) return false;
            WardrobeSlotEntry entry = FindSlot(slotId);
            if (entry == null) return false;

            bool wasActive = string.Equals(ActiveWardrobeSlotId, entry.slotId, StringComparison.OrdinalIgnoreCase);
            _wardrobeSlots.Remove(entry);
            SaveWardrobeSlotsIndex();

            if (TryResolveSafeWardrobeSlotFilePath(_wardrobeSlotsDirectory, entry.vrmFileName, ".vrm", out string safeVrmPath))
            {
                TryDeleteFile(safeVrmPath);
            }
            if (TryResolveSafeWardrobeSlotFilePath(_wardrobeSlotsDirectory, entry.thumbnailFileName, ".png", out string safeThumbPath))
            {
                TryDeleteFile(safeThumbPath);
            }

            if (wasActive)
            {
                ReturnToBuiltInWardrobe();
            }
            return true;
        }

        public void ReturnToBuiltInWardrobe()
        {
            ActiveWardrobeSlotId = string.Empty;
            if (IsCustomAvatarActive)
            {
                ResetToDefaultAvatar();
            }
            _bridge?.WardrobeController?.ApplyWardrobeVisibilityImmediate();
        }

        public Texture2D LoadSlotThumbnailTexture(WardrobeSlotEntry entry)
        {
            if (entry == null ||
                !TryResolveSafeWardrobeSlotFilePath(_wardrobeSlotsDirectory, entry.thumbnailFileName, ".png", out string thumbPath) ||
                !File.Exists(thumbPath))
            {
                return null;
            }
            try
            {
                byte[] bytes = File.ReadAllBytes(thumbPath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                if (ImageConversion.LoadImage(tex, bytes))
                {
                    tex.hideFlags = HideFlags.HideAndDontSave;
                    return tex;
                }
                UnityEngine.Object.DestroyImmediate(tex);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VrmRuntimeAvatarLoader] Could not load slot thumbnail '{thumbPath}': {ex.Message}");
            }
            return null;
        }

        private WardrobeSlotEntry FindSlot(string slotId)
        {
            for (int i = 0; i < _wardrobeSlots.Count; i++)
            {
                if (string.Equals(_wardrobeSlots[i].slotId, slotId, StringComparison.OrdinalIgnoreCase))
                {
                    return _wardrobeSlots[i];
                }
            }
            return null;
        }

        private void LoadWardrobeSlotsIndex()
        {
            _wardrobeSlots.Clear();
            string indexPath = Path.Combine(_wardrobeSlotsDirectory, WardrobeIndexFileName);
            if (!File.Exists(indexPath) || PathSecurityHelper.HasReparsePointInPath(indexPath)) return;

            try
            {
                string json = File.ReadAllText(indexPath);
                var dto = JsonUtility.FromJson<WardrobeSlotsIndexDto>(json);
                if (dto?.slots != null)
                {
                    for (int i = 0; i < dto.slots.Count; i++)
                    {
                        WardrobeSlotEntry e = dto.slots[i];
                        if (e == null || string.IsNullOrWhiteSpace(e.slotId)) continue;
                        if (!TryResolveSafeWardrobeSlotFilePath(_wardrobeSlotsDirectory, e.vrmFileName, ".vrm", out string safeVrmPath) ||
                            !File.Exists(safeVrmPath))
                        {
                            continue;
                        }
                        if (!string.IsNullOrWhiteSpace(e.thumbnailFileName) &&
                            !TryResolveSafeWardrobeSlotFilePath(_wardrobeSlotsDirectory, e.thumbnailFileName, ".png", out _))
                        {
                            e.thumbnailFileName = string.Empty;
                        }
                        _wardrobeSlots.Add(e);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VrmRuntimeAvatarLoader] Could not read wardrobe slots index: {ex.Message}");
            }
        }

        private void SaveWardrobeSlotsIndex()
        {
            Directory.CreateDirectory(_wardrobeSlotsDirectory);
            var dto = new WardrobeSlotsIndexDto { slots = new List<WardrobeSlotEntry>(_wardrobeSlots) };
            string json = JsonUtility.ToJson(dto, prettyPrint: true);
            string indexPath = Path.Combine(_wardrobeSlotsDirectory, WardrobeIndexFileName);
            AtomicFileHelper.WriteAllTextAtomic(indexPath, json, AtomicFileHelper.Utf8NoBom);
        }

        private static void WriteSlotThumbnailFile(string vrmPath, string destThumbPath)
        {
            if (TryExtractVrmThumbnailPng(vrmPath, out byte[] embeddedPng) && embeddedPng != null && embeddedPng.Length > 16)
            {
                AtomicFileHelper.WriteAllBytesAtomic(destThumbPath, embeddedPng, writeThrough: false);
                return;
            }

            const int sz = 96;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, mipChain: false);
            float half = (sz - 1) * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float star = Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 3f)), 8f) * Mathf.Clamp01(1f - r * 1.15f);
                    Color bg = Color.Lerp(new Color(0.10f, 0.16f, 0.28f, 1f), new Color(0.18f, 0.34f, 0.52f, 1f), Mathf.Clamp01(0.5f + 0.5f * ny));
                    Color col = Color.Lerp(bg, new Color(0.62f, 0.94f, 1.0f, 1f), Mathf.Clamp01(star * 0.85f));
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();
            AtomicFileHelper.WriteAllBytesAtomic(destThumbPath, ImageConversion.EncodeToPNG(tex), writeThrough: false);
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static bool TryExtractVrmThumbnailPng(string vrmPath, out byte[] pngBytes)
        {
            pngBytes = null;
            try
            {
                byte[] bytes = File.ReadAllBytes(vrmPath);
                if (bytes.Length < 28) return false;
                uint magic = BitConverter.ToUInt32(bytes, 0);
                if (magic != 0x46546C67) return false;
                int jsonLen = BitConverter.ToInt32(bytes, 12);
                int jsonType = BitConverter.ToInt32(bytes, 16);
                if (jsonType != 0x4E4F534A || jsonLen <= 0 || 20 + jsonLen + 8 > bytes.Length) return false;

                string json = System.Text.Encoding.UTF8.GetString(bytes, 20, jsonLen);
                int binHeaderOff = 20 + jsonLen;
                int binLen = BitConverter.ToInt32(bytes, binHeaderOff);
                int binStart = binHeaderOff + 8;
                if (binLen <= 0 || binStart + binLen > bytes.Length) return false;

                if (!MiniJson.TryDeserialize(json, out object rootObj, out _) || !(rootObj is Dictionary<string, object> root))
                {
                    return false;
                }

                int imgIndex = -1;
                if (root.TryGetValue("extensions", out object extObj) && extObj is Dictionary<string, object> extensions)
                {
                    // VRM 1.0: extensions.VRMC_vrm.meta.thumbnailImage (glTF image index)
                    if (extensions.TryGetValue("VRMC_vrm", out object vrm1Obj) && vrm1Obj is Dictionary<string, object> vrm1 &&
                        vrm1.TryGetValue("meta", out object meta1Obj) && meta1Obj is Dictionary<string, object> meta1 &&
                        TryReadInt(meta1, "thumbnailImage", out int vrm1ImgIdx))
                    {
                        imgIndex = vrm1ImgIdx;
                    }
                    // VRM 0.x: extensions.VRM.meta.texture (glTF texture index -> textures[t].source)
                    else if (extensions.TryGetValue("VRM", out object vrm0Obj) && vrm0Obj is Dictionary<string, object> vrm0 &&
                        vrm0.TryGetValue("meta", out object meta0Obj) && meta0Obj is Dictionary<string, object> meta0 &&
                        TryReadInt(meta0, "texture", out int vrm0TexIdx) &&
                        root.TryGetValue("textures", out object texListObj) && texListObj is List<object> texList &&
                        vrm0TexIdx >= 0 && vrm0TexIdx < texList.Count &&
                        texList[vrm0TexIdx] is Dictionary<string, object> texDict &&
                        TryReadInt(texDict, "source", out int vrm0ImgIdx))
                    {
                        imgIndex = vrm0ImgIdx;
                    }
                }

                if (imgIndex < 0) return false;
                if (!root.TryGetValue("images", out object imgListObj) || !(imgListObj is List<object> imgList) || imgIndex >= imgList.Count) return false;
                if (!(imgList[imgIndex] is Dictionary<string, object> imgDict) || !TryReadInt(imgDict, "bufferView", out int bvIdx)) return false;
                if (!root.TryGetValue("bufferViews", out object bvListObj) || !(bvListObj is List<object> bvList) || bvIdx < 0 || bvIdx >= bvList.Count) return false;
                if (!(bvList[bvIdx] is Dictionary<string, object> bvDict)) return false;

                int bvOffset = TryReadInt(bvDict, "byteOffset", out int parsedOff) ? parsedOff : 0;
                if (!TryReadInt(bvDict, "byteLength", out int bvLength) || bvLength <= 16) return false;
                if (bvOffset < 0 || bvOffset + bvLength > binLen) return false;

                pngBytes = new byte[bvLength];
                Buffer.BlockCopy(bytes, binStart + bvOffset, pngBytes, 0, bvLength);
                return true;
            }
            catch (Exception)
            {
                // Fallback to generated badge
            }
            return false;
        }

        private static bool TryReadInt(Dictionary<string, object> dict, string key, out int value)
        {
            value = -1;
            if (dict == null || !dict.TryGetValue(key, out object raw) || raw == null) return false;
            if (raw is long l) { value = (int)l; return true; }
            if (raw is int i) { value = i; return true; }
            if (raw is double d) { value = (int)d; return true; }
            return false;
        }

        /// <summary>
        /// Converts a character-space gesture rotation into a target bone's localRotation using its T-pose rest frame.
        /// </summary>
        public static Quaternion ComputeRetargetedLocalRotation(
            Quaternion characterRotation,
            Quaternion targetInitLocal,
            Quaternion targetInitWorld)
        {
            Quaternion invInitWorld = Quaternion.Inverse(targetInitWorld);
            Quaternion qDeltaLocal = invInitWorld * characterRotation * targetInitWorld;
            return Quaternion.Normalize(targetInitLocal * qDeltaLocal);
        }

        private Vector3? ResolveSourceTemplateHipsRestPosition()
        {
            if (_bridge != null)
            {
                return new Vector3(0f, _bridge.RestHipsHeightMeters, 0f);
            }
            return null;
        }

        /// <summary>
        /// Retargets template gesture clips onto a target rig, recomputing bone-local rotations and
        /// preserving lower-body flags and scaled hips translation tracks when
        /// <paramref name="retargetFromCharacterSpace"/> is true.
        /// </summary>
        public static List<MiyukiUnityBridge.GestureClipData> RetargetGestureClips(
            IReadOnlyList<MiyukiUnityBridge.GestureClipData> templates,
            Transform rigRoot,
            Animator animator,
            Vrm10Instance vrm,
            bool retargetFromCharacterSpace = true,
            Vector3? sourceRestHipsLocalPos = null)
        {
            var result = new List<MiyukiUnityBridge.GestureClipData>();
            if (templates == null || rigRoot == null) return result;

            Quaternion invRootRot = Quaternion.Inverse(rigRoot.rotation);
            Transform targetHips = ResolveRigBone(rigRoot, animator, vrm, "hips");
            Vector3 targetHipsRestPos = targetHips != null ? targetHips.localPosition : new Vector3(0f, AvatarCalibrationProfile.ReferenceHipsHeightMeters, 0f);
            Vector3 srcHipsRestPos = sourceRestHipsLocalPos ?? new Vector3(0f, 0.944f, 0f);
            float hipsScale = Mathf.Clamp(
                Mathf.Max(0.25f, targetHipsRestPos.y) / Mathf.Max(0.25f, srcHipsRestPos.y),
                0.55f,
                1.85f);

            for (int c = 0; c < templates.Count; c++)
            {
                MiyukiUnityBridge.GestureClipData src = templates[c];
                if (src == null) continue;

                var dst = new MiyukiUnityBridge.GestureClipData
                {
                    name = src.name,
                    duration = src.duration,
                    loop = src.loop,
                    includesLowerBodyPose = src.includesLowerBodyPose,
                    tracks = new List<MiyukiUnityBridge.BonePoseTrack>()
                };

                if (src.tracks != null)
                {
                    for (int t = 0; t < src.tracks.Count; t++)
                    {
                        MiyukiUnityBridge.BonePoseTrack track = src.tracks[t];
                        if (track == null || string.IsNullOrEmpty(track.humanoidBone)) continue;

                        Transform targetBone = ResolveRigBone(rigRoot, animator, vrm, track.humanoidBone);
                        if (targetBone == null) continue;

                        Quaternion[] retargetedRots = RetargetTrackRotations(
                            track,
                            targetBone,
                            invRootRot,
                            retargetFromCharacterSpace,
                            src.includesLowerBodyPose);

                        Vector3[] retargetedPositions = RetargetTrackPositions(
                            track,
                            targetBone,
                            retargetFromCharacterSpace,
                            srcHipsRestPos,
                            targetHipsRestPos,
                            hipsScale);

                        dst.tracks.Add(new MiyukiUnityBridge.BonePoseTrack
                        {
                            humanoidBone = track.humanoidBone,
                            boneTransform = targetBone,
                            times = track.times != null ? (float[])track.times.Clone() : Array.Empty<float>(),
                            rotations = retargetedRots,
                            characterRotations = track.characterRotations != null
                                ? (Quaternion[])track.characterRotations.Clone()
                                : Array.Empty<Quaternion>(),
                            localPositions = retargetedPositions
                        });
                    }
                }

                result.Add(dst);
            }

            return result;
        }

        private static Vector3[] RetargetTrackPositions(
            MiyukiUnityBridge.BonePoseTrack track,
            Transform targetBone,
            bool retargetFromCharacterSpace,
            Vector3 srcHipsRestPos,
            Vector3 targetHipsRestPos,
            float hipsScale)
        {
            if (track.localPositions == null || track.localPositions.Length == 0)
            {
                return Array.Empty<Vector3>();
            }

            if (!retargetFromCharacterSpace)
            {
                return (Vector3[])track.localPositions.Clone();
            }

            bool isHips = string.Equals(track.humanoidBone, "hips", StringComparison.OrdinalIgnoreCase);
            int count = track.localPositions.Length;
            var positions = new Vector3[count];
            Vector3 targetRest = isHips ? targetHipsRestPos : targetBone.localPosition;
            Vector3 srcRest = isHips ? srcHipsRestPos : track.localPositions[0];

            for (int k = 0; k < count; k++)
            {
                Vector3 delta = track.localPositions[k] - srcRest;
                positions[k] = targetRest + delta * hipsScale;
            }

            return positions;
        }

        private static Quaternion[] RetargetTrackRotations(
            MiyukiUnityBridge.BonePoseTrack track,
            Transform targetBone,
            Quaternion invRootRot,
            bool retargetFromCharacterSpace,
            bool isLowerBodyClip)
        {
            if (!retargetFromCharacterSpace)
            {
                return track.rotations != null ? (Quaternion[])track.rotations.Clone() : Array.Empty<Quaternion>();
            }

            // GLB lower-body clips (Seated_*, Desk_HeadRest_ASMR_Loop, Dance_*) store VRM 1.0 normalized
            // bone-local rotations in track.rotations and cumulative world orientations in characterRotations.
            // Retarget using track.rotations so parent rotations are never double-applied on child limbs.
            Quaternion[] sourceRots = isLowerBodyClip && track.rotations != null && track.rotations.Length > 0
                ? track.rotations
                : (track.characterRotations != null && track.characterRotations.Length > 0
                    ? track.characterRotations
                    : null);

            if (sourceRots == null)
            {
                return track.rotations != null ? (Quaternion[])track.rotations.Clone() : Array.Empty<Quaternion>();
            }

            Quaternion targetInitLocal = targetBone.localRotation;
            Quaternion targetInitWorld = invRootRot * targetBone.rotation;

            int count = sourceRots.Length;
            var rots = new Quaternion[count];
            for (int k = 0; k < count; k++)
            {
                rots[k] = ComputeRetargetedLocalRotation(sourceRots[k], targetInitLocal, targetInitWorld);
                if (k > 0 && Quaternion.Dot(rots[k - 1], rots[k]) < 0f)
                {
                    rots[k] = new Quaternion(-rots[k].x, -rots[k].y, -rots[k].z, -rots[k].w);
                }
            }
            return rots;
        }

        public static async Task<GameObject> LoadExternalVrmRootAsync(string sourceFilePath, CancellationToken cancellationToken = default)
        {
            VrmValidationResult validation = VrmModelValidator.ValidateFileAndReadBytes(sourceFilePath, out byte[] validatedBytes);
            if (!validation.IsValid || validatedBytes == null)
            {
                Debug.LogWarning($"[VrmRuntimeAvatarLoader] Rejected external VRM '{sourceFilePath}': {validation.ErrorMessage}");
                return null;
            }

            Vrm10Instance vrm = await DefaultLoadVrmBytesAsync(validatedBytes, cancellationToken);
            return vrm != null ? vrm.gameObject : null;
        }

        private static Task<Vrm10Instance> DefaultLoadVrmBytesAsync(byte[] bytes, CancellationToken ct)
        {
            IMaterialDescriptorGenerator materialGenerator =
                Vrm10MaterialDescriptorGeneratorUtility.GetValidVrm10MaterialDescriptorGenerator();

            return Vrm10.LoadBytesAsync(
                bytes,
                canLoadVrm0X: true,
                controlRigGenerationOption: ControlRigGenerationOption.None,
                showMeshes: true,
                materialGenerator: materialGenerator,
                ct: ct);
        }

        private static Task<Vrm10Instance> DefaultLoadVrmAsync(string path, CancellationToken ct)
        {
            VrmValidationResult validation = VrmModelValidator.ValidateFileAndReadBytes(path, out byte[] validatedBytes);
            if (!validation.IsValid || validatedBytes == null)
            {
                return Task.FromException<Vrm10Instance>(new InvalidDataException(validation.ErrorMessage));
            }
            return DefaultLoadVrmBytesAsync(validatedBytes, ct);
        }

        private static bool IsValidHumanoidRig(Transform rigRoot, Animator animator, Vrm10Instance vrm)
        {
            bool hasHumanoidAnimator = animator != null && animator.isHuman;
            bool hasHumanoidVrm = vrm != null && vrm.TryGetBoneTransform(HumanBodyBones.Hips, out _);
            if (!hasHumanoidAnimator && !hasHumanoidVrm) return false;

            Transform head = ResolveRigBone(rigRoot, animator, vrm, "Head");
            Transform hips = ResolveRigBone(rigRoot, animator, vrm, "Hips");
            return head != null && hips != null;
        }

        private static string CommitStagingToCache(string stagingPath, string destPath)
        {
            AtomicFileHelper.ReplaceOrMoveAtomic(stagingPath, destPath);
            return destPath;
        }

        private static void TryDeleteFile(string path)
        {
            AtomicFileHelper.TryDeleteTempFile(path, nameof(VrmRuntimeAvatarLoader));
        }

        private void ConfigureLoadedRig(GameObject newRoot, Vrm10Instance loadedVrm)
        {
            Transform parent = _defaultAvatarRoot != null ? _defaultAvatarRoot.transform.parent : null;
            if (parent != null)
            {
                newRoot.transform.SetParent(parent, worldPositionStays: false);
            }

            newRoot.transform.localPosition = Vector3.zero;
            newRoot.transform.localRotation = Quaternion.identity;
            newRoot.transform.localScale = Vector3.one;

            loadedVrm.enabled = true;
            loadedVrm.UpdateType = Vrm10Instance.UpdateTypes.LateUpdate;

            Animator anim = newRoot.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                anim.applyRootMotion = false;
            }

            SkinnedMeshRenderer[] renderers = newRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].updateWhenOffscreen = true;
                }
            }
        }

        private static Transform ResolveRigBone(Transform rigRoot, Animator animator, Vrm10Instance vrm, string vrmBoneName)
        {
            if (MiyukiUnityBridge.TryMapVrmBoneToUnity(vrmBoneName, out HumanBodyBones unityBone))
            {
                if (animator != null && animator.isHuman)
                {
                    Transform animBone = animator.GetBoneTransform(unityBone);
                    if (animBone != null) return animBone;
                }

                if (vrm != null && vrm.TryGetBoneTransform(unityBone, out Transform vrmBone))
                {
                    return vrmBone;
                }
            }

            return FindChildRecursive(rigRoot, vrmBoneName);
        }

        private static void AttachHitColliders(Transform rigRoot, Animator animator, Vrm10Instance vrm)
        {
            Transform headBone = ResolveRigBone(rigRoot, animator, vrm, "Head") ?? rigRoot;
            if (FindChildRecursive(rigRoot, "HeadHitCollider") == null)
            {
                var headHit = new GameObject("HeadHitCollider");
                headHit.transform.SetParent(headBone, false);
                headHit.transform.localPosition = headBone == rigRoot ? new Vector3(0f, 1.45f, 0f) : new Vector3(0f, 0.08f, 0f);
                var sphere = headHit.AddComponent<SphereCollider>();
                sphere.radius = 0.16f;
                sphere.center = Vector3.zero;
            }

            Transform chestBone = ResolveRigBone(rigRoot, animator, vrm, "UpperChest")
                ?? ResolveRigBone(rigRoot, animator, vrm, "Chest")
                ?? ResolveRigBone(rigRoot, animator, vrm, "Spine")
                ?? rigRoot;

            if (FindChildRecursive(rigRoot, "BodyHitCollider") == null)
            {
                var bodyHit = new GameObject("BodyHitCollider");
                bodyHit.transform.SetParent(chestBone, false);
                bodyHit.transform.localPosition = chestBone == rigRoot ? new Vector3(0f, 0.95f, 0f) : Vector3.zero;
                var capsule = bodyHit.AddComponent<CapsuleCollider>();
                capsule.radius = 0.20f;
                capsule.height = 0.75f;
                capsule.center = Vector3.zero;
            }
        }

        private static Transform FindChildRecursive(Transform parent, string name)
        {
            if (parent == null || string.IsNullOrEmpty(name)) return null;
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindChildRecursive(parent.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        private static void DestroyGameObjectSafe(GameObject target)
        {
            if (target == null) return;
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(target);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
