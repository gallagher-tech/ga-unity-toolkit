using System;
using System.Collections.Generic;
using DistantLands.Cozy;
using DistantLands.Cozy.Data;
using UnityEngine;

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>
    /// Everything the V2 weather designer sets for one scene, in one asset: sun, sky, clouds and
    /// weather elements. Each value lives in exactly one place, so changing one never changes
    /// another, and no COZY weather profile is involved.
    ///
    /// Sky, light, fog, sun and cloud colours are kept in an atmosphere profile stored inside this
    /// asset (a copy; COZY's own profiles are never edited). Each of those values is either the
    /// same all day or changes through the day (COZY's "constant" / "interpolate" modes).
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Weather/Cozy Environment (Designer V2)", fileName = "Cozy Environment")]
    public class CozyEnvironment : ScriptableObject
    {
        [Tooltip("Sky, light, fog, sun and cloud colours. A copy stored inside this asset.")]
        public AtmosphereProfile atmosphere;

        [Header("Styles")]
        public CozyWeather.SkyStyle skyStyle = CozyWeather.SkyStyle.desktop;
        public CozyWeather.CloudStyle cloudStyle = CozyWeather.CloudStyle.cozyDesktop;
        public CozyWeather.FogStyle fogStyle = CozyWeather.FogStyle.stylized;

        [Header("Sky")]
        [Range(0f, 1f), Tooltip("How visible the rainbow is. COZY normally ties this to how wet the ground is; here it's set directly.")]
        public float rainbow;

        [Header("Time")]
        [Range(0f, 24f), Tooltip("Time of day the scene starts at, in hours.")]
        public float timeOfDay = 10f;
        [Tooltip("Whether the clock runs when the scene plays. Off = the time of day stays put.")]
        public bool clockRuns;
        [Min(0f), Tooltip("In-game hours that pass per real second while the clock runs.")]
        public float hoursPerSecond = 0.25f;

        public DayAndNight dayNight = new DayAndNight();
        public SkyReflections reflections = new SkyReflections();
        public CloudCover clouds = new CloudCover();
        public ColourFilter filter = new ColourFilter();
        public ParticleElement rain = new ParticleElement();
        public ParticleElement snow = new ParticleElement();
        public WindElement wind = new WindElement();
        public LightningElement lightning = new LightningElement();
        /// <summary>Extra COZY effects that aren't rain, snow or wind (leaves, fireflies, birds, aurora...), as many as wanted.</summary>
        public List<ParticleElement> ambient = new List<ParticleElement> { new ParticleElement() };
        /// <summary>Background sounds (wind, crickets, birdsong, rain...), as many as wanted. Heard everywhere, not from one spot.</summary>
        public List<SoundElement> sounds = new List<SoundElement> { new SoundElement() };
    }

    public enum Season { Spring, Summer, Autumn, Winter }

    /// <summary>
    /// When the sun rises and sets (24-hour clock). The sun is highest halfway between. Either
    /// set directly, or taken from a season.
    /// </summary>
    [Serializable]
    public class DayAndNight
    {
        [Tooltip("On = the season below decides sunrise and sunset. Off = you set them yourself.")]
        public bool useSeasons;
        [Tooltip("Used when Use seasons is on.")]
        public Season season = Season.Spring;
        [Range(0f, 24f), Tooltip("When the sun rises, in hours on a 24-hour clock (7.5 = 07:30). Used when Use seasons is off.")]
        public float sunrise = 6f;
        [Range(0f, 24f), Tooltip("When the sun sets, in hours on a 24-hour clock (16.5 = 16:30). Used when Use seasons is off.")]
        public float sunset = 18f;

        /// <summary>Sunrise and sunset must leave at least this many hours of day and of night.</summary>
        public const float MinGap = 1f;

        /// <summary>Typical sunrise and sunset for each season (mid-latitudes), in hours.</summary>
        public static void SeasonTimes(Season s, out float rise, out float set)
        {
            switch (s)
            {
                case Season.Summer: rise = 5.5f; set = 21f; break;
                case Season.Autumn: rise = 7f; set = 18.5f; break;
                case Season.Winter: rise = 7.5f; set = 16.5f; break;
                default: rise = 6.5f; set = 19f; break;
            }
        }

        /// <summary>The sunrise and sunset in use now (from the season, or set directly).</summary>
        public void Times(out float rise, out float set)
        {
            if (useSeasons) SeasonTimes(season, out rise, out set);
            else { rise = sunrise; set = sunset; }
            rise = Mathf.Clamp(rise, MinGap * 0.5f, 24f - 2f * MinGap);
            set = Mathf.Clamp(set, rise + MinGap, 24f - MinGap * 0.5f);
        }
    }

    public enum ReflectionUpdate { Once, EveryHour, Continuously }

    /// <summary>Cozy = COZY's Reflections module. Faster = drawn by the driver into a render texture, one face per frame.</summary>
    public enum ReflectionMethod { Cozy, Faster }

    /// <summary>
    /// The sky (with its clouds and fog) reflected in shiny surfaces: metal, glass, wet ground.
    /// Uses COZY's Reflections module, which renders the sky into a cube map for the whole scene.
    /// </summary>
    [Serializable]
    public class SkyReflections
    {
        [Tooltip("Shiny surfaces reflect COZY's sky. Off = they reflect nothing from the sky.")]
        public bool on = true;
        [Tooltip("COZY = COZY's own Reflections module. Faster = the same sky drawn with Unity's real-time method (half the work, no one-frame spike). Try Faster if reflections make the scene too slow.")]
        public ReflectionMethod method = ReflectionMethod.Cozy;
        [Tooltip("When the reflection is redrawn. Each redraw renders the sky six times (once per cube face), so more often costs more.")]
        public ReflectionUpdate update = ReflectionUpdate.EveryHour;
        [Range(0, 30), Tooltip("Continuously only: COZY's \"frames between renders\". COZY adds 8 frames of its own on top, so 0 = a redraw every 8 frames, 10 = every 18.")]
        public int framesBetween = 10;
        [Range(0f, 1f), Tooltip("How strongly the sky shows in reflections (Unity's reflection intensity).")]
        public float strength = 1f;
        [Tooltip("Size of each cube face in pixels. Higher = sharper reflections on mirror-like surfaces, and costlier redraws.")]
        public int resolution = 128;
    }

    /// <summary>How much of each cloud layer there is (COZY's cloud coverage values).</summary>
    [Serializable]
    public class CloudCover
    {
        [Range(0f, 2f)] public float cumulus = 0.6f;
        [Range(0f, 2f)] public float altocumulus;
        [Range(0f, 2f)] public float cirrus;
        [Range(0f, 2f)] public float cirrostratus;
        [Range(0f, 2f)] public float chemtrails;
        [Range(0f, 2f)] public float nimbus;
        [Range(0f, 1f)] public float nimbusVariation = 0.9f;
        [Range(0f, 1f)] public float nimbusHeightEffect = 1f;
        [Range(0f, 1f)] public float borderHeight = 0.5f;
        [Range(-1f, 1f)] public float borderEffect;
        [Range(0f, 1f)] public float borderVariation = 0.9f;
        [Range(0f, 5f), Tooltip("Average fog density (COZY keeps this with the clouds).")]
        public float fogDensity = 1f;
    }

    /// <summary>A colour grade COZY applies to sky, clouds and sun.</summary>
    [Serializable]
    public class ColourFilter
    {
        [Range(-1f, 1f)] public float saturation;
        [Range(-1f, 1f)] public float value;
        public Color colour = Color.white;
        public Color sun = Color.white;
        public Color clouds = Color.white;
    }

    public enum SoundStart { Automatically, OnlyWhenCalled }

    /// <summary>
    /// One sound slot: one of COZY's sounds or your own clip, played at a volume. Code can play, pause,
    /// stop and rewind it by name through the driver (PlaySound, StopSound...).
    /// </summary>
    [Serializable]
    public class SoundElement
    {
        [Tooltip("What code calls this sound by (PlaySound(\"Night crickets\")). Blank = the sound's own name.")]
        public string name = "";
        [Tooltip("Which COZY sound is played. Ignored when Clip is set.")]
        public AudioFX sound;
        [Tooltip("Your own sound. Used instead of the COZY sound when set.")]
        public AudioClip clip;
        [Range(0f, 1f), Tooltip("How loud. 1 = as loud as the sound was made.")]
        public float volume = 1f;
        [Tooltip("Automatically = plays as soon as the scene starts. Only when called = silent until code calls PlaySound.")]
        public SoundStart starts = SoundStart.Automatically;
        [Tooltip("On = starts over when it reaches the end. Off = plays once.")]
        public bool loop = true;

        /// <summary>The clip that's played: your own, else the COZY sound's.</summary>
        public AudioClip Clip => clip != null ? clip : sound != null ? sound.clip : null;

        /// <summary>The slot's name, else the sound's own name; empty if nothing is picked.</summary>
        public string DisplayName => !string.IsNullOrWhiteSpace(name) ? name.Trim()
            : clip != null ? clip.name : sound != null ? sound.name : "";
    }

    /// <summary>Rain, snow or wind particles: one of COZY's particle effects, played at an amount.</summary>
    [Serializable]
    public class ParticleElement
    {
        [Range(0f, 1f)] public float amount;
        [Tooltip("Which COZY particle effect is used.")]
        public ParticleFX look;
        public Color tint = Color.white;
        [Range(0.1f, 3f)] public float size = 1f;

        // Performance. Defaults match COZY's effect as made.
        [Tooltip("Layers whose colliders particles stop on. Nothing = no collision, the biggest saving.")]
        public LayerMask collidesWith = ~0;
        [Tooltip("Also stop on moving objects (anything with a Rigidbody).")]
        public bool hitsMoving = true;
        [Tooltip("A splash where a particle lands (COZY's sub-emitters).")]
        public bool splashes = true;
        [Tooltip("On = exact collision. Off = Unity's cheaper approximate collision.")]
        public bool preciseHits = true;
        [Tooltip("Caps how many particles can exist at once, as a share of what the effect was made with.")]
        [Range(0.05f, 1f)] public float maxParticles = 1f;
    }

    [Serializable]
    public class WindElement
    {
        [Range(0f, 2f), Tooltip("How strong the wind is.")]
        public float strength = 0.3f;
        [Range(0f, 2f), Tooltip("How fast things sway.")]
        public float speed = 0.5f;
        [Range(0f, 2f), Tooltip("How gusty it is.")]
        public float gusts = 0.3f;
        [Range(0f, 10f), Tooltip("How often the wind changes direction.")]
        public float changeSpeed = 1f;
        [Tooltip("Off = COZY wanders the direction slowly. On = it always blows from Direction.")]
        public bool fixedDirection;
        [Range(0f, 360f)] public float direction;
        [Tooltip("Particles carried by the wind (leaves, dust...).")]
        public ParticleElement particles = new ParticleElement();
    }

    [Serializable]
    public class LightningElement
    {
        [Tooltip("Strike on its own every so often.")]
        public bool automatic;
        [Tooltip("Random seconds between strikes (min, max).")]
        public Vector2 secondsBetween = new Vector2(6f, 18f);
        [Tooltip("How far away strikes land (min, max), in metres.")]
        public Vector2 distance = new Vector2(700f, 1200f);
        [Range(0f, 1f), Tooltip("Share of strikes placed where the camera can see them.")]
        public float inView = 0.5f;
        [Tooltip("COZY thunder effect used for the bolt and the sound. Empty = COZY's default.")]
        public ThunderFX look;
    }
}
