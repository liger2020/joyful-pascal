using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum DeskWindow3DMode
    {
        Off = 0,
        OffAxis2DWindow = 1,
        SideBySideStereo = 2,
        AnaglyphPreview = 3,
        AutoLightField = 4
    }

    public enum DeskWindowInputSource
    {
        MouseSubtleFallback = 0,
        WebcamHeadTrack = 1,
        PhoneTiltGyro = 2
    }

    public enum StereoDisplayKind
    {
        Standard2D = 0,
        SideBySide3D = 1,
        AutostereoscopicLightField = 2
    }

    [Serializable]
    public struct StereoDisplayCapability
    {
        public StereoDisplayKind DisplayKind;
        public string DisplayName;
        public float PhysicalWidthMeters;
        public float PhysicalHeightMeters;
        public bool SupportsNativeStereo;
        public DeskWindow3DMode RecommendedMode;

        public static StereoDisplayCapability StandardDesktopDefault() => new StereoDisplayCapability
        {
            DisplayKind = StereoDisplayKind.Standard2D,
            DisplayName = "Standard 2D Monitor",
            PhysicalWidthMeters = 0.53f,
            PhysicalHeightMeters = 0.30f,
            SupportsNativeStereo = false,
            RecommendedMode = DeskWindow3DMode.OffAxis2DWindow
        };
    }

    [Serializable]
    public struct ViewerHeadPose
    {
        public float X;
        public float Y;
        public float Z;
        public float YawDeg;
        public float PitchDeg;
        public float RollDeg;
        public float Confidence01;
        public long TimestampMs;
        public bool IsValid;

        public static ViewerHeadPose Neutral(long timestampMs = 0L) => new ViewerHeadPose
        {
            X = 0f,
            Y = 0f,
            Z = DeskWindow3DSolver.DefaultNominalDistanceMeters,
            YawDeg = 0f,
            PitchDeg = 0f,
            RollDeg = 0f,
            Confidence01 = 1f,
            TimestampMs = timestampMs,
            IsValid = true
        };
    }

    [Serializable]
    public sealed class DeskWindow3DPreferences
    {
        public bool enabled;
        public int mode = (int)DeskWindow3DMode.OffAxis2DWindow;
        public int inputSource = (int)DeskWindowInputSource.MouseSubtleFallback;
        public float depthStrength01 = 0.65f;
        public float comfortIpdMm = 50f;
        public float neutralHeadX;
        public float neutralHeadY;
        public float neutralHeadZ = DeskWindow3DSolver.DefaultNominalDistanceMeters;
        public bool useCpuWebcamOnTightVram = true;

        public DeskWindow3DMode ModeEnum
        {
            get => DeskWindow3DSolver.SanitizeMode((DeskWindow3DMode)mode);
            set => mode = (int)DeskWindow3DSolver.SanitizeMode(value);
        }

        public DeskWindowInputSource InputSourceEnum
        {
            get => DeskWindow3DSolver.SanitizeInputSource((DeskWindowInputSource)inputSource);
            set => inputSource = (int)DeskWindow3DSolver.SanitizeInputSource(value);
        }

        public DeskWindow3DPreferences Clone() => new DeskWindow3DPreferences
        {
            enabled = enabled,
            mode = (int)ModeEnum,
            inputSource = (int)InputSourceEnum,
            depthStrength01 = DeskWindow3DSolver.SanitizeDepthStrength(depthStrength01),
            comfortIpdMm = DeskWindow3DSolver.SanitizeComfortIpdMm(comfortIpdMm),
            neutralHeadX = DeskWindow3DSolver.SanitizeFinite(neutralHeadX, -0.35f, 0.35f, 0f),
            neutralHeadY = DeskWindow3DSolver.SanitizeFinite(neutralHeadY, -0.25f, 0.25f, 0f),
            neutralHeadZ = DeskWindow3DSolver.SanitizeFinite(neutralHeadZ, DeskWindow3DSolver.MinEyeDistanceMeters, DeskWindow3DSolver.MaxEyeDistanceMeters, DeskWindow3DSolver.DefaultNominalDistanceMeters),
            useCpuWebcamOnTightVram = useCpuWebcamOnTightVram
        };

        public static DeskWindow3DPreferences Sanitize(DeskWindow3DPreferences src)
        {
            return src == null ? new DeskWindow3DPreferences() : src.Clone();
        }
    }

    public readonly struct KooimaFrustumResult
    {
        public readonly bool IsActive;
        public readonly float Left;
        public readonly float Right;
        public readonly float Bottom;
        public readonly float Top;
        public readonly float Near;
        public readonly float Far;
        public readonly Vector3 EyeOffsetLocal;
        public readonly Matrix4x4 ProjectionMatrix;
        public readonly float EffectiveVirtualIpdMeters;
        public readonly float DisparityScreenFraction;
        public readonly bool IsDisparityClamped;

        public KooimaFrustumResult(
            bool isActive,
            float left,
            float right,
            float bottom,
            float top,
            float near,
            float far,
            Vector3 eyeOffsetLocal,
            Matrix4x4 projectionMatrix,
            float effectiveVirtualIpdMeters = 0f,
            float disparityScreenFraction = 0f,
            bool isDisparityClamped = false)
        {
            IsActive = isActive;
            Left = left;
            Right = right;
            Bottom = bottom;
            Top = top;
            Near = near;
            Far = far;
            EyeOffsetLocal = eyeOffsetLocal;
            ProjectionMatrix = projectionMatrix;
            EffectiveVirtualIpdMeters = effectiveVirtualIpdMeters;
            DisparityScreenFraction = disparityScreenFraction;
            IsDisparityClamped = isDisparityClamped;
        }
    }

    public readonly struct StereoKooimaPairResult
    {
        public readonly KooimaFrustumResult LeftEye;
        public readonly KooimaFrustumResult RightEye;
        public readonly float ClampedPhysicalIpdMeters;
        public readonly float EffectiveVirtualIpdMeters;
        public readonly float DisparityScreenFraction;
        public readonly bool IsDisparityClamped;

        public StereoKooimaPairResult(
            KooimaFrustumResult leftEye,
            KooimaFrustumResult rightEye,
            float clampedPhysicalIpdMeters,
            float effectiveVirtualIpdMeters,
            float disparityScreenFraction,
            bool isDisparityClamped)
        {
            LeftEye = leftEye;
            RightEye = rightEye;
            ClampedPhysicalIpdMeters = clampedPhysicalIpdMeters;
            EffectiveVirtualIpdMeters = effectiveVirtualIpdMeters;
            DisparityScreenFraction = disparityScreenFraction;
            IsDisparityClamped = isDisparityClamped;
        }
    }

    public struct DeskWindow3DEffectiveState
    {
        public bool IsActive;
        public DeskWindow3DMode RequestedMode;
        public DeskWindow3DMode EffectiveMode;
        public DeskWindowInputSource InputSource;
        public ViewerHeadPose FilteredHeadPose;
        public float DepthStrength01;
        public float ComfortIpdMeters;
        public float LateralScale01;
        public bool IsYielded;
        public string YieldReason;
        public StereoDisplayCapability DisplayCapability;
    }

    /// <summary>
    /// Pure deterministic Kooima generalized off-axis perspective &amp; comfort stereo math engine
    /// for Roadmap #21 (F1) Head-Tracked 3D Desk Window &amp; Optional Light-Field Parallax.
    /// Mirrored 1:1 in Android Kotlin (DeskWindow3DEngine.kt), WebGL2 Three.js (deskWindowParallax.js),
    /// and Python golden contract tests (tests/golden/f1_desk_window_3d_vectors.json).
    /// </summary>
    public static class DeskWindow3DSolver
    {
        public const float MaxHeadOffsetXMeters = 0.35f;
        public const float MaxHeadOffsetYMeters = 0.25f;
        public const float MinEyeDistanceMeters = 0.25f;
        public const float MaxEyeDistanceMeters = 1.50f;
        public const float DefaultNominalDistanceMeters = 0.60f;
        public const float MinAspect = 0.35f;
        public const float MaxAspect = 4.0f;
        public const float MinFovDeg = 12f;
        public const float MaxFovDeg = 90f;
        public const float MinIpdMeters = 0.025f;
        public const float MaxIpdMeters = 0.065f;
        public const float DefaultIpdMeters = 0.050f;
        public const float MaxScreenDisparityFraction = 0.025f;
        public const float DisparityReferenceDepthRatio = 0.35f / 1.35f;
        public const float HoloChalkParallaxScale = 0.50f;
        public const float MaxVirtualShiftFractionX = 0.72f;
        public const float MaxVirtualShiftFractionY = 0.65f;
        public const float MouseMaxShiftXMeters = 0.14f;
        public const float MouseMaxShiftYMeters = 0.10f;
        public const float PhoneTiltMaxShiftXMeters = 0.13f;
        public const float PhoneTiltMaxShiftYMeters = 0.09f;

        public static float SanitizeFinite(float v, float min, float max, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        public static float SanitizeDepthStrength(float v) => SanitizeFinite(v, 0f, 1f, 0.65f);

        public static float SanitizeComfortIpdMm(float mm) => SanitizeFinite(mm, MinIpdMeters * 1000f, MaxIpdMeters * 1000f, DefaultIpdMeters * 1000f);

        public static float SanitizeComfortIpdMeters(float meters) => SanitizeFinite(meters, MinIpdMeters, MaxIpdMeters, DefaultIpdMeters);

        public static DeskWindow3DMode SanitizeMode(DeskWindow3DMode mode)
        {
            return mode >= DeskWindow3DMode.Off && mode <= DeskWindow3DMode.AutoLightField
                ? mode
                : DeskWindow3DMode.Off;
        }

        public static DeskWindowInputSource SanitizeInputSource(DeskWindowInputSource src)
        {
            return src >= DeskWindowInputSource.MouseSubtleFallback && src <= DeskWindowInputSource.PhoneTiltGyro
                ? src
                : DeskWindowInputSource.MouseSubtleFallback;
        }

        public static DeskWindow3DMode ResolveEffectiveMode(
            DeskWindow3DMode requested,
            in StereoDisplayCapability capability)
        {
            DeskWindow3DMode safeReq = SanitizeMode(requested);
            if (safeReq == DeskWindow3DMode.Off) return DeskWindow3DMode.Off;
            if (safeReq == DeskWindow3DMode.AutoLightField)
            {
                if (capability.SupportsNativeStereo &&
                    (capability.DisplayKind == StereoDisplayKind.AutostereoscopicLightField ||
                     capability.DisplayKind == StereoDisplayKind.SideBySide3D))
                {
                    return DeskWindow3DMode.SideBySideStereo;
                }
                return DeskWindow3DMode.OffAxis2DWindow;
            }
            return safeReq;
        }

        public static ViewerHeadPose SolveMouseFallbackHeadPose(
            float cursorNormX,
            float cursorNormY,
            long timestampMs = 0L)
        {
            float nx = SanitizeFinite(cursorNormX, -1f, 1f, 0f);
            float ny = SanitizeFinite(cursorNormY, -1f, 1f, 0f);
            return new ViewerHeadPose
            {
                X = nx * MouseMaxShiftXMeters,
                Y = ny * MouseMaxShiftYMeters,
                Z = DefaultNominalDistanceMeters,
                YawDeg = 0f,
                PitchDeg = 0f,
                RollDeg = 0f,
                Confidence01 = 1f,
                TimestampMs = timestampMs,
                IsValid = true
            };
        }

        public static ViewerHeadPose SolvePhoneTiltHeadPose(
            float tiltX,
            float tiltY,
            float neutralTiltX = 0f,
            float neutralTiltY = 0f,
            long timestampMs = 0L)
        {
            float nx = SanitizeFinite(tiltX - SanitizeFinite(neutralTiltX, -1f, 1f, 0f), -1f, 1f, 0f);
            float ny = SanitizeFinite(tiltY - SanitizeFinite(neutralTiltY, -1f, 1f, 0f), -1f, 1f, 0f);
            return new ViewerHeadPose
            {
                X = nx * PhoneTiltMaxShiftXMeters,
                Y = ny * PhoneTiltMaxShiftYMeters,
                Z = DefaultNominalDistanceMeters,
                YawDeg = 0f,
                PitchDeg = 0f,
                RollDeg = 0f,
                Confidence01 = 1f,
                TimestampMs = timestampMs,
                IsValid = true
            };
        }

        public static ViewerHeadPose SanitizeHeadPose(
            in ViewerHeadPose raw,
            float neutralX,
            float neutralY,
            float neutralZ,
            float depthStrength01,
            float lateralScale01 = 1f)
        {
            float strength = SanitizeDepthStrength(depthStrength01);
            float latScale = SanitizeFinite(lateralScale01, 0f, 1f, 1f);
            float effLat = strength * latScale;

            float safeNeuX = SanitizeFinite(neutralX, -MaxHeadOffsetXMeters, MaxHeadOffsetXMeters, 0f);
            float safeNeuY = SanitizeFinite(neutralY, -MaxHeadOffsetYMeters, MaxHeadOffsetYMeters, 0f);
            float safeNeuZ = SanitizeFinite(neutralZ, MinEyeDistanceMeters, MaxEyeDistanceMeters, DefaultNominalDistanceMeters);

            if (!raw.IsValid)
            {
                return ViewerHeadPose.Neutral(raw.TimestampMs);
            }

            float rawX = SanitizeFinite(raw.X, -MaxHeadOffsetXMeters, MaxHeadOffsetXMeters, safeNeuX);
            float rawY = SanitizeFinite(raw.Y, -MaxHeadOffsetYMeters, MaxHeadOffsetYMeters, safeNeuY);
            float rawZ = SanitizeFinite(raw.Z, MinEyeDistanceMeters, MaxEyeDistanceMeters, safeNeuZ);

            float dx = SanitizeFinite((rawX - safeNeuX) * effLat, -MaxHeadOffsetXMeters, MaxHeadOffsetXMeters, 0f);
            float dy = SanitizeFinite((rawY - safeNeuY) * effLat, -MaxHeadOffsetYMeters, MaxHeadOffsetYMeters, 0f);
            float dz = SanitizeFinite(
                DefaultNominalDistanceMeters + (rawZ - safeNeuZ) * strength,
                MinEyeDistanceMeters,
                MaxEyeDistanceMeters,
                DefaultNominalDistanceMeters);

            return new ViewerHeadPose
            {
                X = dx,
                Y = dy,
                Z = dz,
                YawDeg = SanitizeFinite(raw.YawDeg, -45f, 45f, 0f),
                PitchDeg = SanitizeFinite(raw.PitchDeg, -35f, 35f, 0f),
                RollDeg = SanitizeFinite(raw.RollDeg, -30f, 30f, 0f),
                Confidence01 = SanitizeFinite(raw.Confidence01, 0f, 1f, 1f),
                TimestampMs = raw.TimestampMs,
                IsValid = true
            };
        }

        /// <summary>
        /// Computes Kooima generalized off-axis perspective frustum bounds, camera-local eye offset,
        /// and Unity projection matrix pinned to a virtual screen plane at <paramref name="convergenceDistanceMeters"/>.
        /// At neutral viewer pose (0, 0, 0.60m), returns the exact symmetric perspective matrix for (fov, aspect, near, far).
        /// </summary>
        public static KooimaFrustumResult SolveOffAxisFrustum(
            float headOffsetXMeters,
            float headOffsetYMeters,
            float eyeDistanceMeters,
            float baseFovDeg,
            float aspect,
            float nearClip,
            float farClip,
            float convergenceDistanceMeters,
            float additionalVirtualEyeShiftX = 0f,
            float effectiveVirtualIpdMeters = 0f,
            float disparityScreenFraction = 0f,
            bool isDisparityClamped = false)
        {
            float safeFov = SanitizeFinite(baseFovDeg, MinFovDeg, MaxFovDeg, 28f);
            float safeAspect = SanitizeFinite(aspect, MinAspect, MaxAspect, 16f / 9f);
            float safeNear = SanitizeFinite(nearClip, 0.01f, 2.0f, 0.05f);
            float safeFar = SanitizeFinite(farClip, safeNear + 1f, 1000f, 100f);
            float safeConv = SanitizeFinite(convergenceDistanceMeters, Mathf.Max(0.35f, safeNear + 0.20f), 10f, 1.5f);

            float dx = SanitizeFinite(headOffsetXMeters, -MaxHeadOffsetXMeters, MaxHeadOffsetXMeters, 0f);
            float dy = SanitizeFinite(headOffsetYMeters, -MaxHeadOffsetYMeters, MaxHeadOffsetYMeters, 0f);
            float minSafeEyeZ = Mathf.Max(MinEyeDistanceMeters, safeNear + 0.15f);
            float d = SanitizeFinite(eyeDistanceMeters, minSafeEyeZ, MaxEyeDistanceMeters, DefaultNominalDistanceMeters);

            float halfH = safeConv * Mathf.Tan(safeFov * 0.5f * Mathf.Deg2Rad);
            float halfW = halfH * safeAspect;

            float unitRatio = safeConv / DefaultNominalDistanceMeters;
            float maxShiftX = halfW * MaxVirtualShiftFractionX;
            float maxShiftY = halfH * MaxVirtualShiftFractionY;
            float extraShiftX = SanitizeFinite(additionalVirtualEyeShiftX, -maxShiftX * 0.5f, maxShiftX * 0.5f, 0f);

            float ex = Mathf.Clamp(dx * unitRatio + extraShiftX, -maxShiftX, maxShiftX);
            float ey = Mathf.Clamp(dy * unitRatio, -maxShiftY, maxShiftY);
            float ez = Mathf.Max(safeNear + 0.15f, safeConv * (d / DefaultNominalDistanceMeters));

            float nearOverEz = safeNear / ez;
            float left = (-halfW - ex) * nearOverEz;
            float right = (halfW - ex) * nearOverEz;
            float bottom = (-halfH - ey) * nearOverEz;
            float top = (halfH - ey) * nearOverEz;

            // Camera-local eye offset from the base camera position (base sits at z = safeConv from virtual window):
            // Moving closer to the window (ez < safeConv) shifts forward (+Z in Unity camera local space).
            Vector3 eyeOffsetLocal = new Vector3(ex, ey, safeConv - ez);
            Matrix4x4 proj = Matrix4x4.Frustum(left, right, bottom, top, safeNear, safeFar);

            return new KooimaFrustumResult(
                isActive: true,
                left: left,
                right: right,
                bottom: bottom,
                top: top,
                near: safeNear,
                far: safeFar,
                eyeOffsetLocal: eyeOffsetLocal,
                projectionMatrix: proj,
                effectiveVirtualIpdMeters: effectiveVirtualIpdMeters,
                disparityScreenFraction: disparityScreenFraction,
                isDisparityClamped: isDisparityClamped);
        }

        /// <summary>
        /// Computes asymmetric off-axis stereo Left/Right frustums pinned to the same convergence plane
        /// (zero toe-in keystone distortion) with strict IPD clamp [0.025m, 0.065m] and <= 2.5% screen disparity cap.
        /// </summary>
        public static StereoKooimaPairResult SolveStereoPair(
            float headOffsetXMeters,
            float headOffsetYMeters,
            float eyeDistanceMeters,
            float requestedIpdMeters,
            float baseFovDeg,
            float aspect,
            float nearClip,
            float farClip,
            float convergenceDistanceMeters)
        {
            float safeFov = SanitizeFinite(baseFovDeg, MinFovDeg, MaxFovDeg, 28f);
            float safeAspect = SanitizeFinite(aspect, MinAspect, MaxAspect, 16f / 9f);
            float safeNear = SanitizeFinite(nearClip, 0.01f, 2.0f, 0.05f);
            float safeConv = SanitizeFinite(convergenceDistanceMeters, Mathf.Max(0.35f, safeNear + 0.20f), 10f, 1.5f);

            float clampedPhysicalIpd = SanitizeComfortIpdMeters(requestedIpdMeters);
            float halfH = safeConv * Mathf.Tan(safeFov * 0.5f * Mathf.Deg2Rad);
            float screenWidthVirtual = 2f * halfH * safeAspect;

            float unitRatio = safeConv / DefaultNominalDistanceMeters;
            float rawVirtualIpd = clampedPhysicalIpd * unitRatio;
            float maxVirtualIpdForDisparity = (MaxScreenDisparityFraction * screenWidthVirtual) / DisparityReferenceDepthRatio;

            bool clampedDisparity = rawVirtualIpd > maxVirtualIpdForDisparity;
            float effectiveVirtualIpd = clampedDisparity ? maxVirtualIpdForDisparity : rawVirtualIpd;
            float disparityFrac = screenWidthVirtual > 1e-5f
                ? (effectiveVirtualIpd * DisparityReferenceDepthRatio) / screenWidthVirtual
                : 0f;

            float halfVirtualIpd = 0.5f * effectiveVirtualIpd;
            KooimaFrustumResult leftEye = SolveOffAxisFrustum(
                headOffsetXMeters,
                headOffsetYMeters,
                eyeDistanceMeters,
                safeFov,
                safeAspect,
                safeNear,
                farClip,
                safeConv,
                additionalVirtualEyeShiftX: -halfVirtualIpd,
                effectiveVirtualIpdMeters: effectiveVirtualIpd,
                disparityScreenFraction: disparityFrac,
                isDisparityClamped: clampedDisparity);

            KooimaFrustumResult rightEye = SolveOffAxisFrustum(
                headOffsetXMeters,
                headOffsetYMeters,
                eyeDistanceMeters,
                safeFov,
                safeAspect,
                safeNear,
                farClip,
                safeConv,
                additionalVirtualEyeShiftX: halfVirtualIpd,
                effectiveVirtualIpdMeters: effectiveVirtualIpd,
                disparityScreenFraction: disparityFrac,
                isDisparityClamped: clampedDisparity);

            return new StereoKooimaPairResult(
                leftEye,
                rightEye,
                clampedPhysicalIpd,
                effectiveVirtualIpd,
                disparityFrac,
                clampedDisparity);
        }

        public static bool IsProjectionMatrixFinite(in Matrix4x4 m)
        {
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    float v = m[r, c];
                    if (float.IsNaN(v) || float.IsInfinity(v)) return false;
                }
            }
            return true;
        }
    }
}
