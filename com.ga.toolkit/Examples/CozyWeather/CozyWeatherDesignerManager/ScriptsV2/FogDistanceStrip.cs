using System;
using DistantLands.Cozy;
using GAToolkit.Examples.DesignerKit;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>
    /// A side view of the fog for "Colour by distance": you on the left, the horizon on the right,
    /// with a few landmarks at real distances tinted by the fog they'd get. The diamonds are where
    /// each colour is fully reached; drag them to move that distance.
    ///
    /// COZY doesn't use metres for the fog distances. For every pixel it works out
    /// fog depth = (Amount x Density) x sqrt(metres), and a colour is reached where the fog depth
    /// equals its distance value. So metres = (value / (Amount x Density))^2. The strip runs evenly
    /// in fog depth (like the sliders) and places the landmarks with that formula.
    /// </summary>
    public class FogDistanceStrip : MonoBehaviour
    {
        private const int TexW = 320, TexH = 72;
        private const float PictureHeight = 96f, LabelHeight = 16f, DiamondHeight = 34f;
        private const float GroundRow = 18f; // texture rows below the horizon line

        private struct Landmark { public float Metres; public string Name; }
        private static readonly Landmark[] Landmarks =
        {
            new Landmark { Metres = 5f, Name = "person" },
            new Landmark { Metres = 25f, Name = "tree" },
            new Landmark { Metres = 150f, Name = "house" },
            new Landmark { Metres = 700f, Name = "hill" },
            new Landmark { Metres = 2500f, Name = "mountains" },
        };

        private CozyEnvironmentDriver driver;
        private Func<int, VariableProperty> start;   // distance to colour i+2 (0-3)
        private Action changed;

        private RectTransform root, picture, diamondsRow;
        private Texture2D tex;
        private readonly TextMeshProUGUI[] landmarkLabels = new TextMeshProUGUI[Landmarks.Length];
        private readonly RectTransform[] diamonds = new RectTransform[4];
        private readonly Image[] diamondFills = new Image[4];
        private readonly TextMeshProUGUI[] diamondLabels = new TextMeshProUGUI[4];
        private TextMeshProUGUI usingNote;
        private float nextDraw;
        private int dragging = -1;
        private float range = 60f;

        /// <param name="start">The four "reached at" values (index 0 = colour 2).</param>
        /// <param name="changed">Called after a diamond is dragged, so the rows can show it.</param>
        public static FogDistanceStrip Create(Transform parent, CozyEnvironmentDriver driver, Func<int, VariableProperty> start, Action changed)
        {
            var root = DesignerUI.NewRect("Fog distance strip", parent);
            DesignerUI.Layout(root, flexibleWidth: 1f, preferredHeight: PictureHeight + LabelHeight + DiamondHeight + 20f,
                minHeight: PictureHeight + LabelHeight + DiamondHeight + 20f);
            var s = root.gameObject.AddComponent<FogDistanceStrip>();
            s.root = root;
            s.driver = driver;
            s.start = start;
            s.changed = changed;
            s.Build();
            return s;
        }

        private float Day => driver.SunPosition;
        private CozyWeather Sphere => driver.Sphere;

        /// <summary>Amount x Density as COZY uses it right now (0 = no fog).</summary>
        public static float Strength(CozyEnvironmentDriver driver)
        {
            var s = driver != null ? driver.Sphere : null;
            return s == null ? 0f : Mathf.Max(0f, s.fogDensity * s.fogDensityMultiplier);
        }

        /// <summary>Where a fog distance value lands, in metres, e.g. "~145 m" or "~2.5 km".</summary>
        public static string Metres(float value, float strength)
        {
            if (strength <= 0.0001f) return "no fog";
            float m = (value / strength) * (value / strength);
            return m >= 1000f ? $"~{m / 1000f:0.#} km" : $"~{Mathf.RoundToInt(m)} m";
        }

        private void Build()
        {
            picture = DesignerUI.NewRect("Picture", root);
            picture.anchorMin = new Vector2(0f, 1f);
            picture.anchorMax = new Vector2(1f, 1f);
            picture.pivot = new Vector2(0.5f, 1f);
            picture.sizeDelta = new Vector2(0f, PictureHeight);
            picture.anchoredPosition = Vector2.zero;
            var raw = picture.gameObject.AddComponent<RawImage>();
            tex = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            raw.texture = tex;
            raw.raycastTarget = false;

            var you = DesignerUI.Text(picture, "you >", DesignerUI.Style.SmallFontSize, Color.white);
            var yr = you.rectTransform;
            yr.anchorMin = yr.anchorMax = new Vector2(0f, 0f);
            yr.pivot = new Vector2(0f, 0f);
            yr.anchoredPosition = new Vector2(4f, PictureHeight * GroundRow / TexH + 2f);
            yr.sizeDelta = new Vector2(60f, 16f);

            for (int i = 0; i < Landmarks.Length; i++)
            {
                var t = DesignerUI.Text(root, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim, TextAlignmentOptions.Center);
                t.rectTransform.sizeDelta = new Vector2(90f, LabelHeight);
                landmarkLabels[i] = t;
            }

            diamondsRow = DesignerUI.NewRect("Diamonds", root);
            diamondsRow.anchorMin = new Vector2(0f, 1f);
            diamondsRow.anchorMax = new Vector2(1f, 1f);
            diamondsRow.pivot = new Vector2(0.5f, 1f);
            diamondsRow.sizeDelta = new Vector2(0f, DiamondHeight);
            diamondsRow.anchoredPosition = new Vector2(0f, -(PictureHeight + LabelHeight + 2f));

            for (int i = 0; i < 4; i++)
            {
                int index = i;
                var d = DesignerUI.NewRect($"Colour {i + 2}", diamondsRow);
                d.anchorMin = d.anchorMax = new Vector2(0f, 1f);
                d.pivot = new Vector2(0.5f, 1f);
                d.sizeDelta = new Vector2(24f, DiamondHeight);
                DesignerUI.AddImage(d.gameObject, new Color(0f, 0f, 0f, 0f)); // grab area

                var outline = DesignerUI.NewRect("Diamond", d);
                outline.anchorMin = outline.anchorMax = new Vector2(0.5f, 1f);
                outline.sizeDelta = new Vector2(14f, 14f);
                outline.anchoredPosition = new Vector2(0f, -9f);
                outline.localRotation = Quaternion.Euler(0f, 0f, 45f);
                DesignerUI.AddImage(outline.gameObject, Color.white, false);
                var fill = DesignerUI.NewRect("Fill", outline);
                DesignerUI.Stretch(fill, 2f, 2f, 2f, 2f);
                diamondFills[i] = DesignerUI.AddImage(fill.gameObject, Color.black, false);

                var label = DesignerUI.Text(d, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.Text, TextAlignmentOptions.Center);
                var lr = label.rectTransform;
                lr.anchorMin = lr.anchorMax = new Vector2(0.5f, 0f);
                lr.pivot = new Vector2(0.5f, 0f);
                lr.sizeDelta = new Vector2(110f, 14f);
                lr.anchoredPosition = Vector2.zero;
                diamondLabels[i] = label;

                var drag = d.gameObject.AddComponent<StripDiamond>();
                drag.Pressed = () => dragging = index;
                drag.Dragged = e => DragTo(index, e);
                drag.Released = () => { dragging = -1; changed?.Invoke(); };
                Tooltip.Add(d.gameObject, null, $"Where the fog is fully colour {i + 2}. Drag to move it; the label shows how far that is right now.");
                diamonds[i] = d;
            }

            usingNote = DesignerUI.Text(root, "", DesignerUI.Style.SmallFontSize, DesignerUI.Style.TextDim);
            var ur = usingNote.rectTransform;
            ur.anchorMin = new Vector2(0f, 0f);
            ur.anchorMax = new Vector2(1f, 0f);
            ur.pivot = new Vector2(0f, 0f);
            ur.sizeDelta = new Vector2(0f, 16f);
            ur.anchoredPosition = Vector2.zero;
        }

        private float Value(int i) => TimeKeys.FloatAt(start(i), Day);

        private void DragTo(int i, PointerEventData e)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(diamondsRow, e.position, e.pressEventCamera, out Vector2 local)) return;
            float width = diamondsRow.rect.width;
            float v = Mathf.Clamp01((local.x - diamondsRow.rect.xMin) / Mathf.Max(1f, width)) * range;
            // Keep the colours in order: each one between its neighbours.
            float lo = i > 0 ? Value(i - 1) + 0.1f : 0.1f;
            float hi = i < 3 ? Value(i + 1) - 0.1f : range;
            TimeKeys.SetFloat(start(i), Mathf.Clamp(v, lo, Mathf.Max(lo, hi)), Day);
            nextDraw = 0f;
            changed?.Invoke();
        }

        private void LateUpdate()
        {
            if (Sphere == null || Time.unscaledTime < nextDraw) return;
            nextDraw = Time.unscaledTime + 0.15f;

            float k = Strength(driver);
            var stops = new float[5];
            for (int i = 0; i < 4; i++) stops[i + 1] = Mathf.Max(stops[i], Value(i));
            var colours = new[] { Sphere.fogColor1, Sphere.fogColor2, Sphere.fogColor3, Sphere.fogColor4, Sphere.fogColor5 };

            // Keep the range steady while dragging, so the diamond stays under the mouse.
            if (dragging < 0) range = Mathf.Max(stops[4] * 1.25f, 1f);

            Draw(stops, colours, k);

            float width = root.rect.width;
            for (int i = 0; i < Landmarks.Length; i++)
            {
                float d = k * Mathf.Sqrt(Landmarks[i].Metres);
                var label = landmarkLabels[i];
                bool shown = d <= range && k > 0f;
                label.gameObject.SetActive(shown);
                if (!shown) continue;
                float m = Landmarks[i].Metres;
                label.text = (m >= 1000f ? $"{m / 1000f:0.#} km" : $"{m:0} m") + " " + Landmarks[i].Name;
                var r = label.rectTransform;
                r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
                r.pivot = new Vector2(0.5f, 1f);
                r.anchoredPosition = new Vector2(Mathf.Clamp(d / range * width, 45f, width - 45f), -PictureHeight);
            }

            for (int i = 0; i < 4; i++)
            {
                float v = stops[i + 1];
                diamonds[i].anchoredPosition = new Vector2(v / range * width, 0f);
                diamondFills[i].color = Shown(colours[i + 1]);
                diamondLabels[i].text = $"{i + 2}: {Metres(v, k)}";
            }

            bool fogUsed = Sphere.fogStyle == CozyWeather.FogStyle.stylized || Sphere.fogStyle == CozyWeather.FogStyle.steppedFog
                           || Sphere.fogStyle == CozyWeather.FogStyle.heightFog;
            usingNote.text = !fogUsed
                ? "This fog style doesn't use these colours (Fog style above)."
                : $"Using Amount {Sphere.fogDensity:0.##} x Density {Sphere.fogDensityMultiplier:0.##} (set above). Raise them and everything comes closer.";
        }

        private static Color Shown(Color c)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            return max > 1f ? new Color(c.r / max, c.g / max, c.b / max, 1f) : new Color(c.r, c.g, c.b, 1f);
        }

        /// <summary>The fog colour and how thick it is at a fog depth, as COZY's shader blends it.</summary>
        private static Color FogAt(float depth, float[] stops, Color[] colours, float k)
        {
            Color c = colours[0];
            for (int i = 0; i < 4; i++)
            {
                float span = stops[i + 1] - stops[i];
                float t = span > 0.0001f ? Mathf.Clamp01((depth - stops[i]) / span) : (depth >= stops[i + 1] ? 1f : 0f);
                c = Color.Lerp(c, colours[i + 1], t);
            }
            c.a *= Mathf.Clamp01(k * Mathf.Sqrt(Mathf.Max(0f, depth)));
            return c;
        }

        private void Draw(float[] stops, Color[] colours, float k)
        {
            var pixels = new Color32[TexW * TexH];
            var heights = new float[TexW]; // landmark silhouette height per column, in texture rows above the ground
            for (int i = 0; i < Landmarks.Length; i++)
            {
                float d = k * Mathf.Sqrt(Landmarks[i].Metres);
                if (k <= 0f || d > range) continue;
                float cx = d / range * (TexW - 1);
                for (int x = 0; x < TexW; x++) heights[x] = Mathf.Max(heights[x], Silhouette(i, x - cx));
            }

            var sky = new Color(0.58f, 0.68f, 0.78f);
            var ground = new Color(0.27f, 0.33f, 0.24f);
            var thing = new Color(0.17f, 0.19f, 0.17f);
            for (int x = 0; x < TexW; x++)
            {
                float depth = x / (TexW - 1f) * range;
                var fog = FogAt(depth, stops, colours, k);
                var fogRgb = Shown(fog);
                Color32 Mix(Color b) => Color.Lerp(b, fogRgb, fog.a);
                Color32 skyC = Mix(sky), groundC = Mix(ground), thingC = Mix(thing);
                for (int y = 0; y < TexH; y++)
                {
                    float above = y - GroundRow;
                    pixels[y * TexW + x] = above < 0f ? groundC : above < heights[x] ? thingC : skyC;
                }
            }
            // Dashed lines where each colour is reached.
            for (int i = 1; i <= 4; i++)
            {
                int x = Mathf.RoundToInt(stops[i] / range * (TexW - 1));
                if (x < 0 || x >= TexW) continue;
                for (int y = (int)GroundRow; y < TexH; y++)
                    if ((y / 3) % 2 == 0) pixels[y * TexW + x] = new Color32(255, 255, 255, 170);
            }
            tex.SetPixels32(pixels);
            tex.Apply(false);
        }

        /// <summary>Height (texture rows) of landmark i at an offset (texture columns) from its centre.</summary>
        private static float Silhouette(int i, float dx)
        {
            float a = Mathf.Abs(dx);
            switch (i)
            {
                case 0: return a <= 1.5f ? 16f : 0f;                                  // person
                case 1: return a <= 1f ? 34f : a <= 8f ? 34f - a * 3.2f : 0f;          // tree
                case 2: return a <= 12f ? (a <= 9f ? 24f - a * 0.9f + 8f : 14f) : 0f;  // house with a roof
                case 3: return a <= 34f ? 22f * Mathf.Sqrt(1f - (a / 34f) * (a / 34f)) : 0f; // hill
                default:                                                              // two peaks
                    float p1 = Mathf.Max(0f, 46f - Mathf.Abs(dx + 14f) * 1.4f);
                    float p2 = Mathf.Max(0f, 38f - Mathf.Abs(dx - 18f) * 1.3f);
                    return Mathf.Max(p1, p2);
            }
        }

        private void OnDestroy()
        {
            if (tex != null) Destroy(tex);
        }

        /// <summary>A draggable diamond on the strip.</summary>
        private class StripDiamond : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
        {
            public Action Pressed, Released;
            public Action<PointerEventData> Dragged;
            public void OnPointerDown(PointerEventData e) => Pressed?.Invoke();
            public void OnDrag(PointerEventData e) => Dragged?.Invoke(e);
            public void OnPointerUp(PointerEventData e) => Released?.Invoke();
        }
    }
}
