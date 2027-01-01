using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// Owns live pose mirror JSON parsing (via Shared Core MiyukiMiniJson), VRMA dance loading
    /// and playback, bone pose application, and live-pose/VRMA facial expression arbitration.
    /// </summary>
    internal sealed class MobileLivePoseAndVrmaSubsystem
    {
        private static readonly Dictionary<string, string> MobileArkitCanonicalLookup = BuildMobileArkitLookup();

        private readonly MiyukiMobileBootstrap _host;

        private readonly Dictionary<HumanBodyBones, Quaternion> _vrmaRotBuffer = new Dictionary<HumanBodyBones, Quaternion>(64);
        private readonly Dictionary<string, float> _vrmaExprBuffer = new Dictionary<string, float>(16);

        private VrmaMotionClip _activeVrma;
        private bool _vrmaLoop = true;
        private float _vrmaTime;
        private float _vrmaSpeed = 1.0f;
        private string _vrmaDisplayName = string.Empty;
        private CancellationTokenSource _vrmaLoadCts;

        private bool _isLivePoseActive;
        private float _livePoseExpiry;
        private float _livePoseSpeechDominance01;
        private Vector3 _livePoseHipsOffset;
        private bool _livePoseHasArkit52;
        private readonly Dictionary<HumanBodyBones, Quaternion> _livePoseRotBuffer = new Dictionary<HumanBodyBones, Quaternion>(56);
        private readonly Dictionary<string, float> _livePoseArkit52 = new Dictionary<string, float>(52, StringComparer.Ordinal);
        private readonly Dictionary<string, float> _livePoseBlendedArkit52 = new Dictionary<string, float>(52, StringComparer.Ordinal);
        private readonly Dictionary<string, float> _livePoseSynthVrm = new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _livePoseLegacyExprs = new Dictionary<string, float>(10, StringComparer.OrdinalIgnoreCase);

        public MobileLivePoseAndVrmaSubsystem(MiyukiMobileBootstrap host)
        {
            _host = host;
        }

        internal bool IsVrmaActive => _activeVrma != null;
        internal bool IsLivePoseActive => _isLivePoseActive;

        private CancellationTokenSource BeginNewVrmaLoadCts()
        {
            CancelVrmaLoad();
            var cts = new CancellationTokenSource();
            _vrmaLoadCts = cts;
            return cts;
        }

        internal void CancelVrmaLoad()
        {
            // BP-16: Cancel & detach only; owning async LoadVrmaDanceAsync disposes its CTS in finally.
            CancellationTokenSource active = _vrmaLoadCts;
            _vrmaLoadCts = null;
            if (active == null) return;
            try { active.Cancel(); }
            catch (ObjectDisposedException) { /* Already completed and disposed by owner */ }
        }

        internal void DisposeActiveVrma()
        {
            if (_activeVrma != null)
            {
                _activeVrma.Dispose();
                _activeVrma = null;
            }
            _vrmaExprBuffer.Clear();
            _vrmaDisplayName = string.Empty;
            _vrmaTime = 0f;
        }

        internal async Task LoadVrmaDanceAsync(string filePath, string displayName, bool loop)
        {
            string validated = MiyukiMobileBootstrap.ValidateLocalFilePath(filePath, ".vrma");
            if (validated == null)
            {
                _host.Bridge?.NotifyVrmaDanceError("Rejected invalid or missing .vrma dance path.");
                return;
            }
            CancellationTokenSource localCts = BeginNewVrmaLoadCts();
            CancellationToken ct = localCts.Token;
            _host.CancelArWalk(resetPosition: true);
            try
            {
                VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(validated, ct);
                if (ct.IsCancellationRequested || _host == null)
                {
                    clip?.Dispose();
                    return;
                }
                ClearLivePose();
                DisposeActiveVrma();
                _activeVrma = clip;
                _vrmaLoop = loop;
                _vrmaTime = 0f;
                _vrmaDisplayName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(validated) : displayName;
                _host.Wardrobe.UpdateMobileStageColliderPlacement();
                _host.Wardrobe.SyncHoloChalkVisibilityImmediate();
                _host.Bridge?.NotifyVrmaDanceStateChanged(true, _vrmaDisplayName);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer VRMA load or stop
            }
            catch (Exception ex)
            {
                if (_host != null) _host.Bridge?.NotifyVrmaDanceError($"VRMA load failed: {ex.Message}");
            }
            finally
            {
                if (ReferenceEquals(_vrmaLoadCts, localCts)) _vrmaLoadCts = null;
                localCts.Dispose();
            }
        }

        internal void StopVrmaDance()
        {
            CancelVrmaLoad();
            DisposeActiveVrma();
            _host.RestoreRestPose();
            _host.Wardrobe.UpdateMobileStageColliderPlacement();
            _host.StageEnv.SyncMobileWeatherParticles();
            _host.Wardrobe.SyncHoloChalkVisibilityImmediate();
            _host.Bridge?.NotifyVrmaDanceStateChanged(false, string.Empty);
        }

        internal void SetVrmaDanceSpeed(float speed)
        {
            _vrmaSpeed = Mathf.Clamp(speed, 0.25f, 2.0f);
        }

        internal void StepVrmaPlayback(float dt)
        {
            if (_activeVrma == null) return;
            _vrmaTime += dt * _vrmaSpeed;
            if (_vrmaTime >= _activeVrma.DurationSeconds)
            {
                if (_vrmaLoop)
                {
                    _vrmaTime %= Mathf.Max(0.1f, _activeVrma.DurationSeconds);
                }
                else
                {
                    StopVrmaDance();
                    return;
                }
            }

            _activeVrma.EvaluateAtTime(
                _vrmaTime,
                _host.HipsRestHeight,
                out Vector3 hipsOffset,
                _vrmaRotBuffer,
                _vrmaExprBuffer);

            if (_host.HipsBone != null)
            {
                _host.HipsBone.localPosition = _host.HipsRestLocalPos + hipsOffset;
            }
            ApplyBoneRotationBuffer(_vrmaRotBuffer);
        }

        internal void SetLivePoseFrame(string frameJson)
        {
            if (_host.IsSevereThermalTier ||
                _host.ArWalkAndDepth.ArPassthrough ||
                _activeVrma != null ||
                _host.IsAsmrHeadRest ||
                string.IsNullOrWhiteSpace(frameJson) ||
                frameJson.Length > 16384 ||
                frameJson.IndexOf('<') >= 0 ||
                frameJson.IndexOf('>') >= 0)
            {
                ClearLivePose();
                return;
            }
            if (_host.ArWalkAndDepth.IsArWalkActive) _host.CancelArWalk(resetPosition: true);

            if (!TryParseMobileLivePoseJson(frameJson))
            {
                return;
            }
            _isLivePoseActive = true;
            _livePoseExpiry = 0.75f;
        }

        internal void ClearLivePose()
        {
            bool wasActive = _isLivePoseActive;
            _isLivePoseActive = false;
            _livePoseExpiry = 0f;
            _livePoseSpeechDominance01 = 0f;
            _livePoseHipsOffset = Vector3.zero;
            _livePoseHasArkit52 = false;
            _livePoseRotBuffer.Clear();
            _livePoseArkit52.Clear();
            _livePoseBlendedArkit52.Clear();
            _livePoseSynthVrm.Clear();
            _livePoseLegacyExprs.Clear();
            if (wasActive)
            {
                _host.RestoreRestPose();
                var expr = _host.ActiveVrm?.Runtime?.Expression;
                if (expr != null)
                {
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft), 0f);
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight), 0f);
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), 0f);
                }
            }
        }

        internal void StepLivePosePlayback(float dt)
        {
            if (!_isLivePoseActive) return;
            if (_host.IsSevereThermalTier ||
                _host.ArWalkAndDepth.ArPassthrough ||
                _host.IsAsmrHeadRest)
            {
                ClearLivePose();
                return;
            }
            _livePoseExpiry -= dt;
            if (_livePoseExpiry <= 0f)
            {
                ClearLivePose();
                return;
            }

            // Always reset every humanoid bone (including all 30 fingers) before applying the active frame
            _host.RestoreRestPose();

            if (_host.HipsBone != null)
            {
                _host.HipsBone.localPosition = _host.HipsRestLocalPos + _livePoseHipsOffset;
            }
            ApplyBoneRotationBuffer(_livePoseRotBuffer);
        }

        internal void ApplyLivePoseFacialArbitration(
            Vrm10RuntimeExpression expr,
            float dt,
            bool speechOwns,
            in SpeechArticulationFrame lastScaledSpeechFrame)
        {
            float goalDom = speechOwns ? 1f : 0f;
            float step = dt > 0f ? Mathf.Clamp01(dt / 0.12f) : 0f;
            _livePoseSpeechDominance01 = _livePoseSpeechDominance01 < goalDom
                ? Mathf.Min(goalDom, _livePoseSpeechDominance01 + step)
                : Mathf.Max(goalDom, _livePoseSpeechDominance01 - step);

            if (_livePoseHasArkit52)
            {
                FacialBlendArbiter.ArbitrateArkit52WithDominance(
                    _livePoseArkit52, in lastScaledSpeechFrame, _livePoseSpeechDominance01, _livePoseBlendedArkit52);
                Arkit52BlendShapeRemapper.SynthesizeVrmPresetsFromArkit52(_livePoseBlendedArkit52, _livePoseSynthVrm);

                float bl = _livePoseSynthVrm.TryGetValue("blinkLeft", out float bL) ? bL : 0f;
                float br = _livePoseSynthVrm.TryGetValue("blinkRight", out float bR) ? bR : 0f;
                float commonBlink = Mathf.Min(bl, br);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), commonBlink);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft), Mathf.Max(0f, bl - commonBlink));
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight), Mathf.Max(0f, br - commonBlink));

                if (!speechOwns)
                {
                    ApplySynthPreset(expr, ExpressionPreset.aa, "aa");
                    ApplySynthPreset(expr, ExpressionPreset.ih, "ih");
                    ApplySynthPreset(expr, ExpressionPreset.ou, "ou");
                    ApplySynthPreset(expr, ExpressionPreset.ee, "ee");
                    ApplySynthPreset(expr, ExpressionPreset.oh, "oh");
                }
                else
                {
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.aa, "aa", lastScaledSpeechFrame.Aa);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.ih, "ih", lastScaledSpeechFrame.Ih);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.ou, "ou", lastScaledSpeechFrame.Ou);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.ee, "ee", lastScaledSpeechFrame.Ee);
                    ApplyCrossfadedSpeechViseme(expr, ExpressionPreset.oh, "oh", lastScaledSpeechFrame.Oh);
                }

                ApplySynthPreset(expr, ExpressionPreset.happy, "happy");
                ApplySynthPreset(expr, ExpressionPreset.surprised, "surprised");
                ApplySynthPreset(expr, ExpressionPreset.angry, "angry");
                ApplySynthPreset(expr, ExpressionPreset.sad, "sad");
                return;
            }

            float legBl = _livePoseLegacyExprs.TryGetValue("blinkLeft", out float lBl) ? lBl : 0f;
            float legBr = _livePoseLegacyExprs.TryGetValue("blinkRight", out float lBr) ? lBr : 0f;
            float legBlink = Mathf.Min(legBl, legBr);
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), legBlink);
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft), Mathf.Max(0f, legBl - legBlink));
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight), Mathf.Max(0f, legBr - legBlink));
            if (!speechOwns)
            {
                if (_livePoseLegacyExprs.TryGetValue("aa", out float lAa)) expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.aa), lAa);
                if (_livePoseLegacyExprs.TryGetValue("oh", out float lOh)) expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.oh), lOh);
            }
        }

        internal void ApplyVrmaFacialOverlay(Vrm10RuntimeExpression expr, bool speechOwns)
        {
            if (_activeVrma == null || _vrmaExprBuffer.Count == 0) return;
            foreach (var kvp in _vrmaExprBuffer)
            {
                if (string.IsNullOrWhiteSpace(kvp.Key)) continue;
                float weight = Mathf.Clamp01(kvp.Value);
                if (weight <= 0.001f) continue;
                if (Enum.TryParse(kvp.Key, ignoreCase: true, out ExpressionPreset vrmaPreset))
                {
                    // Never allow VRMA dance visemes to overwrite live speech articulation
                    if (speechOwns && MobileFacialAndLipSyncSubsystem.IsVisemePreset(vrmaPreset)) continue;
                    expr.SetWeight(ExpressionKey.CreateFromPreset(vrmaPreset), weight);
                }
                else
                {
                    expr.SetWeight(ExpressionKey.CreateCustom(kvp.Key), weight);
                }
            }
        }

        private void ApplyBoneRotationBuffer(Dictionary<HumanBodyBones, Quaternion> rotBuffer)
        {
            var humanoidBones = _host.HumanoidBones;
            var restLocalRotations = _host.RestLocalRotations;
            var restWorldRotations = _host.RestWorldRotations;

            foreach (var kvp in rotBuffer)
            {
                if (humanoidBones.TryGetValue(kvp.Key, out Transform boneTf) && boneTf != null)
                {
                    if (restLocalRotations.TryGetValue(kvp.Key, out Quaternion restLocal) &&
                        restWorldRotations.TryGetValue(kvp.Key, out Quaternion initWorld))
                    {
                        Quaternion invWorld = Quaternion.Inverse(initWorld);
                        Quaternion localDelta = invWorld * Quaternion.Normalize(kvp.Value) * initWorld;
                        boneTf.localRotation = Quaternion.Normalize(restLocal * localDelta);
                    }
                    else
                    {
                        boneTf.localRotation = Quaternion.Normalize(kvp.Value);
                    }
                }
            }
        }

        private void ApplySynthPreset(Vrm10RuntimeExpression expr, ExpressionPreset preset, string key)
        {
            if (_livePoseSynthVrm.TryGetValue(key, out float val))
            {
                expr.SetWeight(ExpressionKey.CreateFromPreset(preset), Mathf.Clamp01(val));
            }
        }

        private void ApplyCrossfadedSpeechViseme(Vrm10RuntimeExpression expr, ExpressionPreset preset, string key, float speechVal)
        {
            float camVal = _livePoseSynthVrm.TryGetValue(key, out float cv) ? Mathf.Clamp01(cv) : 0f;
            expr.SetWeight(ExpressionKey.CreateFromPreset(preset), Mathf.Lerp(camVal, Mathf.Clamp01(speechVal), _livePoseSpeechDominance01));
        }

        private static Dictionary<string, string> BuildMobileArkitLookup()
        {
            var map = new Dictionary<string, string>(64, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length; i++)
            {
                string canonical = Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i];
                map[canonical] = canonical;
            }
            return map;
        }

        private bool TryParseMobileLivePoseJson(string json)
        {
            try
            {
                if (!MiyukiMiniJson.TryDeserialize(
                        json,
                        out object rootObj,
                        out _,
                        allowNonFiniteLiterals: false,
                        maxDepth: 8) ||
                    !(rootObj is Dictionary<string, object> root))
                {
                    return false;
                }

                Vector3 hips = Vector3.zero;
                if (root.TryGetValue("hipsOffset", out object hoObj) && hoObj is List<object> ho && ho.Count >= 3 &&
                    TryReadFiniteFloat(ho[0], out float hx) &&
                    TryReadFiniteFloat(ho[1], out float hy) &&
                    TryReadFiniteFloat(ho[2], out float hz))
                {
                    hips = new Vector3(
                        Mathf.Clamp(hx, -0.65f, 0.65f),
                        Mathf.Clamp(hy, -0.45f, 0.25f),
                        Mathf.Clamp(hz, -0.65f, 0.65f));
                }

                _livePoseRotBuffer.Clear();
                if (root.TryGetValue("bones", out object bonesObj) && bonesObj is Dictionary<string, object> bonesDict)
                {
                    bool usesVrm1ThumbNaming = false;
                    foreach (string k in bonesDict.Keys)
                    {
                        if (string.Equals(k, "leftThumbMetacarpal", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "rightThumbMetacarpal", StringComparison.OrdinalIgnoreCase))
                        {
                            usesVrm1ThumbNaming = true;
                            break;
                        }
                    }

                    foreach (var kvp in bonesDict)
                    {
                        if (!(kvp.Value is List<object> qList) || qList.Count < 4) continue;
                        if (!TryResolveMobileHumanoidBone(kvp.Key, usesVrm1ThumbNaming, out HumanBodyBones bone)) continue;
                        if (!TryReadFiniteFloat(qList[0], out float qx) ||
                            !TryReadFiniteFloat(qList[1], out float qy) ||
                            !TryReadFiniteFloat(qList[2], out float qz) ||
                            !TryReadFiniteFloat(qList[3], out float qw)) continue;
                        float lenSq = qx * qx + qy * qy + qz * qz + qw * qw;
                        if (lenSq <= 1e-8f) continue;
                        float invLen = 1f / Mathf.Sqrt(lenSq);
                        _livePoseRotBuffer[bone] = new Quaternion(qx * invLen, qy * invLen, qz * invLen, qw * invLen);
                    }
                }

                _livePoseArkit52.Clear();
                _livePoseLegacyExprs.Clear();
                _livePoseHasArkit52 = false;

                if (root.TryGetValue("expressions", out object exprObj) && exprObj is Dictionary<string, object> exprDict)
                {
                    foreach (var kvp in exprDict)
                    {
                        if (!TryReadFiniteFloat(kvp.Value, out float ev)) continue;
                        float clamped = Mathf.Clamp01(ev);
                        _livePoseLegacyExprs[kvp.Key] = clamped;
                        if (MobileArkitCanonicalLookup.TryGetValue(kvp.Key, out string canonical))
                        {
                            _livePoseArkit52[canonical] = clamped;
                            _livePoseHasArkit52 = true;
                        }
                    }
                }
                if (root.TryGetValue("arkit52", out object arObj) && arObj is Dictionary<string, object> arDict)
                {
                    foreach (var kvp in arDict)
                    {
                        if (!TryReadFiniteFloat(kvp.Value, out float av)) continue;
                        if (MobileArkitCanonicalLookup.TryGetValue(kvp.Key, out string canonical))
                        {
                            _livePoseArkit52[canonical] = Mathf.Clamp01(av);
                            _livePoseHasArkit52 = true;
                        }
                    }
                }

                _livePoseHipsOffset = hips;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryResolveMobileHumanoidBone(string rawName, bool usesVrm1ThumbNaming, out HumanBodyBones bone)
        {
            bone = HumanBodyBones.LastBone;
            if (string.IsNullOrWhiteSpace(rawName)) return false;
            string k = rawName.Trim();
            if (usesVrm1ThumbNaming)
            {
                if (string.Equals(k, "leftThumbMetacarpal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.LeftThumbProximal; return true; }
                if (string.Equals(k, "leftThumbProximal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.LeftThumbIntermediate; return true; }
                if (string.Equals(k, "rightThumbMetacarpal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.RightThumbProximal; return true; }
                if (string.Equals(k, "rightThumbProximal", StringComparison.OrdinalIgnoreCase)) { bone = HumanBodyBones.RightThumbIntermediate; return true; }
            }
            if (Enum.TryParse(k, ignoreCase: true, out HumanBodyBones parsed) && parsed != HumanBodyBones.LastBone)
            {
                bone = parsed;
                return true;
            }
            return false;
        }

        private static bool TryReadFiniteFloat(object val, out float result)
        {
            if (val is double d && !double.IsNaN(d) && !double.IsInfinity(d))
            {
                result = (float)d;
                return true;
            }
            if (val is long l)
            {
                result = l;
                return true;
            }
            result = 0f;
            return false;
        }
    }
}
