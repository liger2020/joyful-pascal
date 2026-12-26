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

        internal struct SmoothRotTrack
        {
            public Transform Target;
            public float[] Times;
            public Quaternion[] Values;
        }

        internal struct SmoothPosTrack
        {
            public Transform Target;
            public float[] Times;
            public Vector3[] Values;
        }

        public string FilePath { get; }
        public Vrm10AnimationInstance AnimationInstance { get; }
        public AnimationClip Clip { get; }
        public float DurationSeconds { get; }
        public int SmoothSplineTrackCount => _smoothRotTracks.Length + _smoothPosTracks.Length;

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
        private readonly SmoothRotTrack[] _smoothRotTracks;
        private readonly SmoothPosTrack[] _smoothPosTracks;

        private readonly Quaternion[] _seamRotsA;
        private readonly float[] _seamExprsA;
        private readonly float[] _seamLooksA;
        private bool _disposed;

        internal VrmaMotionClip(
            string filePath,
            GameObject rootGo,
            Vrm10AnimationInstance instance,
            AnimationClip clip,
            LookCurveEntry[] lookCurves,
            SmoothRotTrack[] smoothRotTracks = null,
            SmoothPosTrack[] smoothPosTracks = null)
        {
            FilePath = filePath;
            _rootGo = rootGo;
            AnimationInstance = instance;
            Clip = clip;
            DurationSeconds = clip != null ? Mathf.Max(0.1f, clip.length) : 1.0f;
            _lookCurves = lookCurves ?? Array.Empty<LookCurveEntry>();
            _smoothRotTracks = smoothRotTracks ?? Array.Empty<SmoothRotTrack>();
            _smoothPosTracks = smoothPosTracks ?? Array.Empty<SmoothPosTrack>();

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
                ApplySmoothSplineTracks(t);
                LookAtInput? lookAtA = AnimationInstance.LookAt;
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
                ApplySmoothSplineTracks(0f);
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

                LookAtInput? lookAtB = AnimationInstance.LookAt;
                CurrentLookAt = BlendLookAtInput(lookAtA, lookAtB, blendAlpha);
                lookAtOut = CurrentLookAt;
                return;
            }

            if (Clip != null)
            {
                Clip.SampleAnimation(_rootGo, t);
                ApplySmoothSplineTracks(t);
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

        private void ApplySmoothSplineTracks(float t)
        {
            for (int i = 0; i < _smoothPosTracks.Length; i++)
            {
                SmoothPosTrack tr = _smoothPosTracks[i];
                if (tr.Target == null) continue;
                tr.Target.localPosition = SampleSmoothPos(tr.Times, tr.Values, t);
            }
            for (int i = 0; i < _smoothRotTracks.Length; i++)
            {
                SmoothRotTrack tr = _smoothRotTracks[i];
                if (tr.Target == null) continue;
                tr.Target.localRotation = SampleSmoothRot(tr.Times, tr.Values, t);
            }
        }

        private static Vector3 SampleSmoothPos(float[] times, Vector3[] values, float time)
        {
            int last = times.Length - 1;
            if (time <= times[0]) return values[0];
            if (time >= times[last]) return values[last];

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (times[mid] <= time) lo = mid;
                else hi = mid;
            }

            float span = times[hi] - times[lo];
            float u = span > 1e-5f ? (time - times[lo]) / span : 0f;
            int i0 = lo > 0 ? lo - 1 : lo;
            int i3 = hi < last ? hi + 1 : hi;
            return MotionSplineMath.EvaluateMonotoneHermiteVec3(
                values[i0], values[lo], values[hi], values[i3],
                times[i0], times[lo], times[hi], times[i3],
                u);
        }

        private static Quaternion SampleSmoothRot(float[] times, Quaternion[] values, float time)
        {
            int last = times.Length - 1;
            if (time <= times[0]) return values[0];
            if (time >= times[last]) return values[last];

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (times[mid] <= time) lo = mid;
                else hi = mid;
            }

            float span = times[hi] - times[lo];
            float u = span > 1e-5f ? (time - times[lo]) / span : 0f;
            int i0 = lo > 0 ? lo - 1 : lo;
            int i3 = hi < last ? hi + 1 : hi;
            return MotionSplineMath.EvaluateCubicSquad(
                values[i0], values[lo], values[hi], values[i3],
                times[i0], times[lo], times[hi], times[i3],
                u);
        }

        private static LookAtInput? BlendLookAtInput(LookAtInput? a, LookAtInput? b, float alpha)
        {
            if (!a.HasValue && !b.HasValue) return null;
            if (!a.HasValue) return b;
            if (!b.HasValue) return a;

            LookAtInput va = a.Value;
            LookAtInput vb = b.Value;
            LookAtEyeDirection? blendedYawPitch = null;
            if (va.YawPitch.HasValue && vb.YawPitch.HasValue)
            {
                blendedYawPitch = new LookAtEyeDirection(
                    Mathf.Lerp(va.YawPitch.Value.Yaw, vb.YawPitch.Value.Yaw, alpha),
                    Mathf.Lerp(va.YawPitch.Value.Pitch, vb.YawPitch.Value.Pitch, alpha));
            }
            else if (va.YawPitch.HasValue || vb.YawPitch.HasValue)
            {
                blendedYawPitch = alpha < 0.5f ? va.YawPitch : vb.YawPitch;
            }

            Vector3? blendedWorldPos = null;
            if (va.WorldPosition.HasValue && vb.WorldPosition.HasValue)
            {
                blendedWorldPos = Vector3.Lerp(va.WorldPosition.Value, vb.WorldPosition.Value, alpha);
            }
            else if (va.WorldPosition.HasValue || vb.WorldPosition.HasValue)
            {
                blendedWorldPos = alpha < 0.5f ? va.WorldPosition : vb.WorldPosition;
            }

            return new LookAtInput
            {
                YawPitch = blendedYawPitch,
                WorldPosition = blendedWorldPos
            };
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

        private static readonly Regex VrmaExtensionObjRegex = new Regex(
            "\"VRMC_vrm_animation\"\\s*:\\s*\\{",
            RegexOptions.Compiled);

        private static readonly Regex PresetLookKeyRegex = new Regex(
            "\"(lookUp|lookDown|lookLeft|lookRight)\"\\s*:\\s*\\{",
            RegexOptions.Compiled);

        private static readonly Regex NodeIndexRegex = new Regex(
            "\"node\"\\s*:\\s*(\\d+)",
            RegexOptions.Compiled);

        public static async Task<VrmaMotionClip> LoadAsync(string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new FileNotFoundException("VRMA file not found.", filePath);
            }

            string trimmed = filePath.Trim();
            if (PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                throw new InvalidDataException("Refused UNC or device VRMA path.");
            }

            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Refused path traversal ('..') VRMA path.");
            }

            string ext = Path.GetExtension(trimmed);
            if (!string.Equals(ext, ".vrma", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Unsupported animation extension '{ext}'. Expected .vrma.", nameof(filePath));
            }

            string fullPath = Path.GetFullPath(trimmed);
            if (PathSecurityHelper.HasReparsePointInPath(fullPath))
            {
                throw new InvalidDataException("Refused symbolic link or junction VRMA path.");
            }

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("VRMA file not found.", fullPath);
            }

            var fileInfo = new FileInfo(fullPath);
            if (fileInfo.Length <= 0 || fileInfo.Length > MaxVrmaFileSizeBytes)
            {
                throw new InvalidDataException($"VRMA file size {fileInfo.Length} bytes exceeds allowed range (1..{MaxVrmaFileSizeBytes}).");
            }

            // Single-read into memory + full GLB chunk & external-URI JSON AST validation before UniGLTF parse (zero TOCTOU).
            byte[] validatedBytes = Application.isPlaying
                ? await Task.Run(() => File.ReadAllBytes(fullPath), cancellationToken)
                : File.ReadAllBytes(fullPath);

            cancellationToken.ThrowIfCancellationRequested();

            ModularGlbValidationResult glbCheck = ModularGlbValidator.ValidateBytes(
                validatedBytes,
                (int)MaxVrmaFileSizeBytes,
                "VRMA");
            if (!glbCheck.IsValid)
            {
                throw new InvalidDataException($"Rejected unsafe or malformed VRMA payload: {glbCheck.ErrorMessage}");
            }

            using GltfData data = Application.isPlaying
                ? await Task.Run(() => new GlbLowLevelParser(fullPath, validatedBytes).Parse(), cancellationToken)
                : new GlbLowLevelParser(fullPath, validatedBytes).Parse();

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

            ExtractSmoothBoneTracks(data, instance, out var smoothRotTracks, out var smoothPosTracks);
            return new VrmaMotionClip(filePath, rootGo, vrma, clip, lookCurves, smoothRotTracks, smoothPosTracks);
        }

        private static void ExtractSmoothBoneTracks(
            GltfData data,
            RuntimeGltfInstance instance,
            out VrmaMotionClip.SmoothRotTrack[] rotTracksOut,
            out VrmaMotionClip.SmoothPosTrack[] posTracksOut)
        {
            rotTracksOut = Array.Empty<VrmaMotionClip.SmoothRotTrack>();
            posTracksOut = Array.Empty<VrmaMotionClip.SmoothPosTrack>();
            if (data?.GLTF?.animations == null || data.GLTF.animations.Count == 0 || instance?.Nodes == null)
            {
                return;
            }

            var gltfAnim = data.GLTF.animations[0];
            if (gltfAnim?.channels == null || gltfAnim.samplers == null || data.GLTF.accessors == null)
            {
                return;
            }

            int accessorCount = data.GLTF.accessors.Count;
            IReadOnlyList<Transform> nodes = instance.Nodes;
            IAxisInverter inverter = Axes.X.Create();
            var rotList = new List<VrmaMotionClip.SmoothRotTrack>(32);
            var posList = new List<VrmaMotionClip.SmoothPosTrack>(4);

            for (int c = 0; c < gltfAnim.channels.Count; c++)
            {
                var ch = gltfAnim.channels[c];
                if (ch?.target == null) continue;
                int nodeIdx = ch.target.node;
                if (nodeIdx < 0 || nodeIdx >= nodes.Count || nodes[nodeIdx] == null) continue;
                if (ch.sampler < 0 || ch.sampler >= gltfAnim.samplers.Count) continue;

                var sampler = gltfAnim.samplers[ch.sampler];
                if (sampler == null ||
                    sampler.input < 0 || sampler.input >= accessorCount ||
                    sampler.output < 0 || sampler.output >= accessorCount)
                {
                    continue;
                }

                // Only upgrade LINEAR glTF tracks (preserve STEP / CUBICSPLINE author intent intact)
                if (!string.IsNullOrEmpty(sampler.interpolation) &&
                    !string.Equals(sampler.interpolation, "LINEAR", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool isRot = string.Equals(ch.target.path, glTFAnimationTarget.PATH_ROTATION, StringComparison.OrdinalIgnoreCase);
                bool isPos = string.Equals(ch.target.path, glTFAnimationTarget.PATH_TRANSLATION, StringComparison.OrdinalIgnoreCase);
                if (!isRot && !isPos) continue;

                var rawTimes = data.GetArrayFromAccessor<float>(sampler.input);
                if (rawTimes.Length < 3) continue;
                var rawOut = data.FlatternFloatArrayFromAccessor(sampler.output);

                if (isRot)
                {
                    if (rawOut.Length < rawTimes.Length * 4) continue;
                    var times = new float[rawTimes.Length];
                    var vals = new Quaternion[rawTimes.Length];
                    Quaternion prev = Quaternion.identity;
                    int validCount = 0;
                    for (int k = 0; k < rawTimes.Length; k++)
                    {
                        float t = rawTimes[k];
                        float qx = rawOut[k * 4];
                        float qy = rawOut[k * 4 + 1];
                        float qz = rawOut[k * 4 + 2];
                        float qw = rawOut[k * 4 + 3];
                        if (!float.IsFinite(t) || !float.IsFinite(qx) || !float.IsFinite(qy) || !float.IsFinite(qz) || !float.IsFinite(qw)) continue;
                        Quaternion q = inverter.InvertQuaternion(new Quaternion(qx, qy, qz, qw));
                        float magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
                        q = magSq > 1e-8f ? Quaternion.Normalize(q) : Quaternion.identity;
                        if (validCount > 0 && Quaternion.Dot(prev, q) < 0f)
                        {
                            q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                        }
                        if (validCount > 0 && t <= times[validCount - 1])
                        {
                            // Overwrite duplicate timestamp (keeps monotonic strictly increasing time array)
                            vals[validCount - 1] = q;
                            prev = q;
                            continue;
                        }
                        times[validCount] = t;
                        vals[validCount] = q;
                        prev = q;
                        validCount++;
                    }
                    if (validCount >= 3)
                    {
                        if (validCount < times.Length)
                        {
                            Array.Resize(ref times, validCount);
                            Array.Resize(ref vals, validCount);
                        }
                        rotList.Add(new VrmaMotionClip.SmoothRotTrack
                        {
                            Target = nodes[nodeIdx],
                            Times = times,
                            Values = vals
                        });
                    }
                }
                else
                {
                    if (rawOut.Length < rawTimes.Length * 3) continue;
                    var times = new float[rawTimes.Length];
                    var vals = new Vector3[rawTimes.Length];
                    int validCount = 0;
                    for (int k = 0; k < rawTimes.Length; k++)
                    {
                        float t = rawTimes[k];
                        float vx = rawOut[k * 3];
                        float vy = rawOut[k * 3 + 1];
                        float vz = rawOut[k * 3 + 2];
                        if (!float.IsFinite(t) || !float.IsFinite(vx) || !float.IsFinite(vy) || !float.IsFinite(vz)) continue;
                        Vector3 v = inverter.InvertVector3(new Vector3(vx, vy, vz));
                        if (validCount > 0 && t <= times[validCount - 1])
                        {
                            vals[validCount - 1] = v;
                            continue;
                        }
                        times[validCount] = t;
                        vals[validCount] = v;
                        validCount++;
                    }
                    if (validCount >= 3)
                    {
                        if (validCount < times.Length)
                        {
                            Array.Resize(ref times, validCount);
                            Array.Resize(ref vals, validCount);
                        }
                        posList.Add(new VrmaMotionClip.SmoothPosTrack
                        {
                            Target = nodes[nodeIdx],
                            Times = times,
                            Values = vals
                        });
                    }
                }
            }

            if (rotList.Count > 0) rotTracksOut = rotList.ToArray();
            if (posList.Count > 0) posTracksOut = posList.ToArray();
        }

        public static Dictionary<string, int> ExtractPresetLookNodeIndices(string json)
        {
            var nodes = new Dictionary<string, int>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(json)) return nodes;

            Match vrmaMatch = VrmaExtensionObjRegex.Match(json);
            if (!vrmaMatch.Success) return nodes;

            if (!TryExtractBalancedObject(json, vrmaMatch.Index + vrmaMatch.Length - 1, out string vrmaObj))
            {
                return nodes;
            }

            if (!TryExtractNamedChildObject(vrmaObj, "expressions", out string expressionsObj) ||
                !TryExtractNamedChildObject(expressionsObj, "preset", out string presetObj))
            {
                return nodes;
            }

            MatchCollection keyMatches = PresetLookKeyRegex.Matches(presetObj);
            for (int i = 0; i < keyMatches.Count; i++)
            {
                Match km = keyMatches[i];
                string exprName = km.Groups[1].Value;
                if (nodes.ContainsKey(exprName)) continue;

                int openBrace = km.Index + km.Length - 1;
                if (!TryExtractBalancedObject(presetObj, openBrace, out string entryObj)) continue;

                Match nm = NodeIndexRegex.Match(entryObj);
                if (nm.Success && int.TryParse(nm.Groups[1].Value, out int nodeIndex))
                {
                    nodes[exprName] = nodeIndex;
                }
            }

            return nodes;
        }

        private static bool TryExtractNamedChildObject(string parentObjJson, string propertyName, out string childObjJson)
        {
            childObjJson = null;
            if (string.IsNullOrEmpty(parentObjJson) || string.IsNullOrEmpty(propertyName)) return false;

            string token = "\"" + propertyName + "\"";
            int idx = 0;
            while (idx < parentObjJson.Length)
            {
                int found = parentObjJson.IndexOf(token, idx, StringComparison.Ordinal);
                if (found < 0) return false;
                int cursor = found + token.Length;
                while (cursor < parentObjJson.Length && char.IsWhiteSpace(parentObjJson[cursor])) cursor++;
                if (cursor < parentObjJson.Length && parentObjJson[cursor] == ':')
                {
                    cursor++;
                    while (cursor < parentObjJson.Length && char.IsWhiteSpace(parentObjJson[cursor])) cursor++;
                    if (cursor < parentObjJson.Length && parentObjJson[cursor] == '{')
                    {
                        return TryExtractBalancedObject(parentObjJson, cursor, out childObjJson);
                    }
                }
                idx = found + token.Length;
            }
            return false;
        }

        private static bool TryExtractBalancedObject(string json, int openBraceIndex, out string objJson)
        {
            objJson = null;
            if (string.IsNullOrEmpty(json) || openBraceIndex < 0 || openBraceIndex >= json.Length || json[openBraceIndex] != '{')
            {
                return false;
            }

            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = openBraceIndex; i < json.Length; i++)
            {
                char ch = json[i];
                if (inString)
                {
                    if (escaped) { escaped = false; continue; }
                    if (ch == '\\') { escaped = true; continue; }
                    if (ch == '"') inString = false;
                    continue;
                }

                if (ch == '"') { inString = true; continue; }
                if (ch == '{') { depth++; continue; }
                if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        objJson = json.Substring(openBraceIndex, i - openBraceIndex + 1);
                        return true;
                    }
                }
            }
            return false;
        }

        private static VrmaMotionClip.LookCurveEntry[] ExtractPresetLookCurves(GltfData data)
        {
            if (data == null || data.GLTF == null || data.GLTF.animations == null || data.GLTF.animations.Count == 0)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            Dictionary<string, int> presetLookNodes = ExtractPresetLookNodeIndices(data.Json);
            if (presetLookNodes.Count == 0)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            var gltfAnimation = data.GLTF.animations[0];
            if (gltfAnimation.channels == null || gltfAnimation.samplers == null)
            {
                return Array.Empty<VrmaMotionClip.LookCurveEntry>();
            }

            var result = new List<VrmaMotionClip.LookCurveEntry>(4);
            foreach (KeyValuePair<string, int> kvp in presetLookNodes)
            {
                string exprName = kvp.Key;
                int nodeIndex = kvp.Value;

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
