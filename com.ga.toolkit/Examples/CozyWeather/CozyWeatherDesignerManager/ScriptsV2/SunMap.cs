using System;
using GAToolkit.Examples.DesignerKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>
    /// A small map of the sky seen from above, for the Sun tab. The middle is straight overhead and
    /// the rim is the horizon. It shows the sun's path through the day, where the sun is now,
    /// where it rises and sets, and a wedge for where the camera is looking. North-up style:
    /// world +Z is always at the top, so turning "Sunset direction" visibly swings the path round.
    /// </summary>
    public class SunMap : MonoBehaviour
    {
        private const int Size = 200;          // texture pixels (square)
        private const float Radius = 0.78f;    // horizon circle, as a share of half the size

        private static readonly Color32 Clear = new Color32(0, 0, 0, 0);
        private static readonly Color32 Disc = new Color32(22, 25, 31, 255);
        private static readonly Color32 Ring = new Color32(70, 76, 88, 255);
        private static readonly Color32 Faint = new Color32(42, 46, 55, 255);
        private static readonly Color32 Path = new Color32(240, 196, 90, 255);
        private static readonly Color32 SunNow = new Color32(255, 230, 120, 255);
        private static readonly Color32 SunDown = new Color32(110, 120, 150, 255);
        private static readonly Color32 Rise = new Color32(255, 160, 90, 255);
        private static readonly Color32 Set = new Color32(230, 100, 90, 255);
        private static readonly Color32 View = new Color32(120, 170, 255, 255);

        private Func<float> sunDirection, sunPitch, sunPosition;
        private Texture2D texture;
        private Color32[] pixels;
        private RectTransform riseLabel, setLabel;
        private Vector4 drawn = new Vector4(float.NaN, 0f, 0f, 0f);

        /// <summary>Adds the map to a layout column. The functions read the current sun values.</summary>
        public static SunMap Create(Transform parent, Func<float> sunDirection, Func<float> sunPitch, Func<float> sunPosition)
        {
            var row = DesignerUI.NewRect("Sun Map", parent);
            DesignerUI.Layout(row, minHeight: Size + 8f, preferredHeight: Size + 8f);

            var rect = DesignerUI.NewRect("Map", row);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(Size, Size);
            var image = rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = true; // so the map's hover help works

            var map = rect.gameObject.AddComponent<SunMap>();
            map.sunDirection = sunDirection;
            map.sunPitch = sunPitch;
            map.sunPosition = sunPosition;
            map.texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            map.pixels = new Color32[Size * Size];
            image.texture = map.texture;

            float rim = Size * 0.5f * Radius + 11f;
            map.Label(rect, "+Z", new Vector2(0f, rim), DesignerUI.Style.TextDim);
            map.Label(rect, "+X", new Vector2(rim, 0f), DesignerUI.Style.TextDim);
            map.riseLabel = map.Label(rect, "Rises", Vector2.zero, Rise);
            map.setLabel = map.Label(rect, "Sets", Vector2.zero, Set);
            return map;
        }

        private RectTransform Label(RectTransform parent, string text, Vector2 at, Color color)
        {
            var t = DesignerUI.Text(parent, text, DesignerUI.Style.SmallFontSize, color, TextAlignmentOptions.Center);
            var r = t.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(44f, 16f);
            r.anchoredPosition = at;
            return r;
        }

        void OnDestroy()
        {
            if (texture != null) Destroy(texture);
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            float yaw = cam != null ? cam.transform.eulerAngles.y : 0f;
            var now = new Vector4(sunDirection(), sunPitch(), sunPosition(), yaw);
            if ((now - drawn).sqrMagnitude < 1e-6f) return;
            drawn = now;
            Draw(now.x, now.y, now.z, cam);
        }

        /// <summary>
        /// Where COZY puts the sun at a point on its path (0.25 rising, 0.5 highest, 0.75 setting).
        /// Same maths as COZY's sun transform: parent (0, direction, pitch), then the day angle.
        /// </summary>
        private static Vector3 SunDir(float direction, float pitch, float t) =>
            -(Quaternion.Euler(0f, direction, pitch) * Quaternion.Euler(t * 360f - 90f, 0f, 0f) * Vector3.forward);

        /// <summary>Seen from above: overhead in the middle, horizon on the rim (+Z up, +X right).</summary>
        private static Vector2 ToMap(Vector3 dir)
        {
            float elevation = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
            var flat = new Vector2(dir.x, dir.z);
            if (flat.sqrMagnitude < 1e-8f) return Vector2.zero;
            float r = Mathf.Clamp01(1f - elevation / 90f) * Size * 0.5f * Radius;
            return flat.normalized * r;
        }

        private void Draw(float direction, float pitch, float position, Camera cam)
        {
            float half = Size * 0.5f;
            float R = half * Radius;
            var centre = new Vector2(half, half);
            float camYaw = cam != null ? cam.transform.eulerAngles.y : 0f;
            float halfFov = cam != null ? Camera.VerticalToHorizontalFieldOfView(cam.fieldOfView, cam.aspect) * 0.5f : 0f;
            var wedgeFill = Color32.Lerp(Disc, View, 0.22f);

            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    var off = new Vector2(x + 0.5f, y + 0.5f) - centre;
                    float d = off.magnitude;
                    Color32 c = Clear;
                    if (d <= R)
                    {
                        c = Disc;
                        // Where the camera looks: a soft wedge.
                        if (cam != null && d <= R * 0.55f &&
                            Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(off.x, off.y) * Mathf.Rad2Deg, camYaw)) <= halfFov)
                            c = wedgeFill;
                    }
                    if (Mathf.Abs(d - R) < 1f) c = Ring;
                    else if (Mathf.Abs(d - R * 2f / 3f) < 0.5f || Mathf.Abs(d - R / 3f) < 0.5f) c = Faint; // 30° and 60° up
                    pixels[y * Size + x] = c;
                }
            Line(centre + new Vector2(-R, 0f), centre + new Vector2(R, 0f), Faint, 0.5f);
            Line(centre + new Vector2(0f, -R), centre + new Vector2(0f, R), Faint, 0.5f);

            if (cam != null)
            {
                float yaw = camYaw;
                Line(centre, centre + Flat(yaw - halfFov) * R * 0.55f, View, 0.6f);
                Line(centre, centre + Flat(yaw + halfFov) * R * 0.55f, View, 0.6f);
            }

            // The daytime path.
            Vector2? last = null;
            for (int i = 0; i <= 240; i++)
            {
                var dir = SunDir(direction, pitch, 0.25f + 0.5f * i / 240f);
                var p = centre + ToMap(dir);
                if (last.HasValue) Line(last.Value, p, Path, 1f);
                last = p;
            }

            var rise = ToMap(SunDir(direction, pitch, 0.25f));
            var set = ToMap(SunDir(direction, pitch, 0.75f));
            Dot(centre + rise, 4f, Rise);
            Dot(centre + set, 4f, Set);
            riseLabel.anchoredPosition = rise.normalized * (R + 16f);
            setLabel.anchoredPosition = set.normalized * (R + 16f);

            // The sun now (on the rim, dimmed, when it's below the horizon).
            var now = SunDir(direction, pitch, position);
            bool up = now.y >= 0f;
            var at = up ? ToMap(now) : new Vector2(now.x, now.z).normalized * R;
            Dot(centre + at, 6f, up ? SunNow : SunDown);

            texture.SetPixels32(pixels);
            texture.Apply(false);
        }

        private static Vector2 Flat(float yawDegrees)
        {
            float a = yawDegrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(a), Mathf.Cos(a));
        }

        private void Dot(Vector2 at, float radius, Color32 color)
        {
            int x0 = Mathf.FloorToInt(at.x - radius - 1), x1 = Mathf.CeilToInt(at.x + radius + 1);
            int y0 = Mathf.FloorToInt(at.y - radius - 1), y1 = Mathf.CeilToInt(at.y + radius + 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float cover = Mathf.Clamp01(radius + 0.5f - Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), at));
                    Blend(x, y, color, cover);
                }
        }

        private void Line(Vector2 a, Vector2 b, Color32 color, float halfWidth)
        {
            int steps = Mathf.CeilToInt(Vector2.Distance(a, b) * 2f) + 1;
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)steps);
                int x0 = Mathf.FloorToInt(p.x - halfWidth - 1), x1 = Mathf.CeilToInt(p.x + halfWidth + 1);
                int y0 = Mathf.FloorToInt(p.y - halfWidth - 1), y1 = Mathf.CeilToInt(p.y + halfWidth + 1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float cover = Mathf.Clamp01(halfWidth + 0.5f - Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), p));
                        Blend(x, y, color, cover);
                    }
            }
        }

        private void Blend(int x, int y, Color32 color, float cover)
        {
            if (cover <= 0f || x < 0 || y < 0 || x >= Size || y >= Size) return;
            int i = y * Size + x;
            var under = pixels[i];
            float a = cover * color.a / 255f;
            var mixed = Color32.Lerp(under, new Color32(color.r, color.g, color.b, 255), a);
            if (a < 1f && under.a == 0) mixed.a = (byte)Mathf.RoundToInt(255f * a);
            if (mixed.a < under.a) mixed.a = under.a;
            pixels[i] = mixed;
        }
    }
}
