using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace GAToolkit.Weather
{
    /// <summary>
    /// The one place the scene's weather is decided.
    ///
    /// Call SetWeather (or ApplyCue) from anything: a button, a timer, a level change. The manager
    /// blends from whatever is on screen right now towards the new state, section by section,
    /// and hands the blended values to every registered adapter each frame. It never draws
    /// anything itself and never references a third-party package; adapters do that.
    ///
    /// Also owns:
    /// - Time of day, a separate axis from weather (0-24 h, optionally advancing).
    /// - Lightning: ambient strikes per the active state's rules, manual Strike() calls gated by
    ///   the state, a minimum gap between any two strikes, and an optional strike on arrival.
    /// - What happens when a new state is requested mid-transition (interrupt or queue).
    ///
    /// Runs before other scripts so adapters see this frame's values in their own Update.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Weather/Weather Manager")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-100)]
    public class WeatherManager : MonoBehaviour
    {
        public enum InterruptPolicy
        {
            [Tooltip("A new request starts blending right away, from whatever is on screen.")]
            Interrupt,
            [Tooltip("A new request waits until the current transition finishes.")]
            Queue,
        }

        #region Inspector

        [Header("Weather")]
        [SerializeField, Tooltip("Shown instantly on Start. Leave empty to start with no weather until SetWeather is called.")]
        private WeatherState initialState;

        [SerializeField, Tooltip("What happens when SetWeather is called while a transition is still running.")]
        private InterruptPolicy interruptPolicy = InterruptPolicy.Interrupt;

        [Header("Time of day")]
        [SerializeField, Range(0f, 24f), Tooltip("Hour on Start (0-24).")]
        private float startHour = 12f;

        [SerializeField, Min(0f), Tooltip("In-game hours that pass per real second. 0 = the clock only moves when told to (SetTimeOfDay).")]
        private float hoursPerSecond = 0f;

        [Header("Lightning")]
        [SerializeField, Min(0f), Tooltip("No two strikes (ambient or manual) closer together than this, in seconds.")]
        private float minimumSecondsBetweenStrikes = 1.5f;

        [Header("Wind")]
        [SerializeField, Tooltip("Wind direction used when no adapter provides wind (e.g. no COZY).")]
        private Vector3 defaultWindDirection = Vector3.forward;

        [Header("Events")]
        [Tooltip("A transition started. Passes the target state.")]
        public UnityEvent<WeatherState> onTransitionStarted;

        [Tooltip("A transition finished. Passes the state that has now fully arrived.")]
        public UnityEvent<WeatherState> onTransitionComplete;

        [Tooltip("Lightning struck (ambient, manual or on arrival).")]
        public UnityEvent onLightningStrike;

        #endregion

        #region State

        /// <summary>The most recently enabled WeatherManager. Most scenes have exactly one.</summary>
        public static WeatherManager Instance { get; private set; }

        /// <summary>The blended weather this frame, exactly as adapters receive it.</summary>
        public ResolvedWeather Current => resolved;

        /// <summary>The state that has fully arrived (null before the first one).</summary>
        public WeatherState CurrentState => currentState;

        /// <summary>The state being blended towards, or CurrentState when settled.</summary>
        public WeatherState TargetState => transitioning ? targetState : currentState;

        public bool IsTransitioning => transitioning;

        /// <summary>What happens when SetWeather is called mid-transition. Can be changed at runtime.</summary>
        public InterruptPolicy Policy
        {
            get => interruptPolicy;
            set => interruptPolicy = value;
        }

        /// <summary>Requests waiting their turn (Queue policy only).</summary>
        public int QueuedCount => queue.Count;

        public float TimeOfDayHours => hours;

        /// <summary>In-game hours that pass per real second. 0 stops the clock. Can be changed at runtime.</summary>
        public float HoursPerSecond
        {
            get => hoursPerSecond;
            set => hoursPerSecond = Mathf.Max(0f, value);
        }

        /// <summary>True when a manual Strike() would be allowed by the active state (ignores the minimum gap).</summary>
        public bool ManualStrikesAllowed => TargetState != null && TargetState.lightning.allowManualStrikes;

        public Vector3 WindDirection => windProvider != null ? windProvider.WindDirection : defaultWindDirection.normalized;
        public float WindStrength => windProvider != null ? windProvider.WindStrength : resolved.WindStrength;

        private struct Request
        {
            public WeatherState state;
            public WeatherTransitionSettings settings;
        }

        private readonly List<IWeatherAdapter> adapters = new List<IWeatherAdapter>();
        private readonly List<ILightningAdapter> lightningAdapters = new List<ILightningAdapter>();
        private IWindProvider windProvider;
        private readonly Queue<Request> queue = new Queue<Request>();

        private ResolvedWeather resolved;
        private ResolvedWeather fromSnapshot;
        private WeatherState fromState;
        private WeatherState currentState;
        private WeatherState targetState;
        private WeatherTransitionSettings activeSettings;
        private bool transitioning;
        private float elapsed;
        private int transitionId;

        private float hours;
        private bool timeTransitioning;
        private float timeFrom, timeTo, timeElapsed, timeDuration;

        private float ambientTimer;
        private float lastStrikeTime = float.NegativeInfinity;

        #endregion

        #region Life Cycle

        void Awake()
        {
            hours = Mathf.Repeat(startHour, 24f);
            resolved = new ResolvedWeather { LightMultiplier = 1f, Progress = 1f, AtmosphereProgress = 1f, WaterProgress = 1f, PrecipitationProgress = 1f, TimeOfDayHours = hours };
        }

        void OnEnable()
        {
            if (Instance != null && Instance != this)
                Debug.LogWarning($"[WeatherManager] More than one WeatherManager is enabled ({Instance.name}, {name}). Adapters without an explicit manager will use {name}.", this);
            Instance = this;
        }

        void OnDisable()
        {
            if (Instance == this)
                Instance = null;
        }

        void Start()
        {
            if (initialState != null && currentState == null && !transitioning)
                SetWeatherImmediate(initialState);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            UpdateClock(dt);
            UpdateTransition(dt);
            resolved.TimeOfDayHours = hours;
            UpdateAmbientLightning(dt);

            for (int i = adapters.Count - 1; i >= 0; i--)
            {
                if (adapters[i] == null || (adapters[i] is Object o && o == null))
                {
                    adapters.RemoveAt(i);
                    continue;
                }
                adapters[i].ApplyWeather(in resolved);
            }
        }

        #endregion

        #region Weather API

        /// <summary>Blends to a state using the state's own transition settings.</summary>
        public void SetWeather(WeatherState state)
        {
            if (state != null)
                RequestWeather(state, state.transition);
        }

        /// <summary>Blends to a state using a transition asset (falls back to the state's own if null).</summary>
        public void SetWeather(WeatherState state, WeatherTransition transition)
        {
            if (state != null)
                RequestWeather(state, transition != null ? transition.settings : state.transition);
        }

        /// <summary>Blends to a state with the state's own transition but a different length.</summary>
        public void SetWeather(WeatherState state, float durationSeconds)
        {
            if (state == null) return;
            var s = state.transition;
            RequestWeather(state, new WeatherTransitionSettings
            {
                duration = Mathf.Max(0f, durationSeconds),
                easing = s.easing,
                atmosphereWindow = s.atmosphereWindow,
                waterWindow = s.waterWindow,
                precipitationWindow = s.precipitationWindow,
            });
        }

        /// <summary>Shows a state instantly, with no transition. Clears anything queued.</summary>
        public void SetWeatherImmediate(WeatherState state)
        {
            if (state == null) return;
            queue.Clear();
            fromState = currentState;
            currentState = targetState = state;
            transitioning = false;
            transitionId++;
            resolved = ResolvedWeather.FromState(state, hours);
            resolved.From = fromState;
            resolved.TransitionId = transitionId;
            ResetAmbientTimer();
            onTransitionComplete?.Invoke(state);
        }

        /// <summary>Applies a level/story cue: its weather and, if set, its time of day.</summary>
        public void ApplyCue(LevelEnvironmentCue cue)
        {
            if (cue == null) return;
            if (cue.weather != null)
                SetWeather(cue.weather, cue.transitionOverride);
            if (cue.setTimeOfDay)
                SetTimeOfDay(cue.hour, cue.timeTransitionSeconds);
        }

        /// <summary>Drops any requests waiting in the queue. The running transition carries on.</summary>
        public void ClearQueue() => queue.Clear();

        private void RequestWeather(WeatherState state, WeatherTransitionSettings settings)
        {
            if (transitioning && interruptPolicy == InterruptPolicy.Queue)
            {
                queue.Enqueue(new Request { state = state, settings = settings });
                return;
            }
            BeginTransition(state, settings);
        }

        private void BeginTransition(WeatherState state, WeatherTransitionSettings settings)
        {
            // Nothing on screen yet: there is nothing to blend from, so just arrive.
            if (currentState == null && !transitioning)
            {
                SetWeatherImmediate(state);
                return;
            }

            fromSnapshot = resolved;                       // blend from exactly what is showing now
            fromState = transitioning ? targetState : currentState;
            targetState = state;
            activeSettings = settings ?? new WeatherTransitionSettings();
            elapsed = 0f;
            transitioning = true;
            transitionId++;
            ResetAmbientTimer();
            onTransitionStarted?.Invoke(state);

            if (activeSettings.duration <= 0f)
                UpdateTransition(0f);
        }

        private void UpdateTransition(float dt)
        {
            if (!transitioning)
                return;

            elapsed += dt;
            float overall = activeSettings.duration > 0f ? Mathf.Clamp01(elapsed / activeSettings.duration) : 1f;

            resolved = ResolvedWeather.Blend(fromSnapshot, targetState,
                activeSettings.SectionProgress(WeatherSection.Atmosphere, overall),
                activeSettings.SectionProgress(WeatherSection.Water, overall),
                activeSettings.SectionProgress(WeatherSection.Precipitation, overall));
            resolved.From = fromState;
            resolved.IsTransitioning = overall < 1f;
            resolved.Progress = overall;
            resolved.TransitionId = transitionId;
            resolved.TimeOfDayHours = hours;

            if (overall >= 1f)
                CompleteTransition();
        }

        private void CompleteTransition()
        {
            transitioning = false;
            currentState = targetState;
            resolved.IsTransitioning = false;
            resolved.Progress = resolved.AtmosphereProgress = resolved.WaterProgress = resolved.PrecipitationProgress = 1f;

            ResetAmbientTimer();
            onTransitionComplete?.Invoke(currentState);

            if (currentState.lightning.strikeOnArrive)
                StrikeInternal(ignoreGap: true);

            if (queue.Count > 0)
            {
                var next = queue.Dequeue();
                BeginTransition(next.state, next.settings);
            }
        }

        #endregion

        #region Time of day

        /// <summary>Jumps the clock to an hour (0-24).</summary>
        public void SetTimeOfDay(float hour) => SetTimeOfDay(hour, 0f);

        /// <summary>
        /// Moves the clock to an hour (0-24) over some seconds. Always moves forward, so 22 -> 2
        /// passes through midnight rather than rewinding the sun.
        /// </summary>
        public void SetTimeOfDay(float hour, float seconds)
        {
            hour = Mathf.Repeat(hour, 24f);
            if (seconds <= 0f)
            {
                hours = hour;
                timeTransitioning = false;
                return;
            }
            timeFrom = hours;
            timeTo = hour < hours ? hour + 24f : hour;
            timeElapsed = 0f;
            timeDuration = seconds;
            timeTransitioning = true;
        }

        private void UpdateClock(float dt)
        {
            if (timeTransitioning)
            {
                timeElapsed += dt;
                float t = Mathf.Clamp01(timeElapsed / timeDuration);
                hours = Mathf.Repeat(Mathf.Lerp(timeFrom, timeTo, Mathf.SmoothStep(0f, 1f, t)), 24f);
                if (t >= 1f)
                    timeTransitioning = false;
            }
            else if (hoursPerSecond > 0f)
            {
                hours = Mathf.Repeat(hours + hoursPerSecond * dt, 24f);
            }
        }

        #endregion

        #region Lightning

        /// <summary>
        /// A manual strike (key press, story beat...). Only happens if the active state allows
        /// manual strikes and the minimum gap since the last strike has passed. Returns whether
        /// it struck.
        /// </summary>
        public bool Strike()
        {
            if (!ManualStrikesAllowed)
                return false;
            return StrikeInternal(ignoreGap: false);
        }

        /// <summary>Same as Strike(), for UnityEvents that need a void method.</summary>
        public void TryStrike() => Strike();

        private bool StrikeInternal(bool ignoreGap)
        {
            if (!ignoreGap && Time.time - lastStrikeTime < minimumSecondsBetweenStrikes)
                return false;

            lastStrikeTime = Time.time;
            for (int i = lightningAdapters.Count - 1; i >= 0; i--)
            {
                if (lightningAdapters[i] == null || (lightningAdapters[i] is Object o && o == null))
                {
                    lightningAdapters.RemoveAt(i);
                    continue;
                }
                lightningAdapters[i].Strike();
            }
            onLightningStrike?.Invoke();
            return true;
        }

        private void UpdateAmbientLightning(float dt)
        {
            var state = TargetState;
            if (state == null || state.lightning.ambientMode == AmbientLightningMode.Off)
                return;

            float rate;
            if (state.lightning.ambientMode == AmbientLightningMode.ScaleWithBlend)
                rate = transitioning ? resolved.AtmosphereProgress : 1f;
            else
                rate = transitioning ? 0f : 1f;

            if (rate <= 0f)
                return;

            ambientTimer -= dt * rate;
            if (ambientTimer <= 0f)
            {
                StrikeInternal(ignoreGap: false);
                ResetAmbientTimer();
            }
        }

        private void ResetAmbientTimer()
        {
            var state = TargetState;
            if (state == null) return;
            Vector2 range = state.lightning.ambientInterval;
            ambientTimer = Random.Range(Mathf.Max(0.1f, Mathf.Min(range.x, range.y)), Mathf.Max(0.1f, Mathf.Max(range.x, range.y)));
        }

        #endregion

        #region Adapters

        /// <summary>
        /// Connects an adapter. Anything implementing IWeatherAdapter receives the weather each
        /// frame; ILightningAdapter receives strikes; IWindProvider supplies gameplay wind (the
        /// last one registered wins). WeatherAdapter subclasses call this for you.
        /// </summary>
        public void Register(object adapter)
        {
            if (adapter is IWeatherAdapter w && !adapters.Contains(w)) adapters.Add(w);
            if (adapter is ILightningAdapter l && !lightningAdapters.Contains(l)) lightningAdapters.Add(l);
            if (adapter is IWindProvider p) windProvider = p;
        }

        public void Unregister(object adapter)
        {
            if (adapter is IWeatherAdapter w) adapters.Remove(w);
            if (adapter is ILightningAdapter l) lightningAdapters.Remove(l);
            if (adapter is IWindProvider p && windProvider == p) windProvider = null;
        }

        #endregion
    }
}
