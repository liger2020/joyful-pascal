using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Builds, caches, and animates the Phase 14 Crystal Holo Dance Stage (floor shader,
    /// gradient backdrop, 12 beat-reactive EQ pillars, volumetric spot cones, and starlight bokeh).
    /// </summary>
    internal sealed class CrystalHoloStageBuilder
    {
        private readonly List<UnityEngine.Object> _ownedAssets;
        private Material _crystalFloorMat;
        private Material _crystalBackdropMat;
        private Transform[] _crystalEqPillars;
        private static readonly int PropBeatPulse = Shader.PropertyToID("_BeatPulse");
        private static readonly int PropAccentGlowColor = Shader.PropertyToID("_AccentGlowColor");
        private static readonly int PropBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int PropEmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly int PropColor = Shader.PropertyToID("_Color");

        private Material[] _crystalEqMats;
        private Material[] _crystalSpotCones;
        private Light[] _crystalBeatLights;
        private byte[] _crystalBeatLightKinds;
        private ParticleSystem _crystalParticles;
        private float _danceBeatPulse;

        public CrystalHoloStageBuilder(List<UnityEngine.Object> ownedAssets = null)
        {
            _ownedAssets = ownedAssets;
        }

        private T TrackAsset<T>(T asset) where T : UnityEngine.Object
        {
            if (asset != null && Application.isPlaying)
            {
                asset.hideFlags = HideFlags.HideAndDontSave;
                _ownedAssets?.Add(asset);
            }
            return asset;
        }

        public bool NeedsChildCache => _crystalFloorMat == null || _crystalEqPillars == null;

        public void ClearRefs()
        {
            _crystalFloorMat = null;
            _crystalBackdropMat = null;
            _crystalEqMats = null;
            _crystalSpotCones = null;
        }

        public void PlayParticlesIfNeeded()
        {
            if (_crystalParticles != null && !_crystalParticles.isPlaying)
            {
                _crystalParticles.Play(true);
            }
        }

        public void TriggerCheerSparkleBurst(GameObject crystalHoloStageRoot, float intensity01, int comboTier)
        {
            if (crystalHoloStageRoot == null || !crystalHoloStageRoot.activeSelf) return;
            CacheChildren(crystalHoloStageRoot);

            float boostedPulse = Mathf.Clamp01(Mathf.Max(_danceBeatPulse, 0.55f + intensity01 * 0.45f));
            _danceBeatPulse = boostedPulse;
            if (_crystalFloorMat != null)
            {
                _crystalFloorMat.SetFloat(PropBeatPulse, boostedPulse);
            }
            if (_crystalBackdropMat != null)
            {
                Color accent = comboTier >= 3
                    ? new Color(1.00f, 0.46f, 0.84f, 0.54f)
                    : (comboTier >= 2 ? new Color(0.98f, 0.82f, 0.36f, 0.48f) : new Color(0.32f, 0.92f, 1.00f, 0.42f));
                _crystalBackdropMat.SetColor(PropAccentGlowColor, accent);
            }
            if (_crystalParticles != null)
            {
                PlayParticlesIfNeeded();
                int count = comboTier >= 3 ? 48 : (comboTier >= 2 ? 30 : 18);
                _crystalParticles.Emit(count);
            }
        }

        private static bool HasIntactStageMaterials(GameObject root)
        {
            if (root == null) return false;
            Transform floor = root.transform.Find("CrystalHoloFloor");
            Transform bg = root.transform.Find("CrystalHoloBackdrop");
            MeshRenderer floorMr = floor != null ? floor.GetComponent<MeshRenderer>() : null;
            MeshRenderer bgMr = bg != null ? bg.GetComponent<MeshRenderer>() : null;
            return floorMr != null && floorMr.sharedMaterial != null && bgMr != null && bgMr.sharedMaterial != null;
        }

        public GameObject EnsureBuilt(Transform parent, ref GameObject crystalHoloStageRoot, bool active)
        {
            if (crystalHoloStageRoot != null)
            {
                if (HasIntactStageMaterials(crystalHoloStageRoot))
                {
                    CacheChildren(crystalHoloStageRoot);
                    return crystalHoloStageRoot;
                }
                if (Application.isPlaying) UnityEngine.Object.Destroy(crystalHoloStageRoot);
                else UnityEngine.Object.DestroyImmediate(crystalHoloStageRoot);
                crystalHoloStageRoot = null;
            }

            Transform existing = parent.Find("Stage_Crystal_Holo");
            if (existing != null)
            {
                if (HasIntactStageMaterials(existing.gameObject))
                {
                    crystalHoloStageRoot = existing.gameObject;
                    CacheChildren(crystalHoloStageRoot);
                    return crystalHoloStageRoot;
                }
                if (Application.isPlaying) UnityEngine.Object.Destroy(existing.gameObject);
                else UnityEngine.Object.DestroyImmediate(existing.gameObject);
            }

            var root = new GameObject("Stage_Crystal_Holo");
            root.transform.SetParent(parent, false);

            BuildFloorAndBackdrop(root.transform);
            BuildEqPillars(root.transform);
            BuildSpotlights(root.transform);
            BuildStarlightParticles(root.transform);

            crystalHoloStageRoot = root;
            crystalHoloStageRoot.SetActive(active);
            return crystalHoloStageRoot;
        }

        public void CacheChildren(GameObject crystalHoloStageRoot)
        {
            if (crystalHoloStageRoot == null) return;
            Transform floorTf = crystalHoloStageRoot.transform.Find("CrystalHoloFloor");
            if (floorTf != null && _crystalFloorMat == null)
            {
                var mr = floorTf.GetComponent<MeshRenderer>();
                if (mr != null) _crystalFloorMat = mr.sharedMaterial;
            }
            Transform bgTf = crystalHoloStageRoot.transform.Find("CrystalHoloBackdrop");
            if (bgTf != null && _crystalBackdropMat == null)
            {
                var mr = bgTf.GetComponent<MeshRenderer>();
                if (mr != null) _crystalBackdropMat = mr.sharedMaterial;
            }
            Transform pillarsGroup = crystalHoloStageRoot.transform.Find("CrystalEqPillars");
            if (pillarsGroup != null && (_crystalEqPillars == null || _crystalEqPillars.Length == 0))
            {
                int count = pillarsGroup.childCount;
                _crystalEqPillars = new Transform[count];
                _crystalEqMats = new Material[count];
                for (int i = 0; i < count; i++)
                {
                    Transform c = pillarsGroup.GetChild(i);
                    _crystalEqPillars[i] = c;
                    var mr = c.GetComponent<MeshRenderer>();
                    if (mr != null) _crystalEqMats[i] = mr.sharedMaterial;
                }
            }
            Transform lightsGroup = crystalHoloStageRoot.transform.Find("CrystalSpotlights");
            if (lightsGroup != null)
            {
                if (_crystalSpotCones == null)
                {
                    var cones = new List<Material>();
                    for (int i = 0; i < 2; i++)
                    {
                        Transform cf = lightsGroup.Find($"CrystalSpotCone_{i}");
                        var mr = cf != null ? cf.GetComponent<MeshRenderer>() : null;
                        if (mr != null && mr.sharedMaterial != null) cones.Add(mr.sharedMaterial);
                    }
                    _crystalSpotCones = cones.ToArray();
                }
                if (_crystalBeatLights == null)
                {
                    _crystalBeatLights = lightsGroup.GetComponentsInChildren<Light>(true);
                    CacheBeatLightKinds();
                }
            }
            if (_crystalParticles == null)
            {
                Transform psTf = crystalHoloStageRoot.transform.Find("CrystalStarlightParticles");
                if (psTf != null)
                {
                    _crystalParticles = psTf.GetComponent<ParticleSystem>();
                    var psr = psTf.GetComponent<ParticleSystemRenderer>();
                    if (psr != null && psr.sharedMaterial != null && psr.sharedMaterial.mainTexture == null)
                    {
                        Texture2D bokehTex = TrackAsset(CreateSoftStarBokehTexture());
                        if (psr.sharedMaterial.HasProperty("_BaseMap")) psr.sharedMaterial.SetTexture("_BaseMap", bokehTex);
                        if (psr.sharedMaterial.HasProperty("_MainTex")) psr.sharedMaterial.SetTexture("_MainTex", bokehTex);
                        psr.sharedMaterial.mainTexture = bokehTex;
                    }
                }
            }
        }

        public void SetDanceAudioVisuals(GameObject crystalHoloStageRoot, float beatPulse01, IReadOnlyList<float> eqBands01)
        {
            _danceBeatPulse = Mathf.Clamp01(beatPulse01);
            if (crystalHoloStageRoot == null || !crystalHoloStageRoot.activeSelf)
            {
                return;
            }

            if (_crystalFloorMat != null)
            {
                _crystalFloorMat.SetFloat(PropBeatPulse, _danceBeatPulse);
            }
            if (_crystalBackdropMat != null)
            {
                Color accent = Color.Lerp(
                    new Color(0.24f, 0.85f, 1.0f, 0.20f),
                    new Color(0.68f, 0.42f, 1.0f, 0.42f),
                    _danceBeatPulse);
                _crystalBackdropMat.SetColor(PropAccentGlowColor, accent);
            }

            if (_crystalEqPillars != null)
            {
                int bandCount = eqBands01 != null ? eqBands01.Count : 0;
                for (int i = 0; i < _crystalEqPillars.Length; i++)
                {
                    Transform p = _crystalEqPillars[i];
                    if (p == null) continue;
                    float band = bandCount > 0
                        ? Mathf.Clamp01(eqBands01[i % bandCount])
                        : Mathf.Clamp01(0.25f + 0.5f * Mathf.Abs(Mathf.Sin(Time.time * 4.5f + i * 0.55f)));
                    float combined = Mathf.Clamp01(band * 0.78f + _danceBeatPulse * 0.35f);
                    float h = 0.24f + combined * 1.48f;
                    Vector3 sc = p.localScale;
                    sc.y = h;
                    p.localScale = sc;
                    Vector3 lp = p.localPosition;
                    lp.y = h * 0.5f;
                    p.localPosition = lp;

                    if (_crystalEqMats != null && i < _crystalEqMats.Length && _crystalEqMats[i] != null)
                    {
                        Color glow = Color.Lerp(
                            new Color(0.18f, 0.86f, 1.00f, 1f),
                            new Color(0.76f, 0.44f, 1.00f, 1f),
                            (i / (float)Mathf.Max(1, _crystalEqPillars.Length - 1)) * 0.65f + _danceBeatPulse * 0.35f);
                        float emScale = 1.1f + combined * 2.1f;
                        _crystalEqMats[i].SetColor(PropBaseColor, glow);
                        if (_crystalEqMats[i].HasProperty(PropEmissionColor))
                        {
                            _crystalEqMats[i].SetColor(PropEmissionColor, glow * emScale);
                        }
                    }
                }
            }

            if (_crystalSpotCones != null)
            {
                for (int i = 0; i < _crystalSpotCones.Length; i++)
                {
                    if (_crystalSpotCones[i] == null) continue;
                    Color baseCol = (i % 2 == 0)
                        ? new Color(0.32f, 0.88f, 1.0f, 0.08f + _danceBeatPulse * 0.16f)
                        : new Color(0.72f, 0.48f, 1.0f, 0.08f + _danceBeatPulse * 0.16f);
                    _crystalSpotCones[i].SetColor(PropColor, baseCol);
                    if (_crystalSpotCones[i].HasProperty(PropBaseColor))
                    {
                        _crystalSpotCones[i].SetColor(PropBaseColor, baseCol);
                    }
                }
            }

            if (_crystalBeatLights != null)
            {
                if (_crystalBeatLightKinds == null || _crystalBeatLightKinds.Length != _crystalBeatLights.Length)
                {
                    CacheBeatLightKinds();
                }
                for (int i = 0; i < _crystalBeatLights.Length; i++)
                {
                    Light l = _crystalBeatLights[i];
                    if (l == null) continue;
                    byte kind = _crystalBeatLightKinds[i];
                    if (kind == 2)
                    {
                        l.intensity = 0.70f + _danceBeatPulse * 1.15f;
                    }
                    else if (kind == 1)
                    {
                        l.intensity = 1.25f + _danceBeatPulse * 1.65f;
                    }
                    else
                    {
                        l.intensity = 1.55f + _danceBeatPulse * 2.25f;
                    }
                }
            }
        }

        private void CacheBeatLightKinds()
        {
            if (_crystalBeatLights == null)
            {
                _crystalBeatLightKinds = null;
                return;
            }
            _crystalBeatLightKinds = new byte[_crystalBeatLights.Length];
            for (int i = 0; i < _crystalBeatLights.Length; i++)
            {
                Light l = _crystalBeatLights[i];
                string lName = l != null ? (l.name ?? string.Empty) : string.Empty;
                if (lName.IndexOf("FloorUplight", System.StringComparison.OrdinalIgnoreCase) >= 0 || i >= 4)
                {
                    _crystalBeatLightKinds[i] = 2;
                }
                else if (lName.IndexOf("RimLight", System.StringComparison.OrdinalIgnoreCase) >= 0 || i >= 2)
                {
                    _crystalBeatLightKinds[i] = 1;
                }
                else
                {
                    _crystalBeatLightKinds[i] = 0;
                }
            }
        }

        public void AnimateCrystalStageIdle(float dt)
        {
            if (_crystalFloorMat != null && _danceBeatPulse <= 0.01f)
            {
                float idlePulse = 0.25f + 0.25f * Mathf.Sin(Time.time * 4.0f);
                _crystalFloorMat.SetFloat("_BeatPulse", idlePulse);
            }
        }

        public static Texture2D CreateSoftStarBokehTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float glow = Mathf.Pow(Mathf.Clamp01(1f - r), 2.1f);
                    float cross = Mathf.Exp(-Mathf.Abs(dx) * 8f) * Mathf.Exp(-Mathf.Abs(dy) * 2.2f)
                                + Mathf.Exp(-Mathf.Abs(dy) * 8f) * Mathf.Exp(-Mathf.Abs(dx) * 2.2f);
                    float a = Mathf.Clamp01(glow * 0.92f + cross * 0.28f * Mathf.Clamp01(1f - r));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        private void BuildFloorAndBackdrop(Transform root)
        {
            Shader floorShader = Shader.Find("JoyfulPascal/CrystalHoloStageFloor")
                ?? Shader.Find("JoyfulPascal/AnimeStudioStageFloor")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (floorShader != null)
            {
                _crystalFloorMat = TrackAsset(new Material(floorShader) { name = "CrystalHoloStageFloor_Mat" });
                if (_crystalFloorMat.HasProperty("_FloorBaseColor")) _crystalFloorMat.SetColor("_FloorBaseColor", new Color(0.022f, 0.036f, 0.088f, 0.94f));
                if (_crystalFloorMat.HasProperty("_SpotlightColor")) _crystalFloorMat.SetColor("_SpotlightColor", new Color(0.095f, 0.245f, 0.460f, 0.58f));
                if (_crystalFloorMat.HasProperty("_MagicCyanColor")) _crystalFloorMat.SetColor("_MagicCyanColor", new Color(0.360f, 0.910f, 1.000f, 0.95f));
                if (_crystalFloorMat.HasProperty("_MagicVioletColor")) _crystalFloorMat.SetColor("_MagicVioletColor", new Color(0.620f, 0.480f, 1.000f, 0.85f));
                if (_crystalFloorMat.HasProperty("_MaxRadius")) _crystalFloorMat.SetFloat("_MaxRadius", 3.25f);
                if (_crystalFloorMat.HasProperty("_ContactShadowStrength")) _crystalFloorMat.SetFloat("_ContactShadowStrength", 0.55f);

                var floorQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                floorQuad.name = "CrystalHoloFloor";
                floorQuad.transform.SetParent(root, false);
                floorQuad.transform.localPosition = new Vector3(0f, 0.001f, 0f);
                floorQuad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                floorQuad.transform.localScale = new Vector3(7.6f, 7.6f, 1f);
                StageBuilderUtilities.StripCollider(floorQuad);
                var floorMr = floorQuad.GetComponent<MeshRenderer>();
                floorMr.sharedMaterial = _crystalFloorMat;
                floorMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            Shader bgShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop")
                ?? Shader.Find("JoyfulPascal/StudioStageBackdrop")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (bgShader != null)
            {
                _crystalBackdropMat = TrackAsset(new Material(bgShader) { name = "CrystalHoloBackdrop_Mat" });
                if (_crystalBackdropMat.HasProperty("_CenterColor")) _crystalBackdropMat.SetColor("_CenterColor", new Color(0.11f, 0.16f, 0.34f, 1f));
                if (_crystalBackdropMat.HasProperty("_MidColor")) _crystalBackdropMat.SetColor("_MidColor", new Color(0.05f, 0.07f, 0.18f, 1f));
                if (_crystalBackdropMat.HasProperty("_OuterColor")) _crystalBackdropMat.SetColor("_OuterColor", new Color(0.02f, 0.03f, 0.08f, 1f));
                if (_crystalBackdropMat.HasProperty("_AccentGlowColor")) _crystalBackdropMat.SetColor("_AccentGlowColor", new Color(0.28f, 0.86f, 1.0f, 0.24f));

                var bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                bgQuad.name = "CrystalHoloBackdrop";
                bgQuad.transform.SetParent(root, false);
                bgQuad.transform.localPosition = new Vector3(0f, 1.80f, -2.90f);
                bgQuad.transform.localScale = new Vector3(9.6f, 5.2f, 1f);
                StageBuilderUtilities.StripCollider(bgQuad);
                var bgMr = bgQuad.GetComponent<MeshRenderer>();
                bgMr.sharedMaterial = _crystalBackdropMat;
                bgMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void BuildEqPillars(Transform root)
        {
            var pillarsGroup = new GameObject("CrystalEqPillars");
            pillarsGroup.transform.SetParent(root, false);
            const int PillarCount = 12;
            _crystalEqPillars = new Transform[PillarCount];
            _crystalEqMats = new Material[PillarCount];
            Shader pillarShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard");
            for (int i = 0; i < PillarCount; i++)
            {
                float frac = i / (float)(PillarCount - 1);
                float angleDeg = Mathf.Lerp(-60f, 60f, frac);
                float rad = angleDeg * Mathf.Deg2Rad;
                float radius = 1.68f;
                float x = Mathf.Sin(rad) * radius;
                float z = -0.35f - Mathf.Cos(rad) * radius;

                var pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pillar.name = $"EqPillar_{i:D2}";
                pillar.transform.SetParent(pillarsGroup.transform, false);
                float initH = 0.48f + 0.35f * Mathf.Sin(frac * Mathf.PI);
                pillar.transform.localPosition = new Vector3(x, initH * 0.5f, z);
                pillar.transform.localRotation = Quaternion.Euler(0f, -angleDeg, 0f);
                pillar.transform.localScale = new Vector3(0.095f, initH, 0.095f);
                StageBuilderUtilities.StripCollider(pillar);

                if (pillarShader != null)
                {
                    Color c = Color.Lerp(new Color(0.20f, 0.88f, 1.0f, 1f), new Color(0.72f, 0.46f, 1.0f, 1f), frac);
                    var pMat = TrackAsset(new Material(pillarShader) { name = $"CrystalEqMat_{i:D2}" });
                    pMat.SetColor("_BaseColor", c);
                    if (pMat.HasProperty("_EmissionColor")) pMat.SetColor("_EmissionColor", c * 1.6f);
                    var mr = pillar.GetComponent<MeshRenderer>();
                    mr.sharedMaterial = pMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    _crystalEqMats[i] = pMat;
                }
                _crystalEqPillars[i] = pillar.transform;
            }
        }

        private void BuildSpotlights(Transform root)
        {
            var lightsGroup = new GameObject("CrystalSpotlights");
            lightsGroup.transform.SetParent(root, false);
            _crystalSpotCones = new Material[2];
            _crystalBeatLights = new Light[6];
            Shader coneShader = Shader.Find("JoyfulPascal/SoftRadialQuad") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            float[] coneX = { -0.95f, 0.95f };
            float[] coneTilt = { -22f, 22f };
            Color[] coneCols =
            {
                new Color(0.32f, 0.88f, 1.0f, 0.14f),
                new Color(0.72f, 0.48f, 1.0f, 0.14f)
            };
            for (int i = 0; i < 2; i++)
            {
                var cone = GameObject.CreatePrimitive(PrimitiveType.Quad);
                cone.name = $"CrystalSpotCone_{i}";
                cone.transform.SetParent(lightsGroup.transform, false);
                cone.transform.localPosition = new Vector3(coneX[i], 1.55f, -1.15f);
                cone.transform.localRotation = Quaternion.Euler(0f, 180f, coneTilt[i]);
                cone.transform.localScale = new Vector3(1.15f, 3.60f, 1f);
                StageBuilderUtilities.StripCollider(cone);
                if (coneShader != null)
                {
                    var cMat = TrackAsset(new Material(coneShader) { name = $"CrystalSpotConeMat_{i}" });
                    cMat.SetColor("_Color", coneCols[i]);
                    if (cMat.HasProperty("_BaseColor")) cMat.SetColor("_BaseColor", coneCols[i]);
                    if (cMat.HasProperty("_Mode")) cMat.SetFloat("_Mode", 1f);
                    if (cMat.HasProperty("_Falloff")) cMat.SetFloat("_Falloff", 2.5f);
                    if (cMat.HasProperty("_ShimmerSpeed")) cMat.SetFloat("_ShimmerSpeed", 0.55f);
                    var mr = cone.GetComponent<MeshRenderer>();
                    mr.sharedMaterial = cMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    _crystalSpotCones[i] = cMat;
                }

                // 2x main concert front-angled spots (Forward+ soft shadows onto floor & dancers)
                var lightGo = new GameObject($"CrystalBeatLight_{i}");
                lightGo.transform.SetParent(lightsGroup.transform, false);
                lightGo.transform.localPosition = new Vector3(coneX[i] * 1.15f, 2.55f, 1.15f);
                lightGo.transform.LookAt(root.position + new Vector3(0f, 0.85f, 0f));
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Spot;
                l.spotAngle = 52f;
                l.innerSpotAngle = 24f;
                l.range = 8.5f;
                l.color = i == 0 ? new Color(0.45f, 0.90f, 1.00f) : new Color(0.80f, 0.56f, 1.00f);
                l.intensity = 1.65f;
                l.shadows = LightShadows.Soft;
                l.shadowStrength = 0.42f;
                _crystalBeatLights[i] = l;

                // 2x back concert rim spots (Forward+ clustered)
                var rimGo = new GameObject($"CrystalRimLight_{i}");
                rimGo.transform.SetParent(lightsGroup.transform, false);
                rimGo.transform.localPosition = new Vector3(coneX[i] * 1.65f, 2.30f, -1.75f);
                rimGo.transform.LookAt(root.position + new Vector3(0f, 1.05f, 0f));
                var rl = rimGo.AddComponent<Light>();
                rl.type = LightType.Spot;
                rl.spotAngle = 58f;
                rl.range = 7.5f;
                rl.color = i == 0 ? new Color(0.98f, 0.52f, 0.82f) : new Color(0.38f, 0.86f, 1.00f);
                rl.intensity = 1.45f;
                rl.shadows = LightShadows.None;
                _crystalBeatLights[2 + i] = rl;

                // 2x under-stage cyan/violet floor uplights (Forward+ clustered)
                var upGo = new GameObject($"CrystalFloorUplight_{i}");
                upGo.transform.SetParent(lightsGroup.transform, false);
                upGo.transform.localPosition = new Vector3(coneX[i] * 1.25f, 0.16f, 0.65f);
                var ul = upGo.AddComponent<Light>();
                ul.type = LightType.Point;
                ul.range = 4.5f;
                ul.color = i == 0 ? new Color(0.32f, 0.88f, 1.00f) : new Color(0.72f, 0.44f, 1.00f);
                ul.intensity = 0.85f;
                ul.shadows = LightShadows.None;
                _crystalBeatLights[4 + i] = ul;
            }
            CacheBeatLightKinds();
        }

        private void BuildStarlightParticles(Transform root)
        {
            var psGo = new GameObject("CrystalStarlightParticles");
            psGo.transform.SetParent(root, false);
            psGo.transform.localPosition = new Vector3(0f, 0.15f, -0.35f);
            var ps = psGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = 4.6f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.14f, 0.36f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.062f);
            main.maxParticles = 72;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.45f, 0.94f, 1.00f, 0.65f),
                new Color(0.84f, 0.72f, 1.00f, 0.60f));
            var emission = ps.emission;
            emission.rateOverTime = 16f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 2.15f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            vel.y = new ParticleSystem.MinMaxCurve(0.22f, 0.46f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var pGrad = new Gradient();
            pGrad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0.85f, 0.75f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(pGrad);

            var psRenderer = psGo.GetComponent<ParticleSystemRenderer>();
            Shader psShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (psRenderer != null && psShader != null)
            {
                Texture2D bokehTex = TrackAsset(CreateSoftStarBokehTexture());
                var pMat = TrackAsset(new Material(psShader) { name = "CrystalStarlightParticleMat" });
                if (pMat.HasProperty("_BaseMap")) pMat.SetTexture("_BaseMap", bokehTex);
                if (pMat.HasProperty("_MainTex")) pMat.SetTexture("_MainTex", bokehTex);
                pMat.mainTexture = bokehTex;
                if (pMat.HasProperty("_BaseColor")) pMat.SetColor("_BaseColor", new Color(0.85f, 0.96f, 1f, 0.85f));
                if (pMat.HasProperty("_Surface")) pMat.SetFloat("_Surface", 1f);
                if (pMat.HasProperty("_Blend")) pMat.SetFloat("_Blend", 2f);
                if (pMat.HasProperty("_SrcBlend")) pMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (pMat.HasProperty("_DstBlend")) pMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (pMat.HasProperty("_ZWrite")) pMat.SetFloat("_ZWrite", 0f);
                pMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                pMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                psRenderer.sharedMaterial = pMat;
                psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRenderer.receiveShadows = false;
            }
            ps.Simulate(2.0f, true, true);
            _crystalParticles = ps;
        }
    }
}
