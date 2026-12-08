using StylizedWater3;
using Unity.Mathematics;
using UnityEngine;

namespace GAToolkit.Water.StylizedWater3Integration
{
    /// <summary>
    /// Connects the GA WaterManager to Stylized Water 3.
    ///
    /// SW3 draws the water. This adapter writes the blended WaterState values (waves, colours,
    /// foam, reflections, caustics) into the water material each frame, and answers height
    /// queries by repeating SW3's own wave maths, so floating objects match the waves on screen.
    ///
    /// Feature switches that cannot blend (river mode, caustics on/off, planar reflections,
    /// intersection foam) stay on the material, set up in SW3's own material inspector.
    ///
    /// In Play mode the adapter works on its own copy of the water material, so tuning never
    /// changes SW3's material files on disk.
    ///
    /// This whole assembly only compiles when GA_STYLIZEDWATER3 is defined (Tools > GA > Integrations).
    /// </summary>
    [AddComponentMenu("GA Toolkit/Water/Stylized Water 3 Adapter")]
    [DisallowMultipleComponent]
    public class StylizedWater3Adapter : WaterAdapter, IWaterHeightProvider
    {
        #region Inspector

        [Tooltip("The SW3 water surface this adapter drives. Leave empty to use the one on this GameObject.")]
        [SerializeField] private WaterObject waterObject;

        [Tooltip("The Wave Profile used in the water material's Waves section. Needed for floating objects to follow the waves; without it they float on a flat surface.")]
        [SerializeField] private WaveProfile waveProfile;

        [Header("What the water state controls")]
        [Tooltip("Wave height, steepness and speed.")]
        [SerializeField] private bool applyWaves = true;
        [Tooltip("Deep, shallow and horizon colours.")]
        [SerializeField] private bool applyColours = true;
        [Tooltip("Foam, surface detail, reflections and caustics.")]
        [SerializeField] private bool applySurface = true;

        [Header("Scene settings")]
        [Tooltip("Replace the material's wave fade distance. SW3 fades waves out with distance from the camera; wide sea views need the fade pushed further out, or distant water looks calm.")]
        [SerializeField] private bool overrideWaveFade = false;

        [Tooltip("Distance from the camera (metres) where waves start fading out (x), and where they are gone (y).\n" +
                 "Put x above y to flip it: waves are calm near the camera and build up with distance - " +
                 "e.g. (45, 12) for a view from the beach, so waves settle as they reach the shore.")]
        [SerializeField] private Vector2 waveFadeDistance = new Vector2(60f, 300f);

        #endregion

        #region State

        private static readonly int WaveFadeDistance = Shader.PropertyToID("_WaveFadeDistance");

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ShallowColor = Shader.PropertyToID("_ShallowColor");
        private static readonly int HorizonColor = Shader.PropertyToID("_HorizonColor");
        private static readonly int WaveSteepness = Shader.PropertyToID("_WaveSteepness");
        private static readonly int FoamBaseAmount = Shader.PropertyToID("_FoamBaseAmount");
        private static readonly int FoamStrength = Shader.PropertyToID("_FoamStrength");
        private static readonly int NormalStrength = Shader.PropertyToID("_NormalStrength");
        private static readonly int ReflectionStrength = Shader.PropertyToID("_ReflectionStrength");
        private static readonly int CausticsBrightness = Shader.PropertyToID("_CausticsBrightness");

        private Material material;
        private Bounds bounds;
        private float boundsTime = -1f;

        public WaterObject Water => waterObject;
        public WaveProfile Waves { get => waveProfile; set => waveProfile = value; }

        /// <summary>The material being driven (the Play-mode copy while playing).</summary>
        public Material WaterMaterial => EnsureMaterial();

        #endregion

        #region Material

        protected override void OnEnable()
        {
            if (waterObject == null) waterObject = GetComponent<WaterObject>();
            if (waterObject == null && WaterObject.Instances.Count > 0) waterObject = WaterObject.Instances[0];
            if (waterObject == null)
                Debug.LogWarning("[StylizedWater3Adapter] No SW3 Water Object found. Assign one under Water Object.", this);
            base.OnEnable();
        }

        /// <summary>
        /// While playing, swaps in a copy of the water material so changes never reach SW3's files.
        /// </summary>
        private Material EnsureMaterial()
        {
            if (material != null) return material;
            if (waterObject == null) return null;

            Material source = waterObject.material != null ? waterObject.material : waterObject.FetchWaterMaterial();
            if (source == null) return null;

            if (Application.isPlaying)
            {
                material = new Material(source) { name = source.name + " (Runtime)" };
                waterObject.AssignMaterial(material);
            }
            else
            {
                material = source;
            }

            if (waveProfile != null && waveProfile.averageSteepness <= 0f)
                waveProfile.RecalculateAverages();
            return material;
        }

        private bool materialHandedOver;

        /// <summary>
        /// Hands the adapter a material that something else drives (e.g. a designer's water
        /// environment). The water shows it and floating objects follow its waves, and the adapter
        /// stops writing water-state values into it. Call again whenever the material is replaced.
        /// </summary>
        public void UseMaterial(Material m, WaveProfile profile)
        {
            if (waterObject == null) waterObject = GetComponent<WaterObject>();
            if (waterObject == null && WaterObject.Instances.Count > 0) waterObject = WaterObject.Instances[0];
            materialHandedOver = true;
            waveProfile = profile;
            if (waveProfile != null && waveProfile.averageSteepness <= 0f) waveProfile.RecalculateAverages();
            if (m == null || m == material) return;
            material = m;
            if (waterObject != null) waterObject.AssignMaterial(m);
        }

        public override void ApplyWater(in ResolvedWater water)
        {
            if (!Application.isPlaying || materialHandedOver) return;
            Material m = EnsureMaterial();
            if (m == null) return;

            if (applyWaves)
            {
                m.SetFloat(ShaderParams.Properties._WaveHeight, water.WaveHeight);
                m.SetFloat(WaveSteepness, water.WaveSteepness);
                if (water.WaveFrequency > 0f) m.SetFloat(ShaderParams.Properties._WaveFrequency, water.WaveFrequency);
                m.SetFloat(ShaderParams.Properties._WaveSpeed, water.WaveSpeed);
                m.SetFloat(ShaderParams.Properties._Speed, water.AnimationSpeed);
            }

            if (overrideWaveFade)
            {
                // SW3's fade is saturate((y - distance) / (y - x)), so x > y works and reverses it.
                Vector2 f = waveFadeDistance;
                if (Mathf.Approximately(f.x, f.y)) f.y = f.x + 0.01f;
                m.SetVector(WaveFadeDistance, new Vector4(f.x, f.y, 0f, 0f));
            }

            if (applyColours)
            {
                m.SetColor(BaseColor, water.DeepColor);
                m.SetColor(ShallowColor, water.ShallowColor);
                m.SetColor(HorizonColor, water.HorizonColor);
            }

            if (applySurface)
            {
                m.SetFloat(FoamBaseAmount, water.FoamAmount);
                m.SetFloat(FoamStrength, water.FoamStrength);
                m.SetFloat(NormalStrength, water.SurfaceDetail);
                m.SetFloat(ReflectionStrength, water.ReflectionStrength);
                m.SetFloat(CausticsBrightness, water.CausticsBrightness);
            }
        }

        #endregion

        #region Height

        /// <summary>
        /// Water height at a point, using the same Gerstner wave maths as SW3's shader (its CPU
        /// method). Returns false when the point is not over this water surface.
        /// </summary>
        public bool TryGetHeight(Vector3 worldPosition, out float height)
        {
            height = 0f;
            if (waterObject == null || waterObject.meshRenderer == null) return false;

            // Is the point over this surface? (Bounds re-read at most once per frame.)
            if (boundsTime != Time.time)
            {
                bounds = waterObject.meshRenderer.bounds;
                boundsTime = Time.time;
            }
            if (worldPosition.x < bounds.min.x || worldPosition.x > bounds.max.x ||
                worldPosition.z < bounds.min.z || worldPosition.z > bounds.max.z)
                return false;

            float level = waterObject.transform.position.y;
            height = level;

            Material m = EnsureMaterial();
            if (m == null || waveProfile == null || waveProfile.layers == null || waveProfile.layers.Length < 2) return true;
            if (!m.IsKeywordEnabled(ShaderParams.Keywords.Waves)) return true;

            Vector4 dir = m.GetVector(ShaderParams.Properties._Direction);
            // Match SW3's shader, not its Gerstner.cs: with normal time the shader applies the animation
            // speed twice to waves (TIME_VERTEX already includes _Speed, then it multiplies by _Speed again).
            // With a custom time its unbracketed macro swallows the first one, so it's applied once.
            float animationSpeed = m.GetFloat(ShaderParams.Properties._Speed);
            float speed = (WaterObject.CustomTime > 0f ? animationSpeed : animationSpeed * animationSpeed)
                          * m.GetFloat(ShaderParams.Properties._WaveSpeed);
            float frequency = m.GetFloat(ShaderParams.Properties._WaveFrequency);
            int layers = Mathf.RoundToInt(m.GetFloat(ShaderParams.Properties._WaveMaxLayers));
            float waveHeight = m.GetFloat(ShaderParams.Properties._WaveHeight);
            float time = WaterObject.CustomTime > 0f ? WaterObject.CustomTime : Time.time;

            // SW3 fades waves out with distance from the camera; match it so objects float on the waves you see.
            waveHeight *= DistanceFade(m, worldPosition);
            if (waveHeight <= 0f) return true;

            int count = Mathf.Min(layers, waveProfile.layers.Length - 1);
            height = Gerstner.ComputeHeight(waveProfile, level, new float2(worldPosition.x, worldPosition.z),
                frequency, speed * time, new float2(dir.x, dir.y), new float3(1f, waveHeight, 1f), count);
            return true;
        }

        /// <summary>The shader's distance fade (DistanceFadeMask): 1 near the camera, 0 past the fade end.</summary>
        private static float DistanceFade(Material m, Vector3 worldPosition)
        {
            Camera cam = Camera.main;
            if (cam == null || !m.HasProperty(WaveFadeDistance)) return 1f;
            Vector4 fade = m.GetVector(WaveFadeDistance);
            if (Mathf.Approximately(fade.x, fade.y)) return 1f; // x > y is valid: calm near the camera
            float distance = Vector3.Distance(cam.transform.position, worldPosition);
            return Mathf.Clamp01((fade.y - distance) / (fade.y - fade.x));
        }

        #endregion
    }
}
