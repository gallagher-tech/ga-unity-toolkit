using UnityEngine;

namespace GAToolkit.Weather
{
    /// <summary>
    /// Receives the blended weather every frame and shows it with some package or component
    /// (COZY, particle systems, materials...). Register with WeatherManager.Register, or derive
    /// from WeatherAdapter, which does that for you.
    /// </summary>
    public interface IWeatherAdapter
    {
        void ApplyWeather(in ResolvedWeather weather);
    }

    /// <summary>Shows a lightning strike. The WeatherManager decides when; this decides how it looks.</summary>
    public interface ILightningAdapter
    {
        void Strike();
    }

    /// <summary>
    /// Supplies the wind gameplay should use (boats, flags, projectiles). When a package
    /// simulates its own wind (e.g. COZY), its adapter implements this so gameplay matches what
    /// is on screen. Without one, WeatherManager uses the state's wind strength and its own
    /// wind direction.
    /// </summary>
    public interface IWindProvider
    {
        /// <summary>World-space direction the wind blows towards (normalized).</summary>
        Vector3 WindDirection { get; }
        /// <summary>0 = calm, 1 = gale.</summary>
        float WindStrength { get; }
    }
}
