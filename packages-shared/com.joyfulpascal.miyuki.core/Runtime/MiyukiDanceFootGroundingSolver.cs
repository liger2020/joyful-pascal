using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Solves MMD/VMD Foot &amp; Toe IK, velocity-hysteresis dance foot grounding, stance-lock
    /// pelvis reach-drop compensation, sole leveling, and floor-clearance clamping.
    /// </summary>
    public sealed class MiyukiDanceFootGroundingSolver
    {
        public readonly struct LegBoneRefs
        {
            public readonly Transform Hips;
            public readonly Transform LeftUpperLeg;
            public readonly Transform LeftLowerLeg;
            public readonly Transform LeftFoot;
            public readonly Transform LeftToes;
            public readonly Transform RightUpperLeg;
            public readonly Transform RightLowerLeg;
            public readonly Transform RightFoot;
            public readonly Transform RightToes;

            public LegBoneRefs(
                Transform hips,
                Transform leftUpperLeg,
                Transform leftLowerLeg,
                Transform leftFoot,
                Transform leftToes,
                Transform rightUpperLeg,
                Transform rightLowerLeg,
                Transform rightFoot,
                Transform rightToes)
            {
                Hips = hips;
                LeftUpperLeg = leftUpperLeg;
                LeftLowerLeg = leftLowerLeg;
                LeftFoot = leftFoot;
                LeftToes = leftToes;
                RightUpperLeg = rightUpperLeg;
                RightLowerLeg = rightLowerLeg;
                RightFoot = rightFoot;
                RightToes = rightToes;
            }
        }

        private float _restFootMinLocalY = 0.1363f;
        private float _restToeMinLocalY = 0.035f;
        private float _restRootScaleY = 1.0f;

        private bool _hasPrevLeftFootPos;
        private bool _hasPrevRightFootPos;
        private Vector3 _prevLeftFootWorldPos;
        private Vector3 _prevRightFootWorldPos;
        private bool _leftFootPlanted;
        private bool _rightFootPlanted;
        private Vector3 _leftFootPlantedWorldPos;
        private Vector3 _rightFootPlantedWorldPos;
        private float _leftFootLockWeight;
        private float _rightFootLockWeight;

        private bool _hasRestLeftAnkle;
        private bool _hasRestRightAnkle;
        private bool _hasRestLeftToe;
        private bool _hasRestRightToe;
        private Vector3 _restLeftAnkleCharPos;
        private Vector3 _restRightAnkleCharPos;
        private Vector3 _restLeftToeCharPos;
        private Vector3 _restRightToeCharPos;
        private float _restLeftLegLength = 0.77f;
        private float _restRightLegLength = 0.77f;

        private bool _lastVmdLeftFootIkActive;
        private bool _lastVmdRightFootIkActive;
        private bool _lastVmdLeftToeIkActive;
        private bool _lastVmdRightToeIkActive;

        public float RestFootMinLocalY => _restFootMinLocalY;
        public bool IsLeftFootPlanted => _leftFootPlanted;
        public bool IsRightFootPlanted => _rightFootPlanted;
        public float LeftFootLockWeight => _leftFootLockWeight;
        public float RightFootLockWeight => _rightFootLockWeight;
        public bool LastAppliedVmdLeftFootIkActive => _lastVmdLeftFootIkActive;
        public bool LastAppliedVmdRightFootIkActive => _lastVmdRightFootIkActive;
        public bool LastAppliedVmdLeftToeIkActive => _lastVmdLeftToeIkActive;
        public bool LastAppliedVmdRightToeIkActive => _lastVmdRightToeIkActive;

        public float CurrentFootScaleRatio(Transform rootTf)
        {
            if (rootTf == null) return 1.0f;
            return Mathf.Max(0.1f, Mathf.Abs(rootTf.lossyScale.y)) / Mathf.Max(0.1f, _restRootScaleY);
        }

        public void SetRestRootScaleY(Transform rootTf)
        {
            _restRootScaleY = rootTf != null ? Mathf.Max(0.1f, Mathf.Abs(rootTf.lossyScale.y)) : 1.0f;
        }

        public void CaptureRestFootGeometry(
            Transform rootTf,
            float footMinY,
            float toeMinY,
            Transform lUpper,
            Transform lLower,
            Transform lFoot,
            Transform lToes,
            Transform rUpper,
            Transform rLower,
            Transform rFoot,
            Transform rToes)
        {
            if (footMinY < 1.0f && footMinY > 0.04f)
            {
                _restFootMinLocalY = footMinY;
            }
            if (toeMinY < 1.0f && toeMinY > 0.004f)
            {
                _restToeMinLocalY = toeMinY;
            }

            _hasRestLeftAnkle = _hasRestRightAnkle = _hasRestLeftToe = _hasRestRightToe = false;
            if (rootTf == null) return;

            if (lFoot != null)
            {
                _restLeftAnkleCharPos = rootTf.InverseTransformPoint(lFoot.position);
                _hasRestLeftAnkle = true;
            }
            if (rFoot != null)
            {
                _restRightAnkleCharPos = rootTf.InverseTransformPoint(rFoot.position);
                _hasRestRightAnkle = true;
            }
            if (lToes != null)
            {
                _restLeftToeCharPos = rootTf.InverseTransformPoint(lToes.position);
                _hasRestLeftToe = true;
            }
            if (rToes != null)
            {
                _restRightToeCharPos = rootTf.InverseTransformPoint(rToes.position);
                _hasRestRightToe = true;
            }
            if (lUpper != null && lLower != null && lFoot != null)
            {
                float ll = Vector3.Distance(rootTf.InverseTransformPoint(lUpper.position), rootTf.InverseTransformPoint(lLower.position))
                         + Vector3.Distance(rootTf.InverseTransformPoint(lLower.position), rootTf.InverseTransformPoint(lFoot.position));
                if (ll > 0.25f) _restLeftLegLength = ll;
            }
            if (rUpper != null && rLower != null && rFoot != null)
            {
                float rl = Vector3.Distance(rootTf.InverseTransformPoint(rUpper.position), rootTf.InverseTransformPoint(rLower.position))
                         + Vector3.Distance(rootTf.InverseTransformPoint(rLower.position), rootTf.InverseTransformPoint(rFoot.position));
                if (rl > 0.25f) _restRightLegLength = rl;
            }
        }

        public void ResetFootPlantState()
        {
            _hasPrevLeftFootPos = false;
            _hasPrevRightFootPos = false;
            _leftFootPlanted = false;
            _rightFootPlanted = false;
            _leftFootLockWeight = 0f;
            _rightFootLockWeight = 0f;
        }

        public void ClearLastVmdFootIkFlags()
        {
            _lastVmdLeftFootIkActive = false;
            _lastVmdRightFootIkActive = false;
            _lastVmdLeftToeIkActive = false;
            _lastVmdRightToeIkActive = false;
        }

        /// <summary>
        /// Solves full MMD Foot IK (左足ＩＫ / 右足ＩＫ) + Toe IK (左つま先ＩＫ / 右つま先ＩＫ) on the
        /// posed skeleton with leg-height-normalized ankle targets, pelvis reach-drop compensation,
        /// spin-safe anatomical knee poles, and floor-contact sole clamping.
        /// </summary>
        public void ApplyVmdFootIk(
            Transform rootTf,
            in VmdEvaluatedPose vmdPose,
            LegBoneRefs bones,
            Dictionary<Transform, MiyukiBoneRestPose> restPoseByTransform)
        {
            ClearLastVmdFootIkFlags();
            if (rootTf == null || !vmdPose.HasAnyFootIk) return;

            Transform hips = bones.Hips;
            Transform lUpper = bones.LeftUpperLeg;
            Transform lLower = bones.LeftLowerLeg;
            Transform lFoot = bones.LeftFoot;
            Transform lToes = bones.LeftToes;
            Transform rUpper = bones.RightUpperLeg;
            Transform rLower = bones.RightLowerLeg;
            Transform rFoot = bones.RightFoot;
            Transform rToes = bones.RightToes;

            float scaleRatio = CurrentFootScaleRatio(rootTf);
            float rootY = rootTf.position.y;
            float minAnkleWorldY = rootY + (_restFootMinLocalY * scaleRatio) - 0.002f;
            float minToeWorldY = rootY + (_restToeMinLocalY * scaleRatio) - 0.002f;

            bool solveLeft = vmdPose.LeftFootIk.Active && lUpper != null && lLower != null && lFoot != null && _hasRestLeftAnkle;
            bool solveRight = vmdPose.RightFootIk.Active && rUpper != null && rLower != null && rFoot != null && _hasRestRightAnkle;
            if (!solveLeft && !solveRight) return;

            Vector3 leftTargetWorld = Vector3.zero;
            Quaternion leftDesiredFootWorldRot = Quaternion.identity;
            Quaternion leftFkAnkle = Quaternion.identity;
            MiyukiBoneRestPose leftFootRest = default;
            bool hasLeftFootRest = false;

            if (solveLeft)
            {
                Vector3 leftTargetChar = vmdPose.RootPositionCharSpace
                    + vmdPose.RootRotationCharSpace * (_restLeftAnkleCharPos + vmdPose.LeftFootIk.AnkleOffsetCharSpace);
                leftTargetWorld = rootTf.TransformPoint(leftTargetChar);
                leftTargetWorld.y = Mathf.Max(leftTargetWorld.y, minAnkleWorldY);

                hasLeftFootRest = restPoseByTransform.TryGetValue(lFoot, out leftFootRest);
                if (vmdPose.BoneLocalRotationsCharSpace != null &&
                    vmdPose.BoneLocalRotationsCharSpace.TryGetValue(HumanBodyBones.LeftFoot, out Quaternion fkL))
                {
                    leftFkAnkle = fkL;
                }
                Quaternion charFootRot = Quaternion.Normalize(vmdPose.LeftFootIk.AnkleRotationCharSpace * leftFkAnkle);
                leftDesiredFootWorldRot = hasLeftFootRest
                    ? Quaternion.Normalize(rootTf.rotation * charFootRot * leftFootRest.initWorldRotation)
                    : Quaternion.Normalize(rootTf.rotation * charFootRot);
            }

            Vector3 rightTargetWorld = Vector3.zero;
            Quaternion rightDesiredFootWorldRot = Quaternion.identity;
            Quaternion rightFkAnkle = Quaternion.identity;
            MiyukiBoneRestPose rightFootRest = default;
            bool hasRightFootRest = false;

            if (solveRight)
            {
                Vector3 rightTargetChar = vmdPose.RootPositionCharSpace
                    + vmdPose.RootRotationCharSpace * (_restRightAnkleCharPos + vmdPose.RightFootIk.AnkleOffsetCharSpace);
                rightTargetWorld = rootTf.TransformPoint(rightTargetChar);
                rightTargetWorld.y = Mathf.Max(rightTargetWorld.y, minAnkleWorldY);

                hasRightFootRest = restPoseByTransform.TryGetValue(rFoot, out rightFootRest);
                if (vmdPose.BoneLocalRotationsCharSpace != null &&
                    vmdPose.BoneLocalRotationsCharSpace.TryGetValue(HumanBodyBones.RightFoot, out Quaternion fkR))
                {
                    rightFkAnkle = fkR;
                }
                Quaternion charFootRot = Quaternion.Normalize(vmdPose.RightFootIk.AnkleRotationCharSpace * rightFkAnkle);
                rightDesiredFootWorldRot = hasRightFootRest
                    ? Quaternion.Normalize(rootTf.rotation * charFootRot * rightFootRest.initWorldRotation)
                    : Quaternion.Normalize(rootTf.rotation * charFootRot);
            }

            // Pelvis reach-drop compensation so grounded stance feet reach wide lunge / step IK targets cleanly
            if (hips != null)
            {
                float maxDrop = 0.085f * scaleRatio;
                float neededDrop = 0f;
                if (solveLeft && leftTargetWorld.y <= minAnkleWorldY + 0.06f * scaleRatio)
                {
                    neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(lUpper, lLower, lFoot, leftTargetWorld, maxDrop));
                }
                if (solveRight && rightTargetWorld.y <= minAnkleWorldY + 0.06f * scaleRatio)
                {
                    neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(rUpper, rLower, rFoot, rightTargetWorld, maxDrop));
                }
                if (neededDrop > 1e-4f)
                {
                    float maxSafeDrop = Mathf.Max(0f, (hips.localPosition.y - 0.25f) * scaleRatio);
                    float appliedDrop = Mathf.Min(neededDrop, maxSafeDrop);
                    if (appliedDrop > 1e-4f)
                    {
                        hips.position -= new Vector3(0f, appliedDrop, 0f);
                    }
                }
            }

            MiyukiBoneRestPose hipsRest = default;
            bool hasHipsRest = hips != null && restPoseByTransform.TryGetValue(hips, out hipsRest);
            Quaternion restHipsInit = hasHipsRest ? hipsRest.initWorldRotation : Quaternion.identity;

            if (solveLeft)
            {
                Vector3 kneePoleL = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                    lUpper, lLower, lFoot, hips, rootTf,
                    leftTargetWorld, leftDesiredFootWorldRot,
                    restHipsInit, leftFootRest.initWorldRotation,
                    hasHipsRest, hasLeftFootRest);

                if (MiyukiIkController.SolveTwoBoneLegIkWorld(
                        lUpper, lLower, lFoot,
                        leftTargetWorld, kneePoleL,
                        leftDesiredFootWorldRot, 1.0f))
                {
                    _lastVmdLeftFootIkActive = true;
                }

                if (vmdPose.LeftFootIk.HasToeIk && lToes != null && _hasRestLeftToe)
                {
                    ApplyVmdToeIkSide(
                        rootTf, lFoot, lToes,
                        _restLeftAnkleCharPos, _restLeftToeCharPos,
                        vmdPose.LeftFootIk, leftFkAnkle, minToeWorldY, restPoseByTransform);
                    _lastVmdLeftToeIkActive = true;
                }
                else if (lToes != null && lToes.position.y < minToeWorldY)
                {
                    Vector3 clampedToe = new Vector3(lToes.position.x, minToeWorldY, lToes.position.z);
                    MiyukiIkController.SolveOneBoneToeAimIkWorld(lFoot, lToes, clampedToe, maxAngleDeg: 35f, weight: 1f);
                }
            }

            if (solveRight)
            {
                Vector3 kneePoleR = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                    rUpper, rLower, rFoot, hips, rootTf,
                    rightTargetWorld, rightDesiredFootWorldRot,
                    restHipsInit, rightFootRest.initWorldRotation,
                    hasHipsRest, hasRightFootRest);

                if (MiyukiIkController.SolveTwoBoneLegIkWorld(
                        rUpper, rLower, rFoot,
                        rightTargetWorld, kneePoleR,
                        rightDesiredFootWorldRot, 1.0f))
                {
                    _lastVmdRightFootIkActive = true;
                }

                if (vmdPose.RightFootIk.HasToeIk && rToes != null && _hasRestRightToe)
                {
                    ApplyVmdToeIkSide(
                        rootTf, rFoot, rToes,
                        _restRightAnkleCharPos, _restRightToeCharPos,
                        vmdPose.RightFootIk, rightFkAnkle, minToeWorldY, restPoseByTransform);
                    _lastVmdRightToeIkActive = true;
                }
                else if (rToes != null && rToes.position.y < minToeWorldY)
                {
                    Vector3 clampedToe = new Vector3(rToes.position.x, minToeWorldY, rToes.position.z);
                    MiyukiIkController.SolveOneBoneToeAimIkWorld(rFoot, rToes, clampedToe, maxAngleDeg: 35f, weight: 1f);
                }
            }
        }

        private static float ComputeLegReachDrop(Transform upperLeg, Transform lowerLeg, Transform foot, Vector3 targetWorld, float maxDrop)
        {
            float l1 = Vector3.Distance(upperLeg.position, lowerLeg.position);
            float l2 = Vector3.Distance(lowerLeg.position, foot.position);
            float maxReach = (l1 + l2) * 0.992f;
            if (maxReach < 0.1f) return 0f;

            Vector3 diff = targetWorld - upperLeg.position;
            float dist = diff.magnitude;
            if (dist <= maxReach) return 0f;

            float horizSq = diff.x * diff.x + diff.z * diff.z;
            float dy = upperLeg.position.y - targetWorld.y;
            if (dy <= 0.01f) return 0f;

            float reachSq = maxReach * maxReach;
            if (horizSq < reachSq)
            {
                float maxVert = Mathf.Sqrt(reachSq - horizSq);
                return Mathf.Clamp(dy - maxVert, 0f, maxDrop);
            }
            return Mathf.Clamp(dist - maxReach, 0f, maxDrop);
        }

        private static void ApplyVmdToeIkSide(
            Transform rootTf,
            Transform foot,
            Transform toes,
            Vector3 restAnkleCharPos,
            Vector3 restToeCharPos,
            in VmdFootIkTarget footIk,
            Quaternion fkAnkleCharRot,
            float minToeWorldY,
            Dictionary<Transform, MiyukiBoneRestPose> restPoseByTransform)
        {
            Vector3 restToeFromAnkle = restToeCharPos - restAnkleCharPos;
            // Preserve FK ankle pitch/yaw when Toe IK offset is zero (dummy frame-0 keyframe in MMD exports),
            // and compose cleanly when Toe IK offset is actively animated.
            Vector3 baseToeVec = fkAnkleCharRot * restToeFromAnkle;
            Vector3 localToeOffsetChar = footIk.AnkleRotationCharSpace * (baseToeVec + footIk.ToeLocalOffsetCharSpace);
            Vector3 toeTargetWorld = foot.position + rootTf.TransformVector(localToeOffsetChar);
            toeTargetWorld.y = Mathf.Max(toeTargetWorld.y, minToeWorldY);

            MiyukiIkController.SolveOneBoneToeAimIkWorld(foot, toes, toeTargetWorld, maxAngleDeg: 65f, weight: 1.0f);

            if (Quaternion.Angle(Quaternion.identity, footIk.ToeRotationCharSpace) > 0.05f &&
                restPoseByTransform.TryGetValue(toes, out MiyukiBoneRestPose toeRest))
            {
                Quaternion invWorld = Quaternion.Inverse(toeRest.initWorldRotation);
                Quaternion toeLocalDelta = invWorld * Quaternion.Normalize(footIk.ToeRotationCharSpace) * toeRest.initWorldRotation;
                toes.localRotation = Quaternion.Normalize(toes.localRotation * toeLocalDelta);
            }
        }

        /// <summary>
        /// Full dance foot grounding &amp; anti-slide foot locking for both Studio and Overlay modes.
        /// Uses velocity-hysteresis contact detection, pelvis reach-drop compensation on planted stance
        /// legs, smooth release envelopes (zero pop), gentle floor sole alignment, and spin-safe knee poles.
        /// </summary>
        public void ApplyDanceFootGrounding(
            float dt,
            Transform rootTf,
            LegBoneRefs bones,
            Dictionary<Transform, MiyukiBoneRestPose> restPoseByTransform,
            bool isOverlayClamped,
            bool hasExplicitFootIk = false)
        {
            if (dt <= 1e-5f || bones.Hips == null || rootTf == null) return;
            float rootY = rootTf.position.y;
            float scaleRatio = CurrentFootScaleRatio(rootTf);

            MiyukiBoneRestPose hipsRest = default;
            bool hasHipsRest = restPoseByTransform.TryGetValue(bones.Hips, out hipsRest);
            Quaternion restHipsInit = hasHipsRest ? hipsRest.initWorldRotation : Quaternion.identity;

            // Phase 1: Update contact hysteresis and compute target ankle positions for both feet
            bool solveL = UpdateDanceFootContactState(
                bones.LeftUpperLeg, bones.LeftLowerLeg, bones.LeftFoot, bones.LeftToes,
                rootY, scaleRatio, dt, isOverlayClamped, hasExplicitFootIk,
                ref _hasPrevLeftFootPos, ref _prevLeftFootWorldPos,
                ref _leftFootPlanted, ref _leftFootPlantedWorldPos, ref _leftFootLockWeight,
                out Vector3 targetAnkleL, out float ankleAboveL, out float toeAboveL);

            bool solveR = UpdateDanceFootContactState(
                bones.RightUpperLeg, bones.RightLowerLeg, bones.RightFoot, bones.RightToes,
                rootY, scaleRatio, dt, isOverlayClamped, hasExplicitFootIk,
                ref _hasPrevRightFootPos, ref _prevRightFootWorldPos,
                ref _rightFootPlanted, ref _rightFootPlantedWorldPos, ref _rightFootLockWeight,
                out Vector3 targetAnkleR, out float ankleAboveR, out float toeAboveR);

            if (!solveL && !solveR) return;

            // Phase 2: Gentle pelvis reach-drop so lateral hip shifts over straight stance legs pin solidly
            float maxDrop = 0.035f * scaleRatio;
            float neededDrop = 0f;
            if (solveL && _leftFootLockWeight > 0.5f)
            {
                neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(bones.LeftUpperLeg, bones.LeftLowerLeg, bones.LeftFoot, targetAnkleL, maxDrop) * _leftFootLockWeight);
            }
            if (solveR && _rightFootLockWeight > 0.5f)
            {
                neededDrop = Mathf.Max(neededDrop, ComputeLegReachDrop(bones.RightUpperLeg, bones.RightLowerLeg, bones.RightFoot, targetAnkleR, maxDrop) * _rightFootLockWeight);
            }
            if (neededDrop > 1e-4f)
            {
                float maxSafeDrop = Mathf.Max(0f, (bones.Hips.localPosition.y - 0.25f) * scaleRatio);
                float appliedDrop = Mathf.Min(neededDrop, maxSafeDrop);
                if (appliedDrop > 1e-4f)
                {
                    bones.Hips.position -= new Vector3(0f, appliedDrop, 0f);
                }
            }

            // Phase 3: Solve 2-bone leg IK + gentle sole leveling + toe floor contact guard
            if (solveL)
            {
                SolveGroundedDanceLeg(
                    bones.LeftUpperLeg, bones.LeftLowerLeg, bones.LeftFoot, bones.LeftToes,
                    bones.Hips, rootTf, rootY, scaleRatio, hasExplicitFootIk,
                    restHipsInit, hasHipsRest,
                    targetAnkleL, ankleAboveL, toeAboveL, _leftFootLockWeight,
                    restPoseByTransform);
            }
            if (solveR)
            {
                SolveGroundedDanceLeg(
                    bones.RightUpperLeg, bones.RightLowerLeg, bones.RightFoot, bones.RightToes,
                    bones.Hips, rootTf, rootY, scaleRatio, hasExplicitFootIk,
                    restHipsInit, hasHipsRest,
                    targetAnkleR, ankleAboveR, toeAboveR, _rightFootLockWeight,
                    restPoseByTransform);
            }
        }

        private bool UpdateDanceFootContactState(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Transform toes,
            float rootY,
            float scaleRatio,
            float dt,
            bool isOverlayClamped,
            bool hasExplicitFootIk,
            ref bool hasPrevPos,
            ref Vector3 prevPos,
            ref bool isPlanted,
            ref Vector3 plantedWorldPos,
            ref float lockWeight,
            out Vector3 targetAnkle,
            out float ankleAbove,
            out float toeAbove)
        {
            targetAnkle = Vector3.zero;
            ankleAbove = 0f;
            toeAbove = 0f;
            if (upperLeg == null || lowerLeg == null || foot == null) return false;

            Vector3 curAnkle = foot.position;
            float invDt = 1f / Mathf.Max(dt, 1e-4f);
            float horizSpeed = float.MaxValue;
            float vertVel = 0f;
            if (hasPrevPos)
            {
                float dx = curAnkle.x - prevPos.x;
                float dz = curAnkle.z - prevPos.z;
                horizSpeed = Mathf.Sqrt(dx * dx + dz * dz) * invDt;
                vertVel = (curAnkle.y - prevPos.y) * invDt;
            }
            prevPos = curAnkle;
            hasPrevPos = true;

            float restAnkleWorldY = rootY + (_restFootMinLocalY * scaleRatio);
            float restToeWorldY = rootY + (_restToeMinLocalY * scaleRatio);
            ankleAbove = curAnkle.y - restAnkleWorldY;
            toeAbove = toes != null ? (toes.position.y - restToeWorldY) : ankleAbove;
            float soleAbove = Mathf.Min(ankleAbove, toeAbove);

            float enterBand = (hasExplicitFootIk ? 0.015f : 0.025f) * scaleRatio;
            float maintainBand = (hasExplicitFootIk ? 0.024f : 0.040f) * scaleRatio;
            float enterSpeed = hasExplicitFootIk ? 0.08f : (isOverlayClamped ? 0.25f : 0.22f);
            float maxDrift = hasExplicitFootIk ? 0.035f : (isOverlayClamped ? 0.18f : 0.14f);

            // While planted, maintain lock across sharp hip pops/isolations until the foot actually lifts
            // off the floor or the body steps past maxDrift (prevents premature lock break & sliding).
            bool rapidLiftoff = vertVel > 0.65f && soleAbove > 0.015f * scaleRatio;
            bool isHeelLiftReleve = (ankleAbove - toeAbove) > 0.015f * scaleRatio && ankleAbove > 0.018f * scaleRatio;
            bool contactNow = isPlanted
                ? (soleAbove < maintainBand && Vector3.Distance(curAnkle, plantedWorldPos) < maxDrift && !rapidLiftoff)
                : (soleAbove < enterBand && horizSpeed < enterSpeed && Mathf.Abs(vertVel) < 0.25f);

            if (contactNow)
            {
                if (!isPlanted)
                {
                    // Start seamlessly at curAnkle.y (clamped above floor) so landing never pops vertically,
                    // while stationary rest-pose plants lock immediately at restAnkleWorldY.
                    plantedWorldPos = curAnkle;
                    plantedWorldPos.y = Mathf.Max(curAnkle.y, restAnkleWorldY - 0.002f);
                    isPlanted = true;
                    lockWeight = 1.0f;
                }
                else
                {
                    float flatAlpha = isHeelLiftReleve
                        ? 0f
                        : 1f - Mathf.Clamp01((ankleAbove - 0.008f * scaleRatio) / Mathf.Max(1e-4f, 0.014f * scaleRatio));
                    float clampedCurY = Mathf.Max(curAnkle.y, restAnkleWorldY - 0.002f);
                    float desiredY = Mathf.Lerp(clampedCurY, restAnkleWorldY, flatAlpha);
                    if (isHeelLiftReleve && desiredY > plantedWorldPos.y)
                    {
                        plantedWorldPos.y = desiredY;
                    }
                    else
                    {
                        plantedWorldPos.y = Mathf.Lerp(plantedWorldPos.y, desiredY, 1f - Mathf.Exp(-dt * 18f));
                    }
                    lockWeight = Mathf.MoveTowards(lockWeight, 1.0f, dt / 0.04f);
                }
            }
            else
            {
                isPlanted = false;
                float releaseSec = (rapidLiftoff || soleAbove > 0.06f * scaleRatio) ? 0.042f : 0.075f;
                lockWeight = Mathf.MoveTowards(lockWeight, 0f, dt / releaseSec);
            }

            if (lockWeight <= 0.001f) return false;

            // Pass the full planted world target (floor-clamped) and let SolveTwoBoneLegIkWorld apply lockWeight once
            targetAnkle = plantedWorldPos;
            targetAnkle.y = Mathf.Max(targetAnkle.y, restAnkleWorldY - 0.002f);
            return true;
        }

        private void SolveGroundedDanceLeg(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Transform toes,
            Transform hipsBone,
            Transform rootTf,
            float rootY,
            float scaleRatio,
            bool hasExplicitFootIk,
            Quaternion restHipsInit,
            bool hasHipsRest,
            Vector3 targetAnkle,
            float ankleAbove,
            float toeAbove,
            float lockWeight,
            Dictionary<Transform, MiyukiBoneRestPose> restPoseByTransform)
        {
            float restToeWorldY = rootY + (_restToeMinLocalY * scaleRatio);
            MiyukiBoneRestPose footRest = default;
            bool hasFootRest = restPoseByTransform.TryGetValue(foot, out footRest);
            Quaternion desiredFootRot = foot.rotation;

            // Gently level flat-planted sole against horizontal floor while preserving yaw & intentional heel lift
            if (!hasExplicitFootIk && hasFootRest &&
                ankleAbove < 0.018f * scaleRatio &&
                Mathf.Abs(ankleAbove - toeAbove) < 0.016f * scaleRatio)
            {
                Quaternion footDeltaWorld = foot.rotation * Quaternion.Inverse(rootTf.rotation * footRest.initWorldRotation);
                Vector3 curUp = footDeltaWorld * Vector3.up;
                if (curUp.y > 0.70f)
                {
                    Quaternion levelDelta = Quaternion.FromToRotation(curUp, Vector3.up);
                    Quaternion leveledFootRot = Quaternion.Normalize(levelDelta * foot.rotation);
                    desiredFootRot = Quaternion.Slerp(foot.rotation, leveledFootRot, 0.65f * lockWeight);
                }
            }

            Vector3 kneePoleWorld = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                upperLeg, lowerLeg, foot, hipsBone, rootTf,
                targetAnkle, desiredFootRot,
                restHipsInit, hasFootRest ? footRest.initWorldRotation : Quaternion.identity,
                hasHipsRest, hasFootRest);

            MiyukiIkController.SolveTwoBoneLegIkWorld(
                upperLeg,
                lowerLeg,
                foot,
                targetAnkle,
                kneePoleWorld,
                desiredFootRot,
                lockWeight);

            if (toes != null && toes.position.y < restToeWorldY - 0.002f)
            {
                Vector3 toeClamped = new Vector3(toes.position.x, restToeWorldY - 0.002f, toes.position.z);
                MiyukiIkController.SolveOneBoneToeAimIkWorld(foot, toes, toeClamped, maxAngleDeg: 35f, weight: lockWeight);
            }
        }

        public void EnsureDanceFeetAboveFloor(
            Transform rootTf,
            Transform hipsBone,
            Transform leftFootBone,
            Transform rightFootBone,
            Transform leftToesBone,
            Transform rightToesBone,
            float clearanceMeters = 0.002f)
        {
            if (rootTf == null || hipsBone == null || (leftFootBone == null && rightFootBone == null)) return;
            float rootY = rootTf.position.y;
            float scaleRatio = CurrentFootScaleRatio(rootTf);
            float lift = 0f;

            float floorMinAnkleY = rootY + ((_restFootMinLocalY * scaleRatio) - clearanceMeters);
            float lowestAnkleY = float.MaxValue;
            if (leftFootBone != null) lowestAnkleY = Mathf.Min(lowestAnkleY, leftFootBone.position.y);
            if (rightFootBone != null) lowestAnkleY = Mathf.Min(lowestAnkleY, rightFootBone.position.y);
            if (lowestAnkleY < floorMinAnkleY)
            {
                lift = Mathf.Max(lift, floorMinAnkleY - lowestAnkleY);
            }

            if (leftToesBone != null || rightToesBone != null)
            {
                float floorMinToeY = rootY + ((_restToeMinLocalY * scaleRatio) - clearanceMeters);
                float lowestToeY = float.MaxValue;
                if (leftToesBone != null) lowestToeY = Mathf.Min(lowestToeY, leftToesBone.position.y);
                if (rightToesBone != null) lowestToeY = Mathf.Min(lowestToeY, rightToesBone.position.y);
                if (lowestToeY < floorMinToeY)
                {
                    lift = Mathf.Max(lift, floorMinToeY - lowestToeY);
                }
            }

            if (lift > 1e-5f)
            {
                hipsBone.position += new Vector3(0f, lift, 0f);
            }
        }
    }
}
