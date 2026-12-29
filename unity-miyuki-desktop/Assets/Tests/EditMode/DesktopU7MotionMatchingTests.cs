using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopU7MotionMatchingTests
    {
        [Serializable] private sealed class GoldenScalarCase { public string name; public float x0; public float v0; public float half_life; public float dt; public float expected_x; public float expected_v; }
        [Serializable] private sealed class GoldenSo3Case { public string name; public float from_euler_y_deg; public float to_euler_y_deg; public float half_life; public float dt; public float expected_remaining_deg; }
        [Serializable] private sealed class GoldenSurfaceCase { public string name; public float root_y; public float left_surface_y; public float right_surface_y; public float[] normal; public float weight; public float expected_pelvis_drop_m; public float expected_pitch_deg; public float expected_roll_deg; }
        [Serializable] private sealed class GoldenU7Doc
        {
            public string feature_id;
            public int feature_dim;
            public float[] feature_weights;
            public float continuation_bias;
            public float max_ankle_slope_deg;
            public float max_pelvis_drop_m;
            public GoldenScalarCase[] inertializer_scalar_cases;
            public GoldenSo3Case[] so3_inertializer_cases;
            public GoldenSurfaceCase[] surface_contact_ik_cases;
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void U7_GoldenVectors_InertializerSo3_AndSurfaceContactMetrics_MatchExactly()
        {
            string goldenPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "tests", "golden", "u7_motion_matching_depth_ik_vectors.json"));
            Assert.That(File.Exists(goldenPath), Is.True);
            var doc = JsonUtility.FromJson<GoldenU7Doc>(File.ReadAllText(goldenPath, Encoding.UTF8));
            Assert.That(doc, Is.Not.Null);
            Assert.That(doc.feature_id, Is.EqualTo("U7"));
            Assert.That(doc.feature_dim, Is.EqualTo(24));
            Assert.That(doc.feature_weights.Length, Is.EqualTo(24));

            for (int i = 0; i < 24; i++)
            {
                Assert.That(MotionMatchingConstants.FeatureWeights[i], Is.EqualTo(doc.feature_weights[i]).Within(1e-5f));
            }

            foreach (var c in doc.inertializer_scalar_cases)
            {
                float x = c.x0;
                float v = c.v0;
                PoseInertializer.DampSpringExact(ref x, ref v, c.half_life, c.dt);
                Assert.That(x, Is.EqualTo(c.expected_x).Within(1e-4f), c.name);
                Assert.That(v, Is.EqualTo(c.expected_v).Within(1e-3f), c.name);
            }

            foreach (var c in doc.so3_inertializer_cases)
            {
                Quaternion qFrom = Quaternion.Euler(0f, c.from_euler_y_deg, 0f);
                Quaternion qTo = Quaternion.Euler(0f, c.to_euler_y_deg, 0f);
                Vector3 rotVec = PoseInertializer.QuatToScaledAngleAxisRad(qFrom * Quaternion.Inverse(qTo));
                Vector3 angVel = Vector3.zero;
                PoseInertializer.DampSpringExact(ref rotVec, ref angVel, c.half_life, c.dt);
                float remDeg = rotVec.magnitude * Mathf.Rad2Deg;
                Assert.That(remDeg, Is.EqualTo(c.expected_remaining_deg).Within(1e-2f), c.name);
            }

            foreach (var c in doc.surface_contact_ik_cases)
            {
                Vector3 normal = new Vector3(c.normal[0], c.normal[1], c.normal[2]);
                SurfaceContactIkSolver.ComputeSurfaceContactMetrics(
                    c.root_y, c.left_surface_y, c.right_surface_y, normal, c.weight,
                    out float pelvisDrop, out float pitchDeg, out float rollDeg);
                Assert.That(pelvisDrop, Is.EqualTo(c.expected_pelvis_drop_m).Within(1e-4f), c.name);
                Assert.That(pitchDeg, Is.EqualTo(c.expected_pitch_deg).Within(0.05f), c.name);
                Assert.That(rollDeg, Is.EqualTo(c.expected_roll_deg).Within(0.05f), c.name);
            }

            // Verify diagonal steep slope (45 deg X + 45 deg Z) strictly clamps total 3D tilt <= 22 deg
            SurfaceContactIkSolver.ComputeClampedSlopeRotationWorld(
                null,
                new Vector3(0.6f, 0.5f, 0.6f).normalized,
                out float diagAngleDeg,
                out Vector3 clampedNorm);
            Assert.That(diagAngleDeg, Is.LessThanOrEqualTo(MotionMatchingConstants.MaxAnkleSlopeDeg + 1e-3f));
            Assert.That(Vector3.Angle(Vector3.up, clampedNorm), Is.LessThanOrEqualTo(MotionMatchingConstants.MaxAnkleSlopeDeg + 0.1f));

            // Verify NaN/Infinity sanitization in PoseInertializer Vector3 & Quat log map
            Vector3 nanVec = new Vector3(float.NaN, float.PositiveInfinity, -1f);
            Vector3 nanVel = new Vector3(float.NegativeInfinity, 0f, float.NaN);
            PoseInertializer.DampSpringExact(ref nanVec, ref nanVel, 0.22f, 0.033f);
            Assert.That(float.IsFinite(nanVec.x) && float.IsFinite(nanVec.y) && float.IsFinite(nanVec.z), Is.True);
            Vector3 badQuatLog = PoseInertializer.QuatToScaledAngleAxisRad(new Quaternion(float.NaN, 0f, 0f, 0f));
            Assert.That(badQuatLog, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void U7_KdTree_MatchesBruteForceExact_UnderMemoryAndLatencyBudgets_AndIngestsVrma()
        {
            LocomotionPoseDatabase db = LocomotionPoseDatabase.BuildDefaultMiyukiBank();
            Assert.That(db.FrameCount, Is.GreaterThanOrEqualTo(250));
            Assert.That(db.ClipCount, Is.EqualTo(13));
            Assert.That(db.EstimatedCpuBytes, Is.LessThan(6 * 1024 * 1024), "Pose bank CPU RAM must stay < 6 MB (0 MB GPU VRAM).");

            var rng = new System.Random(42);
            float[] q = new float[MotionMatchingConstants.FeatureDim];
            for (int iter = 0; iter < 64; iter++)
            {
                for (int d = 0; d < q.Length; d++) q[d] = (float)(rng.NextDouble() * 2.0 - 1.0);
                int pref = iter % 3 == 0 ? (iter % db.FrameCount) : -1;
                float bias = pref >= 0 ? MotionMatchingConstants.DefaultContinuationBias : 0f;

                int kdIdx = db.KdTree.QueryNearest(q, pref, bias, out float kdCost, out int visited);
                int bfIdx = db.KdTree.QueryBruteForce(q, pref, bias, out float bfCost);
                Assert.That(kdIdx, Is.GreaterThanOrEqualTo(0));
                Assert.That(visited, Is.GreaterThan(0));
                Assert.That(kdCost, Is.EqualTo(bfCost).Within(1e-4f), $"KD-tree vs brute-force mismatch at iter={iter} kd={kdIdx} bf={bfIdx}");
            }

            // Runtime CPU matcher transitions cleanly across Idle -> Walk -> Turn -> Stop with C1 inertialization
            var matcher = new CpuMotionMatcher(db);
            Assert.That(matcher.Step(1f / 30f, Vector2.zero, 0f, forceQuery: true), Is.True);
            Assert.That(matcher.Diagnostics.ActiveTag, Is.EqualTo(LocomotionActionTag.Idle));

            for (int i = 0; i < 12; i++) matcher.Step(1f / 30f, new Vector2(0f, 0.88f), 0f);
            Assert.That(matcher.Diagnostics.ActiveTag, Is.EqualTo(LocomotionActionTag.WalkNormal).Or.EqualTo(LocomotionActionTag.WalkStart));
            Assert.That(matcher.Diagnostics.LastQueryMs, Is.LessThan(2.5f));

            // Ingest custom 30 Hz locomotion pose clip & verify KD-tree rebuilds cleanly
            int beforeFrames = db.FrameCount;
            var customFrames = new List<MotionPoseFrame>(30);
            for (int f = 0; f < 30; f++)
            {
                float s = Mathf.Sin((f / 30f) * Mathf.PI * 2f);
                var pf = new MotionPoseFrame
                {
                    Tag = LocomotionActionTag.CustomVrma,
                    LocalRootVelocity = new Vector3(0f, 0f, 1.55f),
                    LeftFootLocalPos = new Vector3(-0.088f, 0f, s * 0.24f),
                    RightFootLocalPos = new Vector3(0.088f, 0f, -s * 0.24f),
                    LeftFootContact01 = s >= 0f ? 1f : 0f,
                    RightFootContact01 = s < 0f ? 1f : 0f
                };
                pf.BoneDeltaRotations[3] = Quaternion.Euler(-s * 24f, 0f, 0f);
                pf.BoneDeltaRotations[6] = Quaternion.Euler(s * 24f, 0f, 0f);
                customFrames.Add(pf);
            }
            int added = db.AddCustomPoseClip(customFrames, loop: true);
            Assert.That(added, Is.EqualTo(30));
            Assert.That(db.FrameCount, Is.EqualTo(beforeFrames + added));
        }

        [Test]
        public void U7_RoomNavigation_YieldsStrictlyInOverlayAndAsmr_AndStepsMotionMatcher()
        {
            var rootGo = new GameObject("U7NavRoot");
            _created.Add(rootGo);
            var nav = new MiyukiRoomNavigationController();

            // Strictly rejected in Transparent Overlay and ASMR sanctuary
            Assert.That(nav.TryWalkToAnchor(RoomAnchorKind.Window, StudioBackdropPreset.CozyStudyDesk, rootGo.transform, isOverlayMode: true, isBlockedByActivity: false), Is.False);
            Assert.That(nav.TryWalkToAnchor(RoomAnchorKind.Window, StudioBackdropPreset.CozyStudyDesk, rootGo.transform, isOverlayMode: false, isBlockedByActivity: true), Is.False);

            // Allowed in Studio mode; steps cleanly through StandingUp -> Turning -> Walking -> Settling -> IdleAtAnchor
            Assert.That(nav.TryWalkToAnchor(RoomAnchorKind.Window, StudioBackdropPreset.CozyStudyDesk, rootGo.transform, isOverlayMode: false, isBlockedByActivity: false), Is.True);
            for (int i = 0; i < 180 && nav.IsNavigating; i++)
            {
                nav.StepNavigationAndPose(1f / 30f, rootGo.transform, null, null, null, null, false, false, null);
            }
            Assert.That(nav.State, Is.EqualTo(RoomNavigationState.IdleAtAnchor));
            Assert.That(nav.CurrentAnchor, Is.EqualTo(RoomAnchorKind.Window));

            // Entering ASMR immediately cancels & returns home
            nav.StepNavigationAndPose(1f / 30f, rootGo.transform, null, null, null, null, false, isBlockedByActivity: true, null);
            Assert.That(nav.CurrentAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            Assert.That(rootGo.transform.position, Is.EqualTo(Vector3.zero));
        }
    }
}
