using System.Collections.Generic;
using StylizedWater3;
using UnityEngine;

namespace GAToolkit.Examples.RealisticOcean
{
    /// <summary>
    /// Realistic ocean (experiment): Stylized Water 3 pushed as far towards a physically based,
    /// Crest-like open ocean as it goes. Standalone: no designer, weather or water manager.
    ///
    /// - Uses SW3's Ocean prefab (a camera-following grid that is dense up close and coarse far
    ///   away, like Crest's) with a copy of SW3's "Realistic" material.
    /// - Waves: a play-mode wave profile with many sizes, from short chop to long swell, sized the
    ///   way real seas are (short waves small, long waves taller), all spread around one wind.
    /// - Look: very dark, saturated deep water; light only glowing through thin wave tops; strong
    ///   sky reflection at grazing angles; a soft sun path with fine glitter; no foam by default.
    ///
    /// Every value is applied live while playing, so it can be tuned in the Inspector.
    /// Nothing in Stylized Water 3's own files changes.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Realistic Ocean")]
    public class RealisticOcean : MonoBehaviour
    {
        [SerializeField, Tooltip("SW3 material to start from (StylizedWater3_Realistic).")]
        private Material baseMaterial;

        [SerializeField, Tooltip("SW3 wave profile to copy (Ocean Wave Profile). Only used as a starting asset.")]
        private WaveProfile baseWaves;

        [SerializeField, Tooltip("Water surfaces to drive. Empty = every SW3 water object under this object.")]
        private List<WaterObject> surfaces = new List<WaterObject>();

        [Header("Waves")]
        [Range(4, 32)] public int waveSizes = 16;
        [Tooltip("Shortest and longest wave, in metres.")]
        public Vector2 wavelength = new Vector2(5f, 140f);
        [Tooltip("Height of the smallest and largest waves, in metres.")]
        public Vector2 waveHeight = new Vector2(0.04f, 0.9f);
        [Range(0f, 1f), Tooltip("Short waves are smaller than long ones (real seas: high).")]
        public float shortWavesSmaller = 0.65f;
        [Tooltip("Sharpness of the crests (min, max). Too high folds the surface into slabs.")]
        public Vector2 crestSharpness = new Vector2(0.04f, 0.22f);
        [Range(0f, 360f)] public float windDirection = 35f;
        [Range(0f, 180f), Tooltip("Lower = orderly swell; higher = confused sea.")]
        public float directionSpread = 60f;
        [Range(0f, 3f), Tooltip("Overall wave height.")]
        public float seaState = 1f;
        [Range(0f, 3f)] public float waveSpeed = 1f;
        public int seed = 11;

        [Header("Colour")]
        [ColorUsage(false, true)] public Color deepColor = new Color(0.004f, 0.018f, 0.055f, 1f);
        [ColorUsage(true, true), Tooltip("Colour where light passes through. Alpha = see-through.")]
        public Color shallowColor = new Color(0.0f, 0.09f, 0.12f, 1f);
        [ColorUsage(true, true), Tooltip("Tint at grazing angles, towards the horizon.")]
        public Color horizonColor = new Color(0.16f, 0.24f, 0.32f, 0.2f);
        [Range(0f, 2f), Tooltip("Blue-green light glowing through thin wave tops.")]
        public float subsurface = 0.45f;

        [Header("Light")]
        [Range(0f, 1f)] public float reflection = 0.95f;
        [Range(1f, 10f), Tooltip("Higher = reflections only at grazing angles (physically correct is about 5).")]
        public float fresnel = 5f;
        [Range(0f, 10f), Tooltip("Sun's reflection. Too high blows out to flat white.")]
        public float sunHighlight = 3f;
        [Range(0f, 1f)] public float sunHighlightSize = 0.9f;
        [Range(0f, 1f), Tooltip("How much the waves break up the sun's reflection into a long path.")]
        public float sunBreakup = 0.8f;
        [Range(0f, 1f)] public float glitter = 0.15f;

        [Header("Surface detail")]
        [Range(0f, 1f)] public float rippleStrength = 0.25f;
        [Tooltip("Size of one tile of ripples, in metres.")]
        public float rippleTileMetres = 6f;
        [Range(0f, 2f)] public float rippleSpeed = 0.6f;

        [Header("Foam")]
        public bool crestFoam = false;
        [Tooltip("Wave height (relative) where whitecaps start and are solid.")]
        public Vector2 whitecaps = new Vector2(1.1f, 1.6f);

        private Material material;
        private WaveProfile waves;
        private int wavesHash;

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            if (surfaces.Count == 0) surfaces.AddRange(GetComponentsInChildren<WaterObject>(true));
            if (surfaces.Count == 0) surfaces.AddRange(FindObjectsByType<WaterObject>(FindObjectsSortMode.None));
            if (baseMaterial == null && surfaces.Count > 0) baseMaterial = surfaces[0].material;
            if (baseMaterial == null)
            {
                Debug.LogError("[Realistic Ocean] Needs an SW3 water surface and a base material.", this);
                enabled = false;
                return;
            }

            material = new Material(baseMaterial) { name = "Realistic Ocean (runtime)" };
            waves = baseWaves != null ? Instantiate(baseWaves) : ScriptableObject.CreateInstance<WaveProfile>();
            waves.name = "Realistic Ocean Waves (runtime)";
            wavesHash = 0;
            Apply();
            foreach (var s in surfaces) if (s != null) s.AssignMaterial(material);
            // SW3's ocean grid keeps its own material reference and re-applies it to every tile.
            var ocean = FindAnyObjectByType<OceanFollowBehaviour>();
            if (ocean != null)
            {
                ocean.material = material;
                ocean.ApplyMaterial();
            }
            Debug.Log($"[Realistic Ocean] Driving {surfaces.Count} water surfaces.", this);
        }

        void OnDisable()
        {
            if (material != null) Destroy(material);
            if (waves != null) Destroy(waves);
        }

        void Update()
        {
            if (Application.isPlaying && material != null) Apply();
        }

        private void Apply()
        {
            BuildWaves();
            var m = material;

            m.SetFloat("_WavesOn", 1f); m.EnableKeyword("_WAVES");
            m.SetFloat("_WaveHeight", seaState);
            m.SetFloat("_WaveSteepness", 1f);
            m.SetFloat("_WaveFrequency", 1f);
            m.SetFloat("_WaveSpeed", waveSpeed);
            m.SetFloat("_WaveMaxLayers", WaveProfile.MAX_LAYERS);
            m.SetFloat("_WaveNormalStr", 1f);
            waves.ApplyToMaterial(m);

            m.SetColor("_BaseColor", deepColor);
            m.SetColor("_ShallowColor", shallowColor);
            m.SetColor("_HorizonColor", horizonColor);
            m.SetFloat("_TranslucencyStrength", subsurface);
            m.SetFloat("_TranslucencyExp", 6f);              // glow only through the thinnest wave tops, not broad pale patches
            m.SetFloat("_TranslucencyCurvatureMask", 0.85f);

            // Caustics: the light patterns on a sea floor. Open ocean has no visible floor, and
            // without one SW3 draws them on the surface as white swirls that read as foam.
            // Refraction / see-through: the water is transparent, and with no sea floor in the scene
            // what's "behind" it on screen is the sky. Wherever ripples bend the view, patches of
            // sky showed through as hard-edged tan blobs. Open ocean is effectively opaque.
            m.SetFloat("_RefractionOn", 0f);
            m.DisableKeyword("_REFRACTION");
            m.SetFloat("_ScreenSpaceReflectionsEnabled", 0f);
            m.DisableKeyword("_SCREENSPACEREFLECTIONSENABLED_ON");
            m.DisableKeyword("_SCREEN_SPACE_REFLECTIONS");
            m.SetFloat("_DepthVertical", 0.5f);   // reach the deep colour almost immediately
            m.SetFloat("_DepthHorizontal", 0.01f);

            m.SetFloat("_CausticsOn", 0f);
            m.SetFloat("_CausticsBrightness", 0f);
            m.DisableKeyword("_CAUSTICS");

            m.SetFloat("_ReflectionStrength", reflection);
            m.SetFloat("_ReflectionFresnel", fresnel);
            m.SetFloat("_ReflectionDistortion", 0.25f);
            m.SetFloat("_SunReflectionStrength", sunHighlight);
            m.SetFloat("_SunReflectionSize", sunHighlightSize);
            m.SetFloat("_SunReflectionPerturbance", sunBreakup);
            m.SetFloat("_SunReflectionSharp", 0f);
            m.SetFloat("_SparkleIntensity", glitter);

            float tiling = 1f / Mathf.Max(0.5f, rippleTileMetres);
            m.SetFloat("_NormalStrength", rippleStrength);
            m.SetVector("_NormalTiling", new Vector4(tiling, tiling, 0f, 0f));
            m.SetFloat("_NormalSpeed", rippleSpeed);
            m.SetFloat("_DistanceNormalsOn", 1f); m.EnableKeyword("_DISTANCE_NORMALS");

            // Foam: SW3's "Realistic" material has a faint foam layer over the whole sea plus foam
            // on slopes and crests. All of it is switched off unless Crest Foam is ticked.
            m.SetFloat("_FoamOn", crestFoam ? 1f : 0f);
            m.SetFloat("_FoamBaseAmount", 0f);
            m.SetFloat("_FoamStrength", crestFoam ? 1f : 0f);
            m.SetFloat("_FoamOpacity", crestFoam ? 0.6f : 0f);
            m.SetFloat("_FoamWaveAmount", crestFoam ? 1f : 0f);
            m.SetFloat("_FoamBubblesStrength", 0f);
            m.SetFloat("_SlopeFoam", 0f);
            m.SetFloat("_IntersectionFoamOn", 0f);
            m.DisableKeyword("_INTERSECTION_FOAM");
            m.DisableKeyword("_SURFACE_FOAM_DUAL");
            if (crestFoam)
            {
                m.EnableKeyword("_SURFACE_FOAM_SINGLE");
                m.SetVector("_FoamCrestMinMaxHeight", new Vector4(whitecaps.x, whitecaps.y, 0f, 0f));
            }
            else
            {
                m.DisableKeyword("_SURFACE_FOAM_SINGLE");
            }
        }

        /// <summary>Rebuilds the wave layers only when a wave setting changed.</summary>
        private void BuildWaves()
        {
            int hash = (waveSizes, wavelength, waveHeight, shortWavesSmaller, crestSharpness, windDirection, directionSpread, seed).GetHashCode();
            if (hash == wavesHash) return;
            wavesHash = hash;

            var p = waves.proceduralSettings;
            p.seed = seed;
            p.numLayers = waveSizes;
            p.minMaxWaveLength = wavelength;
            p.minMaxAmplitude = waveHeight;
            p.amplitudeByLength = shortWavesSmaller;
            p.minMaxSteepness = crestSharpness;
            p.steepnessByLength = 0.4f;
            p.directionBase = windDirection;
            p.directionAngleVariation = directionSpread;
            waves.waveLengthMultiplier = 1f;
            waves.amplitudeMultiplier = 1f;
            waves.steepnessMultiplier = 1f;
            p.Apply(waves);
            waves.RecalculateAverages();
            foreach (var s in surfaces) if (s != null) s.ApplyInstancedProperties();
        }
    }
}
