using System;
using System.Collections.Generic;
using DistantLands.Cozy.Data;
using UnityEngine;

namespace GAToolkit.Weather.Cozy
{
    /// <summary>One COZY weather profile and how much of it this state uses.</summary>
    [Serializable]
    public class CozyProfileWeight
    {
        [Tooltip("A COZY Weather Profile, e.g. 'Approaching Storm' or 'Light Rain'.")]
        public WeatherProfile profile;

        [Min(0f), Tooltip("Relative amount. Weights are normalized, so 1 + 1 means half of each.")]
        public float weight = 1f;

        [Tooltip("Which transition window fades this profile in. Use Precipitation for rain/snow profiles so they can arrive after the clouds.")]
        public WeatherSection blendWith = WeatherSection.Atmosphere;
    }

    /// <summary>
    /// A weather state whose look comes from COZY. List the COZY weather profiles to mix (sleet =
    /// a rain profile plus a snow profile); COZY renders the clouds, fog, colour filter,
    /// particles, audio, thunder and wind from them.
    ///
    /// The generic values inherited from WeatherState are still used by non-COZY adapters and
    /// by gameplay (e.g. wave intensity for the water bridge), so keep them roughly in step.
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Weather/Cozy Weather State", fileName = "New Cozy Weather State", order = 10)]
    public class CozyWeatherState : WeatherState
    {
        [Header("COZY")]
        [Tooltip("COZY weather profiles mixed together for this state.")]
        public List<CozyProfileWeight> cozyProfiles = new List<CozyProfileWeight>();
    }
}
