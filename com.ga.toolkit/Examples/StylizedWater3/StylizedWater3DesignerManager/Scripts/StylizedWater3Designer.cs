using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GAToolkit.Examples.DesignerKit;
using GAToolkit.Water;
using GAToolkit.Weather;
using GAToolkit.Weather.WaterBridge;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GAToolkit.Examples.StylizedWater3Designer
{
    /// <summary>
    /// Play-mode water designer. Press Play and design the water on screen.
    ///
    /// Windows (open from the toolbar; drag by the title, resize from the corner):
    /// - States: pick, search, create and duplicate water states; save them.
    /// - Water: edit the state on screen: waves, colours, foam, reflections, caustics, rain.
    /// - Weather link: how much wind, the pairing table and rain drive the water; try weathers.
    /// - Floating: tune buoyancy and wakes of any floating object; drop crates, run the boat.
    /// - Effects: rain ripples, splashes and wake foam; preview rain, splash on demand.
    ///
    /// Water states are edited on Play-mode copies and written back only on Save. Scene settings
    /// (weather link, floating, effects) are kept when Play stops if you press their Keep button.
    /// Keys: H hides the UI. Hold the right mouse button to look around; add WASD / Q E to fly.
    ///
    /// Feature switches that cannot blend (river mode, caustics on/off, planar reflections) stay
    /// on the water material, set in its own inspector.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Water Designer")]
    [DefaultExecutionOrder(100)] // after the WaterManager and adapters have started
    public class StylizedWater3Designer : MonoBehaviour, IWaterModifier
    {
        #region Inspector

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private WaterManager waterManager;

        [SerializeField, Tooltip("Leave empty to find it in the scene (optional).")]
        private WeatherManager weatherManager;

        [SerializeField, Tooltip("Leave empty to find it in the scene (optional).")]
        private WeatherWaterBridge bridge;

        [SerializeField, Tooltip("Water states to design. Saved states are added here automatically when Play stops.")]
        private List<WaterState> states = new List<WaterState>();

        [SerializeField, Tooltip("Weather states to try in the Weather link window, and to pair with water states.")]
        private List<WeatherState> weatherStates = new List<WeatherState>();

        [SerializeField, Tooltip("Where new and copied water states are saved. Assets inside packages are never overwritten.")]
        private string saveFolder = "Assets/Water Designer";

        [SerializeField, Tooltip("Also list states already saved in the save folder.")]
        private bool includeSavedStates = true;

        [Header("Test objects (optional)")]
        [SerializeField, Tooltip("Inactive template copied by 'Drop a crate'.")]
        private GameObject crateTemplate;
        [SerializeField] private Transform dropZone;
        [SerializeField] private Rigidbody boat;
        [SerializeField] private Transform boatCentre;
        [SerializeField, Min(1f)] private float boatCircleRadius = 14f;
        [SerializeField, Min(0f)] private float boatThrust = 1.5f;

        [Header("Camera")]
        [SerializeField, Tooltip("Hold the right mouse button to look around (and WASD / Q E to fly).")]
        private bool cameraLook = true;
        [SerializeField, Min(0.01f)] private float lookSensitivity = 0.15f;
        [SerializeField, Min(0.1f)] private float flySpeed = 8f;

        #endregion

        #region State

        private readonly List<WaterEntry> entries = new List<WaterEntry>();
        private Canvas canvas;
        private DesignerWindow statesWindow, waterWindow, linkWindow, floatingWindow, effectsWindow;
        private TextMeshProUGUI statusLabel;

        // States window
        private string search = "";
        private RectTransform stateList;
        private bool instantSwitch;
        private TMP_InputField saveAsField;
        private bool wasTransitioning;

        // Water window
        private WaterState shownState;

        // Weather link window
        private TextMeshProUGUI linkReadout;
        private float nextReadout;

        // Floating window
        private readonly List<WaterBuoyancy> floaters = new List<WaterBuoyancy>();
        private int floaterIndex;
        private bool boatRunning = true;
        private readonly Queue<GameObject> crates = new Queue<GameObject>();

        // Effects window
        private WaterEffects effects;
        private float previewRain;
        private float splashStrength = 0.6f;

        // Camera
        private float yaw, pitch;

        public int Order => 100; // after the weather link

        #endregion

        #region Life cycle

        void Start()
        {
            if (waterManager == null) waterManager = WaterManager.Find();
            if (weatherManager == null) weatherManager = WeatherManager.Instance != null ? WeatherManager.Instance : FindAnyObjectByType<WeatherManager>();
            if (bridge == null) bridge = FindAnyObjectByType<WeatherWaterBridge>();
            effects = FindAnyObjectByType<WaterEffects>();
            if (waterManager == null)
            {
                Debug.LogError("[SW3 Designer] Needs a WaterManager in the scene.", this);
                enabled = false;
                return;
            }

            if (crateTemplate != null) crateTemplate.SetActive(false);
            BuildEntries();
            waterManager.Register(this);

#if UNITY_EDITOR
            PlayModeKeeper.BeforeSnapshot += PointPairingsAtSavedStates;
#endif

            DesignerUI.EnsureEventSystem();
            canvas = DesignerUI.CreateCanvas("Water Designer UI", transform);
            ColorPicker.Canvas = canvas.transform;
            BuildToolbar();
            BuildStatesWindow();
            BuildWaterWindow();
            BuildLinkWindow();
            BuildFloatingWindow();
            BuildEffectsWindow();
            floatingWindow.SetVisible(false);
            effectsWindow.SetVisible(false);

            var cam = Camera.main;
            if (cam != null)
            {
                var e = cam.transform.eulerAngles;
                yaw = e.y;
                pitch = e.x > 180f ? e.x - 360f : e.x;
            }
        }

        void OnDestroy()
        {
            if (waterManager != null) waterManager.Unregister(this);
        }

        void Update()
        {
            if (canvas == null) return;

            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.hKey.wasPressedThisFrame && !AnyInputFocused())
                canvas.enabled = !canvas.enabled;

            UpdateCamera();

            if (waterManager.IsTransitioning != wasTransitioning)
            {
                wasTransitioning = waterManager.IsTransitioning;
                RebuildStateList();
            }

            if (waterManager.TargetState != shownState)
                RebuildWaterWindow();

            if (Time.unscaledTime >= nextReadout)
            {
                nextReadout = Time.unscaledTime + 0.2f;
                UpdateReadout();
            }
        }

        void FixedUpdate()
        {
            if (boatRunning) DriveBoat();
        }

        /// <summary>Rain preview from the Effects window: raises the ripples while set.</summary>
        public void ModifyWater(ref ResolvedWater water)
        {
            if (previewRain > 0f) water.RainRipples = Mathf.Max(water.RainRipples, previewRain);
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
            if (!cameraLook || mouse == null || cam == null) return;
            if (mouse.rightButton.wasPressedThisFrame && DesignerUI.PointerOverUI) return;
            if (!mouse.rightButton.isPressed) return;

            Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
            yaw += d.x;
            pitch = Mathf.Clamp(pitch - d.y, -89f, 89f);
            cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            var kb = Keyboard.current;
            if (kb == null) return;
            Vector3 move = Vector3.zero;
            if (kb.wKey.isPressed) move += cam.transform.forward;
            if (kb.sKey.isPressed) move -= cam.transform.forward;
            if (kb.dKey.isPressed) move += cam.transform.right;
            if (kb.aKey.isPressed) move -= cam.transform.right;
            if (kb.eKey.isPressed) move += Vector3.up;
            if (kb.qKey.isPressed) move -= Vector3.up;
            float speed = flySpeed * (kb.leftShiftKey.isPressed ? 3f : 1f);
            cam.transform.position += move * (speed * Time.unscaledDeltaTime);
        }

        private void Status(string message)
        {
            if (statusLabel != null) statusLabel.text = message;
        }

        #endregion

        #region Working copies

        private void BuildEntries()
        {
            foreach (var s in states.Where(s => s != null)) AddEntry(s);
            if (includeSavedStates)
                foreach (var s in DesignerSaving.FindSavedStates(saveFolder)) AddEntry(s);

            // The pairing table should point at the copies being edited, so edits show at once.
            if (bridge != null)
                foreach (var p in bridge.pairings)
                    if (p != null && p.water != null)
                        p.water = (Find(p.water) ?? AddEntry(p.water)).Work;

            // Swap whatever is showing for its working copy.
            var showing = waterManager.TargetState;
            var entry = (showing != null ? Find(showing) : null) ?? entries.FirstOrDefault();
            if (entry != null) waterManager.SetWaterImmediate(entry.Work);
        }

        private WaterEntry AddEntry(WaterState source)
        {
            var existing = entries.FirstOrDefault(e => e.Source == source);
            if (existing != null) return existing;
            var work = Instantiate(source);
            work.name = source.name;
            var entry = new WaterEntry { Source = source, Work = work };
            entries.Add(entry);
            return entry;
        }

        /// <summary>The entry for a state, given either its asset or its working copy.</summary>
        private WaterEntry Find(WaterState state) => entries.FirstOrDefault(e => e.Work == state || e.Source == state);

        private WaterEntry CurrentEntry => waterManager.TargetState != null ? entries.FirstOrDefault(e => e.Work == waterManager.TargetState) : null;

        private string UniqueName(string name)
        {
            string result = name;
            for (int i = 2; entries.Any(e => e.Work.name == result); i++) result = $"{name} {i}";
            return result;
        }

        private void MarkDirty(WaterEntry entry)
        {
            if (entry == null) return;
            entry.Dirty = true;
            waterManager.RefreshFromState();
            RebuildStateList();
        }

        /// <summary>Before the weather link is kept, point its pairings back at saved assets.</summary>
        private void PointPairingsAtSavedStates()
        {
            if (bridge == null) return;
            foreach (var p in bridge.pairings)
            {
                if (p == null || p.water == null) continue;
                var e = Find(p.water);
                if (e == null) continue;
                if (e.Source == null)
                    Debug.LogWarning($"[SW3 Designer] '{e.Work.name}' was never saved, so its pairing with '{(p.weather != null ? p.weather.name : "?")}' is dropped.");
                p.water = e.Source;
            }
        }

        #endregion

        #region Toolbar

        private void BuildToolbar()
        {
            var bar = DesignerUI.NewRect("Toolbar", canvas.transform);
            bar.anchorMin = bar.anchorMax = new Vector2(0f, 1f);
            bar.pivot = new Vector2(0f, 1f);
            bar.anchoredPosition = new Vector2(10f, -10f);
            bar.sizeDelta = new Vector2(1240f, 36f);
            DesignerUI.AddImage(bar.gameObject, DesignerUI.Style.TitleBar);
            var row = DesignerUI.Row(bar, "Buttons", 4f);
            DesignerUI.Stretch(row, 4f, 4f, 4f, 4f);

            DesignerUI.Button(row, "States", () => statesWindow.Toggle(), 90f);
            DesignerUI.Button(row, "Water", () => waterWindow.Toggle(), 90f);
            DesignerUI.Button(row, "Weather link", () => linkWindow.Toggle(), 120f);
            DesignerUI.Button(row, "Floating", () => floatingWindow.Toggle(), 90f);
            DesignerUI.Button(row, "Effects", () => effectsWindow.Toggle(), 90f);
            DesignerUI.Label(row, "H: hide UI   Right mouse: look (+WASD/QE fly)", 330f, DesignerUI.Style.TextDim);
            statusLabel = DesignerUI.Label(row, "", 380f, DesignerUI.Style.Warning);
        }

        #endregion

        #region States window

        private void BuildStatesWindow()
        {
            statesWindow = DesignerWindow.Create(canvas.transform, "Water States", new Vector2(10f, 56f), new Vector2(300f, 520f));
            var c = statesWindow.Content;

            DesignerUI.InputField(c, "", "Search states...", v => { search = v; RebuildStateList(); });
            DesignerUI.ToggleRow(c, "Instant switch", instantSwitch, v => instantSwitch = v);

            var row = DesignerUI.Row(c);
            DesignerUI.Button(row, "New", () =>
            {
                var work = ScriptableObject.CreateInstance<WaterState>();
                work.name = UniqueName("New Water State");
                var e = new WaterEntry { Work = work, Dirty = true };
                entries.Add(e);
                waterManager.SetWater(work);
                RebuildStateList();
                RebuildLinkWindow();
            });
            DesignerUI.Button(row, "Duplicate", () =>
            {
                var current = CurrentEntry;
                if (current == null) return;
                var work = Instantiate(current.Work);
                work.name = UniqueName(current.Work.name + " Copy");
                entries.Add(new WaterEntry { Work = work, Dirty = true });
                waterManager.SetWaterImmediate(work);
                RebuildStateList();
                RebuildLinkWindow();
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
            if (entry == null) { Status("No water state on screen to save."); return; }
            if (saveAsName != null && string.IsNullOrWhiteSpace(saveAsName)) { Status("Type a name for Save As."); return; }
            Status(DesignerSaving.SaveState(entry, saveAsName, saveFolder));
            if (saveAsField != null) saveAsField.SetTextWithoutNotify("");
            RebuildStateList();
            RebuildWaterWindow();
            RebuildLinkWindow();
        }

        private void RebuildStateList()
        {
            if (stateList == null) return;
            DesignerUI.ClearChildren(stateList);
            var target = waterManager.TargetState;

            foreach (var entry in entries)
            {
                string name = entry.Work.name;
                if (search.Length > 0 && name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;

                string label = name + (entry.Dirty ? "  *" : "");
                if (entry.Work == target && waterManager.IsTransitioning) label += "  (blending in)";
                var e = entry;
                var b = DesignerUI.Button(stateList, label, () =>
                {
                    if (instantSwitch) waterManager.SetWaterImmediate(e.Work);
                    else waterManager.SetWater(e.Work);
                    RebuildStateList();
                }, color: entry.Work == target ? DesignerUI.Style.AccentDim : DesignerUI.Style.Field);
                b.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.MidlineLeft;
            }
        }

        #endregion

        #region Water window

        private void BuildWaterWindow()
        {
            waterWindow = DesignerWindow.Create(canvas.transform, "Water", new Vector2(320f, 56f), new Vector2(400f, 720f));
            RebuildWaterWindow();
        }

        private void RebuildWaterWindow()
        {
            shownState = waterManager.TargetState;
            if (waterWindow == null) return;
            var c = waterWindow.Content;
            DesignerUI.ClearChildren(c);

            var entry = CurrentEntry;
            if (entry == null)
            {
                DesignerUI.Note(c, "No water state on screen. Pick one in States.");
                return;
            }

            var nameRow = DesignerUI.Row(c);
            DesignerUI.Label(nameRow, "Name");
            DesignerUI.InputField(nameRow, entry.Work.name, "Name", null, v =>
            {
                if (string.IsNullOrWhiteSpace(v)) return;
                entry.Work.name = v.Trim();
                MarkDirty(entry);
                RebuildLinkWindow();
            });

            FieldRows.Build(c, entry.Work, () => MarkDirty(entry));

            DesignerUI.Header(c, "Change into this state");
            DesignerUI.SliderRow(c, "Duration (s)", 0f, 60f, entry.Work.transition.duration, v =>
            {
                entry.Work.transition.duration = Mathf.Max(0f, v);
                MarkDirty(entry);
            });

            DesignerUI.Note(c, "The weather link adjusts these values while it runs (see Weather link). " +
                               "River mode, caustics on/off and planar reflections are set on the water material itself.");
        }

        #endregion

        #region Weather link window

        private static readonly string[] CurveKeyNames = { "Calm", "Breeze", "Gale" };

        private void BuildLinkWindow()
        {
            linkWindow = DesignerWindow.Create(canvas.transform, "Weather Link", new Vector2(730f, 56f), new Vector2(420f, 720f));
            RebuildLinkWindow();
        }

        private void RebuildLinkWindow()
        {
            if (linkWindow == null) return;
            var c = linkWindow.Content;
            DesignerUI.ClearChildren(c);

            if (bridge == null || weatherManager == null)
            {
                DesignerUI.Note(c, "No Weather Water Bridge (or no WeatherManager) in the scene, so the water ignores the weather.");
                linkReadout = null;
                return;
            }

            // Try weathers
            DesignerUI.Header(c, "Try a weather");
            var weathers = AllWeatherStates();
            RectTransform row = null;
            for (int i = 0; i < weathers.Count; i++)
            {
                if (i % 2 == 0) row = DesignerUI.Row(c);
                var w = weathers[i];
                DesignerUI.Button(row, w.name, () => weatherManager.SetWeather(w));
            }
            linkReadout = DesignerUI.Note(c, "");
            DesignerUI.Layout(linkReadout, minHeight: 90f, preferredHeight: 90f);

            Action changed = () => Status(DesignerSaving.IsKept(bridge) ? "Weather link changed (will be kept)." : "Weather link changed - press Keep to keep it after Play.");

            // Wind
            DesignerUI.Header(c, "Wind shapes the waves");
            Field(c, bridge, "windInfluence", changed);
            Field(c, bridge, "windSource", changed);
            CurveRows(c, "Wave height x", bridge.windToWaveHeight, 0f, 5f, changed);
            CurveRows(c, "Wave speed x", bridge.windToWaveSpeed, 0f, 3f, changed);
            CurveRows(c, "Extra foam", bridge.windToFoam, 0f, 1f, changed);

            // Pairing table
            DesignerUI.Header(c, "Weather states set the water");
            Field(c, bridge, "pairingInfluence", changed);
            var names = new List<string> { "(none - own water + wind)" };
            names.AddRange(entries.Select(e => e.Work.name));
            foreach (var w in weathers)
            {
                var weather = w;
                var pairing = bridge.pairings.FirstOrDefault(p => p != null && p.weather == weather);
                int index = pairing != null && pairing.water != null ? entries.FindIndex(e => e.Work == pairing.water) + 1 : 0;
                DesignerUI.ChoiceRow(c, weather.name, names, index, i =>
                {
                    bridge.pairings.RemoveAll(p => p == null || p.weather == weather);
                    if (i > 0) bridge.pairings.Add(new WeatherWaterBridge.Pairing { weather = weather, water = entries[i - 1].Work });
                    changed();
                });
            }

            // Rain
            DesignerUI.Header(c, "Rain makes ripples");
            Field(c, bridge, "rainInfluence", changed);
            Field(c, bridge, "sleetAsRain", changed);

            DesignerUI.Button(c, "Keep weather link after Play", () => Status(DesignerSaving.Keep(bridge)), color: DesignerUI.Style.AccentDim);
            DesignerUI.Note(c, "Pairings to water states that were never saved are dropped when Play stops.");
            UpdateReadout();
        }

        private List<WeatherState> AllWeatherStates()
        {
            var list = weatherStates.Where(w => w != null).ToList();
            if (bridge != null)
                foreach (var p in bridge.pairings)
                    if (p != null && p.weather != null && !list.Contains(p.weather)) list.Add(p.weather);
            return list;
        }

        private static void Field(Transform parent, object target, string fieldName, Action onChanged)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            if (field != null) FieldRows.BuildField(parent, target, field, onChanged);
        }

        /// <summary>One slider per key of a simple curve (calm / breeze / gale).</summary>
        private static void CurveRows(Transform parent, string label, AnimationCurve curve, float min, float max, Action onChanged)
        {
            if (curve == null || curve.length == 0) return;
            for (int i = 0; i < curve.length; i++)
            {
                int k = i;
                float t = curve.keys[k].time;
                string keyName = curve.length == 3 ? CurveKeyNames[k] : (t <= 0f ? "Calm" : t >= 1f ? "Gale" : $"Wind {t:0.##}");
                DesignerUI.SliderRow(parent, $"{label} ({keyName})", min, max, curve.keys[k].value, v =>
                {
                    var key = curve.keys[k];
                    key.value = v;
                    curve.MoveKey(k, key);
                    for (int j = 0; j < curve.length; j++) curve.SmoothTangents(j, 0f);
                    onChanged?.Invoke();
                });
            }
        }

        private void UpdateReadout()
        {
            if (linkReadout == null || !linkWindow.Visible) return;
            var blended = waterManager.Blended;
            var final = waterManager.Current;
            string weather = weatherManager.TargetState != null ? weatherManager.TargetState.name : "-";
            var paired = bridge.Paired(weatherManager.TargetState);
            linkReadout.text =
                $"Weather: {weather}{(weatherManager.IsTransitioning ? " (blending)" : "")}   Wind: {bridge.CurrentWind:0.00}\n" +
                $"Paired water: {(paired != null ? paired.name : "none")}\n" +
                $"Wave height: {blended.WaveHeight:0.00} -> {final.WaveHeight:0.00}   Speed: {blended.WaveSpeed:0.0} -> {final.WaveSpeed:0.0}\n" +
                $"Foam: {blended.FoamAmount:0.00} -> {final.FoamAmount:0.00}   Rain ripples: {final.RainRipples:0.00}\n" +
                "(water state alone -> after the weather link)";
        }

        #endregion

        #region Floating window

        private void BuildFloatingWindow()
        {
            floatingWindow = DesignerWindow.Create(canvas.transform, "Floating", new Vector2(1160f, 56f), new Vector2(380f, 640f));
            floaters.Clear();
            floaters.AddRange(FindObjectsByType<WaterBuoyancy>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(b => b.gameObject.scene.IsValid())
                .OrderBy(b => b.name));
            RebuildFloatingWindow();
        }

        private void RebuildFloatingWindow()
        {
            var c = floatingWindow.Content;
            DesignerUI.ClearChildren(c);

            DesignerUI.Header(c, "Test");
            var row = DesignerUI.Row(c);
            DesignerUI.Button(row, "Drop a crate", DropCrate);
            var boatButton = DesignerUI.Button(row, boatRunning ? "Stop boat" : "Start boat", null);
            boatButton.onClick.AddListener(() =>
            {
                boatRunning = !boatRunning;
                DesignerUI.SetButtonText(boatButton, boatRunning ? "Stop boat" : "Start boat");
            });
            DesignerUI.SliderRow(c, "Boat thrust", 0f, 10f, boatThrust, v => boatThrust = v);

            if (floaters.Count == 0)
            {
                DesignerUI.Note(c, "No objects with Water Buoyancy in the scene.");
                return;
            }

            floaterIndex = Mathf.Clamp(floaterIndex, 0, floaters.Count - 1);
            var names = floaters.Select(f => f.gameObject.activeSelf ? f.name : f.name + " (template)").ToList();
            DesignerUI.Header(c, "Object");
            DesignerUI.ChoiceRow(c, "Tune", names, floaterIndex, i => { floaterIndex = i; RebuildFloatingWindow(); });

            var buoyancy = floaters[floaterIndex];
            var body = buoyancy.GetComponent<Rigidbody>();
            var wake = buoyancy.GetComponent<WaterWake>();

            if (buoyancy.gameObject.activeInHierarchy)
                DesignerUI.Button(c, "Lift and drop it (splash test)", () =>
                {
                    body.position += Vector3.up * 5f;
                    body.linearVelocity = Vector3.zero;
                });

            DesignerUI.Header(c, "Buoyancy");
            if (body != null)
                DesignerUI.SliderRow(c, "Mass (kg)", 1f, 2000f, body.mass, v => body.mass = Mathf.Max(0.01f, v), "0");
            FieldRows.Build(c, buoyancy, null);

            if (wake != null)
            {
                DesignerUI.Header(c, "Wake");
                FieldRows.Build(c, wake, null);
            }

            DesignerUI.Button(c, "Keep these settings after Play", () =>
            {
                DesignerSaving.Keep(buoyancy);
                if (body != null) DesignerSaving.Keep(body);
                Status(wake != null ? DesignerSaving.Keep(wake) : DesignerSaving.Keep(buoyancy));
            }, color: DesignerUI.Style.AccentDim);
            DesignerUI.Note(c, "Crates you drop are copies of the template: tune the template to change them.");
        }

        private void DropCrate()
        {
            if (crateTemplate == null) { Status("No crate template assigned to the designer."); return; }
            Vector3 centre = dropZone != null ? dropZone.position : Vector3.zero;
            Vector2 r = UnityEngine.Random.insideUnitCircle * 4f;
            var crate = Instantiate(crateTemplate, new Vector3(centre.x + r.x, centre.y + UnityEngine.Random.Range(4f, 7f), centre.z + r.y), UnityEngine.Random.rotation);
            crate.name = "Crate (dropped)";
            crate.SetActive(true);
            crates.Enqueue(crate);
            while (crates.Count > 12) Destroy(crates.Dequeue());
        }

        /// <summary>Pushes the boat round in a circle so it leaves a wake.</summary>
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
            boat.AddTorque(Vector3.up * (Vector3.SignedAngle(forward, heading, Vector3.up) * 0.05f * boat.mass), ForceMode.Force);
        }

        #endregion

        #region Effects window

        private void BuildEffectsWindow()
        {
            effectsWindow = DesignerWindow.Create(canvas.transform, "Effects", new Vector2(1180f, 90f), new Vector2(380f, 640f));
            var c = effectsWindow.Content;

            if (effects == null)
            {
                DesignerUI.Note(c, "No Water Effects in the scene.");
                return;
            }

            DesignerUI.Header(c, "Test");
            DesignerUI.SliderRow(c, "Preview rain", 0f, 1f, previewRain, v => previewRain = v);
            DesignerUI.Note(c, "Adds ripples as if it were raining. Real rain comes from the weather (see Weather link).");
            DesignerUI.SliderRow(c, "Splash strength", 0f, 1f, splashStrength, v => splashStrength = v);
            DesignerUI.Button(c, "Splash in front of the camera", () =>
            {
                var cam = Camera.main;
                if (cam == null) return;
                Vector3 f = cam.transform.forward; f.y = 0f;
                Vector3 p = cam.transform.position + (f.sqrMagnitude > 0f ? f.normalized : Vector3.forward) * 12f;
                p.y = waterManager.GetHeight(p);
                waterManager.Splash(p, splashStrength);
            });

            FieldRows.Build(c, effects, null);
            DesignerUI.Button(c, "Keep effects after Play", () => Status(DesignerSaving.Keep(effects)), color: DesignerUI.Style.AccentDim);
            DesignerUI.Note(c, "Ripples, splashes and foam are the toolkit's own particles. If they don't look realistic enough, a package's effects can replace them.");
        }

        #endregion
    }
}
