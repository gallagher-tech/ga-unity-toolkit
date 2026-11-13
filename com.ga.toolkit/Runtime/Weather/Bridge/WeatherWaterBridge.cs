using System;
using System.Collections.Generic;
using GAToolkit.Water;
using UnityEngine;

namespace GAToolkit.Weather.WaterBridge
{
    /// <summary>
    /// Lets the weather drive the water, so a building storm also builds the sea.
    ///
    /// Three links, each with its own strength (0 = off, 1 = the weather fully decides):
    /// - Wind: wind strength scales the waves and whips up foam, through a curve.
    /// - Pairing table: "when the weather is X, the water should look like Y". Follows the
    ///   weather's own transition (its Water window), so the sea changes in step with the sky.
    /// - Rain: rain and sleet add ripples.
    ///
    /// The water's own state is the starting point; these links pull it towards the weather.
    ///
    /// Weather and water never reference each other: GAToolkit.Weather and GAToolkit.Water are
    /// separate assemblies, so each works on its own. This assembly references both and is the
    /// only place they meet - which is why the pairing table lives here, not on the states.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Weather/Weather Water Bridge")]
    [DisallowMultipleComponent]
    public class WeatherWaterBridge : MonoBehaviour, IWaterModifier
    {
        [Serializable]
        public class Pairing
        {
            public WeatherState weather;
            public WaterState water;
        }

        public enum WindSource
        {
            [Tooltip("The simulated wind (COZY's, if the COZY adapter is in the scene).")]
            Wind,
            [Tooltip("Each weather state's Wave Intensity value.")]
            StateWaveIntensity,
        }

        #region Inspector

        [Tooltip("Leave empty to use the scene's WeatherManager.")]
        [SerializeField] private WeatherManager weatherManager;

        [Tooltip("Leave empty to use the scene's WaterManager.")]
        [SerializeField] private WaterManager waterManager;

        [Header("Wind shapes the waves")]
        [Range(0f, 1f), Tooltip("0 = wind has no effect on the water. 1 = wind fully sets the wave size.")]
        public float windInfluence = 0.75f;

        [Tooltip("What counts as 'wind' here.")]
        public WindSource windSource = WindSource.Wind;

        [Tooltip("Wave height multiplier by wind strength (0 = calm, 1 = gale).")]
        public AnimationCurve windToWaveHeight = new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.5f, 1f), new Keyframe(1f, 3f));

        [Tooltip("Wave speed multiplier by wind strength. Keep it gentle: rough seas come from height, steepness and foam; too much speed just looks sped up.")]
        public AnimationCurve windToWaveSpeed = new AnimationCurve(new Keyframe(0f, 0.9f), new Keyframe(1f, 1.15f));

        [Tooltip("Extra foam by wind strength (whitecaps).")]
        public AnimationCurve windToFoam = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.5f, 0.05f), new Keyframe(1f, 0.6f));

        [Header("Weather states set the water")]
        [Range(0f, 1f), Tooltip("0 = the table is ignored. 1 = a paired weather state fully sets the water.")]
        public float pairingInfluence = 1f;

        [Tooltip("When the weather is X, the water should look like Y. Weather states not listed leave the water to its own state (and the wind).")]
        public List<Pairing> pairings = new List<Pairing>();

        [Header("Rain makes ripples")]
        [Range(0f, 1f), Tooltip("0 = rain never makes ripples. 1 = heavy rain gives full ripples.")]
        public float rainInfluence = 1f;

        [Range(0f, 1f), Tooltip("How much sleet counts as rain.")]
        public float sleetAsRain = 0.5f;

        #endregion

        private bool registered;

        public int Order => 0;

        public WeatherManager Weather => weatherManager;
        public WaterManager Water => waterManager;

        /// <summary>The wind value the bridge is using right now (0-1).</summary>
        public float CurrentWind { get; private set; }

        void OnEnable()
        {
            if (weatherManager == null)
                weatherManager = WeatherManager.Instance != null ? WeatherManager.Instance : FindAnyObjectByType<WeatherManager>();
            if (waterManager == null) waterManager = WaterManager.Find();

            if (weatherManager == null) Debug.LogWarning("[WeatherWaterBridge] No WeatherManager found in the scene.", this);
            if (waterManager == null) Debug.LogWarning("[WeatherWaterBridge] No WaterManager found in the scene.", this);

            if (waterManager != null)
            {
                waterManager.Register(this);
                registered = true;
            }
        }

        void OnDisable()
        {
            if (registered && waterManager != null) waterManager.Unregister(this);
            registered = false;
        }

        /// <summary>The water state paired with a weather state, or null.</summary>
        public WaterState Paired(WeatherState weather)
        {
            if (weather == null) return null;
            for (int i = 0; i < pairings.Count; i++)
                if (pairings[i] != null && pairings[i].weather == weather && pairings[i].water != null)
                    return pairings[i].water;
            return null;
        }

        public void ModifyWater(ref ResolvedWater water)
        {
            if (weatherManager == null) return;
            ResolvedWeather weather = weatherManager.Current;

            // 1. Pairing table: blend from the old weather's water to the new one's, following
            //    the weather transition's Water window. Unpaired ends use the water's own value.
            if (pairingInfluence > 0f)
            {
                WaterState fromWater = weather.IsTransitioning ? Paired(weather.From) : null;
                WaterState toWater = Paired(weather.To);
                if (fromWater != null || toWater != null)
                {
                    ResolvedWater a = fromWater != null ? ResolvedWater.FromState(fromWater) : water;
                    ResolvedWater b = toWater != null ? ResolvedWater.FromState(toWater) : water;
                    float t = weather.IsTransitioning ? weather.WaterProgress : 1f;
                    ResolvedWater paired = ResolvedWater.Lerp(a, b, t);
                    water = ResolvedWater.Lerp(water, paired, pairingInfluence);
                }
            }

            // 2. Wind: scale waves and add whitecaps.
            CurrentWind = Mathf.Clamp01(windSource == WindSource.Wind ? weatherManager.WindStrength : weather.WaveIntensity);
            if (windInfluence > 0f)
            {
                water.WaveHeight *= Mathf.Lerp(1f, Eval(windToWaveHeight, CurrentWind, 1f), windInfluence);
                water.WaveSpeed *= Mathf.Lerp(1f, Eval(windToWaveSpeed, CurrentWind, 1f), windInfluence);
                water.FoamAmount = Mathf.Clamp01(water.FoamAmount + Eval(windToFoam, CurrentWind, 0f) * windInfluence);
            }

            // 3. Rain: ripples.
            if (rainInfluence > 0f)
            {
                float rain = Mathf.Clamp01(weather.Rain + weather.Sleet * sleetAsRain);
                water.RainRipples = Mathf.Max(water.RainRipples, rain * rainInfluence);
            }
        }

        private static float Eval(AnimationCurve curve, float t, float fallback) =>
            curve != null && curve.length > 0 ? curve.Evaluate(t) : fallback;
    }
}
