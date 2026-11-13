using UnityEngine;

namespace GAToolkit.Weather
{
    /// <summary>
    /// Base class for adapter components. Connects itself to a WeatherManager while enabled:
    /// the one assigned in the inspector, or else the scene's WeatherManager.
    ///
    /// Also implement ILightningAdapter and/or IWindProvider on the subclass to receive strikes
    /// or supply wind; registration picks those up automatically.
    /// </summary>
    public abstract class WeatherAdapter : MonoBehaviour, IWeatherAdapter
    {
        [SerializeField, Tooltip("Leave empty to use the scene's WeatherManager.")]
        protected WeatherManager weatherManager;

        protected WeatherManager Manager => weatherManager;

        protected virtual void OnEnable()
        {
            if (weatherManager == null)
                weatherManager = WeatherManager.Instance != null ? WeatherManager.Instance : FindAnyObjectByType<WeatherManager>();

            if (weatherManager != null)
                weatherManager.Register(this);
            else
                Debug.LogWarning($"[{GetType().Name}] No WeatherManager found in the scene.", this);
        }

        protected virtual void OnDisable()
        {
            if (weatherManager != null)
                weatherManager.Unregister(this);
        }

        public abstract void ApplyWeather(in ResolvedWeather weather);
    }
}
