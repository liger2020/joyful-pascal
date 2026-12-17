using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UniGLTF;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum VrmaExpressionCategory
    {
        Emotion,
        Blink,
        Viseme,
        Look,
        Custom
    }

    /// <summary>
    /// Loads external .vrma (VRMC_vrm_animation) files natively via UniVRM10 Vrm10AnimationInstance,
    /// exposing deterministic Humanoid normalized-pose retargeting and facial expression tracks.
    /// </summary>
    public sealed class VrmaMotionClip : IDisposable
    {
        private const float LoopSeamBlendSeconds = 0.20f;

        private struct CachedExpressionEntry
        {
            public string Name;
            public Func<float> Getter;
            public VrmaExpressionCategory Category;
        }

        internal struct LookCurveEntry
        {
            public string Name;
            public AnimationCurve Curve;
        }

        public string FilePath { get; }
        public Vrm10AnimationInstance AnimationInstance { get; }
        public AnimationClip Clip { get; }
        public float DurationSeconds { get; }

        public bool HasEmotionExpressions { get; }
        public bool HasBlinkExpressions { get; }
        public bool HasVisemeExpressions { get; }
        public bool HasLookExpressions { get; }
        public bool HasCustomExpressions { get; }
        public bool HasExpressions =>
            HasEmotionExpressions ||
            HasBlinkExpressions ||
            HasVisemeExpressions ||
            HasLookExpressions ||
            HasCustomExpressions;

        public LookAtInput? CurrentLookAt { get; private set; }

        private readonly GameObject _rootGo;
        private readonly float _sourceHipsTPoseY;
        private readonly bool _hasHipsTPose;
        private readonly Vector3 _hipsTPosePos;
        private readonly (HumanBodyBones bone, HumanBodyBones parent)[] _cachedBoneParents;
        private readonly CachedExpressionEntry[] _cachedExpressions;
        private readonly LookCurveEntry[] _lookCurves;

        private readonly Quaternion[] _seamRotsA;
        private readonly float[] _seamExprsA;
        private readonly float[] _seamLooksA;
        private bool _disposed;

        internal VrmaMotionClip(
            string filePath,
            GameObject rootGo,
            Vrm10AnimationInstance instance,
            AnimationClip clip,
            LookCurveEntry[] lookCurves)
        {
            FilePath = filePath;
            _rootGo = rootGo;
            AnimationInstance = instance;
            Clip = clip;
            DurationSeconds = clip != null ? Mathf.Max(0.1f, clip.length) : 1.0f;
            _lookCurves = lookCurves ?? Array.Empty<LookCurveEntry>();

            _sourceHipsTPoseY = 1.0f;
            var bonePairs = new List<(HumanBodyBones, HumanBodyBones)>(64);
            if (instance != null && instance.ControlRig.Item2 != null)
            {
                ITPoseProvider tPoseProvider = instance.ControlRig.Item2;
                foreach (var pair in tPoseProvider.EnumerateBoneParentPairs())
                {
                    bonePairs.Add(pair);
                }

                var hipsTf = tPoseProvider.GetWorldTransform(HumanBodyBones.Hips);
                if (hipsTf.HasValue)
                {
                    _hasHipsTPose = true;
                    _hipsTPosePos = hipsTf.Value.Translation;
                    if (_hipsTPosePos.y > 0.1f)
                    {
                        _sourceHipsTPoseY = _hipsTPosePos.y;
                    }
                }
            }
            _cachedBoneParents = bonePairs.ToArray();

            bool hasEmotion = false;
            bool hasBlink = false;
            bool hasViseme = false;
            bool hasLook = _lookCurves.Length > 0 || (instance != null && instance.LookAt.HasValue);
            bool hasCustom = false;

            var exprEntries = new List<CachedExpressionEntry>(16);
            if (instance != null && instance.ExpressionMap != null)
            {
                foreach (var kvp in instance.ExpressionMap)
                {
                    if (kvp.Value == null) continue;
                    string keyName = kvp.Key.Preset == ExpressionPreset.custom
                        ? kvp.Key.Name
                        : kvp.Key.Preset.ToString();
                    if (string.IsNullOrEmpty(keyName)) continue;

                    VrmaExpressionCategory category = ClassifyExpression(kvp.Key.Preset);
                    switch (category)
                    {
                        case VrmaExpressionCategory.Emotion: hasEmotion = true; break;
                        case VrmaExpressionCategory.Blink: hasBlink = true; break;
                        case VrmaExpressionCategory.Viseme: hasViseme = true; break;
                        case VrmaExpressionCategory.Look: hasLook = true; break;
                        case VrmaExpressionCategory.Custom: hasCustom = true; break;
                    }

                    exprEntries.Add(new CachedExpressionEntry
                    {
                        Name = keyName,
                        Getter = kvp.Value,
                        Category = category
                    });
                }
            }

            _cachedExpressions = exprEntries.ToArray();
            HasEmotionExpressions = hasEmotion;
            HasBlinkExpressions = hasBlink;
            HasVisemeExpressions = hasViseme;
            HasLookExpressions = hasLook;
            HasCustomExpressions = hasCustom;

            _seamRotsA = _cachedBoneParents.Length > 0 ? new Quaternion[_cachedBoneParents.Length] : Array.Empty<Quaternion>();
            _seamExprsA = _cachedExpressions.Length > 0 ? new float[_cachedExpressions.Length] : Array.Empty<float>();
            _seamLooksA = _lookCurves.Length > 0 ? new float[_lookCurves.Length] : Array.Empty<float>();
        }

        private static VrmaExpressionCategory ClassifyExpression(ExpressionPreset preset)
        {
            switch (preset)
            {
                case ExpressionPreset.blink:
                case ExpressionPreset.blinkLeft:
                case ExpressionPreset.blinkRight:
                    return VrmaExpressionCategory.Blink;
                case ExpressionPreset.aa:
                case ExpressionPreset.ih:
                case ExpressionPreset.ou:
                case ExpressionPreset.ee:
                case ExpressionPreset.oh:
                    return VrmaExpressionCategory.Viseme;
                case ExpressionPreset.lookUp:
                case ExpressionPreset.lookDown:
                case ExpressionPreset.lookLeft:
                case ExpressionPreset.lookRight:
                    return VrmaExpressionCategory.Look;
                case ExpressionPreset.custom:
                    return VrmaExpressionCategory.Custom;
                default:
                    return VrmaExpressionCategory.Emotion;
            }
        }

        public void EvaluateAtTime(
            float timeSeconds,
            float targetHipsHeightMeters,
            out Vector3 hipsOffsetUnity,
            Dictionary<HumanBodyBones, Quaternion> normalizedRotationsOut,
            Dictionary<string, float> expressionWeightsOut)
        {
            EvaluateAtTime(
                timeSeconds,
                targetHipsHeightMeters,
                out hipsOffsetUnity,
                normalizedRotationsOut,
                expressionWeightsOut,
                out _);
        }

        public void EvaluateAtTime(
            float timeSeconds,
            float targetHipsHeightMeters,
            out Vector3 hipsOffsetUnity,
            Dictionary<HumanBodyBones, Quaternion> normalizedRotationsOut,
            Dictionary<string, float> expressionWeightsOut,
            out LookAtInput? lookAtOut)
        {
            hipsOffsetUnity = Vector3.zero;
            lookAtOut = null;
            CurrentLookAt = null;
            normalizedRotationsOut?.Clear();
            expressionWeightsOut?.Clear();
            if (_disposed || AnimationInstance == null || _rootGo == null) return;

            float scale = targetHipsHeightMeters > 0.25f
                ? Mathf.Clamp(targetHipsHeightMeters / Mathf.Max(0.2f, _sourceHipsTPoseY), 0.5f, 1.6f)
                : 1.0f;

            float t = DurationSeconds > 1e-4f ? Mathf.Repeat(timeSeconds, DurationSeconds) : 0f;
            float seamWindow = DurationSeconds > 0.35f ? Mathf.Min(LoopSeamBlendSeconds, DurationSeconds * 0.25f) : 0f;
            float seamStart = DurationSeconds - seamWindow;

            if (Clip != null && seamWindow > 1e-4f && t >= seamStart)
            {
                float blendAlpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - seamStart) / seamWindow));

                // Sample pose A at t into pre-allocated scratch buffers (zero GC)
                Clip.SampleAnimation(_rootGo, t);
                Vector3 hipsA = Vector3.zero;
                INormalizedPoseProvider poseProvider = AnimationInstance.ControlRig.Item1;
                if (poseProvider != null)
                {
                    if (normalizedRotationsOut != null)
                    {
                        for (int i = 0; i < _cachedBoneParents.Length; i++)
                        {
                            var bp = _cachedBoneParents[i];
                            _seamRotsA[i] = poseProvider.GetNormalizedLocalRotation(bp.bone, bp.parent);
                        }
                    }
                    if (_hasHipsTPose)
                    {
                        hipsA = (poseProvider.GetRawHipsPosition() - _hipsTPosePos) * scale;
                    }
                }
                if (expressionWeightsOut != null)
                {
                    for (int i = 0; i < _cachedExpressions.Length; i++)
                    {
                        _seamExprsA[i] = Mathf.Clamp01(_cachedExpressions[i].Getter());
                    }
                    for (int i = 0; i < _lookCurves.Length; i++)
                    {
                        _seamLooksA[i] = Mathf.Clamp01(_lookCurves[i].Curve.Evaluate(t));
                    }
                }

                // Sample pose B at t=0f and blend into outputs
                Clip.SampleAnimation(_rootGo, 0f);
                Vector3 hipsB = Vector3.zero;
                poseProvider = AnimationInstance.ControlRig.Item1;
                if (poseProvider != null)
                {
                    if (normalizedRotationsOut != null)
                    {
                        for (int i = 0; i < _cachedBoneParents.Length; i++)
                        {
                            var bp = _cachedBoneParents[i];
                            Quaternion rotB = poseProvider.GetNormalizedLocalRotation(bp.bone, bp.parent);
                            normalizedRotationsOut[bp.bone] = Quaternion.Slerp(_seamRotsA[i], rotB, blendAlpha);
                        }
                    }
                    if (_hasHipsTPose)
                    {
                        hipsB = (poseProvider.GetRawHipsPosition() - _hipsTPosePos) * scale;
                    }
                }
                hipsOffsetUnity = Vector3.Lerp(hipsA, hipsB, blendAlpha);

                if (expressionWeightsOut != null)
                {
                    for (int i = 0; i < _cachedExpressions.Length; i++)
                    {
                        float exprB = Mathf.Clamp01(_cachedExpressions[i].Getter());
                        expressionWeightsOut[_cachedExpressions[i].Name] = Mathf.Lerp(_seamExprsA[i], exprB, blendAlpha);
                    }
                    for (int i = 0; i < _lookCurves.Length; i++)
                    {
                        float lookB = Mathf.Clamp01(_lookCurves[i].Curve.Evaluate(0f));
                        expressionWeightsOut[_lookCurves[i].Name] = Mathf.Lerp(_seamLooksA[i], lookB, blendAlpha);
                    }
                }

                CurrentLookAt = AnimationInstance.LookAt;
                lookAtOut = CurrentLookAt;
                return;
            }

            if (Clip != null)
            {
                Clip.SampleAnimation(_rootGo, t);
            }

            INormalizedPoseProvider activePoseProvider = AnimationInstance.ControlRig.Item1;
            if (activePoseProvider != null)
            {
                if (normalizedRotationsOut != null)
                {
                    for (int i = 0; i < _cachedBoneParents.Length; i++)
                    {
                        var bp = _cachedBoneParents[i];
                        normalizedRotationsOut[bp.bone] = activePoseProvider.GetNormalizedLocalRotation(bp.bone, bp.parent);
                    }
                }
                if (_hasHipsTPose)
                {
                    hipsOffsetUnity = (activePoseProvider.GetRawHipsPosition() - _hipsTPosePos) * scale;
                }
            }

            if (expressionWeightsOut != null)
            {
                for (int i = 0; i < _cachedExpressions.Length; i++)
                {
                    expressionWeightsOut[_cachedExpressions[i].Name] = Mathf.Clamp01(_cachedExpressions[i].Getter());
                }
                for (int i = 0; i < _lookCurves.Length; i++)
                {
                    expressionWeightsOut[_lookCurves[i].Name] = Mathf.Clamp01(_lookCurves[i].Curve.Evaluate(t));
                }
            }

            CurrentLookAt = AnimationInstance.LookAt;
            lookAtOut = CurrentLookAt;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_rootGo != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_rootGo);
                else UnityEngine.Object.DestroyImmediate(_rootGo);
            }
        }
    }

    public static class VrmaMotionLoader
    {
        public const long MaxVrmaFileSizeBytes = 64L * 1024L * 1024L;

        private static readonly Regex PresetLookNodeRegex = new Regex(
            "\"(lookUp|lookDown|lookLeft|lookRight)\"\\s*:\\s*\\{\\s*\"node\"\\s*:\\s*(\\d+)",
            RegexOptions.Compiled);

        public static async Task<VrmaMotionClip> LoadAsync(string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new FileNotFoundException("VRMA file not found.", filePath);
            }

            if (PathSecurityHelper.IsUncOrDevicePath(filePath))
            {
                throw new InvalidDataException("Refused UNC or device VRMA path.");
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("VRMA file not found.", filePath);
            }

            if (PathSecurityHelper.HasReparsePointInPath(filePath))
            {
                throw new InvalidDataException("Refused symbolic link or junction VRMA path.");
            }

            string ext = Path.GetExtension(filePath);
            if (!string.Equals(ext, ".vrma", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Unsupported animation extension '{ext}'. Expected .vrma.", nameof(filePath));
            }

            var fileInfo = new FileInfo(filePath);
            if (fileInfo.Length <= 0 || fileInfo.Length > MaxVrmaFileSizeBytes)
            {
                throw new InvalidDataException($"VRMA file size {fileInfo.Length} bytes exceeds allowed range (1..{MaxVrmaFileSizeBytes}).");
            }

            using GltfData data = Application.isPlaying
                ? await Task.Run(() => new AutoGltfFileParser(filePath).Parse(), cancellationToken)
                : new AutoGltfFileParser(filePath).Parse();

            cancellationToken.ThrowIfCancellationRequested();

            VrmaMotionClip.LookCurveEntry[] lookCurves = ExtractPresetLookCurves(data);

            var vrmaData = new VrmAnimationData(data);
            using var importer = new VrmAnimationImporter(vrmaData);
            IAwaitCaller awaitCaller = Application.isPlaying
                ? (IAwaitCaller)new RuntimeOnlyAwaitCaller()
                : new ImmediateCaller();
            RuntimeGltfInstance instance = await importer.LoadAsync(awaitCaller);

            if (cancellationToken.IsCancellationRequested)
            {
                if (instance != null && instance.gameObject != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(instance.gameObject);
                    else UnityEngine.Object.DestroyImmediate(instance.gameObject);
                }
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (instance == null || instance.gameObject == null)
            {
                throw new InvalidOperationException("UniVRM10 failed to instantiate VRMA.");
            }

            GameObject rootGo = instance.gameObject;
            rootGo.name = $"VrmaMotion_{Path.GetFileNameWithoutExtension(filePath)}";
            rootGo.hideFlags = HideFlags.DontSave;

            var vrma = rootGo.GetComponent<Vrm10AnimationInstance>();
            if (vrma == null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(rootGo);
                else UnityEngine.Object.DestroyImmediate(rootGo);
                throw new InvalidOperationException("Loaded glTF does not contain VRMC_vrm_animation / Vrm10AnimationInstance.");
            }

            if (vrma.BoxMan != null)
            {
                vrma.BoxMan.enabled = false;
            }
            foreach (Renderer r in rootGo.GetComponentsInChildren<Renderer>(true))
            {
                r.enabled = false;
            }

            AnimationClip clip = null;
            var legacyAnim = rootGo.GetComponent<Animation>();
            if (legacyAnim != null)
            {
                clip = legacyAnim.clip;
                if (clip == null)
                {
                    foreach (AnimationState st in legacyAnim)
                    {
                        if (st?.clip != null)
                        {
                            clip = st.clip;
                            break;
                        }
                    }
                }
                legacyAnim.playAutomatically = false;
                legacyAnim.Stop();
            }

            return new VrmaMotionClip(filePath, rootGo, vrma, clip, lookCurves);
        }

        private static VrmaMotionClip.LookCurveEntry[] ExtractPresetLookCurves(GltfData data)
        {
            if (data == null || data.GLTF == null || data.GLTF.animations == null || data.GLTF.animations.Count == 0)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            string json = data.Json;
            if (string.IsNullOrEmpty(json))
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            int vrmaIdx = json.IndexOf("\"VRMC_vrm_animation\"", StringComparison.Ordinal);
            if (vrmaIdx < 0)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            int presetIdx = json.IndexOf("\"preset\"", vrmaIdx, StringComparison.Ordinal);
            if (presetIdx < 0)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            int searchLen = Mathf.Min(2048, json.Length - presetIdx);
            MatchCollection matches = PresetLookNodeRegex.Matches(json.Substring(presetIdx, searchLen));
            if (matches.Count == 0)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            var gltfAnimation = data.GLTF.animations[0];
            if (gltfAnimation.channels == null || gltfAnimation.samplers == null)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            var result = new List<VrmaMotionClip.LookCurveEntry>(4);
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in matches)
            {
                string exprName = m.Groups[1].Value;
                if (!seenNames.Add(exprName)) continue;
                if (!int.TryParse(m.Groups[2].Value, out int nodeIndex)) continue;

                for (int c = 0; c < gltfAnimation.channels.Count; c++)
                {
                    var ch = gltfAnimation.channels[c];
                    if (ch?.target == null || ch.target.node != nodeIndex) continue;
                    if (!string.Equals(ch.target.path, "translation", StringComparison.OrdinalIgnoreCase)) continue;
                    if (ch.sampler < 0 || ch.sampler >= gltfAnimation.samplers.Count) continue;

                    var sampler = gltfAnimation.samplers[ch.sampler];
                    int accessorCount = data.GLTF.accessors != null ? data.GLTF.accessors.Count : 0;
                    if (sampler == null ||
                        sampler.input < 0 || sampler.input >= accessorCount ||
                        sampler.output < 0 || sampler.output >= accessorCount)
                    {
                        continue;
                    }
                    var input = data.GetArrayFromAccessor<float>(sampler.input);
                    var output = data.FlatternFloatArrayFromAccessor(sampler.output);
                    if (input.Length == 0 || output.Length < input.Length * 3) break;

                    var curve = new AnimationCurve();
                    for (int k = 0; k < input.Length; k++)
                    {
                        float t = input[k];
                        float v = output[k * 3];
                        if (!float.IsFinite(t) || !float.IsFinite(v)) continue;
                        curve.AddKey(new Keyframe(t, v, 0f, 0f));
                    }
                    result.Add(new VrmaMotionClip.LookCurveEntry
                    {
                        Name = exprName,
                        Curve = curve
                    });
                    break;
                }
            }

            return result.Count > 0 ? result.ToArray() : Array.Empty<VrmaMotionClip.LookCurveEntry>();
        }
    }
}
