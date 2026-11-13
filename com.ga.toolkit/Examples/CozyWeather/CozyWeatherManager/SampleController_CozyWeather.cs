using System.Collections.Generic;
using GAToolkit;
using GAToolkit.Weather;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Sample-only controller for the CozyWeather_Sample scene (core timing/cueing test). Exercises the WeatherManager and the
/// Cozy adapter with the three kinds of trigger GA interactives use:
///
///   Keys    1-4      blend to a weather state (hold Shift for the Sudden Squall transition)
///           Space    manual lightning strike (only allowed in some states)
///           N / M    night cue (storm + 10 pm) / morning (9 am)
///           Q        switch interrupt policy: Interrupt <-> Queue
///           C        clear the queue
///           L        start/stop the timed loop
///   Buttons          the same actions on screen
///   Timer            a TimerManager cycles through the states, like Lyle Gun's levels
///
/// Not library code - this belongs with the sample scene, not with the weather runtime.
///
/// The readout shows exactly what the manager is doing every frame (target, progress per
/// section, queue, clock, wind), and a short log of its events, so timing problems are visible.
/// </summary>
public class SampleController_CozyWeather : MonoBehaviour
{
    [Header("Managers")]
    [SerializeField, Tooltip("The WeatherManager in this scene. Left empty, the scene is searched on Awake.")]
    private WeatherManager weatherManager;

    [SerializeField, Tooltip("Drives the timed loop.")]
    private TimerManager loopTimer;

    [Header("Weather")]
    [SerializeField, Tooltip("States for keys/buttons 1-4, in order. The timed loop cycles through them too.")]
    private WeatherState[] states = new WeatherState[0];

    [SerializeField, Tooltip("Used instead of a state's own transition while Shift is held.")]
    private WeatherTransition squallTransition;

    [SerializeField, Tooltip("Applied by N: a storm at night.")]
    private LevelEnvironmentCue nightCue;

    [SerializeField, Range(0f, 24f), Tooltip("Hour M moves the clock to.")]
    private float morningHour = 9f;

    [SerializeField, Min(0f), Tooltip("Seconds the clock takes to reach morning.")]
    private float morningSeconds = 6f;

    [Header("Buttons (optional)")]
    [SerializeField, Tooltip("One per state, same order as States.")]
    private Button[] stateButtons = new Button[0];
    [SerializeField] private Button strikeButton;
    [SerializeField] private Button nightButton;
    [SerializeField] private Button morningButton;
    [SerializeField] private Button policyButton;
    [SerializeField] private Button clearQueueButton;
    [SerializeField] private Button loopButton;

    [Header("Labels")]
    [SerializeField, Tooltip("Live readout, updated every frame.")]
    private TMP_Text readoutLabel;

    [SerializeField, Tooltip("Recent events (transition started/complete, strikes, requests).")]
    private TMP_Text logLabel;

    private readonly Queue<string> log = new Queue<string>();
    private const int LogLines = 8;
    private int loopIndex = -1;
    private bool looping;

    #region Life Cycle

    void Awake()
    {
        if (weatherManager == null)
            weatherManager = FindAnyObjectByType<WeatherManager>();
    }

    void OnEnable()
    {
        for (int i = 0; i < stateButtons.Length; i++)
        {
            int index = i;
            if (stateButtons[i] != null)
                stateButtons[i].onClick.AddListener(() => RequestState(index, ShiftHeld()));
        }
        if (strikeButton != null) strikeButton.onClick.AddListener(Strike);
        if (nightButton != null) nightButton.onClick.AddListener(Night);
        if (morningButton != null) morningButton.onClick.AddListener(Morning);
        if (policyButton != null) policyButton.onClick.AddListener(TogglePolicy);
        if (clearQueueButton != null) clearQueueButton.onClick.AddListener(ClearQueue);
        if (loopButton != null) loopButton.onClick.AddListener(ToggleLoop);

        if (loopTimer != null) loopTimer.onTimerDone.AddListener(OnLoopTimerDone);

        if (weatherManager != null)
        {
            weatherManager.onTransitionStarted.AddListener(OnStarted);
            weatherManager.onTransitionComplete.AddListener(OnComplete);
            weatherManager.onLightningStrike.AddListener(OnStrike);
        }
    }

    void OnDisable()
    {
        foreach (var b in stateButtons)
            if (b != null) b.onClick.RemoveAllListeners();
        if (strikeButton != null) strikeButton.onClick.RemoveListener(Strike);
        if (nightButton != null) nightButton.onClick.RemoveListener(Night);
        if (morningButton != null) morningButton.onClick.RemoveListener(Morning);
        if (policyButton != null) policyButton.onClick.RemoveListener(TogglePolicy);
        if (clearQueueButton != null) clearQueueButton.onClick.RemoveListener(ClearQueue);
        if (loopButton != null) loopButton.onClick.RemoveListener(ToggleLoop);

        if (loopTimer != null) loopTimer.onTimerDone.RemoveListener(OnLoopTimerDone);

        if (weatherManager != null)
        {
            weatherManager.onTransitionStarted.RemoveListener(OnStarted);
            weatherManager.onTransitionComplete.RemoveListener(OnComplete);
            weatherManager.onLightningStrike.RemoveListener(OnStrike);
        }
    }

    void Update()
    {
        if (weatherManager == null)
            return;

        HandleKeys();
        UpdateReadout();
    }

    #endregion

    #region Actions

    private void RequestState(int index, bool squall)
    {
        if (weatherManager == null || index < 0 || index >= states.Length || states[index] == null)
            return;

        bool willQueue = weatherManager.IsTransitioning && weatherManager.Policy == WeatherManager.InterruptPolicy.Queue;
        if (squall && squallTransition != null)
            weatherManager.SetWeather(states[index], squallTransition);
        else
            weatherManager.SetWeather(states[index]);

        Log($"Request {index + 1}: {states[index].name}{(squall ? " (squall)" : "")}{(willQueue ? " -> queued" : "")}");
    }

    private void Strike()
    {
        bool struck = weatherManager.Strike();
        if (!struck)
            Log(weatherManager.ManualStrikesAllowed ? "Strike blocked: too soon after the last one" : "Strike blocked: this state does not allow manual strikes");
    }

    private void Night()
    {
        if (nightCue == null) return;
        weatherManager.ApplyCue(nightCue);
        Log($"Cue: {nightCue.name}");
    }

    private void Morning()
    {
        weatherManager.SetTimeOfDay(morningHour, morningSeconds);
        Log($"Clock -> {FormatHour(morningHour)} over {morningSeconds:0.#}s");
    }

    private void TogglePolicy()
    {
        weatherManager.Policy = weatherManager.Policy == WeatherManager.InterruptPolicy.Interrupt
            ? WeatherManager.InterruptPolicy.Queue
            : WeatherManager.InterruptPolicy.Interrupt;
        Log($"Policy: {weatherManager.Policy}");
    }

    private void ClearQueue()
    {
        weatherManager.ClearQueue();
        Log("Queue cleared");
    }

    private void ToggleLoop()
    {
        if (loopTimer == null || states.Length == 0) return;

        looping = !looping;
        if (looping)
        {
            OnLoopTimerDone(); // first state right away, then every timer duration
            Log($"Timed loop ON (every {loopTimer.Duration:0.#}s)");
        }
        else
        {
            loopTimer.ResetTimer();
            Log("Timed loop OFF");
        }
    }

    private void OnLoopTimerDone()
    {
        if (!looping) return;
        loopIndex = (loopIndex + 1) % states.Length;
        RequestState(loopIndex, false);
        loopTimer.StartTimer();
    }

    #endregion

    #region Manager events

    private void OnStarted(WeatherState state) => Log($"Started -> {Name(state)}");
    private void OnComplete(WeatherState state) => Log($"<b>Complete: {Name(state)}</b>");
    private void OnStrike() => Log("Lightning!");

    #endregion

    #region Readout

    private void UpdateReadout()
    {
        if (readoutLabel == null) return;

        var w = weatherManager.Current;
        readoutLabel.text =
            $"<b>Target</b>  {Name(weatherManager.TargetState)}   <b>From</b>  {Name(w.From)}\n" +
            $"<b>Transition</b>  {(weatherManager.IsTransitioning ? $"{w.Progress:P0}" : "settled")}" +
            $"   atmos {w.AtmosphereProgress:P0}  water {w.WaterProgress:P0}  precip {w.PrecipitationProgress:P0}\n" +
            $"<b>Policy</b>  {weatherManager.Policy}   <b>Queued</b>  {weatherManager.QueuedCount}   <b>Loop</b>  {(looping ? $"on ({loopTimer.TimeRemaining:0.0}s)" : "off")}\n" +
            $"<b>Clock</b>  {FormatHour(weatherManager.TimeOfDayHours)}   <b>Wind</b>  {weatherManager.WindStrength:0.00}   <b>Manual strikes</b>  {(weatherManager.ManualStrikesAllowed ? "allowed" : "blocked")}\n" +
            $"<b>Values</b>  cloud {w.CloudCover:0.00}  fog {w.FogDensity:0.00}  light x{w.LightMultiplier:0.00}  rain {w.Rain:0.00}  sleet {w.Sleet:0.00}  snow {w.Snow:0.00}  waves {w.WaveIntensity:0.00}";
    }

    private void Log(string message)
    {
        log.Enqueue($"{Time.time,6:0.0}s  {message}");
        while (log.Count > LogLines) log.Dequeue();
        if (logLabel != null) logLabel.text = string.Join("\n", log);
        Debug.Log($"[Cozy Weather Sample] {message}", this);
    }

    private static string Name(WeatherState state) => state != null ? state.name : "-";

    private static string FormatHour(float hours)
    {
        int h = Mathf.FloorToInt(hours) % 24;
        int m = Mathf.FloorToInt((hours - Mathf.Floor(hours)) * 60f);
        return $"{h:00}:{m:00}";
    }

    #endregion

    #region Input

    private void HandleKeys()
    {
        for (int i = 0; i < 4; i++)
            if (NumberPressed(i + 1)) RequestState(i, ShiftHeld());

        if (KeyPressed(KeyCode.Space)) Strike();
        if (KeyPressed(KeyCode.N)) Night();
        if (KeyPressed(KeyCode.M)) Morning();
        if (KeyPressed(KeyCode.Q)) TogglePolicy();
        if (KeyPressed(KeyCode.C)) ClearQueue();
        if (KeyPressed(KeyCode.L)) ToggleLoop();
    }

    // Compiles against whichever input backend the project has active, the same way the
    // toolkit's other samples do.
    private static bool NumberPressed(int number)
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
        {
            Key key = number switch { 1 => Key.Digit1, 2 => Key.Digit2, 3 => Key.Digit3, _ => Key.Digit4 };
            return Keyboard.current[key].wasPressedThisFrame;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.Alpha0 + number);
#else
        return false;
#endif
    }

    private static bool KeyPressed(KeyCode code)
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
        {
            Key key = code switch
            {
                KeyCode.Space => Key.Space,
                KeyCode.N => Key.N,
                KeyCode.M => Key.M,
                KeyCode.Q => Key.Q,
                KeyCode.C => Key.C,
                KeyCode.L => Key.L,
                _ => Key.None,
            };
            return key != Key.None && Keyboard.current[key].wasPressedThisFrame;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(code);
#else
        return false;
#endif
    }

    private static bool ShiftHeld()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
            return Keyboard.current.shiftKey.isPressed;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#else
        return false;
#endif
    }

    #endregion
}

