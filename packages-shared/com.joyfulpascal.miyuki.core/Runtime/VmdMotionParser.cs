using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public sealed class VmdBoneKeyframe
    {
        public uint Frame;
        public float TimeSeconds;
        public Vector3 PositionUnity;
        public Quaternion RotationUnity;
        public Vector4 CurveX; // (x1, y1, x2, y2) normalized [0..1]
        public Vector4 CurveY;
        public Vector4 CurveZ;
        public Vector4 CurveR;
    }

    public sealed class VmdMorphKeyframe
    {
        public uint Frame;
        public float TimeSeconds;
        public float Weight;
    }

    public sealed class VmdCameraKeyframe
    {
        public uint Frame;
        public float TimeSeconds;
        public float DistanceMeters;
        public Vector3 TargetPositionUnity;
        public Vector3 EulerDegreesUnity; // (pitchX, yawY, rollZ)
        public float FovDegrees;
        public bool IsPerspective;
        public bool IsCutFromPrevious;
        public Vector4 CurvePos;
        public Vector4 CurveRot;
        public Vector4 CurveDist;
        public Vector4 CurveFov;
    }

    public sealed class VmdIkToggleKeyframe
    {
        public uint Frame;
        public float TimeSeconds;
        public bool Enabled;
    }

    public struct VmdFootIkTarget
    {
        public bool Active;
        public Vector3 AnkleOffsetCharSpace;
        public Quaternion AnkleRotationCharSpace;
        public bool HasToeIk;
        public Vector3 ToeLocalOffsetCharSpace;
        public Quaternion ToeRotationCharSpace;
    }

    public sealed class VmdMotionData
    {
        public string ModelName = string.Empty;
        public float DurationSeconds;
        public readonly Dictionary<string, List<VmdBoneKeyframe>> BoneTracks = new Dictionary<string, List<VmdBoneKeyframe>>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<VmdMorphKeyframe>> MorphTracks = new Dictionary<string, List<VmdMorphKeyframe>>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<VmdIkToggleKeyframe>> IkToggleTracks = new Dictionary<string, List<VmdIkToggleKeyframe>>(StringComparer.Ordinal);
        public readonly List<VmdCameraKeyframe> CameraTrack = new List<VmdCameraKeyframe>();
        public bool HasCameraTrack => CameraTrack.Count > 0;
        public bool HasMorphTrack => MorphTracks.Count > 0;
        public bool HasFootIkTracks =>
            BoneTracks.ContainsKey("左足ＩＫ") || BoneTracks.ContainsKey("左足IK") ||
            BoneTracks.ContainsKey("右足ＩＫ") || BoneTracks.ContainsKey("右足IK");
    }

    public struct VmdEvaluatedPose
    {
        public Vector3 HipsOffsetUnity;
        public Vector3 RootPositionCharSpace;
        public Quaternion RootRotationCharSpace;
        public VmdFootIkTarget LeftFootIk;
        public VmdFootIkTarget RightFootIk;
        public readonly Dictionary<HumanBodyBones, Quaternion> BoneLocalRotationsCharSpace;
        public readonly Dictionary<string, float> VrmExpressionWeights;
        public bool HasMorphValues;
        public bool HasAnyFootIk => LeftFootIk.Active || RightFootIk.Active;

        public VmdEvaluatedPose(bool allocate)
        {
            HipsOffsetUnity = Vector3.zero;
            RootPositionCharSpace = Vector3.zero;
            RootRotationCharSpace = Quaternion.identity;
            LeftFootIk = default;
            RightFootIk = default;
            BoneLocalRotationsCharSpace = allocate ? new Dictionary<HumanBodyBones, Quaternion>(64) : null;
            VrmExpressionWeights = allocate ? new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase) : null;
            HasMorphValues = false;
        }
    }

    public struct VmdEvaluatedCamera
    {
        public Vector3 Position;
        public Vector3 Target;
        public Quaternion Rotation;
        public float Fov;
        public bool IsCut;
        public int KeyframeIndex;
    }

    /// <summary>
    /// Pure-C# binary parser and evaluator for MMD .vmd (Vocaloid Motion Data 0002) files.
    /// Supports Shift-JIS CP932 decoding with built-in zero-dependency fallback map, full MMD
    /// bone hierarchy (including root/center/groove/waist/lowerBody/upperBody2/all 30 fingers),
    /// cubic Bezier interpolation, leg-height-normalized Hips root motion, facial/lip morphs,
    /// and optional .vmd camera track with crisp cut detection.
    /// </summary>
    public static class VmdMotionParser
    {
        public const float VmdFps = 30.0f;
        public const float VmdUnitToMeters = 0.08f;
        public const float StandardMmdLegHeightMeters = 0.80f;

        private static readonly Dictionary<string, string> ShiftJisHexFallback = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "915382C482CC9065", "全ての親" },
            { "835A8393835E815B", "センター" },
            { "834F838B815B8375", "グルーブ" },
            { "8D98", "腰" },
            { "89BA94BC9067", "下半身" },
            { "8FE394BC9067", "上半身" },
            { "8FE394BC906732", "上半身2" },
            { "8EF1", "首" },
            { "93AA", "頭" },
            { "8DB68CA8", "左肩" },
            { "89458CA8", "右肩" },
            { "8DB69872", "左腕" },
            { "89459872", "右腕" },
            { "8DB682D082B6", "左ひじ" },
            { "894582D082B6", "右ひじ" },
            { "8DB68EE88EF1", "左手首" },
            { "89458EE88EF1", "右手首" },
            { "8DB691AB", "左足" },
            { "894591AB", "右足" },
            { "8DB682D082B4", "左ひざ" },
            { "894582D082B4", "右ひざ" },
            { "8DB691AB8EF1", "左足首" },
            { "894591AB8EF1", "右足首" },
            { "8DB682C282DC90E6", "左つま先" },
            { "894582C282DC90E6", "右つま先" },
            { "8DB691AB8268826A", "左足ＩＫ" },
            { "894591AB8268826A", "右足ＩＫ" },
            { "8DB691AB494B", "左足IK" },
            { "894591AB494B", "右足IK" },
            { "8DB682C282DC90E68268826A", "左つま先ＩＫ" },
            { "894582C282DC90E68268826A", "右つま先ＩＫ" },
            { "8DB682C282DC90E6494B", "左つま先IK" },
            { "894582C282DC90E6494B", "右つま先IK" },
            { "8DB691AB8268826A9065", "左足ＩＫ親" },
            { "894591AB8268826A9065", "右足ＩＫ親" },
            { "8DB691AB494B9065", "左足IK親" },
            { "894591AB494B9065", "右足IK親" },
            { "8DB691AB44", "左足D" },
            { "894591AB44", "右足D" },
            { "8DB682D082B444", "左ひざD" },
            { "894582D082B444", "右ひざD" },
            { "8DB691AB8EF144", "左足首D" },
            { "894591AB8EF144", "右足首D" },
            { "8DB691AB90E64558", "左足先EX" },
            { "894591AB90E64558", "右足先EX" },
            { "8DB698729D80", "左腕捩" },
            { "894598729D80", "右腕捩" },
            { "8DB68EE89D80", "左手捩" },
            { "89458EE89D80", "右手捩" },
            { "8DB696DA", "左目" },
            { "894596DA", "右目" },
            { "97BC96DA", "両目" },
            { "8DB690658E77824F", "左親指０" },
            { "8DB690658E778250", "左親指１" },
            { "8DB690658E778251", "左親指２" },
            { "8DB6906C8E778250", "左人指１" },
            { "8DB6906C8E778251", "左人指２" },
            { "8DB6906C8E778252", "左人指３" },
            { "8DB692868E778250", "左中指１" },
            { "8DB692868E778251", "左中指２" },
            { "8DB692868E778252", "左中指３" },
            { "8DB696F28E778250", "左薬指１" },
            { "8DB696F28E778251", "左薬指２" },
            { "8DB696F28E778252", "左薬指３" },
            { "8DB68FAC8E778250", "左小指１" },
            { "8DB68FAC8E778251", "左小指２" },
            { "8DB68FAC8E778252", "左小指３" },
            { "894590658E77824F", "右親指０" },
            { "894590658E778250", "右親指１" },
            { "894590658E778251", "右親指２" },
            { "8945906C8E778250", "右人指１" },
            { "8945906C8E778251", "右人指２" },
            { "8945906C8E778252", "右人指３" },
            { "894592868E778250", "右中指１" },
            { "894592868E778251", "右中指２" },
            { "894592868E778252", "右中指３" },
            { "894596F28E778250", "右薬指１" },
            { "894596F28E778251", "右薬指２" },
            { "894596F28E778252", "右薬指３" },
            { "89458FAC8E778250", "右小指１" },
            { "89458FAC8E778251", "右小指２" },
            { "89458FAC8E778252", "右小指３" },
            { "82DC82CE82BD82AB", "まばたき" },
            { "8FCE82A2", "笑い" },
            { "834583428393834E", "ウィンク" },
            { "834583428393834E8251", "ウィンク２" },
            { "834583428393834E8945", "ウィンク右" },
            { "B3A8DDB88945", "ｳｨﾝｸ右" },
            { "82A0", "あ" },
            { "82A2", "い" },
            { "82A4", "う" },
            { "82A6", "え" },
            { "82A8", "お" },
            { "82C982C182B182E8", "にっこり" },
            { "937B82E8", "怒り" },
            { "8DA282E9", "困る" },
            { "82D182C182AD82E8", "びっくり" }
        };

        private static readonly Dictionary<string, HumanBodyBones> MmdDirectHumanoidBoneMap = new Dictionary<string, HumanBodyBones>(StringComparer.Ordinal)
        {
            { "上半身", HumanBodyBones.Spine },
            { "上半身2", HumanBodyBones.UpperChest },
            { "首", HumanBodyBones.Neck },
            { "頭", HumanBodyBones.Head },
            { "左肩", HumanBodyBones.LeftShoulder },
            { "左腕", HumanBodyBones.LeftUpperArm },
            { "左ひじ", HumanBodyBones.LeftLowerArm },
            { "左手首", HumanBodyBones.LeftHand },
            { "右肩", HumanBodyBones.RightShoulder },
            { "右腕", HumanBodyBones.RightUpperArm },
            { "右ひじ", HumanBodyBones.RightLowerArm },
            { "右手首", HumanBodyBones.RightHand },
            { "左足", HumanBodyBones.LeftUpperLeg },
            { "左ひざ", HumanBodyBones.LeftLowerLeg },
            { "左足首", HumanBodyBones.LeftFoot },
            { "左つま先", HumanBodyBones.LeftToes },
            { "右足", HumanBodyBones.RightUpperLeg },
            { "右ひざ", HumanBodyBones.RightLowerLeg },
            { "右足首", HumanBodyBones.RightFoot },
            { "右つま先", HumanBodyBones.RightToes },
            { "左目", HumanBodyBones.LeftEye },
            { "右目", HumanBodyBones.RightEye },
            { "左親指０", HumanBodyBones.LeftThumbProximal },
            { "左親指１", HumanBodyBones.LeftThumbIntermediate },
            { "左親指２", HumanBodyBones.LeftThumbDistal },
            { "左人指１", HumanBodyBones.LeftIndexProximal },
            { "左人指２", HumanBodyBones.LeftIndexIntermediate },
            { "左人指３", HumanBodyBones.LeftIndexDistal },
            { "左中指１", HumanBodyBones.LeftMiddleProximal },
            { "左中指２", HumanBodyBones.LeftMiddleIntermediate },
            { "左中指３", HumanBodyBones.LeftMiddleDistal },
            { "左薬指１", HumanBodyBones.LeftRingProximal },
            { "左薬指２", HumanBodyBones.LeftRingIntermediate },
            { "左薬指３", HumanBodyBones.LeftRingDistal },
            { "左小指１", HumanBodyBones.LeftLittleProximal },
            { "左小指２", HumanBodyBones.LeftLittleIntermediate },
            { "左小指３", HumanBodyBones.LeftLittleDistal },
            { "右親指０", HumanBodyBones.RightThumbProximal },
            { "右親指１", HumanBodyBones.RightThumbIntermediate },
            { "右親指２", HumanBodyBones.RightThumbDistal },
            { "右人指１", HumanBodyBones.RightIndexProximal },
            { "右人指２", HumanBodyBones.RightIndexIntermediate },
            { "右人指３", HumanBodyBones.RightIndexDistal },
            { "右中指１", HumanBodyBones.RightMiddleProximal },
            { "右中指２", HumanBodyBones.RightMiddleIntermediate },
            { "右中指３", HumanBodyBones.RightMiddleDistal },
            { "右薬指１", HumanBodyBones.RightRingProximal },
            { "右薬指２", HumanBodyBones.RightRingIntermediate },
            { "右薬指３", HumanBodyBones.RightRingDistal },
            { "右小指１", HumanBodyBones.RightLittleProximal },
            { "右小指２", HumanBodyBones.RightLittleIntermediate },
            { "右小指３", HumanBodyBones.RightLittleDistal }
        };

        private static readonly Dictionary<string, string> MmdMorphToVrmMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "まばたき", "blink" },
            { "笑い", "happy" },
            { "にっこり", "happy" },
            { "ウィンク", "blinkLeft" },
            { "ウィンク２", "blinkLeft" },
            { "ウィンク右", "blinkRight" },
            { "ｳｨﾝｸ右", "blinkRight" },
            { "あ", "aa" },
            { "い", "ih" },
            { "う", "ou" },
            { "え", "ee" },
            { "お", "oh" },
            { "怒り", "angry" },
            { "困る", "sad" },
            { "びっくり", "surprised" }
        };

        public const long MaxVmdFileBytes = 64L * 1024L * 1024L;

        private static Encoding _cachedShiftJis;
        private static bool _checkedShiftJis;

        private static float SafeFinite(float value, float fallback = 0f)
        {
            return float.IsFinite(value) ? value : fallback;
        }

        public static VmdMotionData ParseFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new FileNotFoundException("VMD file not found.", path);
            }
            if (PathSecurityHelper.IsUncOrDevicePath(path))
            {
                throw new InvalidDataException("Refused UNC or device VMD path.");
            }
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("VMD file not found.", path);
            }
            if (PathSecurityHelper.HasReparsePointInPath(path))
            {
                throw new InvalidDataException("Refused symbolic link or junction VMD path.");
            }
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaxVmdFileBytes)
            {
                throw new InvalidDataException($"VMD file size {info.Length} bytes exceeds allowed range (1..{MaxVmdFileBytes}).");
            }
            return ParseBytes(File.ReadAllBytes(path));
        }

        public static VmdMotionData Parse(byte[] bytes) => ParseBytes(bytes);

        public static VmdMotionData ParseBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 54)
            {
                throw new InvalidDataException("Invalid VMD data (buffer too small).");
            }

            using var ms = new MemoryStream(bytes, writable: false);
            using var br = new BinaryReader(ms);

            byte[] headerBytes = br.ReadBytes(30);
            string header = DecodeAsciiTrimNull(headerBytes);
            bool isV2;
            if (header.StartsWith("Vocaloid Motion Data 0002", StringComparison.Ordinal))
            {
                isV2 = true;
            }
            else if (header.StartsWith("Vocaloid Motion Data file", StringComparison.Ordinal))
            {
                isV2 = false;
            }
            else
            {
                throw new InvalidDataException($"Unsupported VMD header: '{header}'.");
            }

            var data = new VmdMotionData();
            byte[] modelBytes = br.ReadBytes(isV2 ? 20 : 10);
            data.ModelName = DecodeShiftJisTrimNull(modelBytes);

            float maxTime = 0f;

            // 1. Bone Keyframes
            if (ms.Position + 4 <= ms.Length)
            {
                uint boneCount = br.ReadUInt32();
                long remaining = ms.Length - ms.Position;
                if (boneCount > 2_000_000 || (long)boneCount * 111L > remaining)
                {
                    throw new InvalidDataException($"Corrupt VMD boneCount={boneCount} for remaining={remaining} bytes.");
                }

                for (uint i = 0; i < boneCount; i++)
                {
                    string boneName = DecodeShiftJisTrimNull(br.ReadBytes(15));
                    uint frame = br.ReadUInt32();
                    float px = SafeFinite(br.ReadSingle());
                    float py = SafeFinite(br.ReadSingle());
                    float pz = SafeFinite(br.ReadSingle());
                    float qx = SafeFinite(br.ReadSingle());
                    float qy = SafeFinite(br.ReadSingle());
                    float qz = SafeFinite(br.ReadSingle());
                    float qw = SafeFinite(br.ReadSingle(), 1f);
                    byte[] interp = br.ReadBytes(64);

                    float time = frame / VmdFps;
                    if (time > maxTime) maxTime = time;

                    Quaternion qUnity = new Quaternion(-qx, qy, -qz, qw);
                    float sq = qUnity.x * qUnity.x + qUnity.y * qUnity.y + qUnity.z * qUnity.z + qUnity.w * qUnity.w;
                    qUnity = (float.IsFinite(sq) && sq > 1e-8f) ? Quaternion.Normalize(qUnity) : Quaternion.identity;

                    var kf = new VmdBoneKeyframe
                    {
                        Frame = frame,
                        TimeSeconds = time,
                        PositionUnity = new Vector3(-px, py, -pz) * VmdUnitToMeters,
                        RotationUnity = qUnity,
                        CurveX = ExtractBoneCurve(interp, 0),
                        CurveY = ExtractBoneCurve(interp, 1),
                        CurveZ = ExtractBoneCurve(interp, 2),
                        CurveR = ExtractBoneCurve(interp, 3)
                    };

                    if (!data.BoneTracks.TryGetValue(boneName, out var list))
                    {
                        list = new List<VmdBoneKeyframe>(32);
                        data.BoneTracks[boneName] = list;
                    }
                    list.Add(kf);
                }

                foreach (var list in data.BoneTracks.Values)
                {
                    SortAndDeduplicateByFrame(list, kf => kf.Frame);
                }
            }

            // 2. Morph Keyframes
            if (ms.Position + 4 <= ms.Length)
            {
                uint morphCount = br.ReadUInt32();
                long remaining = ms.Length - ms.Position;
                if (morphCount > 2_000_000 || (long)morphCount * 23L > remaining)
                {
                    throw new InvalidDataException($"Corrupt VMD morphCount={morphCount} for remaining={remaining} bytes.");
                }

                for (uint i = 0; i < morphCount; i++)
                {
                    string morphName = DecodeShiftJisTrimNull(br.ReadBytes(15));
                    uint frame = br.ReadUInt32();
                    float rawWeight = br.ReadSingle();
                    float weight = float.IsFinite(rawWeight) ? Mathf.Clamp01(rawWeight) : 0f;
                    float time = frame / VmdFps;
                    if (time > maxTime) maxTime = time;

                    if (!data.MorphTracks.TryGetValue(morphName, out var list))
                    {
                        list = new List<VmdMorphKeyframe>(16);
                        data.MorphTracks[morphName] = list;
                    }
                    list.Add(new VmdMorphKeyframe
                    {
                        Frame = frame,
                        TimeSeconds = time,
                        Weight = weight
                    });
                }

                foreach (var list in data.MorphTracks.Values)
                {
                    SortAndDeduplicateByFrame(list, kf => kf.Frame);
                }
            }

            // 3. Camera Keyframes (optional)
            bool sectionsValid = true;
            if (ms.Position + 4 <= ms.Length)
            {
                uint cameraCount = br.ReadUInt32();
                long remaining = ms.Length - ms.Position;
                if (cameraCount <= 1_000_000 && (long)cameraCount * 61L <= remaining)
                {
                    for (uint i = 0; i < cameraCount; i++)
                    {
                        uint frame = br.ReadUInt32();
                        float distance = SafeFinite(br.ReadSingle());
                        float tx = SafeFinite(br.ReadSingle());
                        float ty = SafeFinite(br.ReadSingle());
                        float tz = SafeFinite(br.ReadSingle());
                        float rx = SafeFinite(br.ReadSingle());
                        float ry = SafeFinite(br.ReadSingle());
                        float rz = SafeFinite(br.ReadSingle());
                        byte[] interp = br.ReadBytes(24);
                        uint fov = br.ReadUInt32();
                        byte persp = br.ReadByte();

                        float time = frame / VmdFps;
                        if (time > maxTime) maxTime = time;

                        data.CameraTrack.Add(new VmdCameraKeyframe
                        {
                            Frame = frame,
                            TimeSeconds = time,
                            DistanceMeters = distance * VmdUnitToMeters,
                            TargetPositionUnity = new Vector3(-tx, ty, -tz) * VmdUnitToMeters,
                            EulerDegreesUnity = new Vector3(-rx * Mathf.Rad2Deg, -ry * Mathf.Rad2Deg, rz * Mathf.Rad2Deg),
                            FovDegrees = Mathf.Clamp(fov, 10f, 90f),
                            IsPerspective = persp == 0,
                            CurvePos = ExtractCameraCurve(interp, 0),
                            CurveRot = ExtractCameraCurve(interp, 12),
                            CurveDist = ExtractCameraCurve(interp, 16),
                            CurveFov = ExtractCameraCurve(interp, 20)
                        });
                    }

                    SortAndDeduplicateByFrame(data.CameraTrack, kf => kf.Frame);
                    for (int i = 1; i < data.CameraTrack.Count; i++)
                    {
                        uint deltaFrames = data.CameraTrack[i].Frame - data.CameraTrack[i - 1].Frame;
                        data.CameraTrack[i].IsCutFromPrevious = deltaFrames <= 1;
                    }
                }
                else
                {
                    sectionsValid = false;
                }
            }

            // 4. Light Keyframes (optional, 28 bytes each — skip cleanly to reach Show/IK section)
            if (sectionsValid && ms.Position + 4 <= ms.Length)
            {
                uint lightCount = br.ReadUInt32();
                long remaining = ms.Length - ms.Position;
                if (lightCount <= 1_000_000 && (long)lightCount * 28L <= remaining)
                {
                    ms.Position += (long)lightCount * 28L;
                }
                else
                {
                    sectionsValid = false;
                }
            }

            // 5. Self-Shadow Keyframes (optional, 9 bytes each — skip cleanly)
            if (sectionsValid && ms.Position + 4 <= ms.Length)
            {
                uint shadowCount = br.ReadUInt32();
                long remaining = ms.Length - ms.Position;
                if (shadowCount <= 1_000_000 && (long)shadowCount * 9L <= remaining)
                {
                    ms.Position += (long)shadowCount * 9L;
                }
                else
                {
                    sectionsValid = false;
                }
            }

            // 6. Display / IK Enable-Disable Keyframes (optional)
            if (sectionsValid && ms.Position + 4 <= ms.Length)
            {
                uint showIkCount = br.ReadUInt32();
                if (showIkCount <= 500_000)
                {
                    for (uint i = 0; i < showIkCount; i++)
                    {
                        if (ms.Position + 9 > ms.Length) break;
                        uint frame = br.ReadUInt32();
                        br.ReadByte(); // model show flag
                        uint ikEntryCount = br.ReadUInt32();
                        long rem = ms.Length - ms.Position;
                        if (ikEntryCount > 256 || (long)ikEntryCount * 21L > rem) break;

                        float time = frame / VmdFps;
                        if (time > maxTime) maxTime = time;

                        for (uint k = 0; k < ikEntryCount; k++)
                        {
                            string ikName = DecodeShiftJisTrimNull(br.ReadBytes(20));
                            bool enabled = br.ReadByte() != 0;
                            if (string.IsNullOrEmpty(ikName)) continue;

                            if (!data.IkToggleTracks.TryGetValue(ikName, out var toggles))
                            {
                                toggles = new List<VmdIkToggleKeyframe>(8);
                                data.IkToggleTracks[ikName] = toggles;
                            }
                            toggles.Add(new VmdIkToggleKeyframe
                            {
                                Frame = frame,
                                TimeSeconds = time,
                                Enabled = enabled
                            });
                        }
                    }

                    foreach (var toggles in data.IkToggleTracks.Values)
                    {
                        SortAndDeduplicateByFrame(toggles, kf => kf.Frame);
                    }
                }
            }

            data.DurationSeconds = Mathf.Max(0.1f, maxTime);
            return data;
        }

        private static void SortAndDeduplicateByFrame<T>(List<T> list, Func<T, uint> getFrame)
        {
            int count = list != null ? list.Count : 0;
            if (count <= 1) return;

            var indexed = new (uint frame, int order, T item)[count];
            for (int i = 0; i < count; i++)
            {
                indexed[i] = (getFrame(list[i]), i, list[i]);
            }
            Array.Sort(indexed, (a, b) =>
            {
                int cmp = a.frame.CompareTo(b.frame);
                return cmp != 0 ? cmp : a.order.CompareTo(b.order);
            });

            list.Clear();
            for (int i = 0; i < count; i++)
            {
                // Keep the last keyframe in file order for identical frame numbers (matches MMD behavior)
                if (i + 1 < count && indexed[i].frame == indexed[i + 1].frame)
                {
                    continue;
                }
                list.Add(indexed[i].item);
            }
        }

        public static void EvaluateAtTime(
            VmdMotionData data,
            float timeSeconds,
            float targetLegHeightMeters,
            ref VmdEvaluatedPose output)
        {
            if (data == null) return;
            float t = timeSeconds;
            if (data.DurationSeconds > 1e-4f && t > data.DurationSeconds)
            {
                t = Mathf.Repeat(t, data.DurationSeconds);
            }
            EvaluatePose(data, t, targetLegHeightMeters, ref output);
        }

        public static void EvaluatePose(
            VmdMotionData data,
            float timeSeconds,
            float targetLegHeightMeters,
            ref VmdEvaluatedPose output)
        {
            if (data == null) return;
            output.BoneLocalRotationsCharSpace.Clear();
            output.VrmExpressionWeights.Clear();
            output.HasMorphValues = false;

            float legScale = targetLegHeightMeters > 0.25f
                ? Mathf.Clamp(targetLegHeightMeters / StandardMmdLegHeightMeters, 0.5f, 1.6f)
                : 1.0f;

            // Evaluate root hierarchy: 全ての親 -> センター -> グルーブ -> 腰 -> 下半身
            SampleBone(data, "全ての親", timeSeconds, out Vector3 rootPos, out Quaternion rootRot);
            SampleBone(data, "センター", timeSeconds, out Vector3 centerPos, out Quaternion centerRot);
            SampleBone(data, "グルーブ", timeSeconds, out Vector3 groovePos, out Quaternion grooveRot);
            SampleBone(data, "腰", timeSeconds, out Vector3 waistPos, out Quaternion waistRot);
            SampleBone(data, "下半身", timeSeconds, out Vector3 lowerPos, out Quaternion lowerRot);

            Vector3 hipsDelta = rootPos + rootRot * (centerPos + centerRot * (groovePos + grooveRot * (waistPos + waistRot * lowerPos)));
            output.HipsOffsetUnity = hipsDelta * legScale;
            output.RootPositionCharSpace = rootPos * legScale;
            output.RootRotationCharSpace = Quaternion.Normalize(rootRot);

            Quaternion waistWorldRot = Quaternion.Normalize(rootRot * centerRot * grooveRot * waistRot);
            Quaternion hipsWorldRot = Quaternion.Normalize(waistWorldRot * lowerRot);
            output.BoneLocalRotationsCharSpace[HumanBodyBones.Hips] = hipsWorldRot;

            // Compensate Spine by inverse(lowerRot) so lowerBody tilt does not double-rotate UpperBody
            SampleBone(data, "上半身", timeSeconds, out _, out Quaternion upperRot);
            Quaternion invLower = Quaternion.Inverse(lowerRot);
            output.BoneLocalRotationsCharSpace[HumanBodyBones.Spine] = Quaternion.Normalize(invLower * upperRot);

            // Handle Chest vs UpperChest (MMD 上半身2) cleanly
            if (data.BoneTracks.ContainsKey("上半身2"))
            {
                SampleBone(data, "上半身2", timeSeconds, out _, out Quaternion upper2Rot);
                output.BoneLocalRotationsCharSpace[HumanBodyBones.Chest] = upper2Rot;
                output.BoneLocalRotationsCharSpace[HumanBodyBones.UpperChest] = Quaternion.identity;
            }

            foreach (var kvp in MmdDirectHumanoidBoneMap)
            {
                if (kvp.Key == "上半身" || kvp.Key == "上半身2") continue;
                if (data.BoneTracks.ContainsKey(kvp.Key))
                {
                    SampleBone(data, kvp.Key, timeSeconds, out _, out Quaternion q);
                    output.BoneLocalRotationsCharSpace[kvp.Value] = q;
                }
            }

            // Composite optional MMD deform/twist bones (D/EX/捩) when authored
            CompositeOptionalAdditiveBone(data, "左足D", HumanBodyBones.LeftUpperLeg, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "右足D", HumanBodyBones.RightUpperLeg, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "左ひざD", HumanBodyBones.LeftLowerLeg, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "右ひざD", HumanBodyBones.RightLowerLeg, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "左足首D", HumanBodyBones.LeftFoot, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "右足首D", HumanBodyBones.RightFoot, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "左足先EX", HumanBodyBones.LeftToes, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "右足先EX", HumanBodyBones.RightToes, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "左腕捩", HumanBodyBones.LeftUpperArm, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "右腕捩", HumanBodyBones.RightUpperArm, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "左手捩", HumanBodyBones.LeftLowerArm, timeSeconds, output.BoneLocalRotationsCharSpace);
            CompositeOptionalAdditiveBone(data, "右手捩", HumanBodyBones.RightLowerArm, timeSeconds, output.BoneLocalRotationsCharSpace);

            // Evaluate full MMD Foot IK (左足ＩＫ / 右足ＩＫ) + Toe IK (左つま先ＩＫ / 右つま先ＩＫ)
            output.LeftFootIk = EvaluateFootIkSide(
                data,
                "左足ＩＫ", "左足IK",
                "左足ＩＫ親", "左足IK親",
                "左つま先ＩＫ", "左つま先IK",
                timeSeconds,
                legScale,
                output.RootRotationCharSpace);
            output.RightFootIk = EvaluateFootIkSide(
                data,
                "右足ＩＫ", "右足IK",
                "右足ＩＫ親", "右足IK親",
                "右つま先ＩＫ", "右つま先IK",
                timeSeconds,
                legScale,
                output.RootRotationCharSpace);

            // Combine 両目 if present onto both eyes
            if (data.BoneTracks.ContainsKey("両目"))
            {
                SampleBone(data, "両目", timeSeconds, out _, out Quaternion bothEyeRot);
                output.BoneLocalRotationsCharSpace[HumanBodyBones.LeftEye] = bothEyeRot;
                output.BoneLocalRotationsCharSpace[HumanBodyBones.RightEye] = bothEyeRot;
            }

            // Morphs -> VRM expressions
            foreach (var kvp in data.MorphTracks)
            {
                if (!MmdMorphToVrmMap.TryGetValue(kvp.Key, out string vrmExpr)) continue;
                float w = SampleMorphList(kvp.Value, timeSeconds);
                if (output.VrmExpressionWeights.TryGetValue(vrmExpr, out float existing))
                {
                    output.VrmExpressionWeights[vrmExpr] = Mathf.Max(existing, w);
                }
                else
                {
                    output.VrmExpressionWeights[vrmExpr] = w;
                }
                output.HasMorphValues = true;
            }
        }

        public static bool TryEvaluateCamera(VmdMotionData data, float timeSeconds, out VmdEvaluatedCamera cam)
        {
            cam = default;
            if (data == null || data.CameraTrack.Count == 0) return false;

            if (data.DurationSeconds > 1e-4f && timeSeconds > data.DurationSeconds)
            {
                timeSeconds = Mathf.Repeat(timeSeconds, data.DurationSeconds);
            }

            var list = data.CameraTrack;
            if (list.Count == 1 || timeSeconds <= list[0].TimeSeconds)
            {
                cam = BuildCameraFromKey(list[0], isCut: list[0].IsCutFromPrevious, keyIndex: 0);
                return true;
            }
            int last = list.Count - 1;
            if (timeSeconds >= list[last].TimeSeconds)
            {
                cam = BuildCameraFromKey(list[last], isCut: list[last].IsCutFromPrevious, keyIndex: last);
                return true;
            }

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (list[mid].TimeSeconds <= timeSeconds) lo = mid;
                else hi = mid;
            }

            VmdCameraKeyframe a = list[lo];
            VmdCameraKeyframe b = list[hi];
            if (b.IsCutFromPrevious)
            {
                cam = BuildCameraFromKey(a, isCut: a.IsCutFromPrevious, keyIndex: lo);
                return true;
            }

            float span = b.TimeSeconds - a.TimeSeconds;
            float u = span > 1e-5f ? Mathf.Clamp01((timeSeconds - a.TimeSeconds) / span) : 0f;

            float tPos = EvaluateCubicBezierY(b.CurvePos, u);
            float tRot = EvaluateCubicBezierY(b.CurveRot, u);
            float tDist = EvaluateCubicBezierY(b.CurveDist, u);
            float tFov = EvaluateCubicBezierY(b.CurveFov, u);

            Vector3 target = Vector3.Lerp(a.TargetPositionUnity, b.TargetPositionUnity, tPos);
            float dist = Mathf.Lerp(a.DistanceMeters, b.DistanceMeters, tDist);
            float fov = Mathf.Lerp(a.FovDegrees, b.FovDegrees, tFov);
            Quaternion qA = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(a.EulerDegreesUnity);
            Quaternion qB = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(b.EulerDegreesUnity);
            Quaternion rot = Quaternion.Slerp(qA, qB, tRot);

            Vector3 pos = target + rot * new Vector3(0f, 0f, dist);
            cam = new VmdEvaluatedCamera
            {
                Target = target,
                Position = pos,
                Rotation = Quaternion.LookRotation((target - pos).sqrMagnitude > 1e-6f ? (target - pos).normalized : Vector3.back, rot * Vector3.up),
                Fov = fov,
                IsCut = a.IsCutFromPrevious,
                KeyframeIndex = lo
            };
            return true;
        }

        private static VmdEvaluatedCamera BuildCameraFromKey(VmdCameraKeyframe k, bool isCut, int keyIndex)
        {
            Quaternion rot = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(k.EulerDegreesUnity);
            Vector3 pos = k.TargetPositionUnity + rot * new Vector3(0f, 0f, k.DistanceMeters);
            return new VmdEvaluatedCamera
            {
                Target = k.TargetPositionUnity,
                Position = pos,
                Rotation = Quaternion.LookRotation((k.TargetPositionUnity - pos).sqrMagnitude > 1e-6f ? (k.TargetPositionUnity - pos).normalized : Vector3.back, rot * Vector3.up),
                Fov = k.FovDegrees,
                IsCut = isCut,
                KeyframeIndex = keyIndex
            };
        }

        public static bool IsIkEnabledAtTime(VmdMotionData data, string primaryIkName, string altIkName, float timeSeconds)
        {
            if (data == null || data.IkToggleTracks.Count == 0) return true;
            if (!data.IkToggleTracks.TryGetValue(primaryIkName, out var list) || list == null || list.Count == 0)
            {
                if (string.IsNullOrEmpty(altIkName) ||
                    !data.IkToggleTracks.TryGetValue(altIkName, out list) || list == null || list.Count == 0)
                {
                    return true;
                }
            }

            if (timeSeconds < list[0].TimeSeconds) return true;
            int last = list.Count - 1;
            if (timeSeconds >= list[last].TimeSeconds) return list[last].Enabled;

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (list[mid].TimeSeconds <= timeSeconds) lo = mid;
                else hi = mid;
            }
            return list[lo].Enabled;
        }

        private static VmdFootIkTarget EvaluateFootIkSide(
            VmdMotionData data,
            string footIkPrimary,
            string footIkAlt,
            string ikParentPrimary,
            string ikParentAlt,
            string toeIkPrimary,
            string toeIkAlt,
            float timeSeconds,
            float legScale,
            Quaternion rootRot)
        {
            var result = new VmdFootIkTarget
            {
                Active = false,
                AnkleOffsetCharSpace = Vector3.zero,
                AnkleRotationCharSpace = Quaternion.identity,
                HasToeIk = false,
                ToeLocalOffsetCharSpace = Vector3.zero,
                ToeRotationCharSpace = Quaternion.identity
            };

            bool hasFootTrack = TrySampleBoneAlias(data, footIkPrimary, footIkAlt, timeSeconds, out Vector3 ikPos, out Quaternion ikRot);
            bool hasParentTrack = TrySampleBoneAlias(data, ikParentPrimary, ikParentAlt, timeSeconds, out Vector3 ikParPos, out Quaternion ikParRot);
            bool hasToeTrack = TrySampleBoneAlias(data, toeIkPrimary, toeIkAlt, timeSeconds, out Vector3 toePos, out Quaternion toeRot);

            bool footEnabled = (hasFootTrack || hasParentTrack) && IsIkEnabledAtTime(data, footIkPrimary, footIkAlt, timeSeconds);
            if (!footEnabled)
            {
                return result;
            }

            result.Active = true;
            result.AnkleOffsetCharSpace = (ikParPos + ikParRot * ikPos) * legScale;
            result.AnkleRotationCharSpace = Quaternion.Normalize(rootRot * ikParRot * ikRot);

            bool toeEnabled = hasToeTrack && IsIkEnabledAtTime(data, toeIkPrimary, toeIkAlt, timeSeconds);
            if (toeEnabled)
            {
                result.HasToeIk = true;
                result.ToeLocalOffsetCharSpace = toePos * legScale;
                result.ToeRotationCharSpace = Quaternion.Normalize(toeRot);
            }

            return result;
        }

        private static bool TrySampleBoneAlias(
            VmdMotionData data,
            string primaryName,
            string altName,
            float timeSeconds,
            out Vector3 pos,
            out Quaternion rot)
        {
            if (data.BoneTracks.ContainsKey(primaryName))
            {
                SampleBone(data, primaryName, timeSeconds, out pos, out rot);
                return true;
            }
            if (!string.IsNullOrEmpty(altName) && data.BoneTracks.ContainsKey(altName))
            {
                SampleBone(data, altName, timeSeconds, out pos, out rot);
                return true;
            }
            pos = Vector3.zero;
            rot = Quaternion.identity;
            return false;
        }

        private static void CompositeOptionalAdditiveBone(
            VmdMotionData data,
            string mmdBoneName,
            HumanBodyBones targetBone,
            float timeSeconds,
            Dictionary<HumanBodyBones, Quaternion> boneMap)
        {
            if (!data.BoneTracks.ContainsKey(mmdBoneName)) return;
            SampleBone(data, mmdBoneName, timeSeconds, out _, out Quaternion addRot);
            if (boneMap.TryGetValue(targetBone, out Quaternion existing))
            {
                boneMap[targetBone] = Quaternion.Normalize(existing * addRot);
            }
            else
            {
                boneMap[targetBone] = addRot;
            }
        }

        public static bool IsLinearCurve(Vector4 p)
        {
            return Mathf.Abs(p.x - p.y) < 0.01f && Mathf.Abs(p.z - p.w) < 0.01f;
        }

        private static void SampleBone(VmdMotionData data, string boneName, float time, out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            if (!data.BoneTracks.TryGetValue(boneName, out var list) || list == null || list.Count == 0)
            {
                return;
            }
            if (list.Count == 1 || time <= list[0].TimeSeconds)
            {
                pos = list[0].PositionUnity;
                rot = list[0].RotationUnity;
                return;
            }
            int last = list.Count - 1;
            if (time >= list[last].TimeSeconds)
            {
                pos = list[last].PositionUnity;
                rot = list[last].RotationUnity;
                return;
            }

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (list[mid].TimeSeconds <= time) lo = mid;
                else hi = mid;
            }

            VmdBoneKeyframe a = list[lo];
            VmdBoneKeyframe b = list[hi];
            float span = b.TimeSeconds - a.TimeSeconds;
            float u = span > 1e-5f ? Mathf.Clamp01((time - a.TimeSeconds) / span) : 0f;

            bool useCubicNeighbors = list.Count >= 3;
            VmdBoneKeyframe prev = useCubicNeighbors && lo > 0 ? list[lo - 1] : a;
            VmdBoneKeyframe next = useCubicNeighbors && hi < last ? list[hi + 1] : b;

            float px = useCubicNeighbors && IsLinearCurve(b.CurveX)
                ? MotionSplineMath.EvaluateMonotoneHermite(
                    prev.PositionUnity.x, a.PositionUnity.x, b.PositionUnity.x, next.PositionUnity.x,
                    prev.TimeSeconds, a.TimeSeconds, b.TimeSeconds, next.TimeSeconds, u)
                : Mathf.Lerp(a.PositionUnity.x, b.PositionUnity.x, EvaluateCubicBezierY(b.CurveX, u));

            float py = useCubicNeighbors && IsLinearCurve(b.CurveY)
                ? MotionSplineMath.EvaluateMonotoneHermite(
                    prev.PositionUnity.y, a.PositionUnity.y, b.PositionUnity.y, next.PositionUnity.y,
                    prev.TimeSeconds, a.TimeSeconds, b.TimeSeconds, next.TimeSeconds, u)
                : Mathf.Lerp(a.PositionUnity.y, b.PositionUnity.y, EvaluateCubicBezierY(b.CurveY, u));

            float pz = useCubicNeighbors && IsLinearCurve(b.CurveZ)
                ? MotionSplineMath.EvaluateMonotoneHermite(
                    prev.PositionUnity.z, a.PositionUnity.z, b.PositionUnity.z, next.PositionUnity.z,
                    prev.TimeSeconds, a.TimeSeconds, b.TimeSeconds, next.TimeSeconds, u)
                : Mathf.Lerp(a.PositionUnity.z, b.PositionUnity.z, EvaluateCubicBezierY(b.CurveZ, u));

            pos = new Vector3(px, py, pz);

            if (useCubicNeighbors && IsLinearCurve(b.CurveR))
            {
                rot = MotionSplineMath.EvaluateCubicSquad(
                    prev.RotationUnity, a.RotationUnity, b.RotationUnity, next.RotationUnity,
                    prev.TimeSeconds, a.TimeSeconds, b.TimeSeconds, next.TimeSeconds, u);
            }
            else
            {
                float tr = EvaluateCubicBezierY(b.CurveR, u);
                rot = Quaternion.Slerp(a.RotationUnity, b.RotationUnity, tr);
            }
        }

        private static float SampleMorphList(List<VmdMorphKeyframe> list, float time)
        {
            if (list == null || list.Count == 0) return 0f;
            if (list.Count == 1 || time <= list[0].TimeSeconds) return list[0].Weight;
            int last = list.Count - 1;
            if (time >= list[last].TimeSeconds) return list[last].Weight;

            int lo = 0;
            int hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (list[mid].TimeSeconds <= time) lo = mid;
                else hi = mid;
            }

            float span = list[hi].TimeSeconds - list[lo].TimeSeconds;
            float u = span > 1e-5f ? Mathf.Clamp01((time - list[lo].TimeSeconds) / span) : 0f;
            return Mathf.Lerp(list[lo].Weight, list[hi].Weight, u);
        }

        public static float EvaluateCubicBezierY(Vector4 p, float xTarget)
        {
            if (xTarget <= 0f) return 0f;
            if (xTarget >= 1f) return 1f;
            // Fast path for linear curves (20,20,107,107)
            if (Mathf.Abs(p.x - p.y) < 0.01f && Mathf.Abs(p.z - p.w) < 0.01f)
            {
                return xTarget;
            }

            float lo = 0f;
            float hi = 1f;
            float s = xTarget;
            for (int i = 0; i < 10; i++)
            {
                float inv = 1f - s;
                float bx = 3f * inv * inv * s * p.x + 3f * inv * s * s * p.z + s * s * s;
                if (Mathf.Abs(bx - xTarget) < 1e-4f) break;
                if (bx < xTarget) lo = s;
                else hi = s;
                s = 0.5f * (lo + hi);
            }
            float invS = 1f - s;
            return Mathf.Clamp01(3f * invS * invS * s * p.y + 3f * invS * s * s * p.w + s * s * s);
        }

        private static Vector4 ExtractBoneCurve(byte[] interp64, int axisIdx)
        {
            if (interp64 == null || interp64.Length < 16) return new Vector4(0.15f, 0.15f, 0.85f, 0.85f);
            float x1 = interp64[axisIdx] / 127.0f;
            float y1 = interp64[4 + axisIdx] / 127.0f;
            float x2 = interp64[8 + axisIdx] / 127.0f;
            float y2 = interp64[12 + axisIdx] / 127.0f;
            return new Vector4(x1, y1, x2, y2);
        }

        private static Vector4 ExtractCameraCurve(byte[] interp24, int offset)
        {
            if (interp24 == null || interp24.Length < offset + 4) return new Vector4(0.15f, 0.15f, 0.85f, 0.85f);
            float x1 = interp24[offset] / 127.0f;
            float x2 = interp24[offset + 1] / 127.0f;
            float y1 = interp24[offset + 2] / 127.0f;
            float y2 = interp24[offset + 3] / 127.0f;
            return new Vector4(x1, y1, x2, y2);
        }

        public static string DecodeShiftJisTrimNull(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return string.Empty;
            int len = 0;
            while (len < raw.Length && raw[len] != 0) len++;
            if (len == 0) return string.Empty;

            var sbHex = new StringBuilder(len * 2);
            for (int i = 0; i < len; i++)
            {
                sbHex.Append(raw[i].ToString("X2"));
            }
            if (ShiftJisHexFallback.TryGetValue(sbHex.ToString(), out string mapped))
            {
                return mapped;
            }

            Encoding sjis = GetShiftJisEncoding();
            if (sjis != null)
            {
                try
                {
                    return sjis.GetString(raw, 0, len);
                }
                catch (DecoderFallbackException)
                {
                    // Fall through to ASCII
                }
                catch (ArgumentException)
                {
                    // Fall through to ASCII
                }
            }
            return Encoding.ASCII.GetString(raw, 0, len);
        }

        private static string DecodeAsciiTrimNull(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return string.Empty;
            int len = 0;
            while (len < raw.Length && raw[len] != 0) len++;
            return Encoding.ASCII.GetString(raw, 0, len);
        }

        private static Encoding GetShiftJisEncoding()
        {
            if (_checkedShiftJis) return _cachedShiftJis;
            _checkedShiftJis = true;
            try
            {
                _cachedShiftJis = Encoding.GetEncoding(932);
                return _cachedShiftJis;
            }
            catch (Exception)
            {
                // Try registering System.Text.CodePagesEncodingProvider if available in runtime
                try
                {
                    Type providerType = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages");
                    if (providerType != null)
                    {
                        var prop = providerType.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        if (prop?.GetValue(null) is EncodingProvider provider)
                        {
                            Encoding.RegisterProvider(provider);
                            _cachedShiftJis = Encoding.GetEncoding(932);
                        }
                    }
                }
                catch (Exception)
                {
                    _cachedShiftJis = null;
                }
            }
            return _cachedShiftJis;
        }
    }
}
