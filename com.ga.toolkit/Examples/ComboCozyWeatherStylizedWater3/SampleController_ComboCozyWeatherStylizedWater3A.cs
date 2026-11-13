using System;
using GAToolkit.Water;
using GAToolkit.Weather;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Sample-only controller for ComboCozyWeatherStylizedWater3_SampleA: a three-phase story told
/// with COZY weather and Stylized Water 3. The phase buttons live in the scene's Canvas and call
/// SetPhase(0/1/2). Each phase blends to its weather (the weather-water bridge picks the sea) and
/// changes how the ship behaves:
///
///   Phase A  a gale off the beach - the ship holds station, bow into the wind (see the wind arrow).
///   Phase B  the storm worsens - wind and waves push the ship around; other ships appear.
///   Phase C  rain turns to snow - the ship sails a slow loop out into the white and back.
///
/// Not library code - this belongs with the sample scene.
/// </summary>
public class SampleController_ComboCozyWeatherStylizedWater3A : MonoBehaviour
{
    public enum ShipMotion
    {
        [Tooltip("Stay near the anchor point, bow turned into the wind.")]
        HoldIntoWind,
        [Tooltip("Loosely tethered: wind and waves slowly push the ship around.")]
        DriftWithStorm,
        [Tooltip("Sail a slow loop away from the beach and back, in and out of view.")]
        SailOutAndBack,
    }

    [Serializable]
    public class Phase
    {
        public string title = "Phase";
        [TextArea(2, 5)] public string story = "";
        public WeatherState weather;
        public ShipMotion shipMotion = ShipMotion.HoldIntoWind;
        [Tooltip("Show the other ships in this phase.")]
        public bool showOtherShips;
    }

    [Header("Managers")]
    [SerializeField] private WeatherManager weatherManager;
    [SerializeField] private WaterManager waterManager;

    [Header("Story")]
    [SerializeField] private Phase[] phases = new Phase[0];
    [SerializeField, Min(0)] private int startPhase = 0;

    [Header("UI (in the scene's Canvas)")]
    [SerializeField] private TMP_Text phaseTitle;
    [SerializeField] private TMP_Text phaseStory;
    [SerializeField, Tooltip("Points up when the wind blows away from the camera.")]
    private RectTransform windArrow;
    [SerializeField] private TMP_Text windLabel;
    [SerializeField, Tooltip("One per phase, in order. Their On Click calls SetPhase; this only highlights the current one.")]
    private Image[] phaseButtons = new Image[0];
    [SerializeField] private Color buttonColor = new Color(0f, 0f, 0f, 0.55f);
    [SerializeField] private Color selectedButtonColor = new Color(0.95f, 0.95f, 0.95f, 0.95f);

    [Header("Painting look (optional)")]
    [SerializeField, Tooltip("The camera's Painterly Camera (any component works: the button turns it on and off).")]
    private Behaviour paintingLook;
    [SerializeField] private Image paintingButton;
    [SerializeField] private TMP_Text paintingLabel;

    [Header("Ship")]
    [SerializeField] private Rigidbody ship;

    [SerializeField, Tooltip("Where the ship holds station. Defaults to its start position.")]
    private Transform shipAnchor;

    [SerializeField, Tooltip("Ships that appear in phases with Show Other Ships on.")]
    private Rigidbody[] otherShips = new Rigidbody[0];

    [SerializeField, Min(0f), Tooltip("How firmly the ship is pulled back to its anchor when holding.")]
    private float holdStrength = 0.3f;

    [SerializeField, Min(0f), Tooltip("Push from the wind at full strength (m/s²). Small values read as heavy ships.")]
    private float windPush = 0.35f;

    [SerializeField, Min(0.1f), Tooltip("Seconds over which the ships respond to changes in the wind (gusts are smoothed out).")]
    private float windSmoothing = 4f;

    [SerializeField, Min(0.5f), Tooltip("Top speed of any ship (m/s).")]
    private float maxShipSpeed = 2.5f;

    [SerializeField, Min(1f), Tooltip("How far out the ship sails in Phase C, in metres.")]
    private float sailOutDistance = 45f;

    [SerializeField, Min(10f), Tooltip("Seconds for one loop out and back in Phase C.")]
    private float sailLoopSeconds = 90f;

    private int phase = -1;
    private float phaseTime;
    private Vector3 shipHome;
    private Vector3 smoothedWind;
    private Vector3[] otherHomes;
    private Quaternion[] otherRotations;

    void Awake()
    {
        if (weatherManager == null) weatherManager = FindAnyObjectByType<WeatherManager>();
        if (waterManager == null) waterManager = WaterManager.Find();

        if (ship != null) shipHome = shipAnchor != null ? shipAnchor.position : ship.position;
        otherHomes = new Vector3[otherShips.Length];
        otherRotations = new Quaternion[otherShips.Length];
        for (int i = 0; i < otherShips.Length; i++)
        {
            if (otherShips[i] == null) continue;
            otherHomes[i] = otherShips[i].position;
            otherRotations[i] = otherShips[i].rotation;
        }
    }

    void Start()
    {
        // Open on the first phase without a long blend.
        SetPhase(Mathf.Clamp(startPhase, 0, Mathf.Max(0, phases.Length - 1)), immediate: true);
        smoothedWind = RawWind();
        UpdatePaintingButton();
    }

    /// <summary>Called by the Painting button's On Click: turns the painting look on or off.</summary>
    public void TogglePaintingLook()
    {
        if (paintingLook == null) return;
        paintingLook.enabled = !paintingLook.enabled;
        UpdatePaintingButton();
    }

    private void UpdatePaintingButton()
    {
        bool on = paintingLook != null && paintingLook.enabled;
        if (paintingLabel != null) paintingLabel.text = paintingLook == null ? "Painting: -" : on ? "Painting: On" : "Painting: Off";
        if (paintingButton != null) paintingButton.color = on ? selectedButtonColor : buttonColor;
        if (paintingLabel != null) paintingLabel.color = on ? Color.black : Color.white;
    }

    /// <summary>Called by the phase buttons' On Click (0 = Phase A, 1 = B, 2 = C).</summary>
    public void SetPhase(int index) => SetPhase(index, false);

    private void SetPhase(int index, bool immediate)
    {
        if (index < 0 || index >= phases.Length) return;
        if (!immediate && index == phase) return;
        phase = index;
        phaseTime = 0f;
        var p = phases[index];

        if (weatherManager != null && p.weather != null)
        {
            if (immediate) weatherManager.SetWeatherImmediate(p.weather);
            else weatherManager.SetWeather(p.weather);
        }

        for (int i = 0; i < otherShips.Length; i++)
        {
            var s = otherShips[i];
            if (s == null || s.gameObject.activeSelf == p.showOtherShips) continue;
            if (p.showOtherShips)
            {
                // Bring them back where they started, so they don't pop in mid-drift.
                s.transform.SetPositionAndRotation(otherHomes[i], otherRotations[i]);
                s.linearVelocity = Vector3.zero;
                s.angularVelocity = Vector3.zero;
            }
            s.gameObject.SetActive(p.showOtherShips);
        }

        if (phaseTitle != null) phaseTitle.text = p.title;
        if (phaseStory != null) phaseStory.text = p.story;
        for (int i = 0; i < phaseButtons.Length; i++)
        {
            if (phaseButtons[i] == null) continue;
            phaseButtons[i].color = i == index ? selectedButtonColor : buttonColor;
            var label = phaseButtons[i].GetComponentInChildren<TMP_Text>();
            if (label != null) label.color = i == index ? Color.black : Color.white;
        }
    }

    void Update() => UpdateWindReadout();

    #region Ship motion

    void FixedUpdate()
    {
        if (phase < 0 || phase >= phases.Length) return;
        phaseTime += Time.fixedDeltaTime;

        // Smooth the wind so gusts and direction changes don't jerk the ships about.
        smoothedWind = Vector3.Lerp(smoothedWind, RawWind(), 1f - Mathf.Exp(-Time.fixedDeltaTime / windSmoothing));
        Vector3 push = smoothedWind * windPush;
        Vector3 intoWind = -smoothedWind;
        var p = phases[phase];

        if (ship != null)
        {
            switch (p.shipMotion)
            {
                case ShipMotion.HoldIntoWind:
                    Steer(ship, shipHome, holdStrength, 1.0f, push * 0.3f, intoWind);
                    break;
                case ShipMotion.DriftWithStorm:
                    Steer(ship, shipHome, holdStrength * 0.15f, 0.8f, push, intoWind);
                    break;
                case ShipMotion.SailOutAndBack:
                    SailLoop(out Vector3 target, out Vector3 tangent);
                    Steer(ship, target, holdStrength, 1.0f, push * 0.3f, tangent);
                    break;
            }
        }

        for (int i = 0; i < otherShips.Length; i++)
        {
            var s = otherShips[i];
            if (s != null && s.gameObject.activeInHierarchy)
                Steer(s, otherHomes[i], holdStrength * 0.15f, 0.8f, push, intoWind);
        }
    }

    /// <summary>Flat wind direction times its 0-1 strength.</summary>
    private Vector3 RawWind()
    {
        if (weatherManager == null) return Vector3.zero;
        Vector3 dir = weatherManager.WindDirection; dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return Vector3.zero;
        return dir.normalized * weatherManager.WindStrength;
    }

    /// <summary>
    /// A point moving round a long, slow loop: from the anchor straight out to sea and back
    /// round the other side, so the ship never has to turn on the spot.
    /// </summary>
    private void SailLoop(out Vector3 target, out Vector3 tangent)
    {
        Vector3 away = AwayFromBeach();
        Vector3 side = Vector3.Cross(Vector3.up, away);
        float r1 = sailOutDistance * 0.5f, r2 = Mathf.Max(6f, sailOutDistance * 0.2f);
        float a = Mathf.PI + phaseTime / sailLoopSeconds * Mathf.PI * 2f; // starts at the anchor
        Vector3 centre = shipHome + away * r1;
        target = centre + away * (r1 * Mathf.Cos(a)) + side * (r2 * Mathf.Sin(a));
        tangent = -away * (r1 * Mathf.Sin(a)) + side * (r2 * Mathf.Cos(a));
    }

    private Vector3 AwayFromBeach()
    {
        var cam = Camera.main;
        Vector3 away = cam != null ? cam.transform.forward : Vector3.back;
        away.y = 0f;
        return away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.back;
    }

    /// <summary>
    /// Gently pulls a ship towards a point (a damped spring, capped so a far target never yanks
    /// it), adds a push (wind), limits its speed, and slowly turns its bow towards a heading.
    /// Nothing happens out of the water.
    /// </summary>
    private void Steer(Rigidbody body, Vector3 target, float spring, float damping, Vector3 push, Vector3 heading)
    {
        var buoyancy = body.GetComponent<WaterBuoyancy>();
        if (buoyancy != null && !buoyancy.InWater) return;

        Vector3 offset = Vector3.ClampMagnitude(Flat(target - body.position), 6f);
        Vector3 velocity = Flat(body.linearVelocity);
        Vector3 accel = offset * spring - velocity * damping + push;
        if (velocity.magnitude > maxShipSpeed) accel -= velocity.normalized * (velocity.magnitude - maxShipSpeed) * 2f;
        body.AddForce(accel, ForceMode.Acceleration);

        heading = Flat(heading);
        if (heading.sqrMagnitude < 0.0001f) return;
        float turn = Vector3.SignedAngle(Flat(body.transform.forward), heading, Vector3.up);
        float yawRate = body.angularVelocity.y;
        body.AddTorque(Vector3.up * (turn * 0.004f - yawRate * 1.2f), ForceMode.Acceleration);
    }

    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    #endregion

    #region Wind readout

    private void UpdateWindReadout()
    {
        if (weatherManager == null) return;
        if (windLabel != null) windLabel.text = $"Wind {weatherManager.WindStrength * 100f:0}%";

        var cam = Camera.main;
        if (windArrow == null || cam == null) return;
        Vector3 dir = Flat(weatherManager.WindDirection), fwd = Flat(cam.transform.forward);
        if (dir.sqrMagnitude < 0.0001f || fwd.sqrMagnitude < 0.0001f) return;

        // Clockwise from above = to the right on screen; UI rotations are anticlockwise.
        float angle = Vector3.SignedAngle(fwd, dir, Vector3.up);
        windArrow.localRotation = Quaternion.Euler(0f, 0f, -angle);
        windArrow.localScale = Vector3.one * (0.6f + 0.4f * weatherManager.WindStrength);
    }

    #endregion
}
