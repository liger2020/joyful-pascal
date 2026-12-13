using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Controls the 3-point character light rig, trilight ambient bounce, global MToon rim/fill
    /// uniforms, and Round 2.2-A overlay cel-contrast tuning across all 5 environment presets.
    /// </summary>
    public sealed class MiyukiLightRigController
    {
        private bool _hasLightsInitialized;
        private Color _goalHemiSky = Color.white;
        private Color _goalHemiGround = new Color(0.200f, 0.255f, 0.333f);
        private float _goalHemiIntensity = 0.70f;
        private Color _curHemiSky = Color.white;
        private Color _curHemiGround = new Color(0.200f, 0.255f, 0.333f);
        private float _curHemiIntensity = 0.70f;

        private Color _goalKeyCol = Color.white;
        private float _goalKeyInt = 0.95f;
        private Vector3 _goalKeyPos = new Vector3(1.2f, 2.2f, 2.6f);

        private Color _goalFillCol = Color.white;
        private float _goalFillInt = 0.35f;
        private Vector3 _goalFillPos = new Vector3(-1.6f, 1.5f, 2.0f);

        private Color _goalRimCol = Color.white;
        private float _goalRimInt = 0.45f;
        private Vector3 _goalRimPos = new Vector3(0f, 2.2f, -2.4f);
        private MiyukiAvatarContext _context;

        public void BindContext(MiyukiAvatarContext context) => _context = context;

        public bool HasLightsInitialized => _hasLightsInitialized;
        public Color GoalHemiSky => _goalHemiSky;
        public Color GoalHemiGround => _goalHemiGround;
        public float GoalHemiIntensity => _goalHemiIntensity;
        public float GoalKeyIntensity => _goalKeyInt;
        public float GoalFillIntensity => _goalFillInt;
        public float GoalRimIntensity => _goalRimInt;

        public void ApplyEnvironmentPreset(
            string preset,
            Light keyLight,
            Light fillLight,
            Light rimLight,
            bool isOverlayMode,
            bool immediate,
            out bool wantsArPassthrough)
        {
            switch (preset)
            {
                case "Daylight Sun":
                    ConfigureLights(
                        hemiSky: new Color(0.996f, 0.953f, 0.780f), hemiGround: new Color(0.580f, 0.639f, 0.722f), hemiIntensity: 0.70f,
                        keyCol: new Color(1.0f, 0.984f, 0.922f), keyInt: 1.02f, keyPos: new Vector3(2.0f, 3.2f, 2.2f),
                        fillCol: new Color(0.878f, 0.949f, 0.996f), fillInt: 0.36f, fillPos: new Vector3(-1.5f, 1.2f, 1.8f),
                        rimCol: new Color(0.996f, 0.941f, 0.541f), rimInt: 0.52f, rimPos: new Vector3(0f, 2.2f, -2.4f),
                        keyLight: keyLight, fillLight: fillLight, rimLight: rimLight,
                        isOverlayMode: isOverlayMode,
                        immediate: immediate);
                    wantsArPassthrough = false;
                    break;

                case "Sunset Warmth":
                    ConfigureLights(
                        hemiSky: new Color(0.992f, 0.729f, 0.455f), hemiGround: new Color(0.278f, 0.333f, 0.412f), hemiIntensity: 0.66f,
                        keyCol: new Color(0.976f, 0.520f, 0.160f), keyInt: 1.06f, keyPos: new Vector3(2.2f, 1.6f, 1.6f),
                        fillCol: new Color(0.659f, 0.333f, 0.969f), fillInt: 0.38f, fillPos: new Vector3(-1.6f, 1.4f, 1.8f),
                        rimCol: new Color(0.984f, 0.749f, 0.141f), rimInt: 0.78f, rimPos: new Vector3(0f, 2.0f, -2.4f),
                        keyLight: keyLight, fillLight: fillLight, rimLight: rimLight,
                        isOverlayMode: isOverlayMode,
                        immediate: immediate);
                    wantsArPassthrough = false;
                    break;

                case "Midnight Neon":
                    ConfigureLights(
                        hemiSky: new Color(0.220f, 0.741f, 0.973f), hemiGround: new Color(0.118f, 0.106f, 0.294f), hemiIntensity: 0.58f,
                        keyCol: new Color(0.700f, 0.480f, 0.980f), keyInt: 0.92f, keyPos: new Vector3(1.4f, 2.0f, 2.0f),
                        fillCol: new Color(0.024f, 0.714f, 0.831f), fillInt: 0.48f, fillPos: new Vector3(-1.8f, 1.5f, 1.8f),
                        rimCol: new Color(0.957f, 0.247f, 0.369f), rimInt: 0.92f, rimPos: new Vector3(0f, 2.0f, -2.2f),
                        keyLight: keyLight, fillLight: fillLight, rimLight: rimLight,
                        isOverlayMode: isOverlayMode,
                        immediate: immediate);
                    wantsArPassthrough = false;
                    break;

                case "AR Desk Mode":
                    ConfigureLights(
                        hemiSky: Color.white, hemiGround: new Color(0.392f, 0.455f, 0.545f), hemiIntensity: 0.68f,
                        keyCol: Color.white, keyInt: 0.95f, keyPos: new Vector3(1.2f, 2.5f, 2.2f),
                        fillCol: new Color(0.945f, 0.961f, 0.976f), fillInt: 0.35f, fillPos: new Vector3(-1.5f, 1.5f, 1.8f),
                        rimCol: new Color(0.431f, 0.906f, 0.718f), rimInt: 0.55f, rimPos: new Vector3(0f, 2.2f, -2.4f),
                        keyLight: keyLight, fillLight: fillLight, rimLight: rimLight,
                        isOverlayMode: isOverlayMode,
                        immediate: immediate);
                    wantsArPassthrough = true;
                    break;

                case "Studio Dark":
                default:
                    ConfigureLights(
                        hemiSky: Color.white, hemiGround: new Color(0.220f, 0.270f, 0.360f), hemiIntensity: 0.56f,
                        keyCol: new Color(1.0f, 0.975f, 0.950f), keyInt: 0.85f, keyPos: new Vector3(1.2f, 2.2f, 2.6f),
                        fillCol: new Color(0.860f, 0.920f, 1.000f), fillInt: 0.30f, fillPos: new Vector3(-1.6f, 1.5f, 2.0f),
                        rimCol: new Color(0.431f, 0.906f, 0.718f), rimInt: 0.58f, rimPos: new Vector3(0f, 2.2f, -2.4f),
                        keyLight: keyLight, fillLight: fillLight, rimLight: rimLight,
                        isOverlayMode: isOverlayMode,
                        immediate: immediate);
                    wantsArPassthrough = false;
                    break;
            }
        }

        public void ConfigureLights(
            Color hemiSky, Color hemiGround, float hemiIntensity,
            Color keyCol, float keyInt, Vector3 keyPos,
            Color fillCol, float fillInt, Vector3 fillPos,
            Color rimCol, float rimInt, Vector3 rimPos,
            Light keyLight, Light fillLight, Light rimLight,
            bool isOverlayMode,
            bool immediate = false)
        {
            if (isOverlayMode)
            {
                // Deepen cel shadow trough & rim contrast over bright/dark desktop wallpapers
                // while keeping foreground luminance & saturation well within 10% of opaque Studio Dark.
                hemiGround = Color.Lerp(hemiGround, new Color(0.14f, 0.18f, 0.27f), 0.35f);
                hemiIntensity *= 0.78f;
                fillInt *= 0.74f;
                keyInt *= 1.06f;
                rimInt *= 1.08f;
            }

            _goalHemiSky = hemiSky;
            _goalHemiGround = hemiGround;
            _goalHemiIntensity = hemiIntensity;
            _goalKeyCol = keyCol;
            _goalKeyInt = keyInt;
            _goalKeyPos = keyPos;
            _goalFillCol = fillCol;
            _goalFillInt = fillInt;
            _goalFillPos = fillPos;
            _goalRimCol = rimCol;
            _goalRimInt = rimInt;
            _goalRimPos = rimPos;

            if (immediate || !Application.isPlaying)
            {
                _hasLightsInitialized = true;
                _curHemiSky = hemiSky;
                _curHemiGround = hemiGround;
                _curHemiIntensity = _goalHemiIntensity;

                Color fillBounce = fillCol * (_goalFillInt * 0.42f);
                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    RenderSettings.ambientMode = AmbientMode.Trilight;
                    RenderSettings.ambientSkyColor = hemiSky * _goalHemiIntensity + fillBounce * 0.4f;
                    RenderSettings.ambientEquatorColor = Color.Lerp(hemiSky, hemiGround, 0.5f) * _goalHemiIntensity + fillBounce;
                    RenderSettings.ambientGroundColor = hemiGround * _goalHemiIntensity + fillBounce * 0.6f;
                }

                ConfigureLight(keyLight, keyCol, _goalKeyInt, keyPos, Vector3.up * 1.2f);
                DisableSecondaryDirectionalLight(fillLight);
                DisableSecondaryDirectionalLight(rimLight);

                if (MiyukiAvatarContext.CanWriteGlobals(_context))
                {
                    Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimColor, rimCol);
                    Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimIntensity, Mathf.Clamp(_goalRimInt * 1.45f, 0.2f, 1.35f));
                    Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiFillColor, fillCol * _goalFillInt);
                }
            }
        }

        public void StepLightingTransition(float dt, bool canRun, Light keyLight, Light fillLight, Light rimLight)
        {
            if (!canRun || !_hasLightsInitialized || dt <= 1e-6f) return;

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float alpha = 1f - Mathf.Exp(-safeDt / 0.18f);
            _curHemiSky = Color.Lerp(_curHemiSky, _goalHemiSky, alpha);
            _curHemiGround = Color.Lerp(_curHemiGround, _goalHemiGround, alpha);
            _curHemiIntensity = Mathf.Lerp(_curHemiIntensity, _goalHemiIntensity, alpha);

            Color fillBounce = _goalFillCol * (_goalFillInt * 0.42f);
            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = _curHemiSky * _curHemiIntensity + fillBounce * 0.4f;
                RenderSettings.ambientEquatorColor = Color.Lerp(_curHemiSky, _curHemiGround, 0.5f) * _curHemiIntensity + fillBounce;
                RenderSettings.ambientGroundColor = _curHemiGround * _curHemiIntensity + fillBounce * 0.6f;
            }

            LerpLight(keyLight, _goalKeyCol, _goalKeyInt, _goalKeyPos, Vector3.up * 1.2f, alpha);
            DisableSecondaryDirectionalLight(fillLight);
            DisableSecondaryDirectionalLight(rimLight);

            if (MiyukiAvatarContext.CanWriteGlobals(_context))
            {
                Color curRimCol = Color.Lerp(Shader.GetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimColor), _goalRimCol, alpha);
                float curRimInt = Mathf.Lerp(Shader.GetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimIntensity), Mathf.Clamp(_goalRimInt * 1.45f, 0.2f, 1.35f), alpha);
                Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimColor, curRimCol);
                Shader.SetGlobalFloat(MiyukiCharacterShaderGlobals.ShaderIdMiyukiRimIntensity, curRimInt);
                Shader.SetGlobalColor(MiyukiCharacterShaderGlobals.ShaderIdMiyukiFillColor, _goalFillCol * _goalFillInt);
            }
        }

        public static void DisableSecondaryDirectionalLight(Light light)
        {
            if (light == null) return;
            light.type = LightType.Point;
            light.intensity = 0f;
            light.enabled = false;
        }

        private static void LerpLight(Light light, Color goalCol, float goalInt, Vector3 goalPos, Vector3 lookTarget, float alpha)
        {
            if (light == null) return;
            light.color = Color.Lerp(light.color, goalCol, alpha);
            light.intensity = Mathf.Lerp(light.intensity, goalInt, alpha);
            light.transform.position = Vector3.Lerp(light.transform.position, goalPos, alpha);
            light.transform.LookAt(lookTarget);
        }

        private static void ConfigureLight(Light light, Color color, float intensity, Vector3 pos, Vector3 target)
        {
            if (light == null) return;
            light.color = color;
            light.intensity = intensity;
            light.transform.position = pos;
            light.transform.LookAt(target);
        }
    }
}
