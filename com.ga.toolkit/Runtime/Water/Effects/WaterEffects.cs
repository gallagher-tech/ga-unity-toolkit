using UnityEngine;

namespace GAToolkit.Water
{
    /// <summary>
    /// The toolkit's own water effects: rain ripples, splashes and wakes, drawn with particles
    /// laid flat on the water. Needs no add-ons and no texture files (textures are made in code).
    ///
    /// Rain ripples follow ResolvedWater.RainRipples (the weather link raises it while it rains).
    /// Splashes and wakes are requested through the WaterManager by WaterBuoyancy and WaterWake.
    ///
    /// To use a package's effects instead (e.g. SW3 Dynamic Effects), add a component that
    /// implements IWaterEffects and disable this one.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Water/Water Effects")]
    [DisallowMultipleComponent]
    public class WaterEffects : MonoBehaviour, IWaterEffects
    {
        #region Inspector

        [Tooltip("Leave empty to use the scene's WaterManager.")]
        [SerializeField] private WaterManager waterManager;

        [Tooltip("Optional particle material. Leave empty to use a simple built-in one.")]
        [SerializeField] private Material particleMaterial;

        [Header("Rain ripples")]
        [Tooltip("Ripples appear around this camera. Leave empty for the main camera.")]
        public Transform rippleCentre;
        [Min(1f), Tooltip("Radius (metres) around the camera that gets ripples.")]
        public float rippleRadius = 25f;
        [Min(0f), Tooltip("Ripples per second at full rain.")]
        public float ripplesPerSecond = 400f;
        [Tooltip("Smallest and largest ripple size (metres).")]
        public Vector2 rippleSize = new Vector2(0.25f, 0.7f);
        [Min(0.05f), Tooltip("How long one ripple lasts (seconds).")]
        public float rippleLife = 0.7f;
        public Color rippleColor = new Color(1f, 1f, 1f, 0.35f);

        [Header("Splashes")]
        [Min(0f), Tooltip("Droplets thrown by a full-strength splash.")]
        public int splashDroplets = 40;
        [Min(0f), Tooltip("How high (m/s upwards) a full-strength splash throws droplets.")]
        public float splashHeight = 5f;
        public Color splashColor = new Color(0.95f, 0.98f, 1f, 0.8f);

        [Header("Wakes")]
        [Min(0.05f), Tooltip("How long wake foam stays on the water (seconds).")]
        public float wakeLife = 3f;
        [Min(0f), Tooltip("How fast the wake spreads sideways, per m/s of the object's speed.")]
        public float wakeSpread = 0.25f;
        [Range(0f, 1f), Tooltip("How much wake foam rides up and down with the waves.")]
        public float followWaves = 1f;
        public Color wakeColor = new Color(1f, 1f, 1f, 0.6f);

        #endregion

        #region State

        private ParticleSystem ripples, foam, droplets;
        private ParticleSystem.Particle[] buffer;
        private float rippleCarry;
        private Camera cachedCamera;
        private Material ringMaterial, softMaterial;

        public WaterManager Manager => waterManager;

        #endregion

        #region Lifecycle

        void OnEnable()
        {
            if (waterManager == null) waterManager = WaterManager.Find();
            if (waterManager != null) waterManager.Register(this);
            if (ripples == null) Build();
        }

        void OnDisable()
        {
            if (waterManager != null) waterManager.Unregister(this);
        }

        void OnDestroy()
        {
            // Only clean up what Build() made - never a material assigned in the inspector.
            foreach (var m in new[] { ringMaterial, softMaterial })
            {
                if (m == null || m == particleMaterial) continue;
                Destroy(m.mainTexture);
                Destroy(m);
            }
        }

        void Update()
        {
            if (waterManager == null) return;
            EmitRain(waterManager.Current.RainRipples);
        }

        void LateUpdate()
        {
            if (waterManager != null && followWaves > 0f) RideWaves(foam);
        }

        #endregion

        #region Effects

        private void EmitRain(float amount)
        {
            if (amount <= 0f || ripplesPerSecond <= 0f) { rippleCarry = 0f; return; }

            Transform centre = rippleCentre;
            if (centre == null)
            {
                if (cachedCamera == null) cachedCamera = Camera.main;
                centre = cachedCamera != null ? cachedCamera.transform : transform;
            }

            rippleCarry += ripplesPerSecond * amount * Time.deltaTime;
            int count = Mathf.Min((int)rippleCarry, 200);
            rippleCarry -= (int)rippleCarry;

            var emit = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = rippleColor, startLifetime = rippleLife };
            Vector3 c = centre.position;
            for (int i = 0; i < count; i++)
            {
                Vector2 r = Random.insideUnitCircle * rippleRadius;
                Vector3 p = new Vector3(c.x + r.x, 0f, c.z + r.y);
                p.y = waterManager.GetHeight(p) + 0.02f;
                emit.position = p;
                emit.startSize = Random.Range(rippleSize.x, rippleSize.y);
                ripples.Emit(emit, 1);
            }
        }

        public void Splash(Vector3 position, float strength)
        {
            if (droplets == null) return;
            strength = Mathf.Clamp01(strength);

            var emit = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = splashColor };
            int n = Mathf.Max(4, Mathf.RoundToInt(splashDroplets * strength));
            for (int i = 0; i < n; i++)
            {
                Vector2 r = Random.insideUnitCircle;
                emit.position = position + new Vector3(r.x, 0f, r.y) * 0.3f;
                emit.velocity = new Vector3(r.x * 1.5f, Random.Range(0.4f, 1f) * splashHeight * Mathf.Lerp(0.4f, 1f, strength), r.y * 1.5f);
                emit.startSize = Random.Range(0.05f, 0.15f);
                emit.startLifetime = Random.Range(0.6f, 1.2f);
                droplets.Emit(emit, 1);
            }

            // A ring of foam where it went in.
            var ring = new ParticleSystem.EmitParams
            {
                applyShapeToPosition = false, position = position + Vector3.up * 0.03f, startColor = splashColor,
                startSize = Mathf.Lerp(0.8f, 2.5f, strength), startLifetime = 1.2f,
            };
            ripples.Emit(ring, 1);
            foam.Emit(new ParticleSystem.EmitParams
            {
                applyShapeToPosition = false, position = position + Vector3.up * 0.03f, startColor = wakeColor,
                startSize = Mathf.Lerp(1f, 3f, strength), startLifetime = wakeLife * 0.6f,
            }, 1);
        }

        public void Wake(Vector3 position, Vector3 velocity, float width)
        {
            if (foam == null) return;
            Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
            float speed = flat.magnitude;
            if (speed < 0.01f) return;

            Vector3 side = Vector3.Cross(Vector3.up, flat / speed);
            var emit = new ParticleSystem.EmitParams
            {
                applyShapeToPosition = false, startColor = wakeColor, startLifetime = wakeLife,
            };

            // Two foam trails spreading out to the sides (the V of a wake), plus churn behind.
            for (int s = -1; s <= 1; s += 2)
            {
                emit.position = position + side * (s * width * 0.5f) + Vector3.up * 0.03f;
                emit.velocity = side * (s * speed * wakeSpread);
                emit.startSize = width * Random.Range(0.5f, 0.8f);
                foam.Emit(emit, 1);
            }
            emit.position = position + Vector3.up * 0.03f;
            emit.velocity = Vector3.zero;
            emit.startSize = width * Random.Range(0.7f, 1.1f);
            foam.Emit(emit, 1);
        }

        /// <summary>Keeps flat particles sitting on the moving wave surface.</summary>
        private void RideWaves(ParticleSystem system)
        {
            int count = system.particleCount;
            if (count == 0) return;
            if (buffer == null || buffer.Length < system.main.maxParticles)
                buffer = new ParticleSystem.Particle[system.main.maxParticles];

            count = system.GetParticles(buffer, count);
            for (int i = 0; i < count; i++)
            {
                Vector3 p = buffer[i].position;
                float target = waterManager.GetHeight(p) + 0.03f;
                p.y = Mathf.Lerp(p.y, target, followWaves);
                buffer[i].position = p;
                Vector3 v = buffer[i].velocity; v.y = 0f; buffer[i].velocity = v;
            }
            system.SetParticles(buffer, count);
        }

        #endregion

        #region Building the particle systems

        private void Build()
        {
            ringMaterial = particleMaterial != null ? particleMaterial : MakeMaterial(MakeRingTexture(), "Ripple");
            softMaterial = particleMaterial != null ? particleMaterial : MakeMaterial(MakeSoftTexture(), "Foam");

            ripples = MakeSystem("Rain Ripples", ringMaterial, ParticleSystemRenderMode.HorizontalBillboard, 3000,
                Grow(0.2f, 1f), Fade(0.6f), 0f);
            foam = MakeSystem("Wake Foam", softMaterial, ParticleSystemRenderMode.HorizontalBillboard, 2000,
                Grow(0.6f, 1.8f), Fade(0.3f), 0f);
            droplets = MakeSystem("Splash Droplets", softMaterial, ParticleSystemRenderMode.Stretch, 600,
                Grow(1f, 0.5f), Fade(0.7f), 1f);

            var r = droplets.GetComponent<ParticleSystemRenderer>();
            r.velocityScale = 0.05f;
            r.lengthScale = 1.5f;

            // Foam slows as it spreads.
            var limit = foam.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.drag = 1.5f;
        }

        private ParticleSystem MakeSystem(string label, Material material, ParticleSystemRenderMode mode, int max,
            ParticleSystem.MinMaxCurve size, ParticleSystem.MinMaxGradient color, float gravity)
        {
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            go.hideFlags = HideFlags.DontSave;

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.startSpeed = 0f;
            main.gravityModifier = gravity;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = size;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = color;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = mode;
            renderer.sharedMaterial = material;
            renderer.alignment = ParticleSystemRenderSpace.World;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            ps.Play();
            return ps;
        }

        private static ParticleSystem.MinMaxCurve Grow(float from, float to) =>
            new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, from, 1f, to));

        private static ParticleSystem.MinMaxGradient Fade(float holdUntil)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(1f, holdUntil), new GradientAlphaKey(0f, 1f) });
            return new ParticleSystem.MinMaxGradient(g);
        }

        private static Material MakeMaterial(Texture2D texture, string label)
        {
            // Sprites/Default is unlit, alpha-blended and always included in builds; it renders
            // fine in URP. Drawn just after the (transparent) water.
            var m = new Material(Shader.Find("Sprites/Default")) { name = "GA Water " + label + " (Runtime)", mainTexture = texture };
            m.renderQueue = 3100;
            return m;
        }

        private static Texture2D MakeRingTexture()
        {
            const int size = 64;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Ripple Ring" };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                // A thin bright ring with a faint inner ring, like a raindrop ripple.
                float ring = Mathf.Exp(-Mathf.Pow((d - 0.82f) / 0.06f, 2f)) + 0.4f * Mathf.Exp(-Mathf.Pow((d - 0.55f) / 0.05f, 2f));
                px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(ring) * 255));
            }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        private static Texture2D MakeSoftTexture()
        {
            const int size = 64;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Soft Foam" };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                // Soft blob with a little breakup so foam doesn't look like perfect dots.
                float noise = Mathf.PerlinNoise(x * 0.18f, y * 0.18f);
                float a = Mathf.Clamp01(1f - d) * Mathf.Lerp(0.55f, 1f, noise);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.SmoothStep(0f, 1f, a) * 255));
            }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        #endregion
    }
}
