using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Procedural weather particle emitter creation, default preset configuration,
    /// 4-quadrant SDF weather atlas baking, and runtime particle material construction.
    /// </summary>
    public static class MiyukiWeatherParticleFactory
    {
        public static ParticleSystem FindOrCreateEmitter(
            Transform weatherVfxRoot,
            string objName,
            WeatherPreset preset,
            Material mat)
        {
            Transform tf = weatherVfxRoot.Find(objName);
            if (tf != null)
            {
                ParticleSystem existing = tf.GetComponent<ParticleSystem>();
                if (existing != null)
                {
                    ConfigureEmitterDefaults(existing, preset, mat);
                    return existing;
                }
            }

            var go = new GameObject(objName);
            go.transform.SetParent(weatherVfxRoot, false);
            var ps = go.AddComponent<ParticleSystem>();
            ConfigureEmitterDefaults(ps, preset, mat);
            return ps;
        }

        public static void ConfigureEmitterDefaults(ParticleSystem ps, WeatherPreset preset, Material mat)
        {
            if (ps == null) return;
            var main = ps.main;
            var emission = ps.emission;
            var shape = ps.shape;
            var vel = ps.velocityOverLifetime;
            var colLife = ps.colorOverLifetime;
            var sizeLife = ps.sizeOverLifetime;
            var rotLife = ps.rotationOverLifetime;
            var noise = ps.noise;
            var trails = ps.trails;
            var texSheet = ps.textureSheetAnimation;

            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startRotation3D = false;
            rotLife.enabled = false;
            noise.enabled = false;
            trails.enabled = false;

            // 4-Quadrant SDF Particle Atlas (0=CherryBlossom, 1=Snowflake, 2=RainStreak, 3=Starburst)
            texSheet.enabled = true;
            texSheet.mode = ParticleSystemAnimationMode.Grid;
            texSheet.numTilesX = 2;
            texSheet.numTilesY = 2;
            texSheet.animation = ParticleSystemAnimationType.WholeSheet;
            texSheet.cycleCount = 1;
            texSheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                if (mat != null)
                {
                    psr.sharedMaterial = mat;
                    psr.trailMaterial = mat;
                }
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }

            switch (preset)
            {
                case WeatherPreset.LightRain:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(2.05f / 4f);
                    ps.transform.localPosition = new Vector3(0f, 2.34f, -2.29f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.65f);
                    main.startSpeed = 0f; // VelocityOverLifetime drives XY drop; keep particles strictly behind window glass (z < -2.24)
                    main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.028f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.68f, 0.86f, 1.0f, 0.72f), new Color(0.84f, 0.94f, 1.0f, 0.86f));
                    main.maxParticles = 180;
                    emission.rateOverTime = 140f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(2.08f, 0.06f, 0.04f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(-0.18f, -0.08f);
                    vel.y = new ParticleSystem.MinMaxCurve(-3.0f, -2.4f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    if (psr != null)
                    {
                        psr.renderMode = ParticleSystemRenderMode.Stretch;
                        psr.lengthScale = 5.4f;
                        psr.velocityScale = 0.05f;
                    }
                    break;

                case WeatherPreset.Snowflakes:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(1.05f / 4f);
                    ps.transform.localPosition = new Vector3(0f, 2.34f, -2.29f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(3.4f, 5.0f);
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.030f, 0.056f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.95f, 0.98f, 1.0f, 0.88f), new Color(0.82f, 0.92f, 1.0f, 0.96f));
                    main.maxParticles = 140;
                    emission.rateOverTime = 34f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(2.08f, 0.08f, 0.04f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
                    vel.y = new ParticleSystem.MinMaxCurve(-0.48f, -0.28f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    rotLife.enabled = true;
                    rotLife.separateAxes = false;
                    rotLife.z = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);
                    noise.enabled = true;
                    noise.strength = 0.08f;
                    noise.frequency = 0.5f;
                    if (psr != null) psr.renderMode = ParticleSystemRenderMode.Billboard;
                    break;

                case WeatherPreset.CherryBlossoms:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(0.05f / 4f);
                    ps.transform.localPosition = new Vector3(-0.14f, 2.32f, -2.28f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(3.2f, 4.6f);
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.044f, 0.072f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.72f, 0.86f, 0.94f), new Color(1.0f, 0.88f, 0.94f, 0.98f));
                    main.startRotation3D = true;
                    main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    main.maxParticles = 140;
                    emission.rateOverTime = 40f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(1.65f, 0.14f, 0.04f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(0.08f, 0.24f);
                    vel.y = new ParticleSystem.MinMaxCurve(-0.52f, -0.30f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    rotLife.enabled = true;
                    rotLife.separateAxes = true;
                    rotLife.x = new ParticleSystem.MinMaxCurve(-2.2f, 2.2f);
                    rotLife.y = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f);
                    rotLife.z = new ParticleSystem.MinMaxCurve(-1.8f, 1.8f);
                    noise.enabled = true;
                    noise.strength = 0.14f;
                    noise.frequency = 0.65f;
                    if (psr != null) psr.renderMode = ParticleSystemRenderMode.Billboard;
                    break;

                case WeatherPreset.ShootingStars:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(2.05f / 4f);
                    ps.transform.localPosition = new Vector3(-0.24f, 2.16f, -2.32f);
                    ps.transform.localScale = Vector3.one;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.40f, 0.65f);
                    main.startSpeed = 0f;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.026f, 0.044f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.84f, 0.96f, 1.0f, 0.98f), new Color(1.0f, 0.92f, 0.65f, 0.98f));
                    main.maxParticles = 24;
                    emission.rateOverTime = 4.5f;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(1.40f, 0.32f, 0.03f);
                    vel.enabled = true;
                    vel.x = new ParticleSystem.MinMaxCurve(1.6f, 2.4f);
                    vel.y = new ParticleSystem.MinMaxCurve(-1.0f, -0.55f);
                    vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    if (psr != null)
                    {
                        psr.renderMode = ParticleSystemRenderMode.Stretch;
                        psr.lengthScale = 8.0f;
                        psr.velocityScale = 0.08f;
                    }
                    break;

                case WeatherPreset.Fireworks:
                    texSheet.startFrame = new ParticleSystem.MinMaxCurve(3.05f / 4f);
                    ps.transform.localPosition = new Vector3(0.58f, 1.72f, -2.31f);
                    ps.transform.localScale = new Vector3(1f, 1f, 0.05f);
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.75f, 1.15f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.038f, 0.072f);
                    main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.68f, 0.38f, 0.98f), new Color(1.0f, 0.45f, 0.85f, 0.98f));
                    main.gravityModifier = 0.14f;
                    main.maxParticles = 160;
                    emission.rateOverTime = 22f;
                    emission.SetBursts(new[]
                    {
                        new ParticleSystem.Burst(0.0f, 42, 54, 0, 1.1f),
                        new ParticleSystem.Burst(0.55f, 34, 46, 0, 1.1f)
                    });
                    shape.shapeType = ParticleSystemShapeType.Sphere;
                    shape.radius = 0.16f;
                    vel.enabled = false;
                    sizeLife.enabled = true;
                    sizeLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.1f));
                    trails.enabled = true;
                    trails.ratio = 0.80f;
                    trails.lifetime = new ParticleSystem.MinMaxCurve(0.22f);
                    trails.widthOverTrail = new ParticleSystem.MinMaxCurve(0.016f, AnimationCurve.Linear(0f, 1f, 1f, 0.05f));
                    trails.inheritParticleColor = true;
                    if (psr != null)
                    {
                        psr.renderMode = ParticleSystemRenderMode.Stretch;
                        psr.lengthScale = 3.0f;
                        psr.velocityScale = 0.05f;
                    }
                    EnsureFireworkLaunchTrailChild(ps, mat);
                    break;
            }

            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.18f), new GradientAlphaKey(0.85f, 0.72f), new GradientAlphaKey(0f, 1f) });
            colLife.color = new ParticleSystem.MinMaxGradient(grad);
        }

        private static void EnsureFireworkLaunchTrailChild(ParticleSystem parentPs, Material mat)
        {
            if (parentPs == null) return;
            const string childName = "Weather_Fireworks_Launch";
            Transform existing = parentPs.transform.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null) go.transform.SetParent(parentPs.transform, false);
            go.transform.localPosition = new Vector3(0f, -0.78f, 0f);
            go.transform.localScale = Vector3.one;

            var childPs = go.GetComponent<ParticleSystem>();
            if (childPs == null) childPs = go.AddComponent<ParticleSystem>();
            var main = childPs.main;
            var emission = childPs.emission;
            var shape = childPs.shape;
            var vel = childPs.velocityOverLifetime;
            var trails = childPs.trails;
            var texSheet = childPs.textureSheetAnimation;

            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.48f, 0.62f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.038f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.88f, 0.56f, 0.98f), new Color(1.0f, 0.68f, 0.42f, 0.98f));
            main.maxParticles = 16;
            emission.rateOverTime = 2.4f;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(0.45f, 0.04f, 0.02f);
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.14f, 0.14f);
            vel.y = new ParticleSystem.MinMaxCurve(1.35f, 1.65f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            texSheet.enabled = true;
            texSheet.mode = ParticleSystemAnimationMode.Grid;
            texSheet.numTilesX = 2;
            texSheet.numTilesY = 2;
            texSheet.cycleCount = 1;
            texSheet.startFrame = new ParticleSystem.MinMaxCurve(2.05f / 4f);
            texSheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);

            trails.enabled = true;
            trails.ratio = 1.0f;
            trails.lifetime = new ParticleSystem.MinMaxCurve(0.32f);
            trails.widthOverTrail = new ParticleSystem.MinMaxCurve(0.014f, AnimationCurve.Linear(0f, 1f, 1f, 0.05f));
            trails.inheritParticleColor = true;

            var psr = childPs.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                if (mat != null)
                {
                    psr.sharedMaterial = mat;
                    psr.trailMaterial = mat;
                }
                psr.renderMode = ParticleSystemRenderMode.Stretch;
                psr.lengthScale = 4.2f;
                psr.velocityScale = 0.04f;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
            }
        }

        public static Texture2D CreateSdfWeatherAtlas()
        {
            const int size = 512;
            const int half = 256;
            var atlas = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool topHalf = y >= half;
                    bool rightHalf = x >= half;
                    float lx = ((x % half) + 0.5f) / half * 2f - 1f;
                    float ly = ((y % half) + 0.5f) / half * 2f - 1f;
                    Color c = new Color(1f, 1f, 1f, 0f);

                    if (topHalf && !rightHalf)
                    {
                        // Quadrant 0 (Top-Left): Notched 5-petal Cherry Blossom (Sakura)
                        float r = Mathf.Sqrt(lx * lx + ly * ly);
                        float ang = Mathf.Atan2(ly, lx);
                        float sector = Mathf.Repeat(ang + Mathf.PI / 5f, 2f * Mathf.PI / 5f) - Mathf.PI / 5f;
                        float absSec = Mathf.Abs(sector);
                        float petalProfile = 0.80f * Mathf.Cos(absSec * 1.45f) - 0.16f * Mathf.Exp(-absSec * absSec * 140f);
                        float d = r - petalProfile;
                        float alpha = Mathf.Clamp01(1f - (d + 0.03f) / 0.06f);
                        float innerGlow = Mathf.Clamp01(1f - r / 0.72f);
                        float vein = Mathf.Exp(-absSec * absSec * 90f) * (1f - Mathf.Clamp01(r / 0.55f)) * 0.25f;
                        float colMix = Mathf.Clamp01(innerGlow * 0.65f + vein);
                        c = new Color(1f, Mathf.Lerp(0.84f, 0.99f, colMix), Mathf.Lerp(0.92f, 1f, colMix), alpha);
                    }
                    else if (topHalf && rightHalf)
                    {
                        // Quadrant 1 (Top-Right): 6-Arm Crystalline Snowflake
                        float r = Mathf.Sqrt(lx * lx + ly * ly);
                        float ang = Mathf.Atan2(ly, lx);
                        float sector = Mathf.Repeat(ang + Mathf.PI / 6f, Mathf.PI / 3f) - Mathf.PI / 6f;
                        float sx = r * Mathf.Cos(sector);
                        float sy = Mathf.Abs(r * Mathf.Sin(sector));
                        float mainArm = Mathf.Max(sy - 0.042f, sx - 0.86f);
                        mainArm = Mathf.Max(mainArm, -sx);
                        // 45-degree side branches at sx = 0.36 and 0.60
                        float b1 = Mathf.Abs((sx - 0.36f) - sy * 0.95f) * 0.707f - 0.028f;
                        b1 = Mathf.Max(b1, sy - 0.34f);
                        float b2 = Mathf.Abs((sx - 0.60f) - sy * 0.95f) * 0.707f - 0.024f;
                        b2 = Mathf.Max(b2, sy - 0.22f);
                        float core = Mathf.Max(r - 0.18f, Mathf.Abs(sy) - 0.15f);
                        float sdf = Mathf.Min(Mathf.Min(mainArm, b1), Mathf.Min(b2, core));
                        float alpha = Mathf.Clamp01(1f - (sdf + 0.015f) / 0.045f) * Mathf.Clamp01((0.94f - r) * 8f);
                        c = new Color(0.94f, 0.98f, 1f, alpha);
                    }
                    else if (!topHalf && !rightHalf)
                    {
                        // Quadrant 2 (Bottom-Left): Tapered Rain / Meteor Streak
                        float widthAtY = Mathf.Lerp(0.05f, 0.22f, Mathf.Clamp01((ly + 0.9f) / 1.8f));
                        float dx = Mathf.Abs(lx) / Mathf.Max(0.03f, widthAtY);
                        float dyFade = Mathf.Clamp01((ly + 0.92f) / 1.25f) * Mathf.Clamp01((0.92f - ly) / 0.28f);
                        float core = Mathf.Clamp01(1f - dx);
                        float alpha = Mathf.Pow(core, 1.55f) * dyFade;
                        c = new Color(1f, 1f, 1f, alpha);
                    }
                    else
                    {
                        // Quadrant 3 (Bottom-Right): 4-Point Starburst / Firework Spark
                        float r = Mathf.Sqrt(lx * lx + ly * ly);
                        float core = Mathf.Exp(-r * r * 26f);
                        float rayX = Mathf.Exp(-Mathf.Abs(ly) * 18f) * Mathf.Clamp01(1f - Mathf.Abs(lx));
                        float rayY = Mathf.Exp(-Mathf.Abs(lx) * 18f) * Mathf.Clamp01(1f - Mathf.Abs(ly));
                        float alpha = Mathf.Clamp01(core + (rayX + rayY) * 0.75f) * Mathf.Clamp01((0.95f - r) * 5f);
                        c = new Color(1f, 1f, 1f, alpha);
                    }
                    pixels[y * size + x] = c;
                }
            }
            atlas.SetPixels(pixels);
            atlas.Apply();
            return atlas;
        }

        public static Material CreateRuntimeParticleMaterial(Func<Texture2D> atlasProvider, bool alphaBlend)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) return null;
            var mat = new Material(sh);
            if (Application.isPlaying) mat.hideFlags = HideFlags.HideAndDontSave;
            Texture2D atlas = atlasProvider != null ? atlasProvider() : null;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", atlas);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", atlas);
            mat.mainTexture = atlas;
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)(alphaBlend ? BlendMode.OneMinusSrcAlpha : BlendMode.One));
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }
    }
}
