using System.Collections.Generic;
using GAToolkit.Water;
using GAToolkit.Weather;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Sample-only controller for the StylizedWater3_Sample scene. Shows the water following the weather,
/// floating objects, splashes, wakes and rain ripples.
///
///   Keys    1-4          blend the weather (the bridge's pairing table and the wind pick the sea)
///           Shift + 1-3  set the water state directly (the weather link still applies on top)
///           Space        drop a crate into the water (splash)
///           B            start/stop the boat (wake)
///
/// Not library code - this belongs with the sample scene, not with the water runtime.
/// </summary>
public class SampleController_StylizedWater3 : MonoBehaviour
{
    [Header("Managers")]
    [SerializeField] private WeatherManager weatherManager;
    [SerializeField] private WaterManager waterManager;

    [Header("States")]
    [SerializeField, Tooltip("Weather for keys 1-4.")]
    private WeatherState[] weatherStates = new WeatherState[0];

    [SerializeField, Tooltip("Water for Shift + 1-3.")]
    private WaterState[] waterStates = new WaterState[0];

    [Header("Crates")]
    [SerializeField, Tooltip("Inactive template copied by Space. Needs a Rigidbody and Water Buoyancy.")]
    private GameObject crateTemplate;

    [SerializeField, Min(1)] private int maxCrates = 12;

    [SerializeField, Tooltip("Crates drop around this point.")]
    private Transform dropZone;

    [Header("Boat")]
    [SerializeField] private Rigidbody boat;

    [SerializeField, Tooltip("Point the boat circles.")]
    private Transform boatCentre;

    [SerializeField, Min(1f)] private float boatCircleRadius = 14f;
    [SerializeField, Min(0f)] private float boatThrust = 1.5f;
    [SerializeField] private bool boatRunning = true;

    private readonly Queue<GameObject> crates = new Queue<GameObject>();
    private GUIStyle style;

    void Awake()
    {
        if (weatherManager == null) weatherManager = FindAnyObjectByType<WeatherManager>();
        if (waterManager == null) waterManager = WaterManager.Find();
        if (crateTemplate != null) crateTemplate.SetActive(false);
    }

    void Update()
    {
        HandleKeys();
    }

    void FixedUpdate()
    {
        if (boatRunning) DriveBoat();
    }

    #region Actions

    private void HandleKeys()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return;
        bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;

        Key[] digits = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };
        for (int i = 0; i < digits.Length; i++)
        {
            if (!kb[digits[i]].wasPressedThisFrame) continue;
            if (shift) SetWater(i);
            else SetWeather(i);
        }

        if (kb.spaceKey.wasPressedThisFrame) DropCrate();
        if (kb.bKey.wasPressedThisFrame) boatRunning = !boatRunning;
#endif
    }

    private void SetWeather(int i)
    {
        if (weatherManager != null && i < weatherStates.Length && weatherStates[i] != null)
            weatherManager.SetWeather(weatherStates[i]);
    }

    private void SetWater(int i)
    {
        if (waterManager != null && i < waterStates.Length && waterStates[i] != null)
            waterManager.SetWater(waterStates[i]);
    }

    private void DropCrate()
    {
        if (crateTemplate == null) return;

        Vector3 centre = dropZone != null ? dropZone.position : Vector3.zero;
        Vector2 r = Random.insideUnitCircle * 4f;
        Vector3 at = new Vector3(centre.x + r.x, centre.y + Random.Range(4f, 7f), centre.z + r.y);

        GameObject crate = Instantiate(crateTemplate, at, Random.rotation);
        crate.name = "Crate";
        crate.SetActive(true);
        crates.Enqueue(crate);
        while (crates.Count > maxCrates) Destroy(crates.Dequeue());
    }

    /// <summary>Pushes the boat round in a circle so it leaves a wake.</summary>
    private void DriveBoat()
    {
        if (boat == null) return;

        Vector3 centre = boatCentre != null ? boatCentre.position : Vector3.zero;
        Vector3 offset = boat.position - centre; offset.y = 0f;
        if (offset.sqrMagnitude < 0.01f) offset = Vector3.forward;

        // Head along the circle, steering back towards its edge.
        Vector3 along = Vector3.Cross(Vector3.up, offset.normalized);
        Vector3 correction = -offset.normalized * ((offset.magnitude - boatCircleRadius) * 0.15f);
        Vector3 heading = (along + correction).normalized;

        var buoyancy = boat.GetComponent<WaterBuoyancy>();
        if (buoyancy != null && !buoyancy.InWater) return; // no thrust out of the water

        boat.AddForce(heading * (boatThrust * boat.mass), ForceMode.Force);

        // Turn the bow towards the heading.
        Vector3 forward = boat.transform.forward; forward.y = 0f;
        float turn = Vector3.SignedAngle(forward, heading, Vector3.up);
        boat.AddTorque(Vector3.up * (turn * 0.05f * boat.mass), ForceMode.Force);
    }

    #endregion

    #region Readout

    void OnGUI()
    {
        if (style == null)
            style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, richText = true, padding = new RectOffset(10, 10, 8, 8) };

        string weather = weatherManager != null && weatherManager.TargetState != null ? weatherManager.TargetState.name : "-";
        string water = waterManager != null && waterManager.TargetState != null ? waterManager.TargetState.name : "-";
        ResolvedWater w = waterManager != null ? waterManager.Current : default;
        float wind = weatherManager != null ? weatherManager.WindStrength : 0f;

        string text =
            "<b>GA Water Sample</b>\n" +
            "1-4  weather     Shift+1-3  water\n" +
            "Space  drop crate     B  boat " + (boatRunning ? "(on)" : "(off)") + "\n\n" +
            $"Weather: {weather}" + (weatherManager != null && weatherManager.IsTransitioning ? "  (blending)" : "") + "\n" +
            $"Water state: {water}" + (waterManager != null && waterManager.IsTransitioning ? "  (blending)" : "") + "\n" +
            $"Wind: {wind:0.00}\n" +
            $"Wave height: {w.WaveHeight:0.00}   Foam: {w.FoamAmount:0.00}\n" +
            $"Rain ripples: {w.RainRipples:0.00}";

        GUI.Box(new Rect(12, 12, 360, 190), text, style);
    }

    #endregion
}
