using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GAToolkit.Examples.DesignerKit
{
    /// <summary>
    /// A Play-mode colour picker: saturation/brightness square, hue bar, hex code and, for HDR
    /// colours, an intensity slider in stops (each stop doubles the brightness). Changes apply
    /// live while dragging.
    /// </summary>
    public static class ColorPicker
    {
        /// <summary>Canvas the picker window is created on. Set once by the designer.</summary>
        public static Transform Canvas;

        private static DesignerWindow window;
        private static RawImage svImage, hueImage;
        private static Texture2D svTexture, hueTexture;
        private static RectTransform svCursor, hueCursor;
        private static Image previewOld, previewNew;
        private static TMP_InputField hexField;
        private static SliderRow intensityRow;

        private static float h, s, v, intensity;
        private static bool hdr;
        private static Action<Color> onChange;

        /// <summary>Goes up by one each time the picker is opened, so a caller can tell whether it's still the one being edited.</summary>
        public static int OpenCount { get; private set; }

        /// <summary>True while the picker window is showing.</summary>
        public static bool IsOpen => window != null && window.Visible;

        public static void Open(string title, Color color, bool isHdr, Action<Color> changed)
        {
            if (Canvas == null) return;
            if (window == null) Build();
            OpenCount++;

            hdr = isHdr;
            onChange = changed;
            window.TitleLabel.text = "Colour: " + title;

            float max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            Color baseColor = color;
            intensity = 0f;
            if (hdr && max > 1f)
            {
                intensity = Mathf.Log(max, 2f);
                baseColor = new Color(color.r / max, color.g / max, color.b / max, color.a);
            }
            Color.RGBToHSV(baseColor, out h, out s, out v);

            previewOld.color = Display(color);
            intensityRow.Root.gameObject.SetActive(hdr);
            intensityRow.SetWithoutNotify(intensity);
            window.SetVisible(true);
            window.transform.SetAsLastSibling();
            Refresh(notify: false);
        }

        public static void Close()
        {
            if (window != null) window.SetVisible(false);
            onChange = null;
        }

        private static Color Current
        {
            get
            {
                Color c = Color.HSVToRGB(h, s, v);
                if (hdr && Mathf.Abs(intensity) > 0.0001f)
                {
                    float m = Mathf.Pow(2f, intensity);
                    c = new Color(c.r * m, c.g * m, c.b * m, 1f);
                }
                return c;
            }
        }

        private static Color Display(Color c)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            return max > 1f ? new Color(c.r / max, c.g / max, c.b / max, 1f) : new Color(c.r, c.g, c.b, 1f);
        }

        private static void Refresh(bool notify)
        {
            PaintSV();
            svCursor.anchorMin = svCursor.anchorMax = new Vector2(s, v);
            hueCursor.anchorMin = hueCursor.anchorMax = new Vector2(0.5f, h);
            previewNew.color = Display(Current);
            if (!hexField.isFocused)
                hexField.SetTextWithoutNotify(ColorUtility.ToHtmlStringRGB(Color.HSVToRGB(h, s, v)));
            if (notify) onChange?.Invoke(Current);
        }

        #region Build

        private static void Build()
        {
            window = DesignerWindow.Create(Canvas, "Colour", new Vector2(720f, 140f), new Vector2(330f, 420f), scroll: false);
            var content = window.Content;

            var pickRow = DesignerUI.Row(content, "Pick", 8f, 220f);

            // Saturation / value square
            var sv = DesignerUI.NewRect("SV", pickRow);
            DesignerUI.Layout(sv, flexibleWidth: 1f);
            svImage = sv.gameObject.AddComponent<RawImage>();
            svTexture = new Texture2D(64, 64, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            svImage.texture = svTexture;
            sv.gameObject.AddComponent<PickArea>().Picked = p => { s = p.x; v = p.y; Refresh(true); };
            svCursor = Cursor(sv, new Vector2(10f, 10f));

            // Hue bar
            var hue = DesignerUI.NewRect("Hue", pickRow);
            DesignerUI.Layout(hue, preferredWidth: 24f, flexibleWidth: 0f);
            hueImage = hue.gameObject.AddComponent<RawImage>();
            hueTexture = new Texture2D(1, 128, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 128; y++) hueTexture.SetPixel(0, y, Color.HSVToRGB(y / 127f, 1f, 1f));
            hueTexture.Apply();
            hueImage.texture = hueTexture;
            hue.gameObject.AddComponent<PickArea>().Picked = p => { h = Mathf.Clamp(p.y, 0f, 0.9999f); Refresh(true); };
            hueCursor = Cursor(hue, new Vector2(28f, 4f));

            // Old / new preview
            var previewRow = DesignerUI.Row(content, "Preview", 0f, 22f);
            previewOld = DesignerUI.AddImage(DesignerUI.NewRect("Old", previewRow).gameObject, Color.white);
            DesignerUI.Layout(previewOld, flexibleWidth: 1f);
            previewOld.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                // Click the old colour to go back to it.
                Color.RGBToHSV(previewOld.color, out h, out s, out v);
                Refresh(true);
            });
            previewNew = DesignerUI.AddImage(DesignerUI.NewRect("New", previewRow).gameObject, Color.white);
            DesignerUI.Layout(previewNew, flexibleWidth: 1f);

            var hexRow = DesignerUI.Row(content, "Hex");
            DesignerUI.Label(hexRow, "Hex", 60f);
            hexField = DesignerUI.InputField(hexRow, "", "RRGGBB", null, text =>
            {
                if (ColorUtility.TryParseHtmlString("#" + text.Trim().TrimStart('#'), out Color c))
                {
                    Color.RGBToHSV(c, out h, out s, out v);
                    Refresh(true);
                }
            });

            intensityRow = DesignerUI.SliderRow(content, "Intensity (stops)", -4f, 8f, 0f, x => { intensity = x; Refresh(true); });

            var buttons = DesignerUI.Row(content, "Buttons");
            DesignerUI.Button(buttons, "Done", Close);
        }

        private static RectTransform Cursor(RectTransform parent, Vector2 size)
        {
            var c = DesignerUI.NewRect("Cursor", parent);
            c.sizeDelta = size;
            var outline = DesignerUI.AddImage(c.gameObject, Color.white, false);
            var inner = DesignerUI.NewRect("Inner", c);
            DesignerUI.Stretch(inner, 2f, 2f, 2f, 2f);
            DesignerUI.AddImage(inner.gameObject, Color.black, false);
            var core = DesignerUI.NewRect("Core", inner);
            DesignerUI.Stretch(core, 1f, 1f, 1f, 1f);
            DesignerUI.AddImage(core.gameObject, new Color(1f, 1f, 1f, 0f), false);
            outline.raycastTarget = false;
            return c;
        }

        private static void PaintSV()
        {
            const int n = 64;
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    pixels[y * n + x] = Color.HSVToRGB(h, x / (n - 1f), y / (n - 1f));
            svTexture.SetPixels32(pixels);
            svTexture.Apply();
        }

        #endregion

        /// <summary>Reports where in its rect (0-1 each axis) the pointer presses or drags.</summary>
        private class PickArea : MonoBehaviour, IPointerDownHandler, IDragHandler
        {
            public Action<Vector2> Picked;

            public void OnPointerDown(PointerEventData e) => Pick(e);
            public void OnDrag(PointerEventData e) => Pick(e);

            private void Pick(PointerEventData e)
            {
                var rect = (RectTransform)transform;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out Vector2 local))
                    return;
                Rect r = rect.rect;
                Picked?.Invoke(new Vector2(Mathf.Clamp01((local.x - r.xMin) / r.width), Mathf.Clamp01((local.y - r.yMin) / r.height)));
            }
        }
    }
}
