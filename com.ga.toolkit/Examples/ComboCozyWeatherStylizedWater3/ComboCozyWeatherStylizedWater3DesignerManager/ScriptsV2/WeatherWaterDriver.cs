using GAToolkit.Examples.CozyDesignerV2;
using GAToolkit.Examples.StylizedWater3DesignerV2;
using UnityEngine;

namespace GAToolkit.Examples.ComboDesignerV2
{
    /// <summary>
    /// Shows a <see cref="WeatherWaterEnvironment"/>: hands its weather and water to the two
    /// drivers before they start, then passes the weather's rain to the water (for Follow the rain) every
    /// frame. Whether ripples follow it is the water's own setting (Rain, splashes, wakes tab).
    /// Works in Play mode only.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Weather Water Driver (Designer V2)")]
    [DefaultExecutionOrder(-70)] // before both drivers read their environments
    public class WeatherWaterDriver : MonoBehaviour
    {
        [SerializeField, Tooltip("The pair to show. Empty = start from what the weather and water drivers have.")]
        private WeatherWaterEnvironment environment;

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private CozyEnvironmentDriver weather;

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private WaterEnvironmentDriver water;

        /// <summary>The saved pair this scene starts from (may be null).</summary>
        public WeatherWaterEnvironment Source => environment;

        public CozyEnvironmentDriver Weather => weather;
        public WaterEnvironmentDriver Water => water;

        /// <summary>Called by saving: later saves this session go to the same asset.</summary>
        public void SetSource(WeatherWaterEnvironment saved) => environment = saved;

        /// <summary>New: the pair is unlinked until saved.</summary>
        public void StartNew() => environment = null;

        void Awake()
        {
            if (weather == null) weather = FindAnyObjectByType<CozyEnvironmentDriver>();
            if (water == null) water = FindAnyObjectByType<WaterEnvironmentDriver>();
            if (weather == null || water == null)
            {
                Debug.LogError("[Weather Water Driver] Needs a Cozy Environment Driver and a Water Environment Driver in the scene.", this);
                enabled = false;
                return;
            }
            if (environment != null)
            {
                if (environment.weather != null) weather.SetSource(environment.weather);
                if (environment.water != null) water.SetSource(environment.water);
            }
        }

        void Update()
        {
            var w = weather.Working;
            if (w != null) water.SetLiveRain(w.rain.amount);
        }
    }
}
