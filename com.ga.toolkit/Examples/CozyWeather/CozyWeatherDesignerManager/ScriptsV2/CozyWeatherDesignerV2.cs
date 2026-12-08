using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DistantLands.Cozy;
using DistantLands.Cozy.Data;
using GAToolkit.Examples.DesignerKit;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>
    /// Weather designer V2 (experiment). Press Play and customise the scene's sky on screen, one
    /// part at a time - no COZY weather profiles, no states yet.
    ///
    /// Toolbar windows (drag by the title, resize from the corner):
    /// - Sun: where the sun travels (compass direction, noon height), the sun and moon discs.
    /// - Sky: sky colours, lighting, fog, night sky, sky grade, sky textures.
    /// - Clouds: style, how much of each cloud layer, colours, shading, shape, motion, textures.
    /// - Elements: rain, snow, wind, lightning.
    /// Timeline (bottom): scrub, play and jump through the day.
    ///
    /// Each control changes exactly one thing. Colours and many values can be "All day" (one
    /// value) or "By time" (they change through the day: editing one sets it for the time on the
    /// timeline). Everything is edited on a copy; Save writes it to an environment asset.
    /// Keys: H hides the UI. Hold the right mouse button and move to look around.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Cozy Weather Designer V2")]
    [DefaultExecutionOrder(100)] // after the driver has built its working copy
    public class CozyWeatherDesignerV2 : MonoBehaviour
    {
        #region Inspector

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private CozyEnvironmentDriver driver;

        [SerializeField, Tooltip("Where environments are saved. Assets inside packages are never overwritten.")]
        private string saveFolder = "Assets/Weather Designer/Environments";

        [SerializeField, Tooltip("Textures offered for the sky and clouds. In the editor, COZY's own textures are added automatically.")]
        private List<Texture> textureLibrary = new List<Texture>();

        [SerializeField, Tooltip("Hold the right mouse button to look around.")]
        private bool cameraLook = true;

        [SerializeField, Min(0.01f)] private float lookSensitivity = 0.15f;

        #endregion

        #region State

        private Canvas canvas;
        private DesignerWindow sunWindow, skyWindow, cloudsWindow, elementsWindow, timelineWindow;
        private Button speedButton;
        private List<string> speedNames;
        private readonly Dictionary<DesignerWindow, List<Action<bool>>> refreshers = new Dictionary<DesignerWindow, List<Action<bool>>>();
        private DesignerWindow building;
        private float nextRefresh;

        private TextMeshProUGUI statusLabel, timeLabel, sunTimesLabel;
        private RectTransform riseMarker, setMarker;
        private TMP_InputField saveAsField;
        private Slider timeSlider;
        private Button playButton;
        private static readonly float[] Speeds = { 0.05f, 0.1f, 0.25f, 0.5f, 1f, 2f, 4f };

        private float yaw, pitch;

        // The "By time" editors: one day palette for colours, one graph for a number.
        private readonly List<DayValue> dayValues = new List<DayValue>();
        private DayPalette palette;
        private DayGraph graph;

        private CozyEnvironment Env => driver.Working;
        private AtmosphereProfile Atmo => driver.Working.atmosphere;
        /// <summary>Where day-changing values are read and keyed: the sun's position on its path, not the clock.</summary>
        private float Day => driver.SunPosition;

        // Hosted: the combined weather + water designer owns the canvas, saving, the status line and the camera.
        private Canvas hostCanvas;
        private float hostToolbarY;
        private float hostWindowsTop;
        private Action<string> hostStatus;
        private bool Hosted => hostCanvas != null;

        #endregion

        #region Hosting

        /// <summary>
        /// Called by a host designer before Start: this designer then builds into the host's canvas, puts
        /// its tabs on a toolbar row at <paramref name="toolbarY"/> (no New / Save / status of its own),
        /// leaves the camera to the host and reports messages through <paramref name="status"/>.
        /// </summary>
        public void Host(Canvas canvas, float toolbarY, Action<string> status, float windowsTop = -1f)
        {
            hostCanvas = canvas;
            hostToolbarY = toolbarY;
            hostWindowsTop = windowsTop >= 0f ? windowsTop : toolbarY + 46f;
            hostStatus = status;
        }

        /// <summary>For a host: re-reads every row (after New or loading).</summary>
        public void RefreshEverything() => RefreshAll();

        #endregion

        #region Life cycle

        void Start()
        {
            if (driver == null) driver = FindAnyObjectByType<CozyEnvironmentDriver>();
            if (driver == null || driver.Working == null || driver.Working.atmosphere == null)
            {
                Debug.LogError("[Weather Designer V2] Needs a Cozy Environment Driver (with a COZY sphere) in the scene.", this);
                enabled = false;
                return;
            }

            FillTextureLibrary();

            DesignerUI.EnsureEventSystem();
            if (Hosted) canvas = hostCanvas;
            else
            {
                canvas = DesignerUI.CreateCanvas("Weather Designer V2 UI", transform);
                ColorPicker.Canvas = canvas.transform;
                Tooltip.Canvas = canvas.transform;
            }

            BuildToolbar();
            BuildTimeline();
            BuildSunWindow();
            BuildSkyWindow();
            BuildCloudsWindow();
            BuildElementsWindow();
            // Everything starts closed: a tab is the first click.
            foreach (var w in new[] { sunWindow, skyWindow, cloudsWindow, elementsWindow })
                w.SetVisible(false);
            if (Hosted)
            {
                // Below the host's extra toolbar rows (the timeline stays at the bottom).
                float drop = hostWindowsTop - 56f;
                foreach (var w in new[] { sunWindow, skyWindow, cloudsWindow, elementsWindow })
                {
                    w.Rect.anchoredPosition += new Vector2(0f, -drop);
                    w.Rect.sizeDelta -= new Vector2(0f, drop);
                }
            }
            palette = DayPalette.Create(canvas.transform, driver, dayValues.Where(v => v.IsColor).ToList(), RefreshAll);
            graph = DayGraph.Create(canvas.transform, driver);
            if (Hosted) palette.WindowRect.anchoredPosition += new Vector2(0f, -(hostWindowsTop - 56f)); // still fits above the timeline

            var cam = Camera.main;
            if (cam != null)
            {
                var e = cam.transform.eulerAngles;
                yaw = e.y;
                pitch = e.x > 180f ? e.x - 360f : e.x;
            }
        }

        void Update()
        {
            if (canvas == null) return;

            var keyboard = Keyboard.current;
            if (!Hosted && keyboard != null && keyboard.hKey.wasPressedThisFrame && !AnyInputFocused())
                canvas.enabled = !canvas.enabled;

            UpdateCamera();
            UpdateTimeline();
            UpdateSpeed();

            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.15f;
                RefreshVisible(false);
            }
            foreach (var slots in slotLists) if (slots.rebuild) BuildSlots(slots);
        }

        private void RefreshVisible(bool everything)
        {
            foreach (var pair in refreshers)
                if (pair.Key.Visible)
                    foreach (var r in pair.Value) r(everything);
        }

        private void RefreshAll()
        {
            // The timeline is not a tab, so its speed button is refreshed here.
            if (speedButton != null) DesignerUI.SetButtonText(speedButton, speedNames[Mathf.Max(0, Array.IndexOf(Speeds, Env.hoursPerSecond))]);
            foreach (var list in refreshers.Values)
                foreach (var r in list) r(true);
        }

        private void OnRefresh(Action<bool> refresh)
        {
            if (!refreshers.TryGetValue(building, out var list)) refreshers[building] = list = new List<Action<bool>>();
            list.Add(refresh);
        }

        // Rows that otherwise only read their value once when built: these
        // re-read it on a full refresh (New, or after loading).
        private ChoiceRow Refreshed<T>(ChoiceRow row, Func<T> get) where T : struct, Enum
        {
            var values = (T[])Enum.GetValues(typeof(T));
            OnRefresh(all => { if (all) row.Set(Mathf.Max(0, Array.IndexOf(values, get()))); });
            return row;
        }

        private ChoiceRow RefreshedIndex(ChoiceRow row, Func<int> get)
        {
            OnRefresh(all => { if (all) row.Set(Mathf.Clamp(get(), 0, row.Options.Count - 1)); });
            return row;
        }

        private Toggle Refreshed(Toggle toggle, Func<bool> get)
        {
            OnRefresh(all => { if (all) toggle.SetIsOnWithoutNotify(get()); });
            return toggle;
        }

        private static bool AnyInputFocused()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            var selected = es != null ? es.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<TMP_InputField>() != null;
        }

        private void UpdateCamera()
        {
            var mouse = Mouse.current;
            var cam = Camera.main;
            if (Hosted || !cameraLook || mouse == null || cam == null) return; // hosted: the water designer flies the camera
            if (mouse.rightButton.wasPressedThisFrame && DesignerUI.PointerOverUI) return;
            if (!mouse.rightButton.isPressed) return;

            Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
            yaw += d.x;
            pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
            cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        private void Status(string text)
        {
            if (hostStatus != null) hostStatus(text);
            else if (statusLabel != null) statusLabel.text = text;
        }

        #endregion

        #region Toolbar

        private void BuildToolbar()
        {
            var bar = DesignerUI.NewRect("Toolbar", canvas.transform);
            bar.anchorMin = bar.anchorMax = new Vector2(0f, 1f);
            bar.pivot = new Vector2(0f, 1f);
            bar.anchoredPosition = new Vector2(10f, Hosted ? -hostToolbarY : -10f);
            bar.sizeDelta = new Vector2(1900f, 36f);
            DesignerUI.AddImage(bar.gameObject, DesignerUI.Style.TitleBar);
            var row = DesignerUI.Row(bar, "Buttons", 4f);
            DesignerUI.Stretch(row, 4f, 4f, 4f, 4f);

            if (Hosted) DesignerUI.Label(row, "Weather", 80f, DesignerUI.Style.TextDim);
            DesignerUI.Button(row, "Sun", () => sunWindow.Toggle(), 100f);
            DesignerUI.Button(row, "Sky", () => skyWindow.Toggle(), 100f);
            DesignerUI.Button(row, "Clouds", () => cloudsWindow.Toggle(), 100f);
            DesignerUI.Button(row, "Elements", () => elementsWindow.Toggle(), 100f);
            DesignerUI.Label(row, "", 20f);
            if (Hosted)
            {
                // The host has New, Save and the status line; the weather row keeps the speed readout.
                statusLabel = null;
                var spacer = DesignerUI.Label(row, "", 10f);
                DesignerUI.Layout(spacer, flexibleWidth: 1f);
                BuildSpeedLabel(row);
                return;
            }
            // New throws away unsaved edits, so it asks first.
            var newButton = DesignerUI.Button(row, "New", () => ConfirmDialog.Show(canvas.transform, "Start a new environment?",
                "Any changes you haven't saved will be lost. Your saved environments won't be changed.\n\n" +
                "When Play stops, this scene will start new each time until you save one.",
                "Start new", () =>
                {
                    driver.StartNew();
                    EnvironmentSaving.MarkNew();
                    RefreshAll();
                    Status("New environment (not saved yet). Save to keep it.");
                }), 80f);
            Tooltip.Add(newButton.gameObject, null, "Start a new environment from scratch, as if the scene had none saved. " +
                "Asks first; your saved environments aren't changed.");
            DesignerUI.Button(row, "Save", () => Status(EnvironmentSaving.Save(driver, saveFolder, null)), 80f, DesignerUI.Style.AccentDim);
            saveAsField = DesignerUI.InputField(row, "", "New name...", null, null, 180f);
            DesignerUI.Button(row, "Save As", () =>
            {
                if (string.IsNullOrWhiteSpace(saveAsField.text)) { Status("Type a name for Save As."); return; }
                Status(EnvironmentSaving.Save(driver, saveFolder, saveAsField.text));
            }, 80f);
            DesignerUI.Label(row, "", 20f);
            statusLabel = DesignerUI.Text(row, driver.Source != null ? "Editing " + driver.Source.name : "Editing the scene's sky (not saved yet)",
                DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            DesignerUI.Layout(statusLabel, flexibleWidth: 1f);
            BuildSpeedLabel(row);

            DesignerUI.Label(row, "", 10f);
            DesignerUI.Label(row, "H: hide UI    Right mouse: look", 230f, DesignerUI.Style.TextDim);
        }

        /// <summary>Speed readout: green when smooth; amber and naming the heaviest effect when slow. Click = open Elements.</summary>
        private void BuildSpeedLabel(RectTransform row)
        {
            speedLabel = DesignerUI.Text(row, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            speedLabel.alignment = TextAlignmentOptions.MidlineRight;
            DesignerUI.Layout(speedLabel, preferredWidth: 380f);
            speedLabel.raycastTarget = true;
            speedLabel.gameObject.AddComponent<Button>().onClick.AddListener(() => elementsWindow.SetVisible(true));
            Tooltip.Add(speedLabel.gameObject, null,
                "How smoothly the scene is running, measured in the Editor; a finished build runs faster. " +
                "When it's slow, it names the effect with the most particles. Click to open Elements, where each effect's " +
                "Performance section shows its live count.");
        }

        private TextMeshProUGUI speedLabel;
        private float speedTime;
        private int speedFrames;
        private const float SlowFps = 30f;
        private const int BusyParticles = 10000;

        /// <summary>Updates the toolbar's speed readout twice a second.</summary>
        private void UpdateSpeed()
        {
            if (speedLabel == null) return;
            speedTime += Time.unscaledDeltaTime;
            speedFrames++;
            if (speedTime < 0.5f) return;
            float fps = speedFrames / speedTime;
            speedTime = 0f;
            speedFrames = 0;

            const string smooth = "#5DCAA5", slow = "#EF9F27";
            if (fps >= SlowFps)
            {
                speedLabel.text = $"<color={smooth}>Smooth</color> · {fps:0} fps";
                return;
            }
            string heaviest = driver.HeaviestEffect(out int total);
            speedLabel.text = $"<color={slow}>Slow · {fps:0} fps" +
                              (heaviest != null && total >= 1000 ? $" · {heaviest} is the heaviest effect" : "") + "</color>";
        }

        #endregion

        #region Timeline

        private void BuildTimeline()
        {
            timelineWindow = DesignerWindow.Create(canvas.transform, "Time of day", new Vector2(10f, 950f), new Vector2(1900f, 120f), scroll: false, closable: false);
            var c = timelineWindow.Content;

            var top = DesignerUI.Row(c, "Controls");
            playButton = DesignerUI.Button(top, "Play", () => driver.TimeRunning = !driver.TimeRunning, 80f);

            speedNames = Speeds.Select(s => $"{s:0.##} hours / sec").ToList();
            int speedIndex = Mathf.Max(0, Array.IndexOf(Speeds, Env.hoursPerSecond));
            DesignerUI.Label(top, "Speed", 50f);
            speedButton = DesignerUI.Button(top, speedNames[speedIndex], null, 150f);
            speedButton.onClick.AddListener(() => PopupMenu.Show((RectTransform)speedButton.transform, speedNames,
                Mathf.Max(0, Array.IndexOf(Speeds, Env.hoursPerSecond)), i =>
                {
                    Env.hoursPerSecond = Speeds[i];
                    DesignerUI.SetButtonText(speedButton, speedNames[i]);
                }));

            timeLabel = DesignerUI.Label(top, "12:00", 70f);
            timeLabel.fontSize = 18f;
            timeLabel.fontStyle = FontStyles.Bold;

            // Sunrise and sunset are where the sun meets the horizon (COZY can shift them from 6:00 / 18:00).
            DesignerUI.Button(top, "Midnight", () => driver.TimeOfDay = 0f, 90f);
            DesignerUI.Button(top, "Sunrise", () => { driver.GetSunTimes(out var rise, out _); driver.TimeOfDay = rise; }, 90f);
            DesignerUI.Button(top, "Noon", () => { driver.GetSunTimes(out var rise, out var set); driver.TimeOfDay = (rise + set) * 0.5f; }, 90f);
            DesignerUI.Button(top, "Sunset", () => { driver.GetSunTimes(out _, out var set); driver.TimeOfDay = set; }, 90f);
            sunTimesLabel = DesignerUI.Label(top, "", 320f, DesignerUI.Style.TextDim);

            var track = DesignerUI.NewRect("Track", c);
            DesignerUI.Layout(track, minHeight: 44f, preferredHeight: 44f);
            timeSlider = DesignerUI.Slider(track, 0f, 24f, driver.TimeOfDay, v => driver.TimeOfDay = Mathf.Min(v, 23.999f));
            var sr = (RectTransform)timeSlider.transform;
            sr.anchorMin = new Vector2(0f, 1f);
            sr.anchorMax = new Vector2(1f, 1f);
            sr.pivot = new Vector2(0.5f, 1f);
            sr.sizeDelta = new Vector2(0f, 26f);
            sr.anchoredPosition = Vector2.zero;
            Destroy(timeSlider.GetComponent<LayoutElement>());

            // Sunrise and sunset markers on the track (orange = rises, red = sets, as on the Sun tab's map).
            riseMarker = TimelineMarker(track, new Color(1f, 0.63f, 0.35f, 1f));
            setMarker = TimelineMarker(track, new Color(0.9f, 0.39f, 0.35f, 1f));

            for (int h = 0; h <= 24; h += 2)
            {
                var tick = DesignerUI.Text(track, h.ToString("00"), 11f, DesignerUI.Style.TextDim, TextAlignmentOptions.Center);
                var tr = tick.rectTransform;
                tr.anchorMin = tr.anchorMax = new Vector2(Mathf.Lerp(6f / 1880f, 1f - 6f / 1880f, h / 24f), 0f);
                tr.sizeDelta = new Vector2(30f, 12f);
                tr.anchoredPosition = new Vector2(0f, 8f);
            }
        }

        private void UpdateTimeline()
        {
            float hours = driver.TimeOfDay;
            timeSlider.SetValueWithoutNotify(hours);
            int h = Mathf.FloorToInt(hours);
            int m = Mathf.FloorToInt((hours - h) * 60f);
            timeLabel.text = $"{h:00}:{m:00}";
            driver.GetSunTimes(out var rise, out var set);
            sunTimesLabel.text = $"Sun rises {Clock(rise)}, sets {Clock(set)} (24-hour)";
            PlaceMarker(riseMarker, rise);
            PlaceMarker(setMarker, set);
            DesignerUI.SetButtonText(playButton, driver.TimeRunning ? "Pause" : "Play");
        }

        private static RectTransform TimelineMarker(RectTransform track, Color colour)
        {
            var m = DesignerUI.NewRect("Sun Marker", track);
            m.anchorMin = m.anchorMax = new Vector2(0f, 1f);
            m.pivot = new Vector2(0.5f, 1f);
            m.sizeDelta = new Vector2(3f, 30f);
            DesignerUI.AddImage(m.gameObject, colour, false);
            return m;
        }

        /// <summary>Lines a marker up with an hour on the time slider (same spacing as the hour ticks).</summary>
        private static void PlaceMarker(RectTransform marker, float hours)
        {
            if (marker == null) return;
            float x = Mathf.Lerp(6f / 1880f, 1f - 6f / 1880f, Mathf.Clamp(hours, 0f, 24f) / 24f);
            marker.anchorMin = marker.anchorMax = new Vector2(x, 1f);
            marker.anchoredPosition = new Vector2(0f, 2f);
        }

        private static string Clock(float hours)
        {
            int h = Mathf.FloorToInt(Mathf.Repeat(hours, 24f));
            int m = Mathf.FloorToInt((Mathf.Repeat(hours, 24f) - h) * 60f);
            return $"{h:00}:{m:00}";
        }

        #endregion

        #region Sun

        private void BuildSunWindow()
        {
            sunWindow = building = DesignerWindow.Create(canvas.transform, "Sun", new Vector2(10f, 56f), new Vector2(400f, 880f));
            var c = sunWindow.Content;
            TimeNote(c);

            var path = DesignerUI.Foldout(c, "Sun path", true).Body;
            DesignerUI.Note(path, "Hover a name for help. The time of day is on the timeline at the bottom.");
            AtmoRow(path, "sunDirection", "Sunset direction (°)", 0f, 360f, allDayOnly: true,
                tip: "Which way you face to watch the sun set; it rises on the opposite side. " +
                     "Turning this swings the sun's whole path around you while the camera stays still.\n" +
                     "0 = sets toward world forward (+Z), 90 = toward +X, 180 = toward -Z, 270 = toward -X.");
            AtmoRow(path, "sunPitch", "Noon height (°)", 0f, 90f,
                show: pitchValue => 90f - Mathf.Abs(pitchValue),
                store: (height, old) => (old < 0f ? -1f : 1f) * (90f - Mathf.Clamp(height, 0f, 90f)),
                allDayOnly: true,
                tip: "How high the sun climbs at noon, in degrees above the horizon. 90 = straight overhead; " +
                     "lower = a lower, longer-shadowed arc (like winter). Sunrise and sunset don't move: set them under Day and night.");
            var sphere = driver.Sphere;
            var map = SunMap.Create(path, () => sphere.sunDirection, () => sphere.sunPitch, () => driver.SunPosition);
            Tooltip.Add(map.transform.parent.gameObject, null,
                "The sky seen from above: the middle is straight overhead, the rim is the horizon (rings at 30° and 60° up). " +
                "Yellow line = the sun's path through the day; the big dot = the sun now. Blue wedge = where the camera is looking. " +
                "World +Z is always at the top.");
            DesignerUI.Note(path, "Map: sky from above, +Z at top. Yellow = sun's path, blue = where you're looking.");

            BuildDayAndNight(c);

            var disc = DesignerUI.Foldout(c, "Sun", true).Body;
            AtmoRow(disc, "sunSize", "Size", tip: "How big the sun's disc looks in the sky.");
            AtmoRow(disc, "sunColor", "Colour", tip: "Colour of the sun's disc. Doesn't change the light it casts (that's Sky > Lighting > Sunlight).");
            AtmoRow(disc, "sunFalloff", "Glow falloff", tip: "How tightly the glow hugs the sun. Higher = a smaller, sharper glow; lower = a wide haze.");
            AtmoRow(disc, "sunFlareColor", "Glow colour", tip: "Colour of the soft glow around the sun.");
#if COZY_URP || COZY_HDRP
            FlareRows(disc, () => Atmo.sunFlare, "Lens flare",
                "The camera-lens streaks and rings drawn when looking toward the sun. It fades with the sunlight, so it's gone at night.");
#endif

            var moon = DesignerUI.Foldout(c, "Moon", false).Body;
            AtmoRow(moon, "moonColor", "Colour", tip: "Colour of the moon's disc.");
            AtmoRow(moon, "moonFalloff", "Glow falloff", tip: "How tightly the glow hugs the moon. Higher = smaller and sharper.");
            AtmoRow(moon, "moonFlareColor", "Glow colour", tip: "Colour of the soft glow around the moon.");
#if COZY_URP || COZY_HDRP
            FlareRows(moon, () => Atmo.moonFlare, "Lens flare", "The camera-lens streaks drawn when looking toward the moon.");
#endif
            DesignerUI.Note(c, "Sunlight and moonlight colours are under Sky > Lighting.");
        }

#if COZY_URP || COZY_HDRP
        private void FlareRows(Transform parent, Func<AtmosphereProfile.SRPFlare> flare, string label, string tip)
        {
            var intensity = DesignerUI.SliderRow(parent, label + " strength", 0f, 3f, flare()?.intensity ?? 1f, v => { var f = flare(); if (f != null) f.intensity = v; });
            var scale = DesignerUI.SliderRow(parent, label + " size", 0f, 3f, flare()?.scale ?? 1f, v => { var f = flare(); if (f != null) f.scale = v; });
            Tooltip.Add(intensity.Root.gameObject, intensity.Label, tip + " Strength: how bright it is.");
            Tooltip.Add(scale.Root.gameObject, scale.Label, tip + " Size: how big it is on screen.");
            OnRefresh(all =>
            {
                if (!all) return;
                var f = flare();
                if (f == null) return;
                intensity.SetWithoutNotify(f.intensity);
                scale.SetWithoutNotify(f.scale);
            });
        }
#endif

        #endregion

        #region Sky

        private void BuildSkyWindow()
        {
            skyWindow = building = DesignerWindow.Create(canvas.transform, "Sky", new Vector2(420f, 56f), new Vector2(560f, 860f));
            var c = skyWindow.Content;
            TimeNote(c);

            var start = DesignerUI.Foldout(c, "Start from a COZY preset (optional)", false).Body;
            string StartText() => driver.StartedFromSaved
                ? $"Optional. Starting point: your saved environment <b>{driver.StartedFrom}</b>."
                : $"Optional. Starting point: <b>{(string.IsNullOrEmpty(driver.StartedFrom) ? "Default Atmosphere" : driver.StartedFrom)}</b> until you've saved your edits.";
            var startNote = DesignerUI.Note(start, StartText());
            OnRefresh(all => { if (all) startNote.text = StartText(); });
            DesignerUI.Note(start, "Changing overwrites colours and sun path only.", DesignerUI.Style.Warning);
            var presets = Resources.LoadAll<AtmosphereProfile>("Profiles/Atmosphere Profiles").OrderBy(p => p.name).ToList();
            foreach (var p in presets)
            {
                var preset = p;
                DesignerUI.Button(start, preset.name, () =>
                {
                    driver.LoadAtmosphere(preset);
                    RefreshAll();
                    Status("Started from COZY's " + preset.name + ".");
                });
            }

            DesignerUI.Note(c, "<b>Tip:</b> to make the whole sky greyer, darker or tinted in one go (for example for a storm), " +
                "use <b>Sky grade (weather filter)</b> near the bottom of this tab. It's applied after everything else here, so you don't have to change each colour one by one.");

            var colours = DesignerUI.Foldout(c, "Sky colours", true).Body;
            Tip(Refreshed(DesignerUI.EnumRow(colours, "Sky style", Env.skyStyle, v => { Env.skyStyle = v; driver.ApplyStyles(); }), () => Env.skyStyle).Button,
                "Which COZY sky shader draws the sky. Desktop has everything (stars, galaxy, constellations, light columns, rainbow). " +
                "Mobile is cheaper: sky colours, sun, moon and stars only. Off = no COZY sky.");
            AtmoRow(colours, "skyZenithColor", "Top of the sky", tip: "Colour straight overhead.");
            AtmoRow(colours, "skyHorizonColor", "Horizon", tip: "Colour at the horizon. The sky blends from this up to the top colour.");
            AtmoRow(colours, "gradientExponent", "Top-to-horizon blend", tip: "Where the blend between horizon and top happens. Lower = the horizon colour stays low; higher = it climbs further up the sky.");
            AtmoRow(colours, "skyFogAmount", "Fog in the sky", tip: "How much the fog colours tint the sky itself near the horizon. 0 = sky ignores fog.");

            var light = DesignerUI.Foldout(c, "Lighting", true).Body;
            DesignerUI.Note(light, "How the scene is lit. Brighter colours = stronger light.");
            AtmoRow(light, "sunlightColor", "Sunlight", tip: "Colour and strength of the sun's light on the scene (the directional light). Black = no sunlight, e.g. at night.");
            AtmoRow(light, "moonlightColor", "Moonlight", tip: "Colour and strength of the moon's light on the scene.");
            AtmoRow(light, "ambientLightZenithColor", "Ambient (sky)", tip: "Soft fill light coming from above. Lights the tops of things that are in shadow.");
            AtmoRow(light, "ambientLightHorizonColor", "Ambient (horizon)", tip: "Soft fill light coming from the sides. COZY also uses a darker version of it for light from the ground.");
            AtmoRow(light, "ambientLightMultiplier", "Ambient brightness", tip: "Multiplies both ambient colours. Raise it to lift the shadows; lower it for more contrast.");
            Tip(Refreshed(DesignerUI.EnumRow(light, "Sun shadows", Atmo.sunlightShadows, v => Atmo.sunlightShadows = v), () => Atmo.sunlightShadows).Button,
                "Shadows from the sun: none, hard-edged or soft.");
            Tip(Refreshed(DesignerUI.EnumRow(light, "Moon shadows", Atmo.moonlightShadows, v => Atmo.moonlightShadows = v), () => Atmo.moonlightShadows).Button,
                "Shadows from the moon: none, hard-edged or soft.");

            var reflections = DesignerUI.Foldout(c, "Reflections", false).Body;
            DesignerUI.Note(reflections, "The sky and clouds seen in shiny surfaces: metal, glass, wet ground. Uses COZY's Reflections module. Water keeps its own reflection settings.");
            Tip(Refreshed(DesignerUI.ToggleRow(reflections, "Reflect the sky", Env.reflections.on, v => Env.reflections.on = v), () => Env.reflections.on),
                "On = shiny surfaces reflect COZY's sky and clouds, for the whole scene. Off = they reflect nothing from the sky.");
            Tip(RefreshedIndex(DesignerUI.ChoiceRow(reflections, "Drawing method", new[] { "COZY", "Faster (Unity method)" }, (int)Env.reflections.method,
                    i => Env.reflections.method = (ReflectionMethod)i), () => (int)Env.reflections.method).Button,
                "How the sky reflection is drawn. Both show the same sky; only the reflection itself is affected (sky, clouds, fog and lighting don't change).\n" +
                "COZY = COZY's own Reflections module. Each redraw renders the sky 12 times, 6 of them in a single frame.\n" +
                "Faster = Unity's recommended method for reflections that update while playing: 6 renders, one per frame, so no spike. " +
                "If reflections make the scene too slow, especially with Update set to Continuously, switch to Faster.\n" +
                "On water: changes only the sky part of the reflection (not screen-space or planar reflections). With Faster, very fast scrubbing could briefly show a faint seam on large calm water.");
            SliderRow framesRow = null;
            TextMeshProUGUI framesNote = null;
            void ShowFrames()
            {
                bool continuous = Env.reflections.update == ReflectionUpdate.Continuously;
                framesRow.Root.gameObject.SetActive(continuous);
                framesNote.gameObject.SetActive(continuous);
                if (!continuous) return;
                int gap = CozyEnvironmentDriver.ReflectionFrameGap(Env.reflections);
                float fps = Time.smoothDeltaTime > 0f ? 1f / Time.smoothDeltaTime : 60f;
                framesNote.text = $"Really every {gap} frames ({Env.reflections.framesBetween} + COZY's 8): about {fps / gap:0.#} times a second at your current {fps:0} FPS.";
            }
            Tip(RefreshedIndex(DesignerUI.ChoiceRow(reflections, "Update", new[] { "Once", "Every in-game hour", "Continuously" }, (int)Env.reflections.update,
                    i => { Env.reflections.update = (ReflectionUpdate)i; ShowFrames(); }), () => (int)Env.reflections.update).Button,
                "When the reflection is redrawn to match the sky. Once = at start and on Update now (cheapest; sky edits don't show until you press it). " +
                "Every in-game hour = as the clock passes each hour; while scrubbing, at most twice a second. Continuously = every few frames, set below (costliest). " +
                "Each redraw renders the sky 12 times with the COZY method (the six faces, then each again), 6 times with Faster.");
            framesRow = DesignerUI.SliderRow(reflections, "Frames between", 0f, 30f, Env.reflections.framesBetween,
                v => { Env.reflections.framesBetween = Mathf.RoundToInt(v); ShowFrames(); }, "0", true);
            Tooltip.Add(framesRow.Root.gameObject, framesRow.Label,
                "COZY's \"frames between renders\": how long to wait before redrawing again. Lower = clouds move more smoothly in reflections, but it costs more.\n" +
                "COZY adds 8 frames of its own on top (a redraw takes 6 frames to draw, plus 2 of countdown). So 0 = a redraw every 8 frames, 1 = every 9, 10 = every 18.\n" +
                "Counted in frames, not seconds, so a machine running at half the frame rate redraws half as often. The line below shows the real rate.");
            framesNote = DesignerUI.Note(reflections, "");
            ShowFrames();
            OnRefresh(all => { if (all) framesRow.SetWithoutNotify(Env.reflections.framesBetween); ShowFrames(); });
            EnvSlider(reflections, "Strength", 0f, 1f, () => Env.reflections.strength, v => Env.reflections.strength = v,
                "How strongly the sky shows in reflections. 0 = not at all. Shiny materials still need smoothness to reflect.");
            var reflectionSizes = new[] { 32, 64, 128, 256, 512 };
            Tip(RefreshedIndex(DesignerUI.ChoiceRow(reflections, "Resolution", reflectionSizes.Select(s => s + " px").ToList(),
                    Mathf.Max(0, Array.IndexOf(reflectionSizes, Env.reflections.resolution)), i => Env.reflections.resolution = reflectionSizes[i]),
                    () => Mathf.Max(0, Array.IndexOf(reflectionSizes, Env.reflections.resolution))).Button,
                "Size of the reflection. Higher = sharper on mirror-like surfaces, but each redraw costs more. 128 is plenty for most scenes; COZY's own is 64.");
            DesignerUI.Button(reflections, "Update now", () => driver.RefreshReflections());

            // Fog on/off is its own switch at the top (like Use seasons); the rest only shows while it's on.
            var fogFold = DesignerUI.Foldout(c, "Fog", false).Body;
            var fog = DesignerUI.Column(fogFold, "Fog settings", 4f);
            var fogStyles = new[] { CozyWeather.FogStyle.stylized, CozyWeather.FogStyle.steppedFog, CozyWeather.FogStyle.heightFog, CozyWeather.FogStyle.unity };
            var lastFogStyle = Env.fogStyle != CozyWeather.FogStyle.off ? Env.fogStyle : CozyWeather.FogStyle.stylized;
            ChoiceRow fogStyleRow = null;
            var fogToggle = DesignerUI.ToggleRow(fogFold, "Fog", Env.fogStyle != CozyWeather.FogStyle.off, on =>
            {
                Env.fogStyle = on ? lastFogStyle : CozyWeather.FogStyle.off;
                driver.ApplyStyles();
                fog.gameObject.SetActive(on);
            });
            Tip(fogToggle, "On = COZY draws fog. Off = no fog at all; the settings are kept for when you turn it back on.");
            fogToggle.transform.parent.SetSiblingIndex(0);
            fogStyleRow = DesignerUI.ChoiceRow(fog, "Fog style", new[] { "Stylized", "Stepped", "Height Fog", "Unity" },
                Mathf.Max(0, Array.IndexOf(fogStyles, lastFogStyle)), i =>
                {
                    lastFogStyle = Env.fogStyle = fogStyles[i];
                    driver.ApplyStyles();
                });
            Tip(fogStyleRow.Button,
                "Which fog COZY draws. Stylized = colours that change with distance (the settings below). Stepped = the same, in hard bands. " +
                "Height Fog adds ground-hugging fog (see Height fog). Unity = Unity's own simple fog, using the farthest colour.");
            DesignerUI.Note(fog, "<b>Tip:</b> to control how much fog shows on the clouds, see Clouds > Fog.");
            fog.gameObject.SetActive(Env.fogStyle != CozyWeather.FogStyle.off);
            OnRefresh(all =>
            {
                if (!all) return;
                bool on = Env.fogStyle != CozyWeather.FogStyle.off;
                if (on) lastFogStyle = Env.fogStyle;
                fogToggle.SetIsOnWithoutNotify(on);
                fog.gameObject.SetActive(on);
                fogStyleRow.Set(Mathf.Max(0, Array.IndexOf(fogStyles, lastFogStyle)));
            });
            EnvSlider(fog, "Amount", 0f, 5f, () => Env.clouds.fogDensity, v => Env.clouds.fogDensity = v,
                "Overall amount of fog. 0 = clear air.");
            AtmoRow(fog, "fogDensityMultiplier", "Density", tip: "Multiplies the amount. Use it to make a time of day foggier than the rest (set it By time).");
            AtmoRow(fog, "fogHeight", "Height", tip: "How far up the sky the fog reaches. Higher = the fog covers more of the sky above the horizon.");
            AtmoRow(fog, "fogSmoothness", "Smoothness", tip: "How softly the fog's colour bands blend into each other. 0 = crisp bands.");
            DesignerUI.Header(fog, "Colour by distance (near to far)");
            DesignerUI.Note(fog, "The fog is one gradient from you to the horizon with five colours. Each diamond is where the fog is fully " +
                                 "that colour; in between it blends. The distances aren't metres (COZY stretches them), so the real distance " +
                                 "is shown next to each one. Fog Amount and Density pull everything closer or push it away.");
            var startFields = new[] { "fogStart1", "fogStart2", "fogStart3", "fogStart4" };
            FogDistanceStrip.Create(fog, driver,
                i => (VariableProperty)typeof(AtmosphereProfile).GetField(startFields[i]).GetValue(Atmo),
                () => RefreshVisible(true));
            const string colourTip = "Fog colour at this point of the gradient. Alpha (transparency) sets how thick the fog can get there.";
            string StartTip(int n) => $"How far away the fog becomes fully colour {n}, in COZY's fog units (not metres). " +
                                      "The grey note shows the real distance right now: metres = (this / (Amount x Density))². " +
                                      "Must be more than the one above it.";
            string Reach(string field) => FogDistanceStrip.Metres(
                TimeKeys.FloatAt((VariableProperty)typeof(AtmosphereProfile).GetField(field).GetValue(Atmo), Day), FogDistanceStrip.Strength(driver));
            AtmoRow(fog, "fogColor1", "Colour 1 (at you)", tip: colourTip + " This one is right at the camera.");
            AtmoRow(fog, "fogStart1", "Colour 2 reached at", tip: StartTip(2), readout: () => Reach("fogStart1"));
            AtmoRow(fog, "fogColor2", "Colour 2", tip: colourTip);
            AtmoRow(fog, "fogStart2", "Colour 3 reached at", tip: StartTip(3), readout: () => Reach("fogStart2"));
            AtmoRow(fog, "fogColor3", "Colour 3", tip: colourTip);
            AtmoRow(fog, "fogStart3", "Colour 4 reached at", tip: StartTip(4), readout: () => Reach("fogStart3"));
            AtmoRow(fog, "fogColor4", "Colour 4", tip: colourTip);
            AtmoRow(fog, "fogStart4", "Colour 5 reached at", tip: StartTip(5), readout: () => Reach("fogStart4"));
            AtmoRow(fog, "fogColor5", "Colour 5 (and beyond)", tip: colourTip + " Everything past the last distance uses this colour.");
            DesignerUI.Header(fog, "Glow around the sun and moon");
            AtmoRow(fog, "fogFlareColor", "Sun glow", tip: "Colour of the haze the sun casts in the fog. This is the big glow; the small one right around the sun is on the Sun tab.");
            AtmoRow(fog, "fogMoonFlareColor", "Moon glow", tip: "Colour of the haze the moon casts in the fog.");
            AtmoRow(fog, "fogLightFlareIntensity", "Glow strength", tip: "How bright the sun and moon haze in the fog is.");
            AtmoRow(fog, "fogLightFlareFalloff", "Glow falloff", tip: "How quickly the haze fades away from the sun. Higher = smaller and tighter.");
            AtmoRow(fog, "fogLightFlareSquish", "Glow flatness", 1f, 6f, allDayOnly: true,
                tip: "1 = the haze is centred on the sun. Higher flattens it toward the horizon, so it sits below the sun and seems to lead it as the sun sets.");
            DesignerUI.Header(fog, "Variation (patchy fog)");
            DesignerUI.Note(fog, "Breaks up the fog so it isn't one even wall. COZY lays a cloudy pattern flat across the ground and uses it to " +
                                 "thin the fog in places, leaving clearer pockets between thicker areas. It only ever thins the fog, never adds more. " +
                                 "The patches are strongest near you and fade out with distance, so far away the fog is smooth again.");
            AtmoRow(fog, "fogVariationAmount", "Amount",
                tip: "How much the patches thin the fog. 0 = even fog, no patches. 1 = the clearest spots lose almost all their fog. " +
                     "It never makes the fog thicker than it already is; the thickest parts stay as set above.");
            AtmoRow(fog, "fogVariationScale", "Scale",
                tip: "How big the patches are. The pattern repeats roughly every 10 m x Scale across the ground, so higher = bigger, fewer patches.");
            AtmoRow(fog, "fogVariationDistance", "Distance", readout: () => Reach("fogVariationDistance"),
                tip: "How far out the patches reach before the fog evens out. Like the colour distances this is in COZY's fog units, " +
                     "not metres; the grey note shows the real distance right now (Amount and Density change it).");
            DirectionRow(fog, "Drift direction", () => Atmo.fogVariationDirection, v => Atmo.fogVariationDirection = v,
                "Which way the patches slide across the ground, and how fast. 0° = toward +Z. Speed 0 = the patches stay still.");

            var heightFog = DesignerUI.Foldout(c, "Height fog (fog style: Height Fog)", false).Body;
            DesignerUI.Note(heightFog, "Fog that sits low over the ground, like mist in a valley. Only shows with Fog style set to Height Fog.");
            AtmoRow(heightFog, "heightFogIntensity", "Strength", tip: "How thick the low fog is. 0 = none.");
            AtmoRow(heightFog, "heightFogColor", "Colour", tip: "Colour of the low fog.");
            AtmoRow(heightFog, "fogBase", "Base height", tip: "World height (Y, in metres) the low fog sits at.");
            AtmoRow(heightFog, "heightFogTransition", "Fade height", tip: "How many metres above the base height the fog takes to fade out. Higher = a softer, taller layer.");
            AtmoRow(heightFog, "heightFogDistance", "Distance", tip: "How far from the camera the low fog reaches full strength, in metres.");
            AtmoRow(heightFog, "heightFogVariationAmount", "Variation amount", tip: "How uneven the top of the low fog is.");
            AtmoRow(heightFog, "heightFogVariationScale", "Variation scale", tip: "Size of the bumps in the top of the low fog.");

            var night = DesignerUI.Foldout(c, "Night sky", false).Body;
            DesignerUI.Note(night, "Stars, galaxy and light columns always change through the day (By time), as in COZY, so they can fade in at " +
                                   "night and out by day. Only stars show with the Mobile sky style; the rest need Desktop.");
            AtmoRow(night, "starColor", "Stars", byTimeOnly: true,
                tip: "Colour of the stars. Alpha (transparency) sets how visible they are: keep it low by day and raise it at night. Works with both sky styles.");
            AtmoRow(night, "galaxyIntensity", "Galaxy strength (Desktop)", byTimeOnly: true,
                tip: "How visible the galaxy (milky way) is. 0 = hidden. The rainbow fades out as this rises. Desktop sky style only.");
            AtmoRow(night, "galaxy1Color", "Galaxy colour 1 (Desktop)", tip: "One of the three colours the galaxy is painted with. Desktop sky style only.");
            AtmoRow(night, "galaxy2Color", "Galaxy colour 2 (Desktop)", tip: "One of the three colours the galaxy is painted with. Desktop sky style only.");
            AtmoRow(night, "galaxy3Color", "Galaxy colour 3 (Desktop)", tip: "One of the three colours the galaxy is painted with. Desktop sky style only.");
            AtmoRow(night, "constellationIntensity", "Constellation lines (Desktop)",
                tip: "How visible the lines joining stars into constellations are. 0 = hidden. Desktop sky style only.");
            DesignerUI.Header(night, "Light columns (Desktop)");
            DesignerUI.Note(night, "Soft glowing rays standing up around the horizon. Not only a night effect: they show whenever their colour isn't black.");
            AtmoRow(night, "lightScatteringColor", "Light column colour", byTimeOnly: true,
                tip: "Colour and brightness of the light columns. Black = hidden. Desktop sky style only.");
            AtmoRow(night, "lightScatteringPosition", "Position", tip: "How high above the horizon the light columns start. Desktop sky style only.");
            AtmoRow(night, "lightScatteringHeight", "Height", tip: "How tall the light columns are. Desktop sky style only.");

            var rainbow = DesignerUI.Foldout(c, "Rainbow", false).Body;
            DesignerUI.Note(rainbow, "Desktop sky style only: on Mobile the rainbow never shows. It appears opposite the sun, so look away from it. " +
                                     "It fades out as Galaxy strength (Night sky) rises, so if the galaxy comes up at night, the rainbow goes.");
            Tip(Refreshed(DesignerUI.ToggleRow(rainbow, "Rainbow", Atmo.useRainbow, v => Atmo.useRainbow = v), () => Atmo.useRainbow),
                "Turns the rainbow on or off.");
            EnvSlider(rainbow, "Strength", 0f, 1f, () => Env.rainbow, v => Env.rainbow = v,
                "How visible the rainbow is. COZY normally ties this to how wet the ground is; here you set it directly.");
            AtmoRow(rainbow, "rainbowPosition", "Size", tip: "How big the rainbow's arc is (its distance from the point opposite the sun).");
            AtmoRow(rainbow, "rainbowWidth", "Width", tip: "How wide the rainbow's band of colours is.");

            var filter = DesignerUI.Foldout(c, "Sky grade (weather filter)", false).Body;
            DesignerUI.Note(filter, "A final grade applied on top of everything above, like a photo filter. Use it to give a weather its mood, " +
                "e.g. greyer and darker for a storm. Same all day.");
            EnvSlider(filter, "Saturation", -1f, 1f, () => Env.filter.saturation, v => Env.filter.saturation = v,
                "More or less colourful sky, clouds and fog. -1 = grey, 0 = unchanged.");
            EnvSlider(filter, "Brightness", -1f, 1f, () => Env.filter.value, v => Env.filter.value = v,
                "Darker or brighter sky, clouds and fog. 0 = unchanged.");
            EnvColor(filter, "Overall tint", () => Env.filter.colour, v => Env.filter.colour = v,
                tip: "Multiplies the colour of the sky, clouds and fog. White = unchanged. " +
                     "COZY only applies it to ambient light when the scene starts, so ambient light won't change as you edit.");
            EnvColor(filter, "Sun tint", () => Env.filter.sun, v => Env.filter.sun = v,
                tip: "Multiplies the sun's disc and glow, and the sunlight and moonlight on the scene. White = unchanged.");
            EnvColor(filter, "Cloud tint", () => Env.filter.clouds, v => Env.filter.clouds = v,
                tip: "Multiplies the cloud colours. White = unchanged.");

            var textures = DesignerUI.Foldout(c, "Sky textures", false).Body;
            DesignerUI.Note(textures, "The pictures COZY paints the stars, galaxy, light columns and rainbow with, in the same order as the " +
                                      "sections above. Choose from COZY's own textures. Only Stars is used by the Mobile sky style.");
            // COZY's star map, galaxy map and galaxy star map slots are only read by its old legacy sky, so they're left out.
            DesignerUI.Header(textures, "Night sky");
            TextureRow(textures, "starDomeTexture", "Stars", "The star pattern all around the sky.");
            TextureRow(textures, "galaxyDomeTexture", "Galaxy", "The galaxy (milky way) shape all around the sky. Desktop sky style only.");
            TextureRow(textures, "galaxyVariationMap", "Galaxy colours", "Noise that decides where each of the three galaxy colours shows. Desktop sky style only.");
            TextureRow(textures, "constellationDomeTexture", "Constellations", "The constellation lines all around the sky. Desktop sky style only.");
            DesignerUI.Header(textures, "Light columns and rainbow");
            TextureRow(textures, "lightScatteringMap", "Light columns", "The pattern of the light columns. Desktop sky style only.");
            TextureRow(textures, "rainbowTexture", "Rainbow", "The rainbow's colour strip. Desktop sky style only.");
        }

        #endregion

        #region Clouds

        private void BuildCloudsWindow()
        {
            cloudsWindow = building = DesignerWindow.Create(canvas.transform, "Clouds", new Vector2(990f, 56f), new Vector2(440f, 860f));
            var c = cloudsWindow.Content;
            TimeNote(c);

            // Which cloud styles read each control (checked against COZY's cloud shaders).
            const CozyWeather.CloudStyle D = CozyWeather.CloudStyle.cozyDesktop, M = CozyWeather.CloudStyle.cozyMobile,
                S = CozyWeather.CloudStyle.soft, P = CozyWeather.CloudStyle.paintedSkies, L = CozyWeather.CloudStyle.luxury,
                GD = CozyWeather.CloudStyle.ghibliDesktop, GM = CozyWeather.CloudStyle.ghibliMobile, T = CozyWeather.CloudStyle.singleTexture;
            var allStyles = new[] { D, M, S, P, L, GD, GM, T };
            var shaped = new[] { D, M, S, P, L, GD, GM };     // everything but Single Texture
            var layered = new[] { D, S, P, L };               // the styles with mid, high, contrail and storm layers

            var style = DesignerUI.Foldout(c, "Style", true).Body;
            Refreshed(DesignerUI.EnumRow(style, "Cloud style", Env.cloudStyle, v => { Env.cloudStyle = v; driver.ApplyStyles(); ApplyCloudStyle(); }), () => Env.cloudStyle);
            DesignerUI.Note(style, "Looking flat? Soft, Painted Skies and Luxury shade the clouds more than Cozy Desktop. " +
                "Controls this style doesn't use are greyed out; hover one to see which styles use it.");

            var amount = DesignerUI.Foldout(c, "Cloud amounts", true).Body;
            UsedBy(amount, shaped, () => EnvSlider(amount, "Main clouds", 0f, 2f, () => Env.clouds.cumulus, v => Env.clouds.cumulus = v, "The main cloud layer. 0 = clear sky, 1 = normal cover, 2 = heavily clouded."));
            UsedBy(amount, layered, () =>
            {
                EnvSlider(amount, "Mid puffs (altocumulus)", 0f, 2f, () => Env.clouds.altocumulus, v => Env.clouds.altocumulus = v, "Small puffy clouds in a layer above the main clouds. 0 = none.");
                EnvSlider(amount, "High wisps (cirrus)", 0f, 2f, () => Env.clouds.cirrus, v => Env.clouds.cirrus = v, "Thin, feathery streaks high in the sky. 0 = none.");
                EnvSlider(amount, "High veil (cirrostratus)", 0f, 2f, () => Env.clouds.cirrostratus, v => Env.clouds.cirrostratus = v, "A thin, milky sheet high in the sky that softly hazes it over. 0 = none.");
                EnvSlider(amount, "Contrails", 0f, 2f, () => Env.clouds.chemtrails, v => Env.clouds.chemtrails = v, "Long straight vapour trails, like from planes. 0 = none.");
                DesignerUI.Header(amount, "Storm clouds (nimbus)");
                EnvSlider(amount, "Amount", 0f, 2f, () => Env.clouds.nimbus, v => Env.clouds.nimbus = v, "Dark, heavy rain clouds. 0 = none. For a storm, also darken Sky > Lighting.");
            });
            UsedBy(amount, new[] { D, S, P }, () =>
            {
                EnvSlider(amount, "Variation", 0f, 1f, () => Env.clouds.nimbusVariation, v => Env.clouds.nimbusVariation = v, "How broken up the storm clouds are. Low = one even blanket; high = patchy, with gaps.");
                EnvSlider(amount, "Height effect", 0f, 1f, () => Env.clouds.nimbusHeightEffect, v => Env.clouds.nimbusHeightEffect = v, "How much the storm clouds gather low toward the horizon rather than overhead.");
            });
            UsedBy(amount, layered, () => DesignerUI.Header(amount, "Horizon clouds"));
            UsedBy(amount, new[] { D, S, P }, () =>
                EnvSlider(amount, "Amount", -1f, 1f, () => Env.clouds.borderEffect, v => Env.clouds.borderEffect = v, "Above 0 adds a bank of cloud along the horizon. Below 0 does the opposite: it clears the clouds near the horizon, for an open, clear edge to the sky. 0 = no change."));
            UsedBy(amount, layered, () => EnvSlider(amount, "Height", 0f, 1f, () => Env.clouds.borderHeight, v => Env.clouds.borderHeight = v, "How far up the sky the horizon clouds (or the cleared area) reach."));
            UsedBy(amount, new[] { D, S, P }, () =>
                EnvSlider(amount, "Variation", 0f, 1f, () => Env.clouds.borderVariation, v => Env.clouds.borderVariation = v, "How uneven their top edge is. Low = a smooth line; high = ragged."));

            var colours = DesignerUI.Foldout(c, "Colours", true).Body;
            UsedBy(colours, shaped, () => AtmoRow(colours, "cloudColor", "Main", byTimeOnly: true, tip: "The colour of the clouds' shaded body."));
            UsedBy(colours, new[] { D, M, S, P, GD, GM }, () => AtmoRow(colours, "cloudHighlightColor", "Sun-lit edges", byTimeOnly: true, tip: "The colour where the sun catches the clouds, strongest on the side facing the sun."));
            UsedBy(colours, new[] { D, S, P }, () => AtmoRow(colours, "cloudMoonColor", "Moon-lit edges", byTimeOnly: true, tip: "The colour where the moon catches the clouds at night."));
            UsedBy(colours, new[] { D, S, P, GD }, () => AtmoRow(colours, "highAltitudeCloudColor", "High clouds", byTimeOnly: true, tip: "The colour of the upper layers: mid puffs, high wisps, high veil and contrails."));
            UsedBy(colours, new[] { P, GM }, () => AtmoRow(colours, "cloudTextureColor", "Texture tint", tip: "The colour of the painted texture drawn into the clouds."));

            var shading = DesignerUI.Foldout(c, "Shading", false).Body;
            UsedBy(shading, new[] { D, M, S }, () => AtmoRow(shading, "cloudSunHighlightFalloff", "Sun highlight size", show: v => 50f - v, store: (v, _) => 50f - v, tip: "How far the sun-lit colour spreads across the clouds around the sun. Higher = a bigger, softer glow."));
            UsedBy(shading, new[] { D }, () => AtmoRow(shading, "cloudMoonHighlightFalloff", "Moon highlight size", show: v => 50f - v, store: (v, _) => 50f - v, tip: "How far the moon-lit colour spreads across the clouds around the moon. Higher = a bigger, softer glow."));
            UsedBy(shading, new[] { S, P, L, GD }, () => AtmoRow(shading, "cloudThickness", "Thickness", tip: "How solid the clouds look. Low = see-through and wispy; high = dense and opaque."));
            UsedBy(shading, new[] { GD, GM }, () =>
            {
                AtmoRow(shading, "shadowDistance", "Self-shadow distance", tip: "How far the shaded underside reaches into each cloud. 0 = flat, no shading.");
                AtmoRow(shading, "cloudCohesion", "Cohesion", tip: "How much the clouds clump into big shapes. Low = scattered and broken up; high = merged into larger masses.");
            });
            UsedBy(shading, new[] { P }, () => AtmoRow(shading, "textureAmount", "Texture amount", tip: "How strongly the painted texture shows in the clouds. 0 = none."));
            UsedBy(shading, new[] { D, M, S, P, GM, T }, () => AtmoRow(shading, "clippingThreshold", "Edge cut-off", tip: "Trims the faint, thin parts of the clouds. Higher = more is cut away, leaving crisper, smaller clouds."));

            var cloudFog = DesignerUI.Foldout(c, "Fog", false).Body;
            DesignerUI.Note(cloudFog, "How much of the fog (Sky > Fog) shows on the clouds.");
            UsedBy(cloudFog, allStyles, () =>
            {
                AtmoRow(cloudFog, "cloudsFogAmount", "Fog on clouds", tip: "How much the fog colour covers the clouds near the horizon. 0 = clouds ignore the fog.");
                AtmoRow(cloudFog, "cloudsFogLightAmount", "Fog light on clouds", tip: "How much the fog's sun or moon glow spills onto the clouds. Only shows on clouds near the sun or moon, " +
                    "mostly at sunrise and sunset, with Fog on. The glow itself is set in Sky > Fog. Already at full by default, so you can only turn it down.");
            });

            var shape = DesignerUI.Foldout(c, "Shape", false).Body;
            UsedBy(shape, shaped, () => AtmoRow(shape, "cloudMainScale", "Size", tip: "How big the main clouds are. Higher = fewer, larger clouds."));
            UsedBy(shape, new[] { D, M, S, P }, () =>
            {
                AtmoRow(shape, "cloudDetailScale", "Detail size", tip: "How big the small bumps along the cloud edges are.");
                AtmoRow(shape, "cloudDetailAmount", "Detail amount", tip: "How much those small bumps break up the cloud edges. 0 = smooth edges.");
            });
            UsedBy(shape, new[] { D, S, P }, () => AtmoRow(shape, "acScale", "Mid puff size", tip: "How big the mid puffs (altocumulus) are."));
            UsedBy(shape, new[] { GD, GM }, () => AtmoRow(shape, "spherize", "Curve to horizon", tip: "How much the cloud layer curves down toward the horizon, like a dome. 0 = flat."));

            var motion = DesignerUI.Foldout(c, "Motion", false).Body;
            UsedBy(motion, allStyles, () => AtmoRow(motion, "cloudWindSpeed", "Main clouds speed", tip: "How fast the main clouds drift. 0 = still. COZY moves them in a fixed direction; the wind doesn't steer them."));
            UsedBy(motion, layered, () =>
            {
                AtmoRow(motion, "cirrusMoveSpeed", "High wisps speed", tip: "How fast the high wisps drift.");
                AtmoRow(motion, "cirroMoveSpeed", "High veil speed", tip: "How fast the high veil drifts.");
                AtmoRow(motion, "chemtrailsMoveSpeed", "Contrails speed", tip: "How fast the contrails drift.");
            });
            UsedBy(motion, new[] { T }, () =>
                DirectionRow(motion, "Texture drift direction", () => Atmo.texturePanDirection, v => Atmo.texturePanDirection = v, "Which way (compass angle) and how fast the single cloud texture slides across the sky."));

            var textures = DesignerUI.Foldout(c, "Cloud textures", false).Body;
            UsedBy(textures, new[] { P, T }, () => TextureRow(textures, "cloudTexture", "Main", "The picture used for the clouds: the painted texture in Painted Skies, or the whole sky of clouds in Single Texture."));
            UsedBy(textures, layered, () =>
            {
                TextureRow(textures, "cirrusCloudTexture", "High wisps", "The pattern of the high wisps (cirrus).");
                TextureRow(textures, "cirrostratusCloudTexture", "High veil", "The pattern of the high veil (cirrostratus).");
            });
            UsedBy(textures, new[] { D, L }, () => TextureRow(textures, "altocumulusCloudTexture", "Mid puffs", "The pattern of the mid puffs (altocumulus)."));
            UsedBy(textures, layered, () => TextureRow(textures, "chemtrailsTexture", "Contrails", "The pattern of the contrails."));
            // Only Luxury uses these, so they stay hidden for every other style.
            UsedBy(textures, new[] { L }, hideWhenUnused: true, build: () =>
            {
                DesignerUI.Header(textures, "Luxury style only");
                TextureRow(textures, "partlyCloudyLuxuryClouds", "Partly cloudy", "Luxury paints its clouds from pictures. This one shows when Main clouds is low.");
                TextureRow(textures, "mostlyCloudyLuxuryClouds", "Mostly cloudy", "Shows as Main clouds rises.");
                TextureRow(textures, "overcastLuxuryClouds", "Overcast", "Shows when Main clouds is high.");
                TextureRow(textures, "lowBorderLuxuryClouds", "Low bank", "The cloud bank on the horizon when its Height is low.");
                TextureRow(textures, "highBorderLuxuryClouds", "High bank", "The cloud bank on the horizon when its Height is high.");
                TextureRow(textures, "lowNimbusLuxuryClouds", "Low storm", "Storm clouds when their Amount is low.");
                TextureRow(textures, "midNimbusLuxuryClouds", "Mid storm", "Storm clouds at a medium Amount.");
                TextureRow(textures, "highNimbusLuxuryClouds", "High storm", "Storm clouds when their Amount is high.");
                TextureRow(textures, "luxuryVariation", "Variation", "Noise that breaks up the Luxury cloud pictures so they don't look repeated.");
            });

            ApplyCloudStyle();
            OnRefresh(all => { if (all) ApplyCloudStyle(); });
        }

        /// <summary>Rows (and headers) in the Clouds window, with the cloud styles that use them.</summary>
        private readonly List<(GameObject row, CozyWeather.CloudStyle[] styles, bool hide)> cloudStyleRows = new List<(GameObject, CozyWeather.CloudStyle[], bool)>();

        /// <summary>Builds some rows and records which cloud styles use them, so the others can be greyed out.</summary>
        private void UsedBy(Transform parent, CozyWeather.CloudStyle[] styles, Action build, bool hideWhenUnused = false)
        {
            int before = parent.childCount;
            build();
            for (int i = before; i < parent.childCount; i++) cloudStyleRows.Add((parent.GetChild(i).gameObject, styles, hideWhenUnused));
        }

        /// <summary>Greys out (and locks) the Clouds rows the current cloud style doesn't read.</summary>
        private void ApplyCloudStyle()
        {
            var current = Env.cloudStyle;
            foreach (var (row, styles, hide) in cloudStyleRows)
            {
                if (row == null) continue;
                bool used = Array.IndexOf(styles, current) >= 0;
                if (hide) { row.SetActive(used); continue; }
                if (!row.TryGetComponent<CanvasGroup>(out var group)) group = row.AddComponent<CanvasGroup>();
                group.alpha = used ? 1f : 0.35f;
                group.interactable = used;
                group.blocksRaycasts = true;   // still hoverable, so the tooltip can say why
                string why = current == CozyWeather.CloudStyle.off
                    ? "<b>Clouds are off.</b>"
                    : $"<b>Not used by {DesignerUI.Nicify(current.ToString())}.</b> Used by: {string.Join(", ", styles.Select(s => DesignerUI.Nicify(s.ToString())))}.";
                Tooltip.SetPrefix(row, used ? null : why);
            }
        }

        #endregion

        #region Elements

        private void BuildElementsWindow()
        {
            elementsWindow = building = DesignerWindow.Create(canvas.transform, "Elements", new Vector2(1440f, 56f), new Vector2(420f, 860f));
            var c = elementsWindow.Content;
            DesignerUI.Note(c, "Each element only adds itself: rain doesn't darken the sky or add clouds. Set those in Sky and Clouds.");

            var allParticles = Resources.LoadAll<ParticleFX>("Profiles/FX/Particle FX").OrderBy(p => p.name).ToList();
            var rainLooks = allParticles.Where(p => p.name.Contains("Rain") || p.name.Contains("Thunderstorm") || p.name.Contains("Hail")).ToList();
            var snowLooks = allParticles.Where(p => p.name.Contains("Snow")).ToList();
            var windLooks = allParticles.Where(p => p.name.Contains("Wind")).ToList();
            // Everything else COZY ships: leaves, pollen, fireflies, birds, aurora, meteors...
            var ambientLooks = allParticles.Except(rainLooks).Except(snowLooks).Except(windLooks).ToList();

            var rain = DesignerUI.Foldout(c, "Rain", true).Body;
            ParticleRows(rain, () => Env.rain, rainLooks, "rain (or hail)");

            var snow = DesignerUI.Foldout(c, "Snow", false).Body;
            ParticleRows(snow, () => Env.snow, snowLooks, "snow");

            var wind = DesignerUI.Foldout(c, "Wind", false).Body;
            DesignerUI.Note(wind, "Moves COZY's particles. Trees and grass only move if they use a Unity Wind Zone (set on the COZY sphere) " +
                                  "or COZY's leaf shaders. Clouds don't follow the wind; their speed is under Clouds > Motion.");
            EnvSlider(wind, "Strength", 0f, 2f, () => Env.wind.strength, v => Env.wind.strength = v,
                "How hard the wind blows. 0 = still air.");
            EnvSlider(wind, "Sway speed", 0f, 2f, () => Env.wind.speed, v => Env.wind.speed = v,
                "How fast things sway back and forth in the wind.");
            EnvSlider(wind, "Gusts", 0f, 2f, () => Env.wind.gusts, v => Env.wind.gusts = v,
                "How much the wind comes in stronger bursts. 0 = steady.");
            EnvSlider(wind, "Direction changes", 0f, 10f, () => Env.wind.changeSpeed, v => Env.wind.changeSpeed = v,
                "How quickly the wind slowly turns to blow from new directions. 0 = never turns. Ignored when Fixed direction is on.");
            GameObject directionRow = null;
            var fixedToggle = DesignerUI.ToggleRow(wind, "Fixed direction", Env.wind.fixedDirection, v =>
            {
                Env.wind.fixedDirection = v;
                ShowWindDirection();
            });
            Tip(fixedToggle, "On = the wind always blows from the direction below. Off = COZY turns it slowly on its own.");
            int directionIndex = wind.childCount;
            EnvSlider(wind, "Direction (°)", 0f, 360f, () => Env.wind.direction, v => Env.wind.direction = v,
                "Which way the wind blows, as a compass angle: 0 = toward world +Z, 90 = toward +X. Needs Fixed direction on.");
            directionRow = wind.GetChild(directionIndex).gameObject;
            void ShowWindDirection()
            {
                if (directionRow == null) return;
                bool on = Env.wind.fixedDirection;
                if (!directionRow.TryGetComponent<CanvasGroup>(out var group)) group = directionRow.AddComponent<CanvasGroup>();
                group.alpha = on ? 1f : 0.35f;
                group.interactable = on;
                Tooltip.SetPrefix(directionRow, on ? null : "<b>Turn on Fixed direction to use this.</b>");
            }
            ShowWindDirection();
            OnRefresh(all => { if (!all) return; fixedToggle.SetIsOnWithoutNotify(Env.wind.fixedDirection); ShowWindDirection(); });
            DesignerUI.Header(wind, "Things in the wind");
            ParticleRows(wind, () => Env.wind.particles, windLooks, "wind effect (streaks, gusts of debris)");

            var ambient = DesignerUI.Foldout(c, "Ambient effects", false).Body;
            DesignerUI.Note(ambient, "COZY effects that aren't weather: falling leaves, pollen, fireflies, birds, aurora, meteors and more. " +
                                     "Add as many as you like; each has its own settings.");
            SlotSection(ambient, "Effect", () => Env.ambient, () => new ParticleElement(),
                (slot, index) => ParticleRows(slot, () => index < Env.ambient.Count ? Env.ambient[index] : new ParticleElement(), ambientLooks, "effect"),
                "Adds another ambient effect slot. Pick its Look to turn it on.", "Removes this effect from the scene.");

            var sounds = DesignerUI.Foldout(c, "Sounds", false).Body;
            DesignerUI.Note(sounds, "COZY's background sounds (wind, rain, crickets, birdsong, owls and more) or your own clips. " +
                                    "They're heard everywhere, not from one spot. Add as many as you like.\n" +
                                    "Code can play, pause, stop and rewind each one by its Name, e.g. PlaySound(\"Night crickets\").");
            var soundChoices = SoundChoices();
            SlotSection(sounds, "Sound", () => Env.sounds, () => new SoundElement(),
                (slot, index) => SoundRows(slot, () => index < Env.sounds.Count ? Env.sounds[index] : new SoundElement(), soundChoices),
                "Adds another sound slot. Pick its Sound to hear it.", "Removes this sound from the scene.");

            var lightning = DesignerUI.Foldout(c, "Lightning / storm", false).Body;
            LightningElement L() => Env.lightning;   // read each time: New swaps in a fresh environment
            var autoToggle = DesignerUI.ToggleRow(lightning, "Automatic strikes", L().automatic, v => L().automatic = v);
            Tip(autoToggle,
                "On = lightning strikes on its own, at random times within the gaps below. Off = only when you press Strike now.");
            DesignerUI.Header(lightning, "Time between strikes (s)");
            EnvSlider(lightning, "Shortest", 0.5f, 60f, () => L().secondsBetween.x, v => L().secondsBetween.x = v,
                "The shortest wait between two strikes, in seconds. Each wait is random between Shortest and Longest.");
            EnvSlider(lightning, "Longest", 0.5f, 60f, () => L().secondsBetween.y, v => L().secondsBetween.y = v,
                "The longest wait between two strikes, in seconds.");
            DesignerUI.Header(lightning, "Distance from you (m)");
            EnvSlider(lightning, "Nearest", 50f, 3000f, () => L().distance.x, v => L().distance.x = v,
                "How close a strike can land, in metres. Closer strikes look bigger and the thunder comes sooner.");
            EnvSlider(lightning, "Farthest", 50f, 3000f, () => L().distance.y, v => L().distance.y = v,
                "How far away a strike can land, in metres.");
            EnvSlider(lightning, "Strikes in view", 0f, 1f, () => L().inView, v => L().inView = v,
                "How often a strike is placed where the camera can see it. 0 = anywhere around you, 1 = always on screen.");
            var thunders = Resources.LoadAll<ThunderFX>("Profiles/FX/Thunder FX").ToList();
            var fallback = Resources.Load<ThunderFX>("Default Profiles/Default Thunder");
            if (fallback != null && !thunders.Contains(fallback)) thunders.Insert(0, fallback);
            var thunderNames = new List<string> { "(COZY default)" };
            thunderNames.AddRange(thunders.Select(t => t.name));
            var boltRow = DesignerUI.ChoiceRow(lightning, "Bolt + sound", thunderNames, L().look != null ? thunders.IndexOf(L().look) + 1 : 0,
                i => L().look = i == 0 ? null : thunders[i - 1]);
            Tip(boltRow.Button, "Which of COZY's lightning bolts and thunder sounds to use.");
            OnRefresh(all =>
            {
                if (!all) return;
                autoToggle.SetIsOnWithoutNotify(L().automatic);
                boltRow.Set(L().look != null ? Mathf.Max(0, thunders.IndexOf(L().look)) + 1 : 0);
            });
            DesignerUI.Button(lightning, "Strike now", () =>
            {
                if (!driver.Strike()) Status("Couldn't strike: COZY needs a camera (COZY sphere > Camera) and a thunder effect.");
            }, color: DesignerUI.Style.AccentDim);
            DesignerUI.Note(lightning, "For a storm, also raise Clouds > Cloud amounts > Storm clouds and darken Sky > Lighting.");
        }

        /// <summary>A list of add/remove slots (ambient effects, sounds). Rebuilt when slots are added or removed.</summary>
        private class Slots
        {
            public RectTransform container;
            public string noun;
            public Func<System.Collections.IList> list;
            public Action<Transform, int> rows;
            public string removeTip;
            public readonly List<Action<bool>> refreshers = new List<Action<bool>>();
            public CozyEnvironment builtFor;
            public int builtCount = -1;
            public bool rebuild;
        }
        private readonly List<Slots> slotLists = new List<Slots>();

        /// <summary>Slots for one list on the environment, with "+ Add" below. Each slot gets a header with Remove, then rows().</summary>
        private void SlotSection(Transform parent, string noun, Func<System.Collections.IList> list, Func<object> make,
            Action<Transform, int> rows, string addTip, string removeTip)
        {
            var slots = new Slots { container = DesignerUI.Column(parent, noun + " slots", 4f), noun = noun, list = list, rows = rows, removeTip = removeTip };
            var add = DesignerUI.Button(parent, "+ Add " + noun.ToLowerInvariant(), () =>
            {
                list().Add(make());
                slots.rebuild = true;
            });
            Tooltip.Add(add.gameObject, null, addTip);
            slotLists.Add(slots);
            BuildSlots(slots);
            // New or a load can change how many slots there are: rebuild after the refresh pass.
            OnRefresh(_ => { if (slots.builtFor != Env || slots.builtCount != list().Count) slots.rebuild = true; });
        }

        private void BuildSlots(Slots slots)
        {
            slots.rebuild = false;
            // Drop the old slots' refreshers along with their rows.
            if (refreshers.TryGetValue(elementsWindow, out var list)) list.RemoveAll(slots.refreshers.Contains);
            slots.refreshers.Clear();
            for (int i = slots.container.childCount - 1; i >= 0; i--) Destroy(slots.container.GetChild(i).gameObject);

            var before = building;
            building = elementsWindow;
            if (!refreshers.TryGetValue(elementsWindow, out list)) refreshers[elementsWindow] = list = new List<Action<bool>>();
            int firstNew = list.Count;
            int count = slots.list().Count;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                var slot = DesignerUI.Column(slots.container, $"{slots.noun} {index + 1}", 4f);
                var head = DesignerUI.Row(slot, "Header");
                DesignerUI.Label(head, $"<b>{slots.noun} {index + 1}</b>");
                var remove = DesignerUI.Button(head, "Remove", () =>
                {
                    var items = slots.list();
                    if (index < items.Count) items.RemoveAt(index);
                    slots.rebuild = true;
                }, 80f);
                Tooltip.Add(remove.gameObject, null, slots.removeTip);
                slots.rows(slot, index);
            }
            slots.refreshers.AddRange(list.Skip(firstNew));
            building = before;
            slots.builtFor = Env;
            slots.builtCount = count;
            // Fill the new rows straight away.
            foreach (var r in slots.refreshers) r(true);
        }

        /// <summary>COZY's sounds, then the project's own clips (in the Editor; a build lists COZY's only).</summary>
        private static List<UnityEngine.Object> SoundChoices()
        {
            var choices = new List<UnityEngine.Object>(Resources.LoadAll<AudioFX>("Profiles/FX/Audio FX").OrderBy(s => s.name));
#if UNITY_EDITOR
            choices.AddRange(AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets" })
                .Select(guid => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(clip => clip != null).OrderBy(clip => clip.name));
#endif
            return choices;
        }

        private static string SoundChoiceName(UnityEngine.Object o) => o is AudioClip ? "Your clip: " + o.name : o.name;

        private void SoundRows(Transform parent, Func<SoundElement> get, List<UnityEngine.Object> choices)
        {
            // Read through get() every time: New swaps in a fresh environment while the window stays open.
            SoundElement S() => get();
            UnityEngine.Object Picked() => S().clip != null ? S().clip : (UnityEngine.Object)S().sound;
            if (Picked() != null && !choices.Contains(Picked())) choices.Insert(0, Picked());
            var names = new List<string> { "(none)" };
            names.AddRange(choices.Select(SoundChoiceName));
            int PickedIndex() => Picked() != null ? Mathf.Max(0, choices.IndexOf(Picked())) + 1 : 0;

            var nameRow = DesignerUI.Row(parent, "Name");
            var nameLabel = DesignerUI.Label(nameRow, "Name");
            TMP_InputField nameField = null;
            nameField = DesignerUI.InputField(nameRow, S().name, "", null, text =>
            {
                S().name = text.Trim();
                nameField.SetTextWithoutNotify(S().name);
            });
            Tooltip.Add(nameRow.gameObject, nameLabel,
                "What code calls this sound by, e.g. PlaySound(\"Night crickets\"). Blank = the sound's own name (shown greyed). " +
                "Give each slot a different name: code reaches the first match only.");

            var soundRow = DesignerUI.ChoiceRow(parent, "Sound", names, PickedIndex(), i =>
            {
                var o = i == 0 ? null : choices[i - 1];
                S().clip = o as AudioClip;
                S().sound = o as AudioFX;
            });
            Tip(soundRow.Button, "Which sound to play: one of COZY's, or one of your own clips from the project (\"Your clip\"). " +
                                 "It's heard everywhere, not from one spot. (none) = silent.");
            EnvSlider(parent, "Volume", 0f, 1f, () => S().volume, v => S().volume = v,
                "How loud this sound is. 0 = silent, 1 = as loud as the sound was made.");
            var startsRow = Refreshed(DesignerUI.ChoiceRow(parent, "Starts", new List<string> { "Automatically", "Only when called" },
                (int)S().starts, i => S().starts = (SoundStart)i), () => S().starts);
            Tip(startsRow.Button, "Automatically = plays as soon as the scene starts, like the rest of the weather. " +
                                  "Only when called = silent until code calls PlaySound (a bell, a radio switched on, a story moment).");
            var loopToggle = Refreshed(DesignerUI.ToggleRow(parent, "Loop", S().loop, v => S().loop = v), () => S().loop);
            Tip(loopToggle, "On = starts over when it reaches the end. Off = plays once. COZY's sounds are made to loop.");

            var transport = DesignerUI.Row(parent, "Transport");
            var play = DesignerUI.Button(transport, "Play", () => driver.PlaySound(S()), 58f);
            var pause = DesignerUI.Button(transport, "Pause", () => driver.PauseSound(S()), 58f);
            var stop = DesignerUI.Button(transport, "Stop", () => driver.StopSound(S()), 58f);
            var rewind = DesignerUI.Button(transport, "Rewind", () => driver.RewindSound(S()), 64f);
            Tooltip.Add(play.gameObject, null, "Plays the sound, or carries on if it's paused. Code: PlaySound(name).");
            Tooltip.Add(pause.gameObject, null, "Pauses where it is; Play carries on from there. Code: PauseSound(name).");
            Tooltip.Add(stop.gameObject, null, "Stops; the next Play starts from the beginning. Code: StopSound(name).");
            Tooltip.Add(rewind.gameObject, null, "Jumps back to the start. If it's playing, it keeps playing from there. Code: RewindSound(name).");
            var state = DesignerUI.Text(transport, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            DesignerUI.Layout(state, flexibleWidth: 1f);

            OnRefresh(all =>
            {
                if (all)
                {
                    soundRow.Set(PickedIndex());
                    if (!nameField.isFocused) nameField.SetTextWithoutNotify(S().name);
                }
                var slot = S();
                if (nameField.placeholder is TextMeshProUGUI hint)
                    hint.text = slot.clip != null ? slot.clip.name : slot.sound != null ? slot.sound.name : "Name";
                var now = driver.SoundStateOf(slot);
                foreach (var b in new[] { play, pause, stop, rewind }) b.interactable = now != CozyEnvironmentDriver.SoundState.NoSound;
                state.text = now == CozyEnvironmentDriver.SoundState.NoSound ? "Pick a sound"
                    : now == CozyEnvironmentDriver.SoundState.Playing ? "Playing"
                    : now == CozyEnvironmentDriver.SoundState.Paused ? "Paused"
                    : slot.starts == SoundStart.OnlyWhenCalled ? "Stopped: waits for Play" : "Stopped";
            });
        }

        private void ParticleRows(Transform parent, Func<ParticleElement> get, List<ParticleFX> looks, string what)
        {
            // Read through get() every time: New swaps in a fresh environment while the window stays open.
            ParticleElement E() => get();
            if (E().look != null && !looks.Contains(E().look)) looks.Insert(0, E().look);
            var names = new List<string> { "(none)" };
            names.AddRange(looks.Select(p => p.name.Replace(" Particle FX", "")));

            // Rows are picked up by position as they're built, so they can be greyed out below.
            GameObject Next(Action build) { int i = parent.childCount; build(); return parent.GetChild(i).gameObject; }
            ChoiceRow lookRow = null;
            Toggle movingToggle = null, splashToggle = null, preciseToggle = null;
            Button layersButton = null;
            Action update = null;

            var amountRow = Next(() => EnvSlider(parent, "Amount", 0f, 1f, () => E().amount, v => E().amount = v,
                $"How much {what} there is. 0 = off, 1 = the full amount the chosen look was made with."));
            lookRow = DesignerUI.ChoiceRow(parent, "Look", names, E().look != null ? looks.IndexOf(E().look) + 1 : 0,
                i => { E().look = i == 0 ? null : looks[i - 1]; update(); });
            Tip(lookRow.Button, $"Which of COZY's effects to use for the {what}. (none) = nothing.");
            var tintRow = Next(() => EnvColor(parent, "Tint", () => E().tint, v => E().tint = v, false,
                "Multiplies the effect's colour. White = as made. Some effects use a colour gradient and ignore this."));
            var sizeRow = Next(() => EnvSlider(parent, "Size", 0.1f, 3f, () => E().size, v => E().size = v,
                "How big each particle is. 1 = as made."));

            var perfHeader = Next(() => DesignerUI.Header(parent, "Performance"));
            // Live count, refreshed with the window; amber with a hint when the effect is busy.
            var countNote = DesignerUI.Note(parent, "");
            OnRefresh(_ =>
            {
                bool running = driver.CountParticles(E(), out int own, out int splashes);
                countNote.gameObject.SetActive(running);
                if (!running) return;
                CozyEnvironmentDriver.PartsOf(E().look, out _, out bool canSplash);
                bool busy = own + splashes > BusyParticles;
                countNote.color = busy ? DesignerUI.Style.Warning : DesignerUI.Style.TextDim;
                countNote.text = $"Right now: {own:N0} of up to {driver.ParticleCap(E()):N0} particles" + (canSplash ? $" + {splashes:N0} splashes" : "") +
                                 (busy ? "\nBusy. Lower Max particles" + (canSplash ? " or turn off Splashes" : "") + " to speed this up." : "");
            });
            // Shown instead of the collision rows for looks that never touch anything (birds, leaves, aurora...).
            var noCollisionNote = DesignerUI.Note(parent, "This look doesn't land on or hit anything, so it has no collision or splash settings.");
            // Collides with: a layer checklist. Everything = as COZY made it; Nothing = no collision (the biggest saving).
            var layers = Enumerable.Range(0, 32).Where(i => !string.IsNullOrEmpty(LayerMask.LayerToName(i))).ToList();
            int named = layers.Aggregate(0, (m, i) => m | (1 << i));
            string Summary()
            {
                int m = E().collidesWith.value;
                if ((m & named) == named) return "Everything";
                if ((m & named) == 0) return "Nothing";
                var on = layers.Where(i => (m & (1 << i)) != 0).Select(LayerMask.LayerToName).ToList();
                return on.Count <= 2 ? string.Join(", ", on) : $"{on[0]}, {on[1]} +{on.Count - 2}";
            }
            void OpenLayers()
            {
                int m = E().collidesWith.value;
                var options = new List<string> { "Everything", "Nothing" };
                options.AddRange(layers.Select(i => ((m & (1 << i)) != 0 ? "<color=#4D94FA>[x]</color>  " : "<color=#7D828C>[  ]</color>  ") + LayerMask.LayerToName(i)));
                PopupMenu.Show(layersButton.GetComponent<RectTransform>(), options, -1, pick =>
                {
                    if (pick == 0) E().collidesWith = ~0;
                    else if (pick == 1) E().collidesWith = 0;
                    else E().collidesWith = E().collidesWith.value ^ (1 << layers[pick - 2]);
                    update();
                    if (pick >= 2) OpenLayers();   // stay open so several layers can be ticked
                });
            }
            var layersRow = Next(() =>
            {
                var row = DesignerUI.Row(parent, "Collides with");
                var label = DesignerUI.Label(row, "Collides with");
                layersButton = DesignerUI.Button(row, Summary(), () => OpenLayers());
                Tooltip.Add(row.gameObject, label,
                    "Which layers' colliders the particles stop on: the ground, a roof, a car... Everything = as COZY made it. " +
                    "Nothing = they fall through everything, the biggest saving. To keep rain off a car but on a roof, put each on its own layer " +
                    "(Inspector > Layer) and tick only the roof's.");
            });
            var movingRow = Next(() => movingToggle = DesignerUI.ToggleRow(parent, "Hits moving objects", E().hitsMoving,
                v => { E().hitsMoving = v; update(); }));
            Tip(movingToggle, "Also stop on things that move (anything with a Rigidbody, like a driving car). Off saves a little more.");
            var splashRow = Next(() => splashToggle = DesignerUI.ToggleRow(parent, "Splashes", E().splashes,
                v => { E().splashes = v; update(); }));
            Tip(splashToggle, "A small splash or puff where a particle lands. Needs Collides with set to something.");
            var preciseRow = Next(() => preciseToggle = DesignerUI.ToggleRow(parent, "Precise hits", E().preciseHits,
                v => { E().preciseHits = v; update(); }));
            Tip(preciseToggle, "On = COZY's exact collision. Off = Unity's cheaper, approximate collision; it looks almost the same for rain and snow. " +
                               "Needs Collides with set to something.");
            var maxRow = Next(() => EnvSlider(parent, "Max particles", 0.05f, 1f, () => E().maxParticles, v => E().maxParticles = v,
                "Caps how many particles can exist at once, as a share of what the effect was made with. 1 = as made; " +
                "0.25 = a quarter. It only changes anything once the count above reaches the cap, so it matters for heavy " +
                "effects (rain, snow) and rarely for light ones (birds, fireflies), where lowering it too far just thins them out."));

            update = () =>
            {
                bool has = E().look != null;
                bool hits = E().collidesWith.value != 0;
                CozyEnvironmentDriver.PartsOf(E().look, out bool canHit, out bool canSplash);
                DesignerUI.SetButtonText(layersButton, canHit || !has ? Summary() : "(doesn't collide)");
                const string pick = "<b>Choose a Look first.</b>";
                const string noHit = "<b>This look doesn't collide with anything.</b>";
                const string setHit = "<b>Set Collides with to something to use this.</b>";
                foreach (var row in new[] { amountRow, tintRow, sizeRow, perfHeader, maxRow }) SetRowEnabled(row, has, pick);
                SetRowEnabled(layersRow, has && canHit, has ? noHit : pick);
                SetRowEnabled(movingRow, has && canHit && hits, !has ? pick : !canHit ? noHit : setHit);
                SetRowEnabled(preciseRow, has && canHit && hits, !has ? pick : !canHit ? noHit : setHit);
                SetRowEnabled(splashRow, has && canSplash && hits, !has ? pick : !canSplash ? "<b>This look has no splashes.</b>" : setHit);
                // Settings a chosen look can't use are hidden, not just greyed (with no look, all show greyed).
                noCollisionNote.gameObject.SetActive(has && !canHit);
                foreach (var row in new[] { layersRow, movingRow, preciseRow }) row.SetActive(!has || canHit);
                splashRow.SetActive(!has || canSplash);
            };
            update();
            OnRefresh(all =>
            {
                if (!all) return;
                lookRow.Set(E().look != null ? Mathf.Max(0, looks.IndexOf(E().look)) + 1 : 0);
                movingToggle.SetIsOnWithoutNotify(E().hitsMoving);
                splashToggle.SetIsOnWithoutNotify(E().splashes);
                preciseToggle.SetIsOnWithoutNotify(E().preciseHits);
                update();
            });
        }

        /// <summary>Greys out and locks a row, still hoverable so its tooltip can say why.</summary>
        private static void SetRowEnabled(GameObject row, bool on, string whyOff)
        {
            if (row == null) return;
            if (!row.TryGetComponent<CanvasGroup>(out var group)) group = row.AddComponent<CanvasGroup>();
            group.alpha = on ? 1f : 0.35f;
            group.interactable = on;
            group.blocksRaycasts = true;
            Tooltip.SetPrefix(row, on ? null : whyOff);
        }

        #endregion

        /// <summary>
        /// When the sun rises and sets (24-hour clock), either set directly or from a season.
        /// With seasons on, the times are the season's and shown greyed out; turning seasons off
        /// keeps them, ready to adjust.
        /// </summary>
        private void BuildDayAndNight(Transform parent)
        {
            var body = DesignerUI.Foldout(parent, "Day and night", true).Body;
            DayAndNight D() => Env.dayNight;   // read each time: New swaps in a fresh environment
            DesignerUI.Note(body, "When the sun rises and sets, on a 24-hour clock (17:30 = 5:30 pm). " +
                                  "Your By time colours follow the sun, so they move with these times.");

            Action show = null;
            var seasonToggle = DesignerUI.ToggleRow(body, "Use seasons", D().useSeasons, v =>
            {
                // Turning seasons off keeps the season's times, so you can adjust from there.
                if (!v) DayAndNight.SeasonTimes(D().season, out D().sunrise, out D().sunset);
                D().useSeasons = v;
                show();
            });
            Tip(seasonToggle, "On = pick a season and it sets sunrise and sunset (shown greyed out below). " +
                              "Off = set the times yourself. Turning it off keeps the season's times so you can adjust them.");

            var seasonNames = Enum.GetNames(typeof(Season)).ToList();
            var seasonRow = DesignerUI.ChoiceRow(body, "Season", seasonNames, (int)D().season, i => { D().season = (Season)i; show(); });
            Tip(seasonRow.Button, "Typical times: Spring 06:30-19:00, Summer 05:30-21:00, Autumn 07:00-18:30, Winter 07:30-16:30.");

            float Rise() { D().Times(out var r, out _); return r; }
            float Set() { D().Times(out _, out var s); return s; }
            var riseRow = TimeRow(body, "Sunrise (24-hour)", Rise,
                v => D().sunrise = Mathf.Clamp(v, DayAndNight.MinGap * 0.5f, D().sunset - DayAndNight.MinGap),
                "When the sun comes up over the horizon, on a 24-hour clock. Type it as 07:30 or drag. Must be at least an hour before sunset.");
            var setRow = TimeRow(body, "Sunset (24-hour)", Set,
                v => D().sunset = Mathf.Clamp(v, D().sunrise + DayAndNight.MinGap, 24f - DayAndNight.MinGap * 0.5f),
                "When the sun goes down below the horizon, on a 24-hour clock (17:30 = 5:30 pm). Type it as 17:30 or drag.");
            var noon = DesignerUI.Note(body, "");

            show = () =>
            {
                seasonToggle.SetIsOnWithoutNotify(D().useSeasons);
                seasonRow.Set((int)D().season);
                seasonRow.Button.transform.parent.gameObject.SetActive(D().useSeasons);
                riseRow(!D().useSeasons);
                setRow(!D().useSeasons);
                noon.text = (D().useSeasons ? "Set by the season. Turn Use seasons off to change them. " : "") +
                            $"The sun is highest halfway between, at {Clock((Rise() + Set()) * 0.5f)}.";
            };
            show();
            OnRefresh(all => { if (all) show(); });
        }

        /// <summary>
        /// A time of day as a slider (snaps to 5 minutes) and a box that shows and takes 24-hour
        /// times (07:30, 7:30, 0730 or 7). Returns a function that refreshes it and sets whether it can be edited.
        /// </summary>
        private Action<bool> TimeRow(Transform parent, string label, Func<float> get, Action<float> set, string tip)
        {
            var row = DesignerUI.Row(parent, label);
            var l = DesignerUI.Label(row, label);
            TMP_InputField field = null;
            Slider slider = null;
            void Show()
            {
                slider.SetValueWithoutNotify(get());
                if (!field.isFocused) field.SetTextWithoutNotify(Clock(get()));
            }
            slider = DesignerUI.Slider(row, 0f, 24f, get(), v => { set(Mathf.Round(v * 12f) / 12f); Show(); });
            field = DesignerUI.InputField(row, Clock(get()), "hh:mm", null, text =>
            {
                if (TryParseClock(text, out float hours)) set(hours);
                field.SetTextWithoutNotify(Clock(get()));
                slider.SetValueWithoutNotify(get());
            }, 64f);
            Tooltip.Add(row.gameObject, l, tip);
            return editable =>
            {
                slider.interactable = editable;
                field.interactable = editable;
                Show();
            };
        }

        /// <summary>Reads a 24-hour time typed as 07:30, 7:30, 7h30, 0730 or 7.</summary>
        private static bool TryParseClock(string text, out float hours)
        {
            hours = 0f;
            text = (text ?? "").Trim();
            int h, m = 0;
            var parts = text.Split(':', 'h', 'H');
            if (parts.Length == 2)
            {
                if (!int.TryParse(parts[0], out h) || !int.TryParse(parts[1], out m)) return false;
            }
            else if (parts.Length == 1 && text.Length >= 3 && int.TryParse(text, out int hhmm)) { h = hhmm / 100; m = hhmm % 100; }
            else if (parts.Length == 1 && int.TryParse(text, out h)) { }
            else return false;
            if (h < 0 || h > 24 || m < 0 || m > 59) return false;
            hours = Mathf.Min(h + m / 60f, 24f);
            return true;
        }

        #region Rows

        private void TimeNote(Transform parent)
        {
            DesignerUI.Note(parent, "<b>All day</b> = one value.  <b>By time</b> = it changes through the day: editing it here sets it for the time on the timeline. " +
                                    "Click either button to see the whole day: colours open the day palette, numbers open a graph. The number shows how many keys are set.");
            DesignerUI.Button(parent, "Open day palette (colours)", () => palette.Open(null));
        }

        /// <summary>"Sky / Lighting": the window and section a row sits in, to group rows in the day palette.</summary>
        private string GroupOf(Transform parent)
        {
            string section = null;
            for (var t = parent; t != null && section == null; t = t.parent)
                if (t.name.StartsWith("Foldout: ")) section = t.name.Substring("Foldout: ".Length);
            string window = building != null ? building.TitleLabel.text : "";
            return section != null ? $"{window} / {section}" : window;
        }

        /// <summary>
        /// A row for one of COZY's atmosphere values: a colour or a slider, plus an All day / By
        /// time switch. show/store convert to a friendlier number on screen if given.
        /// </summary>
        private void AtmoRow(Transform parent, string fieldName, string label, float? min = null, float? max = null,
            Func<float, float> show = null, Func<float, float, float> store = null, bool allDayOnly = false, string tip = null,
            Func<string> readout = null, bool byTimeOnly = false)
        {
            var field = typeof(AtmosphereProfile).GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            if (field == null || field.FieldType != typeof(VariableProperty))
            {
                DesignerUI.Note(parent, $"({label}: not in this COZY version)");
                return;
            }

            var attr = field.GetCustomAttribute<CozyPropertyTypeAttribute>();
            bool isColor = attr != null ? attr.color : fieldName.EndsWith("Color");

            VariableProperty P()
            {
                var p = (VariableProperty)field.GetValue(Atmo);
                if (p == null) { p = new VariableProperty(); field.SetValue(Atmo, p); }
                return p;
            }

            // Some values make no sense changing through the day (e.g. the sun's path): keep them fixed.
            if (allDayOnly) TimeKeys.SetByTime(P(), false, isColor, Day);
            // Others COZY always changes through the day (stars fade in at night): no All day option.
            void KeepByTime() { if (byTimeOnly && !TimeKeys.ByTime(P())) TimeKeys.SetByTime(P(), true, isColor, Day); }
            KeepByTime();

            Func<float, float> toShown = show ?? (v => v);
            Button modeButton = null;
            Action<bool> refreshValue;
            var dayValue = new DayValue { Label = label, Group = GroupOf(parent), IsColor = isColor, Get = P, ByTimeOnly = byTimeOnly };
            // The graph shows the same numbers as the slider (only for conversions that don't need the old value).
            if (show != null && store != null && !allDayOnly) { dayValue.Show = show; dayValue.Store = s => store(s, 0f); }

            if (isColor)
            {
                var row = DesignerUI.ColorRow(parent, label, TimeKeys.ColorAt(P(), Day), true, col => TimeKeys.SetColor(P(), col, Day));
                modeButton = DesignerUI.Button(row.Root, "", null, 78f);
                Tooltip.Add(row.Root.gameObject, row.Label, tip);
                refreshValue = all => { if (all || TimeKeys.ByTime(P())) row.SetWithoutNotify(TimeKeys.ColorAt(P(), Day)); };
            }
            else
            {
                float value = toShown(TimeKeys.FloatAt(P(), Day));
                float lo = min ?? (attr != null && attr.min != attr.max ? attr.min : 0f);
                float hi = max ?? (attr != null && attr.min != attr.max ? attr.max : Mathf.Max(1f, Mathf.Abs(value) * 2f));
                dayValue.Min = lo;
                dayValue.Max = hi;
                var row = DesignerUI.SliderRow(parent, label, lo, hi, value, v =>
                {
                    float stored = store != null ? store(v, TimeKeys.FloatAt(P(), Day)) : v;
                    TimeKeys.SetFloat(P(), stored, Day);
                });
                // Optional live note after the number, e.g. how far a fog distance is in metres right now.
                TextMeshProUGUI extra = null;
                if (readout != null)
                {
                    extra = DesignerUI.Text(row.Root, readout(), DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
                    DesignerUI.Layout(extra, preferredWidth: 66f, flexibleWidth: 0f);
                }
                modeButton = DesignerUI.Button(row.Root, "", null, 78f);
                Tooltip.Add(row.Root.gameObject, row.Label, tip);
                refreshValue = all =>
                {
                    if (all || TimeKeys.ByTime(P())) row.SetWithoutNotify(toShown(TimeKeys.FloatAt(P(), Day)));
                    if (extra != null) extra.text = readout();
                };
            }

            if (allDayOnly)
            {
                modeButton.gameObject.SetActive(false);
                OnRefresh(all => { if (all) TimeKeys.SetByTime(P(), false, isColor, Day); refreshValue(all); });
                return;
            }

            void ShowMode()
            {
                var p = P();
                DesignerUI.SetButtonText(modeButton, TimeKeys.ByTime(p) ? $"By time ({TimeKeys.KeyCount(p, isColor)})" : "All day");
                DesignerUI.SetButtonColor(modeButton, TimeKeys.ByTime(p) ? DesignerUI.Style.AccentDim : DesignerUI.Style.Field);
            }

            dayValues.Add(dayValue);
            // All day -> By time, then open the day editor. Going back to All day is a button in the editor.
            modeButton.onClick.AddListener(() =>
            {
                if (!TimeKeys.ByTime(P())) TimeKeys.SetByTime(P(), true, isColor, Day);
                if (isColor) palette.Open(dayValue);
                else graph.Open(dayValue);
                ShowMode();
                refreshValue(true);
            });
            Tooltip.Add(modeButton.gameObject, null, byTimeOnly
                ? (isColor ? "Opens the day palette with this colour." : "Opens this value's graph through the day.") +
                  " COZY always changes this through the day, so it has no All day option."
                : isColor
                    ? "Opens the day palette with this colour. If it's All day, it starts changing through the day (no change until you add keys)."
                    : "Opens this value's graph through the day. If it's All day, it starts changing through the day (no change until you add keys).");
            ShowMode();
            OnRefresh(all =>
            {
                if (all) KeepByTime();
                refreshValue(all);
                ShowMode();
            });
        }

        /// <summary>A slider for a value on the environment itself (same all day).</summary>
        private void EnvSlider(Transform parent, string label, float min, float max, Func<float> get, Action<float> set, string tip = null)
        {
            var row = DesignerUI.SliderRow(parent, label, min, max, get(), v => set(v));
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(get()); });
        }

        private void EnvColor(Transform parent, string label, Func<Color> get, Action<Color> set, bool hdr = true, string tip = null)
        {
            var row = DesignerUI.ColorRow(parent, label, get(), hdr, v => set(v));
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(get()); });
        }

        /// <summary>Hover help for a row built by the kit that only hands back its control (choice, toggle).</summary>
        private static void Tip(Component control, string tip)
        {
            if (control == null || string.IsNullOrEmpty(tip)) return;
            var row = control.transform.parent;
            var label = row.childCount > 0 ? row.GetChild(0).GetComponent<TextMeshProUGUI>() : null;
            Tooltip.Add(row.gameObject, label, tip);
        }

        /// <summary>A flat direction (x, z) edited as a compass angle and a speed.</summary>
        private void DirectionRow(Transform parent, string label, Func<Vector3> get, Action<Vector3> set, string tip = null)
        {
            Vector3 v0 = get();
            float angle = Mathf.Repeat(Mathf.Atan2(v0.x, v0.z) * Mathf.Rad2Deg, 360f);
            float length = new Vector2(v0.x, v0.z).magnitude;
            SliderRow angleRow = null, lengthRow = null;
            void Apply()
            {
                float a = angleRow.Slider.value * Mathf.Deg2Rad;
                float s = lengthRow.Slider.value;
                set(new Vector3(Mathf.Sin(a) * s, get().y, Mathf.Cos(a) * s));
            }
            angleRow = DesignerUI.SliderRow(parent, label + " (°)", 0f, 360f, angle, _ => Apply());
            lengthRow = DesignerUI.SliderRow(parent, label.Replace("direction", "speed"), 0f, Mathf.Max(1f, length * 2f), length, _ => Apply());
            Tooltip.Add(angleRow.Root.gameObject, angleRow.Label, tip);
            Tooltip.Add(lengthRow.Root.gameObject, lengthRow.Label, tip);
            OnRefresh(all =>
            {
                if (!all) return;
                var v = get();
                var flat = new Vector2(v.x, v.z);
                if (flat.magnitude > lengthRow.Slider.maxValue) lengthRow.Slider.maxValue = flat.magnitude * 2f;
                angleRow.SetWithoutNotify(Mathf.Repeat(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, 360f));
                lengthRow.SetWithoutNotify(flat.magnitude);
            });
        }

        /// <summary>Choose a texture for one of the atmosphere's texture slots.</summary>
        private void TextureRow(Transform parent, string fieldName, string label, string tip = null)
        {
            var field = typeof(AtmosphereProfile).GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            if (field == null || !typeof(Texture).IsAssignableFrom(field.FieldType))
            {
                DesignerUI.Note(parent, $"({label}: not in this COZY version)");
                return;
            }

            var current = (Texture)field.GetValue(Atmo);
            // Offer textures of the same kind (2D or cube) as the slot holds now.
            var options = textureLibrary.Where(t => t != null && (current == null || t.dimension == current.dimension)).Distinct().OrderBy(t => t.name).ToList();
            if (current != null && !options.Contains(current)) options.Insert(0, current);
            var names = new List<string> { "(none)" };
            names.AddRange(options.Select(t => t.name));

            var row = DesignerUI.ChoiceRow(parent, label, names, current != null ? options.IndexOf(current) + 1 : 0,
                i => field.SetValue(Atmo, i == 0 ? null : options[i - 1]));
            Tip(row.Button, tip);
            OnRefresh(all =>
            {
                if (!all) return;
                var now = (Texture)field.GetValue(Atmo);
                if (now != null && !options.Contains(now)) { options.Add(now); row.Options.Add(now.name); }
                row.Set(now != null ? options.IndexOf(now) + 1 : 0);
            });
        }

        /// <summary>In the editor, offers all of COZY's sky and cloud textures, plus the ones in use.</summary>
        private void FillTextureLibrary()
        {
#if UNITY_EDITOR
            foreach (var guid in AssetDatabase.FindAssets("t:Texture", new[] { "Packages/com.distantlands.cozy.core/Content/Art/Textures" }))
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(guid));
                if (t != null && !textureLibrary.Contains(t)) textureLibrary.Add(t);
            }
#endif
            foreach (var f in typeof(AtmosphereProfile).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (typeof(Texture).IsAssignableFrom(f.FieldType) && f.GetValue(Atmo) is Texture t && !textureLibrary.Contains(t))
                    textureLibrary.Add(t);
        }

        #endregion
    }
}
