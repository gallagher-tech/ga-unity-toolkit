using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DistantLands.Cozy;
using DistantLands.Cozy.Data;
using GAToolkit.Weather;
using GAToolkit.Weather.Cozy;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

using GAToolkit.Examples.DesignerKit;

namespace GAToolkit.Examples.CozyDesigner
{
    /// <summary>
    /// Play-mode weather designer for COZY. Press Play and design everything on screen; COZY's
    /// own inspector is never needed.
    ///
    /// Windows (open from the toolbar; drag by the title, resize from the corner):
    /// - States: pick, search, create and duplicate weather states; save them.
    /// - Weather: edit the state on screen: its COZY profiles and their clouds, fog, wind, rain,
    ///   filter... plus its transition and lightning rules.
    /// - Look: cloud, sky and fog style for the scene.
    /// - Atmosphere: sky, cloud, fog and light colours, keyed at moments of the day.
    /// - Timeline: scrub, play and jump through the day.
    ///
    /// Everything is edited on Play-mode copies and written back only on Save (editor only).
    /// Keys: H hides the UI. Hold the right mouse button and move to look around.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Cozy Weather Designer")]
    [DefaultExecutionOrder(100)] // after the WeatherManager and adapter have started
    public class CozyWeatherDesigner : MonoBehaviour
    {
        #region Inspector

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private WeatherManager weatherManager;

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private CozyWeatherAdapter cozyAdapter;

        [SerializeField, Tooltip("Weather states to design. Saved states are added here automatically when Play stops.")]
        private List<CozyWeatherState> states = new List<CozyWeatherState>();

        [SerializeField, Tooltip("Where new and copied assets are saved. Assets in packages (COZY's, the toolkit's samples) are never overwritten.")]
        private string saveFolder = "Assets/Weather Designer";

        [SerializeField, Tooltip("Also list states already saved in the save folder.")]
        private bool includeSavedStates = true;

        [SerializeField, Tooltip("Hold the right mouse button to look around.")]
        private bool cameraLook = true;

        [SerializeField, Min(0.01f)] private float lookSensitivity = 0.15f;

        #endregion

        #region State

        private WorkingSet ws;
        private DayKeys dayKeys;
        private Canvas canvas;
        private CozyWeather Sphere => cozyAdapter != null ? cozyAdapter.CozySphere : null;

        private DesignerWindow statesWindow, weatherWindow, lookWindow, atmosphereWindow, timelineWindow;

        // States window
        private string search = "";
        private RectTransform stateList;
        private bool instantSwitch;
        private TMP_InputField saveAsField;

        // Weather window
        private WeatherState shownState;
        private bool wasTransitioning;

        // Atmosphere window
        private DayMoment? editMoment;
        private TextMeshProUGUI editingLabel;
        private readonly List<Action> atmosphereRefreshers = new List<Action>();
        private readonly Dictionary<DayMoment, (Toggle toggle, Button button)> momentRows = new Dictionary<DayMoment, (Toggle, Button)>();
        private readonly List<(VariableProperty prop, bool isColor)> atmosphereProps = new List<(VariableProperty, bool)>();
        private float nextRefresh;

        // Timeline window
        private Slider timeSlider;
        private RectTransform markerLayer;
        private TextMeshProUGUI timeLabel, readoutLabel, statusLabel;
        private Button playButton;
        private bool scrubbing;
        private float playSpeed = 0.5f;
        private static readonly float[] Speeds = { 0.05f, 0.1f, 0.25f, 0.5f, 1f, 2f, 4f };

        // Camera
        private float yaw, pitch;

        #endregion

        #region Life cycle

        void Start()
        {
            CozyFieldRows.Register();
            if (weatherManager == null) weatherManager = WeatherManager.Instance != null ? WeatherManager.Instance : FindAnyObjectByType<WeatherManager>();
            if (cozyAdapter == null) cozyAdapter = FindAnyObjectByType<CozyWeatherAdapter>();
            if (weatherManager == null || cozyAdapter == null || Sphere == null)
            {
                Debug.LogError("[Weather Designer] Needs a WeatherManager, a Cozy Weather Adapter and a COZY weather sphere in the scene.", this);
                enabled = false;
                return;
            }

            cozyAdapter.InstanceSkyMaterials();
            BuildWorkingSet();

            DesignerUI.EnsureEventSystem();
            canvas = DesignerUI.CreateCanvas("Weather Designer UI", transform);
            ColorPicker.Canvas = canvas.transform;
            BuildToolbar();
            BuildTimelineWindow();
            BuildStatesWindow();
            BuildWeatherWindow();
            BuildLookWindow();
            BuildAtmosphereWindow();
            lookWindow.SetVisible(false);
            atmosphereWindow.SetVisible(false);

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
            if (ws == null) return;

            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.hKey.wasPressedThisFrame && !AnyInputFocused())
                canvas.enabled = !canvas.enabled;

            UpdateCamera();

            if (weatherManager.IsTransitioning != wasTransitioning)
            {
                wasTransitioning = weatherManager.IsTransitioning;
                RebuildStateList();
            }

            if (weatherManager.TargetState != shownState)
                RebuildWeatherWindow();

            UpdateTimeline();

            // Leaving a moment (scrubbing or playing) stops per-moment editing.
            if (editMoment.HasValue && Mathf.Abs(Mathf.DeltaAngle(weatherManager.TimeOfDayHours * 15f, DayMoments.Hour(editMoment.Value, Sphere) * 15f)) > 0.2f)
                SetEditMoment(null);

            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.2f;
                if (atmosphereWindow.Visible && !editMoment.HasValue)
                    foreach (var r in atmosphereRefreshers) r();
            }
        }

        private static bool AnyInputFocused()
        {
            var selected = UnityEngine.EventSystems.EventSystem.current != null ? UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<TMP_InputField>() != null;
        }

        private void UpdateCamera()
        {
            var mouse = Mouse.current;
            var cam = Camera.main;
            if (!cameraLook || mouse == null || cam == null) return;
            if (mouse.rightButton.wasPressedThisFrame && DesignerUI.PointerOverUI) return;
            if (!mouse.rightButton.isPressed) return;

            Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
            yaw += d.x;
            pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
            cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        #endregion

        #region Working set

        private void BuildWorkingSet()
        {
            ws = new WorkingSet();
            dayKeys = new DayKeys(Sphere);

            // Look: a copy of the adapter's, or one describing the sphere as it is now.
            ws.LookSource = cozyAdapter.Look;
            if (ws.LookSource != null)
            {
                ws.LookWork = Instantiate(ws.LookSource);
                ws.LookWork.name = ws.LookSource.name;
            }
            else
            {
                ws.LookWork = ScriptableObject.CreateInstance<CozySceneLook>();
                ws.LookWork.name = "Scene Look";
                ws.LookWork.cloudStyle = Sphere.cloudStyle;
                ws.LookWork.skyStyle = Sphere.skyStyle;
                ws.LookWork.fogStyle = Sphere.fogStyle;
            }

            // Atmosphere: show a copy so edits never touch the asset until saved.
            var atmosphereModule = Sphere.atmosphereModule;
            if (atmosphereModule != null && atmosphereModule.atmosphereProfile != null)
            {
                ws.AtmosphereSource = atmosphereModule.atmosphereProfile;
                ws.AtmosphereWork = Instantiate(ws.AtmosphereSource);
                ws.AtmosphereWork.name = ws.AtmosphereSource.name;
                atmosphereModule.atmosphereProfile = ws.AtmosphereWork;
                ws.LookWork.atmosphere = ws.AtmosphereWork;
            }

            // States
            foreach (var s in states.Where(s => s != null)) ws.Add(s);
            if (includeSavedStates)
                foreach (var s in DesignerSaving.FindSavedStates(saveFolder)) ws.Add(s);

            // Swap whatever is showing for its working copy.
            var showing = weatherManager.TargetState as CozyWeatherState;
            var entry = (showing != null ? ws.FindBySource(showing) : null) ?? ws.States.FirstOrDefault();
            if (entry != null) weatherManager.SetWeatherImmediate(entry.Work);
        }

        private WorkingSet.StateEntry CurrentEntry =>
            weatherManager.TargetState is CozyWeatherState s ? ws.Find(s) : null;

        private void Status(string message)
        {
            if (statusLabel != null) statusLabel.text = message;
        }

        #endregion

        #region Toolbar

        private void BuildToolbar()
        {
            var bar = DesignerUI.NewRect("Toolbar", canvas.transform);
            bar.anchorMin = bar.anchorMax = new Vector2(0f, 1f);
            bar.pivot = new Vector2(0f, 1f);
            bar.anchoredPosition = new Vector2(10f, -10f);
            bar.sizeDelta = new Vector2(740f, 36f);
            DesignerUI.AddImage(bar.gameObject, DesignerUI.Style.TitleBar);
            var row = DesignerUI.Row(bar, "Buttons", 4f);
            DesignerUI.Stretch(row, 4f, 4f, 4f, 4f);

            DesignerUI.Button(row, "States", () => statesWindow.Toggle(), 90f);
            DesignerUI.Button(row, "Weather", () => weatherWindow.Toggle(), 90f);
            DesignerUI.Button(row, "Look", () => lookWindow.Toggle(), 90f);
            DesignerUI.Button(row, "Atmosphere", () => atmosphereWindow.Toggle(), 110f);
            DesignerUI.Button(row, "Timeline", () => timelineWindow.Toggle(), 90f);
            DesignerUI.Label(row, "H: hide UI    Right mouse: look", 230f, DesignerUI.Style.TextDim);
        }

        #endregion

        #region States window

        private void BuildStatesWindow()
        {
            statesWindow = DesignerWindow.Create(canvas.transform, "States", new Vector2(10f, 56f), new Vector2(320f, 600f));
            var c = statesWindow.Content;

            DesignerUI.InputField(c, "", "Search states...", v => { search = v; RebuildStateList(); });
            DesignerUI.ToggleRow(c, "Instant switch", instantSwitch, v => instantSwitch = v);

            var row = DesignerUI.Row(c);
            DesignerUI.Button(row, "New", () =>
            {
                var e = ws.CreateNew("New State");
                weatherManager.SetWeather(e.Work);
                RebuildStateList();
            });
            DesignerUI.Button(row, "Duplicate", () =>
            {
                var current = CurrentEntry;
                if (current == null) return;
                var e = ws.Duplicate(current);
                weatherManager.SetWeatherImmediate(e.Work);
                RebuildStateList();
            });

            var saveRow = DesignerUI.Row(c);
            DesignerUI.Button(saveRow, "Save", () => SaveCurrentState(null), color: DesignerUI.Style.AccentDim);
            var saveAsRow = DesignerUI.Row(c);
            saveAsField = DesignerUI.InputField(saveAsRow, "", "New name...", null);
            DesignerUI.Button(saveAsRow, "Save As", () => SaveCurrentState(saveAsField.text), 80f);

            DesignerUI.Header(c, "States");
            stateList = DesignerUI.Column(c, "State List", 2f);
            RebuildStateList();
        }

        private void SaveCurrentState(string saveAsName)
        {
            var entry = CurrentEntry;
            if (entry == null) { Status("No state on screen to save."); return; }
            if (saveAsName != null && string.IsNullOrWhiteSpace(saveAsName)) { Status("Type a name for Save As."); return; }
            Status(DesignerSaving.SaveState(ws, entry, saveAsName, saveFolder));
            if (saveAsField != null) saveAsField.SetTextWithoutNotify("");
            RebuildStateList();
            RebuildWeatherWindow();
        }

        private void RebuildStateList()
        {
            if (stateList == null) return;
            DesignerUI.ClearChildren(stateList);
            var target = weatherManager.TargetState;
            var current = weatherManager.CurrentState;

            foreach (var entry in ws.States)
            {
                string name = entry.Work.name;
                if (search.Length > 0 && name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;

                string label = name + (ws.IsDirty(entry) ? "  *" : "");
                if (entry.Work == target && weatherManager.IsTransitioning) label += "  (blending in)";
                var color = entry.Work == target ? DesignerUI.Style.AccentDim : DesignerUI.Style.Field;
                var e = entry;
                var b = DesignerUI.Button(stateList, label, () =>
                {
                    if (instantSwitch) weatherManager.SetWeatherImmediate(e.Work);
                    else weatherManager.SetWeather(e.Work);
                    RebuildStateList();
                }, color: color);
                b.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.MidlineLeft;
            }
        }

        #endregion

        #region Weather window

        private void BuildWeatherWindow()
        {
            weatherWindow = DesignerWindow.Create(canvas.transform, "Weather", new Vector2(340f, 56f), new Vector2(440f, 760f));
            RebuildWeatherWindow();
        }

        private void MarkStateDirty()
        {
            var e = CurrentEntry;
            if (e != null) e.Dirty = true;
            RebuildStateList();
        }

        private void RebuildWeatherWindow()
        {
            shownState = weatherManager.TargetState;
            if (weatherWindow == null) return;
            var c = weatherWindow.Content;
            DesignerUI.ClearChildren(c);
            RebuildStateList();

            var entry = CurrentEntry;
            if (entry == null)
            {
                DesignerUI.Note(c, "No designer state on screen. Pick one in the States window.");
                return;
            }
            var state = entry.Work;
            weatherWindow.TitleLabel.text = "Weather: " + state.name;

            var nameRow = DesignerUI.Row(c);
            DesignerUI.Label(nameRow, "Name");
            DesignerUI.InputField(nameRow, state.name, "Name", null, v =>
            {
                if (string.IsNullOrWhiteSpace(v) || v == state.name) return;
                state.name = v.Trim();
                weatherWindow.TitleLabel.text = "Weather: " + state.name;
                MarkStateDirty();
            });
            if (entry.Source == null)
                DesignerUI.Note(c, "Not saved yet.", DesignerUI.Style.Warning);

            // COZY profiles
            DesignerUI.Header(c, "COZY profiles mixed in this state");
            for (int i = 0; i < state.cozyProfiles.Count; i++)
                BuildProfileEntry(c, entry, state.cozyProfiles[i], i == 0);

            Button addButton = null;
            addButton = DesignerUI.Button(c, "+ Add COZY profile", () => ShowAddProfileMenu(entry, (RectTransform)addButton.transform));

            // Transition
            var t = DesignerUI.Foldout(c, "Transition into this state", false);
            var tr = state.transition;
            DesignerUI.SliderRow(t.Body, "Length (seconds)", 0f, 60f, tr.duration, v => { tr.duration = v; MarkStateDirty(); });
            WindowRows(t.Body, "Sky, fog, light", () => tr.atmosphereWindow, v => tr.atmosphereWindow = v);
            WindowRows(t.Body, "Rain, sleet, snow", () => tr.precipitationWindow, v => tr.precipitationWindow = v);
            WindowRows(t.Body, "Water", () => tr.waterWindow, v => tr.waterWindow = v);
            DesignerUI.Button(t.Body, "Replay transition into this state", () =>
            {
                var from = weatherManager.CurrentState != state ? weatherManager.CurrentState : ws.States.Select(s => s.Work).FirstOrDefault(s => s != state);
                if (from == null) return;
                weatherManager.SetWeatherImmediate(from);
                weatherManager.SetWeather(state);
            });

            // Lightning
            var l = DesignerUI.Foldout(c, "Lightning", false);
            var ln = state.lightning;
            DesignerUI.EnumRow(l.Body, "Automatic strikes", ln.ambientMode, v => { ln.ambientMode = v; MarkStateDirty(); });
            DesignerUI.SliderRow(l.Body, "Gap min (s)", 0.5f, 60f, ln.ambientInterval.x, v => { ln.ambientInterval.x = v; MarkStateDirty(); });
            DesignerUI.SliderRow(l.Body, "Gap max (s)", 0.5f, 60f, ln.ambientInterval.y, v => { ln.ambientInterval.y = v; MarkStateDirty(); });
            DesignerUI.ToggleRow(l.Body, "Manual strikes allowed", ln.allowManualStrikes, v => { ln.allowManualStrikes = v; MarkStateDirty(); });
            DesignerUI.ToggleRow(l.Body, "Strike on arrival", ln.strikeOnArrive, v => { ln.strikeOnArrive = v; MarkStateDirty(); });
            DesignerUI.Button(l.Body, "Strike now", () => { if (!weatherManager.Strike()) Status("Strike blocked: manual strikes are off for this state, or too soon after the last one."); });

            // Generic values
            var g = DesignerUI.Foldout(c, "Gameplay values (read by non-COZY systems)", false);
            DesignerUI.Note(g.Body, "Wind, waves and precipitation amounts other systems read (e.g. the water bridge). COZY ignores these. Applied the next time this state is switched to.");
            FieldRows.Build(g.Body, state, MarkStateDirty);
        }

        private void WindowRows(Transform parent, string label, Func<Vector2> get, Action<Vector2> set)
        {
            DesignerUI.SliderRow(parent, label + " start", 0f, 1f, get().x, v => { var w = get(); w.x = v; set(w); MarkStateDirty(); });
            DesignerUI.SliderRow(parent, label + " end", 0f, 1f, get().y, v => { var w = get(); w.y = v; set(w); MarkStateDirty(); });
        }

        private void BuildProfileEntry(Transform parent, WorkingSet.StateEntry entry, CozyProfileWeight pw, bool expanded)
        {
            if (pw == null) return;
            var profile = pw.profile;
            string title = profile != null ? profile.name : "(missing profile)";
            var f = DesignerUI.Foldout(parent, title, expanded);
            var body = f.Body;

            DesignerUI.SliderRow(body, "Amount", 0f, 2f, pw.weight, v => { pw.weight = v; cozyAdapter.RefreshWeights(); MarkStateDirty(); });
            DesignerUI.EnumRow(body, "Fades in with", pw.blendWith, v => { pw.blendWith = v; MarkStateDirty(); });

            if (profile == null) return;

            var others = ws.UsersOf(profile, entry);
            if (others.Count > 0)
            {
                DesignerUI.Note(body, "Shared with: " + string.Join(", ", others.Select(o => o.Work.name)) + ". Edits below change those states too.", DesignerUI.Style.Warning);
                DesignerUI.Button(body, "Make a separate copy for this state", () =>
                {
                    pw.profile = ws.CloneProfile(profile, $"{profile.name} ({entry.Work.name})");
                    cozyAdapter.RefreshWeights();
                    MarkStateDirty();
                    RebuildWeatherWindow();
                });
            }

            if (profile.FX != null)
            {
                foreach (var fx in profile.FX)
                {
                    if (fx == null) continue;
                    var ff = DesignerUI.Foldout(body, FxTitle(fx), fx is CloudFX);
                    if (!ws.FxSource.ContainsKey(fx))
                    {
                        DesignerUI.Note(ff.Body, "Combined effects can't be edited here yet.");
                        continue;
                    }
                    int rows = FieldRows.Build(ff.Body, fx, () => { ws.MarkFxDirty(profile, fx); RebuildStateList(); });
                    if (rows == 0) DesignerUI.Note(ff.Body, "Nothing to tune here.");
                }
            }

            DesignerUI.Button(body, "Remove from this state", () =>
            {
                entry.Work.cozyProfiles.Remove(pw);
                cozyAdapter.RefreshWeights();
                MarkStateDirty();
                RebuildWeatherWindow();
            });
        }

        private static string FxTitle(FXProfile fx)
        {
            string type = fx.GetType().Name;
            if (type.EndsWith("FX")) type = type.Substring(0, type.Length - 2);
            return $"{DesignerUI.Nicify(type)}:  {fx.name}";
        }

        private void ShowAddProfileMenu(WorkingSet.StateEntry entry, RectTransform anchor)
        {
            var profiles = DesignerSaving.FindAllProfiles(ws);
            if (profiles.Count == 0) { Status("No COZY weather profiles found."); return; }
            PopupMenu.Show(anchor, profiles.Select(p => p.name).ToList(), -1, i =>
            {
                entry.Work.cozyProfiles.Add(new CozyProfileWeight { profile = ws.WorkProfile(profiles[i]), weight = 1f });
                cozyAdapter.RefreshWeights();
                MarkStateDirty();
                RebuildWeatherWindow();
            });
        }

        #endregion

        #region Look window

        private void BuildLookWindow()
        {
            lookWindow = DesignerWindow.Create(canvas.transform, "Look", new Vector2(790f, 56f), new Vector2(380f, 300f));
            var c = lookWindow.Content;
            var look = ws.LookWork;

            DesignerUI.Note(c, "How the sky is drawn in this scene. Applies to every weather state.");
            DesignerUI.EnumRow(c, "Clouds", look.cloudStyle, v => { look.cloudStyle = v; ApplyStyles(); });
            DesignerUI.EnumRow(c, "Sky", look.skyStyle, v => { look.skyStyle = v; ApplyStyles(); });
            DesignerUI.EnumRow(c, "Fog", look.fogStyle, v => { look.fogStyle = v; ApplyStyles(); });
            DesignerUI.Button(c, "Save look + atmosphere", SaveLook, color: DesignerUI.Style.AccentDim);
            DesignerUI.Note(c, ws.LookSource != null ? "Saves to: " + ws.LookSource.name : "This scene has no look yet. Saving creates one and assigns it when Play stops.");
        }

        private void ApplyStyles()
        {
            var look = ws.LookWork;
            cozyAdapter.SetStyles(look.cloudStyle, look.skyStyle, look.fogStyle);
            ws.LookDirty = true;
        }

        private void SaveLook() => Status(DesignerSaving.SaveLook(ws, saveFolder));

        #endregion

        #region Atmosphere window

        private static readonly (string group, string[] prefixes)[] AtmosphereGroups =
        {
            ("Sky", new[] { "sky", "gradient", "galaxy", "star", "constellation", "rainbow", "lightScattering" }),
            ("Sun & moon", new[] { "sunSize", "sunDirection", "sunPitch", "sunColor", "sunFalloff", "sunFlare", "moonColor", "moonFalloff", "moonFlare" }),
            ("Light", new[] { "sunlight", "moonlight", "ambient", "shadow" }),
            ("Clouds", new[] { "cloud", "highAltitude", "cirr", "chemtrails", "acScale", "clipping", "texture", "spherize" }),
            ("Fog", new[] { "fog", "heightFog" }),
        };

        private void BuildAtmosphereWindow()
        {
            atmosphereWindow = DesignerWindow.Create(canvas.transform, "Atmosphere", new Vector2(1480f, 56f), new Vector2(430f, 820f));
            var c = atmosphereWindow.Content;
            var atmosphere = ws.AtmosphereWork;
            if (atmosphere == null)
            {
                DesignerUI.Note(c, "The COZY sphere has no atmosphere profile.");
                return;
            }

            DesignerUI.Note(c, "Values ticked 'Day' change through the day. To edit one, jump to a moment (here or on the timeline), then change it. Unticked values stay the same all day.");

            // Moments
            var mf = DesignerUI.Foldout(c, $"Moments of the day (up to {DayMoments.MaxActive})", true);
            foreach (var m in DayMoments.All)
            {
                var moment = m;
                var row = DesignerUI.Row(mf.Body);
                var toggle = DesignerUI.Toggle(row, (ws.LookWork.activeMoments & m) != 0 || m == DayMoment.Midnight, on => SetMomentActive(moment, on));
                if (m == DayMoment.Midnight) toggle.interactable = false;
                var button = DesignerUI.Button(row, MomentLabel(m), () => JumpTo(moment));
                button.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.MidlineLeft;
                momentRows[m] = (toggle, button);
            }

            editingLabel = DesignerUI.Note(c, "");

            // Day-varying values, grouped
            var fields = typeof(AtmosphereProfile).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.FieldType == typeof(VariableProperty))
                .ToList();
            var used = new HashSet<FieldInfo>();
            foreach (var (group, prefixes) in AtmosphereGroups)
            {
                var inGroup = fields.Where(f => !used.Contains(f) && prefixes.Any(p => f.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList();
                if (inGroup.Count == 0) continue;
                var gf = DesignerUI.Foldout(c, group, group == "Sky");
                foreach (var f in inGroup) { used.Add(f); BuildVariableRow(gf.Body, atmosphere, f); }
            }
            var rest = fields.Where(f => !used.Contains(f)).ToList();
            if (rest.Count > 0)
            {
                var of = DesignerUI.Foldout(c, "Other", false);
                foreach (var f in rest) BuildVariableRow(of.Body, atmosphere, f);
            }

            var sf = DesignerUI.Foldout(c, "Other settings", false);
            FieldRows.Build(sf.Body, atmosphere, () => ws.LookDirty = true);

            DesignerUI.Button(c, "Save look + atmosphere", SaveLook, color: DesignerUI.Style.AccentDim);
            SetEditMoment(null);
        }

        private string MomentLabel(DayMoment m) => $"{DayMoments.Label(m)}   {FormatHour(DayMoments.Hour(m, Sphere))}";

        private void BuildVariableRow(Transform parent, AtmosphereProfile atmosphere, FieldInfo field)
        {
            var prop = (VariableProperty)field.GetValue(atmosphere);
            if (prop == null) return;
            var attr = field.GetCustomAttribute<CozyPropertyTypeAttribute>();
            bool isColor = attr != null && attr.color;
            atmosphereProps.Add((prop, isColor));
            string label = DesignerUI.Nicify(field.Name);

            var row = DesignerUI.Row(parent, label);
            DesignerUI.Label(row, label, 140f);
            var dayToggle = DesignerUI.Toggle(row, dayKeys.IsByDay(prop), null);
            DesignerUI.Label(row, "Day", 30f, DesignerUI.Style.TextDim);

            Action refresh;
            Action<bool> setInteractable;

            if (isColor)
            {
                Color current = dayKeys.ColorNow(prop);
                Button swatch = null;
                swatch = DesignerUI.ColorSwatch(row, current, () =>
                {
                    Color start = editMoment.HasValue && dayKeys.IsByDay(prop) ? dayKeys.GetColor(prop, editMoment.Value) : prop.colorVal;
                    string title = label + (dayKeys.IsByDay(prop) && editMoment.HasValue ? $" at {DayMoments.Label(editMoment.Value)}" : "");
                    ColorPicker.Open(title, start, true, col =>
                    {
                        if (dayKeys.IsByDay(prop))
                        {
                            if (!editMoment.HasValue) return;
                            dayKeys.SetColor(prop, editMoment.Value, col, ws.LookWork.activeMoments, true);
                        }
                        else prop.colorVal = col;
                        ShowSwatch(swatch, col);
                        ws.LookDirty = true;
                    });
                });
                refresh = () => ShowSwatch(swatch, editMoment.HasValue && dayKeys.IsByDay(prop) ? dayKeys.GetColor(prop, editMoment.Value) : dayKeys.ColorNow(prop));
                setInteractable = on => { swatch.interactable = on; swatch.targetGraphic.canvasRenderer.SetAlpha(on ? 1f : 0.45f); };
            }
            else
            {
                float min = attr != null && attr.min != attr.max ? attr.min : 0f;
                float max = attr != null && attr.min != attr.max ? attr.max : Mathf.Max(1f, Mathf.Abs(dayKeys.FloatNow(prop)) * 2f);
                var slider = DesignerUI.Slider(row, min, max, dayKeys.FloatNow(prop), v =>
                {
                    if (dayKeys.IsByDay(prop))
                    {
                        if (!editMoment.HasValue) return;
                        dayKeys.SetFloat(prop, editMoment.Value, v, ws.LookWork.activeMoments, false);
                    }
                    else prop.floatVal = v;
                    ws.LookDirty = true;
                });
                refresh = () =>
                {
                    float v = editMoment.HasValue && dayKeys.IsByDay(prop) ? dayKeys.GetFloat(prop, editMoment.Value) : dayKeys.FloatNow(prop);
                    if (v > slider.maxValue) slider.maxValue = v;
                    if (v < slider.minValue) slider.minValue = v;
                    slider.SetValueWithoutNotify(v);
                };
                setInteractable = on => slider.interactable = on;
            }

            Action update = () =>
            {
                bool byDay = dayKeys.IsByDay(prop);
                setInteractable(!byDay || editMoment.HasValue);
                refresh();
            };
            dayToggle.onValueChanged.AddListener(on =>
            {
                dayKeys.SetByDay(prop, on, ws.LookWork.activeMoments, isColor);
                ws.LookDirty = true;
                update();
            });
            atmosphereRefreshers.Add(update);
            update();
        }

        private static void ShowSwatch(Button swatch, Color c)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            swatch.targetGraphic.color = max > 1f ? new Color(c.r / max, c.g / max, c.b / max, 1f) : new Color(c.r, c.g, c.b, 1f);
        }

        private void SetMomentActive(DayMoment m, bool on)
        {
            var look = ws.LookWork;
            if (on && (look.activeMoments & m) == 0 && DayMoments.Count(look.activeMoments | DayMoment.Midnight) >= DayMoments.MaxActive)
            {
                momentRows[m].toggle.SetIsOnWithoutNotify(false);
                Status($"Up to {DayMoments.MaxActive} moments can be on. Turn one off first.");
                return;
            }
            look.activeMoments = on ? look.activeMoments | m : look.activeMoments & ~m;
            look.activeMoments |= DayMoment.Midnight;
            dayKeys.RebuildAll(atmosphereProps, look.activeMoments);
            ws.LookDirty = true;
            if (!on && editMoment == m) SetEditMoment(null);
            RebuildMarkers();
        }

        private void JumpTo(DayMoment m)
        {
            weatherManager.HoursPerSecond = 0f;
            UpdatePlayButton();
            weatherManager.SetTimeOfDay(DayMoments.Hour(m, Sphere));
            bool active = (ws.LookWork.activeMoments & m) != 0 || m == DayMoment.Midnight;
            SetEditMoment(active ? m : (DayMoment?)null);
            if (!active) Status($"{DayMoments.Label(m)} is not on, so day colours can't be keyed there. Tick it in the Atmosphere window.");
        }

        private void SetEditMoment(DayMoment? m)
        {
            editMoment = m;
            if (editingLabel != null)
            {
                editingLabel.text = m.HasValue
                    ? $"Editing day colours at <b>{DayMoments.Label(m.Value)}</b> ({FormatHour(DayMoments.Hour(m.Value, Sphere))})."
                    : "Not at a moment: 'Day' values show what's on screen. Jump to a moment to edit them.";
                editingLabel.color = m.HasValue ? DesignerUI.Style.Accent : DesignerUI.Style.TextDim;
            }
            foreach (var pair in momentRows)
                DesignerUI.SetButtonColor(pair.Value.button, pair.Key == m ? DesignerUI.Style.AccentDim : DesignerUI.Style.Field);
            foreach (var r in atmosphereRefreshers) r();
            RebuildMarkers();
        }

        #endregion

        #region Timeline window

        private void BuildTimelineWindow()
        {
            timelineWindow = DesignerWindow.Create(canvas.transform, "Timeline", new Vector2(10f, 920f), new Vector2(1900f, 150f), scroll: false, closable: true);
            var c = timelineWindow.Content;

            var top = DesignerUI.Row(c, "Controls");
            playButton = DesignerUI.Button(top, "Play", TogglePlay, 80f);
            var speedNames = Speeds.Select(s => $"{s:0.##} h/s").ToList();
            int speedIndex = Array.IndexOf(Speeds, playSpeed);
            var speedRow = DesignerUI.Row(top, "Speed");
            DesignerUI.Layout(speedRow, preferredWidth: 220f, flexibleWidth: 0f);
            DesignerUI.Label(speedRow, "Speed", 50f);
            var speedButton = DesignerUI.Button(speedRow, speedNames[speedIndex], null, 120f);
            speedButton.onClick.AddListener(() => PopupMenu.Show((RectTransform)speedButton.transform, speedNames, Array.IndexOf(Speeds, playSpeed), i =>
            {
                playSpeed = Speeds[i];
                DesignerUI.SetButtonText(speedButton, speedNames[i]);
                if (weatherManager.HoursPerSecond > 0f) weatherManager.HoursPerSecond = playSpeed;
            }));
            timeLabel = DesignerUI.Label(top, "12:00", 70f);
            timeLabel.fontSize = 18f;
            timeLabel.fontStyle = FontStyles.Bold;
            readoutLabel = DesignerUI.Label(top, "", 520f, DesignerUI.Style.TextDim);
            statusLabel = DesignerUI.Text(top, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.Warning);
            DesignerUI.Layout(statusLabel, flexibleWidth: 1f);

            // Track: markers above, slider below.
            var track = DesignerUI.NewRect("Track", c);
            DesignerUI.Layout(track, minHeight: 64f, preferredHeight: 64f);

            markerLayer = DesignerUI.NewRect("Markers", track);
            markerLayer.anchorMin = new Vector2(0f, 1f);
            markerLayer.anchorMax = new Vector2(1f, 1f);
            markerLayer.pivot = new Vector2(0.5f, 1f);
            markerLayer.offsetMin = new Vector2(6f, -24f);
            markerLayer.offsetMax = new Vector2(-6f, 0f);

            timeSlider = DesignerUI.Slider(track, 0f, 24f, weatherManager.TimeOfDayHours, v =>
            {
                weatherManager.SetTimeOfDay(v);
            });
            var sr = (RectTransform)timeSlider.transform;
            sr.anchorMin = new Vector2(0f, 0f);
            sr.anchorMax = new Vector2(1f, 0f);
            sr.pivot = new Vector2(0.5f, 0f);
            sr.sizeDelta = new Vector2(0f, 26f);
            sr.anchoredPosition = new Vector2(0f, 14f);
            Destroy(timeSlider.GetComponent<LayoutElement>());

            // Hour ticks
            for (int h = 0; h <= 24; h += 3)
            {
                var tick = DesignerUI.Text(track, h.ToString("00"), 11f, DesignerUI.Style.TextDim, TextAlignmentOptions.Center);
                var tr = tick.rectTransform;
                tr.anchorMin = tr.anchorMax = new Vector2(Mathf.Lerp(6f / 1880f, 1f - 6f / 1880f, h / 24f), 0f);
                tr.sizeDelta = new Vector2(30f, 12f);
                tr.anchoredPosition = new Vector2(0f, 6f);
            }

            RebuildMarkers();
            UpdatePlayButton();
        }

        private void RebuildMarkers()
        {
            if (markerLayer == null || ws == null) return;
            DesignerUI.ClearChildren(markerLayer);
            var active = ws.LookWork.activeMoments | DayMoment.Midnight;
            foreach (var m in DayMoments.All)
            {
                if ((active & m) == 0) continue;
                var moment = m;
                float x = DayMoments.Hour(m, Sphere) / 24f;
                var b = DesignerUI.Button(markerLayer, DayMoments.ShortLabel(m), () => JumpTo(moment), 76f,
                    editMoment == m ? DesignerUI.Style.Accent : DesignerUI.Style.AccentDim);
                var r = (RectTransform)b.transform;
                Destroy(b.GetComponent<LayoutElement>());
                r.anchorMin = r.anchorMax = new Vector2(x, 0f);
                r.pivot = new Vector2(m == DayMoment.Midnight ? 0f : 0.5f, 0f);
                r.sizeDelta = new Vector2(76f, 24f);
                r.anchoredPosition = Vector2.zero;
                b.GetComponentInChildren<TextMeshProUGUI>().fontSize = DesignerUI.Style.SmallFontSize;
            }
        }

        private void TogglePlay()
        {
            weatherManager.HoursPerSecond = weatherManager.HoursPerSecond > 0f ? 0f : playSpeed;
            UpdatePlayButton();
        }

        private void UpdatePlayButton()
        {
            if (playButton != null) DesignerUI.SetButtonText(playButton, weatherManager.HoursPerSecond > 0f ? "Pause" : "Play");
        }

        private void UpdateTimeline()
        {
            if (timeSlider == null) return;
            float hours = weatherManager.TimeOfDayHours;
            timeSlider.SetValueWithoutNotify(hours);
            timeLabel.text = FormatHour(hours);

            var current = weatherManager.CurrentState;
            var target = weatherManager.TargetState;
            readoutLabel.text = weatherManager.IsTransitioning
                ? $"Weather: {(current != null ? current.name : "-")}  ->  {target.name}  {weatherManager.Current.Progress * 100f:0}%"
                : $"Weather: {(target != null ? target.name : "-")}";
        }

        private static string FormatHour(float hours)
        {
            hours = Mathf.Repeat(hours, 24f);
            int h = Mathf.FloorToInt(hours);
            int m = Mathf.FloorToInt((hours - h) * 60f);
            return $"{h:00}:{m:00}";
        }

        #endregion
    }
}
