using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace GAToolkit.Examples.DesignerKit
{
    /// <summary>
    /// A small uGUI kit for the G&A designers (weather, water), built entirely from code: floating windows and
    /// the rows that go in them (sliders, toggles, choices, colours, text fields, foldouts).
    ///
    /// Every colour, size and font setting lives in the Style block below, so the look can be
    /// changed in one place while we are still working out how each control should feel.
    /// </summary>
    public static class DesignerUI
    {
        #region Style

        public static class Style
        {
            public static Color WindowBackground = new Color(0.10f, 0.11f, 0.13f, 0.95f);
            public static Color TitleBar = new Color(0.16f, 0.17f, 0.20f, 1f);
            public static Color Section = new Color(0.14f, 0.15f, 0.18f, 1f);
            public static Color Field = new Color(0.20f, 0.21f, 0.25f, 1f);
            public static Color FieldHover = new Color(0.26f, 0.28f, 0.33f, 1f);
            public static Color Accent = new Color(0.30f, 0.58f, 0.98f, 1f);
            public static Color AccentDim = new Color(0.22f, 0.36f, 0.58f, 1f);
            public static Color Warning = new Color(0.95f, 0.70f, 0.25f, 1f);
            public static Color Text = new Color(0.90f, 0.91f, 0.93f, 1f);
            public static Color TextDim = new Color(0.60f, 0.62f, 0.66f, 1f);

            public static float FontSize = 14f;
            public static float SmallFontSize = 12f;
            /// <summary>Notes and captions: body size, told apart by their dim colour.</summary>
            public static float NoteFontSize = 14f;
            public static float TitleFontSize = 15f;
            public static float RowHeight = 26f;
            public static float LabelWidth = 150f;
            public static float ValueWidth = 56f;
        }

        #endregion

        #region Canvas

        /// <summary>Creates a screen-space canvas that scales with resolution.</summary>
        public static Canvas CreateCanvas(string name, Transform parent, int sortingOrder = 100)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            return canvas;
        }

        /// <summary>uGUI needs an EventSystem; adds one (Input System module) if the scene has none.</summary>
        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || UnityEngine.Object.FindAnyObjectByType<EventSystem>() != null)
                return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        /// <summary>True while the pointer is over any UI (so camera controls can ignore it).</summary>
        public static bool PointerOverUI => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        #endregion

        #region Primitives

        public static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rect, float left = 0f, float right = 0f, float top = 0f, float bottom = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        public static Image AddImage(GameObject go, Color color, bool raycast = true)
        {
            if (!go.TryGetComponent<Image>(out var image)) image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        public static TextMeshProUGUI Text(Transform parent, string text, float size = -1f, Color? color = null,
            TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var rect = NewRect("Text", parent);
            var tmp = rect.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size > 0f ? size : Style.FontSize;
            tmp.color = color ?? Style.Text;
            tmp.alignment = align;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static LayoutElement Layout(Component c, float preferredWidth = -1f, float flexibleWidth = -1f,
            float preferredHeight = -1f, float minHeight = -1f)
        {
            if (!c.TryGetComponent<LayoutElement>(out var le)) le = c.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = preferredWidth;
            le.flexibleWidth = flexibleWidth;
            le.preferredHeight = preferredHeight;
            le.minHeight = minHeight;
            if (preferredWidth >= 0f) le.minWidth = preferredWidth;
            return le;
        }

        /// <summary>A vertical stack whose height follows its children.</summary>
        public static RectTransform Column(Transform parent, string name = "Column", float spacing = 4f, RectOffset padding = null)
        {
            var rect = NewRect(name, parent);
            var vlg = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = padding ?? new RectOffset(0, 0, 0, 0);
            vlg.childControlWidth = vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            return rect;
        }

        /// <summary>A horizontal row of controls.</summary>
        public static RectTransform Row(Transform parent, string name = "Row", float spacing = 6f, float height = -1f)
        {
            var rect = NewRect(name, parent);
            var hlg = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            Layout(rect, minHeight: height > 0f ? height : Style.RowHeight, preferredHeight: height > 0f ? height : Style.RowHeight);
            return rect;
        }

        public static TextMeshProUGUI Label(Transform row, string text, float width = -1f, Color? color = null)
        {
            var t = Text(row, text, color: color);
            Layout(t, preferredWidth: width >= 0f ? width : Style.LabelWidth, flexibleWidth: width >= 0f ? 0f : 0f);
            return t;
        }

        #endregion

        #region Controls

        public static Button Button(Transform parent, string text, Action onClick, float width = -1f, Color? color = null)
        {
            var rect = NewRect("Button: " + text, parent);
            var image = AddImage(rect.gameObject, color ?? Style.Field);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.colorMultiplier = 1.4f;
            button.colors = colors;
            var label = Text(rect, text, align: TextAlignmentOptions.Center);
            Stretch(label.rectTransform, 6f, 6f);
            if (onClick != null) button.onClick.AddListener(() => onClick());
            Layout(rect, preferredWidth: width, flexibleWidth: width >= 0f ? 0f : 1f, minHeight: Style.RowHeight);
            return button;
        }

        public static void SetButtonText(Button button, string text)
        {
            var t = button.GetComponentInChildren<TextMeshProUGUI>();
            if (t != null) t.text = text;
        }

        public static void SetButtonColor(Button button, Color color)
        {
            if (button.targetGraphic != null) button.targetGraphic.color = color;
        }

        public static Toggle Toggle(Transform parent, bool value, Action<bool> onChange)
        {
            var rect = NewRect("Toggle", parent);
            Layout(rect, preferredWidth: 20f, flexibleWidth: 0f);
            var toggle = rect.gameObject.AddComponent<Toggle>();

            // A light outline so the box stands out on the dark window, with a bright tick-square when on.
            var box = NewRect("Box", rect);
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
            box.sizeDelta = new Vector2(18f, 18f);
            var boxImage = AddImage(box.gameObject, Style.TextDim);
            var inner = NewRect("Inner", box);
            Stretch(inner, 2f, 2f, 2f, 2f);
            AddImage(inner.gameObject, Style.WindowBackground, false);

            var check = NewRect("Check", box);
            Stretch(check, 4f, 4f, 4f, 4f);
            var checkImage = AddImage(check.gameObject, Style.Accent, false);

            toggle.targetGraphic = boxImage;
            toggle.graphic = checkImage;
            toggle.SetIsOnWithoutNotify(value);
            if (onChange != null) toggle.onValueChanged.AddListener(v => onChange(v));
            return toggle;
        }

        /// <summary>Label + toggle.</summary>
        public static Toggle ToggleRow(Transform parent, string label, bool value, Action<bool> onChange)
        {
            var row = Row(parent, label);
            Label(row, label);
            var t = Toggle(row, value, onChange);
            var spacer = NewRect("Spacer", row);
            Layout(spacer, flexibleWidth: 1f);
            return t;
        }

        public static TMP_InputField InputField(Transform parent, string value, string placeholder, Action<string> onChange,
            Action<string> onEndEdit = null, float width = -1f, TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard)
        {
            var rect = NewRect("Input", parent);
            var bg = AddImage(rect.gameObject, Style.Field);
            Layout(rect, preferredWidth: width, flexibleWidth: width >= 0f ? 0f : 1f);

            var area = NewRect("Text Area", rect);
            Stretch(area, 6f, 6f, 2f, 2f);
            area.gameObject.AddComponent<RectMask2D>();

            var ph = Text(area, placeholder, color: Style.TextDim);
            Stretch(ph.rectTransform);
            ph.fontStyle = FontStyles.Italic;
            var txt = Text(area, "");
            Stretch(txt.rectTransform);

            var input = rect.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area;
            input.textComponent = txt;
            input.placeholder = ph;
            input.targetGraphic = bg;
            input.contentType = contentType;
            input.lineType = TMP_InputField.LineType.SingleLine;
            // Unity's default caret is dark grey, which vanishes on the dark field: make it bright and thicker.
            input.customCaretColor = true;
            input.caretColor = Style.Accent;
            input.caretWidth = 2;
            input.caretBlinkRate = 0.85f;
            input.selectionColor = new Color(Style.Accent.r, Style.Accent.g, Style.Accent.b, 0.45f);
            // The field makes its caret when it's switched on, and only if its text is hooked up by then.
            // AddComponent switched it on before that, so switch it off and on again to get the caret made.
            input.enabled = false;
            input.enabled = true;
            rect.gameObject.AddComponent<TextPointer>();
            input.SetTextWithoutNotify(value ?? "");
            if (onChange != null) input.onValueChanged.AddListener(v => onChange(v));
            if (onEndEdit != null) input.onEndEdit.AddListener(v => onEndEdit(v));
            return input;
        }

        /// <summary>
        /// Adds a scroll bar down the right edge of a scroll view. It only shows when the content is
        /// taller than the view, and the view narrows to make room for it.
        /// </summary>
        /// <param name="bottomGap">Space left under the bar, e.g. for a window's resize corner.</param>
        public static Scrollbar AddVerticalScrollbar(ScrollRect scroll, float bottomGap = 0f)
        {
            const float width = 10f;
            var rect = NewRect("Scrollbar", scroll.transform);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.offsetMin = new Vector2(-width - 2f, bottomGap);
            rect.offsetMax = new Vector2(-2f, -2f);
            AddImage(rect.gameObject, Style.Section);

            var area = NewRect("Sliding Area", rect);
            Stretch(area, 1f, 1f, 1f, 1f);
            var handle = NewRect("Handle", area);
            handle.offsetMin = handle.offsetMax = Vector2.zero;
            var handleImage = AddImage(handle.gameObject, Style.FieldHover);

            var bar = rect.gameObject.AddComponent<Scrollbar>();
            bar.handleRect = handle;
            bar.targetGraphic = handleImage;
            bar.direction = Scrollbar.Direction.BottomToTop;
            var colors = bar.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.35f, 1.35f, 1.35f, 1f);
            colors.pressedColor = new Color(1.6f, 1.6f, 1.6f, 1f);
            colors.colorMultiplier = 1.5f;
            bar.colors = colors;

            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            scroll.verticalScrollbarSpacing = 2f;
            return bar;
        }

        public static Slider Slider(Transform parent, float min, float max, float value, Action<float> onChange, bool wholeNumbers = false)
        {
            var rect = NewRect("Slider", parent);
            Layout(rect, flexibleWidth: 1f);
            var slider = rect.gameObject.AddComponent<Slider>();

            var bg = NewRect("Background", rect);
            bg.anchorMin = new Vector2(0f, 0.5f);
            bg.anchorMax = new Vector2(1f, 0.5f);
            bg.sizeDelta = new Vector2(0f, 6f);
            AddImage(bg.gameObject, Style.Field);

            var fillArea = NewRect("Fill Area", rect);
            fillArea.anchorMin = new Vector2(0f, 0.5f);
            fillArea.anchorMax = new Vector2(1f, 0.5f);
            fillArea.sizeDelta = new Vector2(-12f, 6f);
            var fill = NewRect("Fill", fillArea);
            fill.sizeDelta = new Vector2(12f, 0f);
            AddImage(fill.gameObject, Style.AccentDim, false);

            var handleArea = NewRect("Handle Slide Area", rect);
            Stretch(handleArea, 6f, 6f);
            var handle = NewRect("Handle", handleArea);
            handle.sizeDelta = new Vector2(12f, 0f);
            var handleImage = AddImage(handle.gameObject, Style.Accent);

            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImage;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = wholeNumbers;
            slider.SetValueWithoutNotify(value);
            if (onChange != null) slider.onValueChanged.AddListener(v => onChange(v));
            return slider;
        }

        /// <summary>Label + slider + typed value box, kept in sync.</summary>
        public static SliderRow SliderRow(Transform parent, string label, float min, float max, float value, Action<float> onChange,
            string format = "0.##", bool wholeNumbers = false)
        {
            var row = Row(parent, label);
            var result = new SliderRow { Root = row, Format = format };
            result.Label = Label(row, label);
            result.Slider = Slider(row, min, max, value, v =>
            {
                result.Field.SetTextWithoutNotify(v.ToString(format));
                onChange?.Invoke(v);
            }, wholeNumbers);
            result.Field = InputField(row, value.ToString(format), "", null, v =>
            {
                if (!float.TryParse(v, out float f)) { result.Field.SetTextWithoutNotify(result.Slider.value.ToString(format)); return; }
                // Typed values may go past the slider's range on purpose.
                if (f > result.Slider.maxValue) result.Slider.maxValue = f;
                if (f < result.Slider.minValue) result.Slider.minValue = f;
                result.Slider.SetValueWithoutNotify(f);
                onChange?.Invoke(f);
            }, Style.ValueWidth, TMP_InputField.ContentType.DecimalNumber);
            return result;
        }

        /// <summary>Label + typed number (for values with no natural range).</summary>
        public static TMP_InputField NumberRow(Transform parent, string label, float value, Action<float> onChange)
        {
            var row = Row(parent, label);
            Label(row, label);
            TMP_InputField field = null;
            field = InputField(row, value.ToString("0.###"), "", null, v =>
            {
                if (float.TryParse(v, out float f)) onChange?.Invoke(f);
                else field.SetTextWithoutNotify(value.ToString("0.###"));
            }, contentType: TMP_InputField.ContentType.DecimalNumber);
            return field;
        }

        /// <summary>Label + a button showing the current choice; clicking opens a menu of options.</summary>
        public static ChoiceRow ChoiceRow(Transform parent, string label, IList<string> options, int index, Action<int> onChange)
        {
            var row = Row(parent, label);
            var result = new ChoiceRow { Options = new List<string>(options), Index = index };
            Label(row, label);
            result.Button = Button(row, result.Current, null);
            result.Button.onClick.AddListener(() =>
                PopupMenu.Show(result.Button.GetComponent<RectTransform>(), result.Options, result.Index, i =>
                {
                    result.Set(i);
                    onChange?.Invoke(i);
                }));
            return result;
        }

        public static ChoiceRow EnumRow<T>(Transform parent, string label, T value, Action<T> onChange) where T : struct, Enum
        {
            var values = (T[])Enum.GetValues(typeof(T));
            var names = new List<string>();
            int index = 0;
            for (int i = 0; i < values.Length; i++)
            {
                names.Add(Nicify(values[i].ToString()));
                if (values[i].Equals(value)) index = i;
            }
            return ChoiceRow(parent, label, names, index, i => onChange(values[i]));
        }

        /// <summary>Label + colour swatch; clicking opens the colour picker.</summary>
        public static ColorRow ColorRow(Transform parent, string label, Color value, bool hdr, Action<Color> onChange)
        {
            var row = Row(parent, label);
            var result = new ColorRow { Root = row, Hdr = hdr };
            result.Label = Label(row, label);
            result.Swatch = ColorSwatch(row, value, () => ColorPicker.Open(label, result.Value, hdr, c =>
            {
                result.SetWithoutNotify(c);
                onChange?.Invoke(c);
            }));
            result.SetWithoutNotify(value);
            return result;
        }

        public static Button ColorSwatch(Transform parent, Color value, Action onClick)
        {
            var rect = NewRect("Swatch", parent);
            AddImage(rect.gameObject, Style.Field);
            Layout(rect, flexibleWidth: 1f);
            var inner = NewRect("Color", rect);
            Stretch(inner, 3f, 3f, 3f, 3f);
            var img = AddImage(inner.gameObject, value);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            button.transition = Selectable.Transition.None;
            if (onClick != null) button.onClick.AddListener(() => onClick());
            return button;
        }

        public static TextMeshProUGUI Header(Transform parent, string text)
        {
            var row = Row(parent, "Header: " + text, height: 24f);
            var t = Text(row, text.ToUpperInvariant(), Style.SmallFontSize, Style.TextDim);
            t.fontStyle = FontStyles.Bold;
            Layout(t, flexibleWidth: 1f);
            return t;
        }

        public static TextMeshProUGUI Note(Transform parent, string text, Color? color = null)
        {
            var t = Text(parent, text, Style.NoteFontSize, color ?? Style.TextDim);
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }

        /// <summary>A collapsible section. Returns the body to put rows in.</summary>
        public static Foldout Foldout(Transform parent, string title, bool expanded)
        {
            var root = Column(parent, "Foldout: " + title, 2f);
            var result = new Foldout { Root = root };

            var header = NewRect("Header", root);
            AddImage(header.gameObject, Style.Section);
            Layout(header, minHeight: Style.RowHeight, preferredHeight: Style.RowHeight);
            var button = header.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            result.Title = Text(header, "", Style.FontSize);
            Stretch(result.Title.rectTransform, 8f, 8f);
            result.Title.fontStyle = FontStyles.Bold;

            result.Body = Column(root, "Body", 4f, new RectOffset(10, 0, 2, 6));
            result.TitleText = title;
            result.SetExpanded(expanded);
            button.onClick.AddListener(() => result.SetExpanded(!result.Expanded));
            return result;
        }

        #endregion

        #region Helpers

        /// <summary>"cloudHighlightColor" -> "Cloud Highlight Color".</summary>
        public static string Nicify(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var sb = new System.Text.StringBuilder(name.Length + 8);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == '_') { sb.Append(' '); continue; }
                bool boundary = i > 0 && (char.IsUpper(c) && !char.IsUpper(name[i - 1]) ||
                                          char.IsDigit(c) && !char.IsDigit(name[i - 1]));
                if (boundary) sb.Append(' ');
                sb.Append(i == 0 ? char.ToUpperInvariant(c) : c);
            }
            return sb.ToString();
        }

        public static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }

        #endregion
    }

    #region Row handles

    public class SliderRow
    {
        public RectTransform Root;
        public TextMeshProUGUI Label;
        public Slider Slider;
        public TMP_InputField Field;
        public string Format;

        public void SetWithoutNotify(float v)
        {
            if (v > Slider.maxValue) Slider.maxValue = v;
            if (v < Slider.minValue) Slider.minValue = v;
            Slider.SetValueWithoutNotify(v);
            if (!Field.isFocused) Field.SetTextWithoutNotify(v.ToString(Format));
        }

        public void SetInteractable(bool on)
        {
            Slider.interactable = on;
            Field.interactable = on;
        }
    }

    public class ChoiceRow
    {
        public Button Button;
        public List<string> Options;
        public int Index;
        public string Current => Index >= 0 && Index < Options.Count ? Options[Index] : "-";

        public void Set(int index)
        {
            Index = index;
            DesignerUI.SetButtonText(Button, Current);
        }
    }

    public class ColorRow
    {
        public RectTransform Root;
        public TextMeshProUGUI Label;
        public Button Swatch;
        public bool Hdr;
        public Color Value;

        public void SetWithoutNotify(Color c)
        {
            Value = c;
            // Show HDR colours at display brightness so very bright values still read correctly.
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            Color shown = max > 1f ? new Color(c.r / max, c.g / max, c.b / max, 1f) : new Color(c.r, c.g, c.b, 1f);
            Swatch.targetGraphic.color = shown;
        }

        public void SetInteractable(bool on)
        {
            Swatch.interactable = on;
            Swatch.targetGraphic.canvasRenderer.SetAlpha(on ? 1f : 0.5f);
        }
    }

    public class Foldout
    {
        public RectTransform Root;
        public RectTransform Body;
        public TextMeshProUGUI Title;
        public string TitleText;
        public bool Expanded;

        public void SetExpanded(bool expanded)
        {
            Expanded = expanded;
            Body.gameObject.SetActive(expanded);
            Title.text = (expanded ? "-  " : "+  ") + TitleText;
        }

        public void SetTitle(string title)
        {
            TitleText = title;
            Title.text = (Expanded ? "-  " : "+  ") + TitleText;
        }
    }

    #endregion

    #region Window

    /// <summary>
    /// A floating window: title bar to drag it, a close button, scrolling content, and a corner
    /// handle to resize it. Clicking anywhere on it brings it to the front.
    /// </summary>
    public class DesignerWindow : MonoBehaviour, IPointerDownHandler
    {
        public RectTransform Rect { get; private set; }
        public RectTransform Content { get; private set; }
        public TextMeshProUGUI TitleLabel { get; private set; }
        public event Action<bool> VisibilityChanged;

        public static DesignerWindow Create(Transform canvas, string title, Vector2 topLeft, Vector2 size, bool scroll = true, bool closable = true)
        {
            var rect = DesignerUI.NewRect("Window: " + title, canvas);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(topLeft.x, -topLeft.y);
            rect.sizeDelta = size;
            DesignerUI.AddImage(rect.gameObject, DesignerUI.Style.WindowBackground);

            var window = rect.gameObject.AddComponent<DesignerWindow>();
            window.Rect = rect;

            // Title bar
            var bar = DesignerUI.NewRect("Title Bar", rect);
            bar.anchorMin = new Vector2(0f, 1f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.sizeDelta = new Vector2(0f, 30f);
            DesignerUI.AddImage(bar.gameObject, DesignerUI.Style.TitleBar);
            bar.gameObject.AddComponent<WindowDragHandle>().Target = rect;

            window.TitleLabel = DesignerUI.Text(bar, title, DesignerUI.Style.TitleFontSize);
            window.TitleLabel.fontStyle = FontStyles.Bold;
            DesignerUI.Stretch(window.TitleLabel.rectTransform, 10f, 36f);

            if (closable)
            {
                var close = DesignerUI.Button(bar, "x", () => window.SetVisible(false), 26f, DesignerUI.Style.TitleBar);
                var cr = (RectTransform)close.transform;
                Destroy(close.GetComponent<LayoutElement>());
                cr.anchorMin = cr.anchorMax = new Vector2(1f, 0.5f);
                cr.pivot = new Vector2(1f, 0.5f);
                cr.anchoredPosition = new Vector2(-2f, 0f);
                cr.sizeDelta = new Vector2(26f, 26f);
            }

            // Body
            var body = DesignerUI.NewRect("Body", rect);
            DesignerUI.Stretch(body, 0f, 0f, 30f, 0f);

            if (scroll)
            {
                var scrollRect = body.gameObject.AddComponent<ScrollRect>();
                var viewport = DesignerUI.NewRect("Viewport", body);
                DesignerUI.Stretch(viewport);
                viewport.gameObject.AddComponent<RectMask2D>();
                DesignerUI.AddImage(viewport.gameObject, new Color(0f, 0f, 0f, 0f));

                var content = DesignerUI.Column(viewport, "Content", 4f, new RectOffset(10, 10, 8, 10));
                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(0.5f, 1f);
                content.sizeDelta = Vector2.zero;
                content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                scrollRect.viewport = viewport;
                scrollRect.content = content;
                scrollRect.horizontal = false;
                scrollRect.movementType = ScrollRect.MovementType.Clamped;
                scrollRect.scrollSensitivity = 30f;
                DesignerUI.AddVerticalScrollbar(scrollRect, 16f);
                window.Content = content;
            }
            else
            {
                var content = DesignerUI.Column(body, "Content", 4f, new RectOffset(10, 10, 8, 8));
                DesignerUI.Stretch(content);
                window.Content = content;
            }

            // Resize handle (bottom-right corner)
            var grip = DesignerUI.NewRect("Resize", rect);
            grip.anchorMin = grip.anchorMax = new Vector2(1f, 0f);
            grip.pivot = new Vector2(1f, 0f);
            grip.sizeDelta = new Vector2(14f, 14f);
            DesignerUI.AddImage(grip.gameObject, DesignerUI.Style.Field);
            grip.gameObject.AddComponent<WindowResizeHandle>().Target = rect;

            return window;
        }

        public bool Visible => gameObject.activeSelf;

        public void SetVisible(bool visible)
        {
            // Showing an already open window still brings it to the front (it may be behind another).
            if (visible) transform.SetAsLastSibling();
            if (gameObject.activeSelf == visible) return;
            gameObject.SetActive(visible);
            VisibilityChanged?.Invoke(visible);
        }

        public void Toggle() => SetVisible(!Visible);

        public void OnPointerDown(PointerEventData eventData) => transform.SetAsLastSibling();
    }

    /// <summary>Shows an I-shaped text pointer while the mouse is over a text box.</summary>
    internal class TextPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private static Texture2D beam;
        private static TextPointer hovered;

        public void OnPointerEnter(PointerEventData e)
        {
            hovered = this;
            Cursor.SetCursor(Beam(), new Vector2(16f, 16f), CursorMode.Auto);
        }

        public void OnPointerExit(PointerEventData e) => Release();
        private void OnDisable() => Release();

        private void Release()
        {
            if (hovered != this) return;
            hovered = null;
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        }

        /// <summary>A 32x32 I-beam: white with a black outline so it shows on light and dark.</summary>
        private static Texture2D Beam()
        {
            if (beam != null) return beam;
            const int n = 32;
            var shape = new bool[n, n];
            for (int y = 6; y <= 25; y++) shape[15, y] = shape[16, y] = true; // stem
            for (int x = 12; x <= 19; x++)
            {
                if (x == 15 || x == 16) continue;
                shape[x, 6] = shape[x, 25] = true; // feet and top
            }
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    bool outline = false;
                    if (!shape[x, y])
                        for (int dy = -1; dy <= 1 && !outline; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int ax = x + dx, ay = y + dy;
                                if (ax >= 0 && ay >= 0 && ax < n && ay < n && shape[ax, ay]) { outline = true; break; }
                            }
                    pixels[y * n + x] = shape[x, y] ? new Color32(255, 255, 255, 255)
                                      : outline ? new Color32(0, 0, 0, 255) : new Color32(0, 0, 0, 0);
                }
            beam = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            beam.SetPixels32(pixels);
            beam.Apply(false);
            return beam;
        }
    }

    internal class WindowDragHandle : MonoBehaviour, IDragHandler
    {
        public RectTransform Target;

        public void OnDrag(PointerEventData eventData)
        {
            var canvas = GetComponentInParent<Canvas>();
            float scale = canvas != null ? canvas.scaleFactor : 1f;
            Target.anchoredPosition += eventData.delta / scale;
        }
    }

    internal class WindowResizeHandle : MonoBehaviour, IDragHandler
    {
        public RectTransform Target;

        public void OnDrag(PointerEventData eventData)
        {
            var canvas = GetComponentInParent<Canvas>();
            float scale = canvas != null ? canvas.scaleFactor : 1f;
            Vector2 d = eventData.delta / scale;
            Target.sizeDelta = new Vector2(Mathf.Max(220f, Target.sizeDelta.x + d.x), Mathf.Max(120f, Target.sizeDelta.y - d.y));
        }
    }

    #endregion

    #region Popup menu

    /// <summary>A list of options shown next to a button. Clicking outside closes it.</summary>
    public static class PopupMenu
    {
        private static GameObject open;

        public static void Show(RectTransform anchor, IList<string> options, int selected, Action<int> onPick)
        {
            Close();
            var canvas = anchor.GetComponentInParent<Canvas>().rootCanvas;

            var blocker = DesignerUI.NewRect("Popup Blocker", canvas.transform);
            DesignerUI.Stretch(blocker);
            DesignerUI.AddImage(blocker.gameObject, new Color(0f, 0f, 0f, 0.01f));
            blocker.gameObject.AddComponent<Button>().onClick.AddListener(Close);
            open = blocker.gameObject;

            // Place the menu just under the anchor, in the canvas' space.
            var corners = new Vector3[4];
            anchor.GetWorldCorners(corners);
            var canvasRect = (RectTransform)canvas.transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, corners[0], null, out Vector2 bottomLeft);
            float width = anchor.rect.width;

            float rowH = DesignerUI.Style.RowHeight;
            float height = Mathf.Min(options.Count * (rowH + 2f) + 8f, 420f);

            var menu = DesignerUI.NewRect("Popup", blocker);
            menu.anchorMin = menu.anchorMax = new Vector2(0.5f, 0.5f);
            menu.pivot = new Vector2(0f, 1f);
            menu.anchoredPosition = bottomLeft;
            menu.sizeDelta = new Vector2(Mathf.Max(width, 160f), height);
            DesignerUI.AddImage(menu.gameObject, DesignerUI.Style.TitleBar);

            // Keep it on screen.
            float bottom = bottomLeft.y - height;
            float canvasBottom = -canvasRect.rect.height * 0.5f;
            if (bottom < canvasBottom) menu.anchoredPosition += new Vector2(0f, canvasBottom - bottom + 4f);

            var scroll = menu.gameObject.AddComponent<ScrollRect>();
            var viewport = DesignerUI.NewRect("Viewport", menu);
            DesignerUI.Stretch(viewport, 4f, 4f, 4f, 4f);
            viewport.gameObject.AddComponent<RectMask2D>();
            DesignerUI.AddImage(viewport.gameObject, new Color(0f, 0f, 0f, 0f));
            var content = DesignerUI.Column(viewport, "Content", 2f);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            DesignerUI.AddVerticalScrollbar(scroll, 4f);

            for (int i = 0; i < options.Count; i++)
            {
                int index = i;
                var b = DesignerUI.Button(content, options[i], () => { Close(); onPick(index); },
                    color: i == selected ? DesignerUI.Style.AccentDim : DesignerUI.Style.Field);
                var t = b.GetComponentInChildren<TextMeshProUGUI>();
                t.alignment = TextAlignmentOptions.MidlineLeft;
            }
        }

        public static void Close()
        {
            if (open != null) UnityEngine.Object.Destroy(open);
            open = null;
        }
    }

    /// <summary>
    /// A warning box in the middle of the screen with Cancel and a confirm button. The rest of the
    /// UI is dimmed and can't be clicked until one is chosen (Escape or clicking outside cancels).
    /// </summary>
    public static class ConfirmDialog
    {
        private static GameObject open;

        public static void Show(Transform canvas, string title, string message, string confirmText, Action onConfirm)
        {
            Close();
            var blocker = DesignerUI.NewRect("Confirm Blocker", canvas);
            DesignerUI.Stretch(blocker);
            DesignerUI.AddImage(blocker.gameObject, new Color(0f, 0f, 0f, 0.55f));
            blocker.gameObject.AddComponent<Button>().onClick.AddListener(Close);
            blocker.gameObject.AddComponent<EscapeCloses>();
            blocker.SetAsLastSibling();
            open = blocker.gameObject;

            var box = DesignerUI.NewRect("Confirm", blocker);
            box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 0.5f);
            box.anchoredPosition = Vector2.zero;
            DesignerUI.AddImage(box.gameObject, DesignerUI.Style.WindowBackground);
            var layout = box.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 18, 14, 16);
            layout.spacing = 12f;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = box.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            box.sizeDelta = new Vector2(440f, 0f);
            box.gameObject.AddComponent<Button>().transition = Selectable.Transition.None;   // clicks on the box don't cancel

            var heading = DesignerUI.Text(box, title, DesignerUI.Style.TitleFontSize + 2f, DesignerUI.Style.Text);
            heading.fontStyle = FontStyles.Bold;
            var body = DesignerUI.Text(box, message, DesignerUI.Style.FontSize, DesignerUI.Style.Text);
            body.textWrappingMode = TextWrappingModes.Normal;
            body.overflowMode = TextOverflowModes.Overflow;

            var buttons = DesignerUI.Row(box, "Buttons", 8f, 32f);
            DesignerUI.Layout(DesignerUI.Label(buttons, "", 0f), flexibleWidth: 1f);   // pushes the buttons right
            DesignerUI.Button(buttons, "Cancel", Close, 110f);
            DesignerUI.Button(buttons, confirmText, () => { Close(); onConfirm?.Invoke(); }, 150f, DesignerUI.Style.AccentDim);
        }

        public static void Close()
        {
            if (open != null) UnityEngine.Object.Destroy(open);
            open = null;
        }

        private class EscapeCloses : MonoBehaviour
        {
            void Update()
            {
                var keyboard = UnityEngine.InputSystem.Keyboard.current;
                if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) Close();
            }
        }
    }

    #endregion
}
