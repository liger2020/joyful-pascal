using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Generates and caches procedural 64x64 HDR-ready ReflectionProbe cubemaps synced to
    /// WorkPeriod (Morning, Noon, Sunset, Night) and EnvironmentPreset for Semi-Realistic PBR IBL.
    /// Zero allocation or pixel work on per-frame ticks when parameters remain unchanged.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class MiyukiIblProbeController : MonoBehaviour
    {
        public const int CubemapResolution = 64;

        private struct IblPalette
        {
            public Color skyTop;
            public Color horizon;
            public Color groundBounce;
            public Color keyLobeColor;
            public Vector3 keyLobeDir;
            public float keyLobeIntensity;
            public float ambientScale;
        }

        private Cubemap _cubemap;
        private Cubemap _activeHdriCubemap;
        private readonly Dictionary<string, Cubemap> _hdriCache = new Dictionary<string, Cubemap>(8, StringComparer.Ordinal);
        private ReflectionProbe _probe;
        private Light _frontFillLight;
        private Color[] _faceBuffer;

        private bool _hasCachedKey;
        private bool _cachedIblActive;
        private WorkPeriod _cachedWorkPeriod = WorkPeriod.Night;
        private string _cachedEnvPreset = "Studio Dark";
        private bool _cachedFrontFill = true;
        private float _cachedTonemapComp = 1.0f;
        private bool _customCubemapActive;
        private Color _customAmbientTint = new Color(0.55f, 0.55f, 0.65f, 1f);
        private Color _customKeyTint = new Color(1.0f, 0.85f, 0.65f, 1f);
        private MiyukiAvatarContext _context;

        public void BindContext(MiyukiAvatarContext context) => _context = context;

        public Cubemap ActiveCubemap => _cubemap;
        public Cubemap ActiveHdriCubemap => _activeHdriCubemap;
        public ReflectionProbe Probe => _probe;
        public Light FrontFillLight => _frontFillLight;
        public bool IsIblActive => (_cachedIblActive || _customCubemapActive) && _probe != null && _probe.enabled;
        public bool IsCustomCubemapActive => _customCubemapActive;
        public WorkPeriod LastWorkPeriod => _cachedWorkPeriod;
        public string LastEnvironmentPreset => _cachedEnvPreset;
        public float LastTonemapCompensation => _cachedTonemapComp;

        public static string ResolveHdriResourcePath(WorkPeriod period, string envPreset)
        {
            string norm = NormalizeEnvPreset(envPreset);
            if (string.Equals(norm, "Midnight Neon", StringComparison.Ordinal)) return "HDRI/HDRI_Midnight_Neon";
            if (string.Equals(norm, "Daylight Sun", StringComparison.Ordinal)) return "HDRI/HDRI_Noon_Daylight";
            if (string.Equals(norm, "Sunset Warmth", StringComparison.Ordinal)) return "HDRI/HDRI_Sunset_Golden";
            WorkPeriod concrete = ResolveConcretePeriod(period);
            return concrete switch
            {
                WorkPeriod.Morning => "HDRI/HDRI_Morning_Clear",
                WorkPeriod.Noon => "HDRI/HDRI_Noon_Daylight",
                WorkPeriod.Sunset => "HDRI/HDRI_Sunset_Golden",
                _ => "HDRI/HDRI_Night_CitySky"
            };
        }

        private Cubemap LoadBundledHdriCubemap(WorkPeriod period, string envPreset)
        {
            string path = ResolveHdriResourcePath(period, envPreset);
            if (_hdriCache.TryGetValue(path, out Cubemap cached) && cached != null)
            {
                return cached;
            }
            Cubemap loaded = Resources.Load<Cubemap>(path);
            if (loaded != null)
            {
                _hdriCache[path] = loaded;
            }
            return loaded;
        }

        private void OnDestroy()
        {
            ReleaseResources();
        }

        public void SetPbrIblActive(
            bool active,
            WorkPeriod period,
            string environmentPreset = "Studio Dark",
            bool enableFrontFill = true,
            float tonemapComp = 1.0f)
        {
            WorkPeriod resolvedPeriod = ResolveConcretePeriod(period);
            string normEnv = NormalizeEnvPreset(environmentPreset);
            float safeComp = (!float.IsNaN(tonemapComp) && !float.IsInfinity(tonemapComp))
                ? Mathf.Clamp(tonemapComp, 0.85f, 1.35f)
                : 1.0f;

            if (_hasCachedKey &&
                _cachedIblActive == active &&
                _cachedWorkPeriod == resolvedPeriod &&
                _cachedFrontFill == (active && enableFrontFill) &&
                Mathf.Approximately(_cachedTonemapComp, active ? safeComp : 1.0f) &&
                string.Equals(_cachedEnvPreset, normEnv, StringComparison.Ordinal) &&
                (!active || (_cubemap != null && _probe != null)))
            {
                return;
            }

            _hasCachedKey = true;
            _cachedIblActive = active;
            _cachedWorkPeriod = resolvedPeriod;
            _cachedEnvPreset = normEnv;
            _cachedFrontFill = active && enableFrontFill;
            _cachedTonemapComp = active ? safeComp : 1.0f;

            if (!active)
            {
                if (_customCubemapActive)
                {
                    if (_frontFillLight != null) _frontFillLight.enabled = false;
                    if (MiyukiAvatarContext.CanWriteGlobals(_context))
                    {
                        Shader.SetGlobalFloat("_MiyukiPbrTonemapComp", 1.0f);
                    }
                    return;
                }
                if (_probe != null)
                {
                    _probe.enabled = false;
                }
                if (_frontFillLight != null)
                {
                    _frontFillLight.enabled = false;
                }
                _activeHdriCubemap = null;
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
                    RenderSettings.customReflectionTexture = null;
                    ClearCalibratedIrradianceGlobals();
                }
                return;
            }

            EnsureProbeAndCubemap();
            IblPalette activePal;
            if (_customCubemapActive)
            {
                activePal = BuildSplatPalette(_customAmbientTint, _customKeyTint);
                RebuildCubemapFromPalette(activePal);
                _activeHdriCubemap = null;
                _probe.customBakedTexture = _cubemap;
            }
            else
            {
                activePal = BuildPalette(resolvedPeriod, normEnv);
                RebuildCubemapFromPalette(activePal);
                _activeHdriCubemap = LoadBundledHdriCubemap(resolvedPeriod, normEnv);
                _probe.customBakedTexture = _activeHdriCubemap != null ? _activeHdriCubemap : _cubemap;
            }
            _probe.enabled = true;
            if (enableFrontFill) ConfigureFrontFillLight(resolvedPeriod, normEnv);
            else if (_frontFillLight != null) _frontFillLight.enabled = false;
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = _cubemap;
                UploadCalibratedIrradianceGlobals(activePal, _cachedTonemapComp);
            }
        }

        public void EnsureForWorkPeriod(WorkPeriod period, string environmentPreset = null)
        {
            if (_customCubemapActive) return;
            if (!_cachedIblActive) return;
            string effectivePreset = string.IsNullOrWhiteSpace(environmentPreset) ? _cachedEnvPreset : environmentPreset;
            SetPbrIblActive(true, period, effectivePreset, _cachedFrontFill, _cachedTonemapComp);
        }

        /// <summary>
        /// Synthesizes and locks a custom 64x64 IBL cubemap derived from a Gaussian Splat room's
        /// ambient and key tints so WorkPeriod updates do not clobber splat reflections while active.
        /// </summary>
        public void ApplySplatRoomCubemap(Color ambientTint, Color keyTint)
        {
            _customAmbientTint = SanitizeColor01(ambientTint, new Color(0.55f, 0.55f, 0.65f, 1f));
            _customKeyTint = SanitizeColor01(keyTint, new Color(1.0f, 0.85f, 0.65f, 1f));
            _customCubemapActive = true;

            EnsureProbeAndCubemap();
            var splatPal = BuildSplatPalette(_customAmbientTint, _customKeyTint);
            RebuildCubemapFromPalette(splatPal);
            _activeHdriCubemap = null;
            _hasCachedKey = false;
            _probe.customBakedTexture = _cubemap;
            _probe.enabled = true;
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = _cubemap;
                UploadCalibratedIrradianceGlobals(splatPal, _cachedTonemapComp);
            }
        }

        public void ClearSplatRoomCubemap()
        {
            if (!_customCubemapActive) return;
            _customCubemapActive = false;
            _hasCachedKey = false;

            if (_cachedIblActive)
            {
                SetPbrIblActive(true, _cachedWorkPeriod, _cachedEnvPreset, _cachedFrontFill, _cachedTonemapComp);
            }
            else
            {
                if (_probe != null) _probe.enabled = false;
                _activeHdriCubemap = null;
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
                    RenderSettings.customReflectionTexture = null;
                    ClearCalibratedIrradianceGlobals();
                }
            }
        }

        public void RebuildCubemap(WorkPeriod period, string environmentPreset = "Studio Dark")
        {
            EnsureProbeAndCubemap();
            WorkPeriod concrete = ResolveConcretePeriod(period);
            string normEnv = NormalizeEnvPreset(environmentPreset);
            IblPalette pal = BuildPalette(concrete, normEnv);
            RebuildCubemapFromPalette(pal);
        }

        private void RebuildCubemapFromPalette(in IblPalette pal)
        {
            EnsureProbeAndCubemap();

            if (_faceBuffer == null || _faceBuffer.Length != CubemapResolution * CubemapResolution)
            {
                _faceBuffer = new Color[CubemapResolution * CubemapResolution];
            }

            Vector3 keyDir = pal.keyLobeDir.sqrMagnitude > 1e-4f ? pal.keyLobeDir.normalized : Vector3.up;

            for (int f = 0; f < 6; f++)
            {
                CubemapFace face = (CubemapFace)f;
                for (int y = 0; y < CubemapResolution; y++)
                {
                    float v = ((y + 0.5f) / CubemapResolution) * 2f - 1f;
                    for (int x = 0; x < CubemapResolution; x++)
                    {
                        float u = ((x + 0.5f) / CubemapResolution) * 2f - 1f;
                        Vector3 dir = DirectionForFacePixel(face, u, v);

                        float up = dir.y;
                        Color baseEnv = up >= 0f
                            ? Color.Lerp(pal.horizon, pal.skyTop, Mathf.Pow(up, 0.58f))
                            : Color.Lerp(pal.horizon, pal.groundBounce, Mathf.Pow(-up, 0.50f));

                        float keyDot = Mathf.Max(0f, Vector3.Dot(dir, keyDir));
                        float primaryLobe = Mathf.Pow(keyDot, 28f) * pal.keyLobeIntensity;
                        float softHalo = Mathf.Pow(keyDot, 4f) * (pal.keyLobeIntensity * 0.16f);

                        Color pixel = baseEnv * pal.ambientScale + pal.keyLobeColor * (primaryLobe + softHalo);
                        pixel.a = 1f;
                        _faceBuffer[y * CubemapResolution + x] = pixel;
                    }
                }
                _cubemap.SetPixels(_faceBuffer, face, 0);
            }

            _cubemap.Apply(updateMipmaps: true, makeNoLongerReadable: false);
        }

        private static Color SanitizeColor01(Color c, Color fallback)
        {
            float r = (!float.IsNaN(c.r) && !float.IsInfinity(c.r)) ? Mathf.Clamp01(c.r) : fallback.r;
            float g = (!float.IsNaN(c.g) && !float.IsInfinity(c.g)) ? Mathf.Clamp01(c.g) : fallback.g;
            float b = (!float.IsNaN(c.b) && !float.IsInfinity(c.b)) ? Mathf.Clamp01(c.b) : fallback.b;
            return new Color(r, g, b, 1f);
        }

        private static IblPalette BuildSplatPalette(Color ambientTint, Color keyTint)
        {
            Color skyTop = Color.Lerp(ambientTint * 0.72f, keyTint * 0.65f, 0.28f);
            Color horizon = Color.Lerp(ambientTint, keyTint, 0.42f);
            Color groundBounce = ambientTint * 0.42f;
            return new IblPalette
            {
                skyTop = new Color(Mathf.Clamp01(skyTop.r), Mathf.Clamp01(skyTop.g), Mathf.Clamp01(skyTop.b), 1f),
                horizon = new Color(Mathf.Clamp01(horizon.r), Mathf.Clamp01(horizon.g), Mathf.Clamp01(horizon.b), 1f),
                groundBounce = new Color(Mathf.Clamp01(groundBounce.r), Mathf.Clamp01(groundBounce.g), Mathf.Clamp01(groundBounce.b), 1f),
                keyLobeColor = new Color(Mathf.Clamp01(keyTint.r), Mathf.Clamp01(keyTint.g), Mathf.Clamp01(keyTint.b), 1f),
                keyLobeDir = new Vector3(0.25f, 0.62f, 0.74f).normalized,
                keyLobeIntensity = 1.60f,
                ambientScale = 0.94f
            };
        }

        private void EnsureProbeAndCubemap()
        {
            if (_cubemap == null)
            {
                _cubemap = new Cubemap(CubemapResolution, TextureFormat.RGBAHalf, mipChain: true)
                {
                    name = "MiyukiPbrIblCubemap_64",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear
                };
            }

            if (_probe == null)
            {
                Transform child = transform.Find("MiyukiPbrIblProbe");
                GameObject probeGo = child != null ? child.gameObject : new GameObject("MiyukiPbrIblProbe");
                if (child == null)
                {
                    probeGo.transform.SetParent(transform, false);
                }
                probeGo.hideFlags = HideFlags.DontSave;
                probeGo.transform.localPosition = new Vector3(0f, 1.15f, 0f);
                probeGo.transform.localRotation = Quaternion.identity;

                _probe = probeGo.GetComponent<ReflectionProbe>();
                if (_probe == null)
                {
                    _probe = probeGo.AddComponent<ReflectionProbe>();
                }
                _probe.mode = ReflectionProbeMode.Custom;
                _probe.boxProjection = false;
                _probe.importance = 10;
                _probe.intensity = 1.0f;
                _probe.blendDistance = 2.0f;
                _probe.size = new Vector3(16f, 10f, 16f);
                _probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            }
        }

        private void ReleaseResources()
        {
            if (_cachedIblActive || _customCubemapActive)
            {
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
                    RenderSettings.customReflectionTexture = null;
                    ClearCalibratedIrradianceGlobals();
                }
                _cachedIblActive = false;
                _customCubemapActive = false;
            }
            _activeHdriCubemap = null;

            if (_cubemap != null)
            {
                if (Application.isPlaying) Destroy(_cubemap);
                else DestroyImmediate(_cubemap);
                _cubemap = null;
            }

            if (_probe != null)
            {
                GameObject go = _probe.gameObject;
                _probe = null;
                if (go != null && go != gameObject)
                {
                    if (Application.isPlaying) Destroy(go);
                    else DestroyImmediate(go);
                }
            }
            if (_frontFillLight != null)
            {
                GameObject go = _frontFillLight.gameObject;
                _frontFillLight = null;
                if (go != null && go != gameObject)
                {
                    if (Application.isPlaying) Destroy(go);
                    else DestroyImmediate(go);
                }
            }
            _hasCachedKey = false;
        }

        private static void UploadCalibratedIrradianceGlobals(in IblPalette pal, float tonemapComp)
        {
            // Maintain a calibrated linear irradiance floor so PBR skin stays warm without overexposing multi-light stages
            Color sky = Color.Lerp(new Color(0.42f, 0.44f, 0.50f), pal.skyTop * 0.60f + pal.horizon * 0.40f, 0.55f);
            Color eq = Color.Lerp(new Color(0.40f, 0.38f, 0.42f), pal.horizon * 0.62f + pal.keyLobeColor * 0.28f, 0.55f);
            Color grd = Color.Lerp(new Color(0.28f, 0.27f, 0.30f), pal.groundBounce * 0.72f + pal.horizon * 0.22f, 0.55f);

            sky = EnsureMinLuminance(sky, 0.38f);
            eq = EnsureMinLuminance(eq, 0.34f);
            grd = EnsureMinLuminance(grd, 0.26f);

            Shader.SetGlobalVector("_MiyukiPbrSkyIrradiance", new Vector4(sky.r, sky.g, sky.b, 1.0f));
            Shader.SetGlobalVector("_MiyukiPbrEquatorIrradiance", new Vector4(eq.r, eq.g, eq.b, 1.0f));
            Shader.SetGlobalVector("_MiyukiPbrGroundIrradiance", new Vector4(grd.r, grd.g, grd.b, 1.0f));
            Shader.SetGlobalFloat("_MiyukiPbrTonemapComp", tonemapComp);
        }

        private static void ClearCalibratedIrradianceGlobals()
        {
            Shader.SetGlobalVector("_MiyukiPbrSkyIrradiance", Vector4.zero);
            Shader.SetGlobalVector("_MiyukiPbrEquatorIrradiance", Vector4.zero);
            Shader.SetGlobalVector("_MiyukiPbrGroundIrradiance", Vector4.zero);
            Shader.SetGlobalFloat("_MiyukiPbrTonemapComp", 1.0f);
        }

        private static Color EnsureMinLuminance(Color c, float minLuma)
        {
            float luma = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
            if (luma < minLuma)
            {
                float lift = minLuma - luma;
                return new Color(c.r + lift, c.g + lift, c.b + lift, 1f);
            }
            return c;
        }

        private void ConfigureFrontFillLight(WorkPeriod period, string envPreset)
        {
            if (_frontFillLight == null)
            {
                Transform child = transform.Find("MiyukiPbrFrontFillLight");
                GameObject lightGo = child != null ? child.gameObject : new GameObject("MiyukiPbrFrontFillLight");
                if (child == null)
                {
                    lightGo.transform.SetParent(transform, false);
                }
                lightGo.hideFlags = HideFlags.DontSave;

                _frontFillLight = lightGo.GetComponent<Light>();
                if (_frontFillLight == null)
                {
                    _frontFillLight = lightGo.AddComponent<Light>();
                }
                _frontFillLight.type = LightType.Spot;
                _frontFillLight.shadows = LightShadows.None;
                _frontFillLight.renderMode = LightRenderMode.ForcePixel;
            }

            // Wide formation coverage (x in [-2.4, 2.4]) isolated strictly to URP Rendering Layer 2 (PBR avatars only)
            _frontFillLight.transform.position = new Vector3(0.45f, 1.85f, 2.35f);
            _frontFillLight.transform.LookAt(new Vector3(0f, 1.05f, 0f));
            _frontFillLight.range = 8.5f;
            _frontFillLight.spotAngle = 92f;
            _frontFillLight.innerSpotAngle = 45f;

            var urpLightData = _frontFillLight.GetComponent<UniversalAdditionalLightData>();
            if (urpLightData == null)
            {
                urpLightData = _frontFillLight.gameObject.AddComponent<UniversalAdditionalLightData>();
            }
            urpLightData.renderingLayers = (RenderingLayerMask)MiyukiPbrMaterialUtility.PbrCharacterLightLayerBit;

            IblPalette pal = BuildPalette(period, envPreset);
            Color fillCol = Color.Lerp(Color.white, pal.keyLobeColor, 0.45f);
            // Spot light at d ~= 2.52m incurs 1/d^2 ~= 0.157 attenuation; calibrated to deliver ~0.25-0.36 linear
            // front-fill for 3D PBR cloth modeling on backlit stages while SkinSSS soft-compresses additional lights safely.
            float fillInt = period == WorkPeriod.Night ? 1.75f : (period == WorkPeriod.Sunset ? 2.20f : (period == WorkPeriod.Morning ? 2.30f : 2.45f));
            _frontFillLight.color = fillCol;
            _frontFillLight.intensity = fillInt;
            _frontFillLight.enabled = true;
        }

        private static WorkPeriod ResolveConcretePeriod(WorkPeriod period)
        {
            if (period != WorkPeriod.Auto) return period;
            DateTime now = DateTime.Now;
            return MiyukiEnvironmentDirector.ResolveWorkPeriodForHour(now.Hour + now.Minute / 60f);
        }

        private static string NormalizeEnvPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Studio Dark";
            string t = raw.Trim().ToLowerInvariant().Replace("-", " ").Replace("_", " ");
            if (t.Contains("daylight")) return "Daylight Sun";
            if (t.Contains("sunset")) return "Sunset Warmth";
            if (t.Contains("midnight") || t.Contains("neon")) return "Midnight Neon";
            if (t.Contains("ar")) return "AR Desk Mode";
            return "Studio Dark";
        }

        private static IblPalette BuildPalette(WorkPeriod period, string envPreset)
        {
            if (string.Equals(envPreset, "Midnight Neon", StringComparison.Ordinal))
            {
                return new IblPalette
                {
                    skyTop = new Color(0.10f, 0.14f, 0.42f),
                    horizon = new Color(0.14f, 0.56f, 0.85f),
                    groundBounce = new Color(0.24f, 0.10f, 0.36f),
                    keyLobeColor = new Color(0.95f, 0.38f, 0.78f),
                    keyLobeDir = new Vector3(0.45f, 0.55f, 0.70f),
                    keyLobeIntensity = 1.65f,
                    ambientScale = 0.85f
                };
            }

            if (string.Equals(envPreset, "Daylight Sun", StringComparison.Ordinal))
            {
                return new IblPalette
                {
                    skyTop = new Color(0.26f, 0.62f, 0.98f),
                    horizon = new Color(0.86f, 0.94f, 1.00f),
                    groundBounce = new Color(0.42f, 0.38f, 0.34f),
                    keyLobeColor = new Color(1.00f, 0.96f, 0.86f),
                    keyLobeDir = new Vector3(0.42f, 0.72f, 0.55f),
                    keyLobeIntensity = 1.85f,
                    ambientScale = 1.0f
                };
            }

            if (string.Equals(envPreset, "Sunset Warmth", StringComparison.Ordinal))
            {
                return new IblPalette
                {
                    skyTop = new Color(0.28f, 0.18f, 0.48f),
                    horizon = new Color(1.00f, 0.56f, 0.32f),
                    groundBounce = new Color(0.36f, 0.22f, 0.20f),
                    keyLobeColor = new Color(1.00f, 0.70f, 0.36f),
                    keyLobeDir = new Vector3(0.55f, 0.35f, 0.75f),
                    keyLobeIntensity = 1.95f,
                    ambientScale = 0.95f
                };
            }

            return period switch
            {
                WorkPeriod.Morning => new IblPalette
                {
                    skyTop = new Color(0.30f, 0.64f, 0.96f),
                    horizon = new Color(1.00f, 0.88f, 0.72f),
                    groundBounce = new Color(0.38f, 0.32f, 0.28f),
                    keyLobeColor = new Color(1.00f, 0.92f, 0.74f),
                    keyLobeDir = new Vector3(-0.40f, 0.56f, 0.72f),
                    keyLobeIntensity = 1.75f,
                    ambientScale = 0.95f
                },
                WorkPeriod.Noon => new IblPalette
                {
                    skyTop = new Color(0.22f, 0.56f, 0.95f),
                    horizon = new Color(0.82f, 0.93f, 1.00f),
                    groundBounce = new Color(0.36f, 0.36f, 0.40f),
                    keyLobeColor = new Color(1.00f, 0.98f, 0.92f),
                    keyLobeDir = new Vector3(-0.25f, 0.76f, 0.60f),
                    keyLobeIntensity = 1.85f,
                    ambientScale = 1.00f
                },
                WorkPeriod.Sunset => new IblPalette
                {
                    skyTop = new Color(0.24f, 0.18f, 0.46f),
                    horizon = new Color(0.98f, 0.54f, 0.34f),
                    groundBounce = new Color(0.32f, 0.22f, 0.24f),
                    keyLobeColor = new Color(1.00f, 0.72f, 0.38f),
                    keyLobeDir = new Vector3(-0.50f, 0.36f, 0.78f),
                    keyLobeIntensity = 1.95f,
                    ambientScale = 0.92f
                },
                _ => new IblPalette
                {
                    skyTop = new Color(0.08f, 0.12f, 0.26f),
                    horizon = new Color(0.24f, 0.32f, 0.54f),
                    groundBounce = new Color(0.30f, 0.22f, 0.16f),
                    keyLobeColor = new Color(0.68f, 0.84f, 1.00f),
                    keyLobeDir = new Vector3(0.45f, 0.52f, 0.72f),
                    keyLobeIntensity = 1.45f,
                    ambientScale = 0.88f
                }
            };
        }

        private static Vector3 DirectionForFacePixel(CubemapFace face, float u, float v)
        {
            // Unity Cubemap.SetPixels has +Y pointing down on side faces in standard texture space (v = -1 at top, +1 at bottom)
            Vector3 dir = face switch
            {
                CubemapFace.PositiveX => new Vector3(1f, -v, -u),
                CubemapFace.NegativeX => new Vector3(-1f, -v, u),
                CubemapFace.PositiveY => new Vector3(u, 1f, v),
                CubemapFace.NegativeY => new Vector3(u, -1f, -v),
                CubemapFace.PositiveZ => new Vector3(u, -v, 1f),
                CubemapFace.NegativeZ => new Vector3(-u, -v, -1f),
                _ => Vector3.forward
            };
            return dir.normalized;
        }
    }
}
