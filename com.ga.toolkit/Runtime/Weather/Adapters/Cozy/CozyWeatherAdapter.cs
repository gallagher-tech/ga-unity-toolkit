using System.Collections.Generic;
using DistantLands.Cozy;
using DistantLands.Cozy.Data;
using UnityEngine;

namespace GAToolkit.Weather.Cozy
{
    /// <summary>
    /// Connects the GA WeatherManager to COZY: Stylized Weather 3.
    ///
    /// COZY does all the visuals. This adapter only tells it which of its weather profiles to
    /// show and how much of each, following the WeatherManager's timeline:
    ///
    /// - Weather: switches COZY's ecosystem to Manual (so its own forecast never picks weather)
    ///   and fades profile weights itself, from whatever COZY is showing now towards the target
    ///   CozyWeatherState. COZY's own SetWeather is never called: interrupting it mid-blend
    ///   leaves old blends fighting new ones.
    /// - Lightning: manual and on-arrival strikes call COZY's thunder (flash, sound, placement).
    ///   Ambient thunder can come from a Thunder FX inside the COZY profiles, or from the
    ///   state's GA lightning rules - use one or the other, not both.
    /// - Wind: gameplay reads COZY's simulated wind through IWindProvider.
    /// - Time of day: optionally drives COZY's clock from the WeatherManager's clock.
    ///
    /// This whole assembly only compiles when GA_COZY is defined (Tools > GA > Integrations).
    /// </summary>
    [AddComponentMenu("GA Toolkit/Weather/Cozy Weather Adapter")]
    [DisallowMultipleComponent]
    public class CozyWeatherAdapter : WeatherAdapter, ILightningAdapter, IWindProvider
    {
        #region Inspector

        [Tooltip("The scene's COZY weather sphere. Leave empty to use CozyWeather.instance.")]
        [SerializeField] private CozyWeather cozyWeather;

        [Tooltip("On: COZY's clock follows the WeatherManager's time of day. Off: COZY keeps its own clock.")]
        [SerializeField] private bool driveCozyClock = true;

        [Tooltip("Thunder used for manual and on-arrival strikes. Leave empty for COZY's Default Thunder.")]
        [SerializeField] private ThunderFX strikeThunder;

        [Tooltip("Cloud, sky and fog styles plus atmosphere colours for this scene, applied on start. Leave empty to keep the sphere's own settings.")]
        [SerializeField] private CozySceneLook look;

        [Header("Low visibility")]
        [Tooltip("Lets the weather state's Fog Density close COZY's fog in for whiteouts and sea fog, which COZY's profiles can't reach on their own. Off: COZY's profiles alone decide the fog.")]
        [SerializeField] private bool visibilityFromState = false;

        [Tooltip("Fog Density at or below this leaves COZY's fog alone, so light haze in other states isn't touched.")]
        [SerializeField, Range(0f, 0.95f)] private float fogThreshold = 0.4f;

        [Tooltip("At Fog Density 1, how far you can see (metres): things this far away vanish completely, nearer things fade.")]
        [SerializeField, Min(5f)] private float minimumVisibility = 60f;

        [Tooltip("Let the visibility drift up to this distance and back, like snow or fog blowing through in waves, so distant things come and go. Set it to Minimum Visibility (or lower) for a steady fog.")]
        [SerializeField, Min(5f)] private float maximumVisibility = 60f;

        [Tooltip("Roughly how long one thick-thin-thick cycle takes (seconds). Each cycle varies a little so it doesn't look mechanical.")]
        [SerializeField, Min(1f)] private float visibilitySwingSeconds = 16f;

        [Tooltip("Colour of the fog at Fog Density 1 (a whiteout is a pale grey-white).")]
        [SerializeField] private Color whiteoutColor = new Color(0.86f, 0.89f, 0.92f, 1f);

        #endregion

        #region State

        private CozyEcosystem ecosystem;
        private int lastTransitionId = -1;
        private bool warnedNotCozyState;

        // Profile weights at the moment the current transition started, and the target weights.
        private readonly Dictionary<WeatherProfile, float> fromWeights = new Dictionary<WeatherProfile, float>();
        private readonly Dictionary<WeatherProfile, float> toWeights = new Dictionary<WeatherProfile, float>();
        private readonly Dictionary<WeatherProfile, WeatherSection> sections = new Dictionary<WeatherProfile, WeatherSection>();
        private readonly HashSet<WeatherProfile> initialized = new HashSet<WeatherProfile>();
        private readonly List<WeatherProfile> scratch = new List<WeatherProfile>();

        private bool materialsInstanced;
        private float stateFog;
        private bool drivingUnityFog;

        /// <summary>
        /// How far you can see right now (metres). Between the minimum and maximum it rises and
        /// falls in waves: mostly a slow swell, plus some noise so no two cycles look the same.
        /// Interpolated in 1/distance, so the thick end lingers and clear spells feel like breaks.
        /// </summary>
        private float CurrentVisibility()
        {
            if (maximumVisibility <= minimumVisibility) return minimumVisibility;
            float time = Time.time / visibilitySwingSeconds;
            float swell = 0.5f - 0.5f * Mathf.Cos(time * Mathf.PI * 2f);
            float noise = Mathf.PerlinNoise(time * 1.7f, 0.37f);
            float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(swell * 0.75f + noise * 0.25f));
            return 1f / Mathf.Lerp(1f / minimumVisibility, 1f / maximumVisibility, w);
        }

        /// <summary>Turns Unity's fog back off once low visibility ends (only if this adapter turned it on).</summary>
        private void StopUnityFog()
        {
            if (!drivingUnityFog) return;
            drivingUnityFog = false;
            RenderSettings.fog = false;
            RenderSettings.fogDensity = 0f;
        }

        protected override void OnDisable()
        {
            StopUnityFog();
            base.OnDisable();
        }

        private CozyWeather Sphere => cozyWeather != null ? cozyWeather : (cozyWeather = CozyWeather.instance);

        /// <summary>The scene's COZY weather sphere.</summary>
        public CozyWeather CozySphere => Sphere;

        /// <summary>The scene look applied on start (may be null).</summary>
        public CozySceneLook Look => look;

        #endregion

        #region Look

        void Start()
        {
            if (look != null)
                ApplyLook(look);
        }

        /// <summary>Applies a scene look: its styles and, if set, its atmosphere profile.</summary>
        public void ApplyLook(CozySceneLook sceneLook)
        {
            if (sceneLook == null || Sphere == null) return;
            look = sceneLook;
            if (sceneLook.atmosphere != null && Sphere.atmosphereModule != null)
                Sphere.atmosphereModule.atmosphereProfile = sceneLook.atmosphere;
            SetStyles(sceneLook.cloudStyle, sceneLook.skyStyle, sceneLook.fogStyle);
        }

        /// <summary>Switches COZY's cloud, sky and fog styles while running. No restart needed.</summary>
        public void SetStyles(CozyWeather.CloudStyle cloud, CozyWeather.SkyStyle sky, CozyWeather.FogStyle fog)
        {
            if (Sphere == null) return;
            if (Sphere.cloudStyle == cloud && Sphere.skyStyle == sky && Sphere.fogStyle == fog)
                return;

            InstanceSkyMaterials();
            Sphere.SetStyle(cloud);
            Sphere.SetStyle(sky);
            Sphere.SetStyle(fog);
            Sphere.ResetQuality();
        }

        /// <summary>
        /// COZY switches styles by changing the shader on its shared sky, cloud and fog materials.
        /// In the editor those are COZY's own material files, so a style tried in Play mode would
        /// stay changed on disk. Giving the sphere its own copies first keeps the files untouched.
        /// </summary>
        public void InstanceSkyMaterials()
        {
            if (materialsInstanced || !Application.isPlaying || Sphere == null) return;
            if (Sphere.skyMesh == null) Sphere.SetupReferences();
            foreach (var renderer in new[] { Sphere.skyMesh, Sphere.cloudMesh, Sphere.fogMesh })
            {
                if (renderer == null || renderer.sharedMaterial == null) continue;
                renderer.sharedMaterial = new Material(renderer.sharedMaterial) { name = renderer.sharedMaterial.name + " (Runtime)" };
            }
            materialsInstanced = true;
        }

        /// <summary>
        /// Re-reads the showing state's profile list and applies it straight away. Call after
        /// editing a state's profiles while it is on screen.
        /// </summary>
        public void RefreshWeights() => lastTransitionId = -1;

        #endregion

        #region Weather

        /// <summary>
        /// Low visibility. COZY works its fog out from the profiles in its own Update and sends it
        /// to the shaders there, so this runs afterwards and refreshes the shaders.
        ///
        /// COZY's fog opacity at a distance d is: fog colour alpha x saturate(multiplier x density x sqrt(d)),
        /// thinned with height above the camera. So a whiteout needs all three: an opaque fog colour,
        /// enough multiplier x density to be solid at the visibility distance, and fog that reaches
        /// up past the camera (otherwise masts and cliffs poke out of it).
        /// </summary>
        void LateUpdate()
        {
            if (!Application.isPlaying || !visibilityFromState || Sphere == null) { StopUnityFog(); return; }
            float t = Mathf.InverseLerp(fogThreshold, 1f, stateFog);
            if (t <= 0f) { StopUnityFog(); return; }

            var s = Sphere;
            // Intensity also scales the height falloff: high values keep the fog solid above eye level.
            s.fogDensity = Mathf.Max(s.fogDensity, Mathf.Lerp(s.fogDensity, 5f, t));
            s.fogSmoothness = Mathf.Max(s.fogSmoothness, Mathf.Lerp(s.fogSmoothness, 2f, t));
            s.fogHeight = Mathf.Max(s.fogHeight, Mathf.Lerp(s.fogHeight, 1f, t));

            float visibility = CurrentVisibility();

            // Fully opaque at the visibility distance when t = 1.
            float wanted = t / Mathf.Sqrt(visibility);
            if (s.fogDensity > 0f && s.fogDensityMultiplier * s.fogDensity < wanted)
                s.fogDensityMultiplier = wanted / s.fogDensity;

            s.fogColor1 = Color.Lerp(s.fogColor1, whiteoutColor, t);
            s.fogColor2 = Color.Lerp(s.fogColor2, whiteoutColor, t);
            s.fogColor3 = Color.Lerp(s.fogColor3, whiteoutColor, t);
            s.fogColor4 = Color.Lerp(s.fogColor4, whiteoutColor, t);
            s.fogColor5 = Color.Lerp(s.fogColor5, whiteoutColor, t);

            // The sky has to sink into the same white, or fogged objects show up as pale cut-outs
            // against a darker sky.
            s.skyHorizonColor = Color.Lerp(s.skyHorizonColor, whiteoutColor, t);
            s.skyZenithColor = Color.Lerp(s.skyZenithColor, whiteoutColor, t * 0.85f);
            s.skyFogAmount = Mathf.Lerp(s.skyFogAmount, 1f, t);
            s.cloudsFogAmount = Mathf.Lerp(s.cloudsFogAmount, 1f, t);

            // COZY's stylized fog is drawn before transparent objects, so the water (and anything
            // else transparent) is drawn over it unfogged. Unity's own fog is applied inside each
            // material instead (URP Lit, Stylized Water 3, particles), so it reaches everything.
            // Exponential squared: 2% of the original colour left at the visibility distance.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            // COZY tints its sky and fog through its colour filter; tint Unity's fog the same way
            // (as COZY itself does in its Unity fog mode) so the two fogs and the sky match.
            RenderSettings.fogColor = s.FilterColor(whiteoutColor);
            RenderSettings.fogDensity = t * 1.98f / visibility;
            drivingUnityFog = true;

            s.UpdateShaderVariables();
        }

        public override void ApplyWeather(in ResolvedWeather weather)
        {
            if (!Application.isPlaying || Sphere == null)
                return;

            if (driveCozyClock && Sphere.timeModule != null)
                Sphere.timeModule.currentTime = weather.TimeOfDayHours / 24f;

            stateFog = weather.FogDensity;

            if (!TryGetEcosystem())
                return;

            if (weather.TransitionId != lastTransitionId)
                BeginBlend(weather);

            WriteWeights(weather);
        }

        private bool TryGetEcosystem()
        {
            if (ecosystem != null)
                return true;

            if (Sphere.weatherModule == null || Sphere.weatherModule.ecosystem == null)
                return false;

            ecosystem = Sphere.weatherModule.ecosystem;
            // Manual: COZY never chooses weather itself; it just renders the weights we give it.
            ecosystem.weatherSelectionMode = CozyEcosystem.EcosystemStyle.manual;
            return true;
        }

        /// <summary>Snapshots what COZY shows now and works out where it should end up.</summary>
        private void BeginBlend(in ResolvedWeather weather)
        {
            lastTransitionId = weather.TransitionId;

            fromWeights.Clear();
            foreach (var relation in ecosystem.weightedWeatherProfiles)
            {
                if (relation?.profile == null || relation.weight <= 0f) continue;
                fromWeights.TryGetValue(relation.profile, out float w);
                fromWeights[relation.profile] = w + relation.weight;
            }

            toWeights.Clear();

            if (!(weather.To is CozyWeatherState cozyState))
            {
                if (weather.To != null && !warnedNotCozyState)
                {
                    Debug.LogWarning($"[CozyWeatherAdapter] '{weather.To.name}' is a plain WeatherState, so COZY keeps its current weather. Use a Cozy Weather State to change COZY.", this);
                    warnedNotCozyState = true;
                }
                foreach (var pair in fromWeights) toWeights[pair.Key] = pair.Value; // hold what is showing
                return;
            }

            sections.Clear();
            float total = 0f;
            foreach (var entry in cozyState.cozyProfiles)
            {
                if (entry?.profile == null || entry.weight <= 0f) continue;
                toWeights.TryGetValue(entry.profile, out float w);
                toWeights[entry.profile] = w + entry.weight;
                sections[entry.profile] = entry.blendWith;
                total += entry.weight;
            }
            if (total > 0f)
            {
                scratch.Clear();
                scratch.AddRange(toWeights.Keys);
                foreach (var p in scratch) toWeights[p] /= total;
            }

            foreach (var profile in toWeights.Keys)
                InitializeProfile(profile);
        }

        /// <summary>
        /// COZY only sets up FX (particle instances, thunder managers...) for profiles in its
        /// forecast list, so profiles chosen by our states are set up here, once each.
        /// </summary>
        private void InitializeProfile(WeatherProfile profile)
        {
            if (!initialized.Add(profile) || profile.FX == null) return;
            foreach (var fx in profile.FX)
                fx?.InitializeEffect(Sphere);
        }

        private void WriteWeights(in ResolvedWeather weather)
        {
            scratch.Clear();
            scratch.AddRange(fromWeights.Keys);
            foreach (var p in toWeights.Keys)
                if (!fromWeights.ContainsKey(p)) scratch.Add(p);

            WeatherProfile strongest = null;
            float strongestWeight = -1f;

            foreach (var profile in scratch)
            {
                fromWeights.TryGetValue(profile, out float from);
                toWeights.TryGetValue(profile, out float to);
                // Fading in follows the profile's own section; fading out follows the atmosphere.
                WeatherSection section = to > 0f && sections.TryGetValue(profile, out var s) ? s : WeatherSection.Atmosphere;
                float weight = Mathf.Lerp(from, to, weather.SectionProgress(section));

                SetRelation(profile, weight);
                if (weight > strongestWeight)
                {
                    strongestWeight = weight;
                    strongest = profile;
                }
            }

            // Keep COZY's "current weather" in step so its weather-change events fire, and so
            // its ecosystem never thinks the weather changed and starts its own blend.
            if (strongest != null)
            {
                ecosystem.currentWeather = strongest;
                ecosystem.weatherChangeCheck = strongest;
            }
        }

        private void SetRelation(WeatherProfile profile, float weight)
        {
            var list = ecosystem.weightedWeatherProfiles;
            WeatherRelation relation = list.Find(r => r != null && r.profile == profile);
            if (relation == null)
            {
                if (weight <= 0f) return;
                relation = new WeatherRelation { profile = profile };
                list.Add(relation);
            }
            relation.weight = weight;
            relation.transitioning = false;
        }

        #endregion

        #region Lightning

        public void Strike()
        {
            if (Sphere == null) return;

            if (strikeThunder == null)
                strikeThunder = Resources.Load<ThunderFX>("Default Profiles/Default Thunder");
            if (strikeThunder == null)
            {
                Debug.LogWarning("[CozyWeatherAdapter] No Thunder FX to strike with. Assign one under Strike Thunder.", this);
                return;
            }

            if (strikeThunder.runtimeRef == null && !strikeThunder.InitializeEffect(Sphere))
                return;

            if (Sphere.cozyCamera == null)
            {
                Debug.LogWarning("[CozyWeatherAdapter] COZY has no camera assigned, so it cannot place lightning.", this);
                return;
            }

            strikeThunder.runtimeRef.Strike();
        }

        #endregion

        #region Wind

        public Vector3 WindDirection
        {
            get
            {
                var wind = Sphere != null ? Sphere.windModule : null;
                return wind != null && wind.WindDirection.sqrMagnitude > 0f ? wind.WindDirection.normalized : Vector3.forward;
            }
        }

        public float WindStrength
        {
            get
            {
                var wind = Sphere != null ? Sphere.windModule : null;
                return wind != null ? Mathf.Clamp01(wind.windAmount * wind.windMultiplier) : 0f;
            }
        }

        #endregion
    }
}
