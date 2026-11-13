using System;
using DistantLands.Cozy;
using DistantLands.Cozy.Data;
using UnityEngine;

namespace GAToolkit.Weather.Cozy
{
    /// <summary>Named moments of the day that atmosphere colours can be keyed at.</summary>
    [Flags]
    public enum DayMoment
    {
        None = 0,
        Midnight = 1 << 0,
        Dawn = 1 << 1,
        Sunrise = 1 << 2,
        MorningGoldenHour = 1 << 3,
        Noon = 1 << 4,
        EveningGoldenHour = 1 << 5,
        Sunset = 1 << 6,
        Dusk = 1 << 7,
    }

    /// <summary>
    /// The day moments and where they fall. Moments other than Midnight and Noon are placed
    /// relative to COZY's sunrise and sunset, so they follow the season and latitude.
    /// </summary>
    public static class DayMoments
    {
        /// <summary>Every moment, in order through the day.</summary>
        public static readonly DayMoment[] All =
        {
            DayMoment.Midnight, DayMoment.Dawn, DayMoment.Sunrise, DayMoment.MorningGoldenHour,
            DayMoment.Noon, DayMoment.EveningGoldenHour, DayMoment.Sunset, DayMoment.Dusk,
        };

        /// <summary>
        /// Most moments that can be on at once. Unity gradients hold 8 colour keys, and Midnight
        /// uses two (start and end of the day) so the colour wraps smoothly.
        /// </summary>
        public const int MaxActive = 7;

        /// <summary>Midnight, Dawn, Sunrise, Noon, Sunset, Dusk.</summary>
        public const DayMoment DefaultActive = DayMoment.Midnight | DayMoment.Dawn | DayMoment.Sunrise |
                                               DayMoment.Noon | DayMoment.Sunset | DayMoment.Dusk;

        public static string Label(DayMoment moment)
        {
            switch (moment)
            {
                case DayMoment.MorningGoldenHour: return "Morning Golden Hour";
                case DayMoment.EveningGoldenHour: return "Evening Golden Hour";
                default: return moment.ToString();
            }
        }

        public static string ShortLabel(DayMoment moment)
        {
            switch (moment)
            {
                case DayMoment.MorningGoldenHour: return "AM Gold";
                case DayMoment.EveningGoldenHour: return "PM Gold";
                default: return moment.ToString();
            }
        }

        public static int Count(DayMoment set)
        {
            int n = 0;
            foreach (var m in All) if ((set & m) != 0) n++;
            return n;
        }

        /// <summary>Hour (0-24) of a moment, given sunrise and sunset hours.</summary>
        public static float Hour(DayMoment moment, float sunrise, float sunset)
        {
            float noon = (sunrise + sunset) * 0.5f;
            switch (moment)
            {
                case DayMoment.Midnight: return 0f;
                case DayMoment.Dawn: return Mathf.Repeat(sunrise - 0.5f, 24f);
                case DayMoment.Sunrise: return sunrise;
                case DayMoment.MorningGoldenHour: return sunrise + 1f;
                case DayMoment.Noon: return noon;
                case DayMoment.EveningGoldenHour: return sunset - 1f;
                case DayMoment.Sunset: return sunset;
                case DayMoment.Dusk: return Mathf.Repeat(sunset + 0.5f, 24f);
                default: return 0f;
            }
        }

        /// <summary>Hour of a moment for a COZY sphere (uses its sunrise and sunset).</summary>
        public static float Hour(DayMoment moment, CozyWeather sphere)
        {
            GetSunHours(sphere, out float sunrise, out float sunset);
            return Hour(moment, sunrise, sunset);
        }

        public static void GetSunHours(CozyWeather sphere, out float sunrise, out float sunset)
        {
            sunrise = 6f;
            sunset = 18f;
            if (sphere == null || sphere.timeModule == null) return;
            sphere.timeModule.GetSunTransitTime(out MeridiemTime rise, out MeridiemTime set);
            sunrise = (float)rise * 24f;
            sunset = (float)set * 24f;
        }

        /// <summary>
        /// Where an hour falls on COZY's atmosphere gradients and curves (0-1). Matches how COZY
        /// evaluates them, including its physical sun height option.
        /// </summary>
        public static float GradientPosition(CozyWeather sphere, float hour)
        {
            float day = Mathf.Repeat(hour, 24f) / 24f;
            if (sphere == null || !sphere.usePhysicalSunHeight || sphere.timeModule == null || sphere.timeModule.transit == null)
                return day;
            return Mathf.Clamp01(sphere.timeModule.transit.ModifyDayPercentage(day) / 360f);
        }
    }

    /// <summary>
    /// How the sky looks in a scene, independent of the weather: COZY's cloud, sky and fog styles,
    /// its atmosphere profile (sky, cloud, fog and light colours through the day), and which
    /// day moments the colours are keyed at.
    ///
    /// Assign it to the Cozy Weather Adapter; it is applied when the scene starts. Weather states
    /// only change how much cloud, fog and rain there is, never these.
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Weather/Cozy Scene Look", fileName = "New Cozy Scene Look", order = 11)]
    public class CozySceneLook : ScriptableObject
    {
        public CozyWeather.CloudStyle cloudStyle = CozyWeather.CloudStyle.cozyDesktop;
        public CozyWeather.SkyStyle skyStyle = CozyWeather.SkyStyle.desktop;
        public CozyWeather.FogStyle fogStyle = CozyWeather.FogStyle.stylized;

        [Tooltip("Sky, cloud, fog and light colours through the day. Leave empty to keep the sphere's own.")]
        public AtmosphereProfile atmosphere;

        [Tooltip("Moments of the day the atmosphere colours are keyed at (used by the designer).")]
        public DayMoment activeMoments = DayMoments.DefaultActive;
    }
}
