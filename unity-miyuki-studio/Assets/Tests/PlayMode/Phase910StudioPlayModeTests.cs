using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public class Phase910StudioPlayModeTests
    {
        [UnityTest]
        public IEnumerator StudioScene_44kHzMixerBinauralFilterAndCoupledJawCheekVisemes_WorkInPlayMode()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            Assert.That(AudioSettings.outputSampleRate, Is.EqualTo(44100),
                "Studio AudioSettings.outputSampleRate must be 44,100 Hz.");

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null, "SampleScene must contain MiyukiUnityBridge.");

            var voiceGo = new GameObject("StudioBinauralVoiceEmitter");
            var src = voiceGo.AddComponent<AudioSource>();
            var binaural = voiceGo.AddComponent<MiyukiBinauralAsmrFilter>();
            binaural.FilterEnabled = true;

            AudioClip whisper = Resources.Load<AudioClip>("Audio/Voice/en/asmr_whisper_breath");
            Assert.That(whisper, Is.Not.Null);
            Assert.That(whisper.frequency, Is.EqualTo(44100));

            src.clip = whisper;
            src.Play();

            bridge.SetSpeaking(true);
            bridge.SetViseme("aa", 0.95f);
            yield return null;
            yield return null;
            yield return null;

            Assert.That(bridge.CurrentCoupledJawOpenWeight, Is.GreaterThan(0.08f),
                "Studio MiyukiUnityBridge should drive coupled jaw open micro-motion on open vowels.");

            bridge.SetViseme("ee", 0.95f);
            yield return null;
            yield return null;
            yield return null;

            Assert.That(bridge.CurrentCoupledCheekSmileWeight, Is.GreaterThan(0.05f),
                "Studio MiyukiUnityBridge should drive coupled cheek-smile micro-motion on spread vowels.");

            bridge.SetSpeaking(false);
            src.Stop();
            UnityEngine.Object.Destroy(voiceGo);
        }
    }
}
