using System;
using System.Collections.Generic;
using System.Globalization;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Feature #9 (U9) — On-Device Neural Singing Voice Synthesis 2.0, Sequential Squad Harmony
    /// (1..3 voices rendered sequentially for 0 MB offline / bounded 0.55 GB Slot-3 loopback VRAM),
    /// ARKit-52 vibrato/breath/high-note articulation coupling, RAM-only Live Vocal Duet Coach,
    /// and fail-closed unauthorized voice-cloning guardrails.
    /// Zero Unity MonoBehaviour dependencies; 1:1 mirrored in Android SingingV2Engine.kt and
    /// verified against tests/golden/u9_svs2_harmony_vectors.json.
    /// </summary>
    public enum SingingHarmonyMode
    {
        Solo1 = 1,
        Duo2 = 2,
        Trio3 = 3
    }

    public enum SingingHarmonyInterval
    {
        Third = 0,
        Fifth = 1,
        Octave = 2
    }

    public enum SingingTimbrePreset
    {
        Natural = 0,
        IdolBright = 1,
        WarmBallad = 2
    }

    public enum SingingVoicePartRole
    {
        LeadSoprano = 0,
        HarmonyMezzo = 1,
        HarmonyHigh = 2
    }

    /// <summary>
    /// Persisted SVS 2.0 user preferences ONLY. Strictly zero microphone PCM, recordings,
    /// or arbitrary third-party voice-cloning audio paths are ever persisted.
    /// </summary>
    [Serializable]
    public sealed class SingingV2Preferences
    {
        public int schemaVersion = 1;
        public int harmonyVoices = 1;
        public string harmonyInterval = SingingV2Solver.IntervalThird;
        public string timbrePreset = SingingV2Solver.TimbreNatural;
        public float vibratoDepthCents = 24f;
        public float breathiness01 = 0.25f;
        public bool duetCoachOptIn = false;
        public string duetHarmonyTarget = SingingV2Solver.IntervalThird;
        public string loopbackSvsUrl = string.Empty;
        public string voiceProfileId = SingingVoiceProfileGuard.ProfileMiyukiSoprano;
        public long updatedAtUtcMs = 0L;

        public SingingV2Preferences Clone()
        {
            return new SingingV2Preferences
            {
                schemaVersion = schemaVersion,
                harmonyVoices = harmonyVoices,
                harmonyInterval = harmonyInterval,
                timbrePreset = timbrePreset,
                vibratoDepthCents = vibratoDepthCents,
                breathiness01 = breathiness01,
                duetCoachOptIn = duetCoachOptIn,
                duetHarmonyTarget = duetHarmonyTarget,
                loopbackSvsUrl = loopbackSvsUrl,
                voiceProfileId = voiceProfileId,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }

        public void Sanitize()
        {
            schemaVersion = 1;
            harmonyVoices = Math.Clamp(harmonyVoices, 1, 3);
            harmonyInterval = SingingV2Solver.ToIntervalString(SingingV2Solver.ParseInterval(harmonyInterval));
            timbrePreset = SingingV2Solver.ToTimbreString(SingingV2Solver.ParseTimbre(timbrePreset));
            if (float.IsNaN(vibratoDepthCents) || float.IsInfinity(vibratoDepthCents))
                vibratoDepthCents = 24f;
            vibratoDepthCents = Math.Clamp(vibratoDepthCents, 0f, 45f);
            if (float.IsNaN(breathiness01) || float.IsInfinity(breathiness01))
                breathiness01 = 0.25f;
            breathiness01 = Math.Clamp(breathiness01, 0f, 0.75f);
            SingingHarmonyInterval duetInt = SingingV2Solver.ParseInterval(duetHarmonyTarget);
            if (duetInt == SingingHarmonyInterval.Octave) duetInt = SingingHarmonyInterval.Third;
            duetHarmonyTarget = SingingV2Solver.ToIntervalString(duetInt);
            loopbackSvsUrl = SingingV2Solver.SanitizeLoopbackUrl(loopbackSvsUrl);
            voiceProfileId = SingingVoiceProfileGuard.NormalizeAuthorizedProfile(voiceProfileId);
            if (updatedAtUtcMs < 0L) updatedAtUtcMs = 0L;
        }
    }

    public readonly struct SingingScoreNoteInput
    {
        public readonly float StartSeconds;
        public readonly float DurationSeconds;
        public readonly int MidiNote;
        public readonly string Vowel;
        public readonly string Syllable;
        public readonly float Velocity01;

        public SingingScoreNoteInput(
            float startSeconds,
            float durationSeconds,
            int midiNote,
            string vowel,
            string syllable = "",
            float velocity01 = 0.86f)
        {
            StartSeconds = float.IsFinite(startSeconds) ? Math.Max(0f, startSeconds) : 0f;
            DurationSeconds = float.IsFinite(durationSeconds) ? Math.Max(0.05f, durationSeconds) : 0.25f;
            MidiNote = Math.Clamp(midiNote, 48, 88);
            Vowel = SingingV2Solver.NormalizeVowel(vowel);
            Syllable = syllable ?? string.Empty;
            Velocity01 = float.IsFinite(velocity01) ? Math.Clamp(velocity01, 0.1f, 1f) : 0.86f;
        }
    }

    public readonly struct SingingCompiledSlice
    {
        public readonly float StartSeconds;
        public readonly float EndSeconds;
        public readonly int MidiNote;
        public readonly int PrevMidiNote;
        public readonly bool IsLegatoFromPrev;
        public readonly ArticulationPhonemeClass PhonemeClass;
        public readonly string VowelToken;
        public readonly string ConsonantToken;
        public readonly string NextVowelToken;
        public readonly float Weight01;
        public readonly bool IsBreathInhale;
        public readonly bool IsConsonantOnset;
        public readonly float NoteStartSeconds;
        public readonly float NoteDurationSeconds;

        public SingingCompiledSlice(
            float startSeconds,
            float endSeconds,
            int midiNote,
            int prevMidiNote,
            bool isLegatoFromPrev,
            ArticulationPhonemeClass phonemeClass,
            string vowelToken,
            string consonantToken,
            string nextVowelToken,
            float weight01,
            bool isBreathInhale,
            bool isConsonantOnset,
            float noteStartSeconds,
            float noteDurationSeconds)
        {
            StartSeconds = startSeconds;
            EndSeconds = endSeconds;
            MidiNote = midiNote;
            PrevMidiNote = prevMidiNote;
            IsLegatoFromPrev = isLegatoFromPrev;
            PhonemeClass = phonemeClass;
            VowelToken = vowelToken ?? string.Empty;
            ConsonantToken = consonantToken ?? string.Empty;
            NextVowelToken = nextVowelToken ?? string.Empty;
            Weight01 = weight01;
            IsBreathInhale = isBreathInhale;
            IsConsonantOnset = isConsonantOnset;
            NoteStartSeconds = noteStartSeconds;
            NoteDurationSeconds = noteDurationSeconds;
        }
    }

    public readonly struct SingingVoicePartSpec
    {
        public readonly SingingVoicePartRole Role;
        public readonly string VoiceProfileId;
        public readonly float FormantScale;
        public readonly float Gain;
        public readonly float Pan;
        public readonly float VibratoRateHz;
        public readonly float VibratoPhaseRad;

        public SingingVoicePartSpec(
            SingingVoicePartRole role,
            string voiceProfileId,
            float formantScale,
            float gain,
            float pan,
            float vibratoRateHz,
            float vibratoPhaseRad)
        {
            Role = role;
            VoiceProfileId = voiceProfileId;
            FormantScale = formantScale;
            Gain = gain;
            Pan = pan;
            VibratoRateHz = vibratoRateHz;
            VibratoPhaseRad = vibratoPhaseRad;
        }
    }

    public sealed class SingingV2SynthesisOutput
    {
        public bool Success;
        public float[] Samples = Array.Empty<float>();
        public int SampleRate = 24000;
        public int Channels = 1;
        public float TotalDurationSeconds;
        public int SequentialVoicesRendered;
        public float LeftRms;
        public float RightRms;
        public float PeakAmplitude;
        public List<SingingCompiledSlice> CompiledSlices = new List<SingingCompiledSlice>();
        public string Detail = string.Empty;
    }

    public sealed class VocalDuetCoachFeedback
    {
        public bool IsActive;
        public bool HasVoicedSignal;
        public bool SuppressedByAsmr;
        public float DetectedHz;
        public float TargetMelodyHz;
        public int TargetMelodyMidi;
        public float CentsError;
        public float OctaveFoldedCentsError;
        public float Accuracy01;
        public int HarmonyTargetMidi;
        public string HarmonyTargetNoteName = string.Empty;
        public string DetectedNoteName = string.Empty;
        public string CoachingCue = string.Empty;
    }

    /// <summary>
    /// Fail-closed guardrail preventing unauthorized third-party voice cloning in SVS 2.0 requests.
    /// Allows only built-in authorized character vocal profiles and blocks arbitrary reference audio paths/blobs.
    /// </summary>
    public static class SingingVoiceProfileGuard
    {
        public const string ProfileMiyukiSoprano = "miyuki_soprano";
        public const string ProfileMiyukiBallad = "miyuki_ballad";
        public const string ProfileSquadMezzo = "squad_mezzo";
        public const string ProfileSquadAlto = "squad_alto";
        public const string ProfileSquadHigh = "squad_high";

        private static readonly HashSet<string> AuthorizedProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ProfileMiyukiSoprano,
            ProfileMiyukiBallad,
            ProfileSquadMezzo,
            ProfileSquadAlto,
            ProfileSquadHigh
        };

        private static readonly string[] ForbiddenKeyFragments =
        {
            "reference",
            "clone",
            "speaker_wav",
            "prompt_audio",
            "ref_audio",
            "voice_sample",
            "target_audio",
            "audio_b64",
            "speaker_embedding",
            "timbre_transfer"
        };

        private static readonly string[] ForbiddenAudioExtensions =
        {
            ".wav", ".mp3", ".flac", ".ogg", ".m4a", ".opus", ".aac", ".wma", "data:audio/"
        };

        public static bool IsAuthorizedProfile(string profileId)
        {
            return !string.IsNullOrWhiteSpace(profileId) && AuthorizedProfiles.Contains(profileId.Trim());
        }

        public static string NormalizeAuthorizedProfile(string rawProfileId)
        {
            if (string.IsNullOrWhiteSpace(rawProfileId)) return ProfileMiyukiSoprano;
            string clean = rawProfileId.Trim().ToLowerInvariant();
            return AuthorizedProfiles.Contains(clean) ? clean : ProfileMiyukiSoprano;
        }

        public static bool ValidateLoopbackEndpointUrl(string url, out string rejectionReason)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                rejectionReason = string.Empty;
                return true;
            }
            string sanitized = SingingV2Solver.SanitizeLoopbackUrl(url);
            if (string.IsNullOrEmpty(sanitized))
            {
                rejectionReason = "Loopback URL rejected: only plain http://127.0.0.1, localhost, or [::1] without query/fragment/credentials is allowed.";
                return false;
            }
            string lower = sanitized.ToLowerInvariant();
            for (int i = 0; i < ForbiddenKeyFragments.Length; i++)
            {
                if (lower.Contains(ForbiddenKeyFragments[i], StringComparison.Ordinal))
                {
                    rejectionReason = "Voice-cloning token rejected in loopback endpoint path.";
                    return false;
                }
            }
            for (int i = 0; i < ForbiddenAudioExtensions.Length; i++)
            {
                if (lower.Contains(ForbiddenAudioExtensions[i], StringComparison.Ordinal))
                {
                    rejectionReason = "Audio file extension rejected in loopback endpoint path.";
                    return false;
                }
            }
            rejectionReason = string.Empty;
            return true;
        }

        public static bool ValidateSynthesisRequest(
            string voiceProfileId,
            string referenceAudioPath,
            IReadOnlyDictionary<string, string> extraFields,
            out string rejectionReason)
        {
            if (!IsAuthorizedProfile(voiceProfileId))
            {
                rejectionReason = "Unauthorized vocal profile rejected; only built-in character profiles are permitted.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(referenceAudioPath))
            {
                rejectionReason = "Reference-audio voice cloning is disabled by safety policy.";
                return false;
            }

            if (extraFields != null)
            {
                foreach (var kvp in extraFields)
                {
                    string key = (kvp.Key ?? string.Empty).Trim().ToLowerInvariant();
                    string val = (kvp.Value ?? string.Empty).Trim().ToLowerInvariant();

                    for (int i = 0; i < ForbiddenKeyFragments.Length; i++)
                    {
                        if (key.Contains(ForbiddenKeyFragments[i], StringComparison.Ordinal))
                        {
                            rejectionReason = $"Disallowed voice-cloning parameter '{kvp.Key}' rejected.";
                            return false;
                        }
                    }

                    if (val.Contains("..", StringComparison.Ordinal))
                    {
                        rejectionReason = "Path traversal token rejected in SVS request.";
                        return false;
                    }

                    for (int i = 0; i < ForbiddenAudioExtensions.Length; i++)
                    {
                        if (val.Contains(ForbiddenAudioExtensions[i], StringComparison.Ordinal))
                        {
                            rejectionReason = "External audio file/blob reference rejected; unauthorized voice cloning blocked.";
                            return false;
                        }
                    }
                }
            }

            rejectionReason = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Compiles EN/JA singing notes into timed pre-phrase BreathInhale, consonant onset, and sustained vowel slices
    /// using <see cref="SpeechPhonemeCoarticulator"/> without breaking legacy note arrays.
    /// </summary>
    public static class SingingScoreCompiler
    {
        public const float BreathGapThresholdSec = 0.22f;
        public const float MinBreathDurationSec = 0.12f;
        public const float MaxBreathDurationSec = 0.18f;
        public const float LegatoGapThresholdSec = 0.14f;

        public static List<SingingCompiledSlice> CompileScore(
            IReadOnlyList<SingingScoreNoteInput> notes,
            float tempoScale = 1.0f)
        {
            var result = new List<SingingCompiledSlice>();
            if (notes == null || notes.Count == 0) return result;

            float safeTempo = float.IsFinite(tempoScale) ? Math.Clamp(tempoScale, 0.50f, 1.50f) : 1.0f;
            float invTempo = 1.0f / safeTempo;
            var cueScratch = new List<CoarticulationCue>(16);

            float prevEnd = -1.0f;
            int prevMidi = notes[0].MidiNote;

            for (int i = 0; i < notes.Count; i++)
            {
                SingingScoreNoteInput n = notes[i];
                float start = n.StartSeconds * invTempo;
                float dur = Math.Max(0.06f, n.DurationSeconds * invTempo);
                float end = start + dur;
                string nextVowel = (i + 1 < notes.Count) ? SingingV2Solver.NormalizeVowel(notes[i + 1].Vowel) : string.Empty;

                // Insert natural pre-phrase breath inhale before phrase openings separated by >= 220 ms silence
                if (prevEnd >= 0f)
                {
                    float gap = start - prevEnd;
                    if (gap >= BreathGapThresholdSec)
                    {
                        float breathDur = Math.Clamp(gap * 0.45f, MinBreathDurationSec, MaxBreathDurationSec);
                        float breathStart = Math.Max(prevEnd + 0.02f, start - breathDur - 0.015f);
                        float breathEnd = Math.Min(start - 0.01f, breathStart + breathDur);
                        if (breathEnd - breathStart >= 0.08f)
                        {
                            result.Add(new SingingCompiledSlice(
                                breathStart,
                                breathEnd,
                                n.MidiNote,
                                prevMidi,
                                isLegatoFromPrev: false,
                                ArticulationPhonemeClass.BreathInhale,
                                vowelToken: string.Empty,
                                consonantToken: "breath",
                                nextVowelToken: n.Vowel,
                                weight01: 0.46f,
                                isBreathInhale: true,
                                isConsonantOnset: false,
                                noteStartSeconds: start,
                                noteDurationSeconds: dur));
                        }
                    }
                }

                bool isLegato = prevEnd >= 0f && (start - prevEnd) <= (LegatoGapThresholdSec * invTempo) && (start - prevEnd) >= -0.02f;

                // Detect leading consonant onset from syllable via U8 EN/JA co-articulator
                ArticulationPhonemeClass onsetConsonant = ArticulationPhonemeClass.Silence;
                if (!string.IsNullOrWhiteSpace(n.Syllable))
                {
                    SpeechPhonemeCoarticulator.ExtractTextCoarticulationSequence(n.Syllable, cueScratch);
                    if (cueScratch.Count > 0 && !SpeechPhonemeCoarticulator.IsVowelClass(cueScratch[0].Class) &&
                        cueScratch[0].Class != ArticulationPhonemeClass.Silence &&
                        cueScratch[0].Class != ArticulationPhonemeClass.BreathInhale)
                    {
                        onsetConsonant = cueScratch[0].Class;
                    }
                }

                float vowelStart = start;
                if (onsetConsonant != ArticulationPhonemeClass.Silence && dur >= 0.14f)
                {
                    float consDur = Math.Clamp(dur * 0.16f, 0.038f, 0.065f);
                    consDur = Math.Min(consDur, dur * 0.28f);
                    float consEnd = start + consDur;
                    result.Add(new SingingCompiledSlice(
                        start,
                        consEnd,
                        n.MidiNote,
                        prevMidi,
                        isLegatoFromPrev: isLegato,
                        onsetConsonant,
                        vowelToken: string.Empty,
                        consonantToken: MapConsonantClassToToken(onsetConsonant),
                        nextVowelToken: n.Vowel,
                        weight01: Math.Clamp(n.Velocity01 * 0.90f, 0.40f, 0.95f),
                        isBreathInhale: false,
                        isConsonantOnset: true,
                        noteStartSeconds: start,
                        noteDurationSeconds: dur));
                    vowelStart = consEnd;
                }

                ArticulationPhonemeClass vowelCls = SpeechPhonemeCoarticulator.MapVisemeToken(n.Vowel);
                if (vowelCls == ArticulationPhonemeClass.Silence) vowelCls = ArticulationPhonemeClass.VowelAa;

                result.Add(new SingingCompiledSlice(
                    vowelStart,
                    end,
                    n.MidiNote,
                    prevMidi,
                    isLegatoFromPrev: isLegato,
                    vowelCls,
                    vowelToken: n.Vowel,
                    consonantToken: string.Empty,
                    nextVowelToken: nextVowel,
                    weight01: n.Velocity01,
                    isBreathInhale: false,
                    isConsonantOnset: false,
                    noteStartSeconds: start,
                    noteDurationSeconds: dur));

                prevEnd = end;
                prevMidi = n.MidiNote;
            }

            return result;
        }

        public static string MapConsonantClassToToken(ArticulationPhonemeClass cls)
        {
            return cls switch
            {
                ArticulationPhonemeClass.Bilabial => "p",
                ArticulationPhonemeClass.Labiodental => "f",
                ArticulationPhonemeClass.Sibilant => "s",
                ArticulationPhonemeClass.DentalAlveolar => "t",
                ArticulationPhonemeClass.Velar => "k",
                ArticulationPhonemeClass.NasalMora => "nn",
                _ => string.Empty
            };
        }
    }

    /// <summary>
    /// Pure deterministic solver for diatonic Squad Harmony MIDI intervals, vocal part pan/formant layouts,
    /// legato portamento + onset scoop + delayed vibrato F0 contours, and loopback URL sanitization.
    /// </summary>
    public static class SingingV2Solver
    {
        public const string IntervalThird = "third";
        public const string IntervalFifth = "fifth";
        public const string IntervalOctave = "octave";

        public const string TimbreNatural = "natural";
        public const string TimbreIdolBright = "idol_bright";
        public const string TimbreWarmBallad = "warm_ballad";

        public const float PortamentoDurationSec = 0.038f;
        public const float OnsetScoopCents = -30f;
        public const float OnsetScoopTauSec = 0.022f;
        public const float VibratoDelaySec = 0.11f;
        public const float VibratoRampSec = 0.22f;
        public const float MaxSynthesisDurationSec = 600f;
        private const float Ln2 = 0.6931471805599453f;

        // Diatonic C-major 3rd offsets indexed by pitch class (0=C .. 11=B)
        private static readonly int[] DiatonicUpperThirdSemitones = { 4, 3, 3, 4, 3, 4, 3, 4, 4, 3, 4, 3 };
        private static readonly int[] DiatonicLowerThirdSemitones = { -3, -3, -3, -4, -4, -3, -3, -3, -4, -4, -3, -4 };
        private static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

        public static SingingHarmonyMode ParseHarmonyMode(int voices)
        {
            return voices switch
            {
                >= 3 => SingingHarmonyMode.Trio3,
                2 => SingingHarmonyMode.Duo2,
                _ => SingingHarmonyMode.Solo1
            };
        }

        public static SingingHarmonyInterval ParseInterval(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return SingingHarmonyInterval.Third;
            return raw.Trim().ToLowerInvariant() switch
            {
                "fifth" or "5th" or "5" => SingingHarmonyInterval.Fifth,
                "octave" or "oct" or "8th" or "8" => SingingHarmonyInterval.Octave,
                _ => SingingHarmonyInterval.Third
            };
        }

        public static string ToIntervalString(SingingHarmonyInterval interval)
        {
            return interval switch
            {
                SingingHarmonyInterval.Fifth => IntervalFifth,
                SingingHarmonyInterval.Octave => IntervalOctave,
                _ => IntervalThird
            };
        }

        public static SingingTimbrePreset ParseTimbre(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return SingingTimbrePreset.Natural;
            return raw.Trim().ToLowerInvariant() switch
            {
                "idol_bright" or "idol" or "bright" => SingingTimbrePreset.IdolBright,
                "warm_ballad" or "ballad" or "warm" => SingingTimbrePreset.WarmBallad,
                _ => SingingTimbrePreset.Natural
            };
        }

        public static string ToTimbreString(SingingTimbrePreset timbre)
        {
            return timbre switch
            {
                SingingTimbrePreset.IdolBright => TimbreIdolBright,
                SingingTimbrePreset.WarmBallad => TimbreWarmBallad,
                _ => TimbreNatural
            };
        }

        public static string NormalizeVowel(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "aa";
            return raw.Trim().ToLowerInvariant() switch
            {
                "ih" or "i" => "ih",
                "ou" or "u" => "ou",
                "ee" or "e" => "ee",
                "oh" or "o" => "oh",
                _ => "aa"
            };
        }

        public static float MidiToHz(float midiNote)
        {
            return 440f * MathF.Pow(2f, (midiNote - 69f) / 12f);
        }

        public static float HzToMidiFloat(float hz)
        {
            if (!float.IsFinite(hz) || hz <= 1f) return 0f;
            return 69f + 12f * (MathF.Log(hz / 440f) / Ln2);
        }

        public static float ResolveLeadVibratoRateHz(SingingTimbrePreset timbre)
        {
            return timbre switch
            {
                SingingTimbrePreset.IdolBright => 5.8f,
                SingingTimbrePreset.WarmBallad => 5.1f,
                _ => 5.4f
            };
        }

        public static string FormatMidiNoteName(int midiNote)
        {
            int clamped = Math.Clamp(midiNote, 24, 108);
            int pc = ((clamped % 12) + 12) % 12;
            int octave = (clamped / 12) - 1;
            return NoteNames[pc] + octave.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Computes a musically consonant diatonic harmony MIDI note clamped to singing range [48, 88].
        /// </summary>
        public static int ComputeHarmonyMidiNote(
            int leadMidi,
            SingingHarmonyInterval interval,
            SingingVoicePartRole role)
        {
            int clampedLead = Math.Clamp(leadMidi, 48, 88);
            if (role == SingingVoicePartRole.LeadSoprano) return clampedLead;

            int pc = ((clampedLead % 12) + 12) % 12;
            int semitoneShift;
            if (role == SingingVoicePartRole.HarmonyMezzo)
            {
                semitoneShift = interval switch
                {
                    SingingHarmonyInterval.Fifth => -7,
                    SingingHarmonyInterval.Octave => -12,
                    _ => DiatonicLowerThirdSemitones[pc]
                };
            }
            else
            {
                semitoneShift = interval switch
                {
                    SingingHarmonyInterval.Fifth => 7,
                    SingingHarmonyInterval.Octave => 12,
                    _ => DiatonicUpperThirdSemitones[pc]
                };
            }

            return Math.Clamp(clampedLead + semitoneShift, 48, 88);
        }

        /// <summary>
        /// Builds the deterministic 1..3-voice Squad Harmony part layout with distinct formant scaling,
        /// non-comb-filtering vibrato phase offsets, and stereo panning.
        /// </summary>
        public static SingingVoicePartSpec[] BuildVoicePartLayout(
            SingingHarmonyMode mode,
            SingingTimbrePreset timbre,
            string leadProfileId = SingingVoiceProfileGuard.ProfileMiyukiSoprano)
        {
            string safeLead = SingingVoiceProfileGuard.NormalizeAuthorizedProfile(leadProfileId);
            float baseFormant = timbre switch
            {
                SingingTimbrePreset.IdolBright => 1.04f,
                SingingTimbrePreset.WarmBallad => 0.96f,
                _ => 1.00f
            };
            float baseVibRate = ResolveLeadVibratoRateHz(timbre);

            if (mode == SingingHarmonyMode.Solo1)
            {
                return new[]
                {
                    new SingingVoicePartSpec(
                        SingingVoicePartRole.LeadSoprano, safeLead,
                        baseFormant, 1.00f, 0.0f, baseVibRate, 0.0f)
                };
            }

            if (mode == SingingHarmonyMode.Duo2)
            {
                return new[]
                {
                    new SingingVoicePartSpec(
                        SingingVoicePartRole.LeadSoprano, safeLead,
                        baseFormant, 0.96f, -0.25f, baseVibRate, 0.0f),
                    new SingingVoicePartSpec(
                        SingingVoicePartRole.HarmonyMezzo, SingingVoiceProfileGuard.ProfileSquadMezzo,
                        Math.Clamp(baseFormant * 0.91f, 0.88f, 1.08f), 0.62f, 0.25f, baseVibRate + 0.35f, 2.0943951f)
                };
            }

            return new[]
            {
                new SingingVoicePartSpec(
                    SingingVoicePartRole.LeadSoprano, safeLead,
                    baseFormant, 0.94f, 0.0f, baseVibRate, 0.0f),
                new SingingVoicePartSpec(
                    SingingVoicePartRole.HarmonyMezzo, SingingVoiceProfileGuard.ProfileSquadMezzo,
                    Math.Clamp(baseFormant * 0.91f, 0.88f, 1.08f), 0.58f, -0.45f, baseVibRate + 0.30f, 2.0943951f),
                new SingingVoicePartSpec(
                    SingingVoicePartRole.HarmonyHigh, SingingVoiceProfileGuard.ProfileSquadHigh,
                    Math.Clamp(baseFormant * 1.06f, 0.88f, 1.08f), 0.46f, 0.45f, baseVibRate - 0.25f, 4.1887902f)
            };
        }

        /// <summary>
        /// Evaluates instantaneous F0 (Hz) and signed vibrato oscillation at <paramref name="localTimeSec"/>
        /// inside a sung note, including legato portamento glide, non-legato onset scoop, and delayed vibrato.
        /// </summary>
        public static float EvaluateInstantaneousPitchHz(
            int targetMidi,
            int prevMidi,
            bool isLegatoFromPrev,
            float localTimeSec,
            float vibratoDepthCents,
            float vibratoRateHz,
            float vibratoPhaseRad,
            out float vibratoSignalSigned,
            out float vibratoEnvelope01)
        {
            float t = float.IsFinite(localTimeSec) ? Math.Max(0f, localTimeSec) : 0f;
            float safePhase = float.IsFinite(vibratoPhaseRad) ? vibratoPhaseRad : 0f;
            float targetF0 = MidiToHz(Math.Clamp(targetMidi, 48, 88));
            float baseF0;

            if (isLegatoFromPrev && prevMidi != targetMidi)
            {
                float startF0 = MidiToHz(Math.Clamp(prevMidi, 48, 88));
                float u = Math.Clamp(t / PortamentoDurationSec, 0f, 1f);
                float smooth = u * u * (3f - 2f * u);
                baseF0 = startF0 + (targetF0 - startF0) * smooth;
            }
            else
            {
                float scoopCents = OnsetScoopCents * MathF.Exp(-t / OnsetScoopTauSec);
                baseF0 = targetF0 * MathF.Pow(2f, scoopCents / 1200f);
            }

            float safeDepth = float.IsFinite(vibratoDepthCents) ? Math.Clamp(vibratoDepthCents, 0f, 45f) : 24f;
            float safeRate = float.IsFinite(vibratoRateHz) ? Math.Clamp(vibratoRateHz, 3.5f, 7.5f) : 5.4f;
            vibratoEnvelope01 = Math.Clamp((t - VibratoDelaySec) / VibratoRampSec, 0f, 1f);
            vibratoSignalSigned = MathF.Sin(2f * MathF.PI * safeRate * t + safePhase);
            float vibCents = safeDepth * vibratoEnvelope01 * vibratoSignalSigned;
            return baseF0 * MathF.Pow(2f, vibCents / 1200f);
        }

        /// <summary>
        /// Strictly validates plain loopback HTTP endpoints (http://127.0.0.1, http://localhost, http://[::1])
        /// rejecting https, credentials, query strings (cloning parameter smuggling), fragments, backslashes,
        /// path traversal, non-literal short IPv4, whitespace/control chars, and invalid ports.
        /// </summary>
        public static string SanitizeLoopbackUrl(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl)) return string.Empty;
            string trimmed = rawUrl.Trim();
            if (trimmed.Length > 256) return string.Empty;
            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch == '\\' || ch == '?' || ch == '#' || ch == '@')
                {
                    return string.Empty;
                }
            }
            if (trimmed.Contains("..", StringComparison.Ordinal)) return string.Empty;
            if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return string.Empty;

            // Validate raw authority host directly so short/decimal IPv4 (e.g. 127.1) is rejected fail-closed
            string afterScheme = trimmed.Substring("http://".Length);
            int slashIdx = afterScheme.IndexOf('/');
            string authority = slashIdx >= 0 ? afterScheme.Substring(0, slashIdx) : afterScheme;
            if (string.IsNullOrEmpty(authority)) return string.Empty;

            string rawHost;
            string rawPort = string.Empty;
            if (authority.StartsWith("[", StringComparison.Ordinal))
            {
                int closeIdx = authority.IndexOf(']');
                if (closeIdx < 0) return string.Empty;
                rawHost = authority.Substring(0, closeIdx + 1);
                if (closeIdx + 1 < authority.Length)
                {
                    if (authority[closeIdx + 1] != ':') return string.Empty;
                    rawPort = authority.Substring(closeIdx + 2);
                }
            }
            else
            {
                int colonIdx = authority.IndexOf(':');
                if (colonIdx >= 0)
                {
                    if (authority.IndexOf(':', colonIdx + 1) >= 0) return string.Empty;
                    rawHost = authority.Substring(0, colonIdx);
                    rawPort = authority.Substring(colonIdx + 1);
                }
                else
                {
                    rawHost = authority;
                }
            }

            bool isLiteralLoopback = string.Equals(rawHost, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(rawHost, "localhost", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(rawHost, "[::1]", StringComparison.OrdinalIgnoreCase);
            if (!isLiteralLoopback) return string.Empty;

            if (!string.IsNullOrEmpty(rawPort))
            {
                if (!int.TryParse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
                    port < 1 || port > 65535)
                {
                    return string.Empty;
                }
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri uri)) return string.Empty;
            if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)) return string.Empty;
            if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            {
                return string.Empty;
            }
            if (uri.Port < 1 || uri.Port > 65535) return string.Empty;
            return trimmed;
        }
    }

    /// <summary>
    /// Zero-dependency pure-C# SVS 2.0 vocal &amp; sequential 1..3-voice Squad Harmony synthesizer.
    /// Renders 4-formant (F1-F4) glottal harmonics, consonant bursts/fricatives, and pre-phrase breath
    /// aspiration one voice at a time (sequential rendering = 0 MB GPU VRAM, flat peak memory).
    /// </summary>
    public static class SingingV2Synthesizer
    {
        public const int DefaultSampleRate = 24000;

        private readonly struct VowelFormants4
        {
            public readonly float F1, B1, F2, B2, F3, B3, F4, B4;

            public VowelFormants4(float f1, float b1, float f2, float b2, float f3, float b3, float f4, float b4)
            {
                F1 = f1; B1 = b1; F2 = f2; B2 = b2; F3 = f3; B3 = b3; F4 = f4; B4 = b4;
            }
        }

        private static readonly Dictionary<string, VowelFormants4> FormantTable4 =
            new Dictionary<string, VowelFormants4>(StringComparer.OrdinalIgnoreCase)
            {
                { "aa", new VowelFormants4(730f, 90f, 1180f, 130f, 2550f, 220f, 3350f, 260f) },
                { "ih", new VowelFormants4(370f, 75f, 2150f, 160f, 2850f, 240f, 3500f, 270f) },
                { "ou", new VowelFormants4(320f, 80f, 890f, 120f, 2320f, 210f, 3200f, 260f) },
                { "ee", new VowelFormants4(520f, 85f, 1920f, 145f, 2650f, 230f, 3420f, 260f) },
                { "oh", new VowelFormants4(550f, 90f, 920f, 125f, 2450f, 220f, 3280f, 260f) }
            };

        public static SingingV2SynthesisOutput SynthesizeSequentialHarmony(
            IReadOnlyList<SingingScoreNoteInput> notes,
            SingingV2Preferences preferences,
            int sampleRate = DefaultSampleRate,
            float tempoScale = 1.0f)
        {
            if (notes == null || notes.Count == 0)
            {
                return new SingingV2SynthesisOutput
                {
                    Success = false,
                    Detail = "No singing notes provided."
                };
            }

            SingingV2Preferences safePrefs = preferences != null ? preferences.Clone() : new SingingV2Preferences();
            safePrefs.Sanitize();

            if (!SingingVoiceProfileGuard.ValidateSynthesisRequest(safePrefs.voiceProfileId, null, null, out string reason))
            {
                return new SingingV2SynthesisOutput { Success = false, Detail = reason };
            }

            int sr = Math.Clamp(sampleRate, 16000, 48000);
            List<SingingCompiledSlice> compiled = SingingScoreCompiler.CompileScore(notes, tempoScale);
            if (compiled.Count == 0)
            {
                return new SingingV2SynthesisOutput { Success = false, Detail = "Score compiled to zero slices." };
            }

            float maxEnd = 0f;
            for (int i = 0; i < compiled.Count; i++)
            {
                if (compiled[i].EndSeconds > maxEnd) maxEnd = compiled[i].EndSeconds;
            }
            float totalDuration = Math.Clamp(maxEnd + 0.16f, 0.5f, SingingV2Solver.MaxSynthesisDurationSec);
            int totalFrames = (int)Math.Ceiling(totalDuration * sr);

            SingingHarmonyMode mode = SingingV2Solver.ParseHarmonyMode(safePrefs.harmonyVoices);
            SingingHarmonyInterval interval = SingingV2Solver.ParseInterval(safePrefs.harmonyInterval);
            SingingTimbrePreset timbre = SingingV2Solver.ParseTimbre(safePrefs.timbrePreset);
            SingingVoicePartSpec[] parts = SingingV2Solver.BuildVoicePartLayout(mode, timbre, safePrefs.voiceProfileId);
            int channels = mode == SingingHarmonyMode.Solo1 ? 1 : 2;

            var mixBuffer = new float[totalFrames * channels];
            var scratchVoice = new float[totalFrames];

            // Sequential rendering loop: renders ONE voice completely into scratchVoice, mixes into stereo bus,
            // then reuses scratchVoice for the next harmony voice (bounded peak RAM, zero concurrent GPU bursts).
            for (int p = 0; p < parts.Length; p++)
            {
                Array.Clear(scratchVoice, 0, scratchVoice.Length);
                RenderSingleVoiceIntoMonoBuffer(
                    compiled,
                    parts[p],
                    interval,
                    timbre,
                    safePrefs.vibratoDepthCents,
                    safePrefs.breathiness01,
                    sr,
                    scratchVoice,
                    seedOffset: (uint)(p * 0x9E3779B9u));

                if (channels == 1)
                {
                    float g = parts[p].Gain;
                    for (int f = 0; f < totalFrames; f++)
                    {
                        mixBuffer[f] += scratchVoice[f] * g;
                    }
                }
                else
                {
                    // Constant-power pan law [-1..+1] -> [0..pi/2]
                    float panAngle = (Math.Clamp(parts[p].Pan, -1f, 1f) + 1f) * 0.25f * MathF.PI;
                    float gL = MathF.Cos(panAngle) * parts[p].Gain;
                    float gR = MathF.Sin(panAngle) * parts[p].Gain;
                    for (int f = 0; f < totalFrames; f++)
                    {
                        float s = scratchVoice[f];
                        int idx = f * 2;
                        mixBuffer[idx] += s * gL;
                        mixBuffer[idx + 1] += s * gR;
                    }
                }
            }

            // Gentle 1-pole warmth smoothing + soft limiter guaranteeing finite output within [-0.88, +0.88]
            float lpL = 0f;
            float lpR = 0f;
            float lpAlpha = timbre == SingingTimbrePreset.IdolBright ? 0.62f : (timbre == SingingTimbrePreset.WarmBallad ? 0.42f : 0.50f);
            float mixHeadroomScale = parts.Length == 1 ? 1.15f : (parts.Length == 2 ? 0.96f : 0.86f);
            double sumSqL = 0.0;
            double sumSqR = 0.0;
            float peak = 0f;

            if (channels == 1)
            {
                for (int f = 0; f < totalFrames; f++)
                {
                    float v = mixBuffer[f];
                    if (!float.IsFinite(v)) v = 0f;
                    lpL += lpAlpha * (v - lpL);
                    float y = 0.86f * MathF.Tanh(lpL * mixHeadroomScale);
                    mixBuffer[f] = y;
                    sumSqL += y * y;
                    float absY = MathF.Abs(y);
                    if (absY > peak) peak = absY;
                }
                sumSqR = sumSqL;
            }
            else
            {
                for (int f = 0; f < totalFrames; f++)
                {
                    int idx = f * 2;
                    float vl = mixBuffer[idx];
                    float vr = mixBuffer[idx + 1];
                    if (!float.IsFinite(vl)) vl = 0f;
                    if (!float.IsFinite(vr)) vr = 0f;
                    lpL += lpAlpha * (vl - lpL);
                    lpR += lpAlpha * (vr - lpR);
                    float yl = 0.86f * MathF.Tanh(lpL * mixHeadroomScale);
                    float yr = 0.86f * MathF.Tanh(lpR * mixHeadroomScale);
                    mixBuffer[idx] = yl;
                    mixBuffer[idx + 1] = yr;
                    sumSqL += yl * yl;
                    sumSqR += yr * yr;
                    float absL = MathF.Abs(yl);
                    float absR = MathF.Abs(yr);
                    if (absL > peak) peak = absL;
                    if (absR > peak) peak = absR;
                }
            }

            float leftRms = totalFrames > 0 ? MathF.Sqrt((float)(sumSqL / totalFrames)) : 0f;
            float rightRms = totalFrames > 0 ? MathF.Sqrt((float)(sumSqR / totalFrames)) : 0f;

            return new SingingV2SynthesisOutput
            {
                Success = true,
                Samples = mixBuffer,
                SampleRate = sr,
                Channels = channels,
                TotalDurationSeconds = totalDuration,
                SequentialVoicesRendered = parts.Length,
                LeftRms = leftRms,
                RightRms = rightRms,
                PeakAmplitude = peak,
                CompiledSlices = compiled,
                Detail = parts.Length == 1
                    ? $"Offline SVS 2.0 ({SingingV2Solver.ToTimbreString(timbre)}, Solo)"
                    : $"Offline SVS 2.0 Sequential {parts.Length}-Voice Squad Harmony ({SingingV2Solver.ToIntervalString(interval)})"
            };
        }

        private static void RenderSingleVoiceIntoMonoBuffer(
            List<SingingCompiledSlice> slices,
            in SingingVoicePartSpec part,
            SingingHarmonyInterval interval,
            SingingTimbrePreset timbre,
            float vibratoDepthCents,
            float breathiness01,
            int sr,
            float[] dstMono,
            uint seedOffset)
        {
            int totalFrames = dstMono.Length;
            float invSr = 1f / sr;
            float nyquist = sr * 0.45f;
            uint rng = 0x5A17C3E9u ^ seedOffset;
            float[] harmGains = new float[16];

            float f4Boost = timbre == SingingTimbrePreset.IdolBright ? 0.34f : (timbre == SingingTimbrePreset.WarmBallad ? 0.14f : 0.22f);
            float glottalExp = timbre == SingingTimbrePreset.IdolBright ? 0.90f : (timbre == SingingTimbrePreset.WarmBallad ? 1.12f : 1.00f);
            float breathScale = (0.008f + 0.026f * breathiness01) * (timbre == SingingTimbrePreset.WarmBallad ? 1.18f : 1.0f);

            for (int i = 0; i < slices.Count; i++)
            {
                SingingCompiledSlice sl = slices[i];
                int startSample = Math.Clamp((int)(sl.StartSeconds * sr), 0, totalFrames - 1);
                int endSample = Math.Clamp((int)(sl.EndSeconds * sr), startSample, totalFrames);
                int len = endSample - startSample;
                if (len <= 0) continue;

                float sliceDur = Math.Max(0.01f, sl.EndSeconds - sl.StartSeconds);

                // 1. Pre-phrase breath aspiration (Lead voice primarily, gentle blend on harmonies)
                if (sl.IsBreathInhale)
                {
                    float voiceBreathGain = (part.Role == SingingVoicePartRole.LeadSoprano ? 1.0f : 0.25f) * (0.022f + 0.036f * breathiness01);
                    float prevNoise = 0f;
                    float lpBreath = 0f;
                    for (int s = startSample; s < endSample; s++)
                    {
                        float u = (s - startSample) / (float)Math.Max(1, len - 1);
                        float env = MathF.Sin(MathF.PI * u);
                        float white = NextWhiteNoise(ref rng);
                        float hp = white - prevNoise * 0.78f;
                        prevNoise = white;
                        lpBreath += 0.35f * (hp - lpBreath);
                        dstMono[s] += lpBreath * env * voiceBreathGain;
                    }
                    continue;
                }

                // 2. Band-limited consonant onset burst / fricative
                if (sl.IsConsonantOnset)
                {
                    float consGain = part.Role == SingingVoicePartRole.LeadSoprano ? 1.0f : 0.35f;
                    float prevN = 0f;
                    float prevN2 = 0f;
                    double nasalPhase = 0.0;
                    float nasalF0 = SingingV2Solver.MidiToHz(SingingV2Solver.ComputeHarmonyMidiNote(sl.MidiNote, interval, part.Role));

                    for (int s = startSample; s < endSample; s++)
                    {
                        float u = (s - startSample) / (float)Math.Max(1, len - 1);
                        float white = NextWhiteNoise(ref rng);
                        float sample = 0f;
                        switch (sl.PhonemeClass)
                        {
                            case ArticulationPhonemeClass.Sibilant:
                                // High-frequency fricative hiss (~3.5-7 kHz)
                                float hp2 = white - 1.35f * prevN + 0.55f * prevN2;
                                sample = hp2 * 0.095f * MathF.Sin(MathF.PI * u);
                                break;
                            case ArticulationPhonemeClass.Labiodental:
                                sample = (white - 0.85f * prevN) * 0.060f * MathF.Sin(MathF.PI * u);
                                break;
                            case ArticulationPhonemeClass.Bilabial:
                                // Brief muted plosive release right before vowel opening
                                float burstEnv = u > 0.55f ? MathF.Sin(MathF.PI * ((u - 0.55f) / 0.45f)) : 0f;
                                sample = (white * 0.5f + prevN * 0.5f) * 0.085f * burstEnv;
                                break;
                            case ArticulationPhonemeClass.DentalAlveolar:
                            case ArticulationPhonemeClass.Velar:
                                float tapEnv = MathF.Exp(-MathF.Abs(u - 0.65f) * 8f);
                                sample = (white - 0.4f * prevN) * 0.075f * tapEnv;
                                break;
                            case ArticulationPhonemeClass.NasalMora:
                                nasalPhase += 2.0 * Math.PI * nasalF0 * invSr;
                                sample = MathF.Sin((float)nasalPhase) * 0.14f * MathF.Sin(MathF.PI * u);
                                break;
                        }
                        prevN2 = prevN;
                        prevN = white;
                        dstMono[s] += sample * consGain * sl.Weight01;
                    }
                    continue;
                }

                // 3. Sustained vowel synthesis (4-formant resonant harmonic bank + portamento + vibrato)
                int targetMidi = SingingV2Solver.ComputeHarmonyMidiNote(sl.MidiNote, interval, part.Role);
                int prevMidi = SingingV2Solver.ComputeHarmonyMidiNote(sl.PrevMidiNote, interval, part.Role);
                float targetF0 = SingingV2Solver.MidiToHz(targetMidi);

                string vowelKey = SingingV2Solver.NormalizeVowel(sl.VowelToken);
                VowelFormants4 baseFmt = FormantTable4.TryGetValue(vowelKey, out VowelFormants4 fnd) ? fnd : FormantTable4["aa"];
                float fs = part.FormantScale;

                int harmCount = 0;
                float gainSum = 0f;
                for (int k = 1; k <= 16; k++)
                {
                    float freq = targetF0 * k;
                    if (freq >= nyquist) break;
                    float g1 = GaussianFormant(freq, baseFmt.F1 * fs, baseFmt.B1 * fs) * 1.05f;
                    float g2 = GaussianFormant(freq, baseFmt.F2 * fs, baseFmt.B2 * fs) * 0.70f;
                    float g3 = GaussianFormant(freq, baseFmt.F3 * fs, baseFmt.B3 * fs) * 0.34f;
                    float g4 = GaussianFormant(freq, baseFmt.F4 * fs, baseFmt.B4 * fs) * f4Boost;
                    float tilt = 1f / MathF.Pow(k, glottalExp);
                    float g = (g1 + g2 + g3 + g4 + 0.012f) * tilt;
                    harmGains[harmCount++] = g;
                    gainSum += g;
                }
                if (harmCount == 0 || gainSum <= 1e-6f) continue;
                float norm = (0.58f * sl.Weight01) / gainSum;

                double phase = 0.0;
                float attackSec = Math.Min(0.052f, sliceDur * 0.26f);
                float releaseSec = Math.Min(0.090f, sliceDur * 0.32f);
                float breathPrev = 0f;

                for (int s = startSample; s < endSample; s++)
                {
                    float localT = (s - startSample) * invSr;
                    float remT = sliceDur - localT;

                    float env = 1f;
                    if (localT < attackSec)
                    {
                        float u = Math.Clamp(localT / Math.Max(0.001f, attackSec), 0f, 1f);
                        env = 0.5f * (1f - MathF.Cos(MathF.PI * u));
                    }
                    else if (remT < releaseSec)
                    {
                        float u = Math.Clamp(remT / Math.Max(0.001f, releaseSec), 0f, 1f);
                        env = 0.5f * (1f - MathF.Cos(MathF.PI * u));
                    }

                    float f0Now = SingingV2Solver.EvaluateInstantaneousPitchHz(
                        targetMidi,
                        prevMidi,
                        sl.IsLegatoFromPrev,
                        localT,
                        vibratoDepthCents,
                        part.VibratoRateHz,
                        part.VibratoPhaseRad,
                        out _,
                        out _);

                    phase += 2.0 * Math.PI * f0Now * invSr;
                    float sample = 0f;
                    for (int h = 0; h < harmCount; h++)
                    {
                        sample += harmGains[h] * MathF.Sin((float)(phase * (h + 1)));
                    }

                    float white = NextWhiteNoise(ref rng);
                    float breathHp = white - breathPrev * 0.84f;
                    breathPrev = white;
                    float breathEnv = breathScale * (0.45f + 0.55f * MathF.Exp(-localT * 9f));

                    dstMono[s] += (sample * norm + breathHp * breathEnv) * env;
                }
            }
        }

        private static float NextWhiteNoise(ref uint rngState)
        {
            rngState = rngState * 1664525u + 1013904223u;
            return ((rngState >> 9) / 4194304f) - 1f;
        }

        private static float GaussianFormant(float freq, float center, float bandwidth)
        {
            float d = (freq - center) / Math.Max(20f, bandwidth);
            return MathF.Exp(-0.5f * d * d);
        }
    }

    /// <summary>
    /// Couples SVS 2.0 vibrato oscillation, high-note pitch lift (&gt; MIDI 72), and pre-phrase breath inhales
    /// cleanly onto ARKit-52 <see cref="SpeechArticulationFrame"/> channels while respecting Option 1 ASMR suppression.
    /// </summary>
    public static class SingingArticulationCoupler
    {
        public static SpeechArticulationFrame ApplySingingExpression(
            in SpeechArticulationFrame baseFrame,
            int midiNote,
            float vibratoSignalSigned,
            float vibratoEnvelope01,
            bool isBreathInhale,
            float breathIntensity01,
            bool isAsmrActive)
        {
            if (isAsmrActive)
            {
                return SpeechArticulationFrame.Zero;
            }

            SpeechArticulationFrame f = baseFrame;
            if (isBreathInhale)
            {
                float b = float.IsFinite(breathIntensity01) ? Math.Clamp(breathIntensity01, 0.30f, 0.55f) : 0.42f;
                f.BreathInhale = Math.Max(f.BreathInhale, b);
                f.JawOpen = Math.Clamp(Math.Max(f.JawOpen, 0.16f + 0.10f * b), 0f, 0.32f);
                f.MouthFunnel = Math.Max(f.MouthFunnel, 0.22f * b);
                f.BrowInnerUp = Math.Max(f.BrowInnerUp, 0.16f * b);
                f.ClampAll();
                return f;
            }

            float vibEnv = float.IsFinite(vibratoEnvelope01) ? Math.Clamp(vibratoEnvelope01, 0f, 1f) : 0f;
            float vibSig = float.IsFinite(vibratoSignalSigned) ? Math.Clamp(vibratoSignalSigned, -1f, 1f) : 0f;

            // Subtle jaw/lip/cheek vibrato oscillation during sustained notes
            f.JawOpen += 0.055f * vibEnv * vibSig;
            f.MouthLowerDown += 0.045f * vibEnv * vibSig;
            if (vibSig > 0f)
            {
                f.CheekSquint += 0.040f * vibEnv * vibSig;
            }

            // Natural soprano high-note lift (> MIDI 72 / C5); preserve crisp bilabial lip closure (p/b/m)
            bool isClosedBilabial = baseFrame.MouthClose >= 0.45f;
            if (midiNote > 72)
            {
                float highLift = Math.Clamp((midiNote - 72) / 10f, 0f, 1f);
                f.BrowInnerUp += 0.26f * highLift;
                f.BrowOuterUp += 0.18f * highLift;
                f.CheekSquint += 0.10f * highLift;
                if (!isClosedBilabial)
                {
                    f.MouthUpperUp += 0.16f * highLift;
                    f.JawOpen += 0.08f * highLift;
                }
            }

            f.ClampAll();
            return f;
        }
    }

    /// <summary>
    /// Opt-in, RAM-only pure-CPU Live Vocal Duet Coach pitch tracker (80-880 Hz).
    /// Computes octave-aware cents accuracy against the active melody note and suggests a real-time
    /// consonant 3rd or 5th harmony target note. Zero microphone audio is ever written to disk.
    /// </summary>
    public static class VocalDuetCoachEvaluator
    {
        public const float MinPitchHz = 80f;
        public const float MaxPitchHz = 880f;
        public const float MinVoicedRms = 0.015f;
        public const float MaxVoicedZcr = 0.45f;
        public const double MinAutocorrVoicing = 0.45;

        public static VocalDuetCoachFeedback EvaluateDuetFrame(
            float[] monoSamples,
            int offset,
            int length,
            int sampleRate,
            int targetMelodyMidi,
            SingingHarmonyInterval desiredHarmony,
            bool isAsmrActive)
        {
            int clampedTarget = Math.Clamp(targetMelodyMidi, 48, 88);
            SingingHarmonyInterval safeHarm = desiredHarmony == SingingHarmonyInterval.Fifth
                ? SingingHarmonyInterval.Fifth
                : SingingHarmonyInterval.Third;
            int harmonyMidi = SingingV2Solver.ComputeHarmonyMidiNote(clampedTarget, safeHarm, SingingVoicePartRole.HarmonyHigh);
            string harmonyName = SingingV2Solver.FormatMidiNoteName(harmonyMidi);
            float targetHz = SingingV2Solver.MidiToHz(clampedTarget);

            if (isAsmrActive)
            {
                return new VocalDuetCoachFeedback
                {
                    IsActive = false,
                    SuppressedByAsmr = true,
                    TargetMelodyMidi = clampedTarget,
                    TargetMelodyHz = targetHz,
                    HarmonyTargetMidi = harmonyMidi,
                    HarmonyTargetNoteName = harmonyName,
                    CoachingCue = "Duet Coach paused during ASMR Rest"
                };
            }

            float detectedHz = EstimateSingingPitchHz(monoSamples, offset, length, sampleRate);
            if (detectedHz < MinPitchHz || detectedHz > MaxPitchHz)
            {
                return new VocalDuetCoachFeedback
                {
                    IsActive = true,
                    HasVoicedSignal = false,
                    TargetMelodyMidi = clampedTarget,
                    TargetMelodyHz = targetHz,
                    HarmonyTargetMidi = harmonyMidi,
                    HarmonyTargetNoteName = harmonyName,
                    CoachingCue = $"Sing along or harmonize on {harmonyName} ({SingingV2Solver.ToIntervalString(safeHarm)})"
                };
            }

            float rawCents = 1200f * (MathF.Log(detectedHz / targetHz) / 0.6931471805599453f);
            // Octave-folded cents so baritone/tenor voices singing 1 octave lower are scored fairly
            float folded = rawCents;
            while (folded > 600f) folded -= 1200f;
            while (folded < -600f) folded += 1200f;

            float absErr = MathF.Abs(folded);
            float accuracy = absErr <= 15f
                ? 1.0f
                : Math.Clamp(1.0f - (absErr - 15f) / 85f, 0f, 1f);

            int detectedMidi = (int)MathF.Round(SingingV2Solver.HzToMidiFloat(detectedHz));
            string detectedName = SingingV2Solver.FormatMidiNoteName(detectedMidi);

            string rawCue;
            if (absErr <= 20f)
            {
                rawCue = $"Right on pitch ({detectedName})! Try harmonizing on {harmonyName}.";
            }
            else if (folded > 20f)
            {
                string centsText = MathF.Round(folded).ToString("0", CultureInfo.InvariantCulture);
                rawCue = $"Slightly bright (+{centsText}c) — relax gently toward {harmonyName}.";
            }
            else
            {
                string centsText = MathF.Round(folded).ToString("0", CultureInfo.InvariantCulture);
                rawCue = $"Slightly warm ({centsText}c) — lift gently or aim for {harmonyName}.";
            }
            string vettedCue = LanternGuardrailsSolver.AuditCompanionReply(rawCue, null).SanitizedReply;

            return new VocalDuetCoachFeedback
            {
                IsActive = true,
                HasVoicedSignal = true,
                DetectedHz = detectedHz,
                TargetMelodyHz = targetHz,
                TargetMelodyMidi = clampedTarget,
                CentsError = rawCents,
                OctaveFoldedCentsError = folded,
                Accuracy01 = accuracy,
                HarmonyTargetMidi = harmonyMidi,
                HarmonyTargetNoteName = harmonyName,
                DetectedNoteName = detectedName,
                CoachingCue = vettedCue
            };
        }

        /// <summary>
        /// Pure-CPU first-peak normalized autocorrelation pitch estimator (80-880 Hz) with 3-point parabolic interpolation.
        /// </summary>
        public static float EstimateSingingPitchHz(float[] monoSamples, int offset, int length, int sampleRate)
        {
            if (monoSamples == null || length < 128 || offset < 0 || offset > monoSamples.Length || length > monoSamples.Length - offset || sampleRate < 8000)
            {
                return 0f;
            }

            double sum = 0.0;
            for (int i = 0; i < length; i++)
            {
                float s = monoSamples[offset + i];
                if (float.IsFinite(s)) sum += s;
            }
            float mean = (float)(sum / length);

            double energy = 0.0;
            int crossings = 0;
            float prev = 0f;
            for (int i = 0; i < length; i++)
            {
                float raw = monoSamples[offset + i];
                float v = (float.IsFinite(raw) ? raw : 0f) - mean;
                energy += v * v;
                if (i > 0 && ((prev >= 0f && v < 0f) || (prev < 0f && v >= 0f))) crossings++;
                prev = v;
            }

            float rms = (float)Math.Sqrt(energy / length);
            float zcr = crossings / (float)(length - 1);
            if (rms < MinVoicedRms || zcr > MaxVoicedZcr || energy <= 1e-9) return 0f;

            int minLag = Math.Max(8, (int)Math.Floor(sampleRate / MaxPitchHz));
            int maxLag = Math.Min(length / 2, (int)Math.Ceiling(sampleRate / MinPitchHz));
            if (minLag >= maxLag) return 0f;

            int lagCount = maxLag - minLag + 1;
            double[] corrs = new double[lagCount];
            int globalBestIdx = -1;
            double maxCorr = 0.0;

            for (int idx = 0; idx < lagCount; idx++)
            {
                int lag = minLag + idx;
                double dot = 0.0;
                double e0 = 0.0;
                double e1 = 0.0;
                int n = length - lag;
                for (int i = 0; i < n; i++)
                {
                    float a = (float.IsFinite(monoSamples[offset + i]) ? monoSamples[offset + i] : 0f) - mean;
                    float b = (float.IsFinite(monoSamples[offset + i + lag]) ? monoSamples[offset + i + lag] : 0f) - mean;
                    dot += a * b;
                    e0 += a * a;
                    e1 += b * b;
                }
                double denom = Math.Sqrt(e0 * e1);
                double corr = denom > 1e-9 ? (dot / denom) : 0.0;
                corrs[idx] = corr;
                if (corr > maxCorr)
                {
                    maxCorr = corr;
                    globalBestIdx = idx;
                }
            }

            if (globalBestIdx < 0 || maxCorr < MinAutocorrVoicing) return 0f;

            // First-peak selection (>= 90% of global peak) avoids octave/subharmonic 2T errors
            double threshold = Math.Max(MinAutocorrVoicing, maxCorr * 0.90);
            int chosenIdx = -1;
            for (int idx = 1; idx < lagCount - 1; idx++)
            {
                double c = corrs[idx];
                if (c >= threshold && c >= corrs[idx - 1] && c >= corrs[idx + 1])
                {
                    chosenIdx = idx;
                    break;
                }
            }
            if (chosenIdx < 0) chosenIdx = globalBestIdx;

            double refinedLag = minLag + chosenIdx;
            if (chosenIdx > 0 && chosenIdx < lagCount - 1)
            {
                double cPrev = corrs[chosenIdx - 1];
                double cMid = corrs[chosenIdx];
                double cNext = corrs[chosenIdx + 1];
                double quadDenom = cPrev - 2.0 * cMid + cNext;
                if (Math.Abs(quadDenom) > 1e-12)
                {
                    refinedLag += Math.Clamp(0.5 * (cPrev - cNext) / quadDenom, -0.5, 0.5);
                }
            }

            float f0 = refinedLag > 1.0 ? (float)(sampleRate / refinedLag) : 0f;
            return (f0 >= MinPitchHz && f0 <= MaxPitchHz) ? f0 : 0f;
        }
    }
}
