using UnityEngine;

namespace GAToolkit.Water
{
    /// <summary>
    /// The water as it is right now, after blending and after modifiers (such as the weather
    /// link) have had their say. Every water adapter receives this each frame.
    /// </summary>
    public struct ResolvedWater
    {
        // Waves
        public float WaveHeight;
        public float WaveSteepness;
        public float WaveFrequency;
        public float WaveSpeed;
        public float AnimationSpeed;

        // Colour
        public Color DeepColor;
        public Color ShallowColor;
        public Color HorizonColor;

        // Surface
        public float FoamAmount;
        public float FoamStrength;
        public float SurfaceDetail;
        public float ReflectionStrength;
        public float CausticsBrightness;

        // Rain
        public float RainRipples;

        /// <summary>The state being blended towards, or the current state when settled.</summary>
        public WaterState To;
        /// <summary>Eased 0-1 progress of the current change (1 when settled).</summary>
        public float Progress;

        public static ResolvedWater FromState(WaterState s)
        {
            return new ResolvedWater
            {
                WaveHeight = s.waveHeight,
                WaveSteepness = s.waveSteepness,
                WaveFrequency = s.waveFrequency,
                WaveSpeed = s.waveSpeed,
                AnimationSpeed = s.animationSpeed,
                DeepColor = s.deepColor,
                ShallowColor = s.shallowColor,
                HorizonColor = s.horizonColor,
                FoamAmount = s.foamAmount,
                FoamStrength = s.foamStrength,
                SurfaceDetail = s.surfaceDetail,
                ReflectionStrength = s.reflectionStrength,
                CausticsBrightness = s.causticsBrightness,
                RainRipples = s.rainRipples,
                To = s,
                Progress = 1f,
            };
        }

        /// <summary>Blends every value from a towards b. Keeps b's state and the given progress.</summary>
        public static ResolvedWater Lerp(in ResolvedWater a, in ResolvedWater b, float t)
        {
            return new ResolvedWater
            {
                WaveHeight = Mathf.Lerp(a.WaveHeight, b.WaveHeight, t),
                WaveSteepness = Mathf.Lerp(a.WaveSteepness, b.WaveSteepness, t),
                WaveFrequency = Mathf.Lerp(a.WaveFrequency, b.WaveFrequency, t),
                WaveSpeed = Mathf.Lerp(a.WaveSpeed, b.WaveSpeed, t),
                AnimationSpeed = Mathf.Lerp(a.AnimationSpeed, b.AnimationSpeed, t),
                DeepColor = Color.Lerp(a.DeepColor, b.DeepColor, t),
                ShallowColor = Color.Lerp(a.ShallowColor, b.ShallowColor, t),
                HorizonColor = Color.Lerp(a.HorizonColor, b.HorizonColor, t),
                FoamAmount = Mathf.Lerp(a.FoamAmount, b.FoamAmount, t),
                FoamStrength = Mathf.Lerp(a.FoamStrength, b.FoamStrength, t),
                SurfaceDetail = Mathf.Lerp(a.SurfaceDetail, b.SurfaceDetail, t),
                ReflectionStrength = Mathf.Lerp(a.ReflectionStrength, b.ReflectionStrength, t),
                CausticsBrightness = Mathf.Lerp(a.CausticsBrightness, b.CausticsBrightness, t),
                RainRipples = Mathf.Lerp(a.RainRipples, b.RainRipples, t),
                To = b.To,
                Progress = b.Progress,
            };
        }
    }
}
