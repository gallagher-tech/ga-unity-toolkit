using System;
using UnityEngine;

namespace GAToolkit.Water
{
    /// <summary>How a change of water state plays out: its length and easing.</summary>
    [Serializable]
    public class WaterTransitionSettings
    {
        [Min(0f), Tooltip("Length of the change into this state, in seconds.")]
        public float duration = 8f;

        [Tooltip("Easing applied to the blend.")]
        public AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        public float Evaluate(float t)
        {
            t = Mathf.Clamp01(t);
            return easing != null && easing.length > 0 ? Mathf.Clamp01(easing.Evaluate(t)) : t;
        }
    }

    /// <summary>
    /// One water look: how the water moves and how it looks. The WaterManager blends towards it.
    ///
    /// The values are package-agnostic; an adapter (e.g. Stylized Water 3) turns them into its own
    /// material settings. Feature switches that cannot blend - river mode, caustics on/off,
    /// planar reflections - stay on the water material itself.
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Water/Water State", fileName = "New Water State", order = 0)]
    public class WaterState : ScriptableObject
    {
        [Header("Waves")]
        [Range(0f, 2f), Tooltip("How tall the waves are. 0 = flat calm.")]
        public float waveHeight = 0.15f;

        [Range(0f, 5f), Tooltip("How sharp the wave crests are.")]
        public float waveSteepness = 0.1f;

        [Range(0.1f, 2f), Tooltip("How close together the waves are. Lower = longer, bigger-looking swells (storms); higher = short, choppy waves.")]
        public float waveFrequency = 0.8f;

        [Range(0f, 10f), Tooltip("How fast the waves travel.")]
        public float waveSpeed = 2f;

        [Range(0f, 5f), Tooltip("Overall animation speed of the surface (ripples, foam, waves).")]
        public float animationSpeed = 1f;

        [Header("Colour")]
        [ColorUsage(true, true), Tooltip("Colour of deep water.")]
        public Color deepColor = new Color(0f, 0.44f, 0.62f, 1f);

        [ColorUsage(true, true), Tooltip("Colour of shallow water. Alpha = how see-through it is.")]
        public Color shallowColor = new Color(0.1f, 0.9f, 0.89f, 0.02f);

        [ColorUsage(true, true), Tooltip("Colour towards the horizon, seen at grazing angles.")]
        public Color horizonColor = new Color(0.84f, 1f, 1f, 0.15f);

        [Header("Surface")]
        [Range(0f, 1f), Tooltip("Foam spread across the whole surface. Storms want more.")]
        public float foamAmount = 0f;

        [Range(0f, 3f), Tooltip("How bright and solid the foam is.")]
        public float foamStrength = 1f;

        [Range(0f, 1f), Tooltip("Strength of the small surface ripples (normal map).")]
        public float surfaceDetail = 0.135f;

        [Range(0f, 1f), Tooltip("How mirror-like the surface is.")]
        public float reflectionStrength = 1f;

        [Range(0f, 10f), Tooltip("Brightness of the light patterns on the bottom (caustics must be on in the material).")]
        public float causticsBrightness = 2f;

        [Header("Rain")]
        [Range(0f, 1f), Tooltip("Rain ripples this state always has. The weather link adds ripples while it rains.")]
        public float rainRipples = 0f;

        [Header("Change into this state")]
        public WaterTransitionSettings transition = new WaterTransitionSettings();
    }
}
