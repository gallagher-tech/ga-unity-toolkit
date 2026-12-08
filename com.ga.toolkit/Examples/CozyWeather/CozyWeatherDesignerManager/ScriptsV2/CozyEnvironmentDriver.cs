using System.Collections.Generic;
using System.Linq;
using DistantLands.Cozy;
using DistantLands.Cozy.Data;
using UnityEngine;

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>
    /// Puts a <see cref="CozyEnvironment"/> on the scene's COZY sphere while playing, and keeps it
    /// there: one source for every value, nothing mixed from weather profiles.
    ///
    /// - Sky, light, fog, sun and cloud colours: a working copy of the environment's atmosphere
    ///   profile is handed to COZY's atmosphere module (COZY evaluates it through the day).
    /// - Cloud amounts, fog density, colour filter and wind: written onto the sphere every frame,
    ///   after COZY's modules, so they always win.
    /// - Time: held here (COZY's clock is paused); no calendar, no forecast.
    /// - Rain, snow, wind particles and lightning: COZY's own effects, played directly.
    ///
    /// COZY's weather module (forecast, weather profiles) is switched off while this runs, and its
    /// profile assets are never edited. Everything is edited on copies; nothing is written to disk
    /// here (the designer's Save does that).
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Cozy Environment Driver (Designer V2)")]
    [DefaultExecutionOrder(-50)] // set the clock before COZY reads it
    public class CozyEnvironmentDriver : MonoBehaviour
    {
        [SerializeField, Tooltip("The environment to show. Empty = start from whatever the COZY sphere shows now.")]
        private CozyEnvironment environment;

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private CozyWeather sphere;

        [SerializeField, Tooltip("Switch off COZY's weather module (forecast and weather profiles) so only this environment drives the sky.")]
        private bool takeOverFromCozyWeather = true;

        private bool started;
        private bool materialsInstanced;
        private readonly Dictionary<ParticleElement, ParticleRuntime> particles = new Dictionary<ParticleElement, ParticleRuntime>();
        private ThunderFX lightningRuntime;
        private ThunderFX lightningSource;

        /// <summary>The saved environment this scene starts from (may be null).</summary>
        public CozyEnvironment Source => environment;

        /// <summary>The play-mode copy being shown and edited.</summary>
        public CozyEnvironment Working { get; private set; }

        /// <summary>What this Play started from, for the designer to show: a saved environment or COZY's profile.</summary>
        public string StartedFrom { get; private set; } = "";

        /// <summary>True when this Play started from a saved environment rather than COZY's own profile.</summary>
        public bool StartedFromSaved { get; private set; }

        public CozyWeather Sphere => sphere;

        /// <summary>COZY doesn't always fill in the sphere's atmosphereModule field, so look it up.</summary>
        private CozyAtmosphereModule AtmosphereModule =>
            sphere.atmosphereModule != null ? sphere.atmosphereModule : sphere.GetModule<CozyAtmosphereModule>();

        /// <summary>Called by saving: later saves this session go to the same asset.</summary>
        public void SetSource(CozyEnvironment saved) => environment = saved;

        public float TimeOfDay
        {
            get => Working != null ? Working.timeOfDay : 12f;
            set
            {
                if (Working == null) return;
                Working.timeOfDay = Mathf.Repeat(value, 24f);
                PushTime();
            }
        }

        /// <summary>
        /// Where the sun is on its path, 0-1: 0.25 = on the horizon rising, 0.5 = highest,
        /// 0.75 = on the horizon setting. Values that change through the day are keyed on this
        /// (not the clock), so sunrise colours always sit with the sun on the horizon.
        /// </summary>
        public float SunPosition => sphere != null ? Mathf.Repeat(sphere.modifiedDayPercentage, 1f) : TimeOfDay / 24f;

        /// <summary>
        /// Sets the time of day so the sun is at a point on its path (0-1, as SunPosition). COZY can
        /// shift sunrise and sunset, so the clock time is searched for rather than worked out.
        /// </summary>
        public void SetSunPosition(float position)
        {
            position = Mathf.Clamp01(position);
            if (sphere == null) { TimeOfDay = position * 24f; return; }
            float lo = 0f, hi = 24f;
            for (int i = 0; i < 24; i++)
            {
                float mid = (lo + hi) * 0.5f;
                TimeOfDay = mid;
                if (sphere.modifiedDayPercentage < position) lo = mid; else hi = mid;
            }
            TimeOfDay = Mathf.Min((lo + hi) * 0.5f, 23.999f);
        }

        /// <summary>Clock times (hours) when the sun crosses the horizon.</summary>
        public void GetSunTimes(out float sunriseHours, out float sunsetHours)
        {
            sunriseHours = 6f;
            sunsetHours = 18f;
            if (sphere == null || sphere.timeModule == null) return;
            // Once the environment sets the day (see ApplyDayLength), its times are the answer.
            if (Working != null && transit != null) { Working.dayNight.Times(out sunriseHours, out sunsetHours); return; }
            sphere.timeModule.GetSunTransitTime(out var rise, out var set);
            sunriseHours = (float)rise * 24f;
            sunsetHours = (float)set * 24f;
        }

        public bool TimeRunning
        {
            get => Working != null && Working.clockRuns;
            set { if (Working != null) Working.clockRuns = value; }
        }

        #region Life cycle

        void Start()
        {
            if (sphere == null) sphere = CozyWeather.instance != null ? CozyWeather.instance : FindAnyObjectByType<CozyWeather>();
            if (sphere == null)
            {
                Debug.LogError("[Cozy Environment] Needs a COZY weather sphere in the scene.", this);
                enabled = false;
                return;
            }
            if (sphere.skyMesh == null) sphere.SetupReferences();

            // What a brand-new environment looks like in this scene, kept for New (read before anything is applied).
            blank = Capture();
            blankStartedFrom = StartedFrom;
            StartedFromSaved = environment != null;
            if (StartedFromSaved) StartedFrom = environment.name;
            Working = StartedFromSaved ? CopyOf(environment) : CopyOf(blank);

            if (takeOverFromCozyWeather)
            {
                SilenceCozyWeather();
                SilenceCozyAmbience();
            }
            PauseCozyClock();
            // Day-changing colours follow where the sun actually is, not the clock: otherwise the
            // sunrise glow and lens flare arrive before the sun when COZY shifts sunrise times.
            sphere.usePhysicalSunHeight = true;
            ApplyDayLength();
            PushTime();
            ApplyAtmosphere();
            ApplyStyles();

            CozyWeather.PropogateVariables += WriteValues;
            started = true;
        }

        private CozyEnvironment blank;
        private string blankStartedFrom = "";

        /// <summary>
        /// Throws away the current environment and starts a new one, exactly as a scene with no saved
        /// environment would. The next Save makes a new asset; nothing saved is changed.
        /// </summary>
        public void StartNew()
        {
            if (blank == null) return;
            ClearElements();
            Working = CopyOf(blank);
            environment = null;
            StartedFromSaved = false;
            StartedFrom = blankStartedFrom;
            ApplyDayLength();
            PushTime();
            ApplyAtmosphere();
            ApplyStyles();
        }

        /// <summary>Removes the running rain, snow, wind, ambient, lightning and sound effects.</summary>
        private void ClearElements()
        {
            foreach (var p in particles.Values)
                if (p.instance != null) Destroy(p.instance.gameObject);
            particles.Clear();
            if (lightningRuntime != null && lightningRuntime.runtimeRef != null) Destroy(lightningRuntime.runtimeRef.gameObject);
            lightningRuntime = null;
            foreach (var rt in soundRuntimes.Values)
                if (rt.source != null) Destroy(rt.source.gameObject);
            soundRuntimes.Clear();
            lightningSource = null;
        }

        void OnDestroy()
        {
            if (started) CozyWeather.PropogateVariables -= WriteValues;
            ClearElements();
            if (reflectionMap != null)
            {
                if (RenderSettings.customReflectionTexture == reflectionMap) RenderSettings.customReflectionTexture = null;
                Destroy(reflectionMap);
            }
            ReleaseFastMap();
            if (fastCamera != null) Destroy(fastCamera.gameObject);
        }

        void Update()
        {
            if (Working == null) return;
            if (TimeRunning && Working.hoursPerSecond > 0f) TimeOfDay += Working.hoursPerSecond * Time.deltaTime;
            ApplyDayLength();
            PushTime();
            UpdateReflections();
        }

        /// <summary>
        /// Runs just before COZY draws (this script runs earlier than COZY's). COZY sets the rainbow
        /// from its climate module's ground wetness, which stays dry with its weather switched off,
        /// so the rainbow is set from the environment here instead. Fades out at night like COZY's.
        /// </summary>
        void LateUpdate()
        {
            if (Working == null || sphere == null) return;
            bool on = Working.atmosphere == null || Working.atmosphere.useRainbow;
            sphere.rainbowIntensity = on ? Working.rainbow * (1f - Mathf.Clamp01(sphere.galaxyIntensity)) : 0f;
        }

        private void PushTime()
        {
            if (sphere == null || Working == null) return;
            float day = Working.timeOfDay / 24f;
            if (sphere.timeModule != null) sphere.timeModule.currentTime = day;
            else sphere.sunAngle = day;
        }

        #endregion

        #region Day and night

        private CozyTransitModule transit;
        private AnimationCurve sunCurve;
        private Vector2 sunCurveTimes = new Vector2(-1f, -1f);

        /// <summary>
        /// Sets when the sun rises and sets, through COZY's Transit module (added if the sphere has
        /// none). Its advanced sunrise / sunset times are set so COZY reports them, its seasonal
        /// shifts are zeroed so the times are exact, and it gets a curve that moves the sun steadily
        /// between sunrise, highest and sunset (COZY's own curve slows the sun at each). Re-applied
        /// whenever COZY rebuilds its curve (it does on a new day).
        /// </summary>
        private void ApplyDayLength()
        {
            if (sphere == null || sphere.timeModule == null || Working == null) return;
            if (transit == null)
            {
                transit = sphere.GetModule<CozyTransitModule>();
                if (transit == null)
                {
                    sphere.InitializeModule(typeof(CozyTransitModule));
                    transit = sphere.GetModule<CozyTransitModule>();
                    if (transit == null) return;
                }
            }
            if (sphere.timeModule.transit != transit) sphere.timeModule.transit = transit;

            Working.dayNight.Times(out float rise, out float set);
            var times = new Vector2(rise, set);
            if (sunCurve != null && transit.sunMovementCurve == sunCurve && times == sunCurveTimes) return;

            float r = rise / 24f, s = set / 24f, n = (r + s) * 0.5f;
            transit.timeCurveSettings = CozyTransitModule.TimeCurveSettings.advancedCurve;
            transit.springDayLengthOffset = transit.summerDayLengthOffset = transit.fallDayLengthOffset = transit.winterDayLengthOffset = 0f;
            transit.sunriseWeight = new CozyTransitModule.TimeWeightRelation(r, 90f, transit.sunriseWeight.weight);
            transit.dayWeight = new CozyTransitModule.TimeWeightRelation(n, 180f, transit.dayWeight.weight);
            transit.sunsetWeight = new CozyTransitModule.TimeWeightRelation(s, 270f, transit.sunsetWeight.weight);

            sunCurve = Steady(new[] { 0f, r, n, s, 1f }, new[] { 0f, 90f, 180f, 270f, 360f });
            transit.sunMovementCurve = sunCurve;
            sunCurveTimes = times;
        }

        /// <summary>A curve made of straight lines through the points (no easing at the keys).</summary>
        private static AnimationCurve Steady(float[] t, float[] v)
        {
            var keys = new Keyframe[t.Length];
            for (int i = 0; i < t.Length; i++)
            {
                float into = i > 0 ? (v[i] - v[i - 1]) / (t[i] - t[i - 1]) : 0f;
                float outOf = i < t.Length - 1 ? (v[i + 1] - v[i]) / (t[i + 1] - t[i]) : into;
                if (i == 0) into = outOf;
                keys[i] = new Keyframe(t[i], v[i], into, outOf);
            }
            return new AnimationCurve(keys);
        }

        #endregion

        #region Sky reflections

        private CozyReflectionsModule reflectionModule;
        private Cubemap reflectionMap;      // COZY method: COZY's module draws into this
        private RenderTexture fastMap;      // Faster method: drawn here, one face per frame
        private Camera fastCamera;
        private int fastFace = -1;          // face being drawn by the Faster method, -1 = idle
        private ReflectionMethod? reflectionMethod;
        private bool reflectionWanted = true;

        /// <summary>COZY's default reflection layers: the TransparentFX layer its sky and clouds sit on.</summary>
        private const int CozySkyLayers = 1 << 1;
        private int reflectionHour = -1;
        private int reflectionBusyUntil;
        private float reflectionLastTime = -10f;

        /// <summary>At most this often (real seconds) when redrawing hourly, so scrubbing the timeline stays smooth.</summary>
        private const float SecondsBetweenHourlyRedraws = 0.5f;

        /// <summary>Frames from the start of one redraw to the next: COZY's N plus the 8 it adds.</summary>
        public static int ReflectionFrameGap(SkyReflections r) =>
            8 + (r.update == ReflectionUpdate.Continuously ? Mathf.Max(0, r.framesBetween) : 0);

        /// <summary>Redraws the sky reflection as soon as it can (the designer's "Update now").</summary>
        public void RefreshReflections() => reflectionWanted = true;

        /// <summary>
        /// Keeps the scene's sky reflection in step with the environment. This decides when it
        /// redraws, instead of COZY's own timing: COZY's "every hour" redraws on every hour
        /// crossed, which piles up while scrubbing the timeline.
        ///
        /// COZY method: COZY's Reflections module draws it. The module is added for this play
        /// session if the sphere doesn't have one (the scene file isn't changed).
        /// Faster method: drawn here into a render texture, one cube face per frame, the way
        /// Unity recommends for reflections that update while playing. Same layers, position and
        /// camera range as COZY's, so it shows the same sky. Only the reflection changes.
        /// </summary>
        private void UpdateReflections()
        {
            var r = Working.reflections;
            if (r == null || !Application.isPlaying) return;

            if (!r.on)
            {
                StopCozyReflections();
                fastFace = -1;
                if (fastMap != null && RenderSettings.customReflectionTexture == fastMap) RenderSettings.customReflectionTexture = null;
                return;
            }

            if (reflectionMethod != r.method)
            {
                // First time: wait a couple of frames for COZY to set the sky up. On a switch: redraw next frame.
                reflectionBusyUntil = reflectionMethod == null ? Time.frameCount + 2 : Mathf.Min(reflectionBusyUntil, Time.frameCount + 1);
                reflectionMethod = r.method;
                fastFace = -1;
                reflectionWanted = true;
            }

            int size = Mathf.Clamp(Mathf.ClosestPowerOfTwo(r.resolution), 16, 1024);
            Texture target;
            if (r.method == ReflectionMethod.Faster)
            {
                StopCozyReflections();
                if (fastMap == null || fastMap.width != size)
                {
                    ReleaseFastMap();
                    fastMap = new RenderTexture(size, size, 16, RenderTextureFormat.ARGB32)
                    {
                        dimension = UnityEngine.Rendering.TextureDimension.Cube,
                        useMipMap = true,
                        autoGenerateMips = true, // blurred versions for rough surfaces
                        name = "GA Sky Reflection (Faster)",
                    };
                    fastMap.Create();
                    fastFace = -1;
                    reflectionWanted = true;
                }
                target = fastMap;
                if (fastFace >= 0) DrawFastFace(); // carry on a redraw in progress
            }
            else
            {
                fastFace = -1;
                ReleaseFastMap();
                if (!StartCozyReflections()) return;

                // Our own cube map, so the resolution can change and COZY's file is never drawn into.
                if (reflectionMap == null || reflectionMap.width != size)
                {
                    if (reflectionMap != null) Destroy(reflectionMap);
                    reflectionMap = new Cubemap(size, TextureFormat.RGBA32, true) { name = "GA Sky Reflection" };
                    reflectionWanted = true;
                }
                reflectionModule.reflectionCubemap = reflectionMap;
                target = reflectionMap;
            }
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = target;
            RenderSettings.reflectionIntensity = Mathf.Clamp01(r.strength);

            int hour = Mathf.FloorToInt(Working.timeOfDay);
            if (r.update == ReflectionUpdate.EveryHour && hour != reflectionHour) reflectionWanted = true;
            if (r.update == ReflectionUpdate.Continuously) reflectionWanted = true;

            if (!reflectionWanted || Time.frameCount < reflectionBusyUntil) return;
            if (r.update == ReflectionUpdate.EveryHour && Time.unscaledTime - reflectionLastTime < SecondsBetweenHourlyRedraws) return;
            if (sphere.cozyCamera == null) sphere.cozyCamera = Camera.main; // both methods copy its clip range
            if (sphere.cozyCamera == null) return;

            if (r.method == ReflectionMethod.Faster)
            {
                fastFace = 0;
                DrawFastFace();
            }
            else reflectionModule.QueueReflections();
            reflectionWanted = false;
            reflectionHour = hour;
            // Same spacing as COZY's own "every frame" mode: its redraw spans 6 frames, and it counts
            // framesBetweenRenders + 6 more before the next check, so redraws start N + 8 frames apart.
            // The Faster method keeps the same spacing so "Frames between" means the same.
            reflectionBusyUntil = Time.frameCount + ReflectionFrameGap(r);
            reflectionLastTime = Time.unscaledTime;
        }

        /// <summary>Faster method: draws one cube face, then moves on to the next (six frames per redraw).</summary>
        private void DrawFastFace()
        {
            var main = sphere.cozyCamera;
            if (fastMap == null || main == null) { fastFace = -1; return; }
            if (fastCamera == null)
            {
                var go = new GameObject("GA Sky Reflection Camera") { hideFlags = HideFlags.HideAndDontSave };
                fastCamera = go.AddComponent<Camera>();
                fastCamera.enabled = false;
                fastCamera.depth = -50;
            }
            // Match COZY's reflection camera: from the sphere, with the main camera's range.
            fastCamera.transform.SetPositionAndRotation(sphere.transform.position, Quaternion.identity);
            fastCamera.nearClipPlane = main.nearClipPlane;
            fastCamera.farClipPlane = main.farClipPlane;
            fastCamera.cullingMask = reflectionModule != null ? (int)reflectionModule.layerMask : CozySkyLayers;
            fastCamera.RenderToCubemap(fastMap, 1 << fastFace);
            fastFace = fastFace >= 5 ? -1 : fastFace + 1;
        }

        private void ReleaseFastMap()
        {
            if (fastMap == null) return;
            if (RenderSettings.customReflectionTexture == fastMap) RenderSettings.customReflectionTexture = null;
            fastMap.Release();
            Destroy(fastMap);
            fastMap = null;
        }

        private void StopCozyReflections()
        {
            if (reflectionModule == null || !reflectionModule.enabled) return;
            reflectionModule.StopAllCoroutines();
            reflectionModule.enabled = false; // COZY then clears the scene's sky reflection
        }

        /// <summary>COZY method: finds or adds COZY's Reflections module and takes over its timing.</summary>
        private bool StartCozyReflections()
        {
            if (reflectionModule == null)
            {
                reflectionModule = sphere.GetModule<CozyReflectionsModule>();
                if (reflectionModule == null)
                {
                    sphere.InitializeModule(typeof(CozyReflectionsModule));
                    reflectionModule = sphere.GetModule<CozyReflectionsModule>();
                    if (reflectionModule == null) return false;
                }
                if (reflectionModule.updateFrequency == CozyReflectionsModule.UpdateFrequency.onHour)
                    CozyWeather.Events.onNewHour -= reflectionModule.QueueReflections;
                reflectionModule.updateFrequency = CozyReflectionsModule.UpdateFrequency.viaScripting;
                reflectionBusyUntil = Time.frameCount + 2; // let COZY set the sky up first
                reflectionWanted = true;
            }
            if (!reflectionModule.enabled)
            {
                reflectionModule.enabled = true;
                reflectionWanted = true;
            }
            return true;
        }

        #endregion

        #region Building the working copy

        private static CozyEnvironment CopyOf(CozyEnvironment source)
        {
            var copy = Instantiate(source);
            copy.name = source.name;
            if (source.atmosphere != null)
            {
                copy.atmosphere = Instantiate(source.atmosphere);
                copy.atmosphere.name = source.atmosphere.name;
            }
            return copy;
        }

        /// <summary>A new environment that matches what the sphere shows right now.</summary>
        private CozyEnvironment Capture()
        {
            var env = ScriptableObject.CreateInstance<CozyEnvironment>();
            env.name = gameObject.scene.name + " Environment";

            var module = AtmosphereModule;
            var source = module != null ? module.atmosphereProfile : null;
            if (source == null) source = Resources.Load<AtmosphereProfile>("Profiles/Atmosphere Profiles/Default Atmosphere");
            if (source != null)
            {
                StartedFrom = source.name;
                env.atmosphere = Instantiate(source);
                env.atmosphere.name = env.name + " Atmosphere";

                // New environments start with the sun path the designers asked for: sets toward
                // world +Z (compass 0), noon height 70° (COZY's pitch is the tilt from overhead).
                SetFixed(env.atmosphere.sunDirection, 0f);
                SetFixed(env.atmosphere.sunPitch, 20f);
                // COZY's default flattens the fog's sun glow 4.65x toward the horizon, so the glow
                // sits below the sun and seems to lead it at sunset. 1 = centred on the sun.
                SetFixed(env.atmosphere.fogLightFlareSquish, 1f);
            }

            env.skyStyle = sphere.skyStyle;
            env.cloudStyle = sphere.cloudStyle;
            env.fogStyle = sphere.fogStyle;

            var t = sphere.timeModule;
            env.timeOfDay = (t != null ? (float)t.currentTime : sphere.sunAngle) * 24f;
            env.clockRuns = false;
            // Keep the sunrise and sunset COZY was showing.
            GetSunTimes(out env.dayNight.sunrise, out env.dayNight.sunset);

            var c = env.clouds;
            c.cumulus = sphere.cumulus;
            c.altocumulus = sphere.altocumulus;
            c.cirrus = sphere.cirrus;
            c.cirrostratus = sphere.cirrostratus;
            c.chemtrails = sphere.chemtrails;
            c.nimbus = sphere.nimbus;
            c.nimbusVariation = sphere.nimbusVariation;
            c.nimbusHeightEffect = sphere.nimbusHeightEffect;
            c.borderHeight = sphere.borderHeight;
            c.borderEffect = sphere.borderEffect;
            c.borderVariation = sphere.borderVariation;
            c.fogDensity = sphere.fogDensity;

            var f = env.filter;
            f.saturation = sphere.filterSaturation;
            f.value = sphere.filterValue;
            f.colour = sphere.filterColor;
            f.sun = sphere.sunFilter;
            f.clouds = sphere.cloudFilter;

            if (sphere.windModule != null)
            {
                var w = sphere.windModule;
                var d = w.defaultWindProfile;
                env.wind.strength = d != null ? d.windAmount : w.windAmount;
                env.wind.speed = d != null ? d.windSpeed : w.windSpeed;
                env.wind.gusts = d != null ? d.windGusting : w.windGusting;
                env.wind.changeSpeed = d != null ? d.windChangeSpeed : w.windChangeSpeed;
            }

            // Rain, snow, wind particles and ambient effects start with no look (none): pick one to add it.
            return env;
        }

        private static void SetFixed(VariableProperty p, float value)
        {
            if (p == null) return;
            p.mode = VariableProperty.Mode.constant;
            p.floatVal = value;
        }

        #endregion

        #region Applying

        /// <summary>Stops COZY's forecast and weather profiles from driving the sky.</summary>
        private void SilenceCozyWeather()
        {
            var weather = sphere.weatherModule;
            if (weather == null) return;
            if (weather.ecosystem != null && weather.ecosystem.weightedWeatherProfiles != null)
                foreach (var relation in weather.ecosystem.weightedWeatherProfiles)
                    if (relation != null && relation.profile != null) relation.profile.SetWeatherWeight(0f);
            weather.enabled = false;
        }

        /// <summary>
        /// Stops COZY's Ambience module from picking random ambience (falling leaves, fireflies...) by itself:
        /// ambient effects come only from the environment's Ambient effects slots.
        /// </summary>
        private void SilenceCozyAmbience()
        {
            var ambience = sphere.GetModule<CozyAmbienceModule>();
            if (ambience == null) return;
            // Disabling alone isn't enough: COZY keeps calling the module until it's deinitialized.
            ambience.DeinitializeModule();
            ambience.enabled = false;
            if (ambience.ambienceProfiles != null)
                foreach (var profile in ambience.ambienceProfiles)
                    if (profile != null) profile.SetWeight(0f);
            ambience.weightedAmbience?.Clear();
        }

        /// <summary>COZY's clock would move on its own; the time is held here instead.</summary>
        private void PauseCozyClock()
        {
            var t = sphere.timeModule;
            if (t == null || t.perennialProfile == null) return;
            var copy = Instantiate(t.perennialProfile);
            copy.name = t.perennialProfile.name + " (Paused)";
            copy.pauseTime = true;
            t.perennialProfile = copy;
        }

        /// <summary>Hands the working atmosphere to COZY. Call after replacing Working.atmosphere.</summary>
        public void ApplyAtmosphere()
        {
            var module = AtmosphereModule;
            if (Working.atmosphere == null) return;
            if (module == null)
            {
                Debug.LogWarning("[Cozy Environment] The COZY sphere has no atmosphere module, so sky colours can't be applied.", this);
                return;
            }
            module.atmosphereProfile = Working.atmosphere;
        }

        /// <summary>Replaces the working atmosphere with a copy of another profile (a COZY preset).</summary>
        public void LoadAtmosphere(AtmosphereProfile preset)
        {
            if (preset == null) return;
            Working.atmosphere = Instantiate(preset);
            Working.atmosphere.name = Working.name + " Atmosphere";
            ApplyAtmosphere();
        }

        /// <summary>Applies the working sky, cloud and fog styles. Cheap if nothing changed.</summary>
        public void ApplyStyles()
        {
            if (sphere.cloudStyle == Working.cloudStyle && sphere.skyStyle == Working.skyStyle && sphere.fogStyle == Working.fogStyle
                && materialsInstanced)
                return;
            InstanceSkyMaterials();
            sphere.SetStyle(Working.cloudStyle);
            sphere.SetStyle(Working.skyStyle);
            sphere.SetStyle(Working.fogStyle);
            sphere.ResetQuality();
        }

        /// <summary>
        /// COZY switches styles by changing the shader on its shared sky, cloud and fog materials,
        /// which in the editor are COZY's own files. Copies keep those files untouched.
        /// </summary>
        private void InstanceSkyMaterials()
        {
            if (materialsInstanced) return;
            foreach (var renderer in new[] { sphere.skyMesh, sphere.cloudMesh, sphere.fogMesh })
            {
                if (renderer == null || renderer.sharedMaterial == null) continue;
                renderer.sharedMaterial = new Material(renderer.sharedMaterial) { name = renderer.sharedMaterial.name + " (Runtime)" };
            }
            materialsInstanced = true;
        }

        /// <summary>Runs every frame after COZY's modules have set their values, so these win.</summary>
        private void WriteValues()
        {
            if (Working == null || sphere == null) return;

            var c = Working.clouds;
            sphere.cumulus = c.cumulus;
            sphere.altocumulus = c.altocumulus;
            sphere.cirrus = c.cirrus;
            sphere.cirrostratus = c.cirrostratus;
            sphere.chemtrails = c.chemtrails;
            sphere.nimbus = c.nimbus;
            sphere.nimbusVariation = c.nimbusVariation;
            sphere.nimbusHeightEffect = c.nimbusHeightEffect;
            sphere.borderHeight = c.borderHeight;
            sphere.borderEffect = c.borderEffect;
            sphere.borderVariation = c.borderVariation;
            sphere.fogDensity = c.fogDensity;

            var f = Working.filter;
            sphere.filterSaturation = f.saturation;
            sphere.filterValue = f.value;
            sphere.filterColor = f.colour;
            sphere.sunFilter = f.sun;
            sphere.cloudFilter = f.clouds;

            var w = sphere.windModule;
            if (w != null)
            {
                w.windAmount = Working.wind.strength;
                w.windSpeed = Working.wind.speed;
                w.windGusting = Working.wind.gusts;
                w.windChangeSpeed = Working.wind.changeSpeed;
                w.overrideWindDirection = Working.wind.fixedDirection;
                if (Working.wind.fixedDirection)
                {
                    float a = Working.wind.direction * Mathf.Deg2Rad;
                    w.WindDirection = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                }
            }

            if (Application.isPlaying)
            {
                PlayParticles(Working.rain, "GA Rain");
                PlayParticles(Working.snow, "GA Snow");
                PlayParticles(Working.wind.particles, "GA Wind Particles");
                for (int i = 0; i < Working.ambient.Count; i++)
                    PlayParticles(Working.ambient[i], i == 0 ? "GA Ambient Effect" : $"GA Ambient Effect {i + 1}");
                RemoveUnplayedParticles();
                PlayLightning();
                PlaySounds();
            }
        }

        #endregion

        #region Elements

        private class ParticleRuntime
        {
            public ParticleFX source;
            public CozyParticles instance;
            public readonly List<(ParticleSystem system, ParticleSystem.MinMaxGradient colour, float size)> originals =
                new List<(ParticleSystem, ParticleSystem.MinMaxGradient, float)>();
            /// <summary>Each layer's performance settings as COZY made them, so they can be put back.</summary>
            public readonly List<(ParticleSystem system, bool collision, ParticleSystemCollisionQuality quality, bool subEmitters, bool splashing, int max, int layers, bool moving)> made =
                new List<(ParticleSystem, bool, ParticleSystemCollisionQuality, bool, bool, int, int, bool)>();
            /// <summary>Layers spawned where another layer lands (splashes, ripples), counted apart in CountParticles.</summary>
            public readonly HashSet<ParticleSystem> splashLayers = new HashSet<ParticleSystem>();
            public Color tint = Color.white;
            public float size = 1f;
            public (int layers, bool moving, bool splashes, bool precise, float max) performance = (~0, true, true, true, 1f);
            public bool playing;
        }

        /// <summary>Which optional parts a COZY effect has, so the designer can grey out the rest.</summary>
        public static void PartsOf(ParticleFX look, out bool hitsGround, out bool splashes)
        {
            hitsGround = splashes = false;
            if (look == null || look.particleSystem == null) return;
            foreach (var ps in look.particleSystem.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps.collision.enabled) hitsGround = true;
                if (SpawnsOnLanding(ps)) splashes = true;
            }
        }

        /// <summary>
        /// True if this layer spawns something where its particles land (a splash, a ripple). Other
        /// sub-emitters (on birth or death) are part of the look itself, like the birds in a flock.
        /// </summary>
        private static bool SpawnsOnLanding(ParticleSystem ps)
        {
            var subs = ps.subEmitters;
            if (!subs.enabled || !ps.collision.enabled) return false;
            for (int i = 0; i < subs.subEmittersCount; i++)
                if (subs.GetSubEmitterType(i) == ParticleSystemSubEmitterType.Collision) return true;
            return false;
        }

        /// <summary>How many particles the effect can have at once with its current Max particles (splashes not included).</summary>
        public int ParticleCap(ParticleElement element)
        {
            if (element == null || !particles.TryGetValue(element, out var rt) || rt.instance == null) return 0;
            int cap = 0;
            foreach (var (system, _, _) in rt.originals)
                if (system != null && !rt.splashLayers.Contains(system)) cap += system.main.maxParticles;
            return cap;
        }

        /// <summary>
        /// How many particles an effect has alive right now: its own, and its splashes
        /// (layers another layer spawns on landing). False if the effect isn't running.
        /// </summary>
        public bool CountParticles(ParticleElement element, out int own, out int splashes)
        {
            own = splashes = 0;
            if (element == null || !particles.TryGetValue(element, out var rt) || rt.instance == null) return false;
            foreach (var (system, _, _) in rt.originals)
            {
                if (system == null) continue;
                if (rt.splashLayers.Contains(system)) splashes += system.particleCount;
                else own += system.particleCount;
            }
            return true;
        }

        /// <summary>The running effect with the most particles alive (name and count), or null if none.</summary>
        public string HeaviestEffect(out int total)
        {
            string name = null;
            total = 0;
            if (Working == null) return null;
            foreach (var element in new[] { Working.rain, Working.snow, Working.wind?.particles }.Concat(Working.ambient))
            {
                if (!CountParticles(element, out int own, out int splashes) || own + splashes <= total) continue;
                total = own + splashes;
                name = element.look != null ? element.look.name.Replace(" Particle FX", "") : null;
            }
            return name;
        }

        private readonly HashSet<ParticleElement> playedThisFrame = new HashSet<ParticleElement>();
        private readonly List<ParticleElement> unplayed = new List<ParticleElement>();

        /// <summary>Removes effects whose slot is gone (an ambient effect removed in the designer).</summary>
        private void RemoveUnplayedParticles()
        {
            if (particles.Count > playedThisFrame.Count)
            {
                unplayed.Clear();
                foreach (var key in particles.Keys) if (!playedThisFrame.Contains(key)) unplayed.Add(key);
                foreach (var key in unplayed)
                {
                    if (particles[key].instance != null) Destroy(particles[key].instance.gameObject);
                    particles.Remove(key);
                }
            }
            playedThisFrame.Clear();
        }

        private void PlayParticles(ParticleElement element, string objectName)
        {
            if (element == null) return;
            playedThisFrame.Add(element);
            if (!particles.TryGetValue(element, out var rt))
            {
                rt = new ParticleRuntime();
                particles[element] = rt;
            }

            if (rt.source != element.look)
            {
                if (rt.instance != null) Destroy(rt.instance.gameObject);
                rt.instance = null;
                rt.originals.Clear();
                rt.made.Clear();
                rt.splashLayers.Clear();
                rt.playing = false;
                rt.source = element.look;
                if (element.look != null && element.look.particleSystem != null)
                {
                    rt.instance = Instantiate(element.look.particleSystem, sphere.particleFXParent);
                    rt.instance.name = objectName;
                    rt.instance.transform.localPosition = Vector3.zero;
                    rt.instance.transform.localRotation = Quaternion.identity;
                    rt.instance.SetupTriggers();
                    foreach (var ps in rt.instance.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        rt.originals.Add((ps, ps.main.startColor, ps.main.startSizeMultiplier));
                        bool splashing = SpawnsOnLanding(ps);
                        rt.made.Add((ps, ps.collision.enabled, ps.collision.quality, ps.subEmitters.enabled, splashing, ps.main.maxParticles,
                            ps.collision.collidesWith.value, ps.collision.enableDynamicColliders));
                        var subs = ps.subEmitters;
                        for (int i = 0; i < subs.subEmittersCount; i++)
                        {
                            var spawned = subs.GetSubEmitterSystem(i);
                            if (spawned != null && splashing && subs.GetSubEmitterType(i) == ParticleSystemSubEmitterType.Collision) rt.splashLayers.Add(spawned);
                        }
                    }
                    rt.tint = Color.white;
                    rt.size = 1f;
                    rt.performance = (~0, true, true, true, 1f);
                }
            }
            if (rt.instance == null) return;

            // Collides with = Nothing turns collision off altogether (the biggest saving).
            bool hits = element.collidesWith.value != 0;
            var wanted = (element.collidesWith.value, element.hitsMoving, element.splashes, element.preciseHits, element.maxParticles);
            if (rt.performance != wanted)
            {
                rt.performance = wanted;
                foreach (var (system, collision, quality, subEmitters, splashing, max, layers, moving) in rt.made)
                {
                    if (system == null) continue;
                    var col = system.collision;
                    col.enabled = collision && hits;
                    if (collision)
                    {
                        col.quality = element.preciseHits ? quality : ParticleSystemCollisionQuality.Low;
                        col.collidesWith = layers & element.collidesWith.value;
                        col.enableDynamicColliders = moving && element.hitsMoving;
                    }
                    var sub = system.subEmitters;
                    // Splashes are spawned on landing: no hits, no splashes. Other sub-emitters are left as made.
                    sub.enabled = subEmitters && (!splashing || (element.splashes && hits));
                    var main = system.main;
                    main.maxParticles = Mathf.Max(1, Mathf.RoundToInt(max * Mathf.Clamp(element.maxParticles, 0.05f, 1f)));
                }
            }

            if (rt.tint != element.tint || !Mathf.Approximately(rt.size, element.size))
            {
                rt.tint = element.tint;
                rt.size = element.size;
                foreach (var (system, colour, size) in rt.originals)
                {
                    if (system == null) continue;
                    var main = system.main;
                    main.startColor = Tinted(colour, element.tint);
                    main.startSizeMultiplier = size * element.size;
                }
            }

            if (element.amount > 0.001f)
            {
                rt.instance.Play(element.amount);
                rt.playing = true;
            }
            else if (rt.playing)
            {
                rt.instance.Stop();
                rt.playing = false;
            }
        }

        private static ParticleSystem.MinMaxGradient Tinted(ParticleSystem.MinMaxGradient g, Color tint)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color:
                    return new ParticleSystem.MinMaxGradient(g.color * tint);
                case ParticleSystemGradientMode.TwoColors:
                    return new ParticleSystem.MinMaxGradient(g.colorMin * tint, g.colorMax * tint);
                default:
                    return g;
            }
        }

        public enum SoundState { NoSound, Stopped, Playing, Paused }

        private class SoundRuntime
        {
            public AudioSource source;
            /// <summary>Should be heard (started automatically or by PlaySound, not stopped or finished).</summary>
            public bool wanted;
            public bool paused;
            /// <summary>Has started since it was last stopped: a one-shot that's no longer playing has finished.</summary>
            public bool started;
            public SoundStart starts;
            public bool known;
        }

        private readonly Dictionary<SoundElement, SoundRuntime> soundRuntimes = new Dictionary<SoundElement, SoundRuntime>();
        private readonly HashSet<SoundElement> heardThisFrame = new HashSet<SoundElement>();
        private readonly List<SoundElement> unheard = new List<SoundElement>();

        /// <summary>Keeps each Sounds slot's source in step with its settings, and removes slots deleted in the designer.</summary>
        private void PlaySounds()
        {
            heardThisFrame.Clear();
            for (int i = 0; i < Working.sounds.Count; i++)
            {
                var slot = Working.sounds[i];
                if (slot == null) continue;
                heardThisFrame.Add(slot);
                Sync(slot);
            }
            if (soundRuntimes.Count > heardThisFrame.Count)
            {
                unheard.Clear();
                foreach (var key in soundRuntimes.Keys) if (!heardThisFrame.Contains(key)) unheard.Add(key);
                foreach (var key in unheard)
                {
                    if (soundRuntimes[key].source != null) Destroy(soundRuntimes[key].source.gameObject);
                    soundRuntimes.Remove(key);
                }
            }
        }

        /// <summary>
        /// One slot's source: made on first use, then given the slot's clip, volume and loop. COZY sounds are
        /// used for their clip, mixer and loudness only; a source per slot lets the same sound play in two slots.
        /// </summary>
        private SoundRuntime Sync(SoundElement slot)
        {
            if (!soundRuntimes.TryGetValue(slot, out var rt)) soundRuntimes[slot] = rt = new SoundRuntime();
            // A new slot, or Starts changed in the designer: start over from what Starts says.
            if (!rt.known || rt.starts != slot.starts)
            {
                rt.known = true;
                rt.starts = slot.starts;
                rt.wanted = slot.starts == SoundStart.Automatically;
                rt.paused = rt.started = false;
            }

            var clip = slot.Clip;
            if (clip == null)
            {
                if (rt.source != null) rt.source.Stop();
                rt.started = rt.paused = false;
                return rt;
            }
            if (rt.source == null)
            {
                rt.source = new GameObject("GA Sound").AddComponent<AudioSource>();
                rt.source.transform.SetParent(sphere.audioFXParent != null ? sphere.audioFXParent : sphere.transform, false);
                rt.source.playOnAwake = false;
                rt.source.spatialBlend = 0f;   // heard everywhere, not from one spot
            }
            var s = rt.source;
            if (s.clip != clip)
            {
                s.Stop();
                s.clip = clip;
                rt.started = rt.paused = false;
            }
            bool cozy = slot.clip == null && slot.sound != null;
            s.gameObject.name = "GA Sound: " + slot.DisplayName;
            s.outputAudioMixerGroup = cozy ? slot.sound.audioMixer : null;
            s.volume = Mathf.Clamp01(slot.volume) * (cozy ? slot.sound.maximumVolume : 1f);
            s.loop = slot.loop;

            if (rt.wanted && !rt.paused && !s.isPlaying)
            {
                if (rt.started) rt.wanted = rt.started = false;   // a one-shot reached its end
                else { s.Play(); rt.started = true; }
            }
            else if (!rt.wanted && (s.isPlaying || rt.paused))
            {
                s.Stop();
                rt.paused = rt.started = false;
            }
            return rt;
        }

        /// <summary>The Sounds slot with this name (or, for a slot with no name, this sound's own name). Case doesn't matter.</summary>
        public SoundElement FindSound(string name)
        {
            if (Working == null || string.IsNullOrWhiteSpace(name)) return null;
            name = name.Trim();
            foreach (var slot in Working.sounds)
                if (slot != null && string.Equals(slot.DisplayName, name, System.StringComparison.OrdinalIgnoreCase)) return slot;
            return null;
        }

        private SoundElement Found(string name)
        {
            var slot = FindSound(name);
            if (slot == null) Debug.LogWarning($"[Cozy Environment] No sound called \"{name}\" in Elements > Sounds.", this);
            return slot;
        }

        /// <summary>Plays a sound: resumes it if paused, else starts it from the beginning. False if there's no such sound.</summary>
        public bool PlaySound(string name) => PlaySound(Found(name));
        /// <summary>Stops a sound; the next Play starts from the beginning.</summary>
        public bool StopSound(string name) => StopSound(Found(name));
        /// <summary>Pauses a sound where it is; Play carries on from there.</summary>
        public bool PauseSound(string name) => PauseSound(Found(name));
        /// <summary>Jumps back to the start. A playing sound keeps playing from there; a stopped one stays stopped.</summary>
        public bool RewindSound(string name) => RewindSound(Found(name));
        /// <summary>True while the sound is playing (not paused, stopped or finished).</summary>
        public bool IsSoundPlaying(string name) => SoundStateOf(FindSound(name)) == SoundState.Playing;

        public bool PlaySound(SoundElement slot)
        {
            if (slot == null || !Application.isPlaying || Working == null) return false;
            var rt = Sync(slot);
            if (rt.source == null || rt.source.clip == null) return false;
            if (rt.paused) rt.source.UnPause();
            else if (!rt.source.isPlaying) { rt.source.time = 0f; rt.source.Play(); }
            rt.wanted = rt.started = true;
            rt.paused = false;
            return true;
        }

        public bool StopSound(SoundElement slot)
        {
            if (slot == null) return false;
            if (soundRuntimes.TryGetValue(slot, out var rt))
            {
                if (rt.source != null) rt.source.Stop();
                rt.wanted = rt.paused = rt.started = false;
            }
            return true;
        }

        public bool PauseSound(SoundElement slot)
        {
            if (slot == null || !soundRuntimes.TryGetValue(slot, out var rt) || rt.source == null || !rt.source.isPlaying) return false;
            rt.source.Pause();
            rt.paused = true;
            return true;
        }

        public bool RewindSound(SoundElement slot)
        {
            if (slot == null || !soundRuntimes.TryGetValue(slot, out var rt) || rt.source == null || rt.source.clip == null) return false;
            rt.source.time = 0f;
            return true;
        }

        public SoundState SoundStateOf(SoundElement slot)
        {
            if (slot == null || slot.Clip == null) return SoundState.NoSound;
            if (!soundRuntimes.TryGetValue(slot, out var rt) || rt.source == null) return SoundState.Stopped;
            if (rt.paused) return SoundState.Paused;
            return rt.source.isPlaying ? SoundState.Playing : SoundState.Stopped;
        }

        private ThunderFX LightningEffect()
        {
            var look = Working.lightning.look;
            if (look == null) look = Resources.Load<ThunderFX>("Default Profiles/Default Thunder");
            if (look == null) return null;
            if (lightningRuntime == null || lightningSource != look)
            {
                if (lightningRuntime != null && lightningRuntime.runtimeRef != null) Destroy(lightningRuntime.runtimeRef.gameObject);
                lightningSource = look;
                lightningRuntime = Instantiate(look);
                lightningRuntime.name = "GA Lightning";
                lightningRuntime.runtimeRef = null;
            }

            var l = Working.lightning;
            lightningRuntime.timeBetweenStrikes = new Vector2(Mathf.Max(0.1f, Mathf.Min(l.secondsBetween.x, l.secondsBetween.y)), Mathf.Max(l.secondsBetween.x, l.secondsBetween.y));
            lightningRuntime.minimumDistance = Mathf.Min(l.distance.x, l.distance.y);
            lightningRuntime.maximumDistance = Mathf.Max(l.distance.x, l.distance.y);
            lightningRuntime.spawnInFrustumPercentage = l.inView;
            if (lightningRuntime.runtimeRef == null && !lightningRuntime.InitializeEffect(sphere)) return null;
            return lightningRuntime;
        }

        private void PlayLightning()
        {
            if (!Working.lightning.automatic && lightningRuntime == null) return;
            var fx = LightningEffect();
            if (fx != null) fx.PlayEffect(Working.lightning.automatic ? 1f : 0f);
        }

        /// <summary>One strike now. False if COZY can't place one (no thunder effect or no COZY camera).</summary>
        public bool Strike()
        {
            if (Working == null || sphere.cozyCamera == null) return false;
            var fx = LightningEffect();
            if (fx == null || fx.runtimeRef == null) return false;
            fx.runtimeRef.Strike();
            return true;
        }

        #endregion
    }
}
