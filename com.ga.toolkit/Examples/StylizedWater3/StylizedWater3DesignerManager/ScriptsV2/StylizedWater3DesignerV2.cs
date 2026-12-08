using System;
using System.Collections.Generic;
using System.Linq;
using GAToolkit.Examples.DesignerKit;
using GAToolkit.Water;
using StylizedWater3;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace GAToolkit.Examples.StylizedWater3DesignerV2
{
    /// <summary>
    /// Water designer V2. Press Play and customise the scene's Stylized Water 3 water on screen, one
    /// part at a time - no water states yet. Paired with weather (combined designer), rain ripples can follow the rain.
    ///
    /// Toolbar windows (drag by the title, resize from the corner):
    /// - Waves: water type (sea/lake or river), wave shape, height, steepness, speed, flow.
    /// - Colour: start from an SW3 preset, deep/shallow/horizon colours, clarity and depth.
    /// - Surface: small ripples, foam on open water, sparkles, flat shading.
    /// - Light: lighting and shadows, sun glint, reflections (sky, screen-space, planar), refraction,
    ///   translucency, caustics.
    /// - Shore: foam where the water meets objects, soft edge.
    /// - Rain, splashes, wakes: rain ripples (optionally following the weather's rain), splashes and
    ///   wake foam (the toolkit's own), with tests.
    /// - Mood (Calm / Breezy / Stormy): a starting point that sets the waves, open-water foam and
    ///   Follow the rain in one go. Never touches colour.
    /// - Floating objects: drop crates, run the boat, tune an object's buoyancy and wake. These are
    ///   scene objects, not part of the water environment; Keep copies them back after Play.
    ///
    /// Each control changes exactly one thing. Everything is edited on a copy; Save writes it to a
    /// water environment asset. Keys: H hides the UI. Hold the right mouse button to look around
    /// (and WASD / Q E to fly).
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Water Designer V2")]
    [DefaultExecutionOrder(100)] // after the driver has built its working copy
    public class StylizedWater3DesignerV2 : MonoBehaviour
    {
        #region Inspector

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private WaterEnvironmentDriver driver;

        [SerializeField, Tooltip("Where water environments are saved. Assets inside packages are never overwritten.")]
        private string saveFolder = "Assets/Water Designer/Environments";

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

        private Canvas canvas;
        private DesignerWindow wavesWindow, colourWindow, surfaceWindow, lightWindow, shoreWindow, effectsWindow, floatingWindow;
        private readonly Dictionary<DesignerWindow, List<Action<bool>>> refreshers = new Dictionary<DesignerWindow, List<Action<bool>>>();
        private DesignerWindow building;
        private float nextRefresh;
        private TextMeshProUGUI statusLabel;
        private TMP_InputField saveAsField;
        private float yaw, pitch;

        // SW3 assets offered in the designer (found in the project while in the Editor).
        private readonly List<WaveProfile> profiles = new List<WaveProfile>();
        private readonly List<Material> presets = new List<Material>();

        // Effects tests
        private float splashStrength = 0.6f;

        // Floating tests
        private readonly List<WaterBuoyancy> floaters = new List<WaterBuoyancy>();
        private int floaterIndex;
        private bool boatRunning = true;
        private readonly Queue<GameObject> crates = new Queue<GameObject>();

        private WaterEnvironment Env => driver.Working;
        private Material Mat => driver.Working.material;

        // Hosted: the combined weather + water designer owns the canvas, saving and the status line.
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
        /// starts with its windows closed and reports messages through <paramref name="status"/>.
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

        /// <summary>For a host: closes every water window (so the host can open one tab set at a time).</summary>
        public void CloseWindows()
        {
            foreach (var w in new[] { wavesWindow, colourWindow, surfaceWindow, lightWindow, shoreWindow, effectsWindow, floatingWindow })
                if (w != null) w.SetVisible(false);
        }

        #endregion

        #region Life cycle

        void Start()
        {
            if (driver == null) driver = FindAnyObjectByType<WaterEnvironmentDriver>();
            if (driver == null || driver.Working == null || driver.Working.material == null)
            {
                Debug.LogError("[Water Designer V2] Needs a Water Environment Driver (with a Stylized Water 3 water surface) in the scene.", this);
                enabled = false;
                return;
            }

            FindSW3Assets();
            if (crateTemplate != null) crateTemplate.SetActive(false);

            DesignerUI.EnsureEventSystem();
            if (Hosted) canvas = hostCanvas;
            else
            {
                canvas = DesignerUI.CreateCanvas("Water Designer V2 UI", transform);
                ColorPicker.Canvas = canvas.transform;
                Tooltip.Canvas = canvas.transform;
            }

            BuildToolbar();
            BuildWavesWindow();
            BuildColourWindow();
            BuildSurfaceWindow();
            BuildLightWindow();
            BuildShoreWindow();
            BuildEffectsWindow();
            BuildFloatingWindow();
            // Everything starts closed: Mood (left) or a tab is the first click.
            foreach (var w in new[] { wavesWindow, colourWindow, surfaceWindow, lightWindow, shoreWindow, effectsWindow, floatingWindow })
                w.SetVisible(false);
            if (Hosted)
            {
                // Below the host's extra toolbar rows.
                float drop = hostWindowsTop - 56f;
                foreach (var w in new[] { wavesWindow, colourWindow, surfaceWindow, lightWindow, shoreWindow, effectsWindow, floatingWindow })
                {
                    w.Rect.anchoredPosition += new Vector2(0f, -drop);
                    w.Rect.sizeDelta -= new Vector2(0f, drop);
                }
            }
            RefreshAll();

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
            UpdateSpeed();

            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.15f;
                RefreshVisible(false);
            }
        }

        void FixedUpdate()
        {
            if (boatRunning) DriveBoat();
        }

        private void RefreshVisible(bool everything)
        {
            foreach (var pair in refreshers)
                if (pair.Key.Visible)
                    foreach (var r in pair.Value) r(everything);
        }

        private void RefreshAll()
        {
            moodBaseline = MoodValues(); // a wholesale change (start, New, a preset, a mood): Mood can replace it without asking
            foreach (var list in refreshers.Values)
                foreach (var r in list) r(true);
        }

        private void OnRefresh(Action<bool> refresh)
        {
            if (!refreshers.TryGetValue(building, out var list)) refreshers[building] = list = new List<Action<bool>>();
            list.Add(refresh);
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

        private void Status(string text)
        {
            if (hostStatus != null) hostStatus(text);
            else if (statusLabel != null) statusLabel.text = text;
        }

        /// <summary>SW3 wave profiles and water materials in the project (Editor only; a build offers the current ones).</summary>
        private void FindSW3Assets()
        {
#if UNITY_EDITOR
            foreach (var guid in AssetDatabase.FindAssets("t:WaveProfile"))
            {
                var p = AssetDatabase.LoadAssetAtPath<WaveProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (p != null && !profiles.Contains(p)) profiles.Add(p);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m != null && m.HasProperty("_WaveProfile") && m.HasProperty("_HorizonColor") && m.HasProperty("_IntersectionColor")) presets.Add(m);
            }
#endif
            profiles.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            presets.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            if (Env.waveProfile != null && !profiles.Contains(Env.waveProfile)) profiles.Insert(0, Env.waveProfile);
        }

        /// <summary>The wave profile an SW3 material was set up with (its wave texture), or null.</summary>
        private WaveProfile ProfileFor(Material m)
        {
            var lut = m != null && m.HasProperty("_WaveProfile") ? m.GetTexture("_WaveProfile") : null;
            return lut == null ? null : profiles.FirstOrDefault(p => p.shaderParametersLUT == lut);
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

            if (Hosted) DesignerUI.Label(row, "Water", 80f, DesignerUI.Style.TextDim);
            BuildMoodButton(row);
            DesignerUI.Button(row, "Waves", () => wavesWindow.Toggle(), 84f);
            DesignerUI.Button(row, "Colour", () => colourWindow.Toggle(), 84f);
            DesignerUI.Button(row, "Surface", () => surfaceWindow.Toggle(), 84f);
            DesignerUI.Button(row, "Light", () => lightWindow.Toggle(), 84f);
            DesignerUI.Button(row, "Shore", () => shoreWindow.Toggle(), 84f);
            DesignerUI.Button(row, "Rain, splashes, wakes", () => effectsWindow.Toggle(), 170f);
            var floating = DesignerUI.Button(row, "Floating objects", () => floatingWindow.Toggle(), 130f);
            Tooltip.Add(floating.gameObject, null, "Try floating objects: drop crates, run the boat, tune an object's buoyancy and wake. " +
                "These belong to the scene's objects, not to the water environment.");
            if (Hosted) return; // the host has New, Save, the status line and the hints
            DesignerUI.Label(row, "", 20f);
            // New throws away unsaved edits, so it asks first.
            var newButton = DesignerUI.Button(row, "New", () => ConfirmDialog.Show(canvas.transform, "Start new water?",
                "Any changes you haven't saved will be lost. Your saved water environments won't be changed.\n\n" +
                "When Play stops, this scene will start new each time until you save one.",
                "Start new", () =>
                {
                    driver.StartNew();
                    WaterEnvironmentSaving.MarkNew();
                    RefreshAll();
                    Status("New water (not saved yet). Save to keep it.");
                }), 80f);
            Tooltip.Add(newButton.gameObject, null, "Start new water from scratch, as if the scene had none saved: the water as the scene has it. " +
                "Asks first; your saved water environments aren't changed.");
            DesignerUI.Button(row, "Save", () => Status(WaterEnvironmentSaving.Save(driver, saveFolder, null)), 80f, DesignerUI.Style.AccentDim);
            saveAsField = DesignerUI.InputField(row, "", "New name...", null, null, 180f);
            DesignerUI.Button(row, "Save As", () =>
            {
                if (string.IsNullOrWhiteSpace(saveAsField.text)) { Status("Type a name for Save As."); return; }
                Status(WaterEnvironmentSaving.Save(driver, saveFolder, saveAsField.text));
            }, 80f);
            DesignerUI.Label(row, "", 20f);
            statusLabel = DesignerUI.Text(row, driver.Source != null ? "Editing " + driver.Source.name : "Editing the scene's water (not saved yet)",
                DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            DesignerUI.Layout(statusLabel, flexibleWidth: 1f);

            speedLabel = DesignerUI.Text(row, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            speedLabel.alignment = TextAlignmentOptions.MidlineRight;
            DesignerUI.Layout(speedLabel, preferredWidth: 340f);
            speedLabel.raycastTarget = true;
            Tooltip.Add(speedLabel.gameObject, null,
                "How smoothly the scene is running, measured in the Editor; a finished build runs faster. " +
                "When it's slow, it names the likely cause if it can.");

            DesignerUI.Label(row, "", 10f);
            DesignerUI.Label(row, "H: hide UI    Right mouse: look (+WASD/QE fly)", 300f, DesignerUI.Style.TextDim);
        }

        private TextMeshProUGUI speedLabel;
        private float speedTime;
        private int speedFrames;
        private const float SlowFps = 30f;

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
            string cause = Env.planar.on ? " · planar reflections draw the scene twice" : "";
            speedLabel.text = $"<color={slow}>Slow · {fps:0} fps{cause}</color>";
        }

        #endregion

        #region Waves

        private void BuildWavesWindow()
        {
            wavesWindow = building = DesignerWindow.Create(canvas.transform, "Waves", new Vector2(10f, 56f), new Vector2(440f, 880f));
            var c = wavesWindow.Content;

            var type = DesignerUI.Foldout(c, "Water type", true).Body;
            var typeRow = DesignerUI.ChoiceRow(type, "Water type", new List<string> { "Sea or lake", "River" }, River ? 1 : 0, i =>
            {
                SetFloat("_RiverModeOn", i);
                SyncKeywords();
            });
            Tip(typeRow.Button, "Sea or lake = waves and ripples drift across the surface in one direction. " +
                                "River = the water flows along the mesh (its UVs) and speeds up and foams down slopes. Rivers need a river-shaped mesh.");
            OnRefresh(all => { if (all) typeRow.Set(River ? 1 : 0); });

            var waves = DesignerUI.Foldout(c, "Waves", true).Body;
            MatToggle(waves, "_WavesOn", "Waves", "Moving waves that lift the surface up and down. Off = a flat surface " +
                                                                 "(small ripples and foam still move). Floating objects follow the waves.");
            var shape = ProfileRow(waves);
            Needs(shape, () => On("_WavesOn"), "Turn on Waves first.");
            var riverWavesNote = DesignerUI.Note(waves, "River: the waves all run along the river, whatever directions the wave shape uses. " +
                                                        "Its wave lengths and heights still count.").gameObject;
            OnRefresh(_ => riverWavesNote.SetActive(River && On("_WavesOn")));
            foreach (var row in new[]
                     {
                         MatSlider(waves, "_WaveHeight", "Height", 0f, 2f, "How tall the waves are. 0 = flat calm."),
                         MatSlider(waves, "_WaveSteepness", "Steepness", 0f, 5f, "How sharp the crests are. Low = round swells; high = pointed, choppy waves."),
                         MatSlider(waves, "_WaveFrequency", "Wave length", 0.1f, 3f, "Stretches or shrinks the distance between waves. Higher = long, " +
                                                                                       "far-apart swells (open sea, storms); lower = short, close, choppy waves. 1 = as the wave shape made them."),
                         MatSlider(waves, "_WaveSpeed", "Speed", 0f, 10f, "How fast the waves travel. Overall speed (Flow) speeds them up too."),
                         MatSlider(waves, "_WaveMaxLayers", "Detail (wave layers)", 1f, 64f, "How many of the wave shape's layers are used. Fewer = simpler waves and a little cheaper.", "0", true),
                     })
                Needs(row, () => On("_WavesOn"), "Turn on Waves first.");
            var waveLight = MatSlider(waves, "_WaveNormalStr", "Light on the waves", 0f, 32f, "How strongly the wave shapes catch the light. Higher = more visible wave faces.");
            Needs(waveLight, (() => On("_WavesOn"), "Turn on Waves first."),
                             (() => !On("_FlatShadingOn"), "Flat shading is on (Surface tab, Style): it lights each triangle flat, so this has no effect."));
            DesignerUI.Header(waves, "Fade with distance (m)");
            var (fadeStart, fadeEnd) = MatPair(waves, "_WaveFadeDistance", "Starts fading", "Gone by", 0f, 1000f,
                "Distance from the camera where waves start to fade out. Wide sea views want this further out, or distant water looks calm.",
                "Distance where waves have faded out completely. Put it below Starts fading to flip it: calm near the camera, " +
                "waves building with distance (a view from the beach).");
            Needs(fadeStart, () => On("_WavesOn"), "Turn on Waves first.");
            Needs(fadeEnd, () => On("_WavesOn"), "Turn on Waves first.");

            var flow = DesignerUI.Foldout(c, "Flow", true).Body;
            var drift = DriftAngle(flow, "Ripple and foam drift (°)",
                "Which way the small ripples, foam and caustics drift, as a compass angle. Careful: SW3 also bends the waves with this. " +
                "On the diagonals (45°, 135°, 225°, 315°) the waves keep the wave shape's directions; towards 0°, 90°, 180° or 270° " +
                "they line up into parallel stripes. To turn the waves themselves, pick another wave shape.");
            var riverFlow = RiverFlowRow(flow);
            OnRefresh(_ =>
            {
                drift.SetActive(!River);
                riverFlow.SetActive(River);
            });
            MatSlider(flow, "_Speed", "Overall speed", 0f, 5f, "Speed of everything that moves on the surface: ripples, foam and waves. 1 = as made. " +
                                                               "SW3 applies it twice to the waves, so 2 = ripples twice as fast and waves four times as fast.");

            var slopes = DesignerUI.Foldout(c, "River slopes", true);
            DesignerUI.Note(slopes.Body, "How the river behaves where it runs downhill.");
            const string modelerWhy = "This material is set up for meshes made with SW3's River Modeler, which store their slopes in the mesh. " +
                                      "Turn on Slopes worked out by the shader to use these.";
            MatToggle(slopes.Body, "_RiverModeLegacy", "Slopes worked out by the shader",
                "On (usual) = the shader finds the slopes from the mesh's angle, using the two angles below. " +
                "Off = only for meshes made with SW3's River Modeler, which store their slopes in the mesh.");
            Needs(MatSlider(slopes.Body, "_SlopeAngleThreshold", "Slope starts at (°)", 0f, 90f, "How steep the mesh must be before it counts as a slope."),
                () => On("_RiverModeLegacy"), modelerWhy);
            Needs(MatSlider(slopes.Body, "_SlopeAngleFalloff", "Fully a slope at (°)", 15f, 90f, "How steep it must be to count fully as a slope. Between the two angles it blends."),
                () => On("_RiverModeLegacy"), modelerWhy);
            MatSlider(slopes.Body, "_SlopeSpeed", "Speed on slopes", 0f, 10f, "How much faster the water flows on slopes.");
            MatSlider(slopes.Body, "_SlopeStretching", "Stretch on slopes", 0f, 1f, "How much the surface pattern stretches along the slope, so it looks like rushing water.");
            Needs(MatSlider(slopes.Body, "_SlopeFoam", "Foam on slopes", 0f, 3f, "White water on slopes."),
                () => On("_FoamOn"), "Turn on Foam first (Surface tab, Foam on open water): slope foam is drawn with it.");
            OnRefresh(_ => slopes.Root.gameObject.SetActive(River));
        }

        private bool River => On("_RiverModeOn");

        #region Foam speed vs the waves

        private float GetFloat(string prop, float fallback = 0f) => Mat.HasProperty(prop) ? Mat.GetFloat(prop) : fallback;

        /// <summary>True when patterns are placed in world space, so drift speeds are in metres.</summary>
        private bool WorldPlaced => !River && On("_WorldSpaceUV");

        private static float Heading(Vector2 v) => Mathf.Repeat(Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg, 360f);

        /// <summary>
        /// How fast and which way the foam pattern drifts, in metres per second. Same maths as SW3's
        /// shader: the pattern moves by time x Overall speed x drift direction x Foam speed.
        /// </summary>
        private (float speed, float heading) FoamDrift(float foamSpeed)
        {
            var d = Mat.HasProperty(DirectionId) ? (Vector2)Mat.GetVector(DirectionId) : Vector2.zero;
            float speed = GetFloat("_Speed", 1f) * d.magnitude * foamSpeed;
            return (Mathf.Abs(speed), Heading(speed >= 0f ? d : -d));
        }

        /// <summary>
        /// How fast the biggest wave's crests travel, in metres per second, and which way. Same maths as
        /// SW3's Gerstner shader: speed = sqrt(g / w) x its time scale, along the wave's own direction.
        /// </summary>
        private bool WaveTravel(out float speed, out float heading, out string why)
        {
            speed = heading = 0f;
            var profile = Env.waveProfile;
            if (!On("_WavesOn")) { why = "Waves are off (Waves tab)."; return false; }
            if (River) { why = "Rivers flow along their mesh, so foam can't be matched in metres."; return false; }
            if (profile == null || profile.layers == null || profile.layers.Length == 0) { why = "No wave shape is set (Waves tab)."; return false; }

            int count = Mathf.Min(Mathf.RoundToInt(GetFloat("_WaveMaxLayers", 64f)), profile.layers.Length);
            WaveProfile.WaveParameters biggest = default;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                var layer = profile.layers[i];
                if (layer == null || !layer.enabled || layer.mode != 0) continue; // radial waves have no single direction
                var p = profile.CreateWaveParameters(layer, (float)i / profile.layers.Length, 1f);
                if (!found || p.amplitude > biggest.amplitude) { biggest = p; found = true; }
            }
            if (!found) { why = "The wave shape has no straight (non-radial) waves turned on."; return false; }

            var baseDir = Mat.HasProperty(DirectionId) ? (Vector2)Mat.GetVector(DirectionId) : Vector2.one;
            var dir = new Vector2(Mathf.Sin(biggest.direction) * baseDir.x, Mathf.Cos(biggest.direction) * baseDir.y);
            if (dir.magnitude < 0.001f) { why = "Ripple and foam drift has flattened the biggest wave (Waves tab)."; return false; }

            float s = GetFloat("_Speed", 1f);
            float timeScale = (WaterObject.CustomTime > 0f ? s : s * s) * GetFloat("_WaveSpeed", 1f); // as the shader (see the adapter)
            float w = 2f * Mathf.PI / (biggest.waveLength * Mathf.Max(0.1f, GetFloat("_WaveFrequency", 1f)));
            speed = Mathf.Sqrt(9.8f * w) / (w * dir.magnitude) * timeScale;
            heading = Heading(dir);
            why = null;
            return true;
        }

        private GameObject FoamSpeedReadout(Transform parent)
        {
            var note = DesignerUI.Note(parent, "");
            OnRefresh(_ =>
            {
                if (!WorldPlaced)
                {
                    note.text = "Foam drift can't be shown in metres: the pattern follows the mesh's UVs " +
                                (River ? "(rivers always do)." : "(Surface tab, Advanced, Pattern placed by).");
                    return;
                }
                float main = GetFloat("_FoamSpeed"), sub = GetFloat("_FoamSubSpeed");
                var (s1, h1) = FoamDrift(main);
                var (s2, h2) = FoamDrift(main * sub);
                string text = $"Foam drifts {s1:0.##} m/s towards {h1:0}°; second layer {s2:0.##} m/s towards {h2:0}°.";
                if (WaveTravel(out float ws, out float wh, out string _)) text += $"\nThe biggest waves travel {ws:0.#} m/s towards {wh:0}°.";
                if (sub < 0f && main != 0f) text += "\n<b>The two layers drift opposite ways, so the foam churns in place.</b>";
                else if (s1 < 0.25f) text += "\n<b>Very slow: the foam will look pinned in place.</b>";
                note.text = text;
            });
            return note.gameObject;
        }

        private GameObject MatchWavesButton(Transform parent)
        {
            var button = DesignerUI.Button(parent, "Match the waves", () =>
            {
                if (!WorldPlaced) { Status("Match the waves needs the pattern placed by world position (not a river)."); return; }
                if (!WaveTravel(out float waveSpeed, out float waveHeading, out string why)) { Status("Can't match the waves: " + why); return; }
                var d = Mat.HasProperty(DirectionId) ? (Vector2)Mat.GetVector(DirectionId) : Vector2.zero;
                float per = GetFloat("_Speed", 1f) * d.magnitude; // metres per second for each 1 of Foam speed
                if (per < 0.001f) { Status("Can't match the waves: Overall speed or the drift direction is 0."); return; }
                SetFloat("_FoamSpeed", Mathf.Clamp(waveSpeed / per, -10f, 10f));
                SetFloat("_FoamSubSpeed", 0.75f);
                RefreshAll();
                float off = Mathf.Abs(Mathf.DeltaAngle(Heading(d), waveHeading));
                Status($"Foam now drifts about {waveSpeed:0.#} m/s, like the biggest waves." +
                       (off > 30f ? $" It drifts towards {Heading(d):0}° but the waves head {waveHeading:0}°: turn Ripple and foam drift (Waves tab) to line them up." : ""));
            });
            Tip(button, "Sets Speed so the foam drifts as fast as the biggest waves travel, and the second layer to 0.75 (same way, a little slower). " +
                        "It matches speed only: the direction stays Ripple and foam drift (Waves tab), which also bends the waves.");
            return button.gameObject;
        }

        #endregion

        /// <summary>The SW3 wave profile: the mix of wave lengths and directions.</summary>
        private GameObject ProfileRow(Transform parent)
        {
            var names = profiles.Select(p => p.name).ToList();
            if (names.Count == 0) names.Add("(none found)");
            var row = DesignerUI.ChoiceRow(parent, "Wave shape", names, Mathf.Max(0, profiles.IndexOf(Env.waveProfile)), i =>
            {
                if (i < profiles.Count) Env.waveProfile = profiles[i];
            });
            Tip(row.Button, "The shape of the waves: SW3's wave profiles mix several wave lengths and directions " +
                            "(Ocean, Lake, Rolling Ocean Swells...). Height, Steepness and Closeness scale it.");
            OnRefresh(all => { if (all) row.Set(Mathf.Max(0, profiles.IndexOf(Env.waveProfile))); });
            return row.Button.transform.parent.gameObject;
        }

        #endregion

        #region Colour

        private void BuildColourWindow()
        {
            colourWindow = building = DesignerWindow.Create(canvas.transform, "Colour", new Vector2(460f, 56f), new Vector2(440f, 880f));
            var c = colourWindow.Content;

            var start = DesignerUI.Foldout(c, "Start from an SW3 preset (optional)", false).Body;
            string StartText() => driver.StartedFromSaved
                ? $"Optional. Starting point: your saved water <b>{driver.StartedFrom}</b>."
                : $"Optional. Starting point: <b>{(string.IsNullOrEmpty(driver.StartedFrom) ? "the scene's water" : driver.StartedFrom)}</b> until you've saved your edits.";
            var startNote = DesignerUI.Note(start, StartText());
            OnRefresh(all => { if (all) startNote.text = StartText(); });
            DesignerUI.Note(start, "Changing replaces every look and motion setting (all tabs except Rain, splashes, wakes and planar reflections).", DesignerUI.Style.Warning);
            if (presets.Count == 0) DesignerUI.Note(start, "No SW3 water materials found in the project (presets are listed in the Editor only).");
            foreach (var p in presets)
            {
                var preset = p;
                DesignerUI.Button(start, preset.name.Replace("StylizedWater3_", ""), () =>
                {
                    driver.LoadMaterial(preset, ProfileFor(preset));
                    RefreshAll();
                    Status("Started from " + preset.name + ".");
                });
            }

            var colours = DesignerUI.Foldout(c, "Water colour", true).Body;
            MatColor(colours, "_BaseColor", "Deep", true, "Colour of deep water. Alpha = how see-through deep water is.");
            MatColor(colours, "_ShallowColor", "Shallow", true, "Colour of shallow water, near the shore and over things just below the surface. Alpha = how see-through it is " +
                                                                "(fully solid hides the caustics).");
            MatColor(colours, "_HorizonColor", "Horizon", true, "Colour towards the horizon, where you look across the water at a low angle. Alpha = how strong.");
            MatSlider(colours, "_HorizonDistance", "Horizon reach", 0.01f, 32f, "How far up from the horizon the horizon colour reaches. Higher = it shows only at very low angles.");
            Needs(MatSlider(colours, "_ColorAbsorption", "Colour absorption", 0f, 1f, "How much the water tints things seen through it as they get deeper, like real water losing red light."),
                (() => Mathf.Approximately(GetFloat("_ShadingMode"), 1f), "Needs Quality: Better looking (Light tab)."),
                (() => On("_RefractionOn"), "Needs Refraction on (Light tab)."));
            MatSlider(colours, "_WaveTint", "Wave tint", -0.1f, 0.1f, "Lightens (above 0) or darkens (below 0) the wave crests.", "0.###");

            var depth = DesignerUI.Foldout(c, "Clarity and depth", true).Body;
            DesignerUI.Note(depth, "Where the colour changes from Shallow to Deep.");
            var depthRows = new[]
            {
                MatSlider(depth, "_DepthVertical", "See-through distance (m)", 0.01f, 16f, "How far you can see into the water along your line of sight, " +
                                                                                          "from the surface to whatever is behind it. Looking across the water sees through more of it, so it looks denser. Higher = clearer water."),
                MatSlider(depth, "_DepthHorizontal", "Depth by height (m)", 0.01f, 8f, "How deep the water is before it counts as fully deep, measured straight down from the surface (like a height fog)."),
            };
            foreach (var row in depthRows)
                Needs(row, (() => !On("_FogSource"), "Depth from is Vertex colour, so the mesh's paint sets the depth instead."),
                           (() => !On("_DisableDepthTexture"), "Without depth is on (Surface tab, Advanced)."));
            MatChoice(depth, "_FogSource", "Depth from", new List<string> { "Depth (automatic)", "Vertex colour (G)" },
                "Where the water's depth comes from. Automatic uses the camera's depth. Vertex colour reads it from the mesh's green channel (painted meshes).");
        }

        #endregion

        #region Surface

        private void BuildSurfaceWindow()
        {
            surfaceWindow = building = DesignerWindow.Create(canvas.transform, "Surface", new Vector2(910f, 56f), new Vector2(440f, 880f));
            var c = surfaceWindow.Content;

            var ripples = DesignerUI.Foldout(c, "Small ripples", true).Body;
            MatToggle(ripples, "_NormalMapOn", "Ripples", "Small ripples that catch the light (a normal map). Off = a glassy surface.");
            foreach (var row in new[]
                     {
                         MatSlider(ripples, "_NormalStrength", "Strength", 0f, 1f, "How strong the ripples are."),
                         MatTiling(ripples, "_NormalTiling", "Size", 0.01f, 2f, "How big the ripple pattern is. Lower = larger ripples."),
                         MatSlider(ripples, "_NormalSubTiling", "Second layer size", 0.01f, 2f, "Size of the second ripple layer, relative to the first. Two layers hide repetition."),
                         MatSlider(ripples, "_NormalSpeed", "Speed", -5f, 5f, "How fast the ripples move, relative to Overall speed."),
                         MatSlider(ripples, "_NormalSubSpeed", "Second layer speed", -5f, 5f, "Speed of the second layer. A different speed (or direction) looks more natural."),
                     })
                Needs(row, () => On("_NormalMapOn"), "Turn on Ripples first.");
            var far = MatToggle(ripples, "_DistanceNormalsOn", "Larger ripples far away", "Swaps to a larger ripple pattern in the distance, so far water doesn't look busy or repetitive.");
            Needs(far, () => On("_NormalMapOn"), "Turn on Ripples first.");
            var (farStart, farEnd) = MatPair(ripples, "_DistanceNormalsFadeDist", "Far ripples from (m)", "Fully by (m)", 0f, 1000f,
                "Distance where the larger far-away ripples start to blend in.", "Distance where only the far-away ripples remain.");
            var farTiling = MatSlider(ripples, "_DistanceNormalsTiling", "Far ripple size", 0.005f, 0.25f, "Size of the far-away pattern, relative to the near one. Lower = larger.", "0.###");
            foreach (var row in new[] { farStart, farEnd, farTiling })
                Needs(row, () => On("_NormalMapOn") && On("_DistanceNormalsOn"), "Turn on Ripples and Larger ripples far away first.");

            var foam = DesignerUI.Foldout(c, "Foam on open water", true).Body;
            MatToggle(foam, "_FoamOn", "Foam", "Foam on the open water: patches, and whitecaps on wave crests. Shore foam is in the Shore tab.");
            var foamRows = new List<GameObject>
            {
                MatColor(foam, "_FoamColor", "Colour", false, "Foam colour. Alpha = how solid it is."),
                MatSlider(foam, "_FoamBaseAmount", "Amount everywhere", 0f, 1f, "Foam spread across the whole surface. Storms want more."),
                MatSlider(foam, "_FoamStrength", "Strength", 0f, 3f, "How bright and solid the foam is."),
                MatSlider(foam, "_FoamClipping", "Crispness", 0f, 0.999f, "Cuts away faint foam. Higher = fewer, crisper patches.", "0.###"),
                MatTiling(foam, "_FoamTiling", "Pattern size", 0.01f, 1f, "How big the foam pattern is. Lower = larger patches."),
                MatSlider(foam, "_FoamSubTiling", "Second layer size", 0.01f, 2f, "Size of the second foam layer, relative to the first."),
                MatSlider(foam, "_FoamSpeed", "Speed", -10f, 10f, "How fast the foam pattern drifts, in the direction of Ripple and foam drift (Waves tab). " +
                                                                  "Foam doesn't ride on the waves in SW3: it only moves by this drift, so a low value looks pinned in place " +
                                                                  "while the waves roll under it. The readout below shows it in metres per second. Negative = drifts backwards."),
                MatSlider(foam, "_FoamSubSpeed", "Second layer speed (× Speed)", -2f, 2f, "Speed of the second foam layer, as a multiple of Speed: " +
                                                                                          "1 = the same, 0.5 = half. Negative = the opposite way, which makes the foam churn in place instead of travelling."),
                FoamSpeedReadout(foam),
                MatchWavesButton(foam),
                MatSlider(foam, "_FoamDistortion", "Wobble", 0f, 3f, "How much the ripples push the foam pattern around."),
                MatSlider(foam, "_FoamBubblesStrength", "Bubbles", 0f, 1f, "Faint bubbles around the foam."),
                MatSlider(foam, "_FoamBubblesSpread", "Bubble spread", 0f, 2f, "How far the bubbles spread from the foam."),
            };
            DesignerUI.Header(foam, "Whitecaps (foam on wave crests)");
            var (crestFrom, crestTo) = MatPair(foam, "_FoamCrestMinMaxHeight", "From height (m)", "Full at (m)", -5f, 5f,
                "Wave height where foam starts to appear on crests.", "Wave height where crests are fully foamy. Needs Waves on.");
            foamRows.Add(crestFrom);
            foamRows.Add(crestTo);
            foreach (var row in foamRows) Needs(row, () => On("_FoamOn"), "Turn on Foam first.");
            var foamFar = MatToggle(foam, "_FoamDistanceOn", "Larger foam far away", "Swaps to a larger foam pattern in the distance, so far water doesn't look repetitive.");
            Needs(foamFar, () => On("_FoamOn"), "Turn on Foam first.");
            var (foamFarStart, foamFarEnd) = MatPair(foam, "_DistanceFoamFadeDist", "Far foam from (m)", "Fully by (m)", 0f, 1000f,
                "Distance where the larger far-away foam starts to blend in.", "Distance where only the far-away foam remains.");
            var foamFarTiling = MatSlider(foam, "_DistanceFoamTiling", "Far foam size", 0.01f, 1f, "Size of the far-away foam pattern, relative to the near one. Lower = larger.");
            foreach (var row in new[] { foamFarStart, foamFarEnd, foamFarTiling })
                Needs(row, () => On("_FoamOn") && On("_FoamDistanceOn"), "Turn on Foam and Larger foam far away first.");

            var sparkle = DesignerUI.Foldout(c, "Sparkles", false).Body;
            Needs(MatSlider(sparkle, "_SparkleIntensity", "Brightness", 0f, 10f, "Tiny glints of sunlight on the ripples. 0 = none."),
                () => On("_NormalMapOn"), "Sparkles come from the ripples: turn on Ripples first.");
            Needs(MatSlider(sparkle, "_SparkleSize", "Size", 0f, 1f, "How big each glint is."),
                () => On("_NormalMapOn"), "Sparkles come from the ripples: turn on Ripples first.");

            var look = DesignerUI.Foldout(c, "Style", false).Body;
            MatToggle(look, "_FlatShadingOn", "Flat shading", "Faceted, low-poly look: each triangle of the mesh is shaded flat. Best with Waves on.");

            var advanced = DesignerUI.Foldout(c, "Advanced", false).Body;
            DesignerUI.Note(advanced, "Rarely needed. Change these only if the water's mesh or scene needs it.");
            var placedBy = MatChoice(advanced, "_WorldSpaceUV", "Pattern placed by", new List<string> { "Mesh UVs", "World position" },
                "World position = patterns line up across separate water meshes and don't stretch with the mesh. Mesh UVs = they follow the mesh.");
            Needs(placedBy, () => !River, "River (Waves tab): rivers always place their patterns by the mesh's UVs, so this has no effect.");
            MatChoice(advanced, "_Cull", "Faces drawn", new List<string> { "Both sides", "Underside only", "Top only (usual)" },
                "Which side of the water surface is drawn. Both = also visible from below.");
            MatToggle(advanced, "_DisableDepthTexture", "Without depth", "Draws the water without the camera's depth. Cheaper, but shore foam, " +
                                                                        "clarity and depth colours no longer work. For low-end devices.");
            MatToggle(advanced, "_VertexColorWaveFlattening", "Flatten waves by vertex colour (B)", "Painted meshes: blue vertex colour flattens the waves there (e.g. in a harbour).");
            MatToggle(advanced, "_VertexColorFoam", "Foam by vertex colour (A)", "Painted meshes: vertex alpha adds foam there.");
            MatToggle(advanced, "_VertexColorTransparency", "See-through by vertex colour (G)", "Painted meshes: green vertex colour makes the water see-through there.");
        }

        #endregion

        #region Light

        private void BuildLightWindow()
        {
            lightWindow = building = DesignerWindow.Create(canvas.transform, "Light", new Vector2(1360f, 56f), new Vector2(470f, 880f));
            var c = lightWindow.Content;

            var lighting = DesignerUI.Foldout(c, "Lighting", true).Body;
            MatChoice(lighting, "_ShadingMode", "Quality", new List<string> { "Faster", "Better looking" },
                "Better looking = SW3's full shading. Faster = simpler, cheaper shading for low-end devices.");
            MatToggle(lighting, "_LightingOn", "Lit by the scene", "On = the sun and lights shade the water. Off = flat, unlit colour (a stylised look).");
            var shadows = MatToggle(lighting, "_ReceiveShadows", "Shadows on the water", "Shadows of objects fall on the water. " +
                                                                                       "Also needs shadows on transparent objects turned on in SW3's render feature (project setting).");
            var shadowStrength = MatSlider(lighting, "_ShadowStrength", "Shadow strength", 0f, 1f, "How dark the shadows on the water are.");
            Needs(shadows, () => On("_LightingOn"), "Turn on Lit by the scene first.");
            Needs(shadowStrength, () => On("_LightingOn") && On("_ReceiveShadows"), "Turn on Lit by the scene and Shadows on the water first.");

            var glint = DesignerUI.Foldout(c, "Sun glint", true).Body;
            MatToggle(glint, "_SpecularReflectionsOn", "Glints", "Bright reflections of the sun and lights on the water.");
            foreach (var row in new[]
                     {
                         MatSlider(glint, "_SunReflectionSize", "Sun glint size", 0f, 1f, "How big the sun's reflection is."),
                         MatSlider(glint, "_SunReflectionStrength", "Sun glint strength", 0f, 50f, "How bright the sun's reflection is."),
                         MatSlider(glint, "_SunReflectionDistortion", "Sun glint scatter", 0f, 2f, "How much the waves and ripples break up the sun's reflection."),
                         MatToggle(glint, "_SunReflectionSharp", "Sharp sun glint", "A crisp, cartoon-style sun reflection instead of a soft one."),
                     })
                Needs(row, () => On("_SpecularReflectionsOn"), "Turn on Glints first.");
            foreach (var row in new[]
                     {
                         MatSlider(glint, "_PointSpotLightReflectionStrength", "Lamp glint strength", 0f, 50f, "How bright reflections of point and spot lights are (lamps, torches)."),
                         MatSlider(glint, "_PointSpotLightReflectionSize", "Lamp glint size", 0f, 1f, "How big reflections of point and spot lights are."),
                         MatSlider(glint, "_PointSpotLightReflectionDistortion", "Lamp glint scatter", 0f, 1f, "How much the ripples break up lamp reflections."),
                         MatToggle(glint, "_PointSpotLightReflectionSharp", "Sharp lamp glints", "Crisp, cartoon-style lamp reflections."),
                     })
                Needs(row, (() => On("_SpecularReflectionsOn"), "Turn on Glints first."),
                           (() => On("_LightingOn"), "Lamps only light the water when Lit by the scene is on."));

            var reflections = DesignerUI.Foldout(c, "Reflections", true).Body;
            DesignerUI.Note(reflections, "Water reflections come in up to three layers. <b>Sky</b>: the scene's sky reflection, always the base. " +
                                         "<b>Screen-space</b>: things on screen, drawn over the sky. <b>Planar</b>: a true mirror image, drawn over everything. " +
                                         "In the combined weather + water designer, the sky layer comes from the weather's Sky > Reflections: raise its resolution if calm water looks soft. " +
                                         "A Reflection Probe in the scene replaces the sky layer near it. With Mirror image on, the sky layer barely shows.");
            MatToggle(reflections, "_EnvironmentReflectionsOn", "Sky reflections", "Reflect the scene's sky (its reflection probe or skybox). Off = no reflections except screen-space and planar.");
            var refl = new List<GameObject>
            {
                MatSlider(reflections, "_ReflectionStrength", "Strength", 0f, 1f, "How strong the sky reflection is."),
                MatSlider(reflections, "_ReflectionDistortion", "Ripple distortion", 0f, 1f, "How much waves and ripples bend the reflection."),
                MatSlider(reflections, "_ReflectionBlur", "Blur", 0f, 1f, "Blurs the sky reflection. Higher = softer, hazier."),
                MatSlider(reflections, "_ReflectionFresnel", "Only at low angles", 0.01f, 20f, "How much the reflection fades when looking straight down. Higher = reflections only near the horizon."),
            };
            foreach (var row in refl) Needs(row, () => On("_EnvironmentReflectionsOn"), "Turn on Sky reflections first.");
            Needs(MatSlider(reflections, "_ReflectionLighting", "Darken in shadow", 0f, 1f, "How much the scene's lighting darkens the reflection (e.g. at night or in shadow)."),
                (() => On("_EnvironmentReflectionsOn"), "Turn on Sky reflections first."),
                (() => On("_LightingOn"), "Needs Lit by the scene on."));
            MatToggle(reflections, "_ScreenSpaceReflectionsEnabled", "Screen-space reflections",
                "Reflects things already on screen (boats, rocks, the shore), drawn over the sky. Needs SW3's screen-space reflections set up in the project's renderer, " +
                "and the Opaque Texture turned on in the URP asset (project settings).");
            DesignerUI.Header(reflections, "Planar reflections");
            var planarToggle = DesignerUI.ToggleRow(reflections, "Mirror image", Env.planar.on, v => Env.planar.on = v);
            Tip(planarToggle, "A true mirror image of the scene on the water: sharp and accurate, but it draws the scene a second time. " +
                              "Not for rivers. Adds SW3's planar reflection renderer while playing if the scene has none.");
            OnRefresh(all => { if (all) planarToggle.SetIsOnWithoutNotify(Env.planar.on); });
            var planarRow = planarToggle.transform.parent.gameObject;
            Needs(planarRow, () => !River, "Planar reflections don't work on rivers.");
            var quality = EnvSlider(reflections, "Mirror resolution", 0.25f, 1f, () => Env.planar.quality, v => Env.planar.quality = v,
                "Resolution of the mirror image, as a share of the screen. Lower = softer and cheaper.");
            var sky = EnvToggle(reflections, "Mirror the sky too", () => Env.planar.includeSky, v => Env.planar.includeSky = v,
                "Also draw the sky in the mirror image. Off = only objects; the sky comes from Sky reflections.");
            var planarShadows = EnvToggle(reflections, "Shadows in the mirror", () => Env.planar.shadows, v => Env.planar.shadows = v,
                "Show shadows in the mirror image. Costs more.");
            foreach (var row in new[] { quality, sky, planarShadows })
                Needs(row, () => Env.planar.on && !River, "Turn on Mirror image first.");

            var refraction = DesignerUI.Foldout(c, "Refraction (bending under water)", false).Body;
            MatToggle(refraction, "_RefractionOn", "Refraction", "Things under the water look bent and wobbly through the surface. " +
                                                                 "Needs the Opaque Texture turned on in the URP asset (project settings). Little effect with Waves and Ripples both off.");
            Needs(MatSlider(refraction, "_RefractionStrength", "Strength", 0f, 1f, "How much things under the water are bent."),
                () => On("_RefractionOn"), "Turn on Refraction first.");
            Needs(MatSlider(refraction, "_RefractionChromaticAberration", "Colour fringes", 0f, 1f, "Splits colours slightly at the edges of bent shapes, like a lens."),
                (() => On("_RefractionOn"), "Turn on Refraction first."),
                (() => Mathf.Approximately(GetFloat("_ShadingMode"), 1f), "Needs Quality: Better looking."));

            var translucency = DesignerUI.Foldout(c, "Translucency (light through waves)", false).Body;
            MatToggle(translucency, "_TranslucencyOn", "Translucency", "Sunlight glowing through the waves when you look towards the sun.");
            foreach (var row in new[]
                     {
                         MatSlider(translucency, "_TranslucencyStrength", "Strength", 0f, 3f, "How strong the glow through the waves is."),
                         MatSlider(translucency, "_TranslucencyStrengthDirect", "Facing the sun", 0f, 0.5f, "Extra glow when looking almost straight at the sun.", "0.###"),
                         MatSlider(translucency, "_TranslucencyExp", "Tightness", 1f, 32f, "Higher = the glow only shows close to the sun's direction."),
                         MatSlider(translucency, "_TranslucencyCurvatureMask", "Only on wave faces", 0f, 1f, "Keeps the glow to the sides of waves, where real water is thinnest."),
                         MatSlider(translucency, "_TranslucencyReflectionMask", "Hide under reflections", 0f, 1f, "How much reflections cover the glow."),
                     })
                Needs(row, () => On("_TranslucencyOn"), "Turn on Translucency first.");

            var caustics = DesignerUI.Foldout(c, "Caustics (light patterns below)", false).Body;
            MatToggle(caustics, "_CausticsOn", "Caustics", "Dancing patterns of light on things under the water, like a swimming pool. " +
                                                           "With Without depth on (Surface tab, Advanced) they're drawn on the water surface instead, and only show where the water is see-through.");
            foreach (var row in new[]
                     {
                         MatSlider(caustics, "_CausticsBrightness", "Brightness", 0f, 10f, "How bright the light patterns are."),
                         MatSlider(caustics, "_CausticsChromance", "Colour", 0f, 1f, "0 = white light; 1 = rainbow-tinted edges."),
                         MatSlider(caustics, "_CausticsTiling", "Size", 0.01f, 2f, "How big the pattern is. Lower = larger."),
                         MatSlider(caustics, "_CausticsSpeed", "Speed", 0f, 1f, "How fast the patterns move."),
                         MatSlider(caustics, "_CausticsDistortion", "Wobble", 0f, 1f, "How much the ripples push the pattern around."),
                         MatToggle(caustics, "_EnableDirectionalCaustics", "Follow the sun", "Patterns only on surfaces facing the sun, and stretched by its angle. " +
                                                                                            "Also needs Directional caustics allowed in SW3's render feature (project setting)."),
                     })
                Needs(row, () => On("_CausticsOn"), "Turn on Caustics first.");
        }

        #endregion

        #region Shore

        private void BuildShoreWindow()
        {
            shoreWindow = building = DesignerWindow.Create(canvas.transform, "Shore", new Vector2(460f, 56f), new Vector2(440f, 760f));
            var c = shoreWindow.Content;

            var foam = DesignerUI.Foldout(c, "Shore foam", true).Body;
            DesignerUI.Note(foam, "Foam where the water meets the shore and objects (rocks, posts, boats).");
            MatToggle(foam, "_IntersectionFoamOn", "Shore foam", "Foam lines where the water touches things.");
            var rows = new List<GameObject>
            {
                MatChoice(foam, "_IntersectionSource", "Found by", new List<string> { "Depth (automatic)", "Vertex colour (R)", "Both" },
                    "Automatic finds the shore from the camera's depth. Vertex colour uses the mesh's red channel (painted meshes)."),
                MatColor(foam, "_IntersectionColor", "Colour", false, "Shore foam colour. Alpha = how solid."),
                MatSlider(foam, "_IntersectionLength", "Width (m)", 0.01f, 10f, "How far the foam reaches out from the shore."),
                MatSlider(foam, "_IntersectionFalloff", "Fade", 0.01f, 1f, "How gradually the foam fades towards open water."),
                MatSlider(foam, "_IntersectionClipping", "Cutoff", 0.01f, 1f, "Cuts away faint foam. Higher = thinner, broken foam."),
                MatToggle(foam, "_IntersectionSharp", "Hard edge", "Crisp, cartoon-style foam edges instead of soft ones."),
                MatSlider(foam, "_IntersectionTiling", "Pattern size", 0.01f, 2f, "How big the foam's noise pattern is. Lower = larger."),
                MatSlider(foam, "_IntersectionSpeed", "Speed", 0f, 2f, "How fast the foam pattern moves."),
            };
            DesignerUI.Header(foam, "Foam lines");
            rows.Add(MatSlider(foam, "_IntersectionRippleDist", "Number of lines", 0f, 64f, "How many foam lines ripple out from the shore. Higher = more, closer lines. 0 = none."));
            rows.Add(MatSlider(foam, "_IntersectionRippleStrength", "Line strength", 0f, 1f, "How visible the foam lines are."));
            rows.Add(MatSlider(foam, "_IntersectionRippleSpeed", "Line speed", 0f, 10f, "How fast the foam lines move."));
            foreach (var row in rows) Needs(row, () => On("_IntersectionFoamOn"), "Turn on Shore foam first.");
            Needs(MatSlider(foam, "_IntersectionDistortion", "Wobble", 0f, 1f, "How much the ripples push the foam around."),
                (() => On("_IntersectionFoamOn"), "Turn on Shore foam first."),
                (() => On("_NormalMapOn"), "The wobble comes from the ripples: turn on Ripples (Surface tab) first."));
            var depthWarning = DesignerUI.Note(foam, "Found by Depth can't find the shore while Without depth is on (Surface tab, Advanced). " +
                                                     "Switch Found by to Vertex colour, or turn Without depth off.", DesignerUI.Style.Warning).gameObject;
            OnRefresh(_ => depthWarning.SetActive(On("_IntersectionFoamOn") && On("_DisableDepthTexture") && GetFloat("_IntersectionSource") < 0.5f));

            var edge = DesignerUI.Foldout(c, "Soft edge", true).Body;
            Needs(MatSlider(edge, "_EdgeFade", "Edge softness (m)", 0f, 5f, "Fades the water out where it meets the shore, so there's no hard line. 0 = hard edge."),
                () => !On("_DisableDepthTexture"), "Needs the depth: Without depth is on (Surface tab, Advanced).");
            MatSlider(edge, "_DepthOffset", "Depth nudge", -3f, 3f, "Nudges how the water sorts against nearby objects. Only for fixing flicker at the shoreline.");
        }

        #endregion

        #region Mood

        /// <summary>
        /// A starting point for how the water moves: sets the waves, the open-water foam and Follow the
        /// rain in one go, then everything stays editable in the tabs. Never touches colour, light,
        /// shore or the SW3 style. Applied once: nothing is kept or reverted afterwards.
        /// </summary>
        private class Mood
        {
            public string Name, Blurb;
            public float Height, Steepness, Length, Speed, FoamAmount, CrestFrom, CrestFull;
            public bool Foam, FollowRain;
        }

        // Calibrated against SW3's Ocean material (height 1, steepness 1.56, crests 0.58 to 0.8 m).
        private static readonly Mood[] Moods =
        {
            new Mood { Name = "Calm", Blurb = "flat, glassy water with a slow, gentle swell and no whitecaps",
                       Height = 0.2f, Steepness = 0.5f, Length = 1.4f, Speed = 0.7f, Foam = false, FoamAmount = 0f, CrestFrom = 1.5f, CrestFull = 2.5f, FollowRain = false },
            new Mood { Name = "Breezy", Blurb = "a nice day with some chop and a few whitecaps on the peaks",
                       Height = 0.6f, Steepness = 1.5f, Length = 1f, Speed = 1f, Foam = true, FoamAmount = 0.05f, CrestFrom = 0.5f, CrestFull = 0.9f, FollowRain = false },
            new Mood { Name = "Stormy", Blurb = "a wild, dangerous sea: tall, steep, short, fast waves, heavy whitecaps and ripples from the rain",
                       Height = 1.6f, Steepness = 3.5f, Length = 0.7f, Speed = 1.8f, Foam = true, FoamAmount = 0.35f, CrestFrom = 0.2f, CrestFull = 0.7f, FollowRain = true },
        };

        // The values the mood touches, as they were after the last mood (or at the start): edits since then ask before being replaced.
        private float[] moodBaseline;

        private float[] MoodValues()
        {
            var crest = Mat.HasProperty("_FoamCrestMinMaxHeight") ? Mat.GetVector("_FoamCrestMinMaxHeight") : Vector4.zero;
            return new[]
            {
                GetFloat("_WavesOn"), GetFloat("_WaveHeight"), GetFloat("_WaveSteepness"), GetFloat("_WaveFrequency"), GetFloat("_WaveSpeed"),
                GetFloat("_FoamOn"), GetFloat("_FoamBaseAmount"), crest.x, crest.y, Env.effects.followRain ? 1f : 0f,
            };
        }

        private bool EditedSinceMood()
        {
            if (moodBaseline == null) return false;
            var now = MoodValues();
            for (int i = 0; i < now.Length; i++)
                if (!Mathf.Approximately(now[i], moodBaseline[i])) return true;
            return false;
        }

        private void BuildMoodButton(Transform row)
        {
            Button button = null;
            button = DesignerUI.Button(row, "Mood", () =>
                PopupMenu.Show((RectTransform)button.transform, Moods.Select(m => m.Name).ToList(), -1, i => PickMood(Moods[i])), 90f);
            Tooltip.Add(button.gameObject, null, "A starting point for how the water moves. Sets the waves, the foam on open water " +
                "and Follow the rain; you can change any of it afterwards. Never changes the colour.\n\n" +
                string.Join("\n", Moods.Select(m => $"{m.Name}: {m.Blurb}.")));
        }

        private void PickMood(Mood mood)
        {
            if (!EditedSinceMood()) { ApplyMood(mood); return; }
            ConfirmDialog.Show(canvas.transform, $"Apply {mood.Name}?",
                "Replaces your Waves settings and the foam on open water (Surface tab), and sets Follow the rain. " +
                "Colour, light and shore stay as they are.",
                "Apply", () => ApplyMood(mood));
        }

        private void ApplyMood(Mood mood)
        {
            SetFloat("_WavesOn", 1f);
            SetFloat("_WaveHeight", mood.Height);
            SetFloat("_WaveSteepness", mood.Steepness);
            SetFloat("_WaveFrequency", mood.Length);
            SetFloat("_WaveSpeed", mood.Speed);
            // Calm leaves foam on if it was: patches can stay, there are just no whitecaps.
            if (mood.Foam) SetFloat("_FoamOn", 1f);
            SetFloat("_FoamBaseAmount", mood.FoamAmount);
            if (Mat.HasProperty("_FoamCrestMinMaxHeight"))
            {
                var crest = Mat.GetVector("_FoamCrestMinMaxHeight");
                Mat.SetVector("_FoamCrestMinMaxHeight", new Vector4(mood.CrestFrom, mood.CrestFull, crest.z, crest.w));
            }
            Env.effects.followRain = mood.FollowRain;
            SyncKeywords();
            RefreshAll();
            Status($"{mood.Name}: waves and foam set. Change anything in the tabs; colour wasn't touched.");
        }

        #endregion

        #region Effects

        private void BuildEffectsWindow()
        {
            effectsWindow = building = DesignerWindow.Create(canvas.transform, "Rain, splashes, wakes", new Vector2(1360f, 56f), new Vector2(440f, 860f));
            var c = effectsWindow.Content;
            DesignerUI.Note(c, "Small details drawn on top of the water: ripples from raindrops, splashes when things hit the water, " +
                               "and foam trails behind moving objects.");
            if (driver.Effects == null)
            {
                DesignerUI.Note(c, "No Water Effects in the scene, so these settings are saved but not shown.", DesignerUI.Style.Warning);
            }
            var fx = new Func<WaterEffectSettings>(() => Env.effects);

            var rain = DesignerUI.Foldout(c, "Rain ripples", true).Body;
            EnvToggle(rain, "Follow the rain", () => fx().followRain, v => fx().followRain = v,
                "On = when it rains in the weather, raindrop ripples appear to match: light rain, a few; heavy rain, lots. " +
                "Snow makes none. Only works when this water is paired with weather (combined weather + water designer).");
            var rainNow = DesignerUI.Note(rain, "");
            OnRefresh(_ =>
            {
                bool show = driver.HasLiveRain && fx().followRain;
                rainNow.gameObject.SetActive(show);
                if (show) rainNow.text = driver.LiveRain < 0.05f ? "The weather isn't raining right now."
                                       : $"The weather's rain right now: {(driver.LiveRain < 0.5f ? "light" : "heavy")}.";
            });
            EnvSlider(rain, "Without rain", 0f, 1f, () => fx().rainRipples, v => fx().rainRipples = v,
                "Ripples the water has even when it isn't raining (a drizzly look). 0 = none.");
            var preview = DesignerUI.SliderRow(rain, "Try rain (test)", 0f, 1f, driver.PreviewRain, v => driver.PreviewRain = v);
            Tooltip.Add(preview.Root.gameObject, preview.Label, "See the ripples as if it were raining this hard. Not saved.");
            EnvSlider(rain, "Around you (m)", 1f, 100f, () => fx().rippleRadius, v => fx().rippleRadius = v, "How far around the camera ripples appear.");
            EnvSlider(rain, "Per second", 0f, 2000f, () => fx().ripplesPerSecond, v => fx().ripplesPerSecond = v, "Ripples per second in the heaviest rain.", "0");
            EnvSlider(rain, "Smallest (m)", 0.05f, 3f, () => fx().rippleSize.x, v => fx().rippleSize = new Vector2(v, Mathf.Max(v, fx().rippleSize.y)), "Size of the smallest ripples.");
            EnvSlider(rain, "Largest (m)", 0.05f, 3f, () => fx().rippleSize.y, v => fx().rippleSize = new Vector2(Mathf.Min(v, fx().rippleSize.x), v), "Size of the largest ripples.");
            EnvSlider(rain, "Lasts (s)", 0.05f, 3f, () => fx().rippleLife, v => fx().rippleLife = v, "How long one ripple lasts.");
            EnvColor(rain, "Colour", () => fx().rippleColor, v => fx().rippleColor = v, "Ripple colour. Alpha = how visible.");

            var splash = DesignerUI.Foldout(c, "Splashes", true).Body;
            EnvSlider(splash, "Droplets", 0f, 200f, () => fx().splashDroplets, v => fx().splashDroplets = Mathf.RoundToInt(v), "Droplets thrown by a full-strength splash.", "0");
            EnvSlider(splash, "Throw speed (m/s)", 0f, 20f, () => fx().splashHeight, v => fx().splashHeight = v, "How fast a full-strength splash throws droplets upwards. Higher = taller splashes.");
            EnvColor(splash, "Colour", () => fx().splashColor, v => fx().splashColor = v, "Splash droplet colour.");
            var strength = DesignerUI.SliderRow(splash, "Test strength", 0f, 1f, splashStrength, v => splashStrength = v);
            Tooltip.Add(strength.Root.gameObject, strength.Label, "How hard the test splash is. Not saved.");
            DesignerUI.Button(splash, "Splash in front of the camera", () =>
            {
                var cam = Camera.main;
                var manager = driver.Manager;
                if (cam == null || manager == null) { Status("Splashes need a camera and a Water Manager in the scene."); return; }
                Vector3 f = cam.transform.forward; f.y = 0f;
                Vector3 p = cam.transform.position + (f.sqrMagnitude > 0f ? f.normalized : Vector3.forward) * 12f;
                p.y = manager.GetHeight(p);
                manager.Splash(p, splashStrength);
            });

            var wake = DesignerUI.Foldout(c, "Wake foam", true).Body;
            DesignerUI.Note(wake, "Foam left behind moving objects. Each object's own wake settings are in Floating objects.");
            EnvSlider(wake, "Lasts (s)", 0.05f, 10f, () => fx().wakeLife, v => fx().wakeLife = v, "How long wake foam stays on the water.");
            EnvSlider(wake, "Spread", 0f, 2f, () => fx().wakeSpread, v => fx().wakeSpread = v, "How fast the wake spreads sideways, per m/s of the object's speed.");
            EnvSlider(wake, "Rides the waves", 0f, 1f, () => fx().followWaves, v => fx().followWaves = v, "How much the wake foam rides up and down with the waves.");
            EnvColor(wake, "Colour", () => fx().wakeColor, v => fx().wakeColor = v, "Wake foam colour. Alpha = how solid.");
        }

        #endregion

        #region Floating objects

        private void BuildFloatingWindow()
        {
            floatingWindow = building = DesignerWindow.Create(canvas.transform, "Floating objects", new Vector2(1440f, 56f), new Vector2(420f, 760f));
            floaters.Clear();
            floaters.AddRange(FindObjectsByType<WaterBuoyancy>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(b => b.gameObject.scene.IsValid())
                .OrderBy(b => b.name));
            RebuildFloatingWindow();
        }

        /// <summary>Rebuilt when another object is picked; these rows edit scene objects, not the water environment.</summary>
        private void RebuildFloatingWindow()
        {
            var c = floatingWindow.Content;
            DesignerUI.ClearChildren(c);
            DesignerUI.Note(c, "Floating objects belong to the scene, not the water environment. Press Keep to copy an object's settings back when Play stops.");

            DesignerUI.Header(c, "Try it");
            var row = DesignerUI.Row(c);
            var drop = DesignerUI.Button(row, "Drop a crate", DropCrate);
            Tooltip.Add(drop.gameObject, null, "Drops a copy of the crate template from above the drop zone. Up to 12 at once.");
            var boatButton = DesignerUI.Button(row, boatRunning ? "Stop boat" : "Start boat", null);
            boatButton.onClick.AddListener(() =>
            {
                boatRunning = !boatRunning;
                DesignerUI.SetButtonText(boatButton, boatRunning ? "Stop boat" : "Start boat");
            });
            Tooltip.Add(boatButton.gameObject, null, "Drives the boat round in a circle so it leaves a wake.");
            var thrust = DesignerUI.SliderRow(c, "Boat thrust", 0f, 10f, boatThrust, v => boatThrust = v);
            Tooltip.Add(thrust.Root.gameObject, thrust.Label, "How hard the test boat is pushed. Not saved.");

            if (floaters.Count == 0)
            {
                DesignerUI.Note(c, "No objects with Water Buoyancy in the scene.");
                return;
            }

            floaterIndex = Mathf.Clamp(floaterIndex, 0, floaters.Count - 1);
            var names = floaters.Select(f => f.gameObject.activeSelf ? f.name : f.name + " (template)").ToList();
            DesignerUI.Header(c, "Object");
            var pick = DesignerUI.ChoiceRow(c, "Tune", names, floaterIndex, i => { floaterIndex = i; RebuildFloatingWindow(); });
            Tip(pick.Button, "Which floating object to tune. Crates you drop are copies of the template: tune the template to change them.");

            var buoyancy = floaters[floaterIndex];
            var body = buoyancy.GetComponent<Rigidbody>();
            var wake = buoyancy.GetComponent<WaterWake>();

            if (buoyancy.gameObject.activeInHierarchy && body != null)
                DesignerUI.Button(c, "Lift and drop it (splash test)", () =>
                {
                    body.position += Vector3.up * 5f;
                    body.linearVelocity = Vector3.zero;
                });

            DesignerUI.Header(c, "Floating");
            if (body != null)
                ObjectSlider(c, "Mass (kg)", 1f, 2000f, body.mass, v => body.mass = Mathf.Max(0.01f, v), "How heavy it is. Heavier objects sit lower and are harder to push.", "0");
            ObjectSlider(c, "Floatiness", 0.5f, 5f, buoyancy.floatiness, v => buoyancy.floatiness = v,
                "How strongly it floats. 1 = only just floats; higher = rides higher.");
            ObjectSlider(c, "Full push depth (m)", 0.01f, 3f, buoyancy.fullForceDepth, v => buoyancy.fullForceDepth = v,
                "How deep a float point sinks before the water pushes it up fully. Smaller = stiffer, bouncier bobbing.");
            ObjectSlider(c, "Settle", 0f, 10f, buoyancy.settle, v => buoyancy.settle = v, "How quickly bobbing up and down dies away.");
            ObjectSlider(c, "Steadiness", 0f, 10f, buoyancy.rockDamping, v => buoyancy.rockDamping = v, "How quickly rocking and spinning dies away. Lower = rocks more.");
            ObjectSlider(c, "Water drag", 0f, 5f, buoyancy.waterDrag, v => buoyancy.waterDrag = v, "How much the water slows it sliding across.");
            var splashToggle = DesignerUI.ToggleRow(c, "Splash when it lands", buoyancy.splashOnEntry, v => buoyancy.splashOnEntry = v);
            Tip(splashToggle, "Splash when it drops into the water.");
            ObjectSlider(c, "Splash speed (m/s)", 0f, 10f, buoyancy.splashSpeed, v => buoyancy.splashSpeed = v, "How fast it must be falling to splash.");

            if (wake != null)
            {
                DesignerUI.Header(c, "Wake");
                ObjectSlider(c, "Width (m)", 0.05f, 10f, wake.width, v => wake.width = v, "Width of the object at the waterline.");
                ObjectSlider(c, "Slowest speed (m/s)", 0f, 5f, wake.minSpeed, v => wake.minSpeed = v, "Slowest speed that leaves a wake.");
                ObjectSlider(c, "Spacing (m)", 0.05f, 3f, wake.spacing, v => wake.spacing = v, "Metres travelled between wake puffs. Smaller = denser wake.");
                ObjectSlider(c, "Waterline tolerance (m)", 0f, 3f, wake.waterlineTolerance, v => wake.waterlineTolerance = v,
                    "How far above or below the surface the stern can be and still make a wake.");
            }

            DesignerUI.Button(c, "Keep these settings after Play", () =>
            {
                WaterEnvironmentSaving.Keep(buoyancy);
                if (body != null) WaterEnvironmentSaving.Keep(body);
                Status(wake != null ? WaterEnvironmentSaving.Keep(wake) : WaterEnvironmentSaving.Keep(buoyancy));
            }, color: DesignerUI.Style.AccentDim);
        }

        private static void ObjectSlider(Transform parent, string label, float min, float max, float value, Action<float> set, string tip, string format = "0.##")
        {
            var row = DesignerUI.SliderRow(parent, label, min, max, value, v => set(v), format);
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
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

        #region Rows

        // Feature switches backed by a shader keyword: (property, keyword, keyword is on when the switch is off).
        private static readonly (string prop, string keyword, bool inverted)[] Keywords =
        {
            ("_WavesOn", "_WAVES", false),
            ("_RiverModeOn", "_RIVER", false),
            ("_NormalMapOn", "_NORMALMAP", false),
            ("_DistanceNormalsOn", "_DISTANCE_NORMALS", false),
            ("_FlatShadingOn", "_FLAT_SHADING", false),
            ("_TranslucencyOn", "_TRANSLUCENCY", false),
            ("_RefractionOn", "_REFRACTION", false),
            ("_CausticsOn", "_CAUSTICS", false),
            ("_IntersectionFoamOn", "_INTERSECTION_FOAM", false),
            ("_DisableDepthTexture", "_DISABLE_DEPTH_TEX", false),
            ("_LightingOn", "_UNLIT", true),
            ("_ReceiveShadows", "_RECEIVE_SHADOWS_OFF", true),
            ("_SpecularReflectionsOn", "_SPECULARHIGHLIGHTS_OFF", true),
            ("_EnvironmentReflectionsOn", "_ENVIRONMENTREFLECTIONS_OFF", true),
        };

        /// <summary>
        /// SW3 turns features on and off with shader keywords, which its material inspector sets from
        /// the switches. Outside that inspector they're set here, the same way, after every switch.
        /// </summary>
        private void SyncKeywords()
        {
            var m = Mat;
            foreach (var (prop, keyword, inverted) in Keywords)
                if (m.HasProperty(prop)) SetKeyword(m, keyword, (m.GetFloat(prop) > 0.5f) != inverted);
            if (m.HasProperty("_ShadingMode")) SetKeyword(m, "_ADVANCED_SHADING", Mathf.Approximately(m.GetFloat("_ShadingMode"), 1f));
            bool foam = m.HasProperty("_FoamOn") && m.GetFloat("_FoamOn") > 0.5f;
            SetKeyword(m, "_SURFACE_FOAM_SINGLE", foam);
            SetKeyword(m, "_SURFACE_FOAM_DUAL", foam && m.HasProperty("_FoamDistanceOn") && m.GetFloat("_FoamDistanceOn") > 0.5f);
        }

        private static void SetKeyword(Material m, string keyword, bool on)
        {
            if (on) m.EnableKeyword(keyword);
            else m.DisableKeyword(keyword);
        }

        private bool On(string prop) => Mat.HasProperty(prop) && Mat.GetFloat(prop) > 0.5f;

        private void SetFloat(string prop, float v)
        {
            if (Mat.HasProperty(prop)) Mat.SetFloat(prop, v);
        }

        private static GameObject RowOf(Component control) => control.transform.parent.gameObject;

        /// <summary>A slider for one number on the water material.</summary>
        private GameObject MatSlider(Transform parent, string prop, string label, float min, float max, string tip, string format = "0.##", bool whole = false)
        {
            int id = Shader.PropertyToID(prop);
            float Get() => Mat.HasProperty(id) ? Mat.GetFloat(id) : min;
            var row = DesignerUI.SliderRow(parent, label, min, max, Get(), v => { if (Mat.HasProperty(id)) Mat.SetFloat(id, v); }, format, whole);
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(Get()); });
            return row.Root.gameObject;
        }

        /// <summary>A pattern size: both tiling numbers of a texture property set together.</summary>
        private GameObject MatTiling(Transform parent, string prop, string label, float min, float max, string tip)
        {
            int id = Shader.PropertyToID(prop);
            float Get() => Mat.HasProperty(id) ? Mat.GetVector(id).x : min;
            var row = DesignerUI.SliderRow(parent, label, min, max, Get(), v =>
            {
                if (!Mat.HasProperty(id)) return;
                var t = Mat.GetVector(id);
                Mat.SetVector(id, new Vector4(v, v, t.z, t.w));
            });
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(Get()); });
            return row.Root.gameObject;
        }

        /// <summary>Two sliders for the first two numbers of a vector property (start / end).</summary>
        private (GameObject, GameObject) MatPair(Transform parent, string prop, string labelX, string labelY, float min, float max, string tipX, string tipY)
        {
            int id = Shader.PropertyToID(prop);
            Vector4 Get() => Mat.HasProperty(id) ? Mat.GetVector(id) : Vector4.zero;
            void Set(int axis, float v)
            {
                if (!Mat.HasProperty(id)) return;
                var t = Mat.GetVector(id);
                t[axis] = v;
                Mat.SetVector(id, t);
            }
            var x = DesignerUI.SliderRow(parent, labelX, min, max, Get().x, v => Set(0, v), "0.#");
            var y = DesignerUI.SliderRow(parent, labelY, min, max, Get().y, v => Set(1, v), "0.#");
            Tooltip.Add(x.Root.gameObject, x.Label, tipX);
            Tooltip.Add(y.Root.gameObject, y.Label, tipY);
            OnRefresh(all =>
            {
                if (!all) return;
                x.SetWithoutNotify(Get().x);
                y.SetWithoutNotify(Get().y);
            });
            return (x.Root.gameObject, y.Root.gameObject);
        }

        private static readonly int DirectionId = Shader.PropertyToID("_Direction");

        /// <summary>
        /// SW3's _Direction (x, y) as a compass angle. Its length is the drift speed (most SW3 materials
        /// use (1, 1), length 1.41), so turning it keeps the length and only the angle changes.
        /// </summary>
        private GameObject DriftAngle(Transform parent, string label, string tip)
        {
            float Get()
            {
                if (!Mat.HasProperty(DirectionId)) return 0f;
                var v = Mat.GetVector(DirectionId);
                return Mathf.Repeat(Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg, 360f);
            }
            var row = DesignerUI.SliderRow(parent, label, 0f, 360f, Get(), deg =>
            {
                if (!Mat.HasProperty(DirectionId)) return;
                var v = Mat.GetVector(DirectionId);
                float length = new Vector2(v.x, v.y).magnitude;
                if (length < 0.001f) length = 1f;
                float a = deg * Mathf.Deg2Rad;
                Mat.SetVector(DirectionId, new Vector4(Mathf.Sin(a) * length, Mathf.Cos(a) * length, v.z, v.w));
            }, "0");
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(Get()); });
            return row.Root.gameObject;
        }

        /// <summary>River mode: _Direction runs along the mesh's UVs, so only down- or upstream makes sense.</summary>
        private GameObject RiverFlowRow(Transform parent)
        {
            int Get() => Mat.HasProperty(DirectionId) && Mat.GetVector(DirectionId).y > 0f ? 1 : 0;
            var row = DesignerUI.ChoiceRow(parent, "River flows", new List<string> { "Downstream", "Upstream" }, Get(), i =>
            {
                if (!Mat.HasProperty(DirectionId)) return;
                var v = Mat.GetVector(DirectionId);
                float length = new Vector2(v.x, v.y).magnitude;
                if (length < 0.001f) length = 1f;
                Mat.SetVector(DirectionId, new Vector4(0f, i == 1 ? length : -length, v.z, v.w));
            });
            Tip(row.Button, "Which way the water runs along the river mesh. Downstream follows the way the mesh was laid out " +
                            "(SW3's river materials use it). Upstream = reversed, if your river mesh runs the other way.");
            OnRefresh(all => { if (all) row.Set(Get()); });
            return RowOf(row.Button);
        }

        private GameObject MatColor(Transform parent, string prop, string label, bool hdr, string tip)
        {
            int id = Shader.PropertyToID(prop);
            Color Get() => Mat.HasProperty(id) ? Mat.GetColor(id) : Color.white;
            var row = DesignerUI.ColorRow(parent, label, Get(), hdr, v => { if (Mat.HasProperty(id)) Mat.SetColor(id, v); });
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(Get()); });
            return row.Root.gameObject;
        }

        /// <summary>An on/off switch on the material; keyword-backed features are switched too.</summary>
        private GameObject MatToggle(Transform parent, string prop, string label, string tip)
        {
            var toggle = DesignerUI.ToggleRow(parent, label, On(prop), v =>
            {
                SetFloat(prop, v ? 1f : 0f);
                SyncKeywords();
            });
            Tip(toggle, tip);
            OnRefresh(all => { if (all) toggle.SetIsOnWithoutNotify(On(prop)); });
            return RowOf(toggle);
        }

        /// <summary>A choice stored as a number on the material (0, 1, 2...).</summary>
        private GameObject MatChoice(Transform parent, string prop, string label, List<string> options, string tip)
        {
            int Get() => Mat.HasProperty(prop) ? Mathf.Clamp(Mathf.RoundToInt(Mat.GetFloat(prop)), 0, options.Count - 1) : 0;
            var row = DesignerUI.ChoiceRow(parent, label, options, Get(), i =>
            {
                SetFloat(prop, i);
                SyncKeywords();
            });
            Tip(row.Button, tip);
            OnRefresh(all => { if (all) row.Set(Get()); });
            return RowOf(row.Button);
        }

        /// <summary>A slider for a value on the environment itself (not the material).</summary>
        private GameObject EnvSlider(Transform parent, string label, float min, float max, Func<float> get, Action<float> set, string tip, string format = "0.##")
        {
            var row = DesignerUI.SliderRow(parent, label, min, max, get(), v => set(v), format);
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(get()); });
            return row.Root.gameObject;
        }

        private GameObject EnvToggle(Transform parent, string label, Func<bool> get, Action<bool> set, string tip)
        {
            var toggle = DesignerUI.ToggleRow(parent, label, get(), v => set(v));
            Tip(toggle, tip);
            OnRefresh(all => { if (all) toggle.SetIsOnWithoutNotify(get()); });
            return RowOf(toggle);
        }

        private GameObject EnvColor(Transform parent, string label, Func<Color> get, Action<Color> set, string tip)
        {
            var row = DesignerUI.ColorRow(parent, label, get(), false, v => set(v));
            Tooltip.Add(row.Root.gameObject, row.Label, tip);
            OnRefresh(all => { if (all) row.SetWithoutNotify(get()); });
            return row.Root.gameObject;
        }

        /// <summary>Greys out a row (with the reason on hover) while a switch it depends on is off.</summary>
        private void Needs(GameObject row, Func<bool> on, string why)
        {
            OnRefresh(_ => SetRowEnabled(row, on(), "<b>" + why + "</b>"));
        }

        /// <summary>Like Needs, for a row with several conditions: the first one that fails gives the reason.</summary>
        private void Needs(GameObject row, params (Func<bool> on, string why)[] rules)
        {
            OnRefresh(_ =>
            {
                foreach (var (on, why) in rules)
                    if (!on()) { SetRowEnabled(row, false, "<b>" + why + "</b>"); return; }
                SetRowEnabled(row, true, null);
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

        /// <summary>Hover help for a row built by the kit that only hands back its control (choice, toggle).</summary>
        private static void Tip(Component control, string tip)
        {
            if (control == null || string.IsNullOrEmpty(tip)) return;
            var row = control.transform.parent;
            var label = row.childCount > 0 ? row.GetChild(0).GetComponent<TextMeshProUGUI>() : null;
            Tooltip.Add(row.gameObject, label, tip);
        }

        #endregion
    }
}
