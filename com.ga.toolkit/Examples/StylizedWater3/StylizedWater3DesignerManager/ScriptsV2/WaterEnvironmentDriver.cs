using GAToolkit.Water;
using GAToolkit.Water.StylizedWater3Integration;
using StylizedWater3;
using UnityEngine;

namespace GAToolkit.Examples.StylizedWater3DesignerV2
{
    /// <summary>
    /// Puts a <see cref="WaterEnvironment"/> on the scene's Stylized Water 3 surface while playing,
    /// and keeps it there: one source for every value.
    ///
    /// - Look and motion: a working copy of the environment's SW3 material is put on the water and
    ///   handed to the SW3 adapter, so floating objects follow the same waves. The adapter stops
    ///   writing water-state values into it.
    /// - Wave shape: the environment's SW3 wave profile, on the material and the adapter.
    /// - Planar reflections: an SW3 Planar Reflection Renderer, added while playing if the scene has none.
    /// - Effects: rain ripples, splashes and wakes are written onto the scene's WaterEffects.
    ///
    /// SW3's own materials and profiles are never edited. Everything is edited on copies; nothing
    /// is written to disk here (the designer's Save does that). Works in Play mode only.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Water Environment Driver (Designer V2)")]
    [DefaultExecutionOrder(-60)] // before the WaterManager starts
    public class WaterEnvironmentDriver : MonoBehaviour, IWaterModifier
    {
        [SerializeField, Tooltip("The water environment to show. Empty = start from the water as it is in the scene.")]
        private WaterEnvironment environment;

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private WaterObject waterObject;

        [SerializeField, Tooltip("Leave empty to find it in the scene. Floating objects use it for wave heights.")]
        private StylizedWater3Adapter adapter;

        [SerializeField, Tooltip("Leave empty to find it in the scene (optional).")]
        private WaterManager waterManager;

        [SerializeField, Tooltip("Leave empty to find it in the scene (optional): rain ripples, splashes and wakes.")]
        private WaterEffects effects;

        private WaterEnvironment blank;
        private string blankStartedFrom = "";
        private WaterState runtimeState;
        private PlanarReflectionRenderer planarRenderer;
        private bool planarAdded;
        private Material shownMaterial;
        private WaveProfile shownProfile;

        /// <summary>The saved environment this scene starts from (may be null).</summary>
        public WaterEnvironment Source => environment;

        /// <summary>The play-mode copy being shown and edited.</summary>
        public WaterEnvironment Working { get; private set; }

        /// <summary>What this Play started from, for the designer to show: a saved environment or the scene's material.</summary>
        public string StartedFrom { get; private set; } = "";

        /// <summary>True when this Play started from a saved environment rather than the scene's own water.</summary>
        public bool StartedFromSaved { get; private set; }

        public WaterObject Water => waterObject;
        public WaterManager Manager => waterManager;
        public WaterEffects Effects => effects;

        /// <summary>Extra rain ripples for trying things out in the designer; never saved.</summary>
        public float PreviewRain { get; set; }

        /// <summary>The weather's rain (0..1), passed in every frame by whatever pairs this water with weather (e.g. the combined designer).</summary>
        public float LiveRain { get; private set; }

        /// <summary>True once something passes in the weather's rain.</summary>
        public bool HasLiveRain { get; private set; }

        public void SetLiveRain(float rain)
        {
            HasLiveRain = true;
            LiveRain = Mathf.Clamp01(rain);
        }

        /// <summary>Called by saving: later saves this session go to the same asset.</summary>
        public void SetSource(WaterEnvironment saved) => environment = saved;

        public int Order => 100; // after anything else that changes the water

        #region Life cycle

        void Awake()
        {
            if (adapter == null) adapter = FindAnyObjectByType<StylizedWater3Adapter>();
            if (waterObject == null && adapter != null) waterObject = adapter.Water;
            if (waterObject == null) waterObject = WaterObject.Instances.Count > 0 ? WaterObject.Instances[0] : FindAnyObjectByType<WaterObject>();
            if (waterManager == null) waterManager = FindAnyObjectByType<WaterManager>();
            if (effects == null) effects = FindAnyObjectByType<WaterEffects>();
            if (waterObject == null)
            {
                Debug.LogError("[Water Environment] Needs a Stylized Water 3 water surface (Water Object) in the scene.", this);
                enabled = false;
                return;
            }

            // What a brand-new environment looks like in this scene, kept for New (read before anything is applied).
            blank = Capture();
            blankStartedFrom = StartedFrom;
            StartedFromSaved = environment != null && environment.material != null;
            if (StartedFromSaved) StartedFrom = environment.name;
            Working = StartedFromSaved ? CopyOf(environment) : CopyOf(blank);
            Apply();
        }

        void Start()
        {
            if (!enabled || waterManager == null) return;
            // The water manager only passes rain ripples on to the effects once it shows a state:
            // give it an empty one. The adapter ignores its values (the material is handed over).
            runtimeState = ScriptableObject.CreateInstance<WaterState>();
            runtimeState.name = "Designer V2 (runtime)";
            runtimeState.hideFlags = HideFlags.DontSave;
            waterManager.SetWaterImmediate(runtimeState);
            waterManager.Register(this);
        }

        void Update()
        {
            if (Working == null) return;
            Apply();
        }

        void OnDestroy()
        {
            if (waterManager != null) waterManager.Unregister(this);
            if (planarAdded && planarRenderer != null) Destroy(planarRenderer.gameObject);
            if (runtimeState != null) Destroy(runtimeState);
        }

        /// <summary>Rain ripples: the environment's own, raised by the weather's rain (if Follow the rain is on) and the designer's Preview rain.</summary>
        public void ModifyWater(ref ResolvedWater water)
        {
            if (Working == null) return;
            var fx = Working.effects;
            float weatherRain = fx.followRain ? LiveRain : 0f;
            water.RainRipples = Mathf.Max(water.RainRipples, fx.rainRipples, weatherRain, PreviewRain);
        }

        /// <summary>
        /// Throws away the current environment and starts a new one, exactly as a scene with no saved
        /// environment would. The next Save makes a new asset; nothing saved is changed.
        /// </summary>
        public void StartNew()
        {
            if (blank == null) return;
            Working = CopyOf(blank);
            environment = null;
            StartedFromSaved = false;
            StartedFrom = blankStartedFrom;
            Apply();
        }

        /// <summary>Replaces the working look with a copy of another SW3 material (a preset). Effects and planar settings stay.</summary>
        public void LoadMaterial(Material preset, WaveProfile profile)
        {
            if (preset == null || Working == null) return;
            if (Working.material != null) Destroy(Working.material);
            Working.material = new Material(preset) { name = Working.name + " Water" };
            if (profile != null) Working.waveProfile = profile;
            Apply();
        }

        #endregion

        #region Building the working copy

        private static WaterEnvironment CopyOf(WaterEnvironment source)
        {
            var copy = Instantiate(source);
            copy.name = source.name;
            if (source.material != null)
                copy.material = new Material(source.material) { name = source.material.name };
            return copy;
        }

        /// <summary>A new environment from the water as the scene has it now: its material, wave shape, planar reflections and effects.</summary>
        private WaterEnvironment Capture()
        {
            var env = ScriptableObject.CreateInstance<WaterEnvironment>();
            env.name = "New Water Environment";
            Material source = waterObject.material != null ? waterObject.material : waterObject.FetchWaterMaterial();
            env.material = source;
            env.waveProfile = adapter != null ? adapter.Waves : null;
            StartedFrom = source != null ? source.name : "";

            var existing = FindPlanarRenderer();
            if (existing != null)
            {
                env.planar.on = existing.isActiveAndEnabled;
                env.planar.quality = existing.renderScale;
                env.planar.includeSky = existing.includeSkybox;
                env.planar.shadows = existing.renderShadows;
            }
            env.effects.CopyFrom(effects);
            return env;
        }

        #endregion

        #region Applying

        /// <summary>Puts the working environment on the water. Cheap when nothing changed; runs every frame.</summary>
        private void Apply()
        {
            var m = Working.material;
            var profile = Working.waveProfile;
            if (m != null && profile != shownProfile && profile != null && profile.shaderParametersLUT != null)
                m.SetTexture(ShaderParams.Properties._WaveProfile, profile.shaderParametersLUT);

            if (m != null && (m != shownMaterial || profile != shownProfile))
            {
                shownMaterial = m;
                shownProfile = profile;
                if (adapter != null) adapter.UseMaterial(m, profile);
                else waterObject.AssignMaterial(m);
            }

            ApplyPlanar();
            Working.effects.ApplyTo(effects);
        }

        private PlanarReflectionRenderer FindPlanarRenderer()
        {
            foreach (var r in PlanarReflectionRenderer.Instances)
                if (r != null && r.waterObjects.Contains(waterObject)) return r;
            foreach (var r in FindObjectsByType<PlanarReflectionRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r.waterObjects.Contains(waterObject)) return r;
            return null;
        }

        private void ApplyPlanar()
        {
            var p = Working.planar;
            if (planarRenderer == null)
            {
                if (!p.on) return;
                planarRenderer = FindPlanarRenderer();
                if (planarRenderer == null)
                {
                    var go = new GameObject("GA Planar Reflections");
                    go.SetActive(false);
                    planarRenderer = go.AddComponent<PlanarReflectionRenderer>();
                    planarRenderer.waterObjects.Add(waterObject);
                    planarRenderer.RecalculateBounds();
                    go.SetActive(true);
                    planarAdded = true;
                }
            }

            if (planarRenderer.gameObject.activeSelf != p.on || planarRenderer.enabled != p.on)
            {
                planarRenderer.gameObject.SetActive(p.on);
                planarRenderer.enabled = p.on;
            }
            if (!p.on) return;
            if (!Mathf.Approximately(planarRenderer.renderScale, p.quality))
            {
                planarRenderer.renderScale = p.quality;
                planarRenderer.InitializeValues();
            }
            planarRenderer.includeSkybox = p.includeSky;
            if (planarRenderer.renderShadows != p.shadows) planarRenderer.ToggleShadows(p.shadows);
        }

        #endregion
    }
}
