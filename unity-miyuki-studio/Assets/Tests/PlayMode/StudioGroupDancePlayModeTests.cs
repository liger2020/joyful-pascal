using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UniGLTF;
using UniVRM10;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public class StudioGroupDancePlayModeTests
    {
        private sealed class FakePlayingAudioSource : IMiyukiDanceAudioSource
        {
            public bool IsMusicPlaying => true;
            public float EstimatedBpm => 120f;
            public float DanceTempoScale => 1.0f;
            public float BeatPulse01 => 0.75f;
            public float VocalBandEnergy01 => 0.45f;
            public int BeatCount => 1;
            public IReadOnlyList<float> EqBands01 { get; } = new[] { 0.7f, 0.6f, 0.5f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f };
            public float MusicPlaybackTimeSeconds => 0.5f;
            public void EnsureDanceIdolTrackInPlaylist() { }
            public bool SelectDanceIdolTrack(bool autoPlay, float startSeconds) => true;
            public bool PlayExternalDanceAudio(string audioPath, bool loop = true) => true;
            public void SeekMusicSeconds(float seconds) { }
        }

        [UnityTest]
        public IEnumerator GroupDanceDirector_PlayMode_DspClock_RealVrmLoad_MixedPbr_AndVrmaMirror_WorkWithoutErrors()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var urpSetup = Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var camDir = Object.FindAnyObjectByType<MiyukiCameraDirector>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);

            string vrmPath = Path.Combine(Application.dataPath, "Models", "shiba_miyuki.vrm");
            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            Assert.That(File.Exists(vrmPath), Is.True);
            Assert.That(File.Exists(smokeVrmaPath), Is.True);

            var directorGo = new GameObject("PlayModeGroupDanceDirector");
            var director = directorGo.AddComponent<GroupDanceDirector>();
            director.ConfigureReferences(bridge.AvatarContext, new FakePlayingAudioSource(), urpSetup, LoadExternalVrmAsync);

            var slots = new List<GroupDancerSlot>
            {
                new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.AnimeToon },
                new GroupDancerSlot { VrmPath = vrmPath, RenderStyleMode = AvatarRenderStyleMode.SemiRealisticPbr, HeightScale = 1.05f },
                new GroupDancerSlot { RenderStyleMode = AvatarRenderStyleMode.AnimeToon, OutfitId = MiyukiOutfitId.CrystalIdol }
            };

            Task<bool> startTask = director.StartGroupDanceAsync(new GroupDanceLaunchOptions
            {
                SquadCount = 3,
                Formation = GroupFormationPreset.Triangle,
                SyncPattern = GroupSyncPattern.Mirror,
                CameraMode = GroupCameraMode.AutoSoloistCuts,
                StageMode = DanceStageMode.CrystalHoloStage,
                RoutineId = smokeVrmaPath,
                BpmOverride = 120f
            }, slots);

            float deadline = Time.realtimeSinceStartup + 20f;
            while (!startTask.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(startTask.IsCompleted && startTask.Result, Is.True, "StartGroupDanceAsync must succeed in PlayMode.");

            try
            {
                Assert.That(director.ActiveDancerCount, Is.EqualTo(3));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);

                // External VRM slot must have stripped RuntimeGltfInstance while keeping its meshes alive
                GroupDancerActor extActor = director.Slots[1].Actor;
                Assert.That(extActor, Is.Not.Null);
                Assert.That(extActor.GetComponent<RuntimeGltfInstance>(), Is.Null);
                SkinnedMeshRenderer[] extMeshes = extActor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(extMeshes.Length, Is.GreaterThan(0));
                Assert.That(extMeshes[0].sharedMesh, Is.Not.Null, "External VRM mesh must NOT be destroyed when RuntimeGltfInstance is stripped.");

                // Let LateUpdate run across at least one real WASAPI DSP buffer (~21.3ms) + Vrm10Instance SpringBones
                float startMaster = director.MasterElapsedSeconds;
                yield return new WaitForSecondsRealtime(0.08f);
                for (int f = 0; f < 6; f++) yield return null;
                Assert.That(director.MasterElapsedSeconds, Is.GreaterThan(startMaster), "DSP master clock must advance in PlayMode LateUpdate.");

                // Slot 0 contact shadow must stay active when dancing
                Assert.That(bridge.AvatarContext.ContactShadow, Is.Not.Null);
                Assert.That(bridge.AvatarContext.ContactShadow.AreShadowsVisible, Is.True);
            }
            finally
            {
                director.StopGroupDance();
                Object.Destroy(directorGo);
            }
        }

        private static async Task<GameObject> LoadExternalVrmAsync(string path, CancellationToken ct)
        {
            Vrm10Instance vrm = await Vrm10.LoadPathAsync(
                path,
                canLoadVrm0X: true,
                controlRigGenerationOption: ControlRigGenerationOption.None,
                showMeshes: true,
                ct: ct);
            return vrm != null ? vrm.gameObject : null;
        }
    }
}
