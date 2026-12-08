using System.Collections;
using GAToolkit.Examples.CozyDesignerV2;
using GAToolkit.Examples.DesignerKit;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using WaterDesigner = GAToolkit.Examples.StylizedWater3DesignerV2.StylizedWater3DesignerV2;

namespace GAToolkit.Examples.ComboDesignerV2
{
    /// <summary>
    /// Weather + water designer: the V2 weather designer and the V2 water designer in one screen,
    /// saved together as a pair. Rain ripples follow the weather's rain if the water's Follow the rain is on.
    ///
    /// Top row: New / Save / Save As for the pair and each part's saved state.
    /// Second row: the weather tabs. Third row: the water tabs. The water designer flies the camera.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Weather + Water Designer V2")]
    [DefaultExecutionOrder(90)] // before both designers build (100)
    public class ComboDesignerV2 : MonoBehaviour
    {
        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private WeatherWaterDriver driver;

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private CozyWeatherDesignerV2 weatherDesigner;

        [SerializeField, Tooltip("Leave empty to find it in the scene.")]
        private WaterDesigner waterDesigner;

        [SerializeField, Tooltip("Where Save puts new pairs and their weather and water.")]
        private string saveFolder = "Assets/Weather Water Designer/Environments";

        private const float WeatherRowY = 54f;
        private const float WaterRowY = 98f;
        private const float WindowsTop = 144f;

        private Canvas canvas;
        private TMP_InputField saveAsField;
        private TextMeshProUGUI statusLabel, partsLabel;
        private string weatherBaseline, waterBaseline;
        private bool baselineTaken;
        private float partsTime;

        #region Life cycle

        void Awake()
        {
            if (driver == null) driver = FindAnyObjectByType<WeatherWaterDriver>();
            if (weatherDesigner == null) weatherDesigner = FindAnyObjectByType<CozyWeatherDesignerV2>();
            if (waterDesigner == null) waterDesigner = FindAnyObjectByType<WaterDesigner>();
            if (driver == null || weatherDesigner == null || waterDesigner == null)
            {
                Debug.LogError("[Weather + Water Designer V2] Needs a Weather Water Driver, the Weather Designer V2 and the Water Designer V2 in the scene.", this);
                enabled = false;
                return;
            }

            DesignerUI.EnsureEventSystem();
            canvas = DesignerUI.CreateCanvas("Weather + Water Designer V2 UI", transform);
            ColorPicker.Canvas = canvas.transform;
            Tooltip.Canvas = canvas.transform;
            // Both designers build into this canvas, under the pair's toolbar, and report here.
            weatherDesigner.Host(canvas, WeatherRowY, Status, WindowsTop);
            waterDesigner.Host(canvas, WaterRowY, Status, WindowsTop);
        }

        IEnumerator Start()
        {
            if (!enabled) yield break;
            BuildToolbar();
            // The designers finish setting up their working copies in their first frames: compare from then on.
            yield return null;
            yield return null;
            TakeBaseline();
        }

        void Update()
        {
            if (canvas == null) return;
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.hKey.wasPressedThisFrame && !InputFocused())
                canvas.enabled = !canvas.enabled;

            if (Time.unscaledTime >= partsTime)
            {
                partsTime = Time.unscaledTime + 0.5f;
                UpdateParts();
            }
        }

        private static bool InputFocused()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.TryGetComponent<TMP_InputField>(out var field) && field.isFocused;
        }

        private void Status(string text)
        {
            if (statusLabel != null) statusLabel.text = text;
        }

        #endregion

        #region Saving

        private void TakeBaseline()
        {
            weatherBaseline = WeatherWaterSaving.Fingerprint(driver.Weather.Working);
            waterBaseline = WeatherWaterSaving.Fingerprint(driver.Water.Working);
            baselineTaken = true;
            UpdateParts();
        }

        private WeatherWaterSaving.Changes CurrentChanges()
        {
            if (!baselineTaken) return default;
            return new WeatherWaterSaving.Changes
            {
                weather = WeatherWaterSaving.Fingerprint(driver.Weather.Working) != weatherBaseline,
                water = WeatherWaterSaving.Fingerprint(driver.Water.Working) != waterBaseline,
            };
        }

        private void Save(string newName)
        {
            Status(WeatherWaterSaving.Save(driver, saveFolder, newName, CurrentChanges()));
            TakeBaseline();
        }

        private void StartNew()
        {
            driver.Weather.StartNew();
            driver.Water.StartNew();
            driver.StartNew();
            WeatherWaterSaving.MarkNew();
            weatherDesigner.RefreshEverything();
            waterDesigner.RefreshEverything();
            TakeBaseline();
            Status("New weather + water (not saved yet). Type a name and Save As to keep it.");
        }

        /// <summary>Each part: not saved yet, saved, or changed since it was saved.</summary>
        private void UpdateParts()
        {
            if (partsLabel == null || !baselineTaken) return;
            var c = CurrentChanges();
            string pairName = driver.Source != null ? driver.Source.name : "Not saved yet";
            partsLabel.text = $"<b>{pairName}</b>    " +
                              $"Weather: {State(driver.Weather.Source != null, c.weather)}    " +
                              $"Water: {State(driver.Water.Source != null, c.water)}";
        }

        private static string State(bool hasAsset, bool changed)
        {
            if (!hasAsset) return "<color=#E0B050>not saved</color>";
            return changed ? "<color=#E0B050>changed</color>" : "<color=#7CC47C>saved</color>";
        }

        #endregion

        #region Toolbar

        private void BuildToolbar()
        {
            var bar = DesignerUI.NewRect("Toolbar", canvas.transform);
            bar.anchorMin = bar.anchorMax = new Vector2(0f, 1f);
            bar.pivot = new Vector2(0f, 1f);
            bar.anchoredPosition = new Vector2(10f, -10f);
            bar.sizeDelta = new Vector2(1900f, 36f);
            DesignerUI.AddImage(bar.gameObject, DesignerUI.Style.TitleBar);
            var row = DesignerUI.Row(bar, "Buttons", 4f);
            DesignerUI.Stretch(row, 4f, 4f, 4f, 4f);

            DesignerUI.Label(row, "Pair", 80f, DesignerUI.Style.TextDim);
            var newButton = DesignerUI.Button(row, "New", () => ConfirmDialog.Show(canvas.transform, "Start a new weather + water?",
                "Any changes you haven't saved (weather and water) will be lost. Your saved environments won't be changed.\n\n" +
                "When Play stops, this scene will start new each time until you save one.",
                "Start new", StartNew), 80f);
            Tooltip.Add(newButton.gameObject, null, "Start new weather and water, as if the scene had none saved. Asks first.");

            var save = DesignerUI.Button(row, "Save", () => Save(null), 80f, DesignerUI.Style.AccentDim);
            Tooltip.Add(save.gameObject, null, "Saves the parts that changed (weather, water) into the current pair. " +
                "A pair that isn't saved yet needs a name: use Save As.");
            saveAsField = DesignerUI.InputField(row, "", "New name...", null, null, 180f);
            var saveAs = DesignerUI.Button(row, "Save As", () =>
            {
                if (string.IsNullOrWhiteSpace(saveAsField.text)) { Status("Type a name for Save As."); return; }
                Save(saveAsField.text);
            }, 80f);
            Tooltip.Add(saveAs.gameObject, null, "Saves all three as new assets: \"Name\" (the pair), \"Name Weather\" and \"Name Water\". " +
                "The weather and water can also be used on their own in their own designers.");

            DesignerUI.Label(row, "", 10f);
            partsLabel = DesignerUI.Text(row, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.Text);
            partsLabel.richText = true;
            DesignerUI.Layout(partsLabel, preferredWidth: 420f);
            Tooltip.Add(partsLabel.gameObject, null, "Saved = as in its asset. Changed = edited since the last save (Save writes it). " +
                "Not saved = no asset yet. The time of day isn't counted as a change.");

            statusLabel = DesignerUI.Text(row, driver.Source != null ? "Editing " + driver.Source.name : "Editing the scene's weather and water (not saved yet)",
                DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            DesignerUI.Layout(statusLabel, flexibleWidth: 1f);

            DesignerUI.Label(row, "", 10f);
            DesignerUI.Label(row, "H: hide UI    Right mouse: look", 230f, DesignerUI.Style.TextDim);
        }

        #endregion
    }
}
