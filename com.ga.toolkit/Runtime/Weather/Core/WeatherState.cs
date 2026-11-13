using System;
using UnityEngine;

namespace GAToolkit.Weather
{
    /// <summary>The parts of a weather state that can blend on their own schedule.</summary>
    public enum WeatherSection { Atmosphere, Water, Precipitation }

    /// <summary>When ambient (automatic) lightning fires for a state.</summary>
    public enum AmbientLightningMode
    {
        [Tooltip("No automatic strikes.")]
        Off,
        [Tooltip("Strikes start during the transition into this state and get more frequent as it blends in.")]
        ScaleWithBlend,
        [Tooltip("Strikes only start once the transition into this state has finished.")]
        OnBlendComplete,
    }

    /// <summary>Lightning rules for one weather state.</summary>
    [Serializable]
    public class LightningSettings
    {
        [Tooltip("When automatic strikes happen while this state is active.")]
        public AmbientLightningMode ambientMode = AmbientLightningMode.Off;

        [Tooltip("Random seconds between automatic strikes (min, max), at full strength.")]
        public Vector2 ambientInterval = new Vector2(6f, 14f);

        [Tooltip("Whether WeatherManager.Strike() (e.g. a key press or a story beat) is allowed in this state.")]
        public bool allowManualStrikes = false;

        [Tooltip("Fire one strike the moment the transition into this state finishes.")]
        public bool strikeOnArrive = false;
    }

    /// <summary>
    /// How a transition plays out: its length, its easing, and which part of the transition each
    /// section blends in. A window of (0, 0.5) means that section finishes halfway through.
    /// </summary>
    [Serializable]
    public class WeatherTransitionSettings
    {
        [Min(0f), Tooltip("Length of the whole transition, in seconds.")]
        public float duration = 10f;

        [Tooltip("Easing applied to every section's progress.")]
        public AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Tooltip("Part of the transition (0-1) in which the sky, fog, light and wind blend.")]
        public Vector2 atmosphereWindow = new Vector2(0f, 1f);

        [Tooltip("Part of the transition (0-1) in which the water blends.")]
        public Vector2 waterWindow = new Vector2(0f, 1f);

        [Tooltip("Part of the transition (0-1) in which rain, sleet and snow blend.")]
        public Vector2 precipitationWindow = new Vector2(0.2f, 1f);

        public Vector2 Window(WeatherSection section)
        {
            switch (section)
            {
                case WeatherSection.Water: return waterWindow;
                case WeatherSection.Precipitation: return precipitationWindow;
                default: return atmosphereWindow;
            }
        }

        /// <summary>Eased 0-1 progress of one section, given the transition's overall 0-1 progress.</summary>
        public float SectionProgress(WeatherSection section, float overall)
        {
            Vector2 w = Window(section);
            float t = w.y <= w.x ? (overall >= w.y ? 1f : 0f) : Mathf.InverseLerp(w.x, w.y, overall);
            return easing != null && easing.length > 0 ? Mathf.Clamp01(easing.Evaluate(t)) : t;
        }
    }

    /// <summary>
    /// One weather look: the values the WeatherManager blends towards.
    ///
    /// The values here are package-agnostic. Generic adapters (particles, materials, events)
    /// read them directly. Packages that do their own visuals, like COZY, use a subclass that
    /// adds their own settings (e.g. CozyWeatherState) and mostly ignore these numbers.
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Weather/Weather State", fileName = "New Weather State", order = 0)]
    public class WeatherState : ScriptableObject
    {
        [Header("Atmosphere")]
        [Range(0f, 1f), Tooltip("0 = clear sky, 1 = fully overcast.")]
        public float cloudCover = 0.3f;

        [Range(0f, 1f), Tooltip("0 = no fog, 1 = dense fog.")]
        public float fogDensity = 0f;

        [Range(0f, 2f), Tooltip("Multiplies the time-of-day lighting. 1 = unchanged, below 1 = darker (storms), above 1 = brighter.")]
        public float lightMultiplier = 1f;

        [Range(0f, 1f), Tooltip("0 = calm, 1 = gale.")]
        public float windStrength = 0.2f;

        [Range(0f, 1f), Tooltip("How gusty the wind is.")]
        public float windGustiness = 0.2f;

        [Header("Water")]
        [Range(0f, 1f), Tooltip("0 = flat calm, 1 = storm swells. Read by the weather-water bridge.")]
        public float waveIntensity = 0.2f;

        [Header("Precipitation (0-1 each; sleet is a mix of rain and snow)")]
        [Range(0f, 1f)] public float rain = 0f;
        [Range(0f, 1f)] public float sleet = 0f;
        [Range(0f, 1f)] public float snow = 0f;

        [Header("Events")]
        public LightningSettings lightning = new LightningSettings();

        [Header("Transition into this state")]
        [Tooltip("Used when SetWeather is called without a transition override.")]
        public WeatherTransitionSettings transition = new WeatherTransitionSettings();
    }
}
