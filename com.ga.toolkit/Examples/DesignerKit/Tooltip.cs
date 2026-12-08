using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace GAToolkit.Examples.DesignerKit
{
    /// <summary>
    /// Hover help for designer rows: rest the pointer on a row and a short explanation appears
    /// next to it. Rows with help show a small "?" after their name.
    /// </summary>
    public static class Tooltip
    {
        /// <summary>The canvas tooltips are drawn on (set once, like ColorPicker.Canvas).</summary>
        public static Transform Canvas;

        private const float Delay = 0.35f;
        private const float MaxWidth = 320f;

        private static RectTransform panel;
        private static TextMeshProUGUI text;

        /// <summary>Adds hover help to a row. label (optional) gets a "?" marker and becomes hoverable.</summary>
        public static void Add(GameObject row, TextMeshProUGUI label, string help)
        {
            if (row == null || string.IsNullOrEmpty(help)) return;
            if (label != null)
            {
                label.raycastTarget = true;
                if (!label.text.EndsWith("?</color>")) label.text += "<color=#7d828c> ?</color>";
            }
            if (!row.TryGetComponent<Trigger>(out var trigger)) trigger = row.AddComponent<Trigger>();
            trigger.Help = help;
        }

        /// <summary>A line shown above a row's help (or alone), e.g. why it's greyed out. null clears it.</summary>
        public static void SetPrefix(GameObject row, string prefix)
        {
            if (row == null) return;
            var trigger = row.GetComponent<Trigger>();
            if (trigger == null) { if (string.IsNullOrEmpty(prefix)) return; trigger = row.AddComponent<Trigger>(); }
            trigger.Prefix = prefix;
        }

        private static void Show(string help)
        {
            if (Canvas == null) return;
            if (panel == null) Build();
            text.text = help;
            panel.gameObject.SetActive(true);
            panel.SetAsLastSibling();
            Follow();
        }

        private static void Hide()
        {
            if (panel != null) panel.gameObject.SetActive(false);
        }

        private static void Build()
        {
            panel = DesignerUI.NewRect("Tooltip", Canvas);
            panel.pivot = new Vector2(0f, 1f);
            panel.anchorMin = panel.anchorMax = new Vector2(0f, 0f);
            var bg = DesignerUI.AddImage(panel.gameObject, new Color(0.05f, 0.06f, 0.08f, 0.97f), false);
            var layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(10, 10, 7, 8);
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            text = DesignerUI.Text(panel, "", DesignerUI.Style.SmallFontSize + 1f, DesignerUI.Style.Text, TextAlignmentOptions.TopLeft);
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            var le = text.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = MaxWidth;
            bg.raycastTarget = false;
        }

        /// <summary>Keeps the tooltip just below-right of the pointer, inside the screen.</summary>
        private static void Follow()
        {
            if (panel == null || !panel.gameObject.activeSelf) return;
            var mouse = Mouse.current;
            if (mouse == null) return;
            var canvasRect = (RectTransform)Canvas;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, mouse.position.ReadValue(), null, out var local);
            Vector2 size = canvasRect.rect.size;
            Vector2 p = local + size * 0.5f + new Vector2(18f, -18f);   // anchored at bottom-left
            p.x = Mathf.Min(p.x, size.x - panel.rect.width - 8f);
            p.y = Mathf.Max(p.y, panel.rect.height + 8f);
            panel.anchoredPosition = p;
        }

        private class Trigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public string Help;
            public string Prefix;
            private float enteredAt = -1f;
            private bool shown;

            public void OnPointerEnter(PointerEventData e) => enteredAt = Time.unscaledTime;

            public void OnPointerExit(PointerEventData e)
            {
                enteredAt = -1f;
                if (shown) Hide();
                shown = false;
            }

            void Update()
            {
                if (enteredAt < 0f) return;
                if (!shown && Time.unscaledTime - enteredAt >= Delay)
                {
                    string help = string.IsNullOrEmpty(Prefix) ? Help : string.IsNullOrEmpty(Help) ? Prefix : Prefix + "\n\n" + Help;
                    if (string.IsNullOrEmpty(help)) return;
                    Show(help);
                    shown = true;
                }
                if (shown) Follow();
            }

            void OnDisable()
            {
                if (shown) Hide();
                shown = false;
                enteredAt = -1f;
            }
        }
    }
}
