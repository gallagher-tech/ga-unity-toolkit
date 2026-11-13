using UnityEngine;

namespace GAToolkit.Weather
{
    /// <summary>
    /// A reusable transition, for when the same weather should arrive differently depending on
    /// the moment (e.g. a slow build-up in level 1, a sudden squall in level 3). Overrides the
    /// target state's own transition settings.
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Weather/Weather Transition", fileName = "New Weather Transition", order = 1)]
    public class WeatherTransition : ScriptableObject
    {
        public WeatherTransitionSettings settings = new WeatherTransitionSettings();
    }
}
