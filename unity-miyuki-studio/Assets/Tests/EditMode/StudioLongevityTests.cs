using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Studio.Tests.EditMode
{
    /// <summary>
    /// Verifies shared-core F8 Longevity hooks (GaussianSplatRenderer density/hibernation,
    /// SpringBone tick governor clamping) and Studio's 11 protected Baseline* URP constants.
    /// </summary>
    public class StudioLongevityTests
    {
        [Test]
        public void GaussianSplatRenderer_DensityScaleAndHibernationPause_ClampSafely()
        {
            var go = new GameObject("StudioF8SplatTest");
            try
            {
                var renderer = go.AddComponent<GaussianSplatRenderer>();
                var splats = new SplatGpuData[100];
                for (int i = 0; i < splats.Length; i++)
                {
                    splats[i] = new SplatGpuData
                    {
                        Position = new Vector3(i * 0.05f, 1f, -2f),
                        Opacity = 0.8f,
                        Scale = Vector3.one * 0.05f,
                        Rotation = new Vector4(0f, 0f, 0f, 1f),
                        Color = new Vector4(0.8f, 0.85f, 0.95f, 0.8f)
                    };
                }
                var asset = new GaussianSplatAsset
                {
                    Splats = splats,
                    Bounds = new Bounds(Vector3.zero, Vector3.one * 6f)
                };
                Assert.That(renderer.LoadSplats(asset), Is.True);
                Assert.That(renderer.EffectiveSplatCount, Is.EqualTo(100));

                renderer.SetDensityScale(0.45f);
                Assert.That(renderer.DensityScale, Is.EqualTo(0.45f).Within(0.001f));
                Assert.That(renderer.EffectiveSplatCount, Is.EqualTo(45));

                // Critic Fix #8: CPU fallback sort operates strictly on EffectiveSplatCount [0..44] and re-sorts on density change
                var camGo = new GameObject("StudioF8Cam");
                try
                {
                    Camera cam = camGo.AddComponent<Camera>();
                    cam.transform.position = new Vector3(0f, 1f, 0f);
                    cam.transform.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                    Assert.That(renderer.SortIfCameraMoved(cam), Is.True);
                    uint[] sorted = new uint[100];
                    Assert.That(renderer.TryCopySortIndices(sorted), Is.True);
                    for (int i = 0; i < 45; i++)
                    {
                        Assert.That(sorted[i], Is.LessThan(45u));
                    }
                    // Density change must invalidate sort cache so same camera triggers re-sort
                    renderer.SetDensityScale(0.25f);
                    Assert.That(renderer.SortIfCameraMoved(cam), Is.True);
                }
                finally
                {
                    Object.DestroyImmediate(camGo);
                }

                renderer.SetDensityScale(0.01f); // clamps to 0.25f floor
                Assert.That(renderer.DensityScale, Is.EqualTo(0.25f).Within(0.001f));
                Assert.That(renderer.EffectiveSplatCount, Is.EqualTo(25));

                renderer.SetDensityScale(float.NaN);
                Assert.That(renderer.DensityScale, Is.EqualTo(1.0f).Within(0.001f));

                renderer.SetPausedForHibernation(true);
                Assert.That(renderer.PausedForHibernation, Is.True);
                Assert.That(renderer.EffectiveSplatCount, Is.EqualTo(0));

                renderer.SetPausedForHibernation(false);
                Assert.That(renderer.EffectiveSplatCount, Is.EqualTo(100));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PoseCompositor_SpringBoneTickInterval_ClampsToSafeRange()
        {
            var compositor = new MiyukiAvatarPoseCompositor();
            Assert.That(compositor.SpringBoneTickInterval, Is.EqualTo(1));
            compositor.SetSpringBoneTickInterval(2);
            Assert.That(compositor.SpringBoneTickInterval, Is.EqualTo(2));
            compositor.SetSpringBoneTickInterval(99);
            Assert.That(compositor.SpringBoneTickInterval, Is.EqualTo(4));
            compositor.SetSpringBoneTickInterval(-5);
            Assert.That(compositor.SpringBoneTickInterval, Is.EqualTo(1));
        }

        [Test]
        public void StudioUrpSetup_All11BaselineConstants_RemainIntactAfterF8()
        {
            string urpPath = Path.Combine(Application.dataPath, "Scripts", "MiyukiUrpSetup.cs");
            Assert.That(File.Exists(urpPath), Is.True);
            string text = File.ReadAllText(urpPath);
            var expected = new[]
            {
                "BaselineTonemappingMode", "BaselineBloomThreshold", "BaselineBloomIntensity",
                "BaselineBloomScatter", "BaselineVignetteIntensity", "BaselineDofMode",
                "BaselineDofGaussianStart", "BaselineDofGaussianEnd", "BaselineKeyIntensity",
                "BaselineFillIntensity", "BaselineRimIntensity"
            };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(
                    Regex.IsMatch(text, $@"\bconst\b.*\b{Regex.Escape(expected[i])}\b"),
                    Is.True,
                    $"Protected Studio URP constant missing: {expected[i]}");
            }
        }
    }
}
