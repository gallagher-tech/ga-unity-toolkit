using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace GAToolkit.Water
{
    /// <summary>
    /// Owns the scene's water: which WaterState it shows and how it blends to the next one.
    ///
    /// Each frame it blends towards the target state, lets modifiers adjust the result (the
    /// weather link lives in one), then hands it to every adapter. It also answers "how high is
    /// the water here?" for floating objects, and passes splashes and wakes to the effects.
    ///
    /// Works on its own - it never references the weather system.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Water/Water Manager")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public class WaterManager : MonoBehaviour
    {
        #region Inspector

        [Tooltip("The state shown when the scene starts.")]
        [SerializeField] private WaterState initialState;

        [Tooltip("Water level used for floating where no water surface answers (e.g. no adapter yet).")]
        [SerializeField] private float fallbackWaterLevel = 0f;

        [Space]
        public UnityEvent<WaterState> onTransitionStarted;
        public UnityEvent<WaterState> onTransitionComplete;

        #endregion

        #region State

        public static WaterManager Instance { get; private set; }

        private readonly List<IWaterAdapter> adapters = new List<IWaterAdapter>();
        private readonly List<IWaterHeightProvider> heightProviders = new List<IWaterHeightProvider>();
        private readonly List<IWaterModifier> modifiers = new List<IWaterModifier>();
        private readonly List<IWaterEffects> effects = new List<IWaterEffects>();

        private WaterState currentState;
        private WaterState targetState;
        private ResolvedWater from;      // snapshot when the current change started
        private ResolvedWater blended;   // the state blend alone, before modifiers
        private ResolvedWater resolved;  // after modifiers: what adapters see
        private float elapsed, duration;
        private WaterTransitionSettings settings;
        private bool transitioning;
        private bool hasWater;

        /// <summary>The water after blending and modifiers.</summary>
        public ResolvedWater Current => resolved;
        /// <summary>The state blend alone, before modifiers such as the weather link.</summary>
        public ResolvedWater Blended => blended;
        public WaterState CurrentState => currentState;
        public WaterState TargetState => transitioning ? targetState : currentState;
        public bool IsTransitioning => transitioning;
        public float FallbackWaterLevel { get => fallbackWaterLevel; set => fallbackWaterLevel = value; }

        /// <summary>The effects in use (most recently enabled), or null.</summary>
        public IWaterEffects Effects => effects.Count > 0 ? effects[effects.Count - 1] : null;

        /// <summary>The scene's WaterManager: the enabled instance, or any in the scene.</summary>
        public static WaterManager Find() => Instance != null ? Instance : FindAnyObjectByType<WaterManager>();

        #endregion

        #region Lifecycle

        void OnEnable()
        {
            if (Instance != null && Instance != this)
                Debug.LogWarning($"[WaterManager] More than one WaterManager is enabled ({Instance.name}, {name}).", this);
            Instance = this;
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            if (!hasWater && initialState != null)
                SetWaterImmediate(initialState);
        }

        void Update()
        {
            if (!hasWater) return;

            if (transitioning)
            {
                elapsed += Time.deltaTime;
                float t = duration <= 0f ? 1f : elapsed / duration;
                float eased = settings != null ? settings.Evaluate(t) : Mathf.Clamp01(t);
                blended = ResolvedWater.Lerp(from, ResolvedWater.FromState(targetState), eased);
                blended.Progress = eased;

                if (t >= 1f)
                {
                    transitioning = false;
                    currentState = targetState;
                    blended = ResolvedWater.FromState(currentState);
                    onTransitionComplete?.Invoke(currentState);
                }
            }

            Resolve();
        }

        private void Resolve()
        {
            resolved = blended;
            for (int i = 0; i < modifiers.Count; i++)
                modifiers[i].ModifyWater(ref resolved);

            for (int i = 0; i < adapters.Count; i++)
                adapters[i].ApplyWater(resolved);
        }

        #endregion

        #region Changing the water

        /// <summary>Blends to a state using its own transition settings.</summary>
        public void SetWater(WaterState state) => SetWater(state, -1f);

        /// <summary>Blends to a state over the given seconds (negative = the state's own length).</summary>
        public void SetWater(WaterState state, float seconds)
        {
            if (state == null) return;
            if (!hasWater) { SetWaterImmediate(state); return; }

            from = blended;
            targetState = state;
            settings = state.transition;
            duration = seconds >= 0f ? seconds : (settings != null ? settings.duration : 0f);
            elapsed = 0f;
            transitioning = true;
            onTransitionStarted?.Invoke(state);
        }

        /// <summary>Shows a state straight away, with no blend.</summary>
        public void SetWaterImmediate(WaterState state)
        {
            if (state == null) return;
            currentState = targetState = state;
            transitioning = false;
            blended = ResolvedWater.FromState(state);
            hasWater = true;
            Resolve();
        }

        /// <summary>
        /// Re-reads the showing state's values. Call after editing a state while it is on screen
        /// (the designer does this) - otherwise a settled state keeps the values it arrived with.
        /// </summary>
        public void RefreshFromState()
        {
            if (!hasWater) return;
            if (transitioning) return; // the blend reads the target every frame anyway
            blended = ResolvedWater.FromState(currentState);
        }

        #endregion

        #region Height, splashes, wakes

        /// <summary>Water surface height at a world position (waves included where supported).</summary>
        public float GetHeight(Vector3 worldPosition)
        {
            for (int i = 0; i < heightProviders.Count; i++)
                if (heightProviders[i].TryGetHeight(worldPosition, out float h))
                    return h;
            return fallbackWaterLevel;
        }

        public void Splash(Vector3 position, float strength) => Effects?.Splash(position, strength);

        public void Wake(Vector3 position, Vector3 velocity, float width) => Effects?.Wake(position, velocity, width);

        #endregion

        #region Registration

        /// <summary>
        /// Connects an adapter, height provider, modifier and/or effects - whichever interfaces
        /// the object implements.
        /// </summary>
        public void Register(object participant)
        {
            if (participant is IWaterAdapter a && !adapters.Contains(a))
            {
                adapters.Add(a);
                if (hasWater) a.ApplyWater(resolved);
            }
            if (participant is IWaterHeightProvider h && !heightProviders.Contains(h)) heightProviders.Add(h);
            if (participant is IWaterModifier m && !modifiers.Contains(m))
            {
                modifiers.Add(m);
                modifiers.Sort((x, y) => x.Order.CompareTo(y.Order));
            }
            if (participant is IWaterEffects e)
            {
                effects.Remove(e);
                effects.Add(e);
            }
        }

        public void Unregister(object participant)
        {
            if (participant is IWaterAdapter a) adapters.Remove(a);
            if (participant is IWaterHeightProvider h) heightProviders.Remove(h);
            if (participant is IWaterModifier m) modifiers.Remove(m);
            if (participant is IWaterEffects e) effects.Remove(e);
        }

        #endregion
    }
}
