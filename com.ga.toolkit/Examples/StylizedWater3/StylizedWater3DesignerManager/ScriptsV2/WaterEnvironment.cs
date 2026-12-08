using System;
using GAToolkit.Water;
using StylizedWater3;
using UnityEngine;

namespace GAToolkit.Examples.StylizedWater3DesignerV2
{
    /// <summary>
    /// Everything the V2 water designer sets for one scene's water, in one asset: how it looks and
    /// moves, planar reflections, and the toolkit's water effects (rain ripples, splashes, wakes).
    ///
    /// The look is a copy of a Stylized Water 3 material stored inside this asset (SW3's own
    /// materials are never edited), so every SW3 setting and feature is available. The wave shape
    /// comes from an SW3 wave profile. Each value lives in exactly one place.
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Water/Water Environment (Designer V2)", fileName = "Water Environment")]
    public class WaterEnvironment : ScriptableObject
    {
        [Tooltip("The water's look and motion: a copy of a Stylized Water 3 material, stored inside this asset.")]
        public Material material;

        [Tooltip("The shape of the waves (SW3 wave profile): their mix of lengths and directions.")]
        public WaveProfile waveProfile;

        public PlanarReflections planar = new PlanarReflections();
        public WaterEffectSettings effects = new WaterEffectSettings();
    }

    /// <summary>
    /// SW3's planar reflections: a second camera draws a true mirror image of the scene onto the
    /// water. Sharp and accurate, but it renders the scene a second time.
    /// </summary>
    [Serializable]
    public class PlanarReflections
    {
        [Tooltip("On = a true mirror image of the scene on the water. Costs a second render of the scene.")]
        public bool on;
        [Range(0.25f, 1f), Tooltip("Resolution of the mirror image, as a share of the screen. Lower = softer and cheaper.")]
        public float quality = 0.75f;
        [Tooltip("Also mirror the sky (otherwise only objects are mirrored and the sky comes from the sky reflections).")]
        public bool includeSky;
        [Tooltip("Show shadows in the mirror image. Costs more.")]
        public bool shadows;
    }

    /// <summary>The toolkit's own water effects (WaterEffects component): rain ripples, splashes and wake foam.</summary>
    [Serializable]
    public class WaterEffectSettings
    {
        [Range(0f, 1f), Tooltip("Rain ripples the water always has, even with no rain in the weather. 0 = none.")]
        public float rainRipples;
        [Tooltip("On = when it rains in the weather, the water gets rain ripples to match (more rain, more ripples). Only used when the water is paired with weather (combined designer).")]
        public bool followRain = true;

        [Min(1f), Tooltip("Radius (metres) around the camera that gets ripples.")]
        public float rippleRadius = 25f;
        [Min(0f), Tooltip("Ripples per second at full rain.")]
        public float ripplesPerSecond = 400f;
        [Tooltip("Smallest and largest ripple size (metres).")]
        public Vector2 rippleSize = new Vector2(0.25f, 0.7f);
        [Min(0.05f), Tooltip("How long one ripple lasts (seconds).")]
        public float rippleLife = 0.7f;
        public Color rippleColor = new Color(1f, 1f, 1f, 0.35f);

        [Min(0), Tooltip("Droplets thrown by a full-strength splash.")]
        public int splashDroplets = 40;
        [Min(0f), Tooltip("How high (m/s upwards) a full-strength splash throws droplets.")]
        public float splashHeight = 5f;
        public Color splashColor = new Color(0.95f, 0.98f, 1f, 0.8f);

        [Min(0.05f), Tooltip("How long wake foam stays on the water (seconds).")]
        public float wakeLife = 3f;
        [Min(0f), Tooltip("How fast the wake spreads sideways, per m/s of the object's speed.")]
        public float wakeSpread = 0.25f;
        [Range(0f, 1f), Tooltip("How much wake foam rides up and down with the waves.")]
        public float followWaves = 1f;
        public Color wakeColor = new Color(1f, 1f, 1f, 0.6f);

        public void CopyFrom(WaterEffects e)
        {
            if (e == null) return;
            rippleRadius = e.rippleRadius;
            ripplesPerSecond = e.ripplesPerSecond;
            rippleSize = e.rippleSize;
            rippleLife = e.rippleLife;
            rippleColor = e.rippleColor;
            splashDroplets = e.splashDroplets;
            splashHeight = e.splashHeight;
            splashColor = e.splashColor;
            wakeLife = e.wakeLife;
            wakeSpread = e.wakeSpread;
            followWaves = e.followWaves;
            wakeColor = e.wakeColor;
        }

        public void ApplyTo(WaterEffects e)
        {
            if (e == null) return;
            e.rippleRadius = rippleRadius;
            e.ripplesPerSecond = ripplesPerSecond;
            e.rippleSize = rippleSize;
            e.rippleLife = rippleLife;
            e.rippleColor = rippleColor;
            e.splashDroplets = splashDroplets;
            e.splashHeight = splashHeight;
            e.splashColor = splashColor;
            e.wakeLife = wakeLife;
            e.wakeSpread = wakeSpread;
            e.followWaves = followWaves;
            e.wakeColor = wakeColor;
        }
    }
}
