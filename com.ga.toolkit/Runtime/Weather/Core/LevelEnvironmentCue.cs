using UnityEngine;

namespace GAToolkit.Weather
{
    /// <summary>
    /// Everything a level (or story beat) wants from the environment in one asset: a weather
    /// state and, optionally, a time of day. Apply it with WeatherManager.ApplyCue.
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Weather/Level Environment Cue", fileName = "New Environment Cue", order = 2)]
    public class LevelEnvironmentCue : ScriptableObject
    {
        [Tooltip("Weather to blend to. Leave empty to only change the time of day.")]
        public WeatherState weather;

        [Tooltip("Optional: overrides the state's own transition.")]
        public WeatherTransition transitionOverride;

        [Tooltip("Also move the clock.")]
        public bool setTimeOfDay = false;

        [Range(0f, 24f), Tooltip("Target hour (0-24), e.g. 21.5 = 9:30 pm.")]
        public float hour = 21f;

        [Min(0f), Tooltip("Seconds for the clock to reach the target hour. 0 = jump.")]
        public float timeTransitionSeconds = 0f;
    }
}
