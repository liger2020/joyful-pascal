using System;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Persists and applies the non-destructive Dual-Style Shader Lab profile
    /// in a dedicated sidecar JSON (lookdev_shader_lab.json) under %LOCALAPPDATA%
    /// so locked DesktopSettings / CompanionSettings DTO field counts remain untouched.
    /// </summary>
    public sealed class LookDevShaderLabService
    {
        public const string SidecarFileName = "lookdev_shader_lab.json";
        public const long MaxProfileBytes = 64L * 1024L;

        private readonly MiyukiUnityBridge _bridge;
        private readonly string _storageRoot;
        private LookDevShaderLabProfile _profile;

        public event Action<LookDevShaderLabProfile> ProfileChanged;

        public LookDevShaderLabProfile CurrentProfile => _profile.Clone();
        public string StorageRoot => _storageRoot;
        public string ProfileFilePath => Path.Combine(_storageRoot, SidecarFileName);

        public LookDevShaderLabService(MiyukiUnityBridge bridge, string storageRootOverride = null)
        {
            _bridge = bridge;
            _storageRoot = !string.IsNullOrWhiteSpace(storageRootOverride)
                ? storageRootOverride
                : CompanionStoragePaths.GetDefaultStorageDirectory();
            _profile = LoadProfileFromDisk();
        }

        public LookDevShaderLabProfile ApplyPreset(string presetId, bool persist = true)
        {
            LookDevShaderLabProfile next = LookDevShaderLabPresetCatalog.CreatePreset(presetId);
            next.lumenMirrorTier = _profile.lumenMirrorTier;
            return ApplyProfile(next, persist);
        }

        public LookDevShaderLabProfile ApplyProfile(LookDevShaderLabProfile profile, bool persist = true)
        {
            _profile = LookDevShaderLabPresetCatalog.Sanitize(profile);
            if (persist)
            {
                SaveProfileToDisk(_profile);
            }
            ReapplyToBridge();
            ProfileChanged?.Invoke(_profile.Clone());
            return _profile.Clone();
        }

        public LookDevShaderLabProfile ResetToCalibrated(bool persist = true)
        {
            LookDevShaderLabProfile def = LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
            def.lumenMirrorTier = _profile.lumenMirrorTier;
            return ApplyProfile(def, persist);
        }

        public void SetLumenMirrorTier(string tier, bool persist = true)
        {
            _profile.lumenMirrorTier = LookDevShaderLabPresetCatalog.NormalizeLumenTier(tier);
            if (persist)
            {
                SaveProfileToDisk(_profile);
            }
            _bridge?.SetLumenMirrorTier(_profile.lumenMirrorTier);
            ProfileChanged?.Invoke(_profile.Clone());
        }

        public int ReapplyToBridge()
        {
            if (_bridge == null) return 0;
            _bridge.SetLumenMirrorTier(_profile.lumenMirrorTier);
            return _bridge.ApplyLookDevShaderLabProfile(_profile);
        }

        public string GetActiveFaceSdfBadge()
        {
            if (_bridge == null) return "SDF: Default";
            _bridge.ResolveActiveFaceSdfSource(out string label);
            return $"SDF: {label}";
        }

        public bool RebakeActiveFaceSdf(string cacheKeyHint, out string statusMessage, bool forceRebake = true)
        {
            if (_bridge == null)
            {
                statusMessage = "Avatar bridge is unavailable.";
                return false;
            }
            bool ok = _bridge.RebakeActiveAvatarFaceSdf(cacheKeyHint, _storageRoot, out statusMessage, forceRebake);
            if (ok)
            {
                ReapplyToBridge();
            }
            return ok;
        }

        private LookDevShaderLabProfile LoadProfileFromDisk()
        {
            try
            {
                string path = ResolveSafeProfilePath();
                if (string.IsNullOrEmpty(path) || !File.Exists(path) || PathSecurityHelper.HasReparsePointInPath(path))
                {
                    return LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
                }

                var info = new FileInfo(path);
                if (info.Length <= 2 || info.Length > MaxProfileBytes)
                {
                    return LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
                }

                string json = File.ReadAllText(path, Encoding.UTF8);
                LookDevShaderLabProfile parsed = JsonUtility.FromJson<LookDevShaderLabProfile>(json);
                return LookDevShaderLabPresetCatalog.Sanitize(parsed);
            }
            catch (Exception)
            {
                return LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
            }
        }

        private void SaveProfileToDisk(LookDevShaderLabProfile profile)
        {
            string tmp = null;
            try
            {
                string path = ResolveSafeProfilePath();
                if (string.IsNullOrEmpty(path)) return;

                string dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir)) return;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                tmp = path + ".tmp";
                if (PathSecurityHelper.HasReparsePointInPath(dir) ||
                    PathSecurityHelper.HasReparsePointInPath(path) ||
                    PathSecurityHelper.HasReparsePointInPath(tmp))
                {
                    return;
                }

                string json = JsonUtility.ToJson(LookDevShaderLabPresetCatalog.Sanitize(profile), prettyPrint: true);
                File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                if (PathSecurityHelper.HasReparsePointInPath(path)) return;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(tmp, path);
            }
            catch (Exception)
            {
                // Sidecar persistence failure must never crash live Look-Dev sliders.
            }
            finally
            {
                try
                {
                    if (!string.IsNullOrEmpty(tmp) && File.Exists(tmp) && !PathSecurityHelper.HasReparsePointInPath(tmp))
                    {
                        File.Delete(tmp);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        private string ResolveSafeProfilePath()
        {
            if (string.IsNullOrWhiteSpace(_storageRoot) || !Path.IsPathRooted(_storageRoot) || PathSecurityHelper.IsUncOrDevicePath(_storageRoot))
            {
                return null;
            }
            try
            {
                string fullRoot = Path.GetFullPath(_storageRoot);
                string normRoot = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (PathSecurityHelper.HasReparsePointInPath(fullRoot)) return null;
                string fullFile = Path.GetFullPath(Path.Combine(fullRoot, SidecarFileName));
                if (!fullFile.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                if (PathSecurityHelper.HasReparsePointInPath(fullFile)) return null;
                return fullFile;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
