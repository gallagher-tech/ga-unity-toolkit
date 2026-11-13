using UnityEngine;

namespace GAToolkit.Weather
{
    /// <summary>
    /// The weather as it is right now, after blending: what every adapter receives each frame.
    /// A plain struct, passed with "in", so it costs nothing to hand around.
    /// </summary>
    public struct ResolvedWeather
    {
        // Atmosphere
        public float CloudCover;
        public float FogDensity;
        public float LightMultiplier;
        public float WindStrength;
        public float WindGustiness;

        // Water
        public float WaveIntensity;

        // Precipitation
        public float Rain;
        public float Sleet;
        public float Snow;

        // Time of day, 0-24.
        public float TimeOfDayHours;

        // Transition info, for adapters that blend their own things (e.g. COZY profile weights).
        /// <summary>The state being blended away from (null on the very first state).</summary>
        public WeatherState From;
        /// <summary>The state being blended towards, or the current state when settled.</summary>
        public WeatherState To;
        /// <summary>True while a transition is running.</summary>
        public bool IsTransitioning;
        /// <summary>Overall 0-1 progress of the current transition (1 when settled).</summary>
        public float Progress;
        /// <summary>Eased 0-1 progress of each section.</summary>
        public float AtmosphereProgress, WaterProgress, PrecipitationProgress;
        /// <summary>Changes every time a new transition starts, so adapters can spot a new blend even if To is unchanged.</summary>
        public int TransitionId;

        public float SectionProgress(WeatherSection section)
        {
            switch (section)
            {
                case WeatherSection.Water: return WaterProgress;
                case WeatherSection.Precipitation: return PrecipitationProgress;
                default: return AtmosphereProgress;
            }
        }

        /// <summary>The values of a state, with no transition info.</summary>
        public static ResolvedWeather FromState(WeatherState s, float hours)
        {
            return new ResolvedWeather
            {
                CloudCover = s.cloudCover,
                FogDensity = s.fogDensity,
                LightMultiplier = s.lightMultiplier,
                WindStrength = s.windStrength,
                WindGustiness = s.windGustiness,
                WaveIntensity = s.waveIntensity,
                Rain = s.rain,
                Sleet = s.sleet,
                Snow = s.snow,
                TimeOfDayHours = hours,
                To = s,
                Progress = 1f,
                AtmosphereProgress = 1f,
                WaterProgress = 1f,
                PrecipitationProgress = 1f,
            };
        }

        /// <summary>Blends the values of a snapshot towards a state, section by section.</summary>
        public static ResolvedWeather Blend(in ResolvedWeather from, WeatherState to, float atmosphere, float water, float precipitation)
        {
            return new ResolvedWeather
            {
                CloudCover = Mathf.Lerp(from.CloudCover, to.cloudCover, atmosphere),
                FogDensity = Mathf.Lerp(from.FogDensity, to.fogDensity, atmosphere),
                LightMultiplier = Mathf.Lerp(from.LightMultiplier, to.lightMultiplier, atmosphere),
                WindStrength = Mathf.Lerp(from.WindStrength, to.windStrength, atmosphere),
                WindGustiness = Mathf.Lerp(from.WindGustiness, to.windGustiness, atmosphere),
                WaveIntensity = Mathf.Lerp(from.WaveIntensity, to.waveIntensity, water),
                Rain = Mathf.Lerp(from.Rain, to.rain, precipitation),
                Sleet = Mathf.Lerp(from.Sleet, to.sleet, precipitation),
                Snow = Mathf.Lerp(from.Snow, to.snow, precipitation),
                AtmosphereProgress = atmosphere,
                WaterProgress = water,
                PrecipitationProgress = precipitation,
                To = to,
            };
        }
    }
}
