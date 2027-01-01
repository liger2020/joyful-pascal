using System;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Scripting;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// Owns AR passthrough state, tap-to-walk CPU motion matching, ARCore Depth surface contact
    /// &amp; slope IK, touch gesture orbit/tap detection, and interactive teacup prop parity
    /// for MiyukiMobileBootstrap.
    /// </summary>
    internal sealed class MobileArWalkAndDepthSubsystem
    {
        [Serializable]
        [Preserve]
        private sealed class MobileArDepthSurfaceDto
        {
            public bool active;
            public float surfaceHeightY;
            public float normalX;
            public float normalY = 1f;
            public float normalZ;
            public float confidence01;
        }

        private readonly MiyukiMobileBootstrap _host;
        private readonly CpuMotionMatcher _mobileMotionMatcher = new CpuMotionMatcher();

        private bool _arPassthrough;
        private bool _mobileArWalkActive;
        private Vector3 _mobileArWalkTarget;
        private float _mobileArWalkSpeed;
        private float _mobileArWalkBlend;
        private float _mobileArSurfaceHeightY;
        private Vector3 _mobileArSurfaceNormal = Vector3.up;
        private float _mobileArSurfaceConfidence01;

        private Vector2 _lastPointerPos;
        private bool _isDragging;
        private float _dragDistancePx;

        private GameObject _mobileTeacupProp;
        private Material _mobileTeacupMat;
        private float _sipTeaBlend01;
        private bool _sipTeaArmsDirty;

        public MobileArWalkAndDepthSubsystem(MiyukiMobileBootstrap host)
        {
            _host = host;
        }

        internal bool ArPassthrough => _arPassthrough;
        internal bool IsArWalkActive => _mobileArWalkActive;
        internal bool ShouldStepArWalk => _mobileArWalkActive && _arPassthrough && !_host.IsAsmrHeadRest;

        internal void SetArPassthrough(bool enabled)
        {
            _arPassthrough = enabled;
            if (enabled)
            {
                _host.LivePoseAndVrma.ClearLivePose();
            }
            else
            {
                CancelArWalk(resetPosition: true);
                ClearArDepthSurface();
            }
            _host.StageEnv.OnArPassthroughChanged(enabled);
            _host.Wardrobe.UpdateMobileStageColliderPlacement();
            _host.Wardrobe.SyncHoloChalkVisibilityImmediate();
        }

        internal void WalkToArPoint(float worldX, float worldZ)
        {
            if (!_arPassthrough || _host.PoseFrozen || _host.LivePoseAndVrma.IsVrmaActive ||
                _host.LivePoseAndVrma.IsLivePoseActive || _host.IsAsmrHeadRest)
            {
                CancelArWalk(resetPosition: !_arPassthrough);
                return;
            }
            float clampedX = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(worldX, 0f), -1.2f, 1.2f);
            float clampedZ = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(worldZ, 0f), -0.8f, 0.8f);
            _mobileArWalkTarget = new Vector3(clampedX, _mobileArSurfaceHeightY, clampedZ);
            _mobileArWalkActive = true;
        }

        internal void CancelArWalk(bool resetPosition = false)
        {
            _mobileArWalkActive = false;
            _mobileArWalkSpeed = 0f;
            _mobileArWalkBlend = 0f;
            _mobileMotionMatcher.Reset();
            if (resetPosition && _host.AvatarRoot != null)
            {
                _host.AvatarRoot.position = Vector3.zero;
                _host.AvatarRoot.rotation = Quaternion.identity;
            }
            RestoreLocomotionBonesToRest();
        }

        internal void SetArDepthSurfaceJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                ClearArDepthSurface();
                return;
            }
            try
            {
                MobileArDepthSurfaceDto dto = JsonUtility.FromJson<MobileArDepthSurfaceDto>(json);
                if (dto == null || !dto.active || dto.confidence01 <= 0.05f)
                {
                    ClearArDepthSurface();
                    return;
                }
                _mobileArSurfaceHeightY = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(dto.surfaceHeightY, 0f), -0.35f, 0.35f);
                Vector3 n = MotionMatchingConstants.SanitizeVector(new Vector3(dto.normalX, dto.normalY, dto.normalZ), Vector3.up);
                if (n.sqrMagnitude < 1e-6f) n = Vector3.up;
                else n.Normalize();
                if (n.y < 0f) n = -n;
                _mobileArSurfaceNormal = n;
                _mobileArSurfaceConfidence01 = Mathf.Clamp01(MotionMatchingConstants.SanitizeFinite(dto.confidence01, 0f));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Malformed AR depth surface JSON: {ex.Message}");
            }
        }

        internal void ClearArDepthSurface()
        {
            _mobileArSurfaceHeightY = 0f;
            _mobileArSurfaceNormal = Vector3.up;
            _mobileArSurfaceConfidence01 = 0f;
        }

        internal void StepMobileArMotionMatchedWalk(float dt)
        {
            Transform avatarRoot = _host.AvatarRoot;
            if (avatarRoot == null) return;
            float safeDt = Mathf.Clamp(dt, 0f, 0.08f);
            Vector3 cur = avatarRoot.position;
            Vector3 delta = new Vector3(_mobileArWalkTarget.x - cur.x, 0f, _mobileArWalkTarget.z - cur.z);
            float dist = delta.magnitude;
            if (dist <= 0.03f)
            {
                avatarRoot.position = new Vector3(_mobileArWalkTarget.x, _mobileArSurfaceHeightY, _mobileArWalkTarget.z);
                _mobileArWalkActive = false;
                _mobileArWalkSpeed = 0f;
                _mobileArWalkBlend = 0f;
                _mobileMotionMatcher.Reset();
                RestoreLocomotionBonesToRest();
                return;
            }

            Vector3 dir = delta / dist;
            float wantYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            float curYaw = avatarRoot.eulerAngles.y;
            float nextYaw = Mathf.MoveTowardsAngle(curYaw, wantYaw, 360f * safeDt);
            float yawRateRad = safeDt > 1e-4f ? (Mathf.DeltaAngle(curYaw, nextYaw) * Mathf.Deg2Rad / safeDt) : 0f;
            avatarRoot.rotation = Quaternion.Euler(0f, nextYaw, 0f);

            float align = Mathf.Max(0.28f, Mathf.Cos(Mathf.Min(Mathf.PI * 0.5f, Mathf.Abs(Mathf.DeltaAngle(nextYaw, wantYaw)) * Mathf.Deg2Rad)));
            float goalSpd = Mathf.Lerp(0.30f, 0.72f, Mathf.Clamp01(dist / 0.35f)) * align;
            _mobileArWalkSpeed = Mathf.Lerp(_mobileArWalkSpeed, goalSpd, 1f - Mathf.Exp(-10f * safeDt));
            float step = Mathf.Min(dist, _mobileArWalkSpeed * safeDt);
            avatarRoot.position = new Vector3(cur.x + dir.x * step, _mobileArSurfaceHeightY, cur.z + dir.z * step);
            _mobileArWalkBlend = Mathf.Lerp(_mobileArWalkBlend, Mathf.Clamp01(dist / 0.14f), 1f - Mathf.Exp(-12f * safeDt));

            _mobileMotionMatcher.Step(safeDt, new Vector2(0f, _mobileArWalkSpeed), yawRateRad);
            Vector3 localSurfaceNormal = Quaternion.Inverse(avatarRoot.rotation) * _mobileArSurfaceNormal;
            SurfaceContactIkSolver.ComputeSurfaceContactMetrics(
                rootY: 0f,
                leftSurfaceY: _mobileArSurfaceHeightY,
                rightSurfaceY: _mobileArSurfaceHeightY,
                surfaceNormal: localSurfaceNormal,
                weight: _mobileArSurfaceConfidence01 > 0.05f ? _mobileArWalkBlend : 0f,
                out float pelvisDrop,
                out float slopePitchDeg,
                out float slopeRollDeg);
            float slopeMag = Mathf.Sqrt(slopePitchDeg * slopePitchDeg + slopeRollDeg * slopeRollDeg);
            if (slopeMag > MotionMatchingConstants.MaxAnkleSlopeDeg)
            {
                float s = MotionMatchingConstants.MaxAnkleSlopeDeg / slopeMag;
                slopePitchDeg *= s;
                slopeRollDeg *= s;
            }

            if (_host.HipsBone != null)
            {
                Vector3 hp = _host.HipsRestLocalPos + _mobileMotionMatcher.CurrentHipsOffset * _mobileArWalkBlend;
                hp.y = Mathf.Max(0.35f, hp.y + pelvisDrop);
                _host.HipsBone.localPosition = hp;
            }

            var humanoidBones = _host.HumanoidBones;
            var restLocalRotations = _host.RestLocalRotations;
            var restWorldRotations = _host.RestWorldRotations;
            Quaternion[] rots = _mobileMotionMatcher.CurrentBoneDeltaRotations;
            for (int i = 0; i < MotionMatchingConstants.BoneCount; i++)
            {
                HumanBodyBones bid = MotionMatchingConstants.LocomotionBones[i];
                if (!humanoidBones.TryGetValue(bid, out Transform tf) || tf == null) continue;
                if (!restLocalRotations.TryGetValue(bid, out Quaternion restLocal)) continue;
                Quaternion qDelta = Quaternion.Slerp(Quaternion.identity, rots[i], _mobileArWalkBlend);
                if ((bid == HumanBodyBones.LeftFoot || bid == HumanBodyBones.RightFoot) && _mobileArSurfaceConfidence01 > 0.05f)
                {
                    qDelta = Quaternion.Normalize(Quaternion.Euler(slopePitchDeg, 0f, slopeRollDeg) * qDelta);
                }
                if (restWorldRotations.TryGetValue(bid, out Quaternion initWorld))
                {
                    Quaternion localDelta = Quaternion.Inverse(initWorld) * qDelta * initWorld;
                    tf.localRotation = Quaternion.Normalize(restLocal * localDelta);
                }
                else
                {
                    tf.localRotation = Quaternion.Normalize(restLocal * qDelta);
                }
            }
        }

        internal void HandleTouchOrbitAndTap()
        {
            if (Input.touchCount == 1)
            {
                Touch touch = Input.GetTouch(0);
                if (touch.phase == TouchPhase.Began)
                {
                    _isDragging = true;
                    _lastPointerPos = touch.position;
                    _dragDistancePx = 0f;
                }
                else if (touch.phase == TouchPhase.Moved && _isDragging)
                {
                    Vector2 delta = touch.position - _lastPointerPos;
                    _lastPointerPos = touch.position;
                    _dragDistancePx += delta.magnitude;
                    _host.CameraAndCinema.ApplyOrbitDelta(delta);
                }
                else if (touch.phase == TouchPhase.Canceled)
                {
                    _isDragging = false;
                }
                else if (touch.phase == TouchPhase.Ended && _isDragging)
                {
                    _isDragging = false;
                    if (_dragDistancePx < 18f)
                    {
                        _host.EmitTapZone(touch.position);
                    }
                }
            }
            else if (Input.touchCount == 2)
            {
                _isDragging = false;
                Touch t0 = Input.GetTouch(0);
                Touch t1 = Input.GetTouch(1);
                float prevDist = ((t0.position - t0.deltaPosition) - (t1.position - t1.deltaPosition)).magnitude;
                float currDist = (t0.position - t1.position).magnitude;
                _host.CameraAndCinema.ApplyPinchZoomDelta(currDist - prevDist);
            }
        }

        internal void HideMobileTeacupIfSuppressed()
        {
            _sipTeaBlend01 = 0f;
            if (_mobileTeacupProp != null && _mobileTeacupProp.activeSelf)
            {
                _mobileTeacupProp.SetActive(false);
            }
            RestoreSippingTeaArmsIfDirty();
        }

        internal void UpdateMobileSippingTeaParity(float dt, float t)
        {
            string activity = _host.Activity;
            bool isSipActivity = string.Equals(activity, "SippingTea", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(activity, "SipTea", StringComparison.OrdinalIgnoreCase);
            bool wantSip = isSipActivity &&
                           !_host.LivePoseAndVrma.IsVrmaActive &&
                           !_host.LivePoseAndVrma.IsLivePoseActive &&
                           !_mobileArWalkActive;
            _sipTeaBlend01 = Mathf.MoveTowards(_sipTeaBlend01, wantSip ? 1f : 0f, dt * 3.5f);

            if (_sipTeaBlend01 <= 0.001f)
            {
                if (_mobileTeacupProp != null && _mobileTeacupProp.activeSelf) _mobileTeacupProp.SetActive(false);
                RestoreSippingTeaArmsIfDirty();
                return;
            }

            EnsureMobileTeacupProp();
            if (_mobileTeacupProp != null && !_mobileTeacupProp.activeSelf) _mobileTeacupProp.SetActive(true);
            _sipTeaArmsDirty = true;

            var humanoidBones = _host.HumanoidBones;
            var restLocalRotations = _host.RestLocalRotations;

            // Gentle periodic teacup lift + warm calm shoulder/elbow pose matching Desktop/WebGL2 SippingTea
            float sipCycle = 0.5f + 0.5f * Mathf.Sin(t * 0.85f);
            if (humanoidBones.TryGetValue(HumanBodyBones.RightUpperArm, out Transform rUpper) &&
                restLocalRotations.TryGetValue(HumanBodyBones.RightUpperArm, out Quaternion rUpperRest))
            {
                Quaternion target = rUpperRest * Quaternion.Euler(-38f - 10f * sipCycle, -18f, 24f);
                rUpper.localRotation = Quaternion.Slerp(rUpperRest, target, _sipTeaBlend01);
            }
            if (humanoidBones.TryGetValue(HumanBodyBones.RightLowerArm, out Transform rLower) &&
                restLocalRotations.TryGetValue(HumanBodyBones.RightLowerArm, out Quaternion rLowerRest))
            {
                Quaternion target = rLowerRest * Quaternion.Euler(0f, -52f - 18f * sipCycle, 12f);
                rLower.localRotation = Quaternion.Slerp(rLowerRest, target, _sipTeaBlend01);
            }
            if (humanoidBones.TryGetValue(HumanBodyBones.LeftUpperArm, out Transform lUpper) &&
                restLocalRotations.TryGetValue(HumanBodyBones.LeftUpperArm, out Quaternion lUpperRest))
            {
                Quaternion target = lUpperRest * Quaternion.Euler(-16f, 12f, -14f);
                lUpper.localRotation = Quaternion.Slerp(lUpperRest, target, _sipTeaBlend01);
            }
        }

        internal void DisposeTeacupOnVrmDispose()
        {
            HideMobileTeacupIfSuppressed();
            if (_mobileTeacupProp != null)
            {
                UnityEngine.Object.Destroy(_mobileTeacupProp);
                _mobileTeacupProp = null;
            }
            if (_mobileTeacupMat != null)
            {
                UnityEngine.Object.Destroy(_mobileTeacupMat);
                _mobileTeacupMat = null;
            }
        }

        private void RestoreSippingTeaArmsIfDirty()
        {
            if (!_sipTeaArmsDirty) return;
            _sipTeaArmsDirty = false;
            var humanoidBones = _host.HumanoidBones;
            var restLocalRotations = _host.RestLocalRotations;
            if (humanoidBones.TryGetValue(HumanBodyBones.RightUpperArm, out Transform rU) &&
                restLocalRotations.TryGetValue(HumanBodyBones.RightUpperArm, out Quaternion rURest)) rU.localRotation = rURest;
            if (humanoidBones.TryGetValue(HumanBodyBones.RightLowerArm, out Transform rL) &&
                restLocalRotations.TryGetValue(HumanBodyBones.RightLowerArm, out Quaternion rLRest)) rL.localRotation = rLRest;
            if (humanoidBones.TryGetValue(HumanBodyBones.LeftUpperArm, out Transform lU) &&
                restLocalRotations.TryGetValue(HumanBodyBones.LeftUpperArm, out Quaternion lURest)) lU.localRotation = lURest;
        }

        private void EnsureMobileTeacupProp()
        {
            if (_mobileTeacupProp != null) return;
            if (!_host.HumanoidBones.TryGetValue(HumanBodyBones.RightHand, out Transform rHand) || rHand == null) return;
            var root = new GameObject("MobileFlowTeacupProp");
            root.transform.SetParent(rHand, false);
            root.transform.localPosition = new Vector3(0.02f, -0.02f, 0.055f);
            root.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);

            var cup = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cup.name = "CupBody";
            cup.transform.SetParent(root.transform, false);
            cup.transform.localScale = new Vector3(0.068f, 0.036f, 0.068f);
            var col = cup.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            var mr = cup.GetComponent<MeshRenderer>();
            if (mr != null && mr.sharedMaterial != null)
            {
                _mobileTeacupMat = new Material(mr.sharedMaterial);
                _mobileTeacupMat.color = new Color(0.95f, 0.96f, 0.99f, 1f);
                mr.sharedMaterial = _mobileTeacupMat;
            }
            _mobileTeacupProp = root;
        }

        private void RestoreLocomotionBonesToRest()
        {
            var humanoidBones = _host.HumanoidBones;
            var restLocalRotations = _host.RestLocalRotations;
            for (int i = 0; i < MotionMatchingConstants.BoneCount; i++)
            {
                HumanBodyBones bid = MotionMatchingConstants.LocomotionBones[i];
                if (humanoidBones.TryGetValue(bid, out Transform tf) && tf != null &&
                    restLocalRotations.TryGetValue(bid, out Quaternion restLocal))
                {
                    tf.localRotation = restLocal;
                }
            }
            if (_host.HipsBone != null) _host.HipsBone.localPosition = _host.HipsRestLocalPos;
        }
    }
}
