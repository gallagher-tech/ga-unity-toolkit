using System;
using GAToolkit.Water;
using GAToolkit.Weather;
using UnityEngine;

/// <summary>
/// Sample-only controller for ComboCozyWeatherStylizedWater3_SampleB: one on-screen button per
/// weather. COZY draws the sky and precipitation; the weather-water bridge picks the sea for
/// each weather and scales the waves with its wind. A boat circles the bay so the water's motion
/// is easy to see.
///
/// Not library code - this belongs with the sample scene.
/// </summary>
public class SampleController_ComboCozyWeatherStylizedWater3B : MonoBehaviour
{
    [Serializable]
    public class WeatherButton
    {
        public string label = "Weather";
        public WeatherState weather;
    }

    [Header("Managers")]
    [SerializeField] private WeatherManager weatherManager;
    [SerializeField] private WaterManager waterManager;

    [Header("Weathers")]
    [SerializeField] private WeatherButton[] weathers = new WeatherButton[0];
    [SerializeField, Min(0)] private int startWeather = 0;

    [Header("Boat")]
    [SerializeField] private Rigidbody boat;

    [SerializeField, Tooltip("Point the boat circles.")]
    private Transform boatCentre;

    [SerializeField, Min(1f)] private float boatCircleRadius = 14f;
    [SerializeField, Min(0f)] private float boatThrust = 1.5f;

    private int selected = -1;
    private GUIStyle panelStyle, textStyle, buttonStyle, selectedStyle;

    void Awake()
    {
        if (weatherManager == null) weatherManager = FindAnyObjectByType<WeatherManager>();
        if (waterManager == null) waterManager = WaterManager.Find();
    }

    void Start()
    {
        if (weathers.Length == 0) return;
        selected = Mathf.Clamp(startWeather, 0, weathers.Length - 1);
        if (weatherManager != null && weathers[selected].weather != null)
            weatherManager.SetWeatherImmediate(weathers[selected].weather);
    }

    public void SetWeather(int i)
    {
        if (i < 0 || i >= weathers.Length || weathers[i].weather == null || weatherManager == null) return;
        selected = i;
        weatherManager.SetWeather(weathers[i].weather);
    }

    void FixedUpdate() => DriveBoat();

    /// <summary>Pushes the boat round in a circle so it rides the waves and leaves a wake.</summary>
    private void DriveBoat()
    {
        if (boat == null) return;
        var buoyancy = boat.GetComponent<WaterBuoyancy>();
        if (buoyancy != null && !buoyancy.InWater) return;

        Vector3 centre = boatCentre != null ? boatCentre.position : Vector3.zero;
        Vector3 offset = boat.position - centre; offset.y = 0f;
        if (offset.sqrMagnitude < 0.01f) offset = Vector3.forward;

        Vector3 along = Vector3.Cross(Vector3.up, offset.normalized);
        Vector3 correction = -offset.normalized * ((offset.magnitude - boatCircleRadius) * 0.15f);
        Vector3 heading = (along + correction).normalized;
        boat.AddForce(heading * (boatThrust * boat.mass), ForceMode.Force);

        Vector3 forward = boat.transform.forward; forward.y = 0f;
        float turn = Vector3.SignedAngle(forward, heading, Vector3.up);
        boat.AddTorque(Vector3.up * (turn * 0.05f * boat.mass), ForceMode.Force);
    }

    #region On-screen buttons

    void OnGUI()
    {
        float scale = Mathf.Max(0.75f, Screen.height / 1080f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        float w = Screen.width / scale, h = Screen.height / scale;
        Styles();

        // Readout.
        string weather = weatherManager != null && weatherManager.TargetState != null ? weatherManager.TargetState.name : "-";
        string water = waterManager != null && waterManager.TargetState != null ? waterManager.TargetState.name : "-";
        float wind = weatherManager != null ? weatherManager.WindStrength : 0f;
        ResolvedWater rw = waterManager != null ? waterManager.Current : default;
        string text =
            $"Weather: {(selected >= 0 ? weathers[selected].label : weather)}" +
            (weatherManager != null && weatherManager.IsTransitioning ? "  (changing)" : "") + "\n" +
            $"Sea: {water}   Wind: {wind * 100f:0}%\n" +
            $"Wave height: {rw.WaveHeight:0.00}   Rain ripples: {rw.RainRipples:0.00}";
        float tw = Mathf.Min(460f, w - 32f);
        GUI.Box(new Rect(16, 16, tw, 100), GUIContent.none, panelStyle);
        GUI.Label(new Rect(30, 26, tw - 28, 84), text, textStyle);

        // Weather buttons along the bottom.
        int n = weathers.Length;
        float gap = 12f, bh = 56f;
        float bw = Mathf.Min(200f, (w - 32f - (n - 1) * gap) / Mathf.Max(1, n));
        float x = (w - (n * bw + (n - 1) * gap)) * 0.5f, y = h - bh - 24f;
        for (int i = 0; i < n; i++)
        {
            if (GUI.Button(new Rect(x, y, bw, bh), weathers[i].label, i == selected ? selectedStyle : buttonStyle))
                SetWeather(i);
            x += bw + gap;
        }
        GUI.matrix = Matrix4x4.identity;
    }

    private void Styles()
    {
        if (panelStyle != null) return;
        var dark = new Texture2D(1, 1); dark.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.55f)); dark.Apply();
        var light = new Texture2D(1, 1); light.SetPixel(0, 0, new Color(1f, 1f, 1f, 0.85f)); light.Apply();
        var lighter = new Texture2D(1, 1); lighter.SetPixel(0, 0, new Color(1f, 1f, 1f, 0.95f)); lighter.Apply();

        panelStyle = new GUIStyle(GUI.skin.box);
        panelStyle.normal.background = dark;
        textStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, wordWrap = true, alignment = TextAnchor.UpperLeft };
        textStyle.normal.textColor = Color.white;

        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 18, wordWrap = true };
        buttonStyle.normal.background = buttonStyle.hover.background = dark;
        buttonStyle.active.background = light;
        buttonStyle.normal.textColor = buttonStyle.hover.textColor = Color.white;
        buttonStyle.active.textColor = Color.black;
        selectedStyle = new GUIStyle(buttonStyle) { fontStyle = FontStyle.Bold };
        selectedStyle.normal.background = selectedStyle.hover.background = lighter;
        selectedStyle.normal.textColor = selectedStyle.hover.textColor = Color.black;
    }

    #endregion
}
