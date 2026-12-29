using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Per-foot surface-height &amp; slope-normal contact IK solver for #40 (U7).
    /// Extends <see cref="MiyukiIkController"/> and <see cref="MiyukiAvatarPoseCompositor"/> with:
    /// 1) pelvis reach-drop (clamped to -18 cm) so lower-slope feet never hyper-extend,
    /// 2) stance foot XZ pinning &amp; swing clearance over uneven surfaces / AR tabletops,
    /// 3) ankle slope alignment clamped to +/-22 deg pitch &amp; roll,
    /// 4) spin-safe 2-bone leg IK (<see cref="MiyukiIkController.ComputeAnatomicalKneePoleWorld"/>),
    /// 5) angle-clamped 1-bone toe aim guard (<see cref="MiyukiIkController.SolveOneBoneToeAimIkWorld"/>),
    /// and 6) strict &gt;= 0 mm zero-sink floor clearance.
    /// </summary>
    public sealed class SurfaceContactIkSolver
    {
        private bool _leftPinned;
        private bool _rightPinned;
        private Vector3 _leftPinWorld;
        private Vector3 _rightPinWorld;
        private float _smoothedPelvisDrop;

        public float LastPelvisDropMeters => _smoothedPelvisDrop;
        public float LastLeftSlopeDeg { get; private set; }
        public float LastRightSlopeDeg { get; private set; }
        public bool IsLeftFootLocked => _leftPinned;
        public bool IsRightFootLocked => _rightPinned;

        public void Reset()
        {
            _leftPinned = false;
            _rightPinned = false;
            _leftPinWorld = Vector3.zero;
            _rightPinWorld = Vector3.zero;
            _smoothedPelvisDrop = 0f;
            LastLeftSlopeDeg = 0f;
            LastRightSlopeDeg = 0f;
        }

        /// <summary>
        /// Pure mathematical surface-contact metrics matching <c>tests/golden/u7_motion_matching_depth_ik_vectors.json</c>.
        /// Computes clamped pelvis drop (<= 0) and clamped ankle slope pitch/roll angles (+/-22 deg max).
        /// </summary>
        public static void ComputeSurfaceContactMetrics(
            float rootY,
            float leftSurfaceY,
            float rightSurfaceY,
            Vector3 surfaceNormal,
            float weight,
            out float pelvisDropMeters,
            out float slopePitchDeg,
            out float slopeRollDeg)
        {
            Vector3 n = MotionMatchingConstants.SanitizeVector(surfaceNormal, Vector3.up);
            if (n.sqrMagnitude < 1e-6f) n = Vector3.up;
            else n.Normalize();
            if (n.y < 0f) n = -n;

            float w = Mathf.Clamp01(MotionMatchingConstants.SanitizeFinite(weight, 1f));
            float minDelta = Mathf.Min(
                MotionMatchingConstants.SanitizeFinite(leftSurfaceY, rootY) - MotionMatchingConstants.SanitizeFinite(rootY, 0f),
                MotionMatchingConstants.SanitizeFinite(rightSurfaceY, rootY) - MotionMatchingConstants.SanitizeFinite(rootY, 0f));
            pelvisDropMeters = Mathf.Clamp(minDelta, -MotionMatchingConstants.MaxPelvisDropMeters, 0f) * w;

            float ny = Mathf.Max(n.y, 1e-5f);
            slopePitchDeg = Mathf.Clamp(Mathf.Atan2(n.z, ny) * Mathf.Rad2Deg, -MotionMatchingConstants.MaxAnkleSlopeDeg, MotionMatchingConstants.MaxAnkleSlopeDeg);
            slopeRollDeg = Mathf.Clamp(Mathf.Atan2(-n.x, ny) * Mathf.Rad2Deg, -MotionMatchingConstants.MaxAnkleSlopeDeg, MotionMatchingConstants.MaxAnkleSlopeDeg);
        }

        /// <summary>
        /// Computes clamped ankle pitch/roll rotation aligning world up toward <paramref name="worldNormal"/>
        /// in character space, strictly enforcing total 3D tilt angle &lt;= 22 deg even on diagonal slopes,
        /// and outputs the clamped world normal for consistent toe-aim alignment.
        /// </summary>
        public static Quaternion ComputeClampedSlopeRotationWorld(
            Transform rootTf,
            Vector3 worldNormal,
            out float slopeAngleDeg,
            out Vector3 clampedWorldNormal)
        {
            Vector3 nWorld = MotionMatchingConstants.SanitizeVector(worldNormal, Vector3.up);
            if (nWorld.sqrMagnitude < 1e-6f) nWorld = Vector3.up;
            else nWorld.Normalize();
            if (nWorld.y < 0f) nWorld = -nWorld;

            Quaternion rootRot = rootTf != null ? rootTf.rotation : Quaternion.identity;
            Vector3 nLocal = Quaternion.Inverse(rootRot) * nWorld;
            float ny = Mathf.Max(nLocal.y, 1e-5f);
            float pitchDeg = Mathf.Atan2(nLocal.z, ny) * Mathf.Rad2Deg;
            float rollDeg = Mathf.Atan2(-nLocal.x, ny) * Mathf.Rad2Deg;

            // Radially clamp total 3D tilt magnitude strictly <= MaxAnkleSlopeDeg (prevents 30.8 deg diagonal overshoot)
            float rawMag = Mathf.Sqrt(pitchDeg * pitchDeg + rollDeg * rollDeg);
            if (rawMag > MotionMatchingConstants.MaxAnkleSlopeDeg)
            {
                float scale = MotionMatchingConstants.MaxAnkleSlopeDeg / rawMag;
                pitchDeg *= scale;
                rollDeg *= scale;
                slopeAngleDeg = MotionMatchingConstants.MaxAnkleSlopeDeg;
            }
            else
            {
                slopeAngleDeg = rawMag;
            }

            Quaternion localTilt = Quaternion.Euler(pitchDeg, 0f, rollDeg);
            Quaternion worldTilt = Quaternion.Normalize(rootRot * localTilt * Quaternion.Inverse(rootRot));
            clampedWorldNormal = (worldTilt * Vector3.up).normalized;
            return worldTilt;
        }

        public static Quaternion ComputeClampedSlopeRotationWorld(Transform rootTf, Vector3 worldNormal, out float slopeAngleDeg) =>
            ComputeClampedSlopeRotationWorld(rootTf, worldNormal, out slopeAngleDeg, out _);

        /// <summary>
        /// Applies surface-height pelvis drop, stance-locked 2-bone leg IK, clamped ankle slope alignment,
        /// 1-bone toe aim guard, and zero-sink clearance for both feet. Zero allocations per call.
        /// </summary>
        public void ApplySurfaceContactIk(
            float dt,
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            UniVRM10.Vrm10Instance vrmInstance,
            in SurfaceContactSample leftSample,
            in SurfaceContactSample rightSample,
            float leftContactWeight,
            float rightContactWeight,
            float blendWeight = 1f)
        {
            if (rootTf == null || poseCompositor == null) return;
            float w = Mathf.Clamp01(MotionMatchingConstants.SanitizeFinite(blendWeight, 1f));
            if (w <= 0.001f)
            {
                Reset();
                return;
            }

            Transform hips = poseCompositor.HipsBone != null
                ? poseCompositor.HipsBone
                : poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.Hips, animator, vrmInstance);
            Transform lUpper = poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg, animator, vrmInstance);
            Transform lLower = poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg, animator, vrmInstance);
            Transform lFoot = poseCompositor.LeftFootBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot, animator, vrmInstance);
            Transform lToes = poseCompositor.LeftToesBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.LeftToes, animator, vrmInstance);

            Transform rUpper = poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg, animator, vrmInstance);
            Transform rLower = poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg, animator, vrmInstance);
            Transform rFoot = poseCompositor.RightFootBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.RightFoot, animator, vrmInstance);
            Transform rToes = poseCompositor.RightToesBone ?? poseCompositor.GetHumanoidBoneTransform(HumanBodyBones.RightToes, animator, vrmInstance);

            if (lUpper == null || lLower == null || lFoot == null || rUpper == null || rLower == null || rFoot == null)
            {
                return;
            }

            float rootY = rootTf.position.y;
            float leftSurfY = leftSample.IsValid ? leftSample.HeightY : rootY;
            float rightSurfY = rightSample.IsValid ? rightSample.HeightY : rootY;
            Vector3 avgNormal = (leftSample.IsValid ? leftSample.Normal : Vector3.up) +
                                (rightSample.IsValid ? rightSample.Normal : Vector3.up);

            ComputeSurfaceContactMetrics(
                rootY,
                leftSurfY,
                rightSurfY,
                avgNormal,
                w,
                out float targetPelvisDrop,
                out _,
                out _);

            float safeDt = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(dt, 0.016f), 0f, 0.1f);
            float dropAlpha = 1f - Mathf.Exp(-16f * Mathf.Max(safeDt, 0.016f));
            _smoothedPelvisDrop = Mathf.Lerp(_smoothedPelvisDrop, targetPelvisDrop, dropAlpha);

            // Capture pre-drop ankle world positions so hips reach-drop is never double-counted on swing clearance
            Vector3 preDropLeftAnkle = lFoot.position;
            Vector3 preDropRightAnkle = rFoot.position;

            if (hips != null && Mathf.Abs(_smoothedPelvisDrop) > 1e-4f)
            {
                Vector3 hp = hips.position;
                hp.y = Mathf.Max(rootY + 0.35f, hp.y + _smoothedPelvisDrop);
                hips.position = hp;
            }

            float restAnkleOffset = Mathf.Max(0.05f, poseCompositor.RestFootMinLocalY > 0.02f ? poseCompositor.RestFootMinLocalY : 0.085f) *
                                    poseCompositor.CurrentFootScaleRatio(rootTf);

            MiyukiBoneRestPose hipsRest = default;
            bool hasRestHips = hips != null && poseCompositor.TryGetRestPose(hips, out hipsRest);
            bool hasRestLFoot = poseCompositor.TryGetRestPose(lFoot, out MiyukiBoneRestPose lFootRest);
            bool hasRestRFoot = poseCompositor.TryGetRestPose(rFoot, out MiyukiBoneRestPose rFootRest);
            Quaternion restHipsRot = hasRestHips ? hipsRest.initWorldRotation : Quaternion.identity;

            SolveSingleFoot(
                rootTf, hips, lUpper, lLower, lFoot, lToes, preDropLeftAnkle,
                restHipsRot, hasRestLFoot ? lFootRest.initWorldRotation : Quaternion.identity, hasRestHips, hasRestLFoot,
                in leftSample, leftContactWeight * w, restAnkleOffset,
                ref _leftPinned, ref _leftPinWorld, out float lSlope);
            SolveSingleFoot(
                rootTf, hips, rUpper, rLower, rFoot, rToes, preDropRightAnkle,
                restHipsRot, hasRestRFoot ? rFootRest.initWorldRotation : Quaternion.identity, hasRestHips, hasRestRFoot,
                in rightSample, rightContactWeight * w, restAnkleOffset,
                ref _rightPinned, ref _rightPinWorld, out float rSlope);

            LastLeftSlopeDeg = lSlope;
            LastRightSlopeDeg = rSlope;
        }

        private static void SolveSingleFoot(
            Transform rootTf,
            Transform hips,
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Transform toes,
            Vector3 preDropAnkleWorld,
            Quaternion restHipsInitWorldRot,
            Quaternion restFootInitWorldRot,
            bool hasRestHips,
            bool hasRestFoot,
            in SurfaceContactSample sample,
            float contactWeight,
            float restAnkleOffset,
            ref bool isPinned,
            ref Vector3 pinWorld,
            out float slopeDeg)
        {
            slopeDeg = 0f;
            float cw = Mathf.Clamp01(contactWeight);
            float surfY = sample.IsValid ? sample.HeightY : rootTf.position.y;
            float minAnkleY = surfY + restAnkleOffset + MotionMatchingConstants.MinFloorClearanceMeters;

            bool wantsPin = cw >= 0.65f && sample.IsValid;
            if (wantsPin)
            {
                if (!isPinned)
                {
                    pinWorld = new Vector3(preDropAnkleWorld.x, minAnkleY, preDropAnkleWorld.z);
                    isPinned = true;
                }
                else
                {
                    // Guard against extreme root teleport/drag (> 0.28m): release and re-pin cleanly
                    float xzErr = Vector2.Distance(new Vector2(pinWorld.x, pinWorld.z), new Vector2(preDropAnkleWorld.x, preDropAnkleWorld.z));
                    if (xzErr > 0.28f)
                    {
                        pinWorld = new Vector3(preDropAnkleWorld.x, minAnkleY, preDropAnkleWorld.z);
                    }
                    else
                    {
                        pinWorld.y = minAnkleY;
                    }
                }
            }
            else
            {
                isPinned = false;
            }

            // Full 100% XZ stance pin lock when cw >= 0.80f (eliminates residual slide), smooth ramp in [0.65..0.80]
            float pinBlend = isPinned ? Mathf.Clamp01((cw - 0.60f) / 0.20f) : 0f;
            float shiftedPreDropY = preDropAnkleWorld.y + (surfY - rootTf.position.y);
            Vector3 targetAnkle = isPinned
                ? new Vector3(
                    Mathf.Lerp(preDropAnkleWorld.x, pinWorld.x, pinBlend),
                    Mathf.Max(minAnkleY, shiftedPreDropY),
                    Mathf.Lerp(preDropAnkleWorld.z, pinWorld.z, pinBlend))
                : new Vector3(
                    preDropAnkleWorld.x,
                    Mathf.Max(minAnkleY, shiftedPreDropY),
                    preDropAnkleWorld.z);

            Vector3 clampedNormalWorld = Vector3.up;
            Quaternion slopeTilt = sample.IsValid
                ? ComputeClampedSlopeRotationWorld(rootTf, sample.Normal, out slopeDeg, out clampedNormalWorld)
                : Quaternion.identity;
            Quaternion desiredFootRot = Quaternion.Slerp(foot.rotation, Quaternion.Normalize(slopeTilt * foot.rotation), cw);

            float solveWeight = isPinned ? 1f : Mathf.Max(cw, (targetAnkle.y > foot.position.y + 0.001f) ? 1f : 0f);
            if (solveWeight <= 0.001f) return;

            Vector3 kneePole = MiyukiIkController.ComputeAnatomicalKneePoleWorld(
                upperLeg, lowerLeg, foot, hips, rootTf,
                targetAnkle, desiredFootRot,
                restHipsInitWorldRot, restFootInitWorldRot,
                hasRestHips: hasRestHips, hasRestFoot: hasRestFoot);

            MiyukiIkController.SolveTwoBoneLegIkWorld(
                upperLeg, lowerLeg, foot,
                targetAnkle, kneePole,
                desiredFootRot, solveWeight);

            // Use clampedNormalWorld and remaining angle budget so total ankle tilt NEVER exceeds +/-22 deg
            float remainingToeBudgetDeg = Mathf.Max(0f, MotionMatchingConstants.MaxAnkleSlopeDeg - slopeDeg);
            if (toes != null && sample.IsValid && remainingToeBudgetDeg >= 1.0f)
            {
                Vector3 footToToe = toes.position - foot.position;
                if (footToToe.sqrMagnitude > 1e-5f)
                {
                    Vector3 tangentFwd = footToToe - clampedNormalWorld * Vector3.Dot(footToToe, clampedNormalWorld);
                    if (tangentFwd.sqrMagnitude > 1e-5f)
                    {
                        Vector3 toeTarget = foot.position + tangentFwd.normalized * footToToe.magnitude;
                        float minToeY = surfY + MotionMatchingConstants.MinFloorClearanceMeters;
                        if (toeTarget.y < minToeY) toeTarget.y = minToeY;
                        MiyukiIkController.SolveOneBoneToeAimIkWorld(foot, toes, toeTarget, remainingToeBudgetDeg, cw * 0.85f);
                    }
                }
            }
        }
    }
}
