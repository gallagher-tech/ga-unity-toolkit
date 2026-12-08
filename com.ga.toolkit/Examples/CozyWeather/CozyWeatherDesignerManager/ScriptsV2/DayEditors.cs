using System;
using System.Collections.Generic;
using System.Linq;
using DistantLands.Cozy;
using GAToolkit.Examples.DesignerKit;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>One of COZY's atmosphere values that can change through the day.</summary>
    public class DayValue
    {
        public string Label;
        public string Group;
        public bool IsColor;
        public float Min, Max;
        public Func<VariableProperty> Get;
        /// <summary>COZY always changes this through the day (e.g. stars), so there's no All day option.</summary>
        public bool ByTimeOnly;
        /// <summary>Optional: the number shown for a stored value, and back (e.g. a slider flipped so right = bigger).</summary>
        public Func<float, float> Show, Store;
    }

    /// <summary>
    /// Shared parts of the two "By time" editors, laid out like a keyframe timeline (After Effects
    /// style): the day runs left to right by where the sun is (Night, Sunrise, Highest, Sunset,
    /// Night), keys are diamonds, the red line is the playhead (the time on the timeline).
    /// Click a diamond to select it; shift-click or drag a box to select several; click a sun
    /// label to select every key at that moment. Drag selected diamonds to move them together.
    /// </summary>
    public abstract class DayKeyEditor : MonoBehaviour
    {
        protected const float LabelWidth = 150f, SideWidth = 70f, Gap = 6f;
        /// <summary>Keys this close to midnight are the day's two ends: they stay put and match.</summary>
        protected const float EndZone = 0.002f;
        /// <summary>Clicking "Sunrise" etc. selects keys within ~40 minutes of it.</summary>
        protected const float LabelPick = 1f / 36f;
        /// <summary>The add/remove key button treats keys within ~7 minutes of the playhead as "here".</summary>
        protected const float PlayheadPick = 1f / 200f;

        private static readonly (string name, float at)[] SunLabels =
            { ("Night", 0f), ("Sunrise", 0.25f), ("Highest", 0.5f), ("Sunset", 0.75f), ("Night", 1f) };

        protected CozyEnvironmentDriver Driver;
        protected DesignerWindow Window;
        protected readonly List<(int row, float time)> Selection = new List<(int, float)>();
        protected readonly List<KeyHandle> Handles = new List<KeyHandle>();
        protected TextMeshProUGUI Hint;

        private readonly List<TextMeshProUGUI> clockHints = new List<TextMeshProUGUI>();
        private Button playButton;
        private RectTransform boxArea, box;
        private Vector2 dragTotal;
        private float nextRefresh;

        protected float Day => Driver.SunPosition;
        public bool Visible => Window != null && Window.Visible;
        public RectTransform WindowRect => Window.Rect;

        #region Building

        /// <summary>Previous key / add or remove key / next key, plus play and delete.</summary>
        protected RectTransform BuildNavigator(Transform parent)
        {
            var row = DesignerUI.Row(parent, "Navigator");
            Tip(DesignerUI.Button(row, "< Prev key", () => Jump(-1), 90f), "Move the playhead back to the previous key.");
            Tip(DesignerUI.Button(row, "Add / remove key", TogglePlayheadKeys, 140f, DesignerUI.Style.AccentDim),
                "Adds a key at the playhead, holding what's shown there now, so you can change it at this moment. If there's already a key here, removes it.");
            Tip(DesignerUI.Button(row, "Next key >", () => Jump(1), 90f), "Move the playhead on to the next key.");
            playButton = DesignerUI.Button(row, "Play", () => Driver.TimeRunning = !Driver.TimeRunning, 70f);
            Tip(playButton, "Play or pause the day, same as the timeline at the bottom.");
            Tip(DesignerUI.Button(row, "Delete keys", DeleteSelected, 100f), "Deletes the selected keys (or press Delete). Midnight keys stay.");
            return row;
        }

        /// <summary>The sun labels (clickable) and the clock times under them, lined up with the tracks.</summary>
        protected void BuildAxis(Transform parent)
        {
            var labels = AxisRow(parent, "Sun Labels", 22f);
            foreach (var (name, at) in SunLabels)
            {
                float t = at;
                var b = DesignerUI.Button(labels, name, () => SelectAt(t), 70f, DesignerUI.Style.Section);
                Place(b.transform, t, 70f, 20f);
                Tip(b, $"Select every key at {name.ToLowerInvariant()}. Shift-click to add to what's selected.");
            }

            var clocks = AxisRow(parent, "Clock Hints", 14f);
            foreach (var (_, at) in SunLabels)
            {
                var t = DesignerUI.Text(clocks, "", 11f, DesignerUI.Style.TextDim, TextAlignmentOptions.Center);
                Place(t.transform, at, 70f, 14f);
                clockHints.Add(t);
            }
        }

        /// <summary>A row with the label column and side column left empty, so its middle lines up with the tracks.</summary>
        protected RectTransform AxisRow(Transform parent, string name, float height)
        {
            var row = DesignerUI.Row(parent, name, Gap, height);
            DesignerUI.Label(row, "", LabelWidth);
            var middle = DesignerUI.NewRect("Middle", row);
            DesignerUI.Layout(middle, flexibleWidth: 1f);
            DesignerUI.Label(row, "", SideWidth);
            return middle;
        }

        protected static void Place(Transform t, float x, float width, float height)
        {
            var r = (RectTransform)t;
            var le = r.GetComponent<LayoutElement>();
            if (le != null) le.ignoreLayout = true;
            r.anchorMin = r.anchorMax = new Vector2(x, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(width, height);
            r.anchoredPosition = Vector2.zero;
        }

        protected static void Tip(Component c, string tip)
        {
            if (c != null) Tooltip.Add(c.gameObject, null, tip);
        }

        /// <summary>Makes an area that clears the selection when clicked and draws a selection box when dragged.</summary>
        protected void MakeBoxArea(RectTransform area)
        {
            DesignerUI.AddImage(area.gameObject, new Color(0f, 0f, 0f, 0f));
            area.gameObject.AddComponent<KeyArea>().Editor = this;
            boxArea = area;
            box = DesignerUI.NewRect("Selection Box", area);
            box.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            DesignerUI.AddImage(box.gameObject, new Color(0.30f, 0.58f, 0.98f, 0.18f), false);
            box.gameObject.SetActive(false);
        }

        /// <summary>A diamond key, drawn as a square turned 45°.</summary>
        protected KeyHandle NewHandle(RectTransform parent)
        {
            var r = DesignerUI.NewRect("Key", parent);
            r.sizeDelta = new Vector2(15f, 15f);
            r.localRotation = Quaternion.Euler(0f, 0f, 45f);
            DesignerUI.AddImage(r.gameObject, new Color(0.05f, 0.06f, 0.08f, 1f));
            var fill = DesignerUI.NewRect("Fill", r);
            DesignerUI.Stretch(fill, 2f, 2f, 2f, 2f);
            var h = r.gameObject.AddComponent<KeyHandle>();
            h.Editor = this;
            h.Fill = DesignerUI.AddImage(fill.gameObject, Color.white, false);
            Handles.Add(h);
            return h;
        }

        protected void PlaceHandle(KeyHandle h, int row, float time, float y = 0.5f)
        {
            h.Row = row;
            h.Time = time;
            var r = (RectTransform)h.transform;
            r.anchorMin = r.anchorMax = new Vector2(time, y);
            r.anchoredPosition = Vector2.zero;
            h.Fill.color = IsSelected(row, time) ? DesignerUI.Style.Accent : Color.white;
            h.gameObject.SetActive(true);
        }

        #endregion

        #region What each editor provides

        /// <summary>Key times in a row, in order.</summary>
        protected abstract List<float> Times(int row);
        protected abstract int RowCount { get; }
        /// <summary>Snapshot the selected keys before a drag.</summary>
        protected abstract void BeginMove();
        /// <summary>Move the snapshot's selected keys by (time, height) as shares of the track.</summary>
        protected abstract void Move(Vector2 shift);
        protected abstract void RemoveKeys(Func<int, float, bool> which);
        /// <summary>Adds a key at the time in every row that has room. Returns how many rows were full.</summary>
        protected abstract int AddKeys(float time);
        /// <summary>Redraws everything from the current values.</summary>
        public abstract void Redraw();
        protected abstract RectTransform DragTrack { get; }

        #endregion

        #region Life cycle

        protected virtual void Update()
        {
            if (Driver == null) return;
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.15f;
                Redraw();
            }
            var keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.deleteKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame) && !InputFocused())
                DeleteSelected();
        }

        protected virtual void LateUpdate()
        {
            if (Driver == null) return;
            if (playButton != null) DesignerUI.SetButtonText(playButton, Driver.TimeRunning ? "Pause" : "Play");
            for (int i = 0; i < clockHints.Count; i++) clockHints[i].text = "~" + Clock(SunLabels[i].at);
        }

        private static bool InputFocused()
        {
            var es = EventSystem.current;
            var selected = es != null ? es.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<TMP_InputField>() != null;
        }

        #endregion

        #region Time

        /// <summary>The clock time (hours) the sun reaches a point on its path, worked out from today's sunrise and sunset.</summary>
        protected float HoursAt(float position)
        {
            Driver.GetSunTimes(out var rise, out var set);
            if (position <= 0.25f) return Mathf.Lerp(0f, rise, position / 0.25f);
            if (position <= 0.75f) return Mathf.Lerp(rise, set, (position - 0.25f) / 0.5f);
            return Mathf.Lerp(set, 24f, (position - 0.75f) / 0.25f);
        }

        protected string Clock(float position)
        {
            float hours = Mathf.Repeat(HoursAt(position), 24f);
            if (position >= 1f - EndZone) hours = 24f;
            int h = Mathf.FloorToInt(hours);
            int m = Mathf.FloorToInt((hours - h) * 60f);
            return $"{h:00}:{m:00}";
        }

        protected static bool IsEnd(float time) => time <= EndZone || time >= 1f - EndZone;

        private void Jump(int direction)
        {
            float now = Day;
            var times = new List<float>();
            for (int r = 0; r < RowCount; r++) times.AddRange(Times(r));
            if (times.Count == 0) return;
            times = times.Distinct().OrderBy(t => t).ToList();
            var before = times.Where(t => t < now - 0.001f).ToList();
            var after = times.Where(t => t > now + 0.001f).ToList();
            float target = direction < 0
                ? (before.Count > 0 ? before.Last() : times.Last())
                : (after.Count > 0 ? after.First() : times.First());
            Driver.SetSunPosition(target);
            Redraw();
        }

        /// <summary>Puts the playhead on the selected key.</summary>
        protected void JumpToSelected()
        {
            if (Selection.Count > 0) Driver.SetSunPosition(Selection[0].time);
        }

        #endregion

        #region Selection

        protected static bool Adding
        {
            get
            {
                var k = Keyboard.current;
                return k != null && (k.shiftKey.isPressed || k.ctrlKey.isPressed);
            }
        }

        public bool IsSelected(int row, float time) => Selection.Any(s => s.row == row && Mathf.Abs(s.time - time) < 1e-4f);

        protected void Select(int row, float time, bool add)
        {
            if (!add) Selection.Clear();
            if (!IsSelected(row, time)) Selection.Add((row, time));
        }

        private void SelectAt(float at)
        {
            if (!Adding) Selection.Clear();
            for (int r = 0; r < RowCount; r++)
                foreach (var t in Times(r))
                {
                    bool near = Mathf.Abs(t - at) < LabelPick;
                    // "Night" means both ends of the day.
                    if (IsEnd(at) && IsEnd(t)) near = true;
                    if (near && !IsSelected(r, t)) Selection.Add((r, t));
                }
            Redraw();
        }

        public void KeyPressed(KeyHandle h)
        {
            if (Adding)
            {
                if (IsSelected(h.Row, h.Time)) Selection.RemoveAll(s => s.row == h.Row && Mathf.Abs(s.time - h.Time) < 1e-4f);
                else Selection.Add((h.Row, h.Time));
            }
            else if (!IsSelected(h.Row, h.Time)) Select(h.Row, h.Time, false);
            Redraw();
        }

        /// <summary>A click (no drag) on a key that was already part of a bigger selection selects just that key.</summary>
        public void KeyClicked(KeyHandle h, bool wasSelected)
        {
            if (Adding || !wasSelected) return;
            Select(h.Row, h.Time, false);
            Redraw();
        }

        /// <summary>Double-clicking a key: the palette opens its colour, the graph does nothing extra.</summary>
        public virtual void KeyDoubleClicked(KeyHandle h) { }

        public void AreaPressed()
        {
            if (Adding) return;
            Selection.Clear();
            Redraw();
        }

        public void BoxDrag(PointerEventData e, bool end)
        {
            if (boxArea == null) return;
            var cam = e.pressEventCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(boxArea, e.pressPosition, cam, out var a);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(boxArea, e.position, cam, out var b);
            box.anchorMin = box.anchorMax = boxArea.pivot;
            box.pivot = Vector2.zero;
            box.anchoredPosition = Vector2.Min(a, b);
            box.sizeDelta = new Vector2(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
            box.gameObject.SetActive(!end);
            if (!end) return;

            var screen = Rect.MinMaxRect(Mathf.Min(e.pressPosition.x, e.position.x), Mathf.Min(e.pressPosition.y, e.position.y),
                                         Mathf.Max(e.pressPosition.x, e.position.x), Mathf.Max(e.pressPosition.y, e.position.y));
            foreach (var h in Handles)
            {
                if (!h.gameObject.activeInHierarchy) continue;
                if (screen.Contains(RectTransformUtility.WorldToScreenPoint(cam, h.transform.position)) && !IsSelected(h.Row, h.Time))
                    Selection.Add((h.Row, h.Time));
            }
            Redraw();
        }

        #endregion

        #region Editing

        public void StartDrag()
        {
            dragTotal = Vector2.zero;
            BeginMove();
        }

        public void Dragged(PointerEventData e)
        {
            var track = DragTrack;
            if (track == null || track.rect.width <= 0f) return;
            var canvas = GetComponentInParent<Canvas>();
            float scale = canvas != null ? canvas.rootCanvas.scaleFactor : 1f;
            dragTotal += e.delta / scale;
            Move(new Vector2(dragTotal.x / track.rect.width, dragTotal.y / Mathf.Max(1f, track.rect.height)));
            Redraw();
        }

        public virtual void EndDrag() => Redraw();

        protected void DeleteSelected()
        {
            if (!Visible || Selection.Count == 0) return;
            bool hadEnds = Selection.Any(s => IsEnd(s.time));
            var chosen = Selection.ToList();
            RemoveKeys((row, time) => chosen.Any(s => s.row == row && Mathf.Abs(s.time - time) < 1e-4f));
            Selection.Clear();
            Say(hadEnds ? "Midnight keys stay: they hold the colour the day starts and ends with." : "");
            Redraw();
        }

        private void TogglePlayheadKeys()
        {
            float now = Day;
            bool any = false;
            for (int r = 0; r < RowCount && !any; r++)
                any = Times(r).Any(t => !IsEnd(t) && Mathf.Abs(t - now) < PlayheadPick);
            if (any)
            {
                RemoveKeys((row, time) => !IsEnd(time) && Mathf.Abs(time - now) < PlayheadPick);
                Selection.Clear();
                Say("Removed the keys at the playhead.");
            }
            else if (IsEnd(now)) Say("Midnight already has a key in every row.");
            else
            {
                int full = AddKeys(now);
                Selection.Clear();
                for (int r = 0; r < RowCount; r++)
                    foreach (var t in Times(r))
                        if (Mathf.Abs(t - now) < 1e-4f) Selection.Add((r, t));
                Say(full > 0 ? $"Added. {full} row(s) already had {TimeKeys.MaxColorKeys} keys (Unity's limit for colours), so they got none." : "Added a key at the playhead. Change it below, or drag it.");
            }
            Redraw();
        }

        protected void Say(string text)
        {
            if (Hint != null) Hint.text = text;
        }

        #endregion
    }

    /// <summary>A diamond key the user can click, shift-click and drag.</summary>
    public class KeyHandle : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public DayKeyEditor Editor;
        public Image Fill;
        public int Row;
        public float Time;
        private bool wasSelected;

        public void OnPointerDown(PointerEventData e)
        {
            wasSelected = Editor.IsSelected(Row, Time);
            Editor.KeyPressed(this);
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.clickCount >= 2) Editor.KeyDoubleClicked(this);
            else Editor.KeyClicked(this, wasSelected);
        }
        public void OnBeginDrag(PointerEventData e) => Editor.StartDrag();
        public void OnDrag(PointerEventData e) => Editor.Dragged(e);
        public void OnEndDrag(PointerEventData e) => Editor.EndDrag();
    }

    /// <summary>The empty space around the keys: click to clear the selection, drag to box-select.</summary>
    public class KeyArea : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public DayKeyEditor Editor;
        public void OnPointerDown(PointerEventData e) => Editor.AreaPressed();
        public void OnBeginDrag(PointerEventData e) => Editor.BoxDrag(e, false);
        public void OnDrag(PointerEventData e) => Editor.BoxDrag(e, false);
        public void OnEndDrag(PointerEventData e) => Editor.BoxDrag(e, true);
    }

    /// <summary>
    /// The day palette: every sun, sky and cloud colour on one shared day. Colours set By time
    /// show their keys as diamonds; All day colours are a plain bar (click it to change the colour).
    /// </summary>
    public class DayPalette : DayKeyEditor
    {
        private class RowView
        {
            public DayValue Value;
            public RectTransform Track;
            public TextMeshProUGUI Label;
            public Texture2D Strip;
            public RawImage StripImage;
            public Button Mode;
            public Section Section;
            public readonly List<KeyHandle> Keys = new List<KeyHandle>();
        }

        private const int StripWidth = 128;

        private List<DayValue> values;
        private Action changed;
        private readonly List<RowView> rows = new List<RowView>();
        private RectTransform tracks, playhead;
        private TextMeshProUGUI info;
        private Button swatch, jumpButton;
        private DayValue focus;
        private Dictionary<int, List<(float time, Color color, bool moving)>> snapshot;

        // Which colour the picker is editing for us: a key (row, time), or a whole All day row (time -1).
        private (int row, float time) pickerFor = (-1, 0f);
        private int pickerOpen = -1;

        /// <param name="changed">Called after the palette changes a value, so the tabs can show it.</param>
        public static DayPalette Create(Transform canvas, CozyEnvironmentDriver driver, List<DayValue> values, Action changed)
        {
            var window = DesignerWindow.Create(canvas, "Day palette (colours)", new Vector2(990f, 56f), new Vector2(920f, 760f));
            var p = window.gameObject.AddComponent<DayPalette>();
            p.Window = window;
            p.Driver = driver;
            p.values = values;
            p.changed = changed;
            p.Build();
            window.SetVisible(false);
            return p;
        }

        private void Build()
        {
            var c = Window.Content;
            DesignerUI.Note(c, "Every sun, sky and cloud colour on one day. <b>By time</b> colours have diamonds (keys) and blend between them; " +
                               "<b>All day</b> colours are a plain bar: click the bar to change it. The red line is the time on the timeline.\n" +
                               "Click a diamond to select it (double-click to change its colour). Shift-click or drag a box to select several, " +
                               "or click a sun label to select every key at that moment. Drag to move.");
            BuildNavigator(c);

            // What's selected sits at the top, so it's always in view however many colours there are.
            var bar = DesignerUI.Row(c, "Selected", Gap, 30f);
            info = DesignerUI.Text(bar, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.Text);
            info.textWrappingMode = TextWrappingModes.Normal;
            DesignerUI.Layout(info, flexibleWidth: 1f);
            swatch = DesignerUI.ColorSwatch(bar, Color.white, EditSelectedColour);
            DesignerUI.Layout(swatch, preferredWidth: 90f, flexibleWidth: 0f);
            Tip(swatch, "The selected key's colour. Click to change it.");
            jumpButton = DesignerUI.Button(bar, "Jump time to key", JumpToSelected, 140f);
            Hint = DesignerUI.Note(c, "", DesignerUI.Style.Warning);

            BuildAxis(c);
            tracks = DesignerUI.Column(c, "Tracks", 4f);
            MakeBoxArea(tracks);
            BuildRows();
            playhead = DesignerUI.NewRect("Playhead", tracks);
            playhead.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            DesignerUI.AddImage(playhead.gameObject, new Color(0.89f, 0.29f, 0.29f, 1f), false);
        }

        private void BuildRows()
        {
            string group = null;
            Section section = null;
            foreach (var v in values)
            {
                if (v.Group != group)
                {
                    group = v.Group;
                    section = NewSection(group);
                }
                var line = DesignerUI.Row(tracks, v.Label, Gap, 24f);
                section.Lines.Add(line.gameObject);
                var view = new RowView { Value = v, Section = section };
                int index = rows.Count;
                view.Label = DesignerUI.Label(line, v.Label, LabelWidth);
                view.Track = DesignerUI.NewRect("Track", line);
                DesignerUI.Layout(view.Track, flexibleWidth: 1f);
                var stripRect = DesignerUI.NewRect("Strip", view.Track);
                DesignerUI.Stretch(stripRect, 0f, 0f, 4f, 4f);
                view.StripImage = stripRect.gameObject.AddComponent<RawImage>();
                view.Strip = new Texture2D(StripWidth, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                view.StripImage.texture = view.Strip;
                // All day: clicking the bar changes the one colour.
                var stripButton = stripRect.gameObject.AddComponent<Button>();
                stripButton.transition = Selectable.Transition.None;
                stripButton.targetGraphic = view.StripImage;
                stripButton.onClick.AddListener(() => EditAllDay(index));

                var value = v;
                view.Mode = DesignerUI.Button(line, "", () =>
                {
                    var p = value.Get();
                    TimeKeys.SetByTime(p, !TimeKeys.ByTime(p), true, Day);
                    Selection.Clear();
                    Changed();
                }, SideWidth);
                Tip(view.Mode, "All day = one colour all day. By time = it changes through the day (starts flat; add keys to change it).");
                rows.Add(view);
            }
        }

        /// <summary>A group of colours (e.g. "Sky / Fog") under a header bar that folds it away.</summary>
        private class Section
        {
            public string Title;
            public TextMeshProUGUI Label;
            public bool Expanded = true;
            public readonly List<GameObject> Lines = new List<GameObject>();
        }

        private Section NewSection(string title)
        {
            var s = new Section { Title = title };
            var header = DesignerUI.NewRect("Section: " + title, tracks);
            DesignerUI.AddImage(header.gameObject, DesignerUI.Style.Section);
            DesignerUI.Layout(header, minHeight: 30f, preferredHeight: 30f);
            var button = header.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            s.Label = DesignerUI.Text(header, "", DesignerUI.Style.FontSize + 3f, DesignerUI.Style.Text);
            s.Label.fontStyle = FontStyles.Bold;
            DesignerUI.Stretch(s.Label.rectTransform, 8f, 8f);
            button.onClick.AddListener(() => SetExpanded(s, !s.Expanded));
            Tip(button, "Click to fold this group away or open it again. Folded groups are left alone by Add / remove key.");
            SetExpanded(s, true);
            return s;
        }

        private void SetExpanded(Section s, bool expanded)
        {
            s.Expanded = expanded;
            s.Label.text = (expanded ? "-  " : "+  ") + s.Title;
            foreach (var line in s.Lines) line.SetActive(expanded);
            if (!expanded)
            {
                // Keys you can't see shouldn't stay selected.
                int before = Selection.Count;
                Selection.RemoveAll(k => k.row < rows.Count && rows[k.row].Section == s);
                if (Selection.Count != before) Redraw();
            }
        }

        /// <summary>Opens the palette, with one colour's row picked out if given.</summary>
        public void Open(DayValue value)
        {
            var row = rows.FirstOrDefault(r => r.Value == value);
            if (row != null && !row.Section.Expanded) SetExpanded(row.Section, true);
            focus = value;
            Window.SetVisible(true);
            Redraw();
        }

        protected override int RowCount => rows.Count;
        protected override RectTransform DragTrack => rows.Count > 0 ? rows[0].Track : null;
        // Folded groups are left alone: no navigating to, selecting, adding or removing their keys.
        protected override List<float> Times(int row) => rows[row].Section.Expanded
            ? TimeKeys.ColorKeys(rows[row].Value.Get()).Select(k => k.time).ToList()
            : new List<float>();

        private void Changed()
        {
            Redraw();
            changed?.Invoke();
        }

        public override void Redraw()
        {
            if (!Visible) return;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var p = row.Value.Get();
                bool byTime = TimeKeys.ByTime(p);
                DrawStrip(row.Strip, p);
                row.StripImage.raycastTarget = !byTime; // only All day bars are clicked; By time ones let box-select through
                var keys = TimeKeys.ColorKeys(p);
                while (row.Keys.Count < keys.Count) row.Keys.Add(NewHandle(row.Track));
                for (int k = 0; k < row.Keys.Count; k++)
                {
                    if (k < keys.Count) PlaceHandle(row.Keys[k], i, keys[k].time);
                    else row.Keys[k].gameObject.SetActive(false);
                }
                row.Label.color = row.Value == focus ? DesignerUI.Style.Accent : byTime ? DesignerUI.Style.Text : DesignerUI.Style.TextDim;
                DesignerUI.SetButtonText(row.Mode, byTime ? "By time" : "All day");
                DesignerUI.SetButtonColor(row.Mode, byTime ? DesignerUI.Style.AccentDim : DesignerUI.Style.Field);
                row.Mode.interactable = !row.Value.ByTimeOnly; // always By time: nothing to switch
            }
            ShowSelection();
        }

        private static void DrawStrip(Texture2D tex, VariableProperty p)
        {
            var pixels = new Color32[StripWidth];
            for (int x = 0; x < StripWidth; x++)
            {
                var c = TimeKeys.ColorAt(p, x / (StripWidth - 1f));
                float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (max > 1f) c = new Color(c.r / max, c.g / max, c.b / max);
                c.a = 1f;
                pixels[x] = c;
            }
            tex.SetPixels32(pixels);
            tex.Apply(false);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (!Visible || playhead == null) return;
            float width = tracks.rect.width - LabelWidth - SideWidth - 2f * Gap;
            playhead.anchorMin = new Vector2(0f, 0f);
            playhead.anchorMax = new Vector2(0f, 1f);
            playhead.pivot = new Vector2(0.5f, 0.5f);
            playhead.sizeDelta = new Vector2(2f, 0f);
            playhead.anchoredPosition = new Vector2(LabelWidth + Gap + Day * width, 0f);
            playhead.SetAsLastSibling();
        }

        private void ShowSelection()
        {
            bool one = Selection.Count == 1 && Selection[0].row < rows.Count;
            swatch.gameObject.SetActive(one);
            jumpButton.gameObject.SetActive(Selection.Count > 0);
            if (Selection.Count == 0)
                info.text = "Nothing selected: click a diamond. To change a colour at a new moment, move the playhead there and press Add / remove key.";
            else if (one)
            {
                var (row, time) = Selection[0];
                info.text = $"<b>{rows[row].Value.Label}</b> ({rows[row].Value.Group}) at {Name(time)}, ~{Clock(time)}. Click the colour box to change it.";
                swatch.targetGraphic.color = Shown(KeyColour(row, time));
            }
            else info.text = $"{Selection.Count} keys selected. Drag any of them to move them together. Select one key to change its colour.";

            // The colour picker follows the selection: it never keeps editing a key you've moved away from.
            if (pickerFor.row >= 0 && pickerFor.time >= 0f && ColorPicker.IsOpen && ColorPicker.OpenCount == pickerOpen)
            {
                if (!one) { ColorPicker.Close(); pickerFor = (-1, 0f); }
                else if (Selection[0].row != pickerFor.row || Mathf.Abs(Selection[0].time - pickerFor.time) > 1e-4f) EditSelectedColour();
            }
        }

        private static Color Shown(Color c)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            return max > 1f ? new Color(c.r / max, c.g / max, c.b / max, 1f) : new Color(c.r, c.g, c.b, 1f);
        }

        public override void KeyDoubleClicked(KeyHandle h)
        {
            Select(h.Row, h.Time, false);
            Redraw();
            EditSelectedColour();
        }

        private static string Name(float t)
        {
            if (IsEnd(t)) return "midnight";
            if (Mathf.Abs(t - 0.25f) < LabelPick) return "sunrise";
            if (Mathf.Abs(t - 0.5f) < LabelPick) return "the sun's highest";
            if (Mathf.Abs(t - 0.75f) < LabelPick) return "sunset";
            return t < 0.25f ? "before sunrise" : t < 0.5f ? "morning" : t < 0.75f ? "afternoon" : "evening";
        }

        private Color KeyColour(int row, float time)
        {
            foreach (var k in TimeKeys.ColorKeys(rows[row].Value.Get()))
                if (Mathf.Abs(k.time - time) < 1e-4f) return k.color;
            return Color.white;
        }

        private void EditSelectedColour()
        {
            if (Selection.Count != 1) return;
            var (row, time) = Selection[0];
            var value = rows[row].Value;
            ColorPicker.Open($"{value.Label} at ~{Clock(time)}", KeyColour(row, time), true, c =>
            {
                var keys = TimeKeys.ColorKeys(value.Get());
                for (int i = 0; i < keys.Count; i++)
                {
                    bool same = Mathf.Abs(keys[i].time - time) < 1e-4f;
                    // Midnight is both ends of the day: change them together so 23:59 and 00:00 match.
                    bool otherEnd = IsEnd(time) && IsEnd(keys[i].time);
                    if (same || otherEnd) keys[i] = (keys[i].time, c);
                }
                TimeKeys.SetColorKeys(value.Get(), keys);
                Changed();
            });
            pickerFor = (row, time);
            pickerOpen = ColorPicker.OpenCount;
        }

        /// <summary>Changes an All day colour (clicked on its plain bar).</summary>
        private void EditAllDay(int row)
        {
            var p = rows[row].Value.Get();
            if (TimeKeys.ByTime(p)) return;
            Selection.Clear();
            Redraw();
            ColorPicker.Open(rows[row].Value.Label + " (all day)", p.colorVal, true, c =>
            {
                p.colorVal = c;
                Changed();
            });
            pickerFor = (row, -1f);
            pickerOpen = ColorPicker.OpenCount;
        }

        protected override void BeginMove()
        {
            snapshot = new Dictionary<int, List<(float, Color, bool)>>();
            for (int r = 0; r < rows.Count; r++)
            {
                if (!rows[r].Section.Expanded) continue;
                var keys = TimeKeys.ColorKeys(rows[r].Value.Get());
                snapshot[r] = keys.Select(k => (k.time, k.color, IsSelected(r, k.time) && !IsEnd(k.time))).ToList();
            }
        }

        protected override void Move(Vector2 shift)
        {
            if (snapshot == null) return;
            Selection.Clear();
            foreach (var pair in snapshot)
            {
                var keys = new List<(float time, Color color)>();
                foreach (var (time, color, moving) in pair.Value)
                {
                    float t = moving ? Mathf.Clamp(time + shift.x, EndZone * 2f, 1f - EndZone * 2f) : time;
                    keys.Add((t, color));
                    if (moving) Selection.Add((pair.Key, t));
                }
                if (pair.Value.Any(k => k.moving)) TimeKeys.SetColorKeys(rows[pair.Key].Value.Get(), keys);
            }
        }

        protected override void RemoveKeys(Func<int, float, bool> which)
        {
            for (int r = 0; r < rows.Count; r++)
            {
                if (!rows[r].Section.Expanded) continue;
                var keys = TimeKeys.ColorKeys(rows[r].Value.Get());
                var kept =keys.Where(k => IsEnd(k.time) || !which(r, k.time)).ToList();
                if (kept.Count < 2 || kept.Count == keys.Count) continue; // a gradient needs two keys
                TimeKeys.SetColorKeys(rows[r].Value.Get(), kept);
            }
        }

        protected override int AddKeys(float time)
        {
            int full = 0;
            foreach (var row in rows)
            {
                if (!row.Section.Expanded) continue;
                var p = row.Value.Get();
                if (!TimeKeys.ByTime(p)) continue; // All day colours have no keys
                var keys = TimeKeys.ColorKeys(p);
                if (keys.Count >= TimeKeys.MaxColorKeys) { full++; continue; }
                keys.Add((time, TimeKeys.ColorAt(p, time)));
                TimeKeys.SetColorKeys(p, keys);
            }
            return full;
        }

        void OnDestroy()
        {
            foreach (var r in rows)
                if (r.Strip != null) Destroy(r.Strip);
        }
    }

    /// <summary>
    /// The graph editor for one number set By time: a line through the day with diamond keys.
    /// Drag a key sideways to change when, up or down to change the value.
    /// </summary>
    public class DayGraph : DayKeyEditor
    {
        private const int TexW = 512, TexH = 200;

        private DayValue value;
        private RectTransform track, playhead;
        private RawImage image;
        private Texture2D texture;
        private Color32[] pixels;
        private TextMeshProUGUI topLabel, bottomLabel, info;
        private SliderRow valueRow;
        private Button allDayButton;
        private readonly List<KeyHandle> keys = new List<KeyHandle>();
        private float lo, hi;
        private List<(Vector2 key, bool moving)> snapshot;
        private float snapLo, snapHi;

        public static DayGraph Create(Transform canvas, CozyEnvironmentDriver driver)
        {
            var window = DesignerWindow.Create(canvas, "Through the day", new Vector2(990f, 600f), new Vector2(900f, 340f));
            var g = window.gameObject.AddComponent<DayGraph>();
            g.Window = window;
            g.Driver = driver;
            g.Build();
            window.SetVisible(false);
            return g;
        }

        private void Build()
        {
            var c = Window.Content;
            var nav = BuildNavigator(c);
            allDayButton = DesignerUI.Button(nav, "All day", MakeAllDay, 80f);
            Tip(allDayButton, "Stop changing through the day: keeps the value shown now, all day.");
            BuildAxis(c);

            var line = DesignerUI.Row(c, "Graph", Gap, 170f);
            var left = DesignerUI.NewRect("Scale", line);
            DesignerUI.Layout(left, preferredWidth: LabelWidth, flexibleWidth: 0f);
            topLabel = DesignerUI.Text(left, "", 11f, DesignerUI.Style.TextDim, TextAlignmentOptions.TopRight);
            DesignerUI.Stretch(topLabel.rectTransform, 0f, 4f, 0f, 0f);
            bottomLabel = DesignerUI.Text(left, "", 11f, DesignerUI.Style.TextDim, TextAlignmentOptions.BottomRight);
            DesignerUI.Stretch(bottomLabel.rectTransform, 0f, 4f, 0f, 0f);

            track = DesignerUI.NewRect("Track", line);
            DesignerUI.Layout(track, flexibleWidth: 1f);
            var imageRect = DesignerUI.NewRect("Curve", track);
            DesignerUI.Stretch(imageRect);
            image = imageRect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            texture = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            pixels = new Color32[TexW * TexH];
            image.texture = texture;
            MakeBoxArea(track);
            playhead = DesignerUI.NewRect("Playhead", track);
            DesignerUI.AddImage(playhead.gameObject, new Color(0.89f, 0.29f, 0.29f, 1f), false);
            DesignerUI.Label(line, "", SideWidth);

            var bar = DesignerUI.Row(c, "Selected");
            info = DesignerUI.Text(bar, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            DesignerUI.Layout(info, flexibleWidth: 1f);
            DesignerUI.Button(bar, "Jump time to key", JumpToSelected, 140f);
            valueRow = DesignerUI.SliderRow(c, "Value at key", 0f, 1f, 0f, SetSelectedValue);
            Hint = DesignerUI.Note(c, "");
        }

        /// <summary>Shows one number in the graph.</summary>
        public void Open(DayValue v)
        {
            value = v;
            allDayButton.gameObject.SetActive(!v.ByTimeOnly);
            Window.TitleLabel.text = v.Label + " through the day";
            Selection.Clear();
            Say("");
            Window.SetVisible(true);
            Redraw();
        }

        /// <summary>Stored value to the number shown, and back.</summary>
        private float S(float stored) => value != null && value.Show != null ? value.Show(stored) : stored;
        private float R(float shown) => value != null && value.Store != null ? value.Store(shown) : shown;

        protected override int RowCount => value != null && TimeKeys.ByTime(value.Get()) ? 1 : 0;
        protected override RectTransform DragTrack => track;
        protected override List<float> Times(int row) => TimeKeys.CurveKeys(value.Get()).Select(k => k.x).ToList();

        public override void Redraw()
        {
            if (!Visible || value == null) return;
            var p = value.Get();
            if (!TimeKeys.ByTime(p)) { Window.SetVisible(false); return; }

            var list = TimeKeys.CurveKeys(p);
            if (snapshot == null)
            {
                lo = Mathf.Min(value.Min, list.Count > 0 ? list.Min(k => S(k.y)) : value.Min);
                hi = Mathf.Max(value.Max, list.Count > 0 ? list.Max(k => S(k.y)) : value.Max);
                if (hi - lo < 1e-4f) hi = lo + 1f;
            }
            topLabel.text = hi.ToString("0.##");
            bottomLabel.text = lo.ToString("0.##");
            DrawCurve(p);

            while (keys.Count < list.Count) keys.Add(NewHandle(track));
            for (int i = 0; i < keys.Count; i++)
            {
                if (i < list.Count) PlaceHandle(keys[i], 0, list[i].x, Mathf.InverseLerp(lo, hi, S(list[i].y)));
                else keys[i].gameObject.SetActive(false);
            }

            bool one = Selection.Count == 1;
            valueRow.Root.gameObject.SetActive(one);
            if (one)
            {
                var k = list.FirstOrDefault(x => Mathf.Abs(x.x - Selection[0].time) < 1e-4f);
                valueRow.Slider.minValue = lo;
                valueRow.Slider.maxValue = hi;
                valueRow.SetWithoutNotify(S(k.y));
                info.text = $"Key at ~{Clock(Selection[0].time)}. Drag it up or down, or set the value below.";
            }
            else info.text = Selection.Count == 0
                ? "Drag a diamond sideways to change when, up or down to change the value. The line eases between keys."
                : $"{Selection.Count} keys selected. Drag any of them to move them together.";
        }

        private void DrawCurve(VariableProperty p)
        {
            var bg = new Color32(22, 25, 31, 255);
            var grid = new Color32(42, 46, 55, 255);
            var curveColour = new Color32(77, 148, 250, 255);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = bg;
            for (int q = 1; q < 4; q++)
            {
                int x = q * (TexW - 1) / 4, y = q * (TexH - 1) / 4;
                for (int j = 0; j < TexH; j++) pixels[j * TexW + x] = grid;
                for (int j = 0; j < TexW; j++) pixels[y * TexW + j] = grid;
            }
            int last = -1;
            for (int x = 0; x < TexW; x++)
            {
                float v = S(TimeKeys.FloatAt(p, x / (TexW - 1f)));
                int y = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(lo, hi, v) * (TexH - 1)), 0, TexH - 1);
                int a = last < 0 ? y : Mathf.Min(last, y), b = last < 0 ? y : Mathf.Max(last, y);
                for (int j = a - 1; j <= b + 1; j++)
                    if (j >= 0 && j < TexH) pixels[j * TexW + x] = curveColour;
                last = y;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (!Visible || playhead == null) return;
            playhead.anchorMin = new Vector2(Day, 0f);
            playhead.anchorMax = new Vector2(Day, 1f);
            playhead.sizeDelta = new Vector2(2f, 0f);
            playhead.anchoredPosition = Vector2.zero;
            playhead.SetAsLastSibling();
        }

        private void MakeAllDay()
        {
            if (value != null) TimeKeys.SetByTime(value.Get(), false, false, Day);
            Window.SetVisible(false);
        }

        private void SetSelectedValue(float v)
        {
            if (Selection.Count != 1 || value == null) return;
            float time = Selection[0].time;
            var list = TimeKeys.CurveKeys(value.Get());
            for (int i = 0; i < list.Count; i++)
                if (Mathf.Abs(list[i].x - time) < 1e-4f || (IsEnd(time) && IsEnd(list[i].x)))
                    list[i] = new Vector2(list[i].x, R(v));
            TimeKeys.SetCurveKeys(value.Get(), list);
            DrawCurve(value.Get());
            Redraw();
        }

        protected override void BeginMove()
        {
            snapLo = lo;
            snapHi = hi;
            snapshot = TimeKeys.CurveKeys(value.Get()).Select(k => (k, IsSelected(0, k.x))).ToList();
        }

        protected override void Move(Vector2 shift)
        {
            if (snapshot == null) return;
            Selection.Clear();
            var list = new List<Vector2>();
            bool movedEnd = false;
            float endValue = 0f;
            foreach (var (k, moving) in snapshot)
            {
                if (!moving) { list.Add(k); continue; }
                float t = IsEnd(k.x) ? k.x : Mathf.Clamp(k.x + shift.x, EndZone * 2f, 1f - EndZone * 2f);
                float v = R(S(k.y) + shift.y * (snapHi - snapLo));
                if (IsEnd(k.x)) { movedEnd = true; endValue = v; }
                list.Add(new Vector2(t, v));
                Selection.Add((0, t));
            }
            // Midnight is both ends of the day: keep them equal.
            if (movedEnd)
                for (int i = 0; i < list.Count; i++)
                    if (IsEnd(list[i].x)) list[i] = new Vector2(list[i].x, endValue);
            TimeKeys.SetCurveKeys(value.Get(), list);
        }

        public override void EndDrag()
        {
            snapshot = null; // stop freezing the scale
            Redraw();
        }

        protected override void RemoveKeys(Func<int, float, bool> which)
        {
            var list = TimeKeys.CurveKeys(value.Get());
            var kept = list.Where(k => IsEnd(k.x) || !which(0, k.x)).ToList();
            if (kept.Count >= 2 && kept.Count != list.Count) TimeKeys.SetCurveKeys(value.Get(), kept);
        }

        protected override int AddKeys(float time)
        {
            var p = value.Get();
            var list = TimeKeys.CurveKeys(p);
            list.Add(new Vector2(time, TimeKeys.FloatAt(p, time)));
            TimeKeys.SetCurveKeys(p, list);
            return 0;
        }

        void OnDestroy()
        {
            if (texture != null) Destroy(texture);
        }
    }
}
